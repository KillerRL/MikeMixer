using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

// The USB/IP driver receives the cables' audio on a normal-priority thread that Windows does not let us raise.
// While the CPU is busy, heavy background programs go one priority level down so that thread keeps its pace.
// Bursts that fill every core for some 50 ms already break the audio, with the average at only 55%: act early.
sealed class CpuRelief : IDisposable
{
    const int Interval = 250, CalmTicks = 20;
    const double Busy = .35, Calm = .25;
    // Explorer hands its priority to every program opened from it; OBS must not drop frames on stream.
    static readonly string[] Never = { "MikeUsb", "explorer", "obs64" };

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry
    {
        public int Size, Usage, Id;
        public IntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    sealed class Lowered(Process process, TimeSpan used)
    {
        public readonly Process Process = process;
        public TimeSpan Used = used;
        public int Quiet;
    }

    readonly ManualResetEvent stop = new(false);
    readonly Dictionary<int, Lowered> lowered = new();
    readonly int session, self = Environment.ProcessId;
    Dictionary<int, TimeSpan> seen = new();
    HashSet<string> audible = new();
    long lastIdle, lastTotal, lastScan, lastAudible;
    int calm;
    Thread? worker;

    public CpuRelief()
    {
        using var me = Process.GetCurrentProcess();
        session = me.SessionId;
    }

    public void Start()
    {
        worker = new Thread(() =>
        {
            while (!stop.WaitOne(Interval))
                try { Tick(); }
                catch (Exception e) when (Skippable(e)) { }
        }) { IsBackground = true, Name = "CPU relief" };
        worker.Start();
    }

    static bool Skippable(Exception e) => e is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException or COMException;

    // Half a core or more since the last look.
    internal static bool Heavy(TimeSpan used, double elapsedMs) => used.TotalMilliseconds >= elapsedMs / 2;

    void Tick()
    {
        GetSystemTimes(out long idle, out long kernel, out long user); // kernel includes idle
        long total = kernel + user;
        double busy = lastTotal == 0 || total == lastTotal ? 0 : 1 - (double)(idle - lastIdle) / (total - lastTotal);
        (lastIdle, lastTotal) = (idle, total);
        string front = Foreground();
        AdoptChildren();
        foreach (var (id, item) in lowered.ToArray())
            if (Rested(item) || item.Process.ProcessName == front) Restore(id);
        calm = busy < Calm ? calm + 1 : 0;
        if (calm >= CalmTicks) RestoreAll();
        if (busy < Busy) return; // keeps the last look, so a pause between bursts does not restart the count

        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(lastScan, now).TotalMilliseconds;
        lastScan = now;
        if (lastAudible == 0 || Stopwatch.GetElapsedTime(lastAudible, now).TotalSeconds >= 2)
        {
            lastAudible = now;
            audible = Audible();
        }
        bool first = seen.Count == 0;
        var current = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses())
        {
            bool keep = false;
            try
            {
                if (p.Id == self || p.SessionId != session || lowered.ContainsKey(p.Id) || p.ProcessName == front
                    || Never.Contains(p.ProcessName) || audible.Contains(p.ProcessName)) continue;
                var used = current[p.Id] = p.TotalProcessorTime;
                if (!first && Heavy(used - seen.GetValueOrDefault(p.Id), elapsed)) keep = Lower(p);
            }
            catch (Exception e) when (Skippable(e)) { } // elevated, protected or already gone
            finally { if (!keep) p.Dispose(); }
        }
        seen = current;
    }

    static string Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int id);
        return NameOf(id);
    }

    static string NameOf(int id)
    {
        try { using var p = Process.GetProcessById(id); return p.ProcessName; }
        catch (Exception e) when (Skippable(e)) { return ""; }
    }

    // Programs playing sound keep their priority: a starved player breaks the music before it reaches the cable.
    static HashSet<string> Audible()
    {
        var names = new HashSet<string>();
        using var devices = new MMDeviceEnumerator();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                        using (var s = sessions[i])
                            if (s.State == AudioSessionState.AudioSessionStateActive) names.Add(NameOf((int)s.GetProcessID));
                }
                catch (Exception e) when (Skippable(e)) { } // unplugged
        return names;
    }

    // Gone, or light for five seconds in a row.
    static bool Rested(Lowered item)
    {
        try
        {
            if (item.Process.HasExited) return true;
            item.Process.Refresh();
            var used = item.Process.TotalProcessorTime;
            item.Quiet = Heavy(used - item.Used, Interval) ? 0 : item.Quiet + 1;
            item.Used = used;
            return item.Quiet >= CalmTicks;
        }
        catch (Exception e) when (Skippable(e)) { return true; }
    }

    // A child is born with its parent's lowered priority: take it in so it gets the normal one back too.
    internal void AdoptChildren()
    {
        if (lowered.Count == 0) return;
        IntPtr snapshot = CreateToolhelp32Snapshot(2, 0); // processes
        if (snapshot == new IntPtr(-1)) return;
        try
        {
            var entry = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
            {
                if (lowered.ContainsKey(entry.Id) || !lowered.ContainsKey(entry.Parent)) continue;
                Process? p = null;
                try
                {
                    p = Process.GetProcessById(entry.Id);
                    if (p.PriorityClass == ProcessPriorityClass.BelowNormal) { lowered[p.Id] = new(p, p.TotalProcessorTime); p = null; }
                }
                catch (Exception e) when (Skippable(e)) { }
                finally { p?.Dispose(); }
            }
        }
        finally { CloseHandle(snapshot); }
    }

    // Keeps the process handle, so a reused id is never mistaken for the program lowered here.
    internal bool Lower(Process p)
    {
        if (p.PriorityClass != ProcessPriorityClass.Normal) return false;
        p.PriorityClass = ProcessPriorityClass.BelowNormal;
        lowered[p.Id] = new(p, p.TotalProcessorTime);
        return true;
    }

    void Restore(int id)
    {
        if (!lowered.Remove(id, out var item)) return;
        var p = item.Process;
        try
        {
            p.Refresh();
            if (!p.HasExited && p.PriorityClass == ProcessPriorityClass.BelowNormal) p.PriorityClass = ProcessPriorityClass.Normal;
        }
        catch (Exception e) when (Skippable(e)) { }
        finally { p.Dispose(); }
    }

    void RestoreAll() { foreach (int id in lowered.Keys.ToArray()) Restore(id); }

    public void Dispose()
    {
        stop.Set();
        worker?.Join();
        AdoptChildren();
        RestoreAll();
        stop.Dispose();
    }
}
