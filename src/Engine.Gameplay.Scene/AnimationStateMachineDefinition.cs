using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Gameplay.Scene;

public enum AnimationParameterKind { Boolean, Integer, Number, Trigger }
public enum AnimationComparison { IsTrue, IsFalse, Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual }
public enum AnimationTransitionInterruption { WaitForFade, ImmediateCut }
public sealed record AnimationParameterDefinition(string Name, AnimationParameterKind Kind, double DefaultValue = 0);
public sealed record AnimationCondition(string Parameter, AnimationComparison Comparison = AnimationComparison.IsTrue, double Value = 0);
public sealed record GltfAnimationStateDefinition(string Name, int ClipIndex, GltfAnimationSettings? Playback = null);
public sealed record GltfAnimationTransition(string? From, string To, IReadOnlyList<AnimationCondition>? Conditions = null,
    double FadeSeconds = .15, double? ExitNormalizedTime = null, int Priority = 0,
    AnimationTransitionInterruption Interruption = AnimationTransitionInterruption.WaitForFade, bool AllowSelf = false);

/// <summary>Owned, bounded, immutable animation graph. Null From denotes Any State; condition lists are conjunctions.</summary>
public sealed class AnimationStateMachineDefinition
{
    public ReadOnlyCollection<GltfAnimationStateDefinition> States { get; }
    public ReadOnlyCollection<AnimationParameterDefinition> Parameters { get; }
    public ReadOnlyCollection<GltfAnimationTransition> Transitions { get; }
    public string InitialState { get; }
    internal byte[] Signature { get; }
    internal Dictionary<string, int> StateIndices { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, int> ParameterIndices { get; } = new(StringComparer.Ordinal);
    internal int[] EvaluationOrder { get; }
    public AnimationStateMachineDefinition(IEnumerable<GltfAnimationStateDefinition> states, string initialState,
        IEnumerable<AnimationParameterDefinition>? parameters = null, IEnumerable<GltfAnimationTransition>? transitions = null)
    {
        ArgumentNullException.ThrowIfNull(states);
        var ownedStates = states.Take(65).ToArray(); var ownedParameters = parameters?.Take(65).ToArray() ?? [];
        var inputTransitions = transitions?.Take(257).ToArray() ?? [];
        if (ownedStates.Length is < 1 or > 64 || ownedParameters.Length > 64 || inputTransitions.Length > 256) throw new GameException("ANIMATION_STATE_CAPACITY");
        for (int i = 0; i < ownedStates.Length; i++)
        {
            var s = ownedStates[i]; if (s is null || !Name(s.Name) || s.ClipIndex < 0 || !StateIndices.TryAdd(s.Name, i)) throw new GameException("ANIMATION_STATE_DEFINITION");
            var p = s.Playback ?? new();
            if (!p.AutoPlay || !double.IsFinite(p.Speed) || p.Speed < 0 || p.Speed > 1e6) throw new GameException("ANIMATION_STATE_PLAYBACK");
            new TweenSettings { Iterations = p.Iterations, Loop = p.Loop, Reverse = p.Reverse }.Validate(); ownedStates[i] = s with { Playback = p };
        }
        if (initialState is null || !StateIndices.ContainsKey(initialState)) throw new GameException("ANIMATION_STATE_INITIAL"); InitialState = initialState;
        for (int i = 0; i < ownedParameters.Length; i++)
        {
            var p = ownedParameters[i]; if (p is null || !Name(p.Name) || !Enum.IsDefined(p.Kind) || !ParameterIndices.TryAdd(p.Name, i)) throw new GameException("ANIMATION_PARAMETER_DEFINITION");
            ValidateValue(p.Kind, p.DefaultValue); if (p.Kind == AnimationParameterKind.Trigger && p.DefaultValue != 0) throw new GameException("ANIMATION_PARAMETER_DEFINITION");
        }
        var ownedTransitions = new GltfAnimationTransition[inputTransitions.Length];
        for (int i = 0; i < inputTransitions.Length; i++)
        {
            var t = inputTransitions[i];
            if (t is null || t.To is null || !StateIndices.ContainsKey(t.To) || t.From is not null && !StateIndices.ContainsKey(t.From)
                || !double.IsFinite(t.FadeSeconds) || t.FadeSeconds < 0 || t.FadeSeconds > TweenSettings.MaximumElapsedSeconds
                || t.ExitNormalizedTime is double exit && (!double.IsFinite(exit) || exit < 0 || exit > 1e9)
                || !Enum.IsDefined(t.Interruption) || t.Interruption == AnimationTransitionInterruption.ImmediateCut && t.FadeSeconds != 0) throw new GameException("ANIMATION_TRANSITION_DEFINITION");
            var conditions = t.Conditions?.Take(17).ToArray() ?? [];
            if (conditions.Length > 16) throw new GameException("ANIMATION_STATE_CAPACITY");
            foreach (var c in conditions)
            {
                if (c is null || c.Parameter is null || !ParameterIndices.TryGetValue(c.Parameter, out int index) || !Enum.IsDefined(c.Comparison)) throw new GameException("ANIMATION_CONDITION_DEFINITION");
                var kind = ownedParameters[index].Kind;
                if (kind is AnimationParameterKind.Boolean or AnimationParameterKind.Trigger)
                { if (c.Comparison is not (AnimationComparison.IsTrue or AnimationComparison.IsFalse) || c.Value != 0) throw new GameException("ANIMATION_CONDITION_TYPE"); }
                else
                { if (c.Comparison is AnimationComparison.IsTrue or AnimationComparison.IsFalse) throw new GameException("ANIMATION_CONDITION_TYPE"); ValidateValue(kind, c.Value); }
            }
            ownedTransitions[i] = t with { Conditions = Array.AsReadOnly(conditions) };
        }
        States = Array.AsReadOnly(ownedStates); Parameters = Array.AsReadOnly(ownedParameters); Transitions = Array.AsReadOnly(ownedTransitions);
        EvaluationOrder = Enumerable.Range(0, ownedTransitions.Length).OrderByDescending(i => ownedTransitions[i].Priority).ThenBy(i => i).ToArray();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream); w.Write("animation-state-definition-v1"); w.Write(initialState); w.Write(ownedStates.Length);
        foreach (var s in ownedStates) { w.Write(s.Name); w.Write(s.ClipIndex); var p = s.Playback!; w.Write(p.Speed); w.Write(p.Iterations); w.Write((int)p.Loop); w.Write(p.Reverse); w.Write(p.AutoPlay); }
        w.Write(ownedParameters.Length); foreach (var p in ownedParameters) { w.Write(p.Name); w.Write((int)p.Kind); w.Write(p.DefaultValue); }
        w.Write(ownedTransitions.Length); foreach (var t in ownedTransitions)
        {
            w.Write(t.From ?? ""); w.Write(t.To); w.Write(t.FadeSeconds); w.Write(t.ExitNormalizedTime.HasValue); if (t.ExitNormalizedTime is double e) w.Write(e);
            w.Write(t.Priority); w.Write((int)t.Interruption); w.Write(t.AllowSelf); w.Write(t.Conditions!.Count);
            foreach (var c in t.Conditions) { w.Write(c.Parameter); w.Write((int)c.Comparison); w.Write(c.Value); }
        }
        w.Flush(); Signature = SHA256.HashData(stream.ToArray());
    }
    internal static void ValidateValue(AnimationParameterKind kind, double value)
    {
        if (!double.IsFinite(value) || kind is AnimationParameterKind.Boolean or AnimationParameterKind.Trigger && value is not (0 or 1)
            || kind == AnimationParameterKind.Integer && (value < int.MinValue || value > int.MaxValue || value != Math.Truncate(value))
            || kind == AnimationParameterKind.Number && Math.Abs(value) > 1e9) throw new GameException("ANIMATION_PARAMETER_VALUE");
    }
    private static bool Name(string? value) => !string.IsNullOrWhiteSpace(value) && Encoding.UTF8.GetByteCount(value) <= 128 && !value.Any(char.IsControl);
}
