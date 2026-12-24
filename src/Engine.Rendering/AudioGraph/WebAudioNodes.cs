#nullable disable
namespace Engine.Rendering.AudioGraph;

/// <summary>PannerNode with the spec's equal-power panning (also for panningModel "HRTF": the engine has no HRTF data;
/// listed as a difference), distance models linear / inverse / exponential and the sound cone. Positions and orientations
/// are a-rate: gains are computed per frame while the listener's or the panner's params change, else once per quantum.</summary>
internal sealed class PannerNode : AudioNodeBase
{
    private int distanceModel = 1; // 0 linear, 1 inverse, 2 exponential
    private double refDistance = 1, maxDistance = 10000, rolloff = 1, coneInner = 360, coneOuter = 360, coneOuterGain = 0;
    public bool Hrtf = true;
    public PannerNode(WebAudioGraph g, int id) : base(g, id)
    {
        ChannelCount = 2; ChannelCountMode = 1;
        double[] d = [0, 0, 0, 1, 0, 0];
        Params = new AudioParamTimeline[6];
        for (int i = 0; i < 6; i++) Params[i] = new AudioParamTimeline(g, i, d[i], float.MinValue, float.MaxValue, true);
    }
    public override void SetAttr(int code, double value, object obj)
    {
        switch (code)
        {
            case 0: Hrtf = value != 0; break;
            case 1: distanceModel = (int)value; break;
            case 2: refDistance = value; break;
            case 3: maxDistance = value; break;
            case 4: rolloff = value; break;
            case 5: coneInner = value; break;
            case 6: coneOuter = value; break;
            case 7: coneOuterGain = value; break;
            default: base.SetAttr(code, value, obj); break;
        }
    }

    protected override void Process(long f)
    {
        OutChannels = 2;
        var L = G.Listener.All;
        bool constant = true;
        foreach (var p in Params) constant &= p.Constant;
        foreach (var p in L) constant &= p.Constant;
        float[] il = In[0], ir = In[1], ol = Out[0], or = Out[1];
        bool stereo = InChannels > 1;
        double gl = 0, gr = 0, gain = 0;
        for (int i = 0; i < WebAudioGraph.Quantum; i++)
        {
            if (i == 0 || !constant)
            {
                int k = constant ? 0 : i;
                Gains(Params[0].Values[k], Params[1].Values[k], Params[2].Values[k], Params[3].Values[k], Params[4].Values[k], Params[5].Values[k],
                    L[0].Values[k], L[1].Values[k], L[2].Values[k], L[3].Values[k], L[4].Values[k], L[5].Values[k], L[6].Values[k], L[7].Values[k], L[8].Values[k],
                    stereo, out gl, out gr, out gain, out bool left);
                azimuthLeft = left;
            }
            if (!stereo) { double x = il[i] * gain; ol[i] = (float)(x * gl); or[i] = (float)(x * gr); }
            else if (azimuthLeft) { double a = il[i] * gain, b = ir[i] * gain; ol[i] = (float)(a + b * gl); or[i] = (float)(b * gr); }
            else { double a = il[i] * gain, b = ir[i] * gain; ol[i] = (float)(a * gl); or[i] = (float)(b + a * gr); }
        }
    }
    private bool azimuthLeft;

    private void Gains(double px, double py, double pz, double ox, double oy, double oz,
        double lx, double ly, double lz, double fx, double fy, double fz, double ux, double uy, double uz,
        bool stereo, out double gl, out double gr, out double gain, out bool left)
    {
        // Azimuth (spec "Azimuth and Elevation").
        double sx = px - lx, sy = py - ly, sz = pz - lz;
        double dist = Math.Sqrt(sx * sx + sy * sy + sz * sz);
        double azimuth = 0;
        if (dist > 0)
        {
            sx /= dist; sy /= dist; sz /= dist;
            Normalize(ref fx, ref fy, ref fz);
            // listenerRight = forward x up, normalized; up' = right x forward
            double rx = fy * uz - fz * uy, ry = fz * ux - fx * uz, rz = fx * uy - fy * ux;
            Normalize(ref rx, ref ry, ref rz);
            double upx = ry * fz - rz * fy, upy = rz * fx - rx * fz, upz = rx * fy - ry * fx;
            double proj = sx * upx + sy * upy + sz * upz;
            double qx = sx - proj * upx, qy = sy - proj * upy, qz = sz - proj * upz;
            Normalize(ref qx, ref qy, ref qz);
            azimuth = 180 / Math.PI * Math.Acos(Math.Clamp(qx * rx + qy * ry + qz * rz, -1, 1));
            if (qx * fx + qy * fy + qz * fz < 0) azimuth = 360 - azimuth;
            azimuth = azimuth >= 0 && azimuth <= 270 ? 90 - azimuth : 450 - azimuth;
        }
        // Equal-power panning (spec "Equal-power panning").
        azimuth = Math.Clamp(azimuth, -180, 180);
        if (azimuth < -90) azimuth = -180 - azimuth; else if (azimuth > 90) azimuth = 180 - azimuth;
        double x = stereo ? (azimuth <= 0 ? (azimuth + 90) / 90 : azimuth / 90) : (azimuth + 90) / 180;
        gl = Math.Cos(x * Math.PI / 2); gr = Math.Sin(x * Math.PI / 2);
        left = azimuth <= 0;
        // Distance (spec "Distance Effects").
        double dg;
        switch (distanceModel)
        {
            case 0:
                {
                    double d = Math.Clamp(dist, Math.Min(refDistance, maxDistance), Math.Max(refDistance, maxDistance));
                    double r = Math.Clamp(rolloff, 0, 1);
                    dg = maxDistance == refDistance ? 1 - r : 1 - r * (d - refDistance) / (maxDistance - refDistance);
                    break;
                }
            case 2: dg = refDistance <= 0 ? 0 : Math.Pow(Math.Max(dist, refDistance) / refDistance, -rolloff); break;
            default: { double d = Math.Max(dist, refDistance); dg = refDistance + rolloff * (d - refDistance) is var den && den > 0 ? refDistance / den : 0; break; }
        }
        // Sound cone (spec "Sound Cones").
        double cg = 1;
        if (!(ox == 0 && oy == 0 && oz == 0) && !(coneInner == 360 && coneOuter == 360))
        {
            double tx = lx - px, ty = ly - py, tz = lz - pz;
            Normalize(ref tx, ref ty, ref tz);
            Normalize(ref ox, ref oy, ref oz);
            double angle = Math.Abs(180 / Math.PI * Math.Acos(Math.Clamp(tx * ox + ty * oy + tz * oz, -1, 1)));
            double inner = Math.Abs(coneInner) / 2, outer = Math.Abs(coneOuter) / 2;
            if (angle <= inner) cg = 1;
            else if (angle >= outer) cg = coneOuterGain;
            else { double t = (angle - inner) / (outer - inner); cg = (1 - t) + coneOuterGain * t; }
        }
        gain = dg * cg;
    }

    private static void Normalize(ref double x, ref double y, ref double z)
    {
        double n = Math.Sqrt(x * x + y * y + z * z);
        if (n > 0) { x /= n; y /= n; z /= n; }
    }
}

/// <summary>AnalyserNode: passes its input through; keeps the last 32768 frames down-mixed to mono. The frequency data is
/// Chrome's RealtimeAnalyser: the last fftSize frames, Blackman window (alpha 0.16), FFT, |X| / fftSize, smoothed with
/// smoothingTimeConstant over the calls of later quanta, in dB (byte: (dB - min) * 255 / (max - min), truncated).</summary>
internal sealed class AnalyserNode : AudioNodeBase
{
    private const int Ring = 32768;
    private readonly float[] ring = new float[Ring];
    private long written;
    public int FftSize = 2048;
    public double MinDb = -100, MaxDb = -30, Smoothing = 0.8;
    private double[] smoothed = new double[1024];
    private long analysedAt = -1;
    private double[] re = [], im = [];
    private readonly object gate = new();
    public AnalyserNode(WebAudioGraph g, int id) : base(g, id) { ChannelCount = 2; ChannelCountMode = 0; }
    public override void SetAttr(int code, double value, object obj)
    {
        lock (gate)
            switch (code)
            {
                case 0: FftSize = (int)value; smoothed = new double[FftSize / 2]; analysedAt = -1; break;
                case 1: MinDb = value; break;
                case 2: MaxDb = value; break;
                case 3: Smoothing = value; break;
                default: base.SetAttr(code, value, obj); break;
            }
    }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        In[0].CopyTo(Out[0], 0); In[1].CopyTo(Out[1], 0);
        lock (gate)
        {
            int at = (int)(written % Ring);
            for (int i = 0; i < WebAudioGraph.Quantum; i++) ring[(at + i) % Ring] = InChannels > 1 ? 0.5f * (In[0][i] + In[1][i]) : In[0][i];
            written += WebAudioGraph.Quantum;
        }
    }

    /// <summary>The page's thread: kind 0 getFloatFrequencyData, 1 getByteFrequencyData, 2 getFloatTimeDomainData,
    /// 3 getByteTimeDomainData, into dst (float or byte span by kind).</summary>
    public void Read(int kind, Span<float> fdst, Span<byte> bdst)
    {
        lock (gate)
        {
            int n = FftSize;
            if (kind >= 2)
            {
                int count = kind == 2 ? Math.Min(n, fdst.Length) : Math.Min(n, bdst.Length);
                for (int i = 0; i < count; i++)
                {
                    float v = ring[(int)((written - n + i + Ring * 4L) % Ring)];
                    if (kind == 2) fdst[i] = v;
                    else bdst[i] = (byte)Math.Clamp(Math.Floor(128 * (v + 1)), 0, 255);
                }
                return;
            }
            if (analysedAt != written) { Analyse(n); analysedAt = written; }
            int bins = Math.Min(n / 2, kind == 0 ? fdst.Length : bdst.Length);
            double range = MaxDb - MinDb;
            for (int i = 0; i < bins; i++)
            {
                double db = smoothed[i] > 0 ? 20 * Math.Log10(smoothed[i]) : double.NegativeInfinity;
                if (kind == 0) fdst[i] = (float)db;
                else bdst[i] = (byte)Math.Clamp(255 * (db - MinDb) / range, 0, 255);
            }
        }
    }

    private void Analyse(int n)
    {
        if (re.Length != n) { re = new double[n]; im = new double[n]; }
        for (int i = 0; i < n; i++)
        {
            double w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / n) + 0.08 * Math.Cos(4 * Math.PI * i / n);
            re[i] = ring[(int)((written - n + i + Ring * 4L) % Ring)] * w; im[i] = 0;
        }
        Fft.Forward(re, im);
        double k = Math.Clamp(Smoothing, 0, 1), scale = 1.0 / n;
        for (int i = 0; i < n / 2; i++)
        {
            // Chrome drops the packed Nyquist value from bin 0's imaginary part (bin 0 is the DC value alone).
            double mag = (i == 0 ? Math.Abs(re[0]) : Math.Sqrt(re[i] * re[i] + im[i] * im[i])) * scale;
            double v = k * smoothed[i] + (1 - k) * mag;
            smoothed[i] = double.IsFinite(v) ? v : 0;
        }
    }
}

internal static class Fft
{
    /// <summary>In-place radix-2 FFT (n a power of 2), X[k] = sum x[j] e^(-2 pi i jk/n).</summary>
    public static void Forward(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int u = i + j, v = u + len / 2;
                    double tr = re[v] * cr - im[v] * ci, ti = re[v] * ci + im[v] * cr;
                    re[v] = re[u] - tr; im[v] = im[u] - ti; re[u] += tr; im[u] += ti;
                    double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }
}

/// <summary>BiquadFilterNode with the spec's coefficient formulas (Audio EQ Cookbook; lowpass / highpass take Q in dB),
/// direct form I in double per channel. Coefficients per frame while the params change, else once per quantum.</summary>
internal sealed class BiquadNode : AudioNodeBase
{
    private int type; // 0 lowpass 1 highpass 2 bandpass 3 lowshelf 4 highshelf 5 peaking 6 notch 7 allpass
    private readonly double[] x1 = new double[2], x2 = new double[2], y1 = new double[2], y2 = new double[2];
    private double b0, b1, b2, a1, a2;
    public BiquadNode(WebAudioGraph g, int id) : base(g, id)
    {
        double ny = g.SampleRate / 2;
        Params = [new AudioParamTimeline(g, 0, 350, 0, ny, true), new AudioParamTimeline(g, 1, 0, float.MinValue, float.MaxValue, true),
            new AudioParamTimeline(g, 2, 1, float.MinValue, float.MaxValue, true), new AudioParamTimeline(g, 3, 0, float.MinValue, float.MaxValue, true)];
    }
    public override void SetAttr(int code, double value, object obj) { if (code == 0) type = (int)value; else base.SetAttr(code, value, obj); }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        bool constant = Params[0].Constant && Params[1].Constant && Params[2].Constant && Params[3].Constant;
        for (int i = 0; i < WebAudioGraph.Quantum; i++)
        {
            if (i == 0 || !constant) (b0, b1, b2, a1, a2) = Coefficients(type, G.SampleRate, Params[0].Values[i], Params[1].Values[i], Params[2].Values[i], Params[3].Values[i]);
            for (int c = 0; c < InChannels; c++)
            {
                double x = In[c][i];
                double y = b0 * x + b1 * x1[c] + b2 * x2[c] - a1 * y1[c] - a2 * y2[c];
                x2[c] = x1[c]; x1[c] = x; y2[c] = y1[c]; y1[c] = y;
                Out[c][i] = (float)y;
            }
        }
        // Denormals and silence: flush tiny state.
        for (int c = 0; c < 2; c++) { if (Math.Abs(y1[c]) < 1e-30) y1[c] = 0; if (Math.Abs(y2[c]) < 1e-30) y2[c] = 0; }
    }

    /// <summary>b0, b1, b2, a1, a2 (a0 is 1).</summary>
    public static (double, double, double, double, double) Coefficients(int type, double fs, double freq, double detune, double q, double gainDb)
    {
        double f0 = freq * Math.Pow(2, detune / 1200);
        f0 = Math.Clamp(f0, 0, fs / 2);
        double w0 = 2 * Math.PI * f0 / fs, cos = Math.Cos(w0), sin = Math.Sin(w0);
        double A = Math.Pow(10, gainDb / 40);
        double aQ = sin / (2 * q), aQdB = sin / (2 * Math.Pow(10, q / 20));
        double aS = sin / 2 * Math.Sqrt((A + 1 / A) * (1 / 1.0 - 1) + 2), sa = 2 * aS * Math.Sqrt(A);
        double B0, B1, B2, A0, A1, A2;
        switch (type)
        {
            case 0: B0 = (1 - cos) / 2; B1 = 1 - cos; B2 = (1 - cos) / 2; A0 = 1 + aQdB; A1 = -2 * cos; A2 = 1 - aQdB; break;
            case 1: B0 = (1 + cos) / 2; B1 = -(1 + cos); B2 = (1 + cos) / 2; A0 = 1 + aQdB; A1 = -2 * cos; A2 = 1 - aQdB; break;
            case 2: B0 = aQ; B1 = 0; B2 = -aQ; A0 = 1 + aQ; A1 = -2 * cos; A2 = 1 - aQ; break;
            case 3: B0 = A * (A + 1 - (A - 1) * cos + sa); B1 = 2 * A * (A - 1 - (A + 1) * cos); B2 = A * (A + 1 - (A - 1) * cos - sa); A0 = A + 1 + (A - 1) * cos + sa; A1 = -2 * (A - 1 + (A + 1) * cos); A2 = A + 1 + (A - 1) * cos - sa; break;
            case 4: B0 = A * (A + 1 + (A - 1) * cos + sa); B1 = -2 * A * (A - 1 + (A + 1) * cos); B2 = A * (A + 1 + (A - 1) * cos - sa); A0 = A + 1 - (A - 1) * cos + sa; A1 = 2 * (A - 1 - (A + 1) * cos); A2 = A + 1 - (A - 1) * cos - sa; break;
            case 5: B0 = 1 + aQ * A; B1 = -2 * cos; B2 = 1 - aQ * A; A0 = 1 + aQ / A; A1 = -2 * cos; A2 = 1 - aQ / A; break;
            case 6: B0 = 1; B1 = -2 * cos; B2 = 1; A0 = 1 + aQ; A1 = -2 * cos; A2 = 1 - aQ; break;
            default: B0 = 1 - aQ; B1 = -2 * cos; B2 = 1 + aQ; A0 = 1 + aQ; A1 = -2 * cos; A2 = 1 - aQ; break;
        }
        return double.IsFinite((B0 + B1 + B2 + A1 + A2) / A0) ? (B0 / A0, B1 / A0, B2 / A0, A1 / A0, A2 / A0) : (1, 0, 0, 0, 0);
    }
}
