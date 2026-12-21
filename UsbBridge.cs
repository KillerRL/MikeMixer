using System.Diagnostics;
using NAudio.CoreAudioApi;

sealed class UsbBridge : IDisposable
{
    Process? child;
    public static bool Connected()
    {
        using var en = new MMDeviceEnumerator();
        var active = new HashSet<(string, DataFlow)>();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
            using (d) if (VirtualAudio.UsbKey(d) is string k) active.Add((k, d.DataFlow));
        return active.Count == 8;
    }
    public void Start()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "MikeUsb.exe");
        if (!File.Exists(exe) || Connected()) return;
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = "";
        child = new Process { StartInfo = new ProcessStartInfo(exe) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true } };
        child.OutputDataReceived += (_, e) => {
            if (e.Data is null or "ready") ready.TrySetResult(e.Data != null);
        };
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) error = e.Data; };
        child.Start();
        // Children do not inherit High priority; the USB transfer needs it too.
        try
        {
            child.PriorityClass = ProcessPriorityClass.High;
            PowerThrottling.Disable(child.Handle);
        }
        catch (InvalidOperationException) { } // already exited: reported below
        child.BeginErrorReadLine();
        child.BeginOutputReadLine();
        if (ready.Task.Wait(TimeSpan.FromSeconds(30)) && ready.Task.Result)
        {
            var timer = Stopwatch.StartNew();
            do {
                if (Connected()) return;
                Thread.Sleep(250);
            } while (timer.ElapsedMilliseconds < 15000);
        }
        throw new InvalidOperationException("Verifique o USBIP-Win2. " + error);
    }
    public void Dispose()
    {
        if (child == null) return;
        using var process = child;
        child = null;
        try { process.StandardInput.Close(); process.WaitForExit(8000); }
        catch (InvalidOperationException) { }
    }
}
