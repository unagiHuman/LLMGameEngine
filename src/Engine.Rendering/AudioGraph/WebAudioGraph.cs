#nullable disable
using System.Collections.Concurrent;

namespace Engine.Rendering.AudioGraph;

/// <summary>J22: the node graph of one Web Audio context (js/engine/audio.js), rendered in quanta of 128 frames as the
/// Web Audio spec and Chrome do. The page's thread only enqueues commands (<see cref="Post"/>); the thread that renders
/// (the WASAPI thread, the page thread for an OfflineAudioContext or a fixed-step run) applies them at the start of a
/// quantum. Steady rendering allocates nothing: buses, timelines and the processing order are kept and grow only when a
/// command adds to them.</summary>
internal sealed class WebAudioGraph
{
    public const int Quantum = 128;
    public readonly double SampleRate;
    public readonly int Channels;
    /// <summary>Frames rendered so far: currentTime = Frame / SampleRate (Chrome: the start of the next quantum).</summary>
    public long Frame;
    private readonly ConcurrentQueue<AudioCommand> commands = new();
    // Ended sources, render thread to page thread: a fixed ring (no allocation on the render thread).
    private readonly int[] ended = new int[4096];
    private volatile int endedHead, endedTail;
    public int EndedDropped;
    internal readonly List<AudioNodeBase> Nodes = new(256);
    private readonly Dictionary<int, AudioNodeBase> byId = new(256);
    private AudioNodeBase[] order = new AudioNodeBase[256];
    private int orderCount;
    private bool orderDirty = true;
    private int visitMark;
    public readonly DestinationNode Destination;
    public readonly ListenerParams Listener;
    /// <summary>Peak of each channel since the last <see cref="TakePeak"/> (diagnostics: is anything audible).</summary>
    private float peak;

    public WebAudioGraph(double sampleRate, int channels = 2)
    {
        SampleRate = sampleRate; Channels = channels;
        Listener = new ListenerParams(this);
        Destination = new DestinationNode(this, 0, channels);
        Add(Destination);
    }

    public double CurrentTime => Frame / SampleRate;

    /// <summary>The page's thread. A new node is made here, so that the render thread only links it in.</summary>
    public void Post(AudioCommand c)
    {
        if (c.Op == AudioOp.Create && c.Obj == null)
        {
            c.Obj = (AudioNodeKind)c.B switch
            {
                AudioNodeKind.Gain => new GainNode(this, c.A),
                AudioNodeKind.BufferSource => new BufferSourceNode(this, c.A),
                AudioNodeKind.Oscillator => new OscillatorNode(this, c.A),
                AudioNodeKind.Panner => new PannerNode(this, c.A),
                AudioNodeKind.Analyser => new AnalyserNode(this, c.A),
                AudioNodeKind.Biquad => new BiquadNode(this, c.A),
                AudioNodeKind.Delay => new DelayNode(this, c.A, c.X),
                AudioNodeKind.Convolver => new ConvolverNode(this, c.A),
                AudioNodeKind.Compressor => new DynamicsCompressorNode(this, c.A),
                AudioNodeKind.StereoPanner => new StereoPannerNode(this, c.A),
                AudioNodeKind.WaveShaper => new WaveShaperNode(this, c.A),
                AudioNodeKind.ConstantSource => new ConstantSourceNode(this, c.A),
                AudioNodeKind.Splitter => new ChannelSplitterNode(this, c.A),
                AudioNodeKind.Merger => new ChannelMergerNode(this, c.A, (int)c.X),
                AudioNodeKind.Iir => new IirFilterNode(this, c.A),
                _ => null,
            };
            if ((AudioNodeKind)c.B == AudioNodeKind.Oscillator) WaveTables.Prepare(SampleRate);
        }
        commands.Enqueue(c);
    }
    public bool TakeEnded(out int id)
    {
        int h = endedHead;
        if (h == endedTail) { id = 0; return false; }
        id = ended[h]; endedHead = (h + 1) & (ended.Length - 1);
        return true;
    }
    public float TakePeak() { float p = peak; peak = 0; return p; }
    /// <summary>The largest sample sent so far.</summary>
    public float Peak => peakEver;
    private float peakEver;

    internal void Add(AudioNodeBase n) { Nodes.Add(n); byId[n.Id] = n; orderDirty = true; }
    internal AudioNodeBase Find(int id) => byId.TryGetValue(id, out var n) ? n : null;
    internal void GraphChanged() => orderDirty = true;
    internal void Ended(AudioNodeBase n)
    {
        int t = endedTail, next = (t + 1) & (ended.Length - 1);
        if (next == endedHead) { EndedDropped++; return; }
        ended[t] = n.Id; endedTail = next;
    }

    /// <summary>Renders one quantum into left/right (Quantum frames each).</summary>
    public void Render(Span<float> left, Span<float> right)
    {
        while (commands.TryDequeue(out var c)) Apply(c);
        if (orderDirty) Sort();
        long f = Frame;
        Listener.Update(f);
        for (int i = 0; i < orderCount; i++) order[i].Pull(f);
        var d = Destination;
        d.Out[0].AsSpan(0, Quantum).CopyTo(left);
        (d.OutChannels > 1 ? d.Out[1] : d.Out[0]).AsSpan(0, Quantum).CopyTo(right);
        for (int i = 0; i < Quantum; i++) { float a = Math.Abs(left[i]), b = Math.Abs(right[i]); if (a > peak) peak = a; if (b > peak) peak = b; }
        if (peak > peakEver) peakEver = peak;
        Frame = f + Quantum;
        if (removeAfter.Count > 0) { foreach (var n in removeAfter) Remove(n); removeAfter.Clear(); sweep = true; }
        if (sweep && (Frame & (64 * Quantum - 1)) == 0) Sweep();
    }

    private bool sweep;
    // Released nodes that nothing the page holds, no playing source and no echo or reverb still sounding plays into any more go,
    // a few quanta after (a loop of released nodes too).
    private void Sweep()
    {
        if (orderDirty) Sort();
        sweep = false; int mark = ++visitMark; bool more;
        foreach (var n in Nodes) if (!n.Released || n is ScheduledSourceNode { Playing: true } || n.TailActive) n.Mark = mark;
        do
        {
            more = false;
            for (int i = 0; i < orderCount; i++)
            {
                var n = order[i]; if (n.Mark == mark) continue;
                foreach (var x in n.Inputs) if (x.Node.Mark == mark) { n.Mark = mark; more = true; break; }
            }
        } while (more);
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var n = Nodes[i]; if (!n.Released) continue;
            sweep = true; if (n.Mark != mark) Remove(n);
        }
    }

    // Every node once per quantum, inputs (audio and param inputs) before the node: a depth-first order from all nodes.
    private void Sort()
    {
        orderDirty = false; orderCount = 0; visitMark++;
        if (order.Length < Nodes.Count) order = new AudioNodeBase[Math.Max(Nodes.Count, order.Length * 2)];
        foreach (var n in Nodes) Visit(n);
    }
    private void Visit(AudioNodeBase n)
    {
        if (n.Mark == visitMark) return;
        n.Mark = visitMark;
        foreach (var x in n.Inputs) Visit(x.Node);
        foreach (var p in n.Params) foreach (var x in p.Inputs) Visit(x.Node);
        if (n is PannerNode) foreach (var p in Listener.All) foreach (var x in p.Inputs) Visit(x.Node);
        order[orderCount++] = n;
    }

    private void Apply(in AudioCommand c)
    {
        switch (c.Op)
        {
            case AudioOp.Create:
                {
                    if (c.Obj is AudioNodeBase n) Add(n);
                    break;
                }
            case AudioOp.Connect:
                {
                    var src = Find(c.A); var dst = Find(c.B);
                    if (src == null || dst == null) break;
                    // X: the output of the source; Y: the input of the destination.
                    var link = new AudioInput(src, (int)c.X, c.C < 0 ? (int)c.Y : 0); var to = c.C < 0 ? dst.Inputs : ParamOf(dst, c.C)?.Inputs;
                    if (to != null && !Linked(to, link)) to.Add(link);
                    orderDirty = true;
                    break;
                }
            case AudioOp.Disconnect:
                {
                    // A: source; B: destination node or -1 (all); C: param index or -1 (the node's input) or -2 (both);
                    // X: 1 + the output, Y: 1 + the input (0: all).
                    var src = Find(c.A); if (src == null) break;
                    foreach (var n in Nodes)
                    {
                        if (c.B >= 0 && n.Id != c.B) continue;
                        if (c.C < 0) Unlink(n.Inputs, src, (int)c.X, (int)c.Y);
                        if (c.C != -1) foreach (var p in AllParams(n)) if (c.C < 0 || p.Index == c.C) Unlink(p.Inputs, src, (int)c.X);
                    }
                    orderDirty = true;
                    break;
                }
            case AudioOp.Param:
                {
                    var n = c.A < 0 ? null : Find(c.A);
                    var p = c.A < 0 ? Listener.All[c.B] : n == null ? null : ParamOf(n, c.B);
                    if (p == null) break;
                    // Ramps: Z is the context time when the page called the method (where a ramp with no event before starts).
                    var type = (AudioEvent)c.C;
                    if (type == AudioEvent.Curve) { p.ScheduleCurve(c.X, c.Y, (float[])c.Obj); break; }
                    p.Schedule(type, c.X, c.Y, c.Z, c.W, type is AudioEvent.LinearRamp or AudioEvent.ExponentialRamp ? c.Z : Frame / SampleRate);
                    break;
                }
            case AudioOp.Attr:
                Find(c.A)?.SetAttr(c.B, c.X, c.Obj);
                break;
            case AudioOp.Start:
                (Find(c.A) as ScheduledSourceNode)?.Start(c.X, c.Y, c.Z);
                break;
            case AudioOp.Stop:
                (Find(c.A) as ScheduledSourceNode)?.Stop(c.X);
                break;
            case AudioOp.Release:
                {
                    // The page dropped the node (FinalizationRegistry): a finished source, or a node nothing plays into, goes.
                    var n = Find(c.A);
                    if (n == null || n == Destination) break;
                    n.Released = true;
                    // A source still playing goes when it ends; any other node when nothing plays into it (the sweep).
                    if (n is ScheduledSourceNode s && s.Playing) break;
                    if (n.Inputs.Count > 0 || n.TailActive) { sweep = true; break; }
                    Remove(n);
                    break;
                }
        }
    }

    private readonly List<AudioNodeBase> removeAfter = new(64);
    // A node that finishes inside a quantum leaves after it (its last frames still reach the nodes after it).
    internal void RemoveAfterQuantum(AudioNodeBase n) => removeAfter.Add(n);

    internal void Remove(AudioNodeBase n)
    {
        Nodes.Remove(n); byId.Remove(n.Id);
        foreach (var m in Nodes) { Unlink(m.Inputs, n); foreach (var p in AllParams(m)) Unlink(p.Inputs, n); }
        foreach (var p in Listener.All) Unlink(p.Inputs, n);
        orderDirty = true;
    }

    private static bool Linked(List<AudioInput> list, in AudioInput x)
    { foreach (var i in list) if (i.Node == x.Node && i.Output == x.Output && i.Input == x.Input) return true; return false; }
    private static void Unlink(List<AudioInput> list, AudioNodeBase src, int output = 0, int input = 0)
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Node == src && (output == 0 || list[i].Output == output - 1) && (input == 0 || list[i].Input == input - 1)) list.RemoveAt(i);
    }

    private AudioParamTimeline ParamOf(AudioNodeBase n, int index) => index >= 0 && index < n.Params.Length ? n.Params[index] : null;
    private static AudioParamTimeline[] AllParams(AudioNodeBase n) => n.Params;
}

internal enum AudioOp : byte { Create, Connect, Disconnect, Param, Attr, Start, Stop, Release }
internal enum AudioNodeKind : byte { Destination, Gain, BufferSource, Oscillator, Panner, Analyser, Biquad, Delay, Convolver, Compressor, StereoPanner, WaveShaper, ConstantSource, Splitter, Merger, Iir }
internal enum AudioEvent : byte { SetValue, LinearRamp, ExponentialRamp, SetTarget, Cancel, CancelAndHold, SetValueNow, Curve }

/// <summary>A connection: an output of a node into an input of another (or into a param).</summary>
internal readonly struct AudioInput(AudioNodeBase node, int output, int input) { public readonly AudioNodeBase Node = node; public readonly int Output = output, Input = input; }

internal struct AudioCommand
{
    public AudioOp Op;
    public int A, B, C;
    public double X, Y, Z, W;
    public object Obj;
}

/// <summary>One AudioParam: its automation events (spec 1.0, "computation of value") and the inputs connected to it.
/// computedValue = the timeline's value + the sum of the inputs (down-mixed to mono), clamped to the nominal range.
/// Passed events are dropped as rendering goes on; the last one is kept as (prevTime, prevValue) for the next ramp.</summary>
internal sealed class AudioParamTimeline
{
    private struct Ev { public AudioEvent Type; public double Time, Value, Tau, InitialValue, CallTime; public float[] Curve; }
    private Ev[] ev = new Ev[8];
    private int count;
    public readonly int Index;
    public readonly bool ARate;
    public readonly double Min, Max;
    private readonly WebAudioGraph g;
    /// <summary>The value when no event applies (the "value" attribute's own value; also the last computed value).</summary>
    private double intrinsic;
    private bool hasPrev;
    private AudioEvent prevType;
    private double prevTime, prevValue, prevTarget, prevTau; // a curve: prevTau is its duration, prevTarget the time it is held from
    private float[] prevCurve;
    public readonly List<AudioInput> Inputs = new(2);
    /// <summary>The values of the current quantum (a-rate) or Values[0] for all (k-rate).</summary>
    public readonly float[] Values = new float[WebAudioGraph.Quantum];
    /// <summary>All values of the current quantum are the same (no automation in it, no inputs).</summary>
    public bool Constant;
    /// <summary>The last computed value (the "value" getter).</summary>
    public double Last;

    public AudioParamTimeline(WebAudioGraph g, int index, double defaultValue, double min, double max, bool aRate)
    {
        this.g = g; Index = index; intrinsic = Last = defaultValue; Min = min; Max = max; ARate = aRate;
    }

    public void Schedule(AudioEvent type, double time, double value, double tau, double initialValue, double now)
    {
        switch (type)
        {
            case AudioEvent.SetValueNow:
                // The "value" setter: [[current value]] now and setValueAtTime(value, currentTime).
                intrinsic = Last = value;
                Insert(new Ev { Type = AudioEvent.SetValue, Time = time, Value = value });
                return;
            case AudioEvent.Cancel:
                {
                    int k = 0; while (k < count && ev[k].Time < time) k++;
                    count = k;
                    // A curve that is running at that time goes too: the value it has reached stays.
                    if (hasPrev && prevType == AudioEvent.Curve && prevTime + prevTau > time) { prevType = AudioEvent.SetValue; prevValue = intrinsic = Last; }
                    else if (count > 0 && ev[count - 1] is { Type: AudioEvent.Curve } last && last.Time + last.Tau > time) count--;
                    return;
                }
            case AudioEvent.CancelAndHold:
                {
                    if (hasPrev && prevType == AudioEvent.Curve && prevTime + prevTau > time) { int j = 0; while (j < count && ev[j].Time < time) j++; count = j; prevTarget = Math.Min(prevTarget, time); return; }
                    for (int j = 0; j < count; j++) if (ev[j].Type == AudioEvent.Curve && ev[j].Time <= time && ev[j].Time + ev[j].Tau > time) { ev[j].Value = time; count = j + 1; return; }
                    double v = ValueAt(time);
                    int k = 0; while (k < count && ev[k].Time < time) k++;
                    count = k;
                    Insert(new Ev { Type = AudioEvent.SetValue, Time = time, Value = v });
                    return;
                }
        }
        Insert(new Ev { Type = type, Time = time, Value = value, Tau = tau, InitialValue = initialValue, CallTime = now });
    }

    /// <summary>setValueCurveAtTime: Tau is the duration; Value the time the curve is held from (cancelAndHoldAtTime).</summary>
    public void ScheduleCurve(double time, double duration, float[] curve)
        => Insert(new Ev { Type = AudioEvent.Curve, Time = time, Tau = duration, Value = double.PositiveInfinity, Curve = curve });
    private static double CurveAt(float[] c, double t0, double duration, double held, double t)
    {
        t = Math.Min(t, held); if (t >= t0 + duration) return c[^1];
        double x = Math.Max(0, (t - t0) / duration * (c.Length - 1)); int k = (int)x;
        return k + 1 < c.Length ? c[k] + (x - k) * (c[k + 1] - (double)c[k]) : c[^1];
    }
    private bool CurveRuns(double t) => prevType == AudioEvent.Curve && t < Math.Min(prevTime + prevTau, prevTarget);

    private void Insert(Ev e)
    {
        // Chrome: an event of the same type at the same time replaces it; otherwise after the events at or before its time.
        int k = 0;
        while (k < count && ev[k].Time <= e.Time)
        {
            if (ev[k].Time == e.Time && ev[k].Type == e.Type) { ev[k] = e; return; }
            k++;
        }
        if (count == ev.Length) Array.Resize(ref ev, ev.Length * 2);
        Array.Copy(ev, k, ev, k + 1, count - k);
        ev[k] = e; count++;
    }

    // The value at time t without consuming events (cancelAndHoldAtTime).
    private double ValueAt(double t)
    {
        bool hp = hasPrev; var pt = prevType; double ptime = prevTime, pv = prevValue, ptarget = prevTarget, ptau = prevTau, intr = intrinsic;
        int k = 0;
        while (k < count && ev[k].Time <= t)
        {
            double before = Eval(ev[k], hp, pt, ptime, pv, ptarget, ptau, intr, ev[k].Time, k);
            if (ev[k].Type == AudioEvent.SetTarget) { pv = before; ptarget = ev[k].Value; ptau = ev[k].Tau; }
            else if (ev[k].Type == AudioEvent.Curve) pv = ev[k].Curve[^1];
            else pv = ev[k].Value;
            pt = ev[k].Type; ptime = ev[k].Time; hp = true; k++;
        }
        if (k < count) return Eval(ev[k], hp, pt, ptime, pv, ptarget, ptau, intr, t, k);
        return Hold(hp, pt, ptime, pv, ptarget, ptau, intr, t);
    }

    private double Hold(bool hp, AudioEvent pt, double ptime, double pv, double ptarget, double ptau, double intr, double t)
    {
        if (!hp) return intr;
        if (pt == AudioEvent.Curve) return ptime == prevTime && prevCurve != null ? CurveAt(prevCurve, ptime, ptau, ptarget, t) : pv;
        if (pt == AudioEvent.SetTarget) return ptau <= 0 ? ptarget : ptarget + (pv - ptarget) * Math.Exp(-(t - ptime) / ptau);
        return pv;
    }

    // The value at t (before event e's time) when e is the next event.
    private double Eval(in Ev e, bool hp, AudioEvent pt, double ptime, double pv, double ptarget, double ptau, double intr, double t, int k)
    {
        if (e.Type is AudioEvent.LinearRamp or AudioEvent.ExponentialRamp)
        {
            // The ramp runs from the previous event (its time and value); with none, from when the ramp was called (Chrome).
            double t0, v0;
            if (hp) { t0 = pt == AudioEvent.Curve ? Math.Min(ptime + ptau, ptarget) : ptime; v0 = pt == AudioEvent.Curve ? Hold(hp, pt, ptime, pv, ptarget, ptau, intr, t0) : pv; }
            else { t0 = e.CallTime; v0 = e.InitialValue; }
            if (t < t0) return Hold(hp, pt, ptime, pv, ptarget, ptau, intr, t);
            double t1 = e.Time, v1 = e.Value;
            if (t >= t1) return v1;
            double x = t1 > t0 ? (t - t0) / (t1 - t0) : 1;
            if (e.Type == AudioEvent.LinearRamp) return v0 + (v1 - v0) * x;
            if (v0 == 0 || v1 == 0 || (v0 < 0) != (v1 < 0)) return v0; // spec: no exponential ramp through 0 or a sign change
            return v0 * Math.Pow(v1 / v0, x);
        }
        return Hold(hp, pt, ptime, pv, ptarget, ptau, intr, t);
    }

    /// <summary>Computes Values for the quantum starting at frame f (consuming passed events).</summary>
    public void Compute(long f)
    {
        double sr = g.SampleRate;
        int n = ARate ? WebAudioGraph.Quantum : 1;
        bool automated = count > 0 || (hasPrev && (prevType == AudioEvent.SetTarget || CurveRuns(f / sr)));
        if (!automated)
        {
            float v = (float)Math.Clamp(intrinsic, Min, Max);
            Last = v;
            if (Inputs.Count == 0) { Values.AsSpan().Fill(v); Constant = true; return; }
            Values.AsSpan().Fill((float)intrinsic);
        }
        else
        {
            for (int i = 0; i < n; i++)
            {
                double t = (f + i) / sr;
                // Pass the events whose time has come.
                while (count > 0 && ev[0].Time <= t)
                {
                    ref var e = ref ev[0];
                    double before = e.Type is AudioEvent.LinearRamp or AudioEvent.ExponentialRamp ? e.Value : Hold(hasPrev, prevType, prevTime, prevValue, prevTarget, prevTau, intrinsic, e.Time);
                    if (e.Type == AudioEvent.SetTarget) { prevValue = before; prevTarget = e.Value; prevTau = e.Tau; }
                    else if (e.Type == AudioEvent.Curve) { prevCurve = e.Curve; prevTarget = e.Value; prevTau = e.Tau; prevValue = CurveAt(e.Curve, e.Time, e.Tau, e.Value, double.PositiveInfinity); }
                    else prevValue = e.Value;
                    prevType = e.Type; prevTime = e.Time; hasPrev = true;
                    count--; Array.Copy(ev, 1, ev, 0, count); ev[count] = default;
                }
                double v = count > 0 ? Eval(ev[0], hasPrev, prevType, prevTime, prevValue, prevTarget, prevTau, intrinsic, t, 0)
                                     : Hold(hasPrev, prevType, prevTime, prevValue, prevTarget, prevTau, intrinsic, t);
                Values[i] = (float)v;
            }
            if (!ARate) Values.AsSpan(1).Fill(Values[0]);
            // With no event left, the timeline holds: its value becomes the intrinsic one.
            if (count == 0 && prevType == AudioEvent.Curve) intrinsic = Hold(hasPrev, prevType, prevTime, prevValue, prevTarget, prevTau, intrinsic, (f + WebAudioGraph.Quantum) / sr);
            else if (count == 0 && !(hasPrev && prevType == AudioEvent.SetTarget)) intrinsic = prevValue;
            else if (count == 0)
            {
                double t = (f + WebAudioGraph.Quantum) / sr;
                intrinsic = Hold(hasPrev, prevType, prevTime, prevValue, prevTarget, prevTau, intrinsic, t);
                // A setTarget that has reached its target (within 1e-7 of the start difference, as Chrome) holds the target.
                if (Math.Abs(intrinsic - prevTarget) <= 1e-7 * Math.Max(1, Math.Abs(prevTarget))) { prevType = AudioEvent.SetValue; prevValue = intrinsic = prevTarget; prevTime = t; }
            }
        }
        // Audio-rate inputs (an oscillator into a gain): summed into the values, down-mixed to mono.
        foreach (var src in Inputs)
        {
            var (o, channels) = src.Node.Output(src.Output); bool st = channels > 1;
            if (ARate) for (int i = 0; i < WebAudioGraph.Quantum; i++) Values[i] += st ? 0.5f * (o[0][i] + o[1][i]) : o[0][i];
            else { float a = st ? 0.5f * (o[0][0] + o[1][0]) : o[0][0]; Values.AsSpan().Fill(Values[0] + a); }
        }
        float lo = (float)Min, hi = (float)Max; bool same = true; float first = Values[0] = Math.Clamp(Values[0], lo, hi);
        for (int i = 1; i < WebAudioGraph.Quantum; i++) { float x = Values[i] = Math.Clamp(Values[i], lo, hi); same &= x == first; }
        Constant = same;
        Last = Values[WebAudioGraph.Quantum - 1];
    }
}

/// <summary>The listener's nine a-rate params (positionX..Z, forwardX..Z, upX..Z), computed once per quantum.</summary>
internal sealed class ListenerParams
{
    public readonly AudioParamTimeline[] All = new AudioParamTimeline[9];
    public ListenerParams(WebAudioGraph g)
    {
        double[] d = [0, 0, 0, 0, 0, -1, 0, 1, 0];
        for (int i = 0; i < 9; i++) All[i] = new AudioParamTimeline(g, i, d[i], float.MinValue, float.MaxValue, true);
    }
    public void Update(long f) { foreach (var p in All) p.Compute(f); }
}

/// <summary>A node with one input (channel mixing as the spec: max / clamped-max / explicit, speakers interpretation for
/// mono and stereo) and one output of 1 or 2 channels.</summary>
internal abstract class AudioNodeBase
{
    public readonly int Id;
    protected readonly WebAudioGraph G;
    public readonly List<AudioInput> Inputs = new(4);
    public AudioParamTimeline[] Params = [];
    public readonly float[][] Out = [new float[WebAudioGraph.Quantum], new float[WebAudioGraph.Quantum]];
    public int OutChannels = 1;
    protected readonly float[][] In = [new float[WebAudioGraph.Quantum], new float[WebAudioGraph.Quantum]];
    protected int InChannels;
    public int ChannelCount = 2;
    public byte ChannelCountMode; // 0 max, 1 clamped-max, 2 explicit
    public bool Discrete;
    public int Mark;
    public bool Released;
    /// <summary>How long the node sounds after its input has gone silent (0: not at all, or not worth keeping it for).</summary>
    protected long TailFrames;
    private long lastInput = -1;
    /// <summary>The input was not silent (above -140 dB) less than TailFrames ago.</summary>
    public bool TailActive => lastInput >= 0 && G.Frame - lastInput <= TailFrames;
    /// <summary>The channels of output o and how many of them sound.</summary>
    public virtual (float[][] Channels, int Count) Output(int o) => (Out, OutChannels);

    protected AudioNodeBase(WebAudioGraph g, int id) { G = g; Id = id; }

    public void Pull(long f)
    {
        foreach (var p in Params) p.Compute(f);
        MixInputs();
        if (TailFrames > 0 && (In[0].AsSpan().ContainsAnyExceptInRange(-1e-7f, 1e-7f) || InChannels > 1 && In[1].AsSpan().ContainsAnyExceptInRange(-1e-7f, 1e-7f))) lastInput = f;
        Process(f);
    }

    protected virtual void MixInputs()
    {
        int computed = 1;
        if (Inputs.Count > 0)
        {
            int max = 1; foreach (var x in Inputs) max = Math.Max(max, x.Node.Output(x.Output).Count);
            computed = ChannelCountMode switch { 0 => max, 1 => Math.Min(max, ChannelCount), _ => ChannelCount };
        }
        else if (ChannelCountMode == 2) computed = ChannelCount;
        InChannels = Math.Min(computed, 2);
        Array.Clear(In[0]); Array.Clear(In[1]);
        foreach (var x in Inputs)
        {
            var (o, n) = x.Node.Output(x.Output);
            if (n == InChannels) { for (int c = 0; c < InChannels; c++) Add(In[c], o[c]); }
            else if (n == 1) { Add(In[0], o[0]); if (!Discrete) Add(In[1], o[0]); }
            else if (Discrete) Add(In[0], o[0]);
            else for (int i = 0; i < WebAudioGraph.Quantum; i++) In[0][i] += 0.5f * (o[0][i] + o[1][i]);
        }
    }
    private static void Add(float[] dst, float[] src) { for (int i = 0; i < WebAudioGraph.Quantum; i++) dst[i] += src[i]; }

    protected abstract void Process(long f);
    public virtual void SetAttr(int code, double value, object obj)
    {
        switch (code)
        {
            case 100: ChannelCount = Math.Clamp((int)value, 1, 2); G.GraphChanged(); break;
            case 101: ChannelCountMode = (byte)value; G.GraphChanged(); break;
            case 102: Discrete = value != 0; break;
        }
    }
}

internal sealed class DestinationNode : AudioNodeBase
{
    public DestinationNode(WebAudioGraph g, int id, int channels) : base(g, id) { ChannelCount = channels; ChannelCountMode = 2; }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        In[0].CopyTo(Out[0], 0); In[1].CopyTo(Out[1], 0);
        if (InChannels == 1) In[0].CopyTo(Out[1], 0);
        OutChannels = 2;
    }
}

internal sealed class GainNode : AudioNodeBase
{
    public GainNode(WebAudioGraph g, int id) : base(g, id) { Params = [new AudioParamTimeline(g, 0, 1, float.MinValue, float.MaxValue, true)]; }
    protected override void Process(long f)
    {
        OutChannels = InChannels;
        var gain = Params[0];
        for (int c = 0; c < InChannels; c++)
        {
            float[] i = In[c], o = Out[c];
            if (gain.Constant) { float k = gain.Values[0]; for (int s = 0; s < WebAudioGraph.Quantum; s++) o[s] = i[s] * k; }
            else for (int s = 0; s < WebAudioGraph.Quantum; s++) o[s] = i[s] * gain.Values[s];
        }
    }
}

/// <summary>start / stop as AudioScheduledSourceNode: the start frame is the start time rounded up to a frame (Chrome),
/// stop at the stop time rounded up; ended once, after the last frame played.</summary>
internal abstract class ScheduledSourceNode : AudioNodeBase
{
    protected long startFrame = -1, stopFrame = long.MaxValue;
    protected double startTime;
    public bool Finished;
    /// <summary>Started and not ended.</summary>
    public bool Playing => startFrame >= 0 && !Finished;
    protected ScheduledSourceNode(WebAudioGraph g, int id) : base(g, id) { }
    public virtual void Start(double when, double offset, double duration)
    {
        double now = G.CurrentTime;
        startTime = Math.Max(when, now);
        startFrame = (long)Math.Ceiling(startTime * G.SampleRate - 1e-9);
    }
    public void Stop(double when) => stopFrame = (long)Math.Ceiling(Math.Max(when, G.CurrentTime) * G.SampleRate - 1e-9);
    protected void Finish()
    {
        if (Finished) return;
        Finished = true;
        G.Ended(this);
        if (Released) G.RemoveAfterQuantum(this);
    }
    protected override void Process(long f)
    {
        long end = f + WebAudioGraph.Quantum;
        if (Finished || startFrame < 0) { Silence(); return; }
        // Not started in this quantum: silent (a stop before the start ends it without playing, as in Chrome).
        if (startFrame >= end) { Silence(); if (stopFrame <= f) Finish(); return; }
        int from = (int)Math.Max(0, startFrame - f), to = (int)Math.Clamp(stopFrame - f, 0, WebAudioGraph.Quantum);
        if (to <= from) { Silence(); Finish(); return; }
        Array.Clear(Out[0]); Array.Clear(Out[1]);
        bool done = Generate(f, from, to);
        if (done || stopFrame <= end) Finish();
    }
    protected void Silence() { Array.Clear(Out[0]); OutChannels = 1; }
    /// <summary>Writes frames [from, to) of the quantum at f; true when the source has nothing more to play.</summary>
    protected abstract bool Generate(long f, int from, int to);
}

/// <summary>AudioBufferSourceNode: linear interpolation between buffer frames (Chrome), exact copies at rate 1 on whole
/// frames. playbackRate and detune are k-rate. loop / loopStart / loopEnd and start(when, offset, duration) as the spec.</summary>
internal sealed class BufferSourceNode : ScheduledSourceNode
{
    private float[][] buffer;
    private double bufferRate;
    private bool loop;
    private double loopStart, loopEnd;
    private double readIndex = double.NaN, played, durationFrames = double.PositiveInfinity, offset;
    public BufferSourceNode(WebAudioGraph g, int id) : base(g, id)
    {
        Params = [new AudioParamTimeline(g, 0, 1, float.MinValue, float.MaxValue, false), new AudioParamTimeline(g, 1, 0, float.MinValue, float.MaxValue, false)];
    }
    public override void SetAttr(int code, double value, object obj)
    {
        switch (code)
        {
            case 0: if (obj is AudioBufferData b) { buffer = b.Channels; bufferRate = b.SampleRate; } else buffer = null; break;
            case 1: loop = value != 0; break;
            case 2: loopStart = value; break;
            case 3: loopEnd = value; break;
            default: base.SetAttr(code, value, obj); break;
        }
    }
    public override void Start(double when, double offset, double duration)
    {
        base.Start(when, offset, duration);
        this.offset = Math.Max(0, offset);
        if (duration >= 0 && !double.IsInfinity(duration)) durationFrames = duration;
    }
    protected override bool Generate(long f, int from, int to)
    {
        if (buffer == null || buffer[0].Length == 0) { OutChannels = 1; return false; }
        int length = buffer[0].Length, ch = Math.Min(buffer.Length, 2);
        OutChannels = ch;
        double rate = Params[0].Values[0] * Math.Pow(2, Params[1].Values[0] / 1200.0) * bufferRate / G.SampleRate;
        if (double.IsNaN(readIndex))
        {
            // Sub-frame start: a start time between frames moves the first read back by the fraction (Chrome).
            // Never negative: startFrame allows 1e-9 of rounding, and a negative index would end the sound at once.
            double frac = Math.Max(0, startFrame - startTime * G.SampleRate);
            readIndex = Math.Min(offset * bufferRate, length) + frac * rate;
            if (!double.IsInfinity(durationFrames)) durationFrames *= bufferRate;
        }
        double ls = 0, le = length;
        if (loop && loopStart >= 0 && loopEnd > 0 && loopStart < loopEnd) { ls = Math.Min(loopStart * bufferRate, length); le = Math.Min(loopEnd * bufferRate, length); }
        if (loop && le <= ls) { ls = 0; le = length; }
        for (int i = from; i < to; i++)
        {
            if (played >= durationFrames) return true;
            if (loop) { while (readIndex >= le) readIndex -= le - ls; if (readIndex < 0) readIndex = 0; }
            else if (readIndex >= length || readIndex < 0) return true;
            int k = (int)readIndex; double x = readIndex - k;
            for (int c = 0; c < ch; c++)
            {
                float[] src = buffer[c];
                float a = src[k];
                if (x == 0) { Out[c][i] = a; continue; }
                int k1 = k + 1;
                // The frame after: past the loop end, the loop start; past the buffer's end, extrapolated from the last two
                // frames (Chrome).
                if (loop && k1 >= le) k1 -= (int)(le - ls);
                float b = k1 < length && k1 >= 0 ? src[k1] : k > 0 ? 2 * a - src[k - 1] : a;
                Out[c][i] = (float)(a + (b - a) * x);
            }
            readIndex += rate; played += Math.Abs(rate);
        }
        return false;
    }
}

/// <summary>OscillatorNode: sine from Math.Sin; square, sawtooth, triangle and a PeriodicWave from band-limited tables
/// (<see cref="WaveTable"/>).</summary>
internal sealed class OscillatorNode : ScheduledSourceNode
{
    private int type; // 0 sine, 1 square, 2 sawtooth, 3 triangle
    private double phase; private WaveTable wave;
    public OscillatorNode(WebAudioGraph g, int id) : base(g, id)
    {
        double ny = g.SampleRate / 2;
        Params = [new AudioParamTimeline(g, 0, 440, -ny, ny, true), new AudioParamTimeline(g, 1, 0, float.MinValue, float.MaxValue, true)];
    }
    public override void SetAttr(int code, double value, object obj) {
        if (code == 0) { type = (int)value; wave = type is > 0 and < 4 ? WaveTables.Of(type, G.SampleRate) : null; }
        else if (code == 1) { type = 4; wave = (WaveTable)obj; } // setPeriodicWave
        else base.SetAttr(code, value, obj);
    }
    protected override bool Generate(long f, int from, int to)
    {
        OutChannels = 1;
        var freq = Params[0]; var det = Params[1];
        double last = double.NaN; int size = WaveTable.SizeFor(G.SampleRate); float scale = (float)(size / G.SampleRate); float[] few = null, many = null; float mix = 0;
        for (int i = from; i < to; i++)
        {
            double hz = freq.Values[i] * (det.Values[i] == 0 ? 1 : Math.Pow(2, det.Values[i] / 1200.0));
            Out[0][i] = (float)Math.Sin(2 * Math.PI * phase);
            if (wave != null) { if (hz != last) { last = hz; wave.Pick(Math.Abs(hz), out many, out few, out mix); } Out[0][i] = wave.Read(phase, many, few, mix); }
            phase += (float)hz * scale / (double)size; phase -= Math.Floor(phase);
        }
        return false;
    }
}

/// <summary>A periodic wave as Chrome's PeriodicWave: one table for every third of an octave, each without the partials that would
/// pass the Nyquist frequency there, normalized by the first table's peak; a frequency between two tables blends them.</summary>
internal sealed class WaveTable
{
    private readonly float[][] tables; private readonly int size; private readonly double lowest;
    public static int SizeFor(double sampleRate) => sampleRate <= 24000 ? 2048 : sampleRate <= 88200 ? 4096 : 16384;
    /// <summary>cos[k] and sin[k] are partial k; the DC term (0) is not used.</summary>
    public WaveTable(float[] cos, float[] sin, double sampleRate, bool normalize)
    {
        size = SizeFor(sampleRate); int most = size / 2; lowest = sampleRate / 2 / most;
        tables = new float[(int)(0.5 + 3 * Math.Log2(size))][]; double scale = 1; var fft = new AudioFft(size); float[] re = new float[size], im = new float[size];
        for (int r = 0; r < tables.Length; r++)
        {
            int partials = Math.Min((int)(Math.Pow(2, -r / 3.0) * most), cos.Length - 1); Array.Clear(re); Array.Clear(im);
            // sum c cos + s sin is the real part of the forward transform of c + i s.
            for (int k = 1; k <= partials && k < most; k++) { re[k] = cos[k]; im[k] = sin[k]; }
            fft.Transform(re, im);
            if (r == 0 && normalize) { double peak = 0; foreach (float v in re) peak = Math.Max(peak, Math.Abs(v)); if (peak > 0) scale = 1 / peak; }
            var t = tables[r] = new float[size + 1]; for (int i = 0; i < size; i++) t[i] = (float)(re[i] * scale); t[size] = t[0];
        }
    }
    /// <summary>The two tables for a frequency: with more partials, with fewer, and how much of the second.</summary>
    public void Pick(double hz, out float[] many, out float[] few, out float mix)
    {
        double at = Math.Clamp(1 + 3 * Math.Log2(hz > 0 ? hz / lowest : 0.5), 0, tables.Length - 1); int k = (int)at;
        many = tables[k]; few = tables[Math.Min(k + 1, tables.Length - 1)]; mix = (float)(at - k);
    }
    public float Read(double phase, float[] many, float[] few, float mix)
    {
        double x = phase * size; int k = (int)x; if (k >= size) k = 0; float w = (float)(x - k);
        float a = many[k] + w * (many[k + 1] - many[k]), b = few[k] + w * (few[k + 1] - few[k]);
        return a + mix * (b - a);
    }
}

internal static class WaveTables
{
    private static readonly Dictionary<(int, double), WaveTable> made = [];
    /// <summary>Makes the tables on the calling (page) thread, before an oscillator renders.</summary>
    public static void Prepare(double sampleRate) { for (int t = 1; t < 4; t++) Of(t, sampleRate); }
    /// <summary>1 square, 2 sawtooth, 3 triangle.</summary>
    public static WaveTable Of(int type, double sampleRate)
    {
        lock (made)
        {
            if (made.TryGetValue((type, sampleRate), out var t)) return t;
            var b = new float[8193];
            for (int k = 1; k < b.Length; k++)
                b[k] = (float)(type switch
                {
                    1 => (k & 1) == 1 ? 4 / (Math.PI * k) : 0,
                    2 => 2 / (Math.PI * k) * ((k & 1) == 1 ? 1 : -1),
                    _ => (k & 1) == 1 ? 8 / (Math.PI * Math.PI * k * k) * (((k - 1) / 2 & 1) == 0 ? 1 : -1) : 0,
                });
            return made[(type, sampleRate)] = new WaveTable(new float[b.Length], b, sampleRate, true);
        }
    }
}

internal sealed class AudioBufferData(float[][] channels, double sampleRate)
{
    public readonly float[][] Channels = channels;
    public readonly double SampleRate = sampleRate;
}
