using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using static PaintKit;

// Windows endpoint volume, 0 to 100 like the taskbar slider.
sealed class VolumeBar : Control
{
    public float Value { get; private set; }
    public bool Muted { get; private set; }
    public Action<float>? Changed;
    public VolumeBar()
    {
        DoubleBuffered = ResizeRedraw = TabStop = true; Cursor = Cursors.Hand;
        SetStyle(ControlStyles.Selectable, true);
        AccessibleRole = AccessibleRole.Slider;
        MouseDown += (_, e) => { Focus(); MoveTo(e.X); };
        MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) MoveTo(e.X); };
        MouseWheel += (_, e) => Set(Value + 2 * Math.Sign(e.Delta));
        KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Right or Keys.Up or Keys.Add) Set(Value + 2);
            if (e.KeyCode is Keys.Left or Keys.Down or Keys.Subtract) Set(Value - 2);
        };
        GotFocus += (_, _) => Invalidate();
        LostFocus += (_, _) => Invalidate();
    }
    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);
    void MoveTo(int x) => Set((x - 6f) / (Width - 12) * 100);
    void Set(float v)
    {
        v = Math.Clamp(v, 0, 100);
        Display(v, Muted && v == 0);
        Update();
        Changed?.Invoke(v);
    }
    public void Display(float value, bool muted)
    {
        if (Math.Abs(value - Value) < .05f && muted == Muted) return;
        Value = value; Muted = muted; Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using var track = new SolidBrush(soft); using var active = new SolidBrush(Muted ? red : blue);
        int y = Height / 2, x = 6 + (int)MathF.Round((Width - 12) * Value / 100);
        g.FillRectangle(track, 6, y - 2, Width - 12, 4); g.FillRectangle(active, 6, y - 2, x - 6, 4);
        g.FillRectangle(Brushes.WhiteSmoke, x - 4, y - 8, 8, 16);
        if (Focused) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}

partial class Desk
{
    const int Master = 10; // slot after the ten channels: the Windows default output
    readonly (VolumeBar Bar, Label Text, Label? Caption)?[] volumes = new (VolumeBar, Label, Label?)?[11];
    readonly MMDevice?[] volumeDevices = new MMDevice?[11];
    readonly string[] volumeIds = new string[11];
    Button masterButton = null!;
    int volumeTicks;

    void VolumeControl(Control p, int slot, string name, int x, int y, int w, int textWidth, Label? caption = null)
    {
        var bar = Put(p, new VolumeBar { AccessibleName = "Volume • " + name }, x, y, w, 28);
        var text = L(p, "", x + w + 4, y, textWidth, 28, ink, 9, true);
        text.Cursor = Cursors.Hand;
        // The bar is only visible while its device is open, so a drag can skip the full refresh.
        bar.Changed = v =>
        {
            try
            {
                if (volumeDevices[slot]?.AudioEndpointVolume is not { } volume) return;
                volume.MasterVolumeLevelScalar = v / 100f;
                if (v > 0 && volume.Mute) volume.Mute = false;
                ShowPercent(bar, text);
            }
            catch (COMException) { CloseVolume(slot); }
        };
        text.Click += (_, _) => ChangeVolume(slot, volume => volume.Mute = !volume.Mute);
        tips.SetToolTip(bar, slot == Master ? "Volume geral do Windows" : "Volume do dispositivo escolhido neste canal");
        tips.SetToolTip(text, "Clique para silenciar ou reativar no Windows.");
        volumes[slot] = (bar, text, caption);
    }

    static void ShowPercent(VolumeBar bar, Label text)
    {
        var label = bar.Muted ? "Mudo" : MathF.Round(bar.Value) + "%";
        if (text.Text == label) return;
        text.Text = label;
        text.ForeColor = bar.Muted ? red : ink;
        text.Update();
    }

    // The master already covers the source cables, so they only need a bar while it is off.
    // Cables used as outputs run in exclusive mode, where that volume has no effect.
    string? VolumeEndpoint(int slot)
    {
        if (slot == Master)
        {
            using var en = new MMDeviceEnumerator();
            if (!en.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using var device = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.ID;
        }
        var key = scene.Channels[slot].Device;
        if (key.StartsWith("usb:")) return slot < 5 && mixer?.MasterActive != true ? usbRender.GetValueOrDefault(key) : null;
        return key.StartsWith("{") ? key : null;
    }

    AudioEndpointVolume? OpenVolume(int slot)
    {
        var id = VolumeEndpoint(slot);
        if (id == null) { CloseVolume(slot); return null; }
        if (volumeDevices[slot] == null || volumeIds[slot] != id)
        {
            CloseVolume(slot);
            using var en = new MMDeviceEnumerator();
            volumeDevices[slot] = en.GetDevice(id);
            volumeIds[slot] = id;
        }
        var device = volumeDevices[slot]!;
        return device.State == DeviceState.Active ? device.AudioEndpointVolume : null;
    }

    void CloseVolume(int slot)
    {
        var device = volumeDevices[slot];
        volumeDevices[slot] = null;
        try { device?.Dispose(); } catch (COMException) { } // unplugged
    }

    void ChangeVolume(int slot, Action<AudioEndpointVolume> change)
    {
        try { if (OpenVolume(slot) is { } volume) change(volume); }
        catch (COMException) { CloseVolume(slot); }
        RefreshVolumes();
    }

    void RefreshVolumes()
    {
        for (int slot = 0; slot < volumes.Length; slot++)
        {
            if (volumes[slot] is not var (bar, text, caption)) continue;
            AudioEndpointVolume? volume = null;
            try
            {
                volume = OpenVolume(slot);
                if (volume != null)
                {
                    bar.Display(volume.MasterVolumeLevelScalar * 100, volume.Mute);
                    ShowPercent(bar, text);
                }
            }
            catch (COMException) { CloseVolume(slot); volume = null; }
            bar.Visible = text.Visible = volume != null;
            if (caption != null) caption.Visible = volume != null;
        }
        Light(masterButton, scene.WindowsMaster, mixer?.MasterActive == false ? Color.Orange : mint);
    }
}
