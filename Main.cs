using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;
using static PaintKit;

record Choice(string Id, string Caption)
{
    public override string ToString() => Caption;
}
partial class Desk : DarkForm
{
    static string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MikeMixer");
    static string config = Path.Combine(folder, "session.json");
    readonly Effects effects = new();
    Scene scene = new();
    Mixer? mixer;
    Rail[] rails = new Rail[10];
    List<Choice> inputs = [], outputs = [];
    readonly Button[] fastButtons = new Button[3];
    readonly ComboBox[] selectors = new ComboBox[10];
    readonly System.Windows.Forms.Timer refresh = new() { Interval = 500 };
    bool scanning, pending, live;
    Dictionary<string,string> usbRender = new();
    string? directory;
    Button record = null!;
    Label state = null!;
    string? warning;
    Label status = null!;
    ToolTip tips = new();
    System.Windows.Forms.Timer pulse = new() { Interval = 60 };
    public static string[] Names = ["A1", "A2", "A3", "B1", "B2"];
    public Desk()
    {
        Text = "MikeMixer   •   Mesa de áudio"; Font = F(); BackColor = bg; ForeColor = ink;
        InitializeDeskSize();
        Directory.CreateDirectory(folder);
        if (File.Exists(config)) try { scene = LoadScene(config); } catch { MessageBox.Show("Não foi possível ler a sessão anterior."); }
        effects.ProfileSaved += () => Save(config);
        SetDevices(Scan());
        DrawDesk();
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.F5) { e.Handled = true; RefreshDevices(); } };
        refresh.Tick += (_, _) => { refresh.Stop(); RefreshDevices(); };
        Activated += (_, _) => { if (live) ScheduleRefresh(); };
        SetupMenu();
        pulse.Tick += (_, _) =>
        {
            if (mixer == null) return;

            if (!Visible) return;
            for (int i = 0; i < 10; i++)
            {
                var p = mixer.Dsp[i]; var r = rails[i];
                float v = Math.Max(p.Meter, r.Level * .72f); p.Meter = 0;
                if (v < .0001f) v = 0;
                if (v != r.Level) { r.Level = v; r.Invalidate(); }
            }
            if (++volumeTicks % 5 == 0) RefreshVolumes();
            ShowStatus();
        };
        FormClosing += (_, e) => { if (e.Cancel) return; live = false; refresh.Stop(); Stop(); Save(config); };
        FormClosed += (_, _) => { refresh.Dispose(); pulse.Dispose(); tips.Dispose(); for (int i = 0; i < volumeDevices.Length; i++) CloseVolume(i); };
    }
    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (live && message.Msg == 0x219) ScheduleRefresh(); // WM_DEVICECHANGE
    }
    void ScheduleRefresh()
    {
        refresh.Stop();
        refresh.Start();
    }
    void ShowStatus()
    {
        if (mixer == null) return;
        var notice = warning;
        for (int i = 0; i < 10; i++)
        {
            if (mixer.Issue(i) is not string problem) continue;
            notice ??= (i < 5 ? $"Fonte {i + 1}" : Names[i - 5]) + " • " + problem;
        }
        for (int i = 5; i < 8; i++)
        {
            var button = fastButtons[i - 5];
            var channel = scene.Channels[i];
            button.Enabled = channel.Device.StartsWith("{");
            bool fallback = channel.Exclusive && button.Enabled && !mixer.Fast(i);
            Light(button, mixer.Fast(i) || fallback, fallback ? Color.Orange : mint);
            if (mixer.OutputDrops(i - 5) > 0 && !fallback && notice == null)
                notice = Names[i - 5] + " • " + mixer.OutputDrops(i - 5) + " descartes";
            if (fallback) notice ??= Names[i - 5] + " • exclusivo indisponível, usando compartilhado";
        }
        bool active = mixer.HasRoute();
        state.Text = mixer.Recording ? "●  GRAVANDO" : active ? "●  MIXAGEM ATIVA" : "●  MESA PRONTA";
        if (!active) notice ??= "Escolha uma fonte, um destino e a rota entre eles.";
        state.ForeColor = mixer.Recording ? red : mint;
        status.ForeColor = notice == null ? mint : Color.Orange;
        status.Text = $"48 kHz    •    {scene.Ms} ms solicitados    •    Saídas a 3 ms: {mixer.FastOutputs}    •    {mixer.Drops} descartes    {notice}";
        record.Visible = scene.Channels.Skip(5).Any(c => c.Device == "wav");
        record.Text = mixer.Recording ? "Finalizar WAV" : "Gravar WAV";
    }
    record Devices(List<Choice> Inputs, List<Choice> Outputs, Dictionary<string,string> Cables, Dictionary<string,string> Ports, Dictionary<string,string> Render);
    Dictionary<string, string> cables = new(), ports = new();
    void SetDevices(Devices snapshot)
    {
        inputs = snapshot.Inputs; outputs = snapshot.Outputs;
        cables = snapshot.Cables; ports = snapshot.Ports; usbRender = snapshot.Render;
    }
    async void RefreshDevices()
    {
        if (!live) return;
        if (scanning) { pending = true; return; }
        scanning = true;
        try
        {
            var snapshot = await Task.Run(Scan);
            if (!live || IsDisposed) return;
            SetDevices(snapshot);
            for (int i = 0; i < selectors.Length; i++)
                if (!selectors[i].DroppedDown) FillSelector(i);
            Apply(true);
        }
        catch (Exception e) { warning = e.Message; }
        finally
        {
            scanning = false;
            if (pending && live) { pending = false; ScheduleRefresh(); }
        }
    }
    static Devices Scan()
    {
        var cables = new Dictionary<string,string>();
        var ports = new Dictionary<string,string>();
        var render = new Dictionary<string,string>();
        List<Choice> inputs = [new("", "Sem fonte")];
        List<Choice> outputs = [new("", "Desligada"), new("wav", "●  Gravar WAV")];
        using var en = new MMDeviceEnumerator();
        var ids = new HashSet<int>();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active))
        {
            using (d)
            {
                if (d.DataFlow == DataFlow.Render)
                {
                    try
                    {
                        var list = d.AudioSessionManager.Sessions;
                        for (int j = 0; j < list.Count; j++) { using var session = list[j]; ids.Add((int)session.GetProcessID); }
                    }
                    catch (System.Runtime.InteropServices.COMException) { }
                }
                var usb = VirtualAudio.UsbKey(d);
                if ((usb ?? VirtualAudio.LegacyCable(d)) is string key)
                {
                    ports[d.ID] = key;
                    bool capture = d.DataFlow == DataFlow.Capture;
                    if (!capture && usb != null) render["usb:" + key] = d.ID;
                    // B2 can instead carry a third playback mix for OBS. The existing
                    // cable validation prevents using B2 as an output at the same time.
                    if (!capture && usb == "B2")
                    {
                        ports["usb:B2"] = key;
                        inputs.Add(new("usb:B2", "MikeMixer  /  B2 (retorno)"));
                    }
                    if (capture == (key == "Main" || key == "Aux"))
                    {
                        var id = usb != null ? "usb:" + key : d.ID;
                        ports[id] = key;
                        cables[key] = id;
                        (capture ? inputs : outputs).Add(new(id, "MikeMixer  /  " + key));
                    }
                    continue;
                }
                if (d.DataFlow == DataFlow.Capture) inputs.Add(new(d.ID, "Mic  /  " + d.FriendlyName));
                else
                {
                    outputs.Add(new(d.ID, d.FriendlyName)); inputs.Add(new(d.ID, "Som  /  " + d.FriendlyName));
                }
            }
        }
        var apps = new List<Choice>();
        foreach (var p in Process.GetProcesses())
        {
            using (p) try
                {
                    if (p.Id != Environment.ProcessId && p.Id > 0 && (ids.Contains(p.Id) || p.MainWindowHandle != IntPtr.Zero))
                        apps.Add(new("app:" + p.Id + ":" + p.StartTime.Ticks, "App  /  " + p.ProcessName + "  ·  " + p.Id));
                }
                catch { }
        }
        inputs.AddRange(apps.OrderBy(x => x.Caption));
        inputs.Add(new("open", "Abrir arquivo de áudio…"));
        return new(inputs, outputs, cables, ports, render);
    }
    void FillSelector(int i)
    {
        var box = selectors[i];
        var device = scene.Channels[i].Device;
        var list = i < 5 ? inputs : outputs;
        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.AddRange(list.ToArray());
            int index = list.FindIndex(z => z.Id == device);
            if (index < 0)
            {
                string label = device.StartsWith("file:") ? Path.GetFileName(device[5..]) :
                    device.StartsWith("usb:") ? device[4..] + " (ausente)" : "Indisponível • escolha outra fonte";
                index = box.Items.Add(new Choice(device, label));
            }
            box.SelectedIndex = index;
            tips.SetToolTip(box, ((Choice)box.SelectedItem!).Caption);
        }
        finally { box.EndUpdate(); }
    }
    void Select(Control parent, int i, int x, int y, int w)
    {
        var box = selectors[i] = Combo(parent, x, y, w);
        FillSelector(i);
        box.DropDownClosed += (_, _) => BeginInvoke(() => { if (!box.IsDisposed) FillSelector(i); });
        box.SelectionChangeCommitted += (_, _) =>
        {
            var c = scene.Channels[i];
            var pick = (Choice)box.SelectedItem!;
            string next = pick.Id;
            if (next == "open")
            {
                using var dlg = new OpenFileDialog { Filter = "Áudio|*.wav;*.mp3;*.aiff;*.m4a;*.wma;*.flac" };
                if (dlg.ShowDialog() != DialogResult.OK) { FillSelector(i); return; }
                next = "file:" + dlg.FileName;
            }
            string previous = c.Device;
            c.Device = next;
            try { ValidateScene(); }
            catch (Exception ex) { c.Device = previous; FillSelector(i); warning = ex.Message; return; }
            if (previous != next && i >= 5) c.Exclusive = false;
            FillSelector(i);
            Apply();
            ScheduleRefresh();
        };
    }
    void Slider(Control p, int i, int x, int y, int w)
    {
        Channel c = scene.Channels[i];
        var label = L(p, "", x + w + 5, y, 69, 33, ink, 9, true);
        void Gain(float v) { c.Gain = v; label.Text = v <= -60 ? "−∞ dB" : v.ToString("+0.0;-0.0;0.0") + " dB"; }
        rails[i] = Put(p, new Rail(c.Gain) { Changed = Gain }, x, y, w, 36);
        tips.SetToolTip(rails[i], "Arraste para ajustar. Clique duplo volta a 0 dB.");
        Gain(c.Gain);
    }
    void DrawDesk()
    {
        SuspendLayout();
        while (Controls.Count > 0) Controls[0].Dispose();

        L(this, "MikeMixer", 20, 10, 185, 48, ink, 23, true);
        L(this, "STEREO   /   48 kHz", 206, 21, 130, 28, mint, 9, true);
        B(this, "Cabos", 340, 20, 86, () => { if (VirtualAudio.Configure(scene, cables)) { DrawDesk(); Apply(); } });
        B(this, "Atualizar (F5)", 432, 20, 109, RefreshDevices);
        B(this, "Abrir cena", 547, 20, 90, Import);
        B(this, "Salvar cena", 643, 20, 103, Export);
        B(this, "Mixer do Windows", 752, 20, 150, () => Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }));
        Button options = null!;
        options = B(this, "Menu  ▾", 910, 20, 79, () => menu.Show(options, 0, options.Height));
        state = L(this, "●  MIXAGEM ATIVA", 994, 18, 146, 34, mint, 10, true);
        state.TextAlign = ContentAlignment.MiddleRight;
        tips.SetToolTip(state, "A mixagem liga ao abrir a mesa. Troque as fontes diretamente ou use F5 para procurar dispositivos.");
        L(this, "ENTRADAS     /     Selecione uma fonte e acenda os destinos abaixo", 20, 71, 560, 29, dim, 10, true);
        masterButton = B(this, "Volume do Windows", 730, 71, 140, () =>
        {
            scene.WindowsMaster = !scene.WindowsMaster;
            RefreshVolumes();
            if (live) Save(config);
        });
        tips.SetToolTip(masterButton, "Verde: o volume e as teclas do Windows controlam tudo o que sai em A1, A2 e A3, sem mexer no volume dos dispositivos. Laranja: a saída padrão do Windows não é um cabo MikeMixer.");
        VolumeControl(this, Master, "saída padrão", 878, 72, 206, 52);
        for (int j = 0; j < 5; j++)
        {
            int i = j; var c = scene.Channels[i];
            var p = Put(this, new Panel { BackColor = panel }, 20 + i * 226, 110, 216, 298);
            L(p, $"0{i + 1}", 10, 8, 32, 29, mint, 13, true);
            var title = Put(p, new TextBox { Text = c.Name == "" ? "Fonte " + (i + 1) : c.Name, PlaceholderText = "Fonte " + (i + 1), BackColor = panel, ForeColor = ink, BorderStyle = BorderStyle.None, Font = F(11, true) }, 48, 13, 155, 25);
            title.TextChanged += (_, _) => c.Name = title.Text;
            Select(p, i, 10, 48, 196);
            Slider(p, i, 10, 86, 130);
            VolumeControl(p, i, "entrada " + (i + 1), 78, 130, 78, 46, L(p, "Dispositivo", 12, 130, 66, 28, dim, 8));
            Toggle(p, "Mudo", 10, 175, 62, () => c.Mute, v => c.Mute = v, red);
            Toggle(p, "Solo", 77, 175, 59, () => c.Solo, v => c.Solo = v, blue);
            Toggle(p, "Mono", 141, 175, 65, () => c.Mono, v => c.Mono = v);
            B(p, "EQ   /   Dinâmica", 10, 213, 196, () => effects.Open(this, c, "Entrada " + (i + 1), input: true));
            for (int k = 0; k < 5; k++)
            {
                int mask = 1 << k;
                Toggle(p, Names[k], 10 + k * 40, 255, 36, () => (c.Routes & mask) != 0, v => c.Routes = v ? c.Routes | mask : c.Routes & ~mask, k < 3 ? mint : blue);
            }
        }
        L(this, "SAÍDAS     /     Dispositivos ou gravação WAV", 20, 421, 320, 34, dim, 10, true);
        L(this, "GANHO", 348, 428, 100, 22, dim, 8, true);
        L(this, "VOLUME DO DISPOSITIVO", 566, 428, 170, 22, dim, 8, true);
        L(this, "Buffer solicitado", 883, 422, 120, 29, dim);
        var ms = Combo(this, 1008, 425, 132); ms.Items.AddRange(["10 ms", "20 ms", "40 ms", "80 ms"]); ms.SelectedIndex = Array.IndexOf(new[] { 10, 20, 40, 80 }, scene.Ms);
        ms.SelectedIndexChanged += (_, _) => { scene.Ms = 10 << ms.SelectedIndex; Apply(); };
        for (int k = 0; k < 5; k++)
        {
            int i = k + 5; var c = scene.Channels[i];
            var p = Put(this, new Panel { BackColor = panel }, 20, 466 + k * 52, 1120, 48);
            L(p, Names[k], 12, 5, 42, 38, k < 3 ? mint : blue, 13, true);
            Select(p, i, 63, 12, 250); Slider(p, i, 322, 4, k < 3 ? 135 : 335);
            if (k < 3) VolumeControl(p, i, Names[k], 540, 10, 140, 50);
            if (k < 3)
            {
                var fast = fastButtons[k] = B(p, "3 ms", 739, 9, 72, () =>
                {
                    c.Exclusive = !c.Exclusive;
                    Apply();
                    if (live) Save(config);
                });
                tips.SetToolTip(fast, "WASAPI exclusivo • 48 kHz / 16 bits. Outros apps devem usar Main ou Aux. Laranja indica modo compartilhado.");
                fast.AccessibleName = Names[k] + " • WASAPI exclusivo 3 ms";
            }
            Toggle(p, "Mudo", 820, 9, 75, () => c.Mute, v => c.Mute = v, red);
            Toggle(p, "Mono", 902, 9, 75, () => c.Mono, v => c.Mono = v);
            B(p, "EQ   /   Dinâmica", 984, 9, 125, () => effects.Open(this, c, Names[i - 5]));
        }
        status = L(this, "Preparando áudio…", 20, 732, 980, 26, mint, 9, true);
        record = B(this, "Gravar WAV", 1008, 727, 132, ToggleRecording);
        record.Visible = false;
        L(this, "Troque as fontes diretamente. F5 procura dispositivos e tenta reconectar canais indisponíveis. Use fones ao monitorar microfones.", 20, 760, 1120, 26, dim);
        RefreshVolumes();
        CaptureDeskLayout();
        ResumeLayout();
    }
    void ToggleRecording()
    {
        if (mixer?.Recording == true) directory = null;
        else
        {
            using var dlg = new FolderBrowserDialog { Description = "Pasta para as gravações" };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            directory = dlg.SelectedPath;
        }
        Apply(true);
    }
    void ValidateScene(Scene? candidate = null)
    {
        var channels = (candidate ?? scene).Channels;
        VirtualAudio.Validate(channels, ports);
        if (channels.Take(5).Any(src => src.Device != "" && channels.Skip(5).Any(dst => dst.Device == src.Device)))
            throw new InvalidOperationException("Escolha uma saída diferente da fonte para evitar retorno.");
    }
    void Start()
    {
        live = true;
        mixer = new Mixer(scene);
        Apply();
        pulse.Start();
    }
    void Apply(bool retry = false)
    {
        if (mixer == null) return;
        warning = null;
        if (!scene.Channels.Skip(5).Any(c => c.Device == "wav")) directory = null;
        try { ValidateScene(); mixer.UsbRender = usbRender; mixer.Apply(directory, retry); }
        catch (Exception e) { warning = e.Message; }
        ShowStatus();
    }
    void Stop()
    {
        pulse.Stop(); mixer?.Dispose(); mixer = null;
        directory = null;
    }
    internal static Scene LoadScene(string path) => ReadScene(File.ReadAllText(path));
    internal static Scene ReadScene(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Channels", out _)) throw new InvalidDataException("Arquivo de cena inválido.");
        var s = doc.RootElement.Deserialize<Scene>()!;
        if (s.Ms is not (10 or 20 or 40 or 80) || s.Channels is not { Length: 10 }) throw new InvalidDataException();
        foreach (var c in s.Channels)
        {
            if (c?.Device == null || c.Name == null) throw new InvalidDataException();
            if (c.Device.StartsWith("app:")) c.Device = "";
            if (c.DeepIntensity is < 0 or > 100 || !Channel.ValidCurve(c.Bands) || c.EqProfiles is not { Length: 4 } ||
                c.EqProfiles.Any(profile => profile != null && !Channel.ValidCurve(profile)) ||
                c.Gain is < -60 or > 12 || c.Pan is < -100 or > 100 || c.Gate is < -80 or > 0 || c.Comp is < -40 or > 0 ||
                c.GateDamping is < -100 or > 0 || c.GateSidechain is < 0 or > 4000 ||
                c.GateAttack is < 0 or > 1000 || c.GateHold is < 0 or > 5000 || c.GateRelease is < 0 or > 5000) throw new InvalidDataException();
        }
        return s;
    }
    void Import()
    {
        using var dlg = new OpenFileDialog { Filter = "Cena MikeMixer|*.json" };
        if (dlg.ShowDialog() == DialogResult.OK) try { var next = LoadScene(dlg.FileName); effects.CloseAll(); Stop(); scene = next; DrawDesk(); Start(); } catch (Exception e) { MessageBox.Show(e.Message); }
    }
    void Save(string path)
    {
        try { File.WriteAllText(path, JsonSerializer.Serialize(scene, new JsonSerializerOptions { WriteIndented = true })); } catch (Exception e) { MessageBox.Show(e.Message); }
    }
    void Export()
    {
        using var dlg = new SaveFileDialog { Filter = "Cena MikeMixer|*.json" };
        if (dlg.ShowDialog() == DialogResult.OK) Save(dlg.FileName);
    }
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length > 0 && args[0] == "--test") { Tests.Run(); return; }
        using var instance = new Mutex(true, @"Local\MikeMixer.UsbDesk", out bool first);
        using var restore = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MikeMixer.ShowDesk");
        if (!first)
        {
            if (args.Length == 0) restore.Set();
            else if (!args.Contains("--tray") && !args.Contains("--start")) Environment.ExitCode = 3;
            return;
        }
        // Audio must win against ordinary CPU load, otherwise buffers underrun (crackles).
        using (var self = System.Diagnostics.Process.GetCurrentProcess())
        {
            self.PriorityClass = System.Diagnostics.ProcessPriorityClass.High;
            PowerThrottling.Disable(self.Handle);
        }
        using var bridge = new UsbBridge();
        try { bridge.Start(); }
        catch (Exception e)
        {
            bridge.Dispose();
            if (args.Contains("--test-cables") || args.Contains("--bench")) { File.WriteAllText("usb-error.log", e.Message); Environment.ExitCode = 2; return; }
            MessageBox.Show(e.Message, "Cabos USB indisponíveis");
        }
        if (args.Contains("--bench")) { Environment.ExitCode = LatencyTest.Run(); return; }
        if (args.Length > 0 && args[0] == "--test-cables") { Environment.ExitCode = CableTest.Run(); return; }
        using var relief = new CpuRelief();
        relief.Start();
        using var desk = new Desk();
        desk.RunDesk(args.Contains("--tray"), restore);
    }
}

static class PowerThrottling
{
    const int ProcessPowerThrottling = 4;
    const uint ExecutionSpeed = 0x1;
    const uint IgnoreTimerResolution = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessInformation(IntPtr hProcess, int processInformationClass, ref PROCESS_POWER_THROTTLING_STATE processInformation, int processInformationSize);

    public static void Disable(IntPtr processHandle)
    {
        var state = new PROCESS_POWER_THROTTLING_STATE
        {
            Version = 1,
            ControlMask = ExecutionSpeed | IgnoreTimerResolution,
            StateMask = 0
        };
        if (!SetProcessInformation(processHandle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
        {
            state.ControlMask = ExecutionSpeed;
            SetProcessInformation(processHandle, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
    }
}
