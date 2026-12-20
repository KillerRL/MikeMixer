using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed class VoiceFilter : SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport("mike_noise")] static extern IntPtr noise_new();
    [DllImport("mike_noise")] static extern void noise_free(IntPtr state);
    [DllImport("mike_noise")] static extern void noise_frame(VoiceFilter state, [Out] float[] output, [In] float[] input);

    readonly float[] input = new float[480], output = new float[480];
    int position;

    Processor.Peak lowPass1, lowPass2;
    public VoiceFilter() : base(true)
    {
        // Fourth-order Butterworth to soften sharp key transients before inference.
        lowPass1.Setup(new Band(8000, 0, .541196f, 2));
        lowPass2.Setup(new Band(8000, 0, 1.306563f, 2));
        SetHandle(noise_new());
    }
    protected override bool ReleaseHandle() { noise_free(handle); return true; }

    // Carry partial frames across callbacks. RNNoise uses mono PCM16-scale floats.
    BackgroundFilter? background;
    public void Process(Span<float> stereo, bool strong)
    {
        lowPass1.Apply(stereo);
        lowPass2.Apply(stereo);
        for (int i = 0; i < stereo.Length; i += 2)
        {
            input[position] = (stereo[i] + stereo[i + 1]) * 16384f;
            stereo[i] = stereo[i + 1] = output[position] / 32768f;
            if (++position == input.Length)
            {
                noise_frame(this, output, input);
                position = 0;
            }
        }
        if (strong) (background ??= new BackgroundFilter()).Process(stereo);
        else background = null;
    }
}
