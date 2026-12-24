using System.Runtime.InteropServices;

class DarkForm : Form
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (SystemInformation.HighContrast || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        void Set(int attribute, int value) => DwmSetWindowAttribute(Handle, attribute, ref value, sizeof(int));
        Set(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18985) ? 20 : 19, 1); // Immersive dark mode
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            Set(35, ColorTranslator.ToWin32(PaintKit.bg));  // Caption
            Set(36, ColorTranslator.ToWin32(PaintKit.ink)); // Caption text
        }
    }
}

partial class Desk
{
    static readonly Size designSize = new(1160, 802), compactSize = new(1044, 722);
    readonly List<(Control control, Rectangle bounds, Font font)> layout = [];
    readonly Dictionary<(float, FontStyle, int), Font> scaledFonts = [];

    void InitializeDeskSize()
    {
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
        var minimum = SizeFromClientSize(compactSize);
        MinimumSize = new Size(Math.Min(area.Width, minimum.Width), Math.Min(area.Height, minimum.Height));
        var initial = SizeFromClientSize(designSize);
        Size = new(Math.Min(initial.Width, area.Width), Math.Min(initial.Height, area.Height));
        if (MinimumSize != minimum) AutoScrollMinSize = compactSize;
        ClientSizeChanged += (_, _) => ResizeDesk();
        Disposed += (_, _) => { foreach (var font in scaledFonts.Values) font.Dispose(); };
    }

    // Keep the original coordinates even when a scene is loaded while maximized.
    void CaptureDeskLayout()
    {
        layout.Clear();
        foreach (Control c in Controls)
        {
            layout.Add((c, c.Bounds, c.Font));
            if (c is Panel)
                foreach (Control child in c.Controls) layout.Add((child, child.Bounds, child.Font));
        }
        ResizeDesk();
    }

    void ResizeDesk()
    {
        if (WindowState == FormWindowState.Minimized || layout.Count == 0 || Disposing) return;
        double sx = (double)Math.Max(compactSize.Width, ClientSize.Width) / designSize.Width;
        double sy = (double)Math.Max(compactSize.Height, ClientSize.Height) / designSize.Height;
        int step = Math.Clamp((int)Math.Round(Math.Min(sx, sy) * 20), 18, 32);
        int X(int x) => (int)Math.Round(x * sx);
        int Y(int y) => (int)Math.Round(y * sy);
        SuspendLayout();
        try
        {
            foreach (var (c, b, font) in layout)
            {
                if (c.IsDisposed) continue;
                if (c is not (Panel or Rail or VolumeBar))
                {
                    var key = (font.Size, font.Style, step);
                    if (step == 20) c.Font = font;
                    else
                    {
                        if (!scaledFonts.TryGetValue(key, out var scaled))
                            scaledFonts[key] = scaled = new Font(font.FontFamily, font.Size * step / 20f, font.Style);
                        c.Font = scaled;
                    }
                }
                int top = Y(b.Top), height = Y(b.Bottom) - top;
                if (c is ComboBox or TextBox)
                {
                    top += (height - c.Height) / 2;
                    height = c.Height;
                }
                var offset = c.Parent == this ? AutoScrollPosition : Point.Empty;
                c.SetBounds(X(b.Left) + offset.X, top + offset.Y, X(b.Right) - X(b.Left), height);
            }
        }
        finally { ResumeLayout(false); }
    }
}
