using System.Text.Json.Serialization;
using static System.MathF;

public record Band(float Hz, float Db = 0, float Q = 1, int Kind = 0);
public class Channel
{
    public const float MaxQ = 24;
    public bool Exclusive { get; set; }
    public string Device { get; set; } = "";
    public string Name { get; set; } = "";
    public float Gain { get; set; }
    public int Pan { get; set; }
    public float Gate { get; set; } = -80;
    public float GateDamping { get; set; } = -60;
    public float GateAttack { get; set; } = 5;
    public float GateHold { get; set; } = 100;
    public float GateRelease { get; set; } = 200;
    public float GateSidechain { get; set; }
    public int Comp { get; set; }
    public bool Mute { get; set; }
    public bool Solo { get; set; }
    public bool Mono { get; set; }
    public bool NoiseSuppression { get; set; }
    public bool StrongSuppression { get; set; }
    public bool DeepFilter { get; set; }
    public int DeepIntensity { get; set; } = 85;
    internal volatile string? DeepStatus;
    public bool Eq { get; set; } = true;
    public int Routes { get; set; }
    public Band[] Bands { get; set; } = Flat();
    public Band[]?[] EqProfiles { get; set; } = new Band[4][];
    public static bool ValidCurve(Band[]? bands) => bands is { Length: 6 } &&
        bands.All(b => b is { Kind: >= 0 and <= 2, Hz: >= 20 and <= 20000, Q: >= .1f and <= MaxQ, Db: >= -18 and <= 18 });
    public static Band[] Flat() => [new(60), new(160), new(500), new(1500), new(4500), new(12000)];
}
public class Scene
{
    public int Ms { get; set; } = 20;
    // The volume of the default Windows output (a MikeMixer cable) also controls A1 to A3.
    public bool WindowsMaster { get; set; }
    public Channel[] Channels { get; set; } = Enumerable.Range(0, 10).Select(i => new Channel()).ToArray();
}
class Processor
{
    // Two states per stereo side, transposed direct form II.
    public struct Peak
    {
        public Band? Band;
        float b0, b1, b2, a1, a2, l1, l2, r1, r2;
        public void Setup(Band band)
        {
            this = default;
            Band = band;
            float w = 2 * PI * band.Hz / 48000, a = Pow(10, band.Db / 40), alpha = Sin(w) / (2 * band.Q), d = 1 + alpha / a;
            b0 = (1 + alpha * a) / d;
            b1 = a1 = -2 * Cos(w) / d;
            b2 = (1 - alpha * a) / d;
            a2 = (1 - alpha / a) / d;
            if (band.Kind != 0)
            {
                d = 1 + alpha;
                a1 = -2 * Cos(w) / d; a2 = (1 - alpha) / d;
                b0 = b2 = (1 + (band.Kind == 1 ? 1 : -1) * Cos(w)) / (2 * d);
                b1 = (band.Kind == 1 ? -2 : 2) * b0;
            }
        }
        public double Response(double w)
        {
            double x = Math.Cos(w), y = Math.Sin(w);
            double re = b1 + (b0 + b2) * x, im = (b0 - b2) * y;
            double u = a1 + (1 + a2) * x, v = (1 - a2) * y;
            return 10 * Math.Log10(Math.Max(1e-16, (re * re + im * im) / (u * u + v * v)));
        }
        public void Apply(Span<float> s)
        {
            for (int i = 0; i < s.Length; i += 2)
            {
                float x = s[i], y = b0 * x + l1;
                l1 = b1 * x - a1 * y + l2; l2 = b2 * x - a2 * y; s[i] = y;
                x = s[i + 1]; y = b0 * x + r1;
                r1 = b1 * x - a1 * y + r2; r2 = b2 * x - a2 * y; s[i + 1] = y;
            }
            if (Abs(l1) + Abs(l2) < 1e-20f) l1 = l2 = 0;
            if (Abs(r1) + Abs(r2) < 1e-20f) r1 = r2 = 0;
        }
    }
    Peak[] filters = new Peak[6];
    VoiceFilter? voice;
    Task<DeepVoiceFilter>? deep;
    void Suppress(Span<float> data, Channel c, bool enabled)
    {
        if (enabled && c.DeepFilter)
        {
            // Build the model away from the capture thread. RNNoise covers startup.
            deep ??= Task.Run(() => new DeepVoiceFilter());
            if (deep.IsCompletedSuccessfully && deep.Result.Process(data, c.DeepIntensity))
            {
                c.DeepStatus = "Ativo  •  mono  •  +40 ms";
                voice?.Dispose();
                voice = null;
                return;
            }
            c.DeepStatus = deep.IsCompleted ? "Falha • usando RNNoise" : "Carregando • RNNoise";
        }
        else
        {
            c.DeepStatus = null;
            if (deep?.IsCompletedSuccessfully == true) deep.Result.Dispose();
            deep = null;
        }
        if (enabled) (voice ??= new VoiceFilter()).Process(data, !c.DeepFilter && c.StrongSuppression);
        else { voice?.Dispose(); voice = null; }
    }
    float envelope, atten = 1, gateLevel, detectorL, detectorR;
    int holdLeft;
    public volatile float Meter;
    public static float Amp(float db) => Pow(10, db / 20);
    public void Run(Span<float> data, Channel c, bool output = false)
    {
        Suppress(data, c, !c.Mute && !output && c.NoiseSuppression);
        if (c.Mute) { data.Clear(); Meter = 0; return; }
        var bands = c.Bands;
        for (int i = 0; i < 6; i++)
        {
            Band b = bands[i];
            ref Peak p = ref filters[i];
            if (!c.Eq || (b.Kind == 0 && b.Db == 0)) { p = default; continue; }
            if (b != p.Band) p.Setup(b);
            p.Apply(data);
        }
        float gain = c.Gain <= -60 ? 0 : Amp(c.Gain), left = gain * (1 - Max(0, c.Pan) * .01f), right = gain * (1 + Min(0, c.Pan) * .01f);
        float gate = c.Gate <= -80 ? 0 : Amp(c.Gate), th = Amp(-c.Comp), peak = 0;
        float floor = Amp(c.GateDamping);
        float openStep = 1f / Max(1, 48 * c.GateAttack);
        float closeStep = 1f / Max(1, 48 * c.GateRelease);
        int hold = (int)(48 * c.GateHold);
        float side = c.GateSidechain > 0 ? 1 - Exp(-2 * PI * c.GateSidechain / 48000) : 0;
        bool mono = c.Mono;
        for (int i = 0; i < data.Length; i += 2)
        {
            float l = data[i], r = data[i + 1];
            if (mono) l = r = (l + r) * .5f;
            float v = Max(Abs(l), Abs(r));
            if (gate > 0)
            {
                // Filter the level detector only. Keep bass in the audible signal.
                float detected = v;
                if (side > 0)
                {
                    detectorL += side * (l - detectorL);
                    detectorR += side * (r - detectorR);
                    detected = Max(Abs(l - detectorL), Abs(r - detectorR));
                }
                if (detected >= gate) holdLeft = hold;
                if (detected >= gate || holdLeft > 0)
                {
                    gateLevel = Min(1, gateLevel + openStep);
                    if (holdLeft > 0) holdLeft--;
                }
                else gateLevel = Max(0, gateLevel - closeStep);
                float gateGain = floor + (1 - floor) * gateLevel;
                l *= gateGain;
                r *= gateGain;
            }
            envelope = Max(v, envelope * .99975f);
            if (envelope < 1e-20f) envelope = 0;
            float target = envelope > th && th < 1 ? .25f + .75f * th / envelope : 1;
            atten += (target - atten) * (target < atten ? .012f : .003f);
            l *= left * atten; r *= right * atten;
            peak = Max(peak, Max(Abs(l), Abs(r)));
            data[i] = output ? Math.Clamp(l, -1f, 1f) : l;
            data[i + 1] = output ? Math.Clamp(r, -1f, 1f) : r;
        }
        Meter = Max(Meter, peak);
    }
}

