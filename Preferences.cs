using System.Text.Json;

internal record MixerPreferences(int Version, Scene Scene, bool CloseToTray, bool StartWithWindows, bool StartInTray)
{
    public string Encode() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    public static MixerPreferences Decode(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty(nameof(Version), out var version) || version.GetInt32() != 1 ||
            !root.TryGetProperty(nameof(Scene), out var scene) ||
            !root.TryGetProperty(nameof(CloseToTray), out var close) ||
            !root.TryGetProperty(nameof(StartWithWindows), out var login) ||
            !root.TryGetProperty(nameof(StartInTray), out var tray))
            throw new InvalidDataException("Selecione um arquivo de preferências gerais do MikeMixer.");
        return new(1, Desk.ReadScene(scene.GetRawText()), close.GetBoolean(), login.GetBoolean(), tray.GetBoolean());
    }
}

partial class Desk
{
    const string preferenceFilter = "Preferências gerais do MikeMixer|*.mikemixer";

    MixerPreferences CurrentPreferences()
    {
        var login = LoginShortcut.Read();
        return new(1, scene, closeToTray, login.Enabled, login.Tray);
    }

    void ExportPreferences()
    {
        using var dialog = new SaveFileDialog { Filter = preferenceFilter, DefaultExt = "mikemixer",
            FileName = $"MikeMixer-{DateTime.Now:yyyyMMdd-HHmmss}.mikemixer" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            File.WriteAllText(dialog.FileName, CurrentPreferences().Encode());
    }

    void ImportPreferences()
    {
        if (mixer?.Recording == true) throw new InvalidOperationException("Pare a gravação WAV antes de carregar preferências.");
        using var dialog = new OpenFileDialog { Filter = preferenceFilter };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var next = MixerPreferences.Decode(File.ReadAllText(dialog.FileName));
        ValidateScene(next.Scene);
        var login = !next.StartWithWindows ? "não iniciar" : next.StartInTray ? "iniciar na bandeja" : "abrir a mesa";
        if (MessageBox.Show(this, $"Substituir a mesa, os perfis de EQ e as opções de bandeja?\nAo entrar no Windows, {login}.\nA mixagem será reiniciada.",
            "Carregar preferências gerais", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        var old = CurrentPreferences();
        File.WriteAllText(Path.Combine(folder, "Antes-de-carregar.mikemixer"), old.Encode());
        try { ApplyPreferences(next); }
        catch { ApplyPreferences(old); throw; }
    }

    void ApplyPreferences(MixerPreferences settings)
    {
        File.WriteAllText(preferences, JsonSerializer.Serialize(settings.CloseToTray));
        File.WriteAllText(config, JsonSerializer.Serialize(settings.Scene, new JsonSerializerOptions { WriteIndented = true }));
        LoginShortcut.Set(settings.StartWithWindows, settings.StartInTray);
        effects.CloseAll();
        Stop();
        closeToTray = settings.CloseToTray;
        scene = settings.Scene;
        DrawDesk();
        Start();
        if (!Visible) pulse.Stop();
    }
}
