using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

sealed class HeadphoneKeys : IDisposable
{
    delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int type, Hook proc, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    readonly Control owner;
    readonly Func<string?> endpoint;
    readonly Hook callback;
    readonly IntPtr hook;

    public HeadphoneKeys(Control owner, Func<string?> endpoint)
    {
        this.owner = owner;
        this.endpoint = endpoint;
        callback = Intercept;
        hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0); // WH_KEYBOARD_LL
        if (hook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
    }

    IntPtr Intercept(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            int key = Marshal.ReadInt32(data);
            int msg = message.ToInt32();
            if (key is >= 0xAD and <= 0xAF && msg is 0x100 or 0x101 or 0x104 or 0x105 && endpoint() is string id)
            {
                // Leave Core Audio calls outside the keyboard hook.
                if (msg is 0x100 or 0x104)
                {
                    try { owner.BeginInvoke(() => ChangeVolume(id, key)); }
                    catch (InvalidOperationException) { return CallNextHookEx(hook, code, message, data); }
                }
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }

    static void ChangeVolume(string id, int key)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDevice(id);
            if (device.State != DeviceState.Active || device.DataFlow != DataFlow.Render ||
                VirtualAudio.UsbKey(device) != null || VirtualAudio.LegacyCable(device) != null) return;
            var volume = device.AudioEndpointVolume;
            if (key == 0xAD) volume.Mute = !volume.Mute;
            else if (key == 0xAF) volume.VolumeStepUp();
            else volume.VolumeStepDown();
        }
        catch (COMException) { } // Device disconnected after the key was queued.
    }

    public void Dispose() => UnhookWindowsHookEx(hook);
}
