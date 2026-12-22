using System.Diagnostics;
using Engine.Rendering;
using Engine.Rendering.AudioGraph;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>The browser's Web Audio classes with the browser's names, on the engine's audio graph (the one js-three games
    /// play through; js/audio.js is the same surface in JavaScript). A context renders 128 frames at a time on a thread of its own.</summary>
    public static class WebAudio
    {
        private static RenderContractException Unsupported(string what, string use) => new("THREE_AUDIO_UNSUPPORTED", $"{what}. {use}");
        private static double Finite(double v, string what)
            => double.IsFinite(v) ? v : throw new RenderContractException("THREE_AUDIO_VALUE", $"{what}: {v} is not a finite number.");
        private static double AtLeastZero(double v, string what)
            => Finite(v, what) >= 0 ? v : throw new RenderContractException("THREE_AUDIO_VALUE", $"{what}: {v} is negative.");
        private static RenderContractException State(string what) => new("THREE_AUDIO_STATE", what);

        /// <summary>The contexts, listeners and positional sounds of one scene.</summary>
        internal sealed class Session
        {
            internal readonly List<AudioContext> Contexts = [];
            internal readonly List<Object3D> Followers = []; // AudioListener and PositionalAudio, in creation order
            internal AudioContext? Shared;
            private double lastSeconds = double.NaN, delta;
            private long lastClock;

            /// <summary>Before a frame: the sound of a scene without a device renders up to the frame's time, then ended events.</summary>
            internal void Advance(double sceneSeconds)
            {
                bool live = WebAudioRuntime.Device is not null;
                long clock = Stopwatch.GetTimestamp();
                delta = double.IsNaN(lastSeconds) ? 0 : live ? Stopwatch.GetElapsedTime(lastClock, clock).TotalSeconds : Math.Max(0, sceneSeconds - lastSeconds);
                (lastSeconds, lastClock) = (sceneSeconds, clock);
                for (int i = 0; i < Contexts.Count; i++) Contexts[i].Frame(delta);
            }

            /// <summary>After the frame: listeners and positional sounds follow their objects.</summary>
            internal void Follow()
            {
                for (int i = 0; i < Followers.Count; i++)
                {
                    var follower = Followers[i];
                    Object3D root = follower;
                    while (root.parent is { } parent) root = parent;
                    if (!root.isScene && !root.isCamera) continue; // three.js updates what the drawn scene and camera hold
                    if (follower is THREE.AudioListener listener) listener.Follow(delta); else ((PositionalAudio)follower).Follow();
                }
            }

            internal void Close() { foreach (var c in Contexts.ToArray()) c.close(); }
        }

        internal static Session CurrentSession => window.Audio ??= new();

        public sealed class AudioContextOptions
        {
            /// <summary>0: the device's rate.</summary>
            public double sampleRate { get; init; }
            /// <summary>Accepted and not used: the engine always asks for a small buffer.</summary>
            public string latencyHint { get; init; } = "interactive";
        }

        public class BaseAudioContext
        {
            internal readonly WebAudioGraph Graph;
            internal readonly Dictionary<int, AudioScheduledSourceNode> Playing = [];
            private readonly List<Action> stateListeners = [];
            private int nextId = 1;

            private protected BaseAudioContext(double rate)
            {
                Graph = new(rate);
                destination = new(this);
                listener = new(this);
            }
            internal int NextId() => nextId++;
            internal void Post(AudioCommand c) { if (state != "closed") Graph.Post(c); }

            public double sampleRate => Graph.SampleRate;
            public double currentTime => Graph.CurrentTime;
            public AudioDestinationNode destination { get; }
            public AudioListener listener { get; }
            /// <summary>running, suspended or closed. There is no autoplay rule: a context runs from the start.</summary>
            public string state { get; private protected set; } = "running";
            public Action? onstatechange { get; set; }
            public void addEventListener(string type, Action callback)
            { if (type != "statechange") throw Unsupported($"AudioContext event '{type}'", "Use statechange."); stateListeners.Add(callback); }
            public void removeEventListener(string type, Action callback) => stateListeners.Remove(callback);
            private protected void SetState(string value)
            {
                if (state == value) return;
                state = value;
                onstatechange?.Invoke();
                foreach (var callback in stateListeners.ToArray()) callback();
            }

            public GainNode createGain() => new(this);
            public AudioBufferSourceNode createBufferSource() => new(this);
            public OscillatorNode createOscillator() => new(this);
            public PannerNode createPanner() => new(this);
            public AnalyserNode createAnalyser() => new(this);
            public BiquadFilterNode createBiquadFilter() => new(this);
            public AudioBuffer createBuffer(double numberOfChannels, double length, double sampleRate) => new(numberOfChannels, length, sampleRate);

            internal void PollEnded()
            {
                while (Graph.TakeEnded(out int id))
                    if (Playing.Remove(id, out var node)) node.Ended();
            }
        }

        public sealed class AudioContext : BaseAudioContext
        {
            private IWebAudioOutput? output;
            private PcmTap? tap;
            private readonly bool first;
            private readonly Session session;
            private double carry;
            private bool started;
            private static int taps;
            private float[]? left, right, mix;

            public AudioContext(AudioContextOptions? options = null) : base(Rate(options?.sampleRate ?? 0))
            {
                session = CurrentSession;
                first = session.Contexts.Count == 0;
                session.Contexts.Add(this);
            }
            private static double Rate(double asked) => asked == 0 ? WebAudioRuntime.Device?.SampleRate() ?? 48000
                : asked is >= 3000 and <= 768000 ? asked : throw new RenderContractException("THREE_AUDIO_VALUE", $"AudioContext sampleRate {asked} is outside [3000, 768000].");

            public double baseLatency => WebAudioGraph.Quantum / sampleRate;
            public double outputLatency => output?.Latency ?? 0;
            // In a browser these return promises; here they are done when they return.
            public void resume() { NotClosed(); if (output is not null) output.Suspended = false; SetState("running"); }
            public void suspend() { NotClosed(); if (output is not null) output.Suspended = true; SetState("suspended"); }
            public void close()
            {
                if (state == "closed") return;
                output?.Dispose(); output = null;
                tap?.Dispose(); tap = null;
                session.Contexts.Remove(this);
                if (ReferenceEquals(session.Shared, this)) session.Shared = null;
                Playing.Clear();
                SetState("closed");
            }
            private void NotClosed() { if (state == "closed") throw State("The AudioContext is closed."); }

            // The device opens with the first frame: a scene that is made only for Cook or a check stays silent.
            internal void Frame(double seconds)
            {
                if (!started)
                {
                    started = true;
                    string? path = first ? Environment.GetEnvironmentVariable("ENGINE_THREE_AUDIO_PCM") : null;
                    if (string.IsNullOrEmpty(path)) path = null;
                    // A development update starts the next scene while the old one still writes.
                    else if (Interlocked.Increment(ref taps) is > 1 and var n)
                        path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? "", $"{System.IO.Path.GetFileNameWithoutExtension(path)}-gen{n}{System.IO.Path.GetExtension(path)}");
                    if (WebAudioRuntime.Device is { } device)
                    {
                        output = device.Start(Graph, path);
                        output.Suspended = state == "suspended";
                        if (output.Error is { Length: > 0 } error) Console.Error.WriteLine(error.Replace("JS_AUDIO_", "THREE_AUDIO_"));
                    }
                    else if (path is not null) tap = new(path) { Rate = (int)sampleRate };
                }
                if (output is null && state == "running")
                {
                    carry += seconds * sampleRate;
                    if (carry >= WebAudioGraph.Quantum && left is null)
                        (left, right, mix) = (new float[WebAudioGraph.Quantum], new float[WebAudioGraph.Quantum], new float[2 * WebAudioGraph.Quantum]);
                    for (; carry >= WebAudioGraph.Quantum; carry -= WebAudioGraph.Quantum)
                    {
                        Graph.Render(left, right);
                        if (tap is null) continue;
                        for (int i = 0; i < WebAudioGraph.Quantum; i++) (mix![2 * i], mix[2 * i + 1]) = (left![i], right![i]);
                        tap.Write(mix);
                    }
                }
                PollEnded();
            }

            /// <summary>Decodes WAV, MP3 or AAC bytes at the context's rate, before it returns.</summary>
            public void decodeAudioData(byte[] audioData, Action<AudioBuffer> successCallback, Action<Exception>? errorCallback = null)
            {
                AudioBuffer buffer;
                try { buffer = DecodeSound(audioData, sampleRate, "decodeAudioData"); }
                catch (RenderContractException error) when (errorCallback is not null) { errorCallback(error); return; }
                successCallback(buffer);
            }
        }

        internal static AudioBuffer DecodeSound(byte[] bytes, double rate, string what)
        {
            if (WebAudioRuntime.Decode is not { } decode) throw new RenderContractException("THREE_AUDIO_DECODER", $"{what}: the host did not connect WebAudioPlayback.");
            try { return new(decode(bytes, rate)); }
            catch (Exception e) when (e.GetType().Name == "AudioDecodeException")
            { throw new RenderContractException("THREE_AUDIO_DECODE", $"{what}: {e.Message.Replace("JS_AUDIO_", "")}"); }
        }

        public sealed class AudioParam
        {
            private readonly BaseAudioContext context;
            internal readonly int Node, Index;
            private double set, setAt = -1;
            internal AudioParam(BaseAudioContext context, int node, int index, double value, double min, double max, string rate)
            { this.context = context; Node = node; Index = index; defaultValue = value; minValue = min; maxValue = max; automationRate = rate; }
            public double defaultValue { get; }
            public double minValue { get; }
            public double maxValue { get; }
            public string automationRate { get; }
            /// <summary>The value of the last rendered quantum; just after a set, the value set.</summary>
            public double value
            {
                get
                {
                    if (context.currentTime == setAt) return set;
                    double last = Node < 0 ? context.Graph.Listener.All[Index].Last
                        : context.Graph.Find(Node) is { } n && Index < n.Params.Length ? n.Params[Index].Last : double.NaN;
                    return double.IsNaN(last) ? defaultValue : last;
                }
                set
                {
                    Finite(value, "AudioParam.value");
                    set = (float)Math.Min(Math.Max(value, minValue), maxValue); setAt = context.currentTime;
                    Post(AudioEvent.SetValueNow, setAt, value);
                }
            }
            private AudioParam Post(AudioEvent type, double x, double y, double z = 0, double w = 0)
            {
                context.Post(new() { Op = AudioOp.Param, A = Node, B = Index, C = (int)type, X = x, Y = y, Z = z, W = w });
                return this;
            }
            public AudioParam setValueAtTime(double value, double startTime)
                => Post(AudioEvent.SetValue, AtLeastZero(startTime, "setValueAtTime"), Finite(value, "setValueAtTime"));
            public AudioParam linearRampToValueAtTime(double value, double endTime)
                => Post(AudioEvent.LinearRamp, AtLeastZero(endTime, "linearRampToValueAtTime"), Finite(value, "linearRampToValueAtTime"), context.currentTime, this.value);
            public AudioParam exponentialRampToValueAtTime(double value, double endTime)
            {
                if (Finite(value, "exponentialRampToValueAtTime") == 0) throw new RenderContractException("THREE_AUDIO_VALUE", "exponentialRampToValueAtTime: the value is 0.");
                return Post(AudioEvent.ExponentialRamp, AtLeastZero(endTime, "exponentialRampToValueAtTime"), value, context.currentTime, this.value);
            }
            public AudioParam setTargetAtTime(double target, double startTime, double timeConstant)
                => Post(AudioEvent.SetTarget, AtLeastZero(startTime, "setTargetAtTime"), Finite(target, "setTargetAtTime"), AtLeastZero(timeConstant, "setTargetAtTime"));
            public AudioParam cancelScheduledValues(double cancelTime) => Post(AudioEvent.Cancel, AtLeastZero(cancelTime, "cancelScheduledValues"), 0);
            public AudioParam cancelAndHoldAtTime(double cancelTime) => Post(AudioEvent.CancelAndHold, AtLeastZero(cancelTime, "cancelAndHoldAtTime"), 0);
        }

        public abstract class AudioNode
        {
            private static readonly string[] Modes = ["max", "clamped-max", "explicit"], Interpretations = ["speakers", "discrete"];
            internal readonly int Id;
            private double count = 2;
            private string mode, interpretation = "speakers";

            private protected AudioNode(BaseAudioContext context, AudioNodeKind kind, int inputs, int outputs, string mode = "max")
            {
                ArgumentNullException.ThrowIfNull(context);
                this.context = context; numberOfInputs = inputs; numberOfOutputs = outputs; this.mode = mode;
                if (kind == AudioNodeKind.Destination) { GC.SuppressFinalize(this); return; }
                Id = context.NextId();
                context.Post(new() { Op = AudioOp.Create, A = Id, B = (int)kind });
            }
            // The script dropped the node: the graph drops it when nothing plays through it.
            ~AudioNode() => context?.Post(new() { Op = AudioOp.Release, A = Id });

            public BaseAudioContext context { get; }
            public double numberOfInputs { get; }
            public double numberOfOutputs { get; }
            public double channelCount
            {
                get => count;
                set { if (value is not (1 or 2)) throw Unsupported($"channelCount {value}", "The engine mixes 1 or 2 channels."); Attribute(100, count = value); }
            }
            public string channelCountMode
            {
                get => mode;
                set
                {
                    if (Array.IndexOf(Modes, value) is var i && i < 0) return;
                    if (i == 0 && this is PannerNode) throw Unsupported("PannerNode channelCountMode 'max'", "Use clamped-max or explicit.");
                    mode = value; Attribute(101, i);
                }
            }
            public string channelInterpretation
            {
                get => interpretation;
                set { if (Array.IndexOf(Interpretations, value) is var i && i >= 0) { interpretation = value; Attribute(102, i); } }
            }
            private protected void Attribute(int code, double value) => context.Post(new() { Op = AudioOp.Attr, A = Id, B = code, X = value });
            private protected void Choose(string[] names, ref string field, string value, int code)
            { if (Array.IndexOf(names, value) is var i && i >= 0) { field = value; Attribute(code, i); } } // a browser ignores other names
            private protected AudioParam Param(int index, double value, double min = float.MinValue, double max = float.MaxValue, string rate = "a-rate")
                => new(context, Id, index, value, min, max, rate);

            public AudioNode connect(AudioNode destination, double output = 0, double input = 0)
            {
                ArgumentNullException.ThrowIfNull(destination);
                if (destination.context != context) throw State("connect: the destination is in another AudioContext.");
                if (output >= numberOfOutputs || input >= destination.numberOfInputs)
                    throw new RenderContractException("THREE_AUDIO_VALUE", $"connect: output {output} or input {input} does not exist.");
                context.Post(new() { Op = AudioOp.Connect, A = Id, B = destination.Id, C = -1 });
                return destination;
            }
            public void connect(AudioParam destination, double output = 0)
            {
                if (destination.Node < 0) throw Unsupported("connect to an AudioListener param", "Set its value.");
                context.Post(new() { Op = AudioOp.Connect, A = Id, B = destination.Node, C = destination.Index });
            }
            public void disconnect() => context.Post(new() { Op = AudioOp.Disconnect, A = Id, B = -1, C = -2 });
            public void disconnect(AudioNode destination) => context.Post(new() { Op = AudioOp.Disconnect, A = Id, B = destination.Id, C = -1 });
            public void disconnect(AudioParam destination) => context.Post(new() { Op = AudioOp.Disconnect, A = Id, B = destination.Node, C = destination.Index });
        }

        public sealed class AudioDestinationNode : AudioNode
        {
            internal AudioDestinationNode(BaseAudioContext context) : base(context, AudioNodeKind.Destination, 1, 0, "explicit") { }
            public double maxChannelCount => 2;
        }

        /// <summary>context.listener. (THREE.AudioListener is the object in the scene that moves it.)</summary>
        public sealed class AudioListener
        {
            private readonly AudioParam[] p = new AudioParam[9];
            internal AudioListener(BaseAudioContext context)
            {
                for (int i = 0; i < 9; i++) p[i] = new(context, -1, i, i == 5 ? -1 : i == 7 ? 1 : 0, float.MinValue, float.MaxValue, "a-rate");
            }
            public AudioParam positionX => p[0];
            public AudioParam positionY => p[1];
            public AudioParam positionZ => p[2];
            public AudioParam forwardX => p[3];
            public AudioParam forwardY => p[4];
            public AudioParam forwardZ => p[5];
            public AudioParam upX => p[6];
            public AudioParam upY => p[7];
            public AudioParam upZ => p[8];
            public void setPosition(double x, double y, double z) => (p[0].value, p[1].value, p[2].value) = (x, y, z);
            public void setOrientation(double x, double y, double z, double xUp, double yUp, double zUp)
                => (p[3].value, p[4].value, p[5].value, p[6].value, p[7].value, p[8].value) = (x, y, z, xUp, yUp, zUp);
        }

        public sealed class GainNode : AudioNode
        {
            public GainNode(BaseAudioContext context) : base(context, AudioNodeKind.Gain, 1, 1) => gain = Param(0, 1);
            public AudioParam gain { get; }
        }

        public abstract class AudioScheduledSourceNode : AudioNode
        {
            private readonly List<Action> ended = [];
            private bool started;
            private protected AudioScheduledSourceNode(BaseAudioContext context, AudioNodeKind kind) : base(context, kind, 0, 1) { }
            public Action? onended { get; set; }
            public void addEventListener(string type, Action callback)
            { if (type != "ended") throw Unsupported($"sound source event '{type}'", "Use ended."); ended.Add(callback); }
            public void removeEventListener(string type, Action callback) => ended.Remove(callback);
            internal void Ended() { onended?.Invoke(); foreach (var callback in ended.ToArray()) callback(); }
            public void start(double when = 0) => Start(when, 0, -1);
            private protected void Start(double when, double offset, double duration)
            {
                if (started) throw State("start: the node was already started; make a new source for each sound.");
                AtLeastZero(when, "start");
                started = true;
                if (context.state != "closed") context.Playing[Id] = this;
                context.Post(new() { Op = AudioOp.Start, A = Id, X = when, Y = offset, Z = duration });
            }
            public void stop(double when = 0)
            {
                if (!started) throw State("stop: the node was not started.");
                context.Post(new() { Op = AudioOp.Stop, A = Id, X = AtLeastZero(when, "stop") });
            }
        }

        public sealed class AudioBufferSourceNode : AudioScheduledSourceNode
        {
            private AudioBuffer? data;
            private bool repeat;
            private double from, to;
            public AudioBufferSourceNode(BaseAudioContext context) : base(context, AudioNodeKind.BufferSource)
            { playbackRate = Param(0, 1, rate: "k-rate"); detune = Param(1, 0, rate: "k-rate"); }
            /// <summary>The samples are copied here: a later change to the buffer is not heard by this source.</summary>
            public AudioBuffer? buffer
            {
                get => data;
                set
                {
                    if (value is not null && data is not null) throw State("buffer: a buffer was already set.");
                    data = value;
                    context.Post(new() { Op = AudioOp.Attr, A = Id, B = 0, Obj = value?.Copy() });
                }
            }
            public AudioParam playbackRate { get; }
            public AudioParam detune { get; }
            public bool loop { get => repeat; set => Attribute(1, (repeat = value) ? 1 : 0); }
            public double loopStart { get => from; set => Attribute(2, from = Finite(value, "loopStart")); }
            public double loopEnd { get => to; set => Attribute(3, to = Finite(value, "loopEnd")); }
            public void start(double when, double offset) => Start(when, AtLeastZero(offset, "start"), -1);
            public void start(double when, double offset, double? duration)
                => Start(when, AtLeastZero(offset, "start"), duration is { } d ? AtLeastZero(d, "start") : -1);
        }

        public sealed class OscillatorNode : AudioScheduledSourceNode
        {
            private static readonly string[] Waves = ["sine", "square", "sawtooth", "triangle"];
            private string wave = "sine";
            public OscillatorNode(BaseAudioContext context) : base(context, AudioNodeKind.Oscillator)
            { frequency = Param(0, 440, -context.sampleRate / 2, context.sampleRate / 2); detune = Param(1, 0, -153600, 153600); }
            public string type { get => wave; set => Choose(Waves, ref wave, value, 0); }
            public AudioParam frequency { get; }
            public AudioParam detune { get; }
        }

        public sealed class PannerNode : AudioNode
        {
            private static readonly string[] Models = ["linear", "inverse", "exponential"], Pannings = ["equalpower", "HRTF"];
            private readonly AudioParam[] p = new AudioParam[6];
            private string distance = "inverse", panning = "equalpower";
            private double reference = 1, maximum = 10000, rolloff = 1, inner = 360, outer = 360, outerGain;
            public PannerNode(BaseAudioContext context) : base(context, AudioNodeKind.Panner, 1, 1, "clamped-max")
            {
                for (int i = 0; i < 6; i++) p[i] = Param(i, i == 3 ? 1 : 0);
                Attribute(0, 0);
            }
            /// <summary>HRTF is drawn as equalpower, as in a js-three game.</summary>
            public string panningModel { get => panning; set => Choose(Pannings, ref panning, value, 0); }
            public string distanceModel { get => distance; set => Choose(Models, ref distance, value, 1); }
            public double refDistance { get => reference; set => Attribute(2, reference = AtLeastZero(value, "refDistance")); }
            public double maxDistance
            {
                get => maximum;
                set => Attribute(3, maximum = Finite(value, "maxDistance") > 0 ? value : throw new RenderContractException("THREE_AUDIO_VALUE", "maxDistance is not positive."));
            }
            public double rolloffFactor { get => rolloff; set => Attribute(4, rolloff = AtLeastZero(value, "rolloffFactor")); }
            public double coneInnerAngle { get => inner; set => Attribute(5, inner = Finite(value, "coneInnerAngle")); }
            public double coneOuterAngle { get => outer; set => Attribute(6, outer = Finite(value, "coneOuterAngle")); }
            public double coneOuterGain
            {
                get => outerGain;
                set => Attribute(7, outerGain = value is >= 0 and <= 1 ? value : throw new RenderContractException("THREE_AUDIO_VALUE", "coneOuterGain is outside [0, 1]."));
            }
            public AudioParam positionX => p[0];
            public AudioParam positionY => p[1];
            public AudioParam positionZ => p[2];
            public AudioParam orientationX => p[3];
            public AudioParam orientationY => p[4];
            public AudioParam orientationZ => p[5];
            public void setPosition(double x, double y, double z) => (p[0].value, p[1].value, p[2].value) = (x, y, z);
            public void setOrientation(double x, double y, double z) => (p[3].value, p[4].value, p[5].value) = (x, y, z);
        }

        public sealed class AnalyserNode : AudioNode
        {
            private double size = 2048, min = -100, max = -30, smoothing = 0.8;
            public AnalyserNode(BaseAudioContext context) : base(context, AudioNodeKind.Analyser, 1, 1) { }
            public double fftSize
            {
                get => size;
                set => Attribute(0, size = value is >= 32 and <= 32768 && System.Numerics.BitOperations.IsPow2((int)value) && value == (int)value ? value
                    : throw new RenderContractException("THREE_AUDIO_VALUE", $"fftSize {value} is not a power of 2 in [32, 32768]."));
            }
            public double frequencyBinCount => size / 2;
            public double minDecibels { get => min; set => Attribute(1, min = value < max ? value : throw new RenderContractException("THREE_AUDIO_VALUE", "minDecibels is not below maxDecibels.")); }
            public double maxDecibels { get => max; set => Attribute(2, max = value > min ? value : throw new RenderContractException("THREE_AUDIO_VALUE", "maxDecibels is not above minDecibels.")); }
            public double smoothingTimeConstant
            { get => smoothing; set => Attribute(3, smoothing = value is >= 0 and <= 1 ? value : throw new RenderContractException("THREE_AUDIO_VALUE", "smoothingTimeConstant is outside [0, 1].")); }
            // Before the graph has taken the node in there is nothing to read, as in a js-three game.
            private Engine.Rendering.AudioGraph.AnalyserNode? Node => context.Graph.Find(Id) as Engine.Rendering.AudioGraph.AnalyserNode;
            public void getFloatFrequencyData(float[] array) => Node?.Read(0, array, default);
            public void getByteFrequencyData(byte[] array) => Node?.Read(1, default, array);
            public void getFloatTimeDomainData(float[] array) => Node?.Read(2, array, default);
            public void getByteTimeDomainData(byte[] array) => Node?.Read(3, default, array);
        }

        public sealed class BiquadFilterNode : AudioNode
        {
            private static readonly string[] Filters = ["lowpass", "highpass", "bandpass", "lowshelf", "highshelf", "peaking", "notch", "allpass"];
            private string filter = "lowpass";
            public BiquadFilterNode(BaseAudioContext context) : base(context, AudioNodeKind.Biquad, 1, 1)
            { frequency = Param(0, 350, 0, context.sampleRate / 2); detune = Param(1, 0, -153600, 153600); Q = Param(2, 1); gain = Param(3, 0, max: 1541); }
            public string type { get => filter; set => Choose(Filters, ref filter, value, 0); }
            public AudioParam frequency { get; }
            public AudioParam detune { get; }
            public AudioParam Q { get; }
            public AudioParam gain { get; }
        }

        public sealed class AudioBuffer
        {
            private readonly float[][] data;
            internal AudioBuffer(double channels, double length, double rate)
            {
                if (channels is not (>= 1 and <= 32) || channels != (int)channels) throw new RenderContractException("THREE_AUDIO_VALUE", $"AudioBuffer: {channels} channels.");
                if (length is not (>= 1 and <= int.MaxValue)) throw new RenderContractException("THREE_AUDIO_VALUE", $"AudioBuffer: length {length}.");
                if (rate is not (>= 3000 and <= 768000)) throw new RenderContractException("THREE_AUDIO_VALUE", $"AudioBuffer: sampleRate {rate} is outside [3000, 768000].");
                sampleRate = rate; data = new float[(int)channels][];
                for (int c = 0; c < data.Length; c++) data[c] = new float[(int)length];
            }
            internal AudioBuffer(AudioBufferData decoded) { data = decoded.Channels; sampleRate = decoded.SampleRate; }
            // The engine mixes stereo: a source plays the first two channels.
            internal AudioBufferData Copy() => new([.. data.Take(2).Select(c => (float[])c.Clone())], sampleRate);
            public double sampleRate { get; }
            public double length => data[0].Length;
            public double duration => length / sampleRate;
            public double numberOfChannels => data.Length;
            public float[] getChannelData(double channel) => channel >= 0 && channel < data.Length ? data[(int)channel]
                : throw new RenderContractException("THREE_AUDIO_VALUE", $"AudioBuffer: channel {channel} of {data.Length}.");
            public void copyFromChannel(float[] destination, double channelNumber, double bufferOffset = 0)
            {
                var s = getChannelData(channelNumber).AsSpan((int)Math.Min(bufferOffset, length));
                s[..Math.Min(destination.Length, s.Length)].CopyTo(destination);
            }
            public void copyToChannel(float[] source, double channelNumber, double bufferOffset = 0)
            {
                var d = getChannelData(channelNumber).AsSpan((int)Math.Min(bufferOffset, length));
                source.AsSpan(0, Math.Min(source.Length, d.Length)).CopyTo(d);
            }
        }
    }

    public sealed partial class WebGLRenderer
    {
        /// <summary>The host calls this before each frame with the scene's time: currentTime moves and sounds end.</summary>
        public void AdvanceAudio(double sceneSeconds)
        {
            if (sceneWindow.Audio is not { } session) return;
            var previous = currentWindow;
            currentWindow = sceneWindow;
            try { session.Advance(sceneSeconds); }
            finally { currentWindow = previous; }
        }
        /// <summary>The host calls this after each frame: sounds follow their objects.</summary>
        public void FollowAudio() => sceneWindow.Audio?.Follow();
        /// <summary>The host retires the scene: its sound stops and the device closes.</summary>
        public void CloseAudio() => sceneWindow.Audio?.Close();
    }
}
