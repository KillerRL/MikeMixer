using NAudio.Wave;
using System.Runtime.InteropServices;

sealed class ExclusiveOutput : IDisposable
{
    delegate void Pull(IntPtr destination, int count);
    [DllImport("MikeLoop.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int RenderExclusive(string id, IntPtr stop, Pull callback, bool pcm16);

    readonly ManualResetEvent stop = new(false);
    readonly TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread worker;
    public bool Active => ready.Task.GetAwaiter().GetResult();

    public ExclusiveOutput(string id, ISampleProvider source, Action<string> failed, bool pcm16 = false)
    {
        worker = new Thread(() =>
        {
            var samples = new float[288];
            var pcm = new int[288];
            void Fill(IntPtr dst, int count)
            {
                if (count == 0) { ready.TrySetResult(true); return; }
                try
                {
                    int n = source.Read(samples, 0, count);
                    for (int i = 0; i < n; i++)
                        pcm[i] = (int)Math.Clamp(samples[i] * 8388608f, -8388608f, 8388607f) << 8;
                    Array.Clear(pcm, n, count - n);
                }
                catch (Exception e) { Array.Clear(pcm); failed(e.Message); stop.Set(); }
                Marshal.Copy(pcm, 0, dst, count);
            }
            try
            {
                int hr = RenderExclusive(id, stop.SafeWaitHandle.DangerousGetHandle(), Fill, pcm16);
                if (hr < 0 && ready.Task.IsCompleted && !stop.WaitOne(0))
                    failed($"Saída exclusiva desconectada (0x{hr:X8})");
            }
            catch (Exception ex) { if (ready.Task.IsCompleted) failed(ex.Message); }
            finally { ready.TrySetResult(false); }
        }) { IsBackground = true, Name = "WASAPI 3 ms" };
        worker.Start();
    }

    public void Dispose()
    {
        stop.Set();
        worker.Join();
        stop.Dispose();
    }
}
