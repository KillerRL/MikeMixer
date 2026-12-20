using System.Runtime.InteropServices;
using System.Text.Json;

// Windows reads the per-user Startup shortcut at sign-in. Its arguments are
// the source of truth, including when the user removes it outside the mixer.
static class LoginShortcut
{
    static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "MikeMixer.lnk");
    static string Target => Application.ExecutablePath;

    public static (bool Enabled, bool Tray) Read()
    {
        if (!File.Exists(FileName)) return (false, true);
        return WithLink(link => (true, (string)link.Arguments == "--tray"));
    }
    public static void Set(bool enabled, bool tray)
    {
        if (!enabled && !File.Exists(FileName)) return;
        WithLink(link =>
        {
            if (enabled)
            {
                link.TargetPath = Target;
                link.WorkingDirectory = AppContext.BaseDirectory;
                link.Arguments = tray ? "--tray" : "--start";
                link.Description = "MikeMixer";
                link.Save();
            }
            return (enabled, tray);
        });
        if (!enabled) File.Delete(FileName);
    }
    static (bool, bool) WithLink(Func<dynamic, (bool, bool)> action)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        try
        {
            dynamic link = shell.CreateShortcut(FileName);
            try
            {
                if (File.Exists(FileName) && !string.Equals((string)link.TargetPath, Target, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("O atalho MikeMixer.lnk pertence a outra instalação.");
                return action(link);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}

partial class Desk
{
    readonly NotifyIcon tray = new() { Text = "MikeMixer" };
    readonly ContextMenuStrip menu = new();
    readonly string preferences = Path.Combine(folder, "tray.json");
    readonly string volumeKeyPreferences = Path.Combine(folder, "volume-keys.json");
    int headphoneOutput = -1;
    bool closeToTray, exiting;
    void SetupMenu()
    {
        try { if (File.Exists(preferences)) closeToTray = JsonSerializer.Deserialize<bool>(File.ReadAllText(preferences)); }
        catch (Exception e) { warning = e.Message; }
        Icon = new Icon(typeof(Desk), "MikeMixer.ico");
        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => RestoreDesk();
        ToolStripMenuItem Item(string label, Action action)
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "MikeMixer"); }
            };
            menu.Items.Add(item);
            return item;
        }
        var show = Item("Abrir MikeMixer", RestoreDesk);
        var hide = Item("Minimizar para a bandeja", HideDesk);
        Item("Atualizar dispositivos", RefreshDevices);
        var volumeKeys = new ToolStripMenuItem("Teclas de volume");
        for (int i = -1; i < 3; i++)
        {
            int output = i;
            var option = new ToolStripMenuItem(i < 0 ? "Padrão do Windows" : $"Controlar {Names[i]} — saída física");
            option.Click += (_, _) =>
            {
                try
                {
                    File.WriteAllText(volumeKeyPreferences, JsonSerializer.Serialize(output));
                    headphoneOutput = output;
                }
                catch (IOException e) { MessageBox.Show(e.Message, "MikeMixer"); }
            };
            volumeKeys.DropDownItems.Add(option);
        }
        volumeKeys.DropDownOpening += (_, _) =>
        {
            for (int i = 0; i < volumeKeys.DropDownItems.Count; i++)
                ((ToolStripMenuItem)volumeKeys.DropDownItems[i]).Checked = headphoneOutput == i - 1;
        };
        menu.Items.Add(volumeKeys);
        menu.Items.Add(new ToolStripSeparator());
        Item("Salvar preferências gerais…", ExportPreferences);
        Item("Carregar preferências gerais…", ImportPreferences);
        menu.Items.Add(new ToolStripSeparator());
        var login = Item("Iniciar com o Windows", () =>
        {
            var current = LoginShortcut.Read();
            LoginShortcut.Set(!current.Enabled, true);
        });
        var minimized = Item("Iniciar na bandeja ao entrar no Windows", () =>
        {
            var current = LoginShortcut.Read();
            LoginShortcut.Set(true, !current.Tray);
        });
        var keep = Item("Manter na bandeja ao fechar a janela", () =>
        {
            File.WriteAllText(preferences, JsonSerializer.Serialize(!closeToTray));
            closeToTray = !closeToTray;
        });
        menu.Items.Add(new ToolStripSeparator());
        Item("Encerrar MikeMixer", () => { exiting = true; Close(); });
        menu.Opening += (_, _) =>
        {
            show.Visible = !Visible;
            hide.Visible = Visible;
            keep.Checked = closeToTray;
            try
            {
                var current = LoginShortcut.Read();
                login.Enabled = true;
                login.Checked = current.Enabled;
                minimized.Enabled = current.Enabled;
                minimized.Checked = current.Enabled && current.Tray;
                login.ToolTipText = "";
            }
            catch (Exception ex)
            {
                login.Enabled = minimized.Enabled = false;
                login.ToolTipText = ex.Message;
            }
        };
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideDesk(); };
        FormClosing += (_, e) =>
        {
            if (!exiting && closeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideDesk();
            }
        };
        Disposed += (_, _) => { var small = tray.Icon; tray.Dispose(); menu.Dispose(); small?.Dispose(); Icon?.Dispose(); };
    }

    void HideDesk()
    {
        tray.Visible = true;
        Hide();
        pulse.Stop();
    }
    void RestoreDesk()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        if (live) pulse.Start();
    }

    void RunDesk(bool hidden, EventWaitHandle restore)
    {
        // Create the message target without ever showing a taskbar window at login.
        _ = Handle;
        tray.Visible = true;
        FormClosed += (_, _) => Application.ExitThread();
        if (!hidden) Show();
        Start();
        if (hidden) pulse.Stop();
        var listener = ThreadPool.RegisterWaitForSingleObject(restore, (_, _) =>
        {
            try { BeginInvoke(RestoreDesk); } catch (InvalidOperationException) { }
        }, null, Timeout.Infinite, false);
        HeadphoneKeys? keys = null;
        try
        {
            try
            {
                if (File.Exists(volumeKeyPreferences))
                    headphoneOutput = Math.Clamp(JsonSerializer.Deserialize<int>(File.ReadAllText(volumeKeyPreferences)), -1, 2);
            }
            catch (IOException) { }
            catch (JsonException) { }
            try { keys = new HeadphoneKeys(this, GetHeadphoneKeyDevice); }
            catch (System.ComponentModel.Win32Exception e)
            { tray.ShowBalloonTip(4000, "Teclas de volume", e.Message, ToolTipIcon.Warning); }
            Application.Run();
        }
        finally { keys?.Dispose(); listener.Unregister(null); }
    }

    string? GetHeadphoneKeyDevice()
    {
        if (headphoneOutput < 0) return null;
        string device = scene.Channels[headphoneOutput + 5].Device;
        return device.StartsWith("{0.0.0.") && !ports.ContainsKey(device) &&
            outputs.Any(choice => choice.Id == device) ? device : null;
    }
}
