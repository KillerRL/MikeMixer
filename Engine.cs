using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.InteropServices;
using System.Diagnostics;

sealed class MonitorCapture(MMDevice d, int ms) : WasapiCapture(d, true, ms)
{
    protected override AudioClientStreamFlags GetAudioClientStreamFlags() => base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
}
sealed class Mixer(Scene scene) : IDisposable
{
    public static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public readonly Processor[] Dsp = Enumerable.Range(0, 10).Select(_ => new Processor()).ToArray();
    public int Drops, Ready;
    // Diagnostic for crackles: late callbacks and empty queues, written to audio.log.
    sealed class Gap
    {
        long last;
        public int Late, Max;
        public void Tick()
        {
            long now = Stopwatch.GetTimestamp();
            int ms = last == 0 ? 0 : (int)Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
            last = now;
            if (ms <= 25) return;
            Late++; if (ms > Max) Max = ms;
        }
    }
    readonly Gap[] gaps = Enumerable.Range(0, 10).Select(_ => new Gap()).ToArray();
    System.Threading.Timer? diagnostic;
    string logged = "";
    readonly long started = Stopwatch.GetTimestamp();
    void Log()
    {
        var line = string.Join(" ", gaps.Select((g, i) => g.Late == 0 ? "" : $"{(i < 5 ? "in" : "out")}{i % 5}:late={g.Late},max={g.Max}ms").Where(t => t != ""))
            + " " + string.Join(" ", outputs.Select((o, i) => o == null || o.Starved == 0 ? "" : $"out{i}:empty={o.Starved}").Where(t => t != ""))
            + $" drops={Drops}";
        if (line == logged) return;
        logged = line;
        // Per bus: drops and frames/s asked by the device versus supplied per source (clock drift shows here).
        double seconds = Stopwatch.GetElapsedTime(started).TotalSeconds;
        line += string.Concat(outputs.Select((o, i) => o == null ? "" :
            $" | bus{i}: drop={o.Dropped} read={o.Taken / 2 / seconds:F0}/s in={o.Rates(seconds)}"));
        try
        {
            AppendLog(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MikeMixer", "audio.log"),
                $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    // Keeps the current log plus one previous file.
    internal static void AppendLog(string path, string text, long max = 5 << 20)
    {
        if (new FileInfo(path) is { Exists: true } log && log.Length >= max) File.Move(path, path + ".old", true);
        File.AppendAllText(path, text);
    }
    readonly StreamSlot?[] slots = new StreamSlot?[10];
    public IReadOnlyDictionary<string,string>? UsbRender { get; set; }
    public int FastOutputs => slots.Count(s => s is { Fast: true, Error: null });
    public bool Fast(int index) => slots[index] is { Fast: true, Error: null };
    public int OutputDrops(int index) => outputs[index]?.Dropped ?? 0;
    public bool HasRoute()
    {
        for (int i = 0; i < 5; i++)
            if (slots[i] is { Error: null })
                for (int j = 0; j < 5; j++)
                    if ((scene.Channels[i].Routes & (1 << j)) != 0 && slots[j + 5] is { Error: null }) return true;
        return false;
    }
    MMDevice Resolve(string key, DataFlow flow) =>
        UsbRender != null && UsbRender.TryGetValue(key, out var id)
            ? devices.GetDevice(id) : VirtualAudio.Resolve(devices, key, flow);
    public string? Error => slots.FirstOrDefault(s => s?.Error != null)?.Error;
    public string? Issue(int index) => slots[index]?.Error;
    public bool Recording => slots.Any(s => s?.Key == "wav" && s.Error == null);
    readonly Output?[] outputs = new Output?[5];
    readonly MMDeviceEnumerator devices = new();
    // NAudio's WASAPI threads run at normal priority; register them with MMCSS once.
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristics(string task, ref int index);
    [ThreadStatic] static bool boosted;
    static void Boost()
    {
        if (boosted) return;
        boosted = true;
        int index = 0;
        AvSetMmThreadCharacteristics("Pro Audio", ref index); // Windows releases it when the thread ends
    }
    delegate void Push(IntPtr data, int count);
    [DllImport("MikeLoop.dll")] static extern int CaptureApp(int pid, IntPtr stop, Push push, int ms);

    // File playback has no audio device clock. A coarse Windows timer can
    // wake later than a whole 10 ms packet, starving the recording worker.
    sealed class FileTimer : IDisposable
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        readonly bool active = timeBeginPeriod(1) == 0;
        public void Dispose() { if (active) timeEndPeriod(1); }
    }

    // Each slot owns only its own stream. Disconnecting a source must not close
    // the other endpoints or split a WAV being written by an unrelated bus.
    sealed class StreamSlot(string key, int ms) : IDisposable
    {
        public readonly string Key = key;
        public readonly int Ms = ms;
        public readonly ManualResetEvent Stop = new(false);
        public bool Fast, Requested;
        public volatile string? Error;
        public volatile bool Closing;
        readonly Stack<IDisposable> resources = [];
        Thread? thread;
        public T Keep<T>(T item) where T : IDisposable { resources.Push(item); return item; }
        public void Worker(ThreadStart work)
        {
            thread = new Thread(() => { try { work(); } catch (Exception e) { Error = e.Message; } }) { IsBackground = true };
            thread.Start();
        }
        public void Dispose()
        {
            if (Closing) return;
            Closing = true;
            Stop.Set();
            thread?.Join();
            while (resources.TryPop(out var r)) try { r.Dispose(); } catch (Exception e) { Error = e.Message; }
            Stop.Dispose();
        }
    }
    // Each cable is captured after its own Windows volume. The default one is therefore already
    // attenuated; the others get the same gain here so the Windows slider moves the whole mix.
    sealed record MasterVolume(string Key, float Gain);
    volatile MasterVolume? master;
    System.Threading.Timer? masterTimer;
    int readingMaster, masterReads;
    string? masterKey;
    float masterLevel;
    readonly float[] masterApplied = [1, 1, 1, 1, 1];
    readonly float[][] masterBuffers = [[], [], [], [], []];
    public bool MasterActive => master != null;
    internal void SetMaster(string? key, float gain) => master = key == null ? null : new(key, gain);
    void ReadMaster()
    {
        if (!scene.WindowsMaster) { SetMaster(null, 1); return; }
        if (Interlocked.Exchange(ref readingMaster, 1) == 1) return;
        try
        {
            using var en = new MMDeviceEnumerator();
            using var device = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            // Compare ids: reading a device name takes about 60 ms, too slow for this loop.
            string id = device.ID;
            if (UsbRender?.FirstOrDefault(cable => cable.Value == id).Key is not string key) { SetMaster(null, 1); return; }
            var volume = device.AudioEndpointVolume;
            // The other cables sit at 100%. Carry the level over when one of them becomes the default.
            if (masterKey != null && masterKey != key) volume.MasterVolumeLevelScalar = masterLevel;
            masterKey = key;
            masterLevel = volume.MasterVolumeLevelScalar;
            SetMaster(key, volume.Mute || masterLevel == 0 ? 0 : Processor.Amp(volume.MasterVolumeLevel));
            if (masterReads++ % 5 == 0) FillCables(en, key);
        }
        catch (COMException) { } // device changing: keep the last level until the next read
        finally { Volatile.Write(ref readingMaster, 0); }
    }
    // A second Windows volume on a source cable would lower it out of sight: keep it at 100%.
    void FillCables(MMDeviceEnumerator en, string key)
    {
        foreach (var source in scene.Channels.Take(5).Select(c => c.Device).Distinct())
        {
            if (source == key || UsbRender?.TryGetValue(source, out var id) != true) continue;
            using var cable = en.GetDevice(id);
            if (cable.State != DeviceState.Active) continue;
            var volume = cable.AudioEndpointVolume;
            if (volume.MasterVolumeLevelScalar < .995f) volume.MasterVolumeLevelScalar = 1;
            if (volume.Mute) volume.Mute = false;
        }
    }
    internal float MasterGain(int input) => master is { } m && scene.Channels[input].Device != m.Key ? m.Gain : 1;
    // Ramp across the block so a volume step does not click.
    internal static void Ramp(ReadOnlySpan<float> source, Span<float> target, float from, float to)
    {
        for (int i = 0; i < source.Length; i++) target[i] = source[i] * (from + (to - from) * (i / 2 * 2 + 2) / source.Length);
    }
    public void Feed(int index, Span<float> data)
    {
        var channels = scene.Channels;
        Channel ch = channels[index];
        Dsp[index].Run(data, ch);
        if (!ch.Solo) for (int i = 0; i < 5; i++) if (channels[i].Solo && channels[i].Device != "") return;
        Span<float> monitored = data;
        float from = masterApplied[index], to = MasterGain(index);
        if (from != 1 || to != 1)
        {
            if (masterBuffers[index].Length < data.Length) masterBuffers[index] = new float[data.Length];
            monitored = masterBuffers[index].AsSpan(0, data.Length);
            Ramp(data, monitored, from, to);
            masterApplied[index] = to;
        }
        // Only what is heard follows the master: B1, B2 and WAV keep their level.
        for (int i = 0; i < 5; i++) if ((ch.Routes & (1 << i)) != 0)
            Volatile.Read(ref outputs[i])?.Send(index, i < 3 && channels[i + 5].Device != "wav" ? monitored : data);
    }
    void Input(int i, StreamSlot slot)
    {
        var key = slot.Key;
        var stop = slot.Stop;
        if (key.StartsWith("app:"))
        {
            var parts = key.Split(':');
            int pid = int.Parse(parts[1]);
            var proc = slot.Keep(Process.GetProcessById(pid));
            proc.Exited += (_, _) => { if (!slot.Closing) slot.Error = "Aplicativo encerrado. Atualize a lista para selecioná-lo de novo."; };
            proc.EnableRaisingEvents = true;
            if (proc.HasExited || (parts.Length > 2 && proc.StartTime.Ticks != long.Parse(parts[2]))) throw new Exception("Atualize a lista e selecione o aplicativo aberto.");
            slot.Worker(() =>
            {
                float[] samples = new float[96000];
                int hr = CaptureApp(pid, stop.SafeWaitHandle.DangerousGetHandle(), (ptr, n) =>
                {
                    if (n == 0) { Interlocked.Increment(ref Ready); return; }
                    if (n > samples.Length) { slot.Error = "Bloco de áudio muito grande"; return; }
                    if (ptr == IntPtr.Zero) Array.Clear(samples, 0, n); else Marshal.Copy(ptr, samples, 0, n);
                    Feed(i, samples.AsSpan(0, n));
                }, slot.Ms);
                if (hr < 0) slot.Error = $"Captura do aplicativo {pid} falhou (0x{hr:X8}).";
            });
        }
        else if (key.StartsWith("file:"))
        {
            var reader = slot.Keep(new AudioFileReader(key[5..]));
            NAudio.Wave.ISampleProvider src = reader;
            if (src.WaveFormat.Channels == 1) src = src.ToStereo();
            if (src.WaveFormat.Channels != 2) throw new Exception("Use um arquivo mono ou estéreo.");
            if (src.WaveFormat.SampleRate != 48000) src = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(src, 48000);
            slot.Worker(() =>
            {
                using var timer = new FileTimer();
                float[] block = new float[960];
                var clock = Stopwatch.StartNew();
                long due = 0;
                while (!stop.WaitOne((int)Math.Max(0, due - clock.ElapsedMilliseconds)))
                {
                    int n = src.Read(block, 0, block.Length);
                    if (n == 0) break;
                    Feed(i, block.AsSpan(0, n)); due += 10;
                }
            });
        }
        else
        {
            // Tap the shared render stream before the USB transfer for Main and Aux.
            var device = slot.Keep(Resolve(key, key.StartsWith("usb:") ? DataFlow.Render : DataFlow.Capture));
            WasapiCapture cap = slot.Keep(device.DataFlow == DataFlow.Render ? (WasapiCapture)new MonitorCapture(device, slot.Ms) : new WasapiCapture(device, true, slot.Ms));
            cap.WaveFormat = Format;
            cap.DataAvailable += (_, e) => { Boost(); gaps[i].Tick(); Feed(i, MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded))); };
            cap.RecordingStopped += (_, e) => { if (!slot.Closing) slot.Error = e.Exception?.Message ?? "Entrada desconectada"; };
            cap.StartRecording();
        }
    }
    void OpenOutput(int i, StreamSlot slot, string? directory)
    {
        var key = slot.Key;
        var stop = slot.Stop;
        var bus = new Output(this, scene, i);
        void Failed(string reason)
        {
            if (slot.Closing) return;
            slot.Error = reason;
            Interlocked.CompareExchange(ref outputs[i], null, bus);
        }
        if (key == "wav")
        {
            if (directory == null) throw new Exception("Selecione uma pasta para gravar.");
            string path = Path.Combine(directory, $"MikeMixer-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{i + 1}.wav");
            Volatile.Write(ref outputs[i], bus);
            var writer = slot.Keep(new WaveFileWriter(path, new WaveFormat(48000, 16, 2)));
            slot.Worker(() =>
            {
                var clock = Stopwatch.StartNew();
                long due = slot.Ms;
                float[] block = new float[960];
                while (!stop.WaitOne((int)Math.Max(0, due - clock.ElapsedMilliseconds)))
                {
                    bus.Read(block, 0, 960); writer.WriteSamples(block, 0, 960); due += 10;
                }
            });
        }
        else
        {
            var dev = slot.Keep(Resolve(key, DataFlow.Render));
            bool usb = key is "usb:B1" or "usb:B2";
            bool physical = slot.Requested && CanUseExclusive(dev);
            if (usb || physical)
            {
                var sink3 = slot.Keep(new ExclusiveOutput(dev.ID, bus, Failed, pcm16: !usb));
                if (sink3.Active)
                {
                    slot.Fast = true;
                    bus.LowLatency = physical;
                    Volatile.Write(ref outputs[i], bus);
                    return;
                }
            }
            var sink = slot.Keep(new WasapiOut(dev, AudioClientShareMode.Shared, true, slot.Ms));
            sink.PlaybackStopped += (_, e) => Failed(e.Exception?.Message ?? "Saída desconectada");
            sink.Init(bus.ToWaveProvider()); sink.Play();
            Volatile.Write(ref outputs[i], bus);
        }
    }

    static bool CanUseExclusive(MMDevice device)
    {
        // Do not bypass a software-only endpoint volume or mute control.
        try
        {
            var flags = device.AudioEndpointVolume.HardwareSupport;
            return ((int)flags & 3) == 3 && device.AudioClient.IsFormatSupported(
                AudioClientShareMode.Exclusive, new WaveFormat(48000, 16, 2));
        }
        catch (COMException) { return false; }
    }
    void CloseSlot(int i)
    {
        if (i >= 5) Volatile.Write(ref outputs[i - 5], null);
        slots[i]?.Dispose();
        slots[i] = null;
        if (i < 5) foreach (var bus in outputs) bus?.Clear(i);
        Dsp[i] = new Processor();
    }
    public void Start(string? directory = null) => Apply(directory, strict: true);

    public void Apply(string? directory, bool retry = false, bool strict = false)
    {
        diagnostic ??= new(_ => Log(), null, 1000, 1000);
        masterTimer ??= new(_ => ReadMaster(), null, 0, 100);
        var channels = scene.Channels;
        foreach (var dest in channels.Skip(5))
            if (dest.Device != "" && channels.Take(5).Any(c => c.Device == dest.Device))
                throw new InvalidOperationException("Escolha uma saída diferente da fonte para evitar retorno.");
        string Key(int i) => channels[i].Device == "wav" && directory == null && !strict ? "" : channels[i].Device;
        bool Requested(int i) => i is >= 5 and <= 7 && channels[i].Exclusive && Key(i).StartsWith("{");
        for (int i = 0; i < 10; i++)
        {
            if (slots[i] is not { } old) continue;
            bool bufferChanged = old.Ms != scene.Ms && old.Key != "wav" && !old.Key.StartsWith("file:") && !old.Fast;
            if (old.Key != Key(i) || old.Requested != Requested(i) || bufferChanged || (retry && old.Error != null)) CloseSlot(i);
        }
        for (int k = 0; k < 10; k++)
        {
            int i = (k + 5) % 10;
            var key = Key(i);
            if (key == "" || slots[i] != null) continue;
            var slot = slots[i] = new StreamSlot(key, scene.Ms) { Requested = Requested(i) };
            try
            {
                if (i < 5) Input(i, slot);
                else OpenOutput(i - 5, slot, directory);
            }
            catch (Exception ex)
            {
                if (i >= 5) Volatile.Write(ref outputs[i - 5], null);
                slot.Dispose();
                slot.Error = ex.HResult == unchecked((int)0x8889000A) ? "dispositivo ocupado" : ex.Message;
                if (strict) throw;
            }
        }
    }
    public void Dispose()
    {
        diagnostic?.Dispose();
        masterTimer?.Dispose();
        for (int i = 0; i < 10; i++) CloseSlot(i);
        devices.Dispose();
    }
    public class Output(Mixer engine, Scene cfg, int index) : ISampleProvider
    {
        public WaveFormat WaveFormat => Format;
        readonly QueueSamples[] queues = Enumerable.Range(0, 5).Select(_ => new QueueSamples()).ToArray();
        public volatile bool LowLatency;
        public int Dropped;
        public int Starved => queues.Sum(q => q.Starved);
        public long Taken;
        public string Rates(double seconds) => string.Join(",", queues.Select((q, i) => q.Written == 0 ? "" : $"{i}:{q.Written / 2 / seconds:F0}").Where(t => t != ""));
        public int PeakSamples => queues.Max(q => q.Peak);
        public void Clear(int source) => queues[source].Clear();
        public void Send(int source, ReadOnlySpan<float> data)
        {
            // 96 interleaved samples per ms. The third packet is headroom
            // for scheduling jitter, not a prebuffer. Fast readers start at 3 ms.
            // Shared readers need room for their first big read plus the 20 ms cushion.
            int limit = LowLatency ? 2880 : Math.Max(2880, cfg.Ms * 192) + 1920;
            if (queues[source].Write(data, Math.Max(data.Length, limit)))
            {
                Interlocked.Increment(ref Dropped);
                Interlocked.Increment(ref engine.Drops);
            }
        }
        public int Read(float[] buffer, int offset, int count)
        {
            Boost();
            engine.gaps[index + 5].Tick();
            Taken += count;
            var s = buffer.AsSpan(offset, count); s.Clear();
            foreach (var q in queues) q.Add(s, LowLatency);
            engine.Dsp[index + 5].Run(s, cfg.Channels[index + 5], true);
            // usbaudio2 may replay the preceding packet on completely silent buffers.
            // Keep the stream live with one 24-bit LSB well below the audible range.
            if (cfg.Channels[index + 5].Device.StartsWith("usb:") && !s.ContainsAnyExcept(0f))
                s.Fill(1f / 8388608);
            return count;
        }
    }
    // Bounded per-route ring. A late endpoint cannot block any other bus.
    class QueueSamples
    {
        readonly float[] buf = new float[32768];
        int read, size;
        public volatile int Peak;
        public volatile int Starved;
        public long Written;
        double level, carry;
        bool primed;
        public void Clear() { lock (buf) { size = read = 0; primed = false; level = carry = 0; } }
        public bool Write(ReadOnlySpan<float> src, int limit)
        {
            lock (buf)
            {
                Written += src.Length;
                limit = Math.Min(buf.Length, limit);
                int excess = Math.Max(0, size + src.Length - limit);
                int trim = Math.Min(size, excess);
                read = (read + trim) & 32767;
                size -= trim;
                src = src[(excess - trim)..];
                int at = (read + size) & 32767, first = Math.Min(src.Length, buf.Length - at);
                src[..first].CopyTo(buf.AsSpan(at)); src[first..].CopyTo(buf);
                size += src.Length;
                if (size > Peak) Peak = size;
                return excess > 0;
            }
        }
        public void Add(Span<float> dst, bool fast)
        {
            lock (buf)
            {
                if (size == 0) { if (primed) Starved++; primed = false; return; }
                // Reserve just one callback on the first short packet so a
                // 10 ms source can safely feed the 3 ms render clock.
                if (fast && !primed && dst.Length == 288 && size <= 960)
                {
                    primed = true;
                    return;
                }
                // Source and output run on different clocks: keep 20 ms in reserve
                // so a late capture packet does not leave a hole (crackle).
                if (!fast && !primed && size < dst.Length + 1920) return;
                primed = true;
                // A stalled Bluetooth callback can leave a permanent backlog.
                // Above a 10 ms source packet + 5 ms margin, catch up by one
                // stereo frame per 3 ms callback with a short crossfade.
                if (fast && dst.Length == 288 && size > 15 * 96)
                {
                    for (int j = 0; j < 288; j += 2)
                    {
                        int a = (read + j) & 32767, b = (a + 2) & 32767;
                        float t = j / 286f;
                        dst[j] += buf[a] + t * (buf[b] - buf[a]);
                        dst[j + 1] += buf[a + 1] + t * (buf[b + 1] - buf[a + 1]);
                    }
                    size -= 290;
                    read = (read + 290) & 32767;
                    return;
                }
                if (!fast)
                {
                    // Source and device clocks differ, so the queue slowly fills or drains. Play up to
                    // 0.5% faster or slower (10 ms deadband) instead of cutting a chunk, which crackles.
                    level += (size - dst.Length - 1920 - level) * .01;
                    double error = Math.Sign(level) * Math.Max(0, Math.Abs(level) - 960);
                    carry += dst.Length / 2 * Math.Clamp(error / 160000, -.005, .005);
                    int extra = (int)carry, frames = dst.Length / 2, take = frames + extra;
                    carry -= extra;
                    if (extra != 0 && take > 1 && (take + 1) * 2 <= size)
                    {
                        double step = (double)take / frames;
                        for (int j = 0; j < frames; j++)
                        {
                            double pos = j * step;
                            int k = (int)pos, a = (read + k * 2) & 32767, b = (a + 2) & 32767;
                            float t = (float)(pos - k);
                            dst[j * 2] += buf[a] + t * (buf[b] - buf[a]);
                            dst[j * 2 + 1] += buf[a + 1] + t * (buf[b + 1] - buf[a + 1]);
                        }
                        size -= take * 2; read = (read + take * 2) & 32767;
                        return;
                    }
                }
                int n = Math.Min(dst.Length, size);
                if (n < dst.Length) { primed = false; Starved++; } // ran dry: rebuild the reserve
                int first = Math.Min(n, buf.Length - read);
                for (int i = 0; i < first; i++) dst[i] += buf[read + i];
                for (int i = first; i < n; i++) dst[i] += buf[i - first];
                size -= n; read = (read + n) & 32767;
            }
        }
    }
}


