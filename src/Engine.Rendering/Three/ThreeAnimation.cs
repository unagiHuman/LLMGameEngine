using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public const int InterpolateDiscrete = 2300;
    public const int InterpolateLinear = 2301;
    public const int InterpolateSmooth = 2302;
    public const int LoopOnce = 2200;
    public const int LoopRepeat = 2201;
    public const int LoopPingPong = 2202;

    /// <summary>Keyframes for one property path such as "bone1.quaternion", "Arm.position" or
    /// "Face.morphTargetInfluences[smile]". Values hold one item per time, in item order.</summary>
    public abstract class KeyframeTrack
    {
        public string name { get; }
        public double[] times { get; }
        public double[] values { get; }
        private int interpolation;
        internal abstract string ValueTypeName { get; }
        internal virtual bool Quaternion => false;

        protected KeyframeTrack(string name, IReadOnlyList<double> times, IReadOnlyList<double> values, int? interpolation)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(times);
            ArgumentNullException.ThrowIfNull(values);
            this.name = name;
            this.times = times.ToArray();
            this.values = values.ToArray();
            if (this.times.Length == 0 || this.values.Length % this.times.Length != 0 || this.values.Length == 0)
                throw new RenderContractException("THREE_TRACK_SHAPE",
                    $"KeyframeTrack '{name}' needs at least one time and the same number of values for every time ({this.values.Length} values for {this.times.Length} times).");
            for (int i = 0; i < this.times.Length; i++)
                if (!double.IsFinite(this.times[i]) || i > 0 && this.times[i] < this.times[i - 1])
                    throw new RenderContractException("THREE_TRACK_TIMES", $"KeyframeTrack '{name}' times must be finite and ascending.");
            if (this.values.Any(value => !double.IsFinite(value)))
                throw new RenderContractException("THREE_TRACK_VALUES", $"KeyframeTrack '{name}' values must be finite.");
            setInterpolation(interpolation ?? InterpolateLinear);
        }

        public int getValueSize() => values.Length / times.Length;
        public int getInterpolation() => interpolation;
        public KeyframeTrack setInterpolation(int value)
        {
            if (value == InterpolateSmooth)
                throw ThreeContract.Unsupported($"KeyframeTrack '{name}' InterpolateSmooth", "Use InterpolateLinear or InterpolateDiscrete.");
            if (value is not (InterpolateLinear or InterpolateDiscrete))
                throw new RenderContractException("THREE_TRACK_INTERPOLATION", "Use THREE.InterpolateLinear or THREE.InterpolateDiscrete.");
            interpolation = value;
            return this;
        }

        internal double Duration => times[^1];

        /// <summary>Write the value at time t into result (one item).</summary>
        internal void Sample(double t, Span<double> result)
        {
            int size = result.Length;
            if (t <= times[0] || times.Length == 1) { values.AsSpan(0, size).CopyTo(result); return; }
            if (t >= times[^1]) { values.AsSpan(values.Length - size, size).CopyTo(result); return; }
            int hi = Array.BinarySearch(times, t);
            if (hi >= 0)
            {
                // Exact key: the last key with this time.
                while (hi + 1 < times.Length && times[hi + 1] == t) hi++;
                values.AsSpan(hi * size, size).CopyTo(result);
                return;
            }
            hi = ~hi;
            int lo = hi - 1;
            if (interpolation == InterpolateDiscrete) { values.AsSpan(lo * size, size).CopyTo(result); return; }
            double span = times[hi] - times[lo];
            double f = span > 0 ? (t - times[lo]) / span : 0;
            if (Quaternion)
            {
                var a = new N.Quaternion((float)values[lo * 4], (float)values[lo * 4 + 1], (float)values[lo * 4 + 2], (float)values[lo * 4 + 3]);
                var b = new N.Quaternion((float)values[hi * 4], (float)values[hi * 4 + 1], (float)values[hi * 4 + 2], (float)values[hi * 4 + 3]);
                var q = N.Quaternion.Slerp(a, b, (float)f);
                (result[0], result[1], result[2], result[3]) = (q.X, q.Y, q.Z, q.W);
                return;
            }
            for (int i = 0; i < size; i++)
                result[i] = values[lo * size + i] + (values[hi * size + i] - values[lo * size + i]) * f;
        }
    }

    public sealed class VectorKeyframeTrack(string name, IReadOnlyList<double> times, IReadOnlyList<double> values, int? interpolation = null)
        : KeyframeTrack(name, times, values, interpolation)
    {
        internal override string ValueTypeName => "vector";
    }

    public sealed class QuaternionKeyframeTrack : KeyframeTrack
    {
        public QuaternionKeyframeTrack(string name, IReadOnlyList<double> times, IReadOnlyList<double> values, int? interpolation = null)
            : base(name, times, values, interpolation)
        {
            if (getValueSize() != 4)
                throw new RenderContractException("THREE_TRACK_SHAPE", $"QuaternionKeyframeTrack '{name}' needs 4 values (x, y, z, w) per time.");
        }
        internal override string ValueTypeName => "quaternion";
        internal override bool Quaternion => true;
    }

    public sealed class NumberKeyframeTrack(string name, IReadOnlyList<double> times, IReadOnlyList<double> values, int? interpolation = null)
        : KeyframeTrack(name, times, values, interpolation)
    {
        internal override string ValueTypeName => "number";
    }

    /// <summary>A named set of tracks. A negative duration is computed from the last key of all tracks.</summary>
    public sealed class AnimationClip
    {
        public string name { get; set; }
        public double duration { get; set; }
        public KeyframeTrack[] tracks { get; }

        public AnimationClip(string? name = null, double duration = -1, IReadOnlyList<KeyframeTrack>? tracks = null)
        {
            this.name = name ?? "";
            this.tracks = tracks?.ToArray() ?? [];
            if (this.tracks.Any(track => track is null)) throw new ArgumentNullException(nameof(tracks));
            this.duration = duration;
            if (duration < 0) resetDuration();
        }

        public AnimationClip resetDuration()
        {
            duration = tracks.Length == 0 ? 0 : tracks.Max(track => track.Duration);
            return this;
        }

        public static AnimationClip? findByName(IEnumerable<AnimationClip> clips, string name)
            => clips?.FirstOrDefault(clip => clip.name == name);
    }

    /// <summary>Plays clips on the objects under a root. Call update(seconds) once per frame; the result is
    /// written to the bound position, quaternion, scale and morphTargetInfluences before rendering.</summary>
    public sealed class AnimationMixer
    {
        private readonly Object3D root;
        private readonly List<AnimationAction> actions = [];
        private readonly Dictionary<(Object3D Node, string Property), Binding> bindings = new();
        public double time { get; private set; }
        public double timeScale { get; set; } = 1;

        public AnimationMixer(Object3D root) => this.root = root ?? throw new ArgumentNullException(nameof(root));

        public Object3D getRoot() => root;

        public AnimationAction clipAction(AnimationClip clip, Object3D? optionalRoot = null)
        {
            ArgumentNullException.ThrowIfNull(clip);
            var target = optionalRoot ?? root;
            if (existingAction(clip, target) is { } existing) return existing;
            var action = new AnimationAction(this, clip, target, clip.tracks.Select(track => Bind(target, track)).ToArray());
            actions.Add(action);
            return action;
        }

        public AnimationAction clipAction(string clipName, Object3D? optionalRoot = null)
            => actions.FirstOrDefault(action => action.Clip.name == clipName && action.Root == (optionalRoot ?? root)) ??
                throw new RenderContractException("THREE_ANIMATION_CLIP", $"AnimationMixer has no clip named '{clipName}'. Pass the AnimationClip object first.");

        public AnimationAction? existingAction(AnimationClip clip, Object3D? optionalRoot = null)
            => actions.FirstOrDefault(action => action.Clip == clip && action.Root == (optionalRoot ?? root));

        public AnimationMixer stopAllAction()
        {
            foreach (var action in actions) action.stop();
            return this;
        }

        public void uncacheClip(AnimationClip clip) => actions.RemoveAll(action => action.Clip == clip && Stop(action));
        public void uncacheAction(AnimationClip clip, Object3D? optionalRoot = null)
            => actions.RemoveAll(action => action.Clip == clip && action.Root == (optionalRoot ?? root) && Stop(action));
        private static bool Stop(AnimationAction action) { action.stop(); return true; }

        public AnimationMixer setTime(double seconds)
        {
            time = 0;
            foreach (var action in actions) action.time = 0;
            return update(seconds);
        }

        private Binding Bind(Object3D target, KeyframeTrack track)
        {
            var (node, property, key) = Resolve(target, track.name);
            int size = track.getValueSize();
            int expected = property switch { "position" or "scale" => 3, "quaternion" => 4, _ => 1 };
            if (size != expected)
                throw new RenderContractException("THREE_TRACK_SHAPE",
                    $"Track '{track.name}' has {size} values per key; {property} needs {expected}.");
            if (property == "quaternion" && !track.Quaternion)
                throw new RenderContractException("THREE_TRACK_TYPE", $"Track '{track.name}': animate quaternion with QuaternionKeyframeTrack.");
            string bindingKey = key is null ? property : $"{property}[{key}]";
            if (!bindings.TryGetValue((node, bindingKey), out var binding))
                bindings[(node, bindingKey)] = binding = new Binding(node, property, key, size);
            return binding;
        }

        private static (Object3D Node, string Property, string? Key) Resolve(Object3D root, string path)
        {
            int dot = path.LastIndexOf('.');
            if (dot < 0)
                throw new RenderContractException("THREE_TRACK_NAME", $"Track name '{path}' needs 'objectName.property', for example 'bone1.quaternion'.");
            string nodeName = path[..dot];
            string property = path[(dot + 1)..];
            string? key = null;
            int bracket = property.IndexOf('[');
            if (bracket >= 0 && property.EndsWith(']'))
            {
                key = property[(bracket + 1)..^1];
                property = property[..bracket];
            }
            if (property is not ("position" or "quaternion" or "scale" or "morphTargetInfluences"))
                throw ThreeContract.Unsupported($"Animation track property '{property}' in '{path}'",
                    "Animate position, quaternion, scale or morphTargetInfluences[name].");
            if (key is null && property == "morphTargetInfluences")
                throw ThreeContract.Unsupported($"Track '{path}' without a target index", "Name one target: 'mesh.morphTargetInfluences[name]'.");
            var node = nodeName.Length == 0 ? root : root.getObjectByName(nodeName) ?? SkinnedBone(root, nodeName);
            if (node is null)
                throw new RenderContractException("THREE_TRACK_TARGET",
                    $"Track '{path}': no object named '{nodeName}' under the mixer root '{root.name}'. Name the bone or mesh (object.name).");
            if (property == "morphTargetInfluences" && node is not Mesh)
                throw new RenderContractException("THREE_TRACK_TARGET", $"Track '{path}': '{nodeName}' is not a Mesh with morph targets.");
            return (node, property, key);
        }

        private static Object3D? SkinnedBone(Object3D root, string name)
        {
            Object3D? found = null;
            root.traverse(node =>
            {
                if (found is null && node is SkinnedMesh { skeleton: { } skeleton }) found = skeleton.getBoneByName(name);
            });
            return found;
        }

        public AnimationMixer update(double deltaTimeSeconds)
        {
            if (!double.IsFinite(deltaTimeSeconds))
                throw new RenderContractException("THREE_ANIMATION_TIME", "AnimationMixer.update requires finite seconds.");
            double delta = deltaTimeSeconds * timeScale;
            time += delta;
            foreach (var binding in bindings.Values) binding.Begin();
            foreach (var action in actions.ToArray())
                action.Advance(delta, time);
            foreach (var binding in bindings.Values) binding.Apply();
            return this;
        }

        internal void Dispatch(string type, AnimationAction action, int loopDelta = 0)
        {
            if (!listeners.TryGetValue(type, out var list)) return;
            foreach (var listener in list.ToArray()) listener(new AnimationEvent(type, action, loopDelta));
        }

        private readonly Dictionary<string, List<Action<AnimationEvent>>> listeners = new(StringComparer.Ordinal);
        public void addEventListener(string type, Action<AnimationEvent> listener)
        {
            ArgumentNullException.ThrowIfNull(listener);
            if (type is not ("finished" or "loop"))
                throw ThreeContract.Unsupported($"AnimationMixer event '{type}'", "Listen for 'finished' or 'loop'.");
            if (!listeners.TryGetValue(type, out var list)) listeners[type] = list = [];
            if (!list.Contains(listener)) list.Add(listener);
        }
        public void removeEventListener(string type, Action<AnimationEvent> listener)
        {
            if (listeners.TryGetValue(type, out var list)) list.Remove(listener);
        }

        /// <summary>One animated property. Actions add weighted samples; the remainder of weight 1 keeps the value
        /// the property had when it was first bound.</summary>
        internal sealed class Binding(Object3D node, string property, string? key, int size)
        {
            private readonly double[] original = Read(node, property, key, size);
            private readonly double[] accumulated = new double[size];
            private readonly double[] sample = new double[size];
            private double weight;
            internal int Size => size;

            private static double[] Read(Object3D node, string property, string? key, int size) => property switch
            {
                "position" => [node.position.x, node.position.y, node.position.z],
                "scale" => [node.scale.x, node.scale.y, node.scale.z],
                "quaternion" => [node.quaternion.x, node.quaternion.y, node.quaternion.z, node.quaternion.w],
                _ => [0]
            };

            internal void Begin()
            {
                weight = 0;
                Array.Clear(accumulated);
            }

            internal void Add(KeyframeTrack track, double t, double w)
            {
                if (w <= 0) return;
                track.Sample(t, sample);
                if (property == "quaternion")
                {
                    if (weight == 0) sample.CopyTo(accumulated, 0);
                    else
                    {
                        var q = N.Quaternion.Slerp(Q(accumulated), Q(sample), (float)(w / (weight + w)));
                        (accumulated[0], accumulated[1], accumulated[2], accumulated[3]) = (q.X, q.Y, q.Z, q.W);
                    }
                }
                else
                    for (int i = 0; i < size; i++) accumulated[i] += sample[i] * w;
                weight += w;
            }

            private static N.Quaternion Q(double[] v) => new((float)v[0], (float)v[1], (float)v[2], (float)v[3]);

            internal void Apply()
            {
                if (weight <= 0) return;
                var value = accumulated;
                if (property == "quaternion")
                {
                    var q = Q(accumulated);
                    if (weight < 1) q = N.Quaternion.Slerp(Q(original), q, (float)weight);
                    node.quaternion.set(N.Quaternion.Normalize(q));
                    return;
                }
                if (weight < 1)
                    for (int i = 0; i < size; i++) value[i] += original[i] * (1 - weight);
                switch (property)
                {
                    case "position": node.position.set(value[0], value[1], value[2]); break;
                    case "scale": node.scale.set(value[0], value[1], value[2]); break;
                    default:
                        var mesh = (Mesh)node;
                        var influences = mesh.morphTargetInfluences;
                        int index = int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number)
                            ? number
                            : mesh.morphTargetDictionary.TryGetValue(key!, out int named) ? named
                            : throw new RenderContractException("THREE_TRACK_TARGET",
                                $"Mesh '{mesh.name}' has no morph target named '{key}'. Its morphTargetDictionary has: {string.Join(", ", mesh.morphTargetDictionary.Keys)}.");
                        if ((uint)index >= (uint)influences.Length)
                            throw new RenderContractException("THREE_TRACK_TARGET", $"Mesh '{mesh.name}' has {influences.Length} morph targets; index {index} is outside.");
                        influences[index] = value[0];
                        break;
                }
            }
        }
    }

    public sealed record AnimationEvent(string type, AnimationAction action, int loopDelta);

    /// <summary>The playback state of one clip on one root: time, loop, speed and weight with fades.</summary>
    public sealed class AnimationAction
    {
        private readonly AnimationMixer mixer;
        private readonly AnimationMixer.Binding[] bindings;
        internal AnimationClip Clip { get; }
        internal Object3D Root { get; }
        public double time { get; set; }
        public double timeScale { get; set; } = 1;
        public double weight { get; set; } = 1;
        public bool enabled { get; set; } = true;
        public bool paused { get; set; }
        public int loop { get; set; } = LoopRepeat;
        public double repetitions { get; set; } = double.PositiveInfinity;
        public bool clampWhenFinished { get; set; }
        public bool zeroSlopeAtStart { get; set; } = true;
        public bool zeroSlopeAtEnd { get; set; } = true;
        private bool running;
        private int loopCount;
        private (double Start, double Duration, double From, double To)? fade;
        private (double Start, double Duration, double From, double To)? warping;
        private bool stopAfterFade;

        internal AnimationAction(AnimationMixer mixer, AnimationClip clip, Object3D root, AnimationMixer.Binding[] bindings)
            => (this.mixer, Clip, Root, this.bindings) = (mixer, clip, root, bindings);

        public AnimationClip getClip() => Clip;
        public AnimationMixer getMixer() => mixer;
        public Object3D getRoot() => Root;

        public AnimationAction play() { running = true; return this; }
        public AnimationAction stop()
        {
            running = false;
            fade = warping = null;
            stopAfterFade = false;
            return reset();
        }
        public AnimationAction reset()
        {
            paused = false;
            enabled = true;
            time = 0;
            loopCount = -1;
            return this;
        }
        public bool isRunning() => enabled && !paused && timeScale != 0 && running;
        public bool isScheduled() => running;

        public AnimationAction setLoop(int mode, double repetitions)
        {
            if (mode is not (LoopOnce or LoopRepeat or LoopPingPong))
                throw new RenderContractException("THREE_ANIMATION_LOOP", "Use THREE.LoopOnce, LoopRepeat or LoopPingPong.");
            loop = mode;
            this.repetitions = repetitions;
            return this;
        }

        public AnimationAction setEffectiveWeight(double value)
        {
            weight = value;
            fade = null;
            return this;
        }
        public double getEffectiveWeight() => enabled ? EffectiveWeight(mixer.time) : 0;
        public AnimationAction setEffectiveTimeScale(double value)
        {
            timeScale = value;
            warping = null;
            return this;
        }
        public double getEffectiveTimeScale() => timeScale;
        public AnimationAction setDuration(double seconds) { timeScale = Clip.duration / seconds; warping = null; return this; }
        public AnimationAction syncWith(AnimationAction action) { time = action.time; timeScale = action.timeScale; warping = null; return this; }
        public AnimationAction halt(double duration) => warp(timeScale, 0, duration);

        public AnimationAction fadeIn(double duration) => Fade(duration, 0, 1);
        public AnimationAction fadeOut(double duration) => Fade(duration, 1, 0);

        private AnimationAction Fade(double duration, double from, double to)
        {
            fade = (mixer.time, Math.Max(duration, 0), from * weight, to * weight);
            stopAfterFade = to == 0;
            return this;
        }

        public AnimationAction crossFadeFrom(AnimationAction fadeOutAction, double duration, bool warp = false)
        {
            ArgumentNullException.ThrowIfNull(fadeOutAction);
            fadeOutAction.fadeOut(duration);
            fadeIn(duration);
            if (warp)
            {
                double fadeInDuration = Clip.duration, fadeOutDuration = fadeOutAction.Clip.duration;
                if (fadeInDuration > 0 && fadeOutDuration > 0)
                {
                    fadeOutAction.warp(1, fadeOutDuration / fadeInDuration, duration);
                    this.warp(fadeInDuration / fadeOutDuration, 1, duration);
                }
            }
            return this;
        }

        public AnimationAction crossFadeTo(AnimationAction fadeInAction, double duration, bool warp = false)
        {
            ArgumentNullException.ThrowIfNull(fadeInAction);
            return fadeInAction.crossFadeFrom(this, duration, warp);
        }

        public AnimationAction warp(double startTimeScale, double endTimeScale, double duration)
        {
            warping = (mixer.time, Math.Max(duration, 0), startTimeScale, endTimeScale);
            return this;
        }
        public AnimationAction stopFading() { fade = null; stopAfterFade = false; return this; }
        public AnimationAction stopWarping() { warping = null; return this; }

        private double EffectiveWeight(double now)
        {
            if (fade is not { } f) return weight;
            double k = f.Duration <= 0 ? 1 : Math.Clamp((now - f.Start) / f.Duration, 0, 1);
            return f.From + (f.To - f.From) * k;
        }

        internal void Advance(double mixerDelta, double now)
        {
            if (!running || !enabled) return;
            double w = EffectiveWeight(now);
            if (fade is { } f && now - f.Start >= f.Duration)
            {
                weight = f.To;
                fade = null;
                if (stopAfterFade) { stopAfterFade = false; running = false; return; }
            }
            double scale = timeScale;
            if (warping is { } wp)
            {
                double k = wp.Duration <= 0 ? 1 : Math.Clamp((now - wp.Start) / wp.Duration, 0, 1);
                scale = wp.From + (wp.To - wp.From) * k;
                if (k >= 1) { timeScale = wp.To; warping = null; }
            }
            if (!paused) AdvanceTime(mixerDelta * scale);
            if (w <= 0) return;
            double t = LocalTime();
            foreach (var (binding, track) in bindings.Zip(Clip.tracks)) binding.Add(track, t, w);
        }

        private double LocalTime()
        {
            double duration = Clip.duration;
            if (loop == LoopPingPong && duration > 0 && (loopCount & 1) == 1) return duration - time;
            return time;
        }

        private void AdvanceTime(double delta)
        {
            double duration = Clip.duration;
            if (loopCount < 0) loopCount = 0;
            time += delta;
            if (duration <= 0) { time = 0; return; }
            if (loop == LoopOnce)
            {
                if (time >= duration || time < 0)
                {
                    time = Math.Clamp(time, 0, duration);
                    if (clampWhenFinished) paused = true; else enabled = false;
                    mixer.Dispatch("finished", this);
                }
                return;
            }
            if (time >= 0 && time < duration) return;
            int loops = (int)Math.Floor(time / duration);
            double limit = repetitions;
            if (loopCount + Math.Abs(loops) >= limit)
            {
                loopCount = (int)Math.Min(limit, int.MaxValue) - 1;
                time = delta > 0 ? duration : 0;
                if (clampWhenFinished) paused = true; else enabled = false;
                mixer.Dispatch("finished", this);
                return;
            }
            time -= loops * duration;
            loopCount += Math.Abs(loops);
            mixer.Dispatch("loop", this, loops);
        }
    }
}
