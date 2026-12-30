using Engine.Assets.WebAudio;
using Engine.Rendering.AudioGraph;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game.Audio;

/// <summary>J22: the page's audio (globalThis.__audio, used by js/engine/audio.js). One per page load: a reload makes a
/// new one and disposes the old (its threads and devices stop). Nothing starts until the page makes an AudioContext:
/// a page without audio has no audio thread and opens no device.
/// Realtime contexts render on their own thread into WASAPI. In a fixed-step run (--capture, --self-test) a realtime
/// context renders on the page's thread, 1/60 s per frame, into no device (the PCM tap still gets it), so the result is
/// the same on every run. ENGINE_JS_AUDIO_PCM=&lt;path.wav&gt; writes what the first realtime context sends to the device.</summary>
internal sealed class WebAudioHost : IDisposable
{
    private sealed class Context
    {
        public WebAudioGraph Graph;
        // An offline context after its sound: the graph goes, the time and the params' values stay readable (node -1: the listener).
        public double FinalTime;
        public Dictionary<(int Node, int Param), double> FinalParams;
        public WasapiOutput Output;
        public bool Offline, Closed, Stepped;
        public PcmTap Tap;
        public readonly Dictionary<int, AudioBufferData> Buffers = [];
        public double StepCarry;
    }
    private readonly List<Context> contexts = [];
    private readonly bool stepped;
    private readonly string tapPath;
    // The device's rate is asked for while the page loads (opening Windows' audio takes some 70 ms); a page without sound does not wait for it.
    private static Task<(double Rate, string Device)> probed;
    public int Decoded, DecodeFailures, OfflineRenders;
    private readonly float[] stepLeft = new float[WebAudioGraph.Quantum], stepRight = new float[WebAudioGraph.Quantum], stepMix = new float[WebAudioGraph.Quantum * 2];

    /// <param name="generation">The page load (a development reload is 2, 3, ...): its tap file is &lt;name&gt;-gen&lt;n&gt;.wav.</param>
    public WebAudioHost(bool stepped, int generation = 1)
    {
        this.stepped = stepped;
        if (!stepped) probed ??= Task.Run(WasapiOutput.Probe);
        string tap = Environment.GetEnvironmentVariable("ENGINE_JS_AUDIO_PCM");
        tapPath = string.IsNullOrEmpty(tap) || generation <= 1 ? tap : Path.ChangeExtension(tap, null) + "-gen" + generation + Path.GetExtension(tap);
    }

    public JSValue Bind()
    {
        var o = JSValue.CreateObject();
        o["context"] = JSValue.CreateFunction("context", a => Create(a[0].GetValueDouble(), a[1].IsBoolean() && (bool)a[1]));
        o["post"] = JSValue.CreateFunction("post", a =>
        {
            var c = contexts[a[0].GetValueInt32()];
            if (c.Closed) return JSValue.Undefined;
            c.Graph.Post(new AudioCommand
            {
                Op = (AudioOp)a[1].GetValueInt32(), A = a[2].GetValueInt32(), B = a[3].GetValueInt32(), C = a[4].GetValueInt32(),
                X = a[5].GetValueDouble(), Y = a[6].GetValueDouble(), Z = a[7].GetValueDouble(), W = a[8].GetValueDouble(),
            });
            return JSValue.Undefined;
        });
        // A buffer for a source (the JS AudioBuffer's channels, copied: a later change to them is not heard, listed).
        o["buffer"] = JSValue.CreateFunction("buffer", a =>
        {
            var c = contexts[a[0].GetValueInt32()];
            if (c.Closed) return JSValue.Undefined;
            int node = a[1].GetValueInt32();
            AudioBufferData data = null;
            if (!a[2].IsNull() && !a[2].IsUndefined())
            {
                var arr = a[2]; int n = arr.GetArrayLength();
                var ch = new float[n][];
                for (int k = 0; k < n; k++) ch[k] = arr[k].GetTypedArrayData<float>().ToArray();
                data = new AudioBufferData(ch, a[3].GetValueDouble());
            }
            c.Graph.Post(new AudioCommand { Op = AudioOp.Attr, A = node, B = 0, Obj = data });
            return JSValue.Undefined;
        });
        // What a node needs beside numbers, made ready here on the page's thread. kind 0: the impulse response of a convolver (channels
        // or null; x: normalize); 1: a wave shaper's curve (or null); 2: IIR coefficients (feedforward then feedback; x: how many feedforward);
        // 3: a periodic wave (real and imaginary parts one after the other; x: normalize); 4: a value curve of param i from time x for y seconds;
        // 5: a wave shaper's oversampling (x: 1, 2 or 4).
        o["data"] = JSValue.CreateFunction("data", a =>
        {
            var g = contexts[a[0].GetValueInt32()].Graph; int node = a[1].GetValueInt32(), kind = a[2].GetValueInt32(), i = a[4].GetValueInt32(); double x = a[5].GetValueDouble(), y = a[6].GetValueDouble();
            if (g == null) return JSValue.Undefined;
            var c = new AudioCommand { Op = AudioOp.Attr, A = node, X = x }; bool none = a[3].IsNull();
            switch (kind)
            {
                case 0:
                    if (none) break;
                    var response = new float[a[3].GetArrayLength()][]; for (int k = 0; k < response.Length; k++) response[k] = a[3][k].GetTypedArrayData<float>().ToArray();
                    c.Obj = new ConvolverNode.Kernel(response, g.SampleRate, x != 0); break;
                case 1: if (!none) c.Obj = a[3].GetTypedArrayData<float>().ToArray(); break;
                case 2: c.Obj = a[3].GetTypedArrayData<double>().ToArray(); break;
                case 3: var all = a[3].GetTypedArrayData<float>(); c.B = 1; c.Obj = new WaveTable(all[..(all.Length / 2)].ToArray(), all[(all.Length / 2)..].ToArray(), g.SampleRate, x != 0); break;
                case 4: c.Op = AudioOp.Param; c.B = i; c.C = (int)AudioEvent.Curve; c.Y = y; c.Obj = a[3].GetTypedArrayData<float>().ToArray(); break;
                case 5: c.B = 1; c.Obj = WaveShaperNode.MakeStages((int)x); break;
            }
            g.Post(c);
            return JSValue.Undefined;
        });
        // getFrequencyResponse of a biquad filter: b0, b1, b2, a1, a2 into the array.
        o["biquad"] = JSValue.CreateFunction("biquad", a =>
        {
            var to = a[6].GetTypedArrayData<double>();
            (to[0], to[1], to[2], to[3], to[4]) = BiquadNode.Coefficients(a[0].GetValueInt32(), a[1].GetValueDouble(), a[2].GetValueDouble(), a[3].GetValueDouble(), a[4].GetValueDouble(), a[5].GetValueDouble());
            return JSValue.Undefined;
        });
        o["reduction"] = JSValue.CreateFunction("reduction", a => (double)((contexts[a[0].GetValueInt32()].Graph?.Find(a[1].GetValueInt32()) as DynamicsCompressorNode)?.Reduction ?? 0));
        o["time"] = JSValue.CreateFunction("time", a => { var c = contexts[a[0].GetValueInt32()]; return c.Graph?.CurrentTime ?? c.FinalTime; });
        o["param"] = JSValue.CreateFunction("param", a =>
        {
            var c = contexts[a[0].GetValueInt32()]; var g = c.Graph; int node = a[1].GetValueInt32(), index = a[2].GetValueInt32();
            if (g == null) return c.FinalParams.GetValueOrDefault((Math.Max(node, -1), index), double.NaN);
            if (node < 0) return g.Listener.All[index].Last;
            var n = g.Find(node);
            return n == null || index >= n.Params.Length ? double.NaN : n.Params[index].Last;
        });
        o["ended"] = JSValue.CreateFunction("ended", a =>
        {
            var g = contexts[a[0].GetValueInt32()].Graph;
            if (g == null) return JSValue.Null;
            var list = new List<int>();
            while (g.TakeEnded(out int id)) list.Add(id);
            if (list.Count == 0) return JSValue.Null;
            var r = JSValue.CreateArray(list.Count);
            for (int i = 0; i < list.Count; i++) r[i] = list[i];
            return r;
        });
        o["analyser"] = JSValue.CreateFunction("analyser", a =>
        {
            var g = contexts[a[0].GetValueInt32()].Graph;
            if (g?.Find(a[1].GetValueInt32()) is not AnalyserNode n) return JSValue.Undefined;
            int kind = a[2].GetValueInt32();
            if (kind is 0 or 2) n.Read(kind, a[3].GetTypedArrayData<float>(), default);
            else n.Read(kind, default, a[3].GetTypedArrayData<byte>());
            return JSValue.Undefined;
        });
        o["decode"] = JSValue.CreateFunction("decode", a =>
        {
            var bytes = a[0].GetTypedArrayData<byte>().ToArray();
            try
            {
                var b = AudioDecode.Decode(bytes, a[1].GetValueDouble());
                Decoded++;
                var r = JSValue.CreateArray(b.Channels.Length);
                for (int k = 0; k < b.Channels.Length; k++) r[k] = JSValue.CreateExternalArrayBuffer<float>(b.Channels[k].AsMemory());
                return r;
            }
            catch (AudioDecodeException e) { DecodeFailures++; return JSValue.CreateStringUtf16(e.Message); }
        });
        o["render"] = JSValue.CreateFunction("render", a => RenderOffline(a[0].GetValueInt32(), a[1].GetValueInt32()));
        o["state"] = JSValue.CreateFunction("state", a =>
        {
            var c = contexts[a[0].GetValueInt32()]; string s = (string)a[1];
            switch (s)
            {
                case "suspend": if (c.Output != null) c.Output.Suspended = true; c.Stepped = false; break;
                case "resume": if (c.Output != null) c.Output.Suspended = false; c.Stepped = stepped && !c.Offline; break;
                case "close": Close(c); break;
            }
            return JSValue.Undefined;
        });
        o["info"] = JSValue.CreateFunction("info", a =>
        {
            var c = contexts[a[0].GetValueInt32()]; var r = JSValue.CreateObject();
            r["sampleRate"] = c.Graph.SampleRate;
            r["baseLatency"] = WebAudioGraph.Quantum / c.Graph.SampleRate;
            r["outputLatency"] = c.Output == null ? 0 : c.Output.StreamLatency + c.Output.BufferFrames / Math.Max(1, c.Output.MixRate);
            r["error"] = c.Output?.Error ?? "";
            return r;
        });
        return o;
    }

    /// <summary>A media element's sound becomes a node of a context (js/engine/audio.js made its number).</summary>
    public void Attach(int context, int node, MediaTrack track)
    {
        var c = contexts[context]; if (c.Closed) return;
        var n = new MediaStreamNode(c.Graph, node, track); c.Graph.Post(new AudioCommand { Op = AudioOp.Create, A = node, Obj = n }); track.Reader = n;
    }

    private JSValue Create(double rate, bool offline)
    {
        var c = new Context { Offline = offline };
        if (!offline)
        {
            if (rate <= 0)
            {
                // Chrome: the device's mix rate. A fixed-step run does not open the device; it still asks for its rate.
                probed ??= Task.Run(WasapiOutput.Probe);
                rate = probed.GetAwaiter().GetResult().Rate;
            }
            c.Graph = new WebAudioGraph(rate);
            bool first = !contexts.Exists(x => !x.Offline);
            if (stepped) { c.Stepped = true; if (first && !string.IsNullOrEmpty(tapPath)) c.Tap = new PcmTap(tapPath) { Rate = (int)rate }; }
            else { c.Output = WasapiOutput.Start(c.Graph, first ? tapPath : null, wait: !OperatingSystem.IsWindows()); if (held) c.Output.Hold(true); }
        }
        else c.Graph = new WebAudioGraph(rate);
        contexts.Add(c);
        return contexts.Count - 1;
    }

    private JSValue RenderOffline(int id, int frames)
    {
        var c = contexts[id]; var g = c.Graph;
        int quanta = (frames + WebAudioGraph.Quantum - 1) / WebAudioGraph.Quantum;
        var l = new float[quanta * WebAudioGraph.Quantum]; var r = new float[l.Length];
        for (int q = 0; q < quanta; q++) g.Render(l.AsSpan(q * WebAudioGraph.Quantum, WebAudioGraph.Quantum), r.AsSpan(q * WebAudioGraph.Quantum, WebAudioGraph.Quantum));
        OfflineRenders++;
        var res = JSValue.CreateArray(2);
        res[0] = JSValue.CreateExternalArrayBuffer<float>(l.AsMemory(0, frames));
        res[1] = JSValue.CreateExternalArrayBuffer<float>(r.AsMemory(0, frames));
        return res;
    }

    /// <summary>A fixed-step run: the realtime contexts render seconds of sound on this (the page's) thread.</summary>
    public void Step(double seconds)
    {
        foreach (var c in contexts)
        {
            if (!c.Stepped || c.Closed) continue;
            c.StepCarry += seconds * c.Graph.SampleRate;
            while (c.StepCarry >= WebAudioGraph.Quantum)
            {
                c.Graph.Render(stepLeft, stepRight);
                if (c.Tap != null)
                {
                    for (int i = 0; i < WebAudioGraph.Quantum; i++) { stepMix[2 * i] = stepLeft[i]; stepMix[2 * i + 1] = stepRight[i]; }
                    c.Tap.Write(stepMix);
                }
                c.StepCarry -= WebAudioGraph.Quantum;
            }
        }
    }

    /// <summary>Frames of sound the realtime contexts gave to their devices.</summary>
    public long DeviceFrames => contexts.Sum(c => c.Output?.FramesWritten ?? 0);
    private bool held;
    /// <summary>Apple systems: the app loses (true) or gets back (false) the sound; the page's contexts and their time wait. Returns
    /// the first system error (0: none).</summary>
    public int Hold(bool on)
    {
        held = on; int first = 0;
        foreach (var c in contexts) if (!c.Closed && c.Output is { } output && output.Hold(on) is var status && first == 0) first = status;
        return first;
    }
    /// <summary>Apple systems: the sound service restarted and the queues are dead. New ones continue the same graphs.</summary>
    public void Reopen()
    {
        foreach (var c in contexts)
        {
            if (c.Closed || c.Output is not { } old) continue;
            bool suspended = old.Suspended; old.Dispose();
            c.Output = WasapiOutput.Start(c.Graph, null); c.Output.Suspended = suspended; if (held) c.Output.Hold(true);
        }
    }

    private static void Close(Context c)
    {
        if (c.Closed) return;
        c.Closed = true;
        if (c.Offline)
        {
            c.FinalTime = c.Graph.CurrentTime; c.FinalParams = [];
            for (int i = 0; i < c.Graph.Listener.All.Length; i++) c.FinalParams[(-1, i)] = c.Graph.Listener.All[i].Last;
            foreach (var (id, n) in c.Graph.ById) for (int i = 0; i < n.Params.Length; i++) c.FinalParams[(id, i)] = n.Params[i].Last;
            c.Graph = null;
        }
        c.Output?.Dispose();
        c.Tap?.Dispose();
    }

    /// <summary>For the summary JSON (null when the page made no realtime context).</summary>
    public Dictionary<string, object> Stats()
    {
        if (contexts.Count == 0 && Decoded == 0 && DecodeFailures == 0) return null;
        var o = new Dictionary<string, object>
        {
            ["audioThreadsLive"] = WasapiOutput.Live, ["audioThreadsStarted"] = WasapiOutput.Started,
            ["contexts"] = contexts.Count(c => !c.Offline), ["offlineContexts"] = contexts.Count(c => c.Offline), ["decoded"] = Decoded, ["decodeFailures"] = DecodeFailures,
        };
        var rt = contexts.FirstOrDefault(c => !c.Offline);
        if (rt != null)
        {
            o["sampleRate"] = rt.Graph.SampleRate; o["renderedFrames"] = rt.Graph.Frame; o["nodes"] = rt.Graph.Nodes.Count;
            o["mode"] = rt.Output != null ? OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() ? "audioqueue" : "wasapi" : "fixed-step";
            if (rt.Output is { } w)
            {
                o["device"] = w.Device; o["deviceError"] = w.Error ?? ""; o["mixRate"] = w.MixRate; o["bufferFrames"] = w.BufferFrames;
                o["wasapiWrites"] = w.Writes; o["wasapiFrames"] = w.FramesWritten; o["waitTimeouts"] = w.Underruns; o["blockAllocatedBytes"] = w.BlockBytes;
            }
            o["peak"] = Math.Round((double)rt.Graph.Peak, 6);
        }
        return o;
    }

    public void Dispose()
    {
        foreach (var c in contexts) Close(c);
    }
}
