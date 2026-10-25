using System.Collections.ObjectModel;
using Engine.Assets;
using Engine.Gameplay;

namespace Engine.Gameplay.Scene;

public sealed record AnimationStateChange(string From, string To, int TransitionIndex);
public sealed record GltfAnimationStateFrame(string State, string? PreviousState, double StateSeconds,
    GltfAnimationMixFrame Mix, AnimationStateChange? Change, ReadOnlyCollection<GltfAnimationEvent> Events);

/// <summary>Explicit presentation graph over the owned Mixer. One transition per positive Advance; failures publish nothing.</summary>
public sealed partial class GltfAnimationStateMachine
{
    private readonly GltfSceneAsset asset;
    private readonly GltfAnimationMarker[] markers;
    private readonly int capacity, initial, thread = Environment.CurrentManagedThreadId;
    private GltfAnimationMixer mixer;
    private double[] values;
    private int current, previous = -1;
    private GltfAnimationStateFrame frame;
    public AnimationStateMachineDefinition Definition { get; }
    public GltfAnimationStateFrame Frame => Volatile.Read(ref frame);
    public GltfAnimationStateMachine(GltfSceneAsset asset, AnimationStateMachineDefinition definition,
        IEnumerable<GltfAnimationMarker>? events = null, int eventCapacity = 256)
    {
        ArgumentNullException.ThrowIfNull(asset); ArgumentNullException.ThrowIfNull(definition); this.asset = asset; Definition = definition;
        foreach (var state in definition.States) _ = new GltfAnimationPlayer(asset, state.ClipIndex, state.Playback);
        markers = events?.Take(1025).ToArray() ?? []; capacity = eventCapacity; initial = current = definition.StateIndices[definition.InitialState];
        values = definition.Parameters.Select(p => p.DefaultValue).ToArray(); mixer = NewMixer(); frame = MakeFrame(null, []);
    }
    public GltfAnimationStateFrame Advance(double deltaSeconds)
    {
        Outside(); var candidate = CopyMixer(); candidate.Advance(deltaSeconds); var events = candidate.Frame.Events.ToArray();
        int nextCurrent = current, nextPrevious = candidate.Frame.Incoming is null ? -1 : previous;
        double[] nextValues = values; AnimationStateChange? change = null;
        if (deltaSeconds > 0 && !candidate.Frame.Paused)
        {
            var clock = candidate.Frame.Incoming ?? candidate.Frame.Primary;
            double normalized = clock.Clock.ElapsedSeconds / asset.Animations[Definition.States[current].ClipIndex].Duration;
            foreach (int index in Definition.EvaluationOrder)
            {
                var t = Definition.Transitions[index]; int target = Definition.StateIndices[t.To];
                if (t.From is not null && t.From != Definition.States[current].Name || target == current && !t.AllowSelf
                    || t.ExitNormalizedTime is double exit && normalized < exit
                    || candidate.Frame.Incoming is not null && t.Interruption == AnimationTransitionInterruption.WaitForFade
                    || !t.Conditions!.All(Matches)) continue;
                candidate.CrossfadeWithPlayback(Definition.States[target].ClipIndex, t.FadeSeconds, Definition.States[target].Playback!);
                nextPrevious = candidate.Frame.Incoming is null ? -1 : current; nextCurrent = target;
                nextValues = values.ToArray();
                foreach (var c in t.Conditions!) { int p = Definition.ParameterIndices[c.Parameter]; if (Definition.Parameters[p].Kind == AnimationParameterKind.Trigger && c.Comparison == AnimationComparison.IsTrue) nextValues[p] = 0; }
                change = new(Definition.States[current].Name, t.To, index); break;
            }
        }
        mixer = candidate; current = nextCurrent; previous = nextPrevious; values = nextValues; return Publish(change, events);
    }
    public void SetBoolean(string name, bool value) => Set(name, AnimationParameterKind.Boolean, value ? 1 : 0);
    public void SetInteger(string name, int value) => Set(name, AnimationParameterKind.Integer, value);
    public void SetNumber(string name, double value) => Set(name, AnimationParameterKind.Number, value);
    public void SetTrigger(string name) => Set(name, AnimationParameterKind.Trigger, 1);
    public void ResetTrigger(string name) => Set(name, AnimationParameterKind.Trigger, 0);
    public bool GetBoolean(string name) => Get(name, AnimationParameterKind.Boolean) != 0;
    public int GetInteger(string name) => (int)Get(name, AnimationParameterKind.Integer);
    public double GetNumber(string name) => Get(name, AnimationParameterKind.Number);
    public bool IsTriggerSet(string name) => Get(name, AnimationParameterKind.Trigger) != 0;
    public GltfAnimationStateFrame Pause() { Outside(); mixer.Pause(); return Publish(null, []); }
    public GltfAnimationStateFrame Play() { Outside(); mixer.ResumeClocks(); return Publish(null, []); }
    public GltfAnimationStateFrame Seek(double seconds) { Outside(); mixer.Seek(seconds); return Publish(null, []); }
    public SceneGraph CreatePose() { Outside(); return mixer.CreatePose(); }
    public void Apply(GltfAnimatedInstance instance) { Outside(); mixer.Apply(instance); }
    private GltfAnimationMixer NewMixer() => new(asset, Definition.States[initial].ClipIndex, Definition.States[initial].Playback, markers, capacity);
    private GltfAnimationMixer CopyMixer() { var result = NewMixer(); result.Restore(mixer.Save()); return result; }
    private void Set(string name, AnimationParameterKind kind, double value)
    { Outside(); int index = Parameter(name, kind); AnimationStateMachineDefinition.ValidateValue(kind, value); values[index] = value; Publish(null, []); }
    private double Get(string name, AnimationParameterKind kind) { Outside(); return values[Parameter(name, kind)]; }
    private int Parameter(string name, AnimationParameterKind kind)
    {
        if (name is null || !Definition.ParameterIndices.TryGetValue(name, out int index)) throw new GameException("ANIMATION_PARAMETER_MISSING");
        if (Definition.Parameters[index].Kind != kind) throw new GameException("ANIMATION_PARAMETER_TYPE"); return index;
    }
    private bool Matches(AnimationCondition c)
    {
        double value = values[Definition.ParameterIndices[c.Parameter]];
        return c.Comparison switch { AnimationComparison.IsTrue => value == 1, AnimationComparison.IsFalse => value == 0,
            AnimationComparison.Equal => value == c.Value, AnimationComparison.NotEqual => value != c.Value,
            AnimationComparison.Greater => value > c.Value, AnimationComparison.GreaterOrEqual => value >= c.Value,
            AnimationComparison.Less => value < c.Value, AnimationComparison.LessOrEqual => value <= c.Value, _ => false };
    }
    private GltfAnimationStateFrame MakeFrame(AnimationStateChange? change, GltfAnimationEvent[] events)
        => new(Definition.States[current].Name, previous < 0 ? null : Definition.States[previous].Name,
            (mixer.Frame.Incoming ?? mixer.Frame.Primary).Clock.ElapsedSeconds, mixer.Frame, change, Array.AsReadOnly(events));
    private GltfAnimationStateFrame Publish(AnimationStateChange? change, GltfAnimationEvent[] events)
    { var next = MakeFrame(change, events); Volatile.Write(ref frame, next); return next; }
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new GameException("ANIMATION_THREAD"); }
}
