using System.Diagnostics;
using System.Runtime.InteropServices;

// The USB/IP driver receives the cables' audio on a normal-priority thread that Windows does not let us raise.
// While the CPU is busy, heavy background programs go one priority level down so that thread keeps its pace.
// Bursts that fill every core for some 50 ms already break the audio, with the average at only 55%: act early.
// shortcut: a child started by a lowered program inherits the level and keeps it; track children if that matters.
sealed class CpuRelief : IDisposable
{
    const int Interval = 250, CalmTicks = 20;
    const double Busy = .35, Calm = .25;
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    readonly ManualResetEvent stop = new(false);
    readonly Dictionary<int, Process> lowered = new();
    readonly int session, self = Environment.ProcessId;
    Dictionary<int, TimeSpan> seen = new();
    long lastIdle, lastTotal, lastScan;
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

    static bool Skippable(Exception e) => e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException;

    // Half a core or more since the last look.
    internal static bool Heavy(TimeSpan used, double elapsedMs) => used.TotalMilliseconds >= elapsedMs / 2;

    void Tick()
    {
        GetSystemTimes(out long idle, out long kernel, out long user); // kernel includes idle
        long total = kernel + user;
        double busy = lastTotal == 0 || total == lastTotal ? 0 : 1 - (double)(idle - lastIdle) / (total - lastTotal);
        (lastIdle, lastTotal) = (idle, total);
        string front = Foreground();
        foreach (var (id, p) in lowered.ToArray())
            if (Ended(p) || p.ProcessName == front) Restore(id);
        calm = busy < Calm ? calm + 1 : 0;
        if (calm >= CalmTicks) RestoreAll();
        if (busy < Busy) return; // keeps the last look, so a pause between bursts does not restart the count

        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(lastScan, now).TotalMilliseconds;
        lastScan = now;
        bool first = seen.Count == 0;
        var current = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses())
        {
            bool keep = false;
            try
            {
                if (p.Id == self || p.SessionId != session || lowered.ContainsKey(p.Id) || p.ProcessName == front || p.ProcessName == "MikeUsb") continue;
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
        try { using var p = Process.GetProcessById(id); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException || Skippable(e)) { return ""; }
    }

    static bool Ended(Process p)
    {
        try { return p.HasExited; }
        catch (Exception e) when (Skippable(e)) { return true; }
    }

    // Keeps the process handle, so a reused id is never mistaken for the program lowered here.
    internal bool Lower(Process p)
    {
        if (p.PriorityClass != ProcessPriorityClass.Normal) return false;
        p.PriorityClass = ProcessPriorityClass.BelowNormal;
        lowered[p.Id] = p;
        return true;
    }

    void Restore(int id)
    {
        if (!lowered.Remove(id, out var p)) return;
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
        RestoreAll();
        stop.Dispose();
    }
}
