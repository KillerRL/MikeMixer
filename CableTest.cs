using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Runtime.InteropServices;

static class CableTest
{
    // Exercise the real Windows endpoints only when every pair is present.
    public static int Run()
    {
        using var log = new StreamWriter("cables.log") { AutoFlush = true };
        using var en = new MMDeviceEnumerator();
        var devices = en.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active).ToArray();
        var resources = new Stack<IDisposable>();
        string[] keys = ["Main", "Aux", "B1", "B2"];
        int[] tones = [400, 700, 1100, 1700];
        var scores = new double[4, 4];
        try
        {
            var ports = devices.ToDictionary(d => d, VirtualAudio.Cable);
            MMDevice Find(string key, DataFlow flow) => devices.Single(d => d.DataFlow == flow && ports[d] == key);
            if (keys.Any(k => devices.Count(d => ports[d] == k && d.DataFlow == DataFlow.Capture) != 1 ||
                           devices.Count(d => ports[d] == k && d.DataFlow == DataFlow.Render) != 1))
            {
                log.WriteLine("BLOCKED: Mixer requires four active render/capture pairs."); return 2;
            }
            bool ok = true;
            foreach (bool routed in new[] { false, true })
            {
                Array.Clear(scores);
                int offset = routed ? 2 : 0, count = 4 - offset;
                if (routed)
                {
                    var scene = new Scene();
                    for (int i = 0; i < 2; i++)
                    {
                        scene.Channels[3 + i].Device = Find(keys[i], DataFlow.Capture).ID;
                        scene.Channels[3 + i].Routes = 1 << (3 + i);
                        scene.Channels[8 + i].Device = Find(keys[i + 2], DataFlow.Render).ID;
                    }
                    var mixer = new Mixer(scene);
                    resources.Push(mixer);
                    mixer.Start();
                }
                for (int i = 0; i < count; i++)
                {
                    int row = i;
                    var input = new WasapiCapture(Find(keys[i + offset], DataFlow.Capture), true, 20) { WaveFormat = Mixer.Format };
                    resources.Push(input);
                    input.DataAvailable += (_, e) =>
                    {
                        var data = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
                        for (int k = 0; k < 4; k++)
                        {
                            double a = 2 * Math.Cos(2 * Math.PI * tones[k] / 48000), p = 0, q = 0;
                            for (int j = 0; j < data.Length; j += 2)
                            {
                                double x = data[j] + a * p - q; q = p; p = x;
                            }
                            scores[row, k] += p * p + q * q - a * p * q;
                        }
                    };
                    input.StartRecording();
                }
                for (int i = 0; i < count; i++)
                {
                    var output = new WasapiOut(Find(keys[i], DataFlow.Render), AudioClientShareMode.Shared, true, 20);
                    resources.Push(output);
                    output.Init(new SignalGenerator(48000, 2) { Frequency = tones[i], Gain = .01 }.ToWaveProvider());
                    output.Play();
                }
                Thread.Sleep(1500);
                while (resources.Count != 0) resources.Pop().Dispose();

                for (int i = 0; i < count; i++)
                {
                    double other = 0;
                    for (int k = 0; k < 4; k++) if (k != i) other += scores[i, k];
                    bool pass = scores[i, i] > 1 && scores[i, i] > 100 * other;
                    log.WriteLine($"{keys[i]} -> {keys[i + offset]} {tones[i]} Hz: {(pass ? "PASS" : "FAIL")}"); ok &= pass;
                }
            }
            return ok ? 0 : 1;
        }
        catch (Exception ex) { log.WriteLine(ex); return 1; }
        finally { while (resources.Count != 0) resources.Pop().Dispose(); foreach (var d in devices) d.Dispose(); }
    }
}
