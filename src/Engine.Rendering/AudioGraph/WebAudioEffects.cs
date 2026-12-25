#nullable disable
using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering.AudioGraph;

/// <summary>DelayNode: a ring of maxDelayTime for each channel, read between frames linearly (Chrome). In a loop the
/// node read first gives its last quantum, so a loop takes 128 frames more than the delay, as in Chrome.</summary>
internal sealed class DelayNode : AudioNodeBase
{
    private readonly float[][] ring; private readonly double max; private int at; private long stereoUntil = -1;
    public DelayNode(WebAudioGraph g, int id, double maxDelay) : base(g, id)
    {
        max = maxDelay;
        // Chrome's length: its read position is a float, so the length decides how that position rounds.
        int n = (int)Math.Ceiling(maxDelay * g.SampleRate) + WebAudioGraph.Quantum;
        ring = [new float[n], new float[n]];
        Params = [new AudioParamTimeline(g, 0, 0, 0, maxDelay, true)];
        TailFrames = n + WebAudioGraph.Quantum;
    }
    protected override void Process(long f)
    {
        // Mono sound after stereo sound: two channels until the stereo sound has left.
        if (InChannels > 1) stereoUntil = f + TailFrames;
        OutChannels = f < stereoUntil ? 2 : 1;
        var time = Params[0]; int n = ring[0].Length; float rate = (float)G.SampleRate;
        for (int c = 0; c < 2; c++)
        {
            float[] x = In[InChannels > 1 ? c : 0], r = ring[c], o = Out[c];
            for (int i = 0, k = at; i < WebAudioGraph.Quantum; i++) { r[k] = Math.Abs(x[i]) < 1e-30f ? 0 : x[i]; if (++k == n) k = 0; }
            if (c >= OutChannels) continue;
            for (int i = 0; i < WebAudioGraph.Quantum; i++)
            {
                int write = at + i; if (write >= n) write -= n;
                float back = time.Values[i] * rate, p;
                if (time.Constant) { p = n - back; p = write + p; } else { p = write + n; p -= back; } // Chrome's order: it decides the rounding
                if (p >= n) p -= n;
                int k = (int)p; float w = p - k; if (k >= n) k -= n; int k1 = k + 1 == n ? 0 : k + 1;
                o[i] = w == 0 ? r[k] : r[k] + w * (r[k1] - r[k]);
            }
        }
        at = (at + WebAudioGraph.Quantum) % n;
    }
}

/// <summary>StereoPannerNode: the specification's equal-power panning.</summary>
internal sealed class StereoPannerNode : AudioNodeBase
{
    public StereoPannerNode(WebAudioGraph g, int id) : base(g, id) { ChannelCountMode = 1; Params = [new AudioParamTimeline(g, 0, 0, -1, 1, true)]; }
    protected override void Process(long f)
    {
        OutChannels = 2;
        var pan = Params[0]; float[] il = In[0], ir = In[1], ol = Out[0], or = Out[1]; bool stereo = InChannels > 1; double a = 0, b = 0;
        for (int i = 0; i < WebAudioGraph.Quantum; i++)
        {
            double p = pan.Values[i];
            if (i == 0 || !pan.Constant) (b, a) = Math.SinCos((!stereo ? p * 0.5 + 0.5 : p <= 0 ? p + 1 : p) * Math.PI / 2);
            if (!stereo) { ol[i] = (float)(il[i] * a); or[i] = (float)(il[i] * b); }
            else if (p <= 0) { ol[i] = (float)(il[i] + ir[i] * a); or[i] = (float)(ir[i] * b); }
            else { ol[i] = (float)(il[i] * a); or[i] = (float)(ir[i] + il[i] * b); }
        }
    }
}

/// <summary>ConstantSourceNode: its offset while it plays.</summary>
internal sealed class ConstantSourceNode : ScheduledSourceNode
{
    public ConstantSourceNode(WebAudioGraph g, int id) : base(g, id) { Params = [new AudioParamTimeline(g, 0, 1, float.MinValue, float.MaxValue, true)]; }
    protected override bool Generate(long f, int from, int to)
    {
        OutChannels = 1; Params[0].Values.AsSpan(from, to - from).CopyTo(Out[0].AsSpan(from));
        return false;
    }
}

/// <summary>ChannelSplitterNode: output c is channel c of the input, mono (silent past the second: the engine mixes 2).</summary>
internal sealed class ChannelSplitterNode : AudioNodeBase
{
    private readonly float[][] left, right, silence;
    public ChannelSplitterNode(WebAudioGraph g, int id) : base(g, id)
    { ChannelCountMode = 2; Discrete = true; left = [Out[0]]; right = [Out[1]]; silence = [new float[WebAudioGraph.Quantum]]; }
    public override (float[][] Channels, int Count) Output(int o) => (o == 0 ? left : o == 1 ? right : silence, 1);
    protected override void Process(long f) { OutChannels = 1; In[0].CopyTo(Out[0], 0); In[1].CopyTo(Out[1], 0); }
}

/// <summary>ChannelMergerNode: input c, mixed to mono, is channel c of the output.</summary>
internal sealed class ChannelMergerNode : AudioNodeBase
{
    private readonly int count;
    public ChannelMergerNode(WebAudioGraph g, int id, int inputs) : base(g, id) { ChannelCount = 1; ChannelCountMode = 2; count = Math.Min(2, inputs); }
    protected override void MixInputs()
    {
        InChannels = count; Array.Clear(In[0]); Array.Clear(In[1]);
        foreach (var i in Inputs)
        {
            var (o, n) = i.Node.Output(i.Output); var to = In[i.Input];
            if (n == 1 || Discrete) for (int k = 0; k < to.Length; k++) to[k] += o[0][k]; else for (int k = 0; k < to.Length; k++) to[k] += 0.5f * (o[0][k] + o[1][k]);
        }
    }
    protected override void Process(long f) { OutChannels = count; In[0].CopyTo(Out[0], 0); In[1].CopyTo(Out[1], 0); }
}

/// <summary>IIRFilterNode: direct form I in double, the coefficients divided by the first feedback one.</summary>
internal sealed class IirFilterNode : AudioNodeBase
{
    private double[] b = [1], a = [1]; private readonly double[][] x = [new double[32], new double[32]], y = [new double[32], new double[32]]; private int at;
    public IirFilterNode(WebAudioGraph g, int id) : base(g, id) { TailFrames = (long)g.SampleRate; }
    public override void SetAttr(int code, double value, object obj)
    { if (code == 0 && obj is double[] all) { b = all[..(int)value]; a = all[(int)value..]; } else base.SetAttr(code, value, obj); }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        for (int c = 0; c < InChannels; c++)
            for (int i = 0; i < WebAudioGraph.Quantum; i++)
            {
                int k = at + i & 31; double v = b[0] * (x[c][k] = In[c][i]);
                for (int j = 1; j < b.Length; j++) v += b[j] * x[c][k - j & 31];
                for (int j = 1; j < a.Length; j++) v -= a[j] * y[c][k - j & 31];
                y[c][k] = Math.Abs(v) < 1e-30 ? 0 : v; Out[c][i] = (float)v;
            }
        at = at + WebAudioGraph.Quantum & 31;
    }
}

/// <summary>WaveShaperNode: the curve read linearly; oversample 2x and 4x with Chrome's half-band filters (up: 128 taps, down:
/// 256, Blackman windows), which delay the sound by 128 and 192 frames.</summary>
internal sealed class WaveShaperNode : AudioNodeBase
{
    private float[] curve; private int oversample = 1;
    private Half[][] stages = [];
    public WaveShaperNode(WebAudioGraph g, int id) : base(g, id) { TailFrames = 1024; }
    /// <summary>Made on the page's thread.</summary>
    public static object MakeStages(int oversample) => oversample == 1 ? new Half[0][] : [Make(oversample), Make(oversample)];
    private static Half[] Make(int o) => o == 2 ? [new Half(128), new Half(128)] : [new Half(128), new Half(256), new Half(256), new Half(128)];
    public override void SetAttr(int code, double value, object obj)
    { if (code == 0) curve = (float[])obj; else if (code == 1) { oversample = (int)value; stages = (Half[][])obj; } else base.SetAttr(code, value, obj); }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        for (int c = 0; c < InChannels; c++)
        {
            if (curve == null) { In[c].CopyTo(Out[c], 0); continue; }
            if (oversample == 1) { In[c].CopyTo(Out[c], 0); Shape(Out[c]); continue; }
            var s = stages[c]; var x = s[0].Up(In[c]);
            if (oversample == 4) { x = s[1].Up(x); Shape(x); x = s[2].Down(x); } else Shape(x);
            s[^1].Down(x).CopyTo(Out[c], 0);
        }
    }
    private void Shape(float[] x)
    {
        int n = curve.Length;
        for (int i = 0; i < x.Length; i++)
        {
            double v = 0.5 * (x[i] + 1.0) * (n - 1);
            if (!(v > 0)) { x[i] = curve[0]; continue; }
            if (v >= n - 1) { x[i] = curve[n - 1]; continue; }
            int k = (int)v; x[i] = (float)(curve[k] + (v - k) * (curve[k + 1] - (double)curve[k]));
        }
    }
    /// <summary>One doubling (Up) or halving (Down) of the rate; low is the block at the lower rate.</summary>
    internal sealed class Half(int low)
    {
        private const int Taps = 128;
        private static readonly float[] upTaps = Window(i => (i - 64 + 0.5, (i + 0.5) / 128)), downTaps = Window(i => ((2 * i + 1 - 128) * 0.5, (2 * i + 1) / 256.0), 0.5);
        private readonly float[] history = new float[Taps * 2 + low * 2], odd = new float[Taps + low], outUp = new float[low * 2], outDown = new float[low];
        private static float[] Window(Func<int, (double S, double X)> at, double scale = 1)
        {
            var t = new float[Taps];
            for (int i = 0; i < Taps; i++) { var (s, x) = at(i); s *= Math.PI; t[Taps - 1 - i] = (float)(scale * (s == 0 ? 1 : Math.Sin(s) / s) * (0.42 - 0.5 * Math.Cos(2 * Math.PI * x) + 0.08 * Math.Cos(4 * Math.PI * x))); }
            return t; // reversed: a sum over the history, oldest first
        }
        private static float Sum(float[] h, int from, float[] t)
        {
            var a = MemoryMarshal.Cast<float, Vector<float>>(h.AsSpan(from, Taps)); var b = MemoryMarshal.Cast<float, Vector<float>>(t.AsSpan());
            var s = Vector<float>.Zero; for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return Vector.Sum(s);
        }
        public float[] Up(float[] x)
        {
            Array.Copy(x, 0, history, Taps, low);
            for (int i = 0; i < low; i++) { outUp[2 * i] = history[Taps + i - 64]; outUp[2 * i + 1] = Sum(history, i + 1, upTaps); }
            Array.Copy(history, low, history, 0, Taps);
            return outUp;
        }
        public float[] Down(float[] x)
        {
            int n = low * 2, keep = Taps * 2; Array.Copy(x, 0, history, keep, n);
            for (int i = 0; i < low; i++) odd[Taps + i] = history[keep + 2 * i - 1];
            for (int i = 0; i < low; i++) outDown[i] = Sum(odd, i + 1, downTaps) + 0.5f * history[keep + 2 * i - 128];
            Array.Copy(odd, low, odd, 0, Taps); Array.Copy(history, n, history, 0, keep);
            return outDown;
        }
    }
}

/// <summary>DynamicsCompressorNode as Chrome's compressor: the level found from the sound 6 ms ahead (the node delays by
/// that), a knee curve, attack, a release that is faster the more is taken away, and a make-up gain.</summary>
internal sealed class DynamicsCompressorNode : AudioNodeBase
{
    private const int Ahead = 1024, Division = 32;
    private readonly float[][] ring = [new float[Ahead], new float[Ahead]]; private int read, write;
    private float average, gain = 1, largest = -1, meter; private readonly float meterRate;
    private float threshold = float.NaN, knee, ratio, linearThreshold, kneeEnd, kneeEndDb, kneeEndOut, slope, k;
    /// <summary>The reduction attribute, dB.</summary>
    public float Reduction => Volatile.Read(ref meter);
    public DynamicsCompressorNode(WebAudioGraph g, int id) : base(g, id)
    {
        ChannelCountMode = 1; TailFrames = Ahead;
        double[] d = [-24, 30, 12, 0.003, 0.25], lo = [-100, 0, 1, 0, 0], hi = [0, 40, 20, 1, 1];
        Params = new AudioParamTimeline[5];
        for (int i = 0; i < 5; i++) Params[i] = new AudioParamTimeline(g, i, d[i], lo[i], hi[i], false);
        meterRate = (float)(1 - Math.Exp(-1 / (g.SampleRate * 0.325)));
        write = Math.Min((int)(0.006f * (float)g.SampleRate), Ahead - 1);
    }
    private static float Db(float x) => 20 * MathF.Log10(x);
    private static float Linear(float db) => MathF.Pow(10, 0.05f * db);
    private float Knee(float x, float k) => x < linearThreshold ? x : linearThreshold + (1 - MathF.Exp(-k * (x - linearThreshold))) / k;
    private float Curve(float x) => x < kneeEnd ? Knee(x, k) : Linear(kneeEndOut + slope * (Db(x) - kneeEndDb));
    private float SlopeAt(float x, float k)
    {
        if (x < linearThreshold) return 1;
        float x2 = x * 1.001f; return (Db(Knee(x2, k)) - Db(Knee(x, k))) / (Db(x2) - Db(x));
    }
    private void SetCurve(float t, float n, float r)
    {
        if (t == threshold && n == knee && r == ratio) return;
        threshold = t; knee = n; ratio = r; linearThreshold = Linear(t); slope = 1 / r;
        float x = Linear(t + n), min = 0.1f, max = 10000; k = 5;
        for (int i = 0; i < 15; i++) { if (SlopeAt(x, k) < slope) max = k; else min = k; k = MathF.Sqrt(min * max); }
        kneeEndDb = t + n; kneeEnd = Linear(kneeEndDb); kneeEndOut = Db(Knee(kneeEnd, k));
    }
    protected override void Process(long f)
    {
        OutChannels = 2; float rate = (float)G.SampleRate;
        SetCurve(Params[0].Values[0], Params[1].Values[0], Params[2].Values[0]);
        float makeUp = MathF.Pow(1 / Curve(1), 0.6f), attack = Math.Max(0.001f, Params[3].Values[0]) * rate, release = Params[4].Values[0] * rate, settle = 0.0025f * rate;
        // The release time over how much is taken away: a polynomial through 4 points.
        float y1 = release * 0.09f, y2 = release * 0.16f, y3 = release * 0.42f, y4 = release * 0.98f;
        float a = 0.9999999999999998f * y1 + 1.8432219684323923e-16f * y2 - 1.9373394351676423e-16f * y3 + 8.824516011816245e-18f * y4;
        float b = -1.5788320352845888f * y1 + 2.3305837032074286f * y2 - 0.9141194204840429f * y3 + 0.1623677525612032f * y4;
        float c = 0.5334142869106424f * y1 - 1.272736789213631f * y2 + 0.9258856042207512f * y3 - 0.18656310191776226f * y4;
        float d = 0.08783463138207234f * y1 - 0.1694162967925622f * y2 + 0.08588057951595272f * y3 - 0.00429891410546283f * y4;
        float e = -0.042416883008123074f * y1 + 0.1115693827987602f * y2 - 0.09764676325265872f * y3 + 0.028494263462021576f * y4;
        float[] il = In[0], ir = In[InChannels > 1 ? 1 : 0], ol = Out[0], or = Out[1]; float shown = meter;
        for (int at = 0; at < WebAudioGraph.Quantum;)
        {
            if (!float.IsFinite(average)) average = 1;
            float want = MathF.Asin(average) / (MathF.PI / 2), difference, step; bool releasing = want > gain;
            difference = want == 0 ? releasing ? -1 : 1 : Db(gain / want);
            if (releasing)
            {
                largest = -1; if (!float.IsFinite(difference)) difference = -1;
                float x = 0.25f * (Math.Clamp(difference, -12, 0) + 12), x2 = x * x;
                step = Linear(5 / (a + b * x + c * x2 + d * x2 * x + e * x2 * x2));
            }
            else
            {
                if (!float.IsFinite(difference)) difference = 1;
                if (largest == -1 || largest < difference) largest = difference;
                step = 1 - MathF.Pow(0.25f / Math.Max(0.5f, largest), 1 / attack);
            }
            for (int end = at + Division; at < end; at++)
            {
                float level = Math.Max(Math.Abs(il[at]), Math.Abs(ir[at])); ring[0][write] = il[at]; ring[1][write] = ir[at];
                float part = level <= 0.0001f ? 1 : Curve(level) / level;
                average += (part - average) * (part > average ? Linear(Math.Max(2, -Db(part)) / settle) - 1 : 1);
                average = Math.Min(1, average); if (!float.IsFinite(average)) average = 1;
                gain = step < 1 ? gain + (want - gain) * step : Math.Min(1, gain * step);
                float now = MathF.Sin(MathF.PI / 2 * gain), db = Db(now), total = makeUp * now;
                if (db < shown) shown = db; else shown += (db - shown) * meterRate;
                ol[at] = ring[0][read] * total; or[at] = ring[1][read] * total;
                read = read + 1 & Ahead - 1; write = write + 1 & Ahead - 1;
            }
        }
        if (!float.IsFinite(shown)) shown = 0;
        Volatile.Write(ref meter, shown);
    }
}

/// <summary>ConvolverNode: the exact convolution with the impulse response, with no delay. The first 4096 frames are
/// convolved in blocks of 128; the rest in blocks of 2048 whose work is spread over the 16 quanta before it is heard.
/// normalize scales by Chrome's (the specification's) loudness rule.</summary>
internal sealed class ConvolverNode : AudioNodeBase
{
    private Kernel kernel; private long stereoUntil = -1;
    public ConvolverNode(WebAudioGraph g, int id) : base(g, id) { ChannelCountMode = 1; }
    public override void SetAttr(int code, double value, object obj)
    { if (code == 0) { kernel = (Kernel)obj; TailFrames = kernel?.Frames ?? 0; } else base.SetAttr(code, value, obj); }
    protected override void Process(long f)
    {
        if (InChannels > 1) stereoUntil = f + TailFrames;
        OutChannels = f < stereoUntil || kernel is { Responses: > 1 } ? 2 : 1;
        if (kernel == null || !TailActive) { Array.Clear(Out[0]); Array.Clear(Out[1]); kernel?.Rest(); if (kernel == null) OutChannels = 1; return; }
        kernel.Run(In[0], In[InChannels > 1 ? 1 : 0], Out[0], Out[1]);
    }

    /// <summary>A response's spectra and the sound's history. Made on the page's thread, then only the render thread's.</summary>
    internal sealed class Kernel
    {
        private const int Small = WebAudioGraph.Quantum, Large = 2048, Head = 2 * Large, Spread = Large / Small;
        public readonly int Responses; public readonly long Frames;
        private readonly Blocks head, tail; private readonly float[] pastL = new float[Large], pastR = new float[Large], nextL = new float[Large], nextR = new float[Large], nowL = new float[Large], nowR = new float[Large];
        private int quantum; private bool resting = true, pending;
        public Kernel(float[][] response, double rate, bool normalize)
        {
            Responses = response.Length; int n = response[0].Length; Frames = n + Head + 2 * Large; float scale = 1;
            if (normalize)
            {
                double power = 0; foreach (var c in response) foreach (float v in c) power += (double)v * v;
                power = Math.Sqrt(power / ((double)n * Responses)); if (!double.IsFinite(power) || power < 0.000125) power = 0.000125;
                scale = (float)(1 / power * Math.Pow(10, -58 * 0.05) * 44100 / rate * (Responses == 4 ? 0.5 : 1));
            }
            head = new Blocks(Small, response, 0, Math.Min(n, Head), scale);
            if (n > Head) tail = new Blocks(Large, response, Head, n, scale);
        }
        /// <summary>The history has played out: start again from silence.</summary>
        public void Rest()
        {
            if (resting) return;
            resting = true; quantum = 0; pending = false; head.Clear(); tail?.Clear();
            Array.Clear(pastL); Array.Clear(pastR); Array.Clear(nextL); Array.Clear(nextR); Array.Clear(nowL); Array.Clear(nowR);
        }
        public void Run(float[] l, float[] r, float[] ol, float[] or)
        {
            resting = false;
            head.Push(l, r); head.Sum(0, head.Parts); head.Take(ol, or);
            if (tail == null) return;
            int at = quantum * Small;
            for (int i = 0; i < Small; i++) { ol[i] += nowL[at + i]; or[i] += nowR[at + i]; }
            // The block before this one: its transform, the products a part at a time, then the sound of the next block.
            if (pending)
            {
                if (quantum == 0) tail.Push(pastL, pastR);
                else if (quantum < Spread - 1) tail.Sum(tail.Parts * (quantum - 1) / (Spread - 2), tail.Parts * quantum / (Spread - 2));
                else tail.Take(nextL, nextR);
            }
            Array.Copy(l, 0, pastL, at, Small); Array.Copy(r, 0, pastR, at, Small);
            if (++quantum < Spread) return;
            quantum = 0; pending = true; nextL.CopyTo(nowL, 0); nextR.CopyTo(nowR, 0);
        }
    }

    /// <summary>Uniform partitions of one block size: overlap-save on both channels in one complex transform.</summary>
    private sealed class Blocks
    {
        private readonly int block, size, stride, responses; public readonly int Parts; private int newest;
        private readonly AudioFft fft; private readonly float[] lastL, lastR, re, im;
        private readonly float[][] hr, hi, xr = new float[2][], xi = new float[2][], yr = new float[2][], yi = new float[2][];
        public Blocks(int block, float[][] response, int from, int to, float scale)
        {
            this.block = block; size = 2 * block; stride = block + 16; responses = response.Length; Parts = Math.Max(1, (to - from + block - 1) / block);
            fft = new AudioFft(size); lastL = new float[block]; lastR = new float[block]; re = new float[size]; im = new float[size];
            hr = new float[responses][]; hi = new float[responses][]; float k = scale / size;
            for (int c = 0; c < responses; c++)
            {
                hr[c] = new float[Parts * stride]; hi[c] = new float[Parts * stride];
                for (int p = 0; p < Parts; p++)
                {
                    Array.Clear(re); Array.Clear(im); int at = from + p * block, n = Math.Min(block, to - at);
                    for (int i = 0; i < n; i++) re[i] = response[c][at + i] * k;
                    fft.Transform(re, im);
                    re.AsSpan(0, block + 1).CopyTo(hr[c].AsSpan(p * stride)); im.AsSpan(0, block + 1).CopyTo(hi[c].AsSpan(p * stride));
                }
            }
            for (int c = 0; c < 2; c++) { xr[c] = new float[Parts * stride]; xi[c] = new float[Parts * stride]; yr[c] = new float[stride]; yi[c] = new float[stride]; }
        }
        public void Clear()
        { Array.Clear(lastL); Array.Clear(lastR); for (int c = 0; c < 2; c++) { Array.Clear(xr[c]); Array.Clear(xi[c]); Array.Clear(yr[c]); Array.Clear(yi[c]); } }
        public void Push(float[] l, float[] r)
        {
            lastL.CopyTo(re, 0); l.CopyTo(re, block); lastR.CopyTo(im, 0); r.CopyTo(im, block); l.CopyTo(lastL, 0); r.CopyTo(lastR, 0);
            fft.Transform(re, im); newest = newest == 0 ? Parts - 1 : newest - 1; int at = newest * stride;
            for (int k = 0; k <= block; k++)
            {
                int m = size - k & size - 1; float ar = re[k], ai = im[k], br = re[m], bi = im[m];
                xr[0][at + k] = 0.5f * (ar + br); xi[0][at + k] = 0.5f * (ai - bi); xr[1][at + k] = 0.5f * (ai + bi); xi[1][at + k] = 0.5f * (br - ar);
            }
            for (int c = 0; c < 2; c++) { Array.Clear(yr[c]); Array.Clear(yi[c]); }
        }
        public void Sum(int from, int to)
        {
            for (int p = from; p < to; p++)
            {
                int x = newest + p; if (x >= Parts) x -= Parts;
                if (responses == 4) { Add(0, x, 0, p, 0); Add(0, x, 1, p, 1); Add(1, x, 2, p, 0); Add(1, x, 3, p, 1); }
                else { Add(0, x, 0, p, 0); Add(1, x, responses - 1, p, 1); }
            }
        }
        private void Add(int input, int x, int response, int p, int output)
        {
            int n = (block + Vector<float>.Count) / Vector<float>.Count * Vector<float>.Count; // block + 1 rounded up, inside the stride
            var ar = MemoryMarshal.Cast<float, Vector<float>>(xr[input].AsSpan(x * stride, n)); var ai = MemoryMarshal.Cast<float, Vector<float>>(xi[input].AsSpan(x * stride, n));
            var br = MemoryMarshal.Cast<float, Vector<float>>(hr[response].AsSpan(p * stride, n)); var bi = MemoryMarshal.Cast<float, Vector<float>>(hi[response].AsSpan(p * stride, n));
            var or = MemoryMarshal.Cast<float, Vector<float>>(yr[output].AsSpan(0, n)); var oi = MemoryMarshal.Cast<float, Vector<float>>(yi[output].AsSpan(0, n));
            for (int i = 0; i < ar.Length; i++) { or[i] += ar[i] * br[i] - ai[i] * bi[i]; oi[i] += ar[i] * bi[i] + ai[i] * br[i]; }
        }
        public void Take(float[] l, float[] r)
        {
            // left + i right, both real: the inverse of L + iR (re and im swapped around the transform).
            for (int k = 0; k <= block; k++)
            {
                re[k] = yr[0][k] - yi[1][k]; im[k] = yi[0][k] + yr[1][k];
                if (k > 0 && k < block) { re[size - k] = yr[0][k] + yi[1][k]; im[size - k] = yr[1][k] - yi[0][k]; }
            }
            fft.Transform(im, re);
            re.AsSpan(block, block).CopyTo(l); im.AsSpan(block, block).CopyTo(r);
        }
    }
}
