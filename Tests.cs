using System.Diagnostics;
using NAudio.Wave;
using NAudio.CoreAudioApi;
static class Tests
{
    public static void Run()
    {
        using var log = new StreamWriter("test.log") { AutoFlush = true };
        void Check(bool ok, string name) { log.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) throw new Exception(name); }
        try
        {
            var speechChannel = new Channel { NoiseSuppression = true };
            var random = new Random(13);
            var noise = Enumerable.Range(0, 96000).Select(_ => random.NextSingle() * .04f - .02f).ToArray();
            var split = noise.ToArray();
            new Processor().Run(noise, speechChannel);
            var streaming = new Processor();
            for (int offset = 0; offset < split.Length; offset += 254)
                streaming.Run(split.AsSpan(offset, Math.Min(254, split.Length - offset)), speechChannel);
            Check(noise.SequenceEqual(split) && noise.All(float.IsFinite), "RNNoise irregular callbacks");
            Check(noise.Skip(48000).Average(x => Math.Abs(x)) < .002, "RNNoise attenuates stationary noise");
            speechChannel.StrongSuppression = true;
            var sustained = Enumerable.Range(0, 288000).Select(i =>
                .04f * MathF.Sin((i / 2) * 2 * MathF.PI * 210 / 48000)).ToArray();
            var chunks = sustained.ToArray();
            var strongStream = new Processor();
            new Processor().Run(sustained, speechChannel);
            for (int i = 0; i < chunks.Length; i += 384)
                strongStream.Run(chunks.AsSpan(i, 384), speechChannel);
            Check(sustained.SequenceEqual(chunks) && chunks.All(float.IsFinite), "Strong filter callback boundaries");
            Check(chunks.TakeLast(48000).Average(x => Math.Abs(x)) > .01, "Preserve sustained 210 Hz voice component");
            speechChannel.NoiseSuppression = false;
            float[] bypass = [.25f, -.5f];
            streaming.Run(bypass, speechChannel);
            Check(bypass.SequenceEqual(new float[] { .25f, -.5f }), "RNNoise bypass restores stereo");
            using (var df = new DeepVoiceFilter())
            {
                Check(!df.IsInvalid, "DeepFilterNet embedded model loads");
                var originalNoise = Enumerable.Range(0, 144000).Select(_ => random.NextSingle() * .04f - .02f)
                    .SelectMany(v => new[] { v, v }).ToArray();
                var dry = originalNoise.ToArray();
                Check(df.Process(dry, 0) && dry.Skip(3840).Zip(originalNoise, (x,y) => Math.Abs(x-y)).Average() < .00001,
                    "DeepFilterNet 0% preserves voice with 40 ms delay");
                var wet = originalNoise.ToArray();
                var timer = Stopwatch.StartNew();
                bool good = true;
                for (int i = 0; i < wet.Length; i += 384)
                    good &= df.Process(wet.AsSpan(i, 384), 100);
                log.WriteLine($"DeepFilterNet 3 seconds: {timer.ElapsedMilliseconds}ms");
                Check(good && wet.All(float.IsFinite) && wet.TakeLast(96000).Average(x => Math.Abs(x)) < .005,
                    "DeepFilterNet 100% attenuates stationary noise");
            }
            var preset = new MixerPreferences(1, new Scene { Ms = 10 }, true, true, false);
            preset.Scene.Channels[0].DeepFilter = true;
            preset.Scene.Channels[0].DeepIntensity = 73;
            preset.Scene.Channels[0].NoiseSuppression = true;
            preset.Scene.Channels[0].Routes = 8;
            preset.Scene.Channels[6].EqProfiles[3] = Channel.Flat();
            preset.Scene.Channels[6].EqProfiles[3]![0] = new Band(30, 15, 22);
            Check(MixerPreferences.Decode(preset.Encode()).Encode() == preset.Encode(), "General preferences round trip");
            bool rejected = false;
            try { MixerPreferences.Decode(System.Text.Json.JsonSerializer.Serialize(preset.Scene)); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Reject scene as preferences");
            using (var owner = new Form { Opacity = 0, ShowInTaskbar = false })
            {
                owner.Show();
                var eq = new Effects();
                var src = new Channel();
                src.Bands[0] = new(29.97472f, 15.3451f, 1.1251f);
                src.Bands[2] = new(60, 12, 22.4f);
                src.Bands[1] = new(80, 0, .707f, 1);
                src.Bands[5] = new(14500, 0, .9f, 2);
                var dst = new Channel { Gate = -24.8f, Gain = -6, Pan = 12, Comp = -9, Routes = 8, Eq = false };
                var original = System.Text.Json.JsonSerializer.Serialize(dst);
                var a = eq.Open(owner, src, "Entrada 1", input: true);
                var b = eq.Open(owner, dst, "B2");
                Button Find(Form f, string text) => f.Controls.OfType<Button>().Single(x => x.Text == text);
                Check(a.Visible && b.Visible && !Find(b, "Colar curva").Enabled, "Two EQ editors, empty copy buffer");
                var selector = a.Controls.OfType<ComboBox>().Single(x => x.AccessibleName == "Supressão de ruído");
                selector.SelectedIndex = 2;
                var intensity = a.Controls.OfType<NumericUpDown>().Single(x => x.AccessibleName == "Intensidade (%)");
                intensity.Value = 75;
                Check(intensity.Visible && src.DeepFilter && src.NoiseSuppression && src.DeepIntensity == 75, "Select DeepFilterNet");
                selector.SelectedIndex = 1;
                Check(!intensity.Visible && !src.DeepFilter && src.NoiseSuppression, "Return to RNNoise");
                selector.SelectedIndex = 0;
                var expected = src.Bands.ToArray();
                Find(a, "Copiar curva").PerformClick();
                Find(a, "Zerar EQ").PerformClick();
                a.Close();
                Find(b, "Colar curva").PerformClick();
                Check(dst.Bands.SequenceEqual(expected) && !ReferenceEquals(src.Bands, dst.Bands), "Exact six-band EQ snapshot");
                Check(!dst.Eq && dst.Gate == -24.8f && dst.Comp == -9 && dst.Gain == -6 && dst.Pan == 12 && dst.Routes == 8,
                    "Paste preserves bypass, dynamics, gain, pan and routing");
                Check(!b.Controls.OfType<NumericUpDown>().ElementAt(4).Enabled &&
                    b.Controls.OfType<ComboBox>().Last().SelectedIndex == 2, "Cut controls updated");
                Find(b, "Desfazer").PerformClick();
                Check(System.Text.Json.JsonSerializer.Serialize(dst) == original, "Undo and preserve all other channel settings");
                eq.CloseAll();
                var other = new Channel();
                var reopened = eq.Open(owner, other, "A1");
                Find(reopened, "Colar curva").PerformClick();
                Check(other.Bands.SequenceEqual(expected), "Paste after reopening EQ");
                var savedScene = new Scene();
                savedScene.Channels[5] = other;
                int saves = 0;
                eq.ProfileSaved += () => saves++;
                Check(!Find(reopened, "1").Enabled, "Empty profiles cannot replace a curve");
                for (int i = 1; i <= 4; i++)
                {
                    if (i > 1) reopened.Controls.OfType<NumericUpDown>().ElementAt(1).Value = i;
                    Find(reopened, "Salvar em…").PerformClick();
                    Find(reopened, i.ToString()).PerformClick();
                }
                Check(saves == 4 && savedScene.Channels[6].EqProfiles.All(p => p == null), "Four independent profiles per channel");
                Find(reopened, "1").PerformClick();
                Check(other.Bands.SequenceEqual(expected), "Recall exact curve with cut filters");
                Find(reopened, "Desfazer").PerformClick();
                Check(other.Bands[0].Db == 4, "Undo EQ profile recall");
                Find(reopened, "Salvar em…").PerformClick();
                Find(reopened, "Cancelar").PerformClick();
                Check(saves == 4, "Cancel profile save");
                var pathEq = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(pathEq, System.Text.Json.JsonSerializer.Serialize(savedScene));
                    var restored = Desk.LoadScene(pathEq).Channels[5];
                    Check(restored.EqProfiles[0]!.SequenceEqual(expected) &&
                        Enumerable.Range(2, 3).All(i => restored.EqProfiles[i - 1]![0].Db == i),
                        "Profile persistence and precision");
                    restored.EqProfiles[0]![0] = new Band(99999);
                    Check(!Channel.ValidCurve(restored.EqProfiles[0]), "Reject invalid stored band");
                }
                finally { File.Delete(pathEq); }
                Check(Find(reopened, "4").BackColor == PaintKit.mint, "Undo highlights matching profile");
                eq.CloseAll();
            }
            var ports = new Dictionary<string, string> { { "mic", "B1" }, { "sink", "B1" } };
            var testScene = new Scene();
            testScene.Channels[0].Device = "mic"; testScene.Channels[5].Device = "sink";
            bool blocked = false;
            try { VirtualAudio.Validate(testScene.Channels, ports); } catch (InvalidOperationException) { blocked = true; }
            Check(blocked && VirtualAudio.Identify("MikeMixer Main Capture (MikeMixer Virtual Audio)") == "Main", "Cable detection and feedback guard");
            ports["usb:B2"] = "B2";
            testScene.Channels[0].Device = "usb:B2";
            VirtualAudio.Validate(testScene.Channels, ports);
            testScene.Channels[9].Device = "usb:B2";
            blocked = false;
            try { VirtualAudio.Validate(testScene.Channels, ports); } catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "B2 as playback input excludes simultaneous B2 output");
            float[] Tone(int hz, int n = 4800) => Enumerable.Range(0, n).SelectMany(i => new[] { .1f * MathF.Sin(2 * MathF.PI * hz * i / 48000), .1f * MathF.Sin(2 * MathF.PI * hz * i / 48000) }).ToArray();
            var c = new Channel(); c.Bands[1] = new Band(1000, 6, 2);
            var samples = Tone(1000); new Processor().Run(samples, c);
            Check(Math.Abs(samples.Skip(4000).Max() - .1995) < .001, "EQ +6 dB @ 1 kHz");
            var narrow = new Processor.Peak();
            narrow.Setup(new Band(60, 12, 22.4f));
            Check(Math.Abs(narrow.Response(2 * Math.PI * 60 / 48000) - 12) < .1, "Narrow bass EQ at Q 22.4");
            foreach (int kind in new[] { 1, 2 })
            {
                c.Bands[1] = new(1000, 0, .707f, kind);
                var filtered = Tone(kind == 1 ? 100 : 10000);
                new Processor().Run(filtered, c);
                Check(filtered.Skip(4000).Max() < .002, "Cut filter " + kind);
            }
            c.Mute = true; new Processor().Run(samples, c); Check(samples.All(v => v == 0), "Mute");
            var gate = new Channel { Gate = -24.8f, GateAttack = 10, GateHold = 116, GateRelease = 410, GateDamping = -60, GateSidechain = 100 };
            var voice = new Processor();
            var low = Enumerable.Repeat(.001f, 960).ToArray();
            voice.Run(low, gate);
            Check(Math.Abs(low[^1] - .000001f) < .0000001f, "Gate floor -60 dB");
            var loud = Tone(1000, 960);
            voice.Run(loud, gate);
            Check(loud[24] < .004f && loud[1464] > .099f, "Gate opens in 10 ms");
            var quiet = Enumerable.Repeat(.001f, 28800 * 2).ToArray();
            voice.Run(quiet, gate);
            Check(quiet[9600] > .00099f && quiet[28800] is > .0004f and < .0007f && quiet[^1] < .000002f, "Gate hold and release");
            var sc = new Scene();
            using (var m = new Mixer(sc))
            {
                var a = new Mixer.Output(m, sc, 0); var b = new Mixer.Output(m, sc, 1);
                var x = Tone(250, 1440); var y = Tone(1000, 1440); // packet + 20 ms reserve
                a.Send(0, x.AsSpan(0, 960)); a.Read(samples, 0, 960); Check(samples.Take(960).All(v => v == 0), "Shared reserve holds");
                a.Send(0, x.AsSpan(960)); b.Send(1, y);
                a.Read(samples, 0, 960); Check(samples.Take(960).SequenceEqual(x.Take(960)), "A1 isolation");
                b.Read(samples, 0, 960); Check(samples.Take(960).SequenceEqual(y.Take(960)), "A2 isolation");
                var sum = new Mixer.Output(m, sc, 0);
                sum.Send(0, x); sum.Send(1, y); sum.Read(samples, 0, 960); Check(samples.Take(960).SequenceEqual(x.Zip(y, (l, r) => l + r).Take(960)), "Sum");
                // Sources up to 0.4% faster or slower than the device for 30 s: absorbed without cutting audio.
                var drift = new Mixer.Output(m, sc, 0); var fed = new float[964];
                for (int j = 0; j < 3000; j++) { drift.Send(0, fed.AsSpan(0, j < 3 ? 964 : j % 5 == 0 ? 964 : 960)); drift.Read(samples, 0, 960); }
                Check(drift.Dropped == 0, "Clock drift absorbed " + drift.Dropped);
                foreach (int ms in new[] { 10, 20 })
                    foreach (int size in new[] { 964, 956 })
                    {
                        var skewed = new Mixer.Output(m, new Scene { Ms = ms }, 0);
                        for (int j = 0; j < 3000; j++) { skewed.Send(0, fed.AsSpan(0, size)); skewed.Read(samples, 0, 960); }
                        Check(skewed.Dropped == 0 && skewed.Starved == 0, $"Skewed source absorbed {ms} ms {size}: {skewed.Dropped}/{skewed.Starved}");
                    }
            }
            Check(CpuRelief.Heavy(TimeSpan.FromMilliseconds(130), 250) && !CpuRelief.Heavy(TimeSpan.FromMilliseconds(60), 250), "CPU relief picks half a core or more");
            using (var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!)
            {
                int id = other.Id;
                using var view = System.Diagnostics.Process.GetProcessById(id);
                view.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
                bool down;
                using (var relief = new CpuRelief())
                {
                    relief.Lower(System.Diagnostics.Process.GetProcessById(id));
                    view.Refresh(); down = view.PriorityClass == System.Diagnostics.ProcessPriorityClass.BelowNormal;
                }
                view.Refresh();
                bool back = view.PriorityClass == System.Diagnostics.ProcessPriorityClass.Normal;
                other.Kill();
                Check(down && back, "CPU relief gives the priority back on exit");
            }
            using (var parent = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", "/c \"set /p x= & ping -n 30 127.0.0.1\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true })!)
            {
                bool born = false, back = false;
                parent.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
                var before = System.Diagnostics.Process.GetProcessesByName("ping").Select(p => p.Id).ToHashSet();
                System.Diagnostics.Process? child = null;
                using (var relief = new CpuRelief())
                {
                    relief.Lower(System.Diagnostics.Process.GetProcessById(parent.Id));
                    parent.StandardInput.WriteLine();
                    for (int j = 0; j < 100 && child == null; j++) { Thread.Sleep(50); child = System.Diagnostics.Process.GetProcessesByName("ping").FirstOrDefault(p => !before.Contains(p.Id)); }
                    if (child != null) born = child.PriorityClass == System.Diagnostics.ProcessPriorityClass.BelowNormal;
                    relief.AdoptChildren();
                }
                if (child != null) { child.Refresh(); back = child.PriorityClass == System.Diagnostics.ProcessPriorityClass.Normal; child.Kill(); }
                Check(born && back, $"CPU relief gives children the priority back {born}/{back}");
            }
            string logDir = Directory.CreateTempSubdirectory("MikeTest").FullName, logPath = Path.Combine(logDir, "audio.log");
            foreach (var text in new[] { "one", "two", "three" }) Mixer.AppendLog(logPath, text, 3);
            Check(File.ReadAllText(logPath) == "three" && File.ReadAllText(logPath + ".old") == "two", "Log rotates and keeps one old file");
            Directory.Delete(logDir, true);
            var routed = new Scene(); routed.Channels[1].Device = "usb:Main"; routed.Channels[2].Device = "usb:Aux";
            using (var m = new Mixer(routed))
            {
                Check(m.MasterGain(2) == 1, "Master off keeps level");
                m.SetMaster("usb:Main", .25f);
                Check(m.MasterGain(1) == 1 && m.MasterGain(2) == .25f, "Master skips the already attenuated cable");
                float[] flat = Enumerable.Repeat(1f, 8).ToArray(), ramp = new float[8];
                Mixer.Ramp(flat, ramp, 1, 0);
                Check(ramp.SequenceEqual(new float[] { .75f, .75f, .5f, .5f, .25f, .25f, 0, 0 }), "Master ramps per stereo frame");
            }
            using (var m = new Mixer(new Scene()))
            {
                var bus = new Mixer.Output(m, new Scene(), 1) { LowLatency = true };
                float[] part = new float[960];
                foreach (var level in new[] { .1f, .2f, .3f, .4f })
                {
                    Array.Fill(part, level);
                    bus.Send(0, part);
                }
                bus.Read(part, 0, 960);
                Check(m.Drops == 1 && part.All(v => v == .2f), "Queue trims oldest packet only");
                bus.Read(part, 0, 960);
                Check(part.All(v => v == .3f), "Queue retains intermediate audio");
                bus.Read(part, 0, 960);
                Check(part.All(v => v == .4f) && bus.PeakSamples == 2880, "Queue preserves latest 30 ms");
                bus.Clear(0);
                var initial = Tone(250, 480);
                bus.Send(0, initial);
                bus.Read(part, 0, 288);
                Check(part.Take(288).All(v => v == 0), "Reserve one short callback at startup");
                bus.Read(part, 0, 960);
                Check(part.SequenceEqual(initial), "Priming preserves first packet");
                for (int j = 0; j < 200; j++)
                {
                    var wave = Tone(400, 480);
                    bus.Send(0, wave);
                    for (int offset = 0; offset < 960; offset += 288)
                        bus.Read(part, offset, Math.Min(288, 960 - offset));
                    if (!part.SequenceEqual(wave)) throw new Exception("Ring wrap");
                }
                Check(m.Drops == 1, "3 ms reads across ring wrap");
                var stereo = Enumerable.Range(0, 1920).Select(i => i % 2 == 0 ? .1f : -.2f).ToArray();
                bus.Send(0, stereo);
                bus.Read(part, 0, 288);
                Check(part.Take(288).SequenceEqual(stereo.Take(288)), "Backlog correction preserves stereo");
                bus.Read(stereo, 0, 1920);
                Check(stereo[1629] == -.2f && stereo[1630] == 0, "Catch up one stereo frame");
            }
            string dir = Directory.CreateTempSubdirectory("MikeTest").FullName;
            for (int i = 0; i < 2; i++)
            {
                string path = Path.Combine(dir, i + ".wav");
                using (var w = new WaveFileWriter(path, Mixer.Format)) { var t = Tone(i == 0 ? 440 : 1200, 48000); w.WriteSamples(t, 0, t.Length); }
                sc.Channels[i].Routes = 1 << i; sc.Channels[i].Device = "file:" + path; sc.Channels[i + 5].Device = "wav";
            }
            using (var m = new Mixer(sc))
            {
                m.Start(dir); Thread.Sleep(1300); Check(m.Error == null, "Record " + m.Error);
            }
            foreach (var file in Directory.GetFiles(dir, "MikeMixer*.wav"))
            {
                using var reader = new AudioFileReader(file); var t = new float[192000]; int n = reader.Read(t, 0, t.Length);
                int cycles = 0; for (int j = 2; j < n; j += 2) if (t[j] > 0 && t[j - 2] <= 0) cycles++;
                Check(Math.Abs(cycles - (file.EndsWith("-1.wav") ? 440 : 1200)) < 5, "Recorded cycles " + cycles);
            }
            Check(Directory.GetFiles(dir, "MikeMixer*.wav").Length == 2, "Two WAVs");
            var live = new Scene();
            live.Channels[0].Device = sc.Channels[0].Device;
            live.Channels[0].Routes = 4;
            live.Channels[7].Device = "wav";
            using (var m = new Mixer(live))
            {
                m.Apply(null);
                Check(!m.Recording, "No automatic WAV");
                m.Apply(dir);
                var bus = m.Dsp[7];
                Thread.Sleep(280);
                live.Channels[0].Device = sc.Channels[1].Device;
                m.Apply(dir);
                live.Channels[2].Device = "file:" + Path.Combine(dir, "missing.wav");
                m.Apply(dir, retry: true);
                Check(m.Issue(2) != null && m.Recording && bus == m.Dsp[7], "Failed source isolated");
                live.Channels[2].Device = "";
                m.Apply(dir, retry: true);
                Thread.Sleep(320);
                Check(m.Error == null && bus == m.Dsp[7], "Refresh preserves output");
                m.Apply(null);
                Check(!m.Recording, "Stop only WAV");
            }
            using (var r = new AudioFileReader(Directory.GetFiles(dir, "MikeMixer*-3.wav").Single()))
            {
                var data = new float[96000]; int count = r.Read(data, 0, data.Length);
                int Cycles(int offset) => Enumerable.Range(1, 4800).Count(j =>
                    data[offset + j * 2] > 0 && data[offset + j * 2 - 2] <= 0);
                Check(count > 42000 && Math.Abs(Cycles(9600) - 44) <= 2 && Math.Abs(Cycles(count - 14400) - 120) <= 2,
                    "Live swap 440 to 1200 Hz in one WAV");
            }
            using (var en = new MMDeviceEnumerator())
            {
                using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var benchmark = new Scene { Ms = 10 };
                string path = Path.Combine(dir, "bench.wav");
                using (var w = new WaveFileWriter(path, Mixer.Format)) { var t = Tone(440, 48000 * 6); w.WriteSamples(t, 0, t.Length); }
                for (int i = 0; i < 5; i++)
                {
                    benchmark.Channels[i].Device = "file:" + path; benchmark.Channels[i].Routes = 1;
                }
                benchmark.Channels[5].Device = dev.ID; benchmark.Channels[5].Gain = -60;
                foreach (var channel in benchmark.Channels)
                    for (int j = 0; j < 6; j++) channel.Bands[j] = channel.Bands[j] with { Db = -1 };
                using var m = new Mixer(benchmark);
                m.Start(); Thread.Sleep(700);
                using var proc = Process.GetCurrentProcess();
                var start = proc.TotalProcessorTime;
                var timer = Stopwatch.StartNew(); Thread.Sleep(4000); proc.Refresh();
                var cpu = (proc.TotalProcessorTime - start).TotalMilliseconds / timer.Elapsed.TotalMilliseconds * 100;
                log.WriteLine($"5x1, 6 EQ per channel, 10ms: CPU {cpu:F2}% of one logical core, {cpu / Environment.ProcessorCount:F2}% total ({Environment.ProcessorCount}), RAM {proc.WorkingSet64 / 1048576} MiB, drops {m.Drops}");
                Check(m.Error == null && m.Dsp.Take(5).All(x => x.Meter > 0), "Benchmark " + m.Error);
            }
            foreach (var file in Directory.GetFiles(dir, "*.wav")) File.Delete(file);
            Directory.Delete(dir);
            sc = new Scene(); sc.Channels[0].Device = "app:" + Environment.ProcessId;
            using (var m = new Mixer(sc))
            {
                m.Start(); SpinWait.SpinUntil(() => m.Ready == 1 || m.Error != null, 6000);
                Check(m.Ready == 1, "Process loopback " + m.Error);
            }
            using (var en = new MMDeviceEnumerator())
            {
                using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                sc = new Scene { Ms = 10 }; sc.Channels[5].Device = dev.ID;
                using var m = new Mixer(sc); m.Start(); Thread.Sleep(400); Check(m.Error == null, "Silent WASAPI render " + m.Error);
            }
            using (var en = new MMDeviceEnumerator())
            {
                using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                sc = new Scene { Ms = 10 }; sc.Channels[0].Device = "app:" + Environment.ProcessId; sc.Channels[1].Device = dev.ID;
                using var m = new Mixer(sc); m.Start(); SpinWait.SpinUntil(() => m.Ready == 1 || m.Error != null, 6000);
                using var player = new WasapiOut(dev, AudioClientShareMode.Shared, true, 10);
                var wave = new NAudio.Wave.SampleProviders.SignalGenerator(48000, 2) { Gain = .00001, Frequency = 330 };
                player.Init(wave.ToWaveProvider()); var latency = Stopwatch.StartNew(); player.Play(); SpinWait.SpinUntil(() => m.Dsp[0].Meter > 0, 1000);
                log.WriteLine("Play to process peak (ms) " + latency.Elapsed.TotalMilliseconds); Thread.Sleep(500); player.Stop();
                Check(m.Error == null, "10ms capture " + m.Error);
                Check(m.Dsp[0].Meter > 0, "Process signal peak " + m.Dsp[0].Meter);
                log.WriteLine("Endpoint peak " + m.Dsp[1].Meter);
            }
            using (var desk = new Desk())
            {
                desk.Opacity = 0; desk.ShowInTaskbar = false; desk.Show(); Application.DoEvents();
                var panels = desk.Controls.OfType<Panel>().ToArray();
                var original = panels.Select(p => p.Bounds).ToArray();
                var initial = desk.ClientSize;
                foreach (var size in new[] { new Size(1044, 722), new Size(1540, 1094), initial })
                {
                    desk.ClientSize = size;
                    Application.DoEvents();
                    Check(panels.Length == 10 && panels.All(p => p.Controls.OfType<Button>().All(b => p.ClientRectangle.Contains(b.Bounds))), "Desk buttons");
                    Check(desk.ClientSize.Width - panels[4].Right is > 0 and < 40 &&
                          desk.ClientSize.Height - panels[9].Bottom is > 0 and < 130, "Desk margins " + desk.ClientSize);
                }
                Check(original.SequenceEqual(panels.Select(p => p.Bounds)), "Desk restore");
                using var bmp = new Bitmap(desk.Width, desk.Height);
                desk.DrawToBitmap(bmp, new Rectangle(0, 0, desk.Width, desk.Height)); bmp.Save("desk.png");
            }
            var ps = Process.GetCurrentProcess();
            var dsp = new Processor(); c = new Channel(); foreach (int j in Enumerable.Range(0, 6)) c.Bands[j] = c.Bands[j] with { Db = -2 };
            var sw = Stopwatch.StartNew(); var block = Tone(300, 480); var work = new float[960];
            for (int j = 0; j < 10000; j++) { block.CopyTo(work, 0); dsp.Run(work, c); }
            log.WriteLine($"DSP 10 channels x 10s: {sw.ElapsedMilliseconds}ms, process {ps.WorkingSet64 / 1048576} MiB");
            log.WriteLine("OK");
        }
        catch (Exception e) { log.WriteLine(e); Environment.ExitCode = 1; }
    }
}
