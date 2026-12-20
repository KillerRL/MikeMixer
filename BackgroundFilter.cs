using NAudio.Dsp;

// 48 kHz mono, 50% overlap. The sine windows sum to unity after synthesis.
sealed class BackgroundFilter
{
    const int Half = 256, Size = Half * 2;
    readonly Complex[] bins = new Complex[Size];
    readonly float[] history = new float[Size], tail = new float[Half], ready = new float[Half];
    readonly float[] floor = new float[Half + 1], gain = new float[Half + 1];
    readonly float[] window = Enumerable.Range(0, Size).Select(i => MathF.Sin(MathF.PI * (i + .5f) / Size)).ToArray();
    float treble;
    int pos;

    public void Process(Span<float> stereo)
    {
        for (int i = 0; i < stereo.Length; i += 2)
        {
            history[Half + pos] = .5f * (stereo[i] + stereo[i + 1]);
            stereo[i] = stereo[i + 1] = ready[pos];
            if (++pos == Half) { Frame(); pos = 0; }
        }
    }

    float Power(int k) => bins[k].X * bins[k].X + bins[k].Y * bins[k].Y;

    void Frame()
    {
        for (int i = 0; i < Size; i++) bins[i] = new Complex { X = history[i] * window[i] };
        Array.Copy(history, Half, history, 0, Half);
        FastFourierTransform.FFT(true, 9, bins);
        float high = 0;
        for (int k = 24; k < 96; k++) high += Power(k);
        // De-emphasize the first few milliseconds of a sudden treble burst.
        float transient = Math.Clamp(MathF.Sqrt((treble * 5 + 1e-6f) / (high + 1e-12f)), .18f, 1);
        treble += .12f * (high - treble);
        for (int k = 0; k <= Half; k++)
        {
            float power = Power(k);
            // Track persistent energy without learning short syllables as background.
            float minimum = k < 4 ? 1.8e-6f : k < 12 ? 4e-7f : 5e-8f;
            float noise = Math.Max(minimum, floor[k]);
            // A long vowel must not raise the noise estimate indefinitely.
            floor[k] = Math.Min(minimum * 3, noise + (power < noise ? .055f : .003f) * (Math.Min(power, noise * 5) - noise));
            float ratio = power / noise;
            float target = Math.Clamp((ratio - 2) / (ratio + 5), .035f, 1);
            gain[k] += (target > gain[k] ? .8f : .35f) * (target - gain[k]);
            float scale = gain[k] * (k >= 14 ? transient : 1);
            bins[k].X *= scale;
            bins[k].Y *= scale;
            if (k > 0 && k < Half) bins[Size - k] = new Complex { X = bins[k].X, Y = -bins[k].Y };
        }
        FastFourierTransform.FFT(false, 9, bins);
        for (int i = 0; i < Half; i++)
        {
            ready[i] = tail[i] + bins[i].X * window[i];
            tail[i] = bins[i + Half].X * window[i + Half];
        }
    }
}
