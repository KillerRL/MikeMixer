using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

sealed class LatencyTest : ISampleProvider
{
    public WaveFormat WaveFormat => Mixer.Format;
    long sent;
    bool direct;
    int stale;
    long last;
    int frame;
    volatile bool tone, checkContinuity;
    int quiet, gaps, checkedFrames;
    const int Trials = 24;
    readonly List<double> delays = new();
    public int Read(float[] data, int offset, int count)
    {
        Array.Fill(data, direct ? 1f / 8388608 : 0f, offset, count);
        for (int i = 0; i < count; i += 2, frame++)
        {
            if (tone)
            {
                data[offset+i] = data[offset+i+1] = .04f * MathF.Sin(frame % 48 * MathF.PI / 24);
                continue;
            }
            int n = frame - 24000;
            if (n < 0 || n >= Trials * 14400 || n % 14400 >= 240) continue;
            if (n % 14400 == 0) Interlocked.Exchange(ref sent, Stopwatch.GetTimestamp());
            data[offset+i] = data[offset+i+1] = .04f * MathF.Sin(n % 240 * MathF.PI / 24);
        }
        return count;
    }
    void Received(object? sender, WaveInEventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        var samples = MemoryMarshal.Cast<byte,float>(e.Buffer.AsSpan(0,e.BytesRecorded));
        if (tone)
        {
            if (!checkContinuity) return;
            for (int i = 0; i < samples.Length; i += 2)
            {
                checkedFrames++;
                quiet = Math.Abs(samples[i]) < .001 ? quiet + 1 : 0;
                if (quiet == 48) gaps++;
            }
            return;
        }
        foreach (float x in samples)
            if (Math.Abs(x) > .001)
            {
                var t = Interlocked.Exchange(ref sent, 0);
                lock (delays)
                {
                    if (t > 0) delays.Add(Stopwatch.GetElapsedTime(t,now).TotalMilliseconds);
                    else if (delays.Count > 0 && Stopwatch.GetElapsedTime(last,now).TotalMilliseconds > 35) stale++;
                    if (t > 0) last = now;
                }
                break;
            }
    }
    public static int Run()
    {
        using var log = new StreamWriter("latency.log") { AutoFlush = true };
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var flow in new[]{DataFlow.Render, DataFlow.Capture})
                foreach (var role in new[]{Role.Console, Role.Multimedia, Role.Communications})
                {
                    using var d = en.GetDefaultAudioEndpoint(flow, role);
                    if (VirtualAudio.UsbKey(d) is "Aux" or "B2") throw new Exception("Reserve Aux e B2 para o teste.");
                }
            bool pass = true;
            foreach (var ms in new[]{20,10})
                foreach (string path in new[]{"tap","direct","exclusive","routed"})
                {
                    var routed = path == "routed";
                    var probe = new LatencyTest { direct = path is "direct" or "exclusive" };
                    var scene = new Scene { Ms = ms };
                    using var mixer = new Mixer(scene);
                    if (routed)
                    {
                        scene.Channels[0].Device = "usb:Aux";
                        scene.Channels[0].Routes = 16;
                        scene.Channels[9].Device = "usb:B2";
                        mixer.Start();
                    }
                    using var src = VirtualAudio.Resolve(en, "usb:Aux", DataFlow.Render);
                    using var dst = VirtualAudio.Resolve(en, routed ? "usb:B2" : "usb:Aux", path == "tap" ? DataFlow.Render : DataFlow.Capture);
                    using WasapiCapture input = path == "tap" ? new MonitorCapture(dst, ms) : new WasapiCapture(dst, true, ms);
                    input.WaveFormat = Mixer.Format;
                    using var output = new WasapiOut(src, AudioClientShareMode.Shared, true, ms);
                    input.DataAvailable += probe.Received;
                    input.StartRecording();
                    string? failure = null;
                    using (var usb = path == "exclusive" ? new ExclusiveOutput(src.ID, probe, e => failure = e) : null)
                    {
                        if (usb != null && !usb.Active) throw new Exception("Aux ocupado ou modo exclusivo indisponível");
                        if (usb == null) { output.Init(probe.ToWaveProvider()); output.Play(); }
                        Thread.Sleep(8100);
                        if (routed)
                        {
                            probe.tone = true;
                            Thread.Sleep(500);
                            probe.checkContinuity = true;
                            Thread.Sleep(6000);
                            probe.checkContinuity = false;
                            log.WriteLine($"continuity frames={probe.checkedFrames} gaps>=1ms={probe.gaps}");
                            pass &= probe.gaps == 0 && probe.checkedFrames > 270000;
                        }
                        if (usb == null) output.Stop();
                    }
                    if (failure != null) throw new Exception(failure);
                    input.StopRecording();
                    lock (probe.delays)
                    {
                        var values = probe.delays.Order().ToArray();
                        double P(double p) => values.Length == 0 ? double.NaN : values[(int)Math.Ceiling(p*values.Length)-1];
                        log.WriteLine($"{ms}ms {path} {values.Length}/{Trials} median={P(.5):F2} p95={P(.95):F2} max={P(1):F2} ms stale={probe.stale} drops={mixer.Drops} fast={mixer.FastOutputs} {mixer.Error}");
                        pass &= probe.stale == 0 && values.Length == Trials && mixer.Drops == 0 && mixer.Error == null;
                    }
                }
            return pass ? 0 : 1;
        }
        catch (Exception e) { log.WriteLine(e); return 1; }
    }
}
