using System.Drawing.Drawing2D;
using static PaintKit;
static class PaintKit
{
    public static Color bg = Color.FromArgb(15, 19, 26), panel = Color.FromArgb(27, 33, 44), soft = Color.FromArgb(42, 51, 66), ink = Color.FromArgb(233, 240, 249), dim = Color.FromArgb(163, 179, 199), mint = Color.FromArgb(76, 226, 188), blue = Color.FromArgb(124, 178, 255), red = Color.FromArgb(255, 124, 130);
    public static Font F(float size = 9, bool bold = false) => new("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
    public static T Put<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
    {
        c.SetBounds(x, y, w, h); parent.Controls.Add(c); return c;
    }
    public static Label L(Control p, string s, int x, int y, int w, int h, Color? color = null, float size = 9, bool bold = false) => Put(p, new Label { Text = s, ForeColor = color ?? ink, Font = F(size, bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, x, y, w, h);
    public static Button B(Control p, string s, int x, int y, int w, Action action, int h = 30)
    {
        var b = Put(p, new Button { Text = s, FlatStyle = FlatStyle.Flat, BackColor = soft, ForeColor = ink, Cursor = Cursors.Hand, Font = F(9, true), UseVisualStyleBackColor = false }, x, y, w, h);
        b.FlatAppearance.BorderSize = 0; b.Click += (_, _) => action(); return b;
    }
    public static void Light(Button b, bool on, Color? color = null) { b.BackColor = on ? color ?? mint : soft; b.ForeColor = on ? bg : ink; }
    public static Button Toggle(Control p, string s, int x, int y, int w, Func<bool> get, Action<bool> set, Color? color = null)
    {
        Button b = null!; b = B(p, s, x, y, w, () => { set(!get()); Light(b, get(), color); }); Light(b, get(), color); return b;
    }
    public static ComboBox Combo(Control p, int x, int y, int w) => Put(p, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = soft, ForeColor = ink, FlatStyle = FlatStyle.Flat, DropDownWidth = Math.Max(w, 350), MaxDropDownItems = 18 }, x, y, w, 26);
    public static Form Window(string title, int w, int h) => new DarkForm { Text = title, Font = F(), BackColor = bg, ForeColor = ink, ClientSize = new(w, h), StartPosition = FormStartPosition.CenterScreen, AutoScroll = true };
}
class Rail : Control
{
    public float Value { get; set; }
    public float Level;
    public Action<float>? Changed;
    public Rail(float value)
    {
        Value = value; DoubleBuffered = ResizeRedraw = true; Cursor = Cursors.Hand;
        MouseDown += (_, e) => MoveTo(e.X);
        MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) MoveTo(e.X); };
        DoubleClick += (_, _) => Set(0);
        MouseWheel += (_, e) => Set(Value + Math.Sign(e.Delta));
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Add) Set(Value + 1); if (e.KeyCode == Keys.Subtract) Set(Value - 1); };
    }
    void MoveTo(int x) => Set(MathF.Round(((x - 6f) / (Width - 12) * 72 - 60) * 10) / 10);
    void Set(float v) { Value = Math.Clamp(v, -60, 12); Changed?.Invoke(Value); Invalidate(); Update(); } // paint now: mouse moves outrun WM_PAINT
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int Pos(float db) => 6 + (int)((Width - 12) * Math.Clamp((db + 60) / 72, 0, 1));
        using var track = new SolidBrush(soft); using var active = new SolidBrush(mint);
        int y = Height / 2;
        g.FillRectangle(track, 6, y - 2, Width - 12, 4); g.FillRectangle(active, 6, y - 2, Pos(Value) - 6, 4);
        g.DrawLine(Pens.Gray, Pos(0), y - 10, Pos(0), y + 10);
        g.FillRectangle(Brushes.WhiteSmoke, Pos(Value) - 4, y - 8, 8, 16);
        g.FillRectangle(track, 6, Height - 5, Width - 12, 4);
        g.FillRectangle(Level >= 1 ? Brushes.Salmon : active, 6, Height - 5, Pos(20 * MathF.Log10(Math.Max(Level, .001f))) - 6, 4);
    }
}
class Curve(Channel ch) : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using var grid = new Pen(soft); using var line = new Pen(ch.Eq ? mint : dim, 2);
        for (int i = 0; i <= 6; i++) g.DrawLine(grid, 0, i * Height / 6, Width, i * Height / 6);
        foreach (int hz in new[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 })
        {
            int x = (int)(Math.Log10(hz / 20d) / 3 * (Width - 30));
            g.DrawLine(grid, x, 0, x, Height); g.DrawString(hz >= 1000 ? hz / 1000 + "k" : hz.ToString(), Font, Brushes.LightGray, x, Height - 20);
        }
        var filters = new Processor.Peak[6];
        for (int i = 0; i < 6; i++) filters[i].Setup(ch.Bands[i]);
        float prev = Height / 2;
        for (int x = 0; x <= Width - 30; x += 2)
        {
            double w = 2 * Math.PI * 20 * Math.Pow(1000, x / (Width - 30d)) / 48000, sum = 0;
            foreach (var filter in filters) sum += filter.Response(w);
            float y = Height / 2 - (float)sum * Height / 48;
            if (x > 0) g.DrawLine(line, x - 2, prev, x, y); prev = y;
        }
    }
}
sealed class Effects
{
    readonly Dictionary<Channel, Form> editors = new();
    Band[]? copied;
    string source = "";
    event Action? Copied;
    public event Action? ProfileSaved;

    public void CloseAll()
    {
        foreach (var editor in editors.Values.ToArray()) editor.Close();
    }

    public Form Open(Form owner, Channel c, string name, bool input = false)
    {
        if (editors.TryGetValue(c, out var existing))
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Activate();
            return existing;
        }
        var win = Window("Processamento • " + name, 650, input ? 762 : 693);
        win.ShowInTaskbar = false;
        win.Icon = owner.Icon;
        win.Opacity = owner.Opacity;
        win.StartPosition = FormStartPosition.WindowsDefaultLocation;
        editors.Add(c, win);
        L(win, "EQ paramétrico", 22, 12, 185, 38, ink, 16, true);
        var graph = Put(win, new Curve(c) { BackColor = panel }, 22, 62, 606, 165);
        Toggle(win, "EQ", 551, 17, 77, () => c.Eq, v => { c.Eq = v; graph.Invalidate(); });
        Label hint = null!;
        Button save = null!;
        bool saving = false;
        var profiles = new Button[4];
        int selected = Array.FindIndex(c.EqProfiles, curve => curve != null && curve.SequenceEqual(c.Bands));
        bool updating = false;
        List<NumericUpDown> knobs = [];
        void Knob(int x, int y, float min, float max, float value, Action<float> set, int decimals = 0)
        {
            var n = Put(win, new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, DecimalPlaces = decimals, Increment = decimals == 0 ? 1 : .1m, Value = (decimal)value, BackColor = soft, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle }, x, y, 108, 26);
            knobs.Add(n); n.ValueChanged += (_, _) => { if (updating) return; set((float)n.Value); if (y < 450) RefreshProfiles(); graph.Invalidate(); };
        }
        string[] labels = ["BANDA", "FREQUÊNCIA • Hz", "GANHO • dB", "FATOR Q"];
        for (int i = 0; i < 4; i++) L(win, labels[i], 24 + i * 146, 235, 140, 25, dim, 8, true);
        List<ComboBox> modes = [];
        for (int j = 0; j < 6; j++)
        {
            int i = j, y = 265 + i * 30; var b = c.Bands[i];
            var mode = Combo(win, 24, y, 125); modes.Add(mode);
            mode.Items.AddRange(["Pico", "Passa-altas", "Passa-baixas"]);
            mode.SelectedIndex = b.Kind;
            Knob(170, y, 20, 20000, b.Hz, v => c.Bands[i] = c.Bands[i] with { Hz = v }, 2);
            Knob(316, y, -18, 18, b.Db, v => c.Bands[i] = c.Bands[i] with { Db = v }, 2);
            Knob(462, y, .1f, Channel.MaxQ, b.Q, v => c.Bands[i] = c.Bands[i] with { Q = v }, 3);
            var db = knobs[3 * i + 1]; db.Enabled = b.Kind == 0;
            mode.SelectedIndexChanged += (_, _) => { if (updating) return; c.Bands[i] = c.Bands[i] with { Kind = mode.SelectedIndex }; db.Enabled = mode.SelectedIndex == 0; RefreshProfiles(); graph.Invalidate(); };
        }
        Band[]? previous = null;
        var note = L(win, "", 22, 606, 480, 31, mint);
        Button undo = null!;
        undo = B(win, "Desfazer", 512, 606, 116, () =>
        {
            if (previous != null) Replace(previous, "Curva anterior restaurada.", false);
        });
        undo.Enabled = false;
        void Replace(Band[] bands, string message, bool remember = true)
        {
            previous = remember ? c.Bands : null;
            // Band records are immutable. Swap the array once, without rounding
            // the DSP values through the numeric fields during a paste.
            c.Bands = [.. bands];
            updating = true;
            try
            {
                for (int i = 0; i < bands.Length; i++)
                {
                    var band = bands[i];
                    modes[i].SelectedIndex = band.Kind;
                    knobs[3 * i].Value = (decimal)band.Hz;
                    knobs[3 * i + 1].Value = (decimal)band.Db;
                    knobs[3 * i + 1].Enabled = band.Kind == 0;
                    knobs[3 * i + 2].Value = (decimal)band.Q;
                }
            }
            finally { updating = false; }
            undo.Enabled = previous != null;
            saving = false;
            RefreshProfiles();
            note.Text = message + (c.Eq ? "" : "  EQ desligado.");
            graph.Invalidate();
        }
        var copy = B(win, "Copiar curva", 208, 17, 108, () =>
        {
            copied = [.. c.Bands];
            source = name;
            Copied?.Invoke();
            note.Text = "Curva copiada. Abra outro EQ e clique em Colar curva.";
        });
        var paste = B(win, "Colar curva", 323, 17, 104, () =>
        {
            if (copied != null) Replace(copied, "Curva aplicada de " + source + ".");
        });
        B(win, "Zerar EQ", 434, 17, 105, () => Replace(Channel.Flat(), "Curva zerada."));
        void RefreshPaste()
        {
            paste.Enabled = copied != null;
            note.Text = copied == null ? "Copie as seis bandas para usar em outra entrada ou saída." : "Curva disponível • " + source;
        }
        RefreshPaste();
        Copied += RefreshPaste;
        win.Disposed += (_, _) => { Copied -= RefreshPaste; editors.Remove(c); };
        win.KeyPreview = true;
        win.KeyDown += (_, e) =>
        {
            if (e.Modifiers != (Keys.Control | Keys.Shift)) return;
            if (e.KeyCode == Keys.C) copy.PerformClick();
            else if (e.KeyCode == Keys.V) paste.PerformClick();
            else return;
            e.SuppressKeyPress = true;
        };
        string[] names = ["Balanço L / R", "Gate • dB  (−80 off)", "Comp. • dB  (0 off)"];
        for (int i = 0; i < 3; i++) L(win, names[i], 24 + i * 200, 458, 190, 26, blue);
        Knob(24, 490, -100, 100, c.Pan, v => c.Pan = (int)v);
        Knob(224, 490, -80, 0, c.Gate, v => c.Gate = v, 1);
        Knob(424, 490, -40, 0, c.Comp, v => c.Comp = (int)v);
        string[] gateLabels = ["Atenuação • dB", "Ataque • ms", "Espera • ms", "Retorno • ms", "Detector • Hz"];
        for (int i = 0; i < 5; i++) L(win, gateLabels[i], 24 + i * 122, 538, 120, 24, mint);
        Knob(24, 569, -100, 0, c.GateDamping, v => c.GateDamping = v, 1);
        Knob(146, 569, 0, 1000, c.GateAttack, v => c.GateAttack = v);
        Knob(268, 569, 0, 5000, c.GateHold, v => c.GateHold = v);
        Knob(390, 569, 0, 5000, c.GateRelease, v => c.GateRelease = v);
        Knob(512, 569, 0, 4000, c.GateSidechain, v => c.GateSidechain = v);
        // Leave the existing graph and controls at their original size.
        foreach (Control control in win.Controls)
            if (control.Top >= 62) control.Top += 44;
        L(win, "PERFIS", 22, 57, 63, 32, dim, 9, true);
        if (input)
        {
            L(win, "SUPRESSÃO DE RUÍDO", 22, 685, 185, 24, mint, 9, true);
            var model = Combo(win, 22, 714, 185);
            model.AccessibleName = "Supressão de ruído";
            model.Items.AddRange(["Desligada", "RNNoise", "DeepFilterNet 3"]);
            model.SelectedIndex = !c.NoiseSuppression ? 0 : c.DeepFilter ? 2 : 1;
            var strong = Toggle(win, "Modo forte", 220, 712, 145, () => c.StrongSuppression,
                enabled => { c.StrongSuppression = enabled; ProfileSaved?.Invoke(); });
            var level = L(win, "INTENSIDADE (%)", 220, 685, 150, 24, mint, 9, true);
            var amount = Put(win, new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 5,
                Value = c.DeepIntensity, AccessibleName = "Intensidade (%)", BackColor = soft,
                ForeColor = ink, BorderStyle = BorderStyle.FixedSingle }, 220, 714, 145, 26);
            amount.ValueChanged += (_, _) => { c.DeepIntensity = (int)amount.Value; ProfileSaved?.Invoke(); };
            var status = L(win, "", 378, 712, 250, 30, dim);
            void UpdateStatus() => status.Text = model.SelectedIndex switch
            {
                2 => c.DeepStatus ?? "Aguardando áudio",
                1 => c.StrongSuppression ? "Mono  •  +31 ms" : "Mono  •  +20 ms",
                _ => "Sem filtro de ruído"
            };
            void ShowModel()
            {
                strong.Visible = model.SelectedIndex == 1;
                amount.Visible = level.Visible = model.SelectedIndex == 2;
                UpdateStatus();
            }
            model.SelectedIndexChanged += (_, _) =>
            {
                c.DeepFilter = model.SelectedIndex == 2;
                c.NoiseSuppression = model.SelectedIndex != 0;
                ShowModel();
                ProfileSaved?.Invoke();
            };
            ShowModel();
            var poll = new System.Windows.Forms.Timer { Interval = 300 };
            poll.Tick += (_, _) => UpdateStatus();
            win.Disposed += (_, _) => poll.Dispose();
            poll.Start();
        }
        hint = L(win, "", 414, 57, 214, 32, dim);
        save = B(win, "Salvar em…", 296, 57, 108, () =>
        {
            saving = !saving;
            RefreshProfiles();
        }, 32);
        void RefreshProfiles()
        {
            save.Text = saving ? "Cancelar" : "Salvar em…";
            Light(save, saving, blue);
            if (selected < 0 || !c.EqProfiles[selected]!.SequenceEqual(c.Bands))
            {
                int match = Array.FindIndex(c.EqProfiles, curve => curve != null && curve.SequenceEqual(c.Bands));
                if (match >= 0) selected = match;
            }
            bool matches = selected >= 0 && c.EqProfiles[selected]!.SequenceEqual(c.Bands);
            hint.Text = saving ? "Escolha um número para salvar" :
                matches ? $"Perfil {selected + 1} em uso" :
                selected >= 0 ? $"Perfil {selected + 1} modificado" : "Curva personalizada";
            for (int j = 0; j < profiles.Length; j++)
            {
                var button = profiles[j];
                bool filled = c.EqProfiles[j] != null;
                button.Enabled = saving || filled;
                Light(button, !saving && matches && j == selected);
                if (saving || !matches || j != selected) button.ForeColor = filled ? blue : dim;
                button.AccessibleName = $"Perfil {j + 1}" + (filled ? "" : " vazio");
            }
        }
        void ChooseProfile(int index)
        {
            var stored = c.EqProfiles[index];
            if (!saving)
            {
                if (stored == null) return;
                selected = index;
                if (!stored.SequenceEqual(c.Bands)) Replace(stored, $"Perfil {index + 1} aplicado.");
                else RefreshProfiles();
                return;
            }
            if (stored != null && !stored.SequenceEqual(c.Bands) &&
                MessageBox.Show(win, $"Substituir a curva do perfil {index + 1} em {name}?",
                    "Salvar perfil", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            c.EqProfiles[index] = [.. c.Bands];
            selected = index;
            saving = false;
            note.Text = $"Perfil {index + 1} salvo em {name}.";
            RefreshProfiles();
            ProfileSaved?.Invoke();
        }
        for (int j = 0; j < profiles.Length; j++)
        {
            int index = j;
            profiles[j] = B(win, (j + 1).ToString(), 86 + j * 51, 57, 44, () => ChooseProfile(index), 32);
        }
        RefreshProfiles();
        win.Show(owner);
        return win;
    }
}


