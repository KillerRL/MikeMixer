using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed class DeepVoiceFilter : SafeHandleZeroOrMinusOneIsInvalid
{
    [DllImport("mike_noise")] static extern IntPtr deep_new();
    [DllImport("mike_noise")] static extern void deep_free(IntPtr state);
    [DllImport("mike_noise")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool deep_frame(DeepVoiceFilter state, [Out] float[] output, [In] float[] input, int percent);

    readonly float[] input = new float[480], output = new float[480];
    int position;
    public DeepVoiceFilter() : base(true) => SetHandle(deep_new());
    protected override bool ReleaseHandle() { deep_free(handle); return true; }

    public bool Process(Span<float> stereo, int percent)
    {
        if (IsInvalid || IsClosed) return false;
        for (int i = 0; i < stereo.Length; i += 2)
        {
            input[position] = (stereo[i] + stereo[i + 1]) * .5f;
            stereo[i] = stereo[i + 1] = output[position];
            if (++position != input.Length) continue;
            position = 0;
            if (!deep_frame(this, output, input, percent))
            {
                Dispose();
                stereo.Clear();
                return false;
            }
        }
        return true;
    }
}
