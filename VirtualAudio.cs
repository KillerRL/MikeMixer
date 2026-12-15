using NAudio.CoreAudioApi;

static class VirtualAudio
{
    static readonly string[] keys = ["Main", "Aux", "B1", "B2"];
    public static string? Identify(string name)
    {
        return keys.FirstOrDefault(k => name.Contains("MikeMixer " + k + " ", StringComparison.OrdinalIgnoreCase));
    }

    public static string? UsbKey(MMDevice d)
    {
        var name = d.DeviceFriendlyName;
        return keys.FirstOrDefault(k => name == $"MikeMixer {k} USB");
    }

    public static MMDevice Resolve(MMDeviceEnumerator en, string id, DataFlow flow)
    {
        if (!id.StartsWith("usb:")) return en.GetDevice(id);
        foreach (var d in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            if (UsbKey(d) == id[4..]) return d;
            d.Dispose();
        }
        throw new InvalidOperationException($"Cabo USB {id[4..]} indisponível.");
    }

    public static string? Cable(MMDevice device) => UsbKey(device) ?? LegacyCable(device);

    public static string? LegacyCable(MMDevice device)
    {
        // Windows may give every pair the same localized speaker/microphone name.
        var hardware = new PropertyKey(new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 8);
        var path = new PropertyKey(new Guid("233164c8-1b2c-4c7d-bc68-b671687a2567"), 1);
        var props = device.Properties;
        if (!props.Contains(hardware) || !string.Equals(props[hardware].Value as string,
            @"Root\MikeMixerAudio", StringComparison.OrdinalIgnoreCase)) return null;
        if (props.Contains(path) && props[path].Value is string wave)
        {
            var prefix = device.DataFlow == DataFlow.Capture ? @"\wavein" : @"\waveout";
            for (int i = 0; i < keys.Length; i++)
                if (wave.EndsWith(prefix + i, StringComparison.OrdinalIgnoreCase)) return keys[i];
        }
        return Identify(device.FriendlyName) ?? Identify(device.DeviceFriendlyName);
    }

    public static void Validate(IEnumerable<Channel> channels, Dictionary<string, string> ids)
    {
        var active = new HashSet<string>();
        foreach (var c in channels.Take(5))
            if (ids.TryGetValue(c.Device, out var id)) active.Add(id);
        foreach (var c in channels.Skip(5))
            if (ids.TryGetValue(c.Device, out var id) && active.Contains(id))
                throw new InvalidOperationException($"O cabo {id} está nos dois lados da mesa. Escolha outro destino para evitar realimentação.");
    }

    public static bool Configure(Scene scene, Dictionary<string, string> ids)
    {
        if (keys.Any(k => !ids.ContainsKey(k)))
        {
            MessageBox.Show("Verifique o USBIP-Win2 e reinicie o MikeMixer.\n\n" +
                string.Join("\n", keys.Select(k => k + "   •   " + (ids.ContainsKey(k) ? "disponível" : "ausente"))) +
                "\n\nApós instalar o pacote assinado, clique em Atualizar.", "Cabos virtuais");
            return false;
        }
        if (MessageBox.Show("Usar Main e Aux nas entradas 4 e 5 e os cabos B1 e B2 nas saídas correspondentes? As rotas dessas duas entradas serão redefinidas para A1. Os demais ajustes serão mantidos.",
            "Cabos virtuais", MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
        for (int i = 0; i < 2; i++)
        {
            var c = scene.Channels[3 + i];
            if (!scene.Channels.Take(5).Any(x => x.Device == ids[keys[i]]))
            {
                c.Device = ids[keys[i]]; c.Name = keys[i]; c.Routes = 1;
            }
            scene.Channels[8 + i].Device = ids[keys[2 + i]];
        }
        return true;
    }
}
