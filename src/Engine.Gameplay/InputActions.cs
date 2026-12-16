using System.Collections.ObjectModel;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay;

public enum InputSource { Keyboard, Mouse, Gamepad, Touch }
public enum InputActionMode { Button, Axis, Delta }
public sealed record InputActionBinding(string Action, InputSource Source, string Control,
    InputActionMode Mode = InputActionMode.Button, int Minimum = 0, int Maximum = 1,
    int Deadzone = 0, int Polarity = 1);
public sealed record InputControlSample(InputSource Source, string Device, string Control, int Value);
/// <summary>Immutable action state for one snapshot. Active is the held/nonzero value; there is no Held property.
/// Pressed and Released are accumulated edges since the previous snapshot, so a same-frame tap can set both.
/// Repeated reads do not consume edges. The next TakeSnapshot clears edges, retaining Active while held.
/// Cancelled marks input cancellation (focus loss / disconnect), which can also release the action.</summary>
/// <param name="ValueRaw">Aggregated Q32.32 value; nonzero means Active.</param>
/// <param name="Pressed">An activation edge occurred since the previous snapshot.</param>
/// <param name="Released">A release edge occurred since the previous snapshot.</param>
/// <param name="Cancelled">The input source was cancelled.</param>
public readonly record struct InputActionState(long ValueRaw, bool Pressed, bool Released, bool Cancelled)
{
    public float Value => (float)((double)ValueRaw / Fix64.Scale);
    /// <summary>Held state: true when ValueRaw is nonzero. Use Active instead of a nonexistent Held member.</summary>
    public bool Active => ValueRaw != 0;
}

/// <summary>Owned per-frame values. Reading a snapshot never consumes an edge or pointer delta.</summary>
public sealed class InputActionSnapshot
{
    private readonly IReadOnlyDictionary<string, InputActionState> states;
    internal InputActionSnapshot(long frame, Dictionary<string, InputActionState> states)
        : this(frame, new ReadOnlyDictionary<string, InputActionState>(states)) { }
    internal InputActionSnapshot(long frame, ReadOnlyDictionary<string, InputActionState> states)
    { Frame = frame; this.states = states; }
    public long Frame { get; }
    public IReadOnlyDictionary<string, InputActionState> Actions => states;
    public InputActionState this[string action] => states.TryGetValue(action, out var value) ? value : default;
}

/// <summary>Immutable window input. The table can be shared until any state or edge changes.</summary>
public readonly record struct InputActionValues(long Frame, IReadOnlyDictionary<string, InputActionState> Actions)
{
    public InputActionState this[string action] => Actions.TryGetValue(action, out var value) ? value : default;
}

/// <summary>Game-independent action aggregation. Values use Q32.32; Delta bindings retain input units.
/// Each source/device/control has independent state. Snapshots clear edges/deltas, never held values.</summary>
public sealed class InputActionMap
{
    /// <summary>Existing total binding capacity, across every source/action in one map.</summary>
    public const int MaximumBindings = 256;
    public int BindingCount => bindings.Length;
    public int RemainingBindingCapacity => MaximumBindings - bindings.Length;
    /// <summary>Check the proposed total before constructing a map. Does not validate each binding or change an existing map.</summary>
    public static void ValidateBindingCount(int count)
    {
        if (count is < 1 or > MaximumBindings)
            throw new GameException("ACTION_BINDINGS_LIMIT", $"currentCount={count}; minimum=1; maximum={MaximumBindings}; units=bindings per map. Check the full candidate count with InputActionMap.ValidateBindingCount before construction; no clipping occurs.");
    }
    private readonly InputActionBinding[] bindings;
    private readonly Dictionary<(InputSource Source, string Device, string Control), int> controls = [];
    private readonly Dictionary<string, InputActionMode> modes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> values = new(StringComparer.Ordinal);
    private readonly HashSet<string> pressed = new(StringComparer.Ordinal), released = new(StringComparer.Ordinal), cancelled = new(StringComparer.Ordinal);
    private ReadOnlyDictionary<string, InputActionState>? previousStates;
    private long frame;
    public InputActionMap(IEnumerable<InputActionBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        this.bindings = bindings.ToArray();
        ValidateBindingCount(this.bindings.Length);
        var unique = new HashSet<(string, InputSource, string)>();
        foreach (var binding in this.bindings)
        {
            if (binding is null || !Name(binding.Action) || !Name(binding.Control) || !Enum.IsDefined(binding.Source)
                || !Enum.IsDefined(binding.Mode) || binding.Polarity is not (-1 or 1)
                || binding.Minimum >= binding.Maximum || binding.Minimum < -1_000_000 || binding.Maximum > 1_000_000
                || binding.Minimum > 0 || binding.Maximum < 1 || binding.Deadzone < 0
                || binding.Deadzone >= binding.Maximum || binding.Minimum < 0 && binding.Deadzone >= -(long)binding.Minimum
                || binding.Mode == InputActionMode.Button && (binding.Minimum != 0 || binding.Maximum != 1 || binding.Deadzone != 0)
                || binding.Mode == InputActionMode.Delta && binding.Deadzone != 0
                || !unique.Add((binding.Action, binding.Source, binding.Control))) throw new GameException("ACTION_BINDING_INVALID");
            if (modes.TryGetValue(binding.Action, out var mode) && (mode == InputActionMode.Delta) != (binding.Mode == InputActionMode.Delta))
                throw new GameException("ACTION_MODE_CONFLICT");
            modes[binding.Action] = binding.Mode; values[binding.Action] = 0;
        }
    }
    public InputActionBinding[] Bindings => bindings.ToArray();
    public bool Accepts(InputSource source, string control) => bindings.Any(b => b.Source == source && b.Control == control);
    /// <summary>Unbound controls are ignored. Invalid bound samples are rejected before any state changes.</summary>
    public bool Submit(InputControlSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (!Enum.IsDefined(sample.Source) || !Name(sample.Device) || !Name(sample.Control)) throw new GameException("ACTION_SAMPLE_INVALID");
        var targets = bindings.Where(b => b.Source == sample.Source && b.Control == sample.Control).ToArray();
        if (targets.Length == 0) return false;
        if (targets.Any(b => sample.Value < b.Minimum || sample.Value > b.Maximum)) throw new GameException("ACTION_SAMPLE_RANGE");
        var key = (sample.Source, sample.Device, sample.Control);
        if (targets.Any(t => t.Mode != InputActionMode.Delta))
        {
            if (sample.Value == 0) controls.Remove(key);
            else
            {
                if (!controls.ContainsKey(key) && controls.Count >= 4096) throw new GameException("ACTION_CONTROLS_LIMIT");
                controls[key] = sample.Value;
            }
        }
        foreach (var target in targets)
        {
            if (target.Mode == InputActionMode.Delta)
            {
                long delta = checked((long)sample.Value * Fix64.Scale * target.Polarity);
                values[target.Action] = Math.Clamp(values[target.Action] + delta, -1_000_000L * Fix64.Scale, 1_000_000L * Fix64.Scale);
            }
            else UpdateValue(target.Action, false);
        }
        return true;
    }
    /// <summary>Focus loss, disconnected devices, and cancelled gestures release held actions explicitly.</summary>
    public void Cancel(InputSource? source = null, string? device = null)
        => ReleaseControls(source, device, true);
    public void Release(InputSource source, string device) => ReleaseControls(source, device, false);
    private void ReleaseControls(InputSource? source, string? device, bool cancel)
    {
        foreach (var key in controls.Keys.Where(k => (source is null || k.Source == source) && (device is null || k.Device == device)).ToArray()) controls.Remove(key);
        foreach (string action in modes.Keys)
        {
            if (modes[action] == InputActionMode.Delta)
            {
                // Deltas already observed before cancellation remain in this frame's snapshot.
                continue;
            }
            UpdateValue(action, cancel);
        }
    }
    public InputActionSnapshot TakeSnapshot()
    {
        var snapshot = TakeValues();
        return new(snapshot.Frame, previousStates!);
    }

    /// <summary>Same immutable state and edge consumption without allocating a snapshot wrapper.</summary>
    public InputActionValues TakeValues()
    {
        // Snapshots own immutable state. Share the table while every value and edge
        // still matches, never mutate it when clearing deltas or advancing the frame.
        InputActionState State(KeyValuePair<string, long> entry) =>
            new(entry.Value, pressed.Contains(entry.Key), released.Contains(entry.Key), cancelled.Contains(entry.Key));
        if (previousStates is not null)
            foreach (var entry in values)
                if (previousStates[entry.Key] != State(entry)) { previousStates = null; break; }
        if (previousStates is null)
        {
            var result = new Dictionary<string, InputActionState>(values.Count, StringComparer.Ordinal);
            foreach (var entry in values) result.Add(entry.Key, State(entry));
            previousStates = new(result);
        }
        foreach (string action in modes.Keys) if (modes[action] == InputActionMode.Delta) values[action] = 0;
        pressed.Clear(); released.Clear(); cancelled.Clear();
        return new(++frame, previousStates);
    }
    private void UpdateValue(string action, bool cancel)
    {
        long total = 0;
        foreach (var binding in bindings.Where(b => b.Action == action))
            foreach (var control in controls.Where(c => c.Key.Source == binding.Source && c.Key.Control == binding.Control))
                total += Normalize(control.Value, binding);
        long next = Math.Clamp(total, -Fix64.Scale, Fix64.Scale), previous = values[action];
        if (previous == 0 && next != 0) pressed.Add(action);
        if (previous != 0 && next == 0) { released.Add(action); if (cancel) cancelled.Add(action); }
        values[action] = next;
    }
    private static long Normalize(int value, InputActionBinding binding)
    {
        long magnitude = Math.Abs((long)value);
        if (magnitude <= binding.Deadzone) return 0;
        long denominator = value < 0 ? -(long)binding.Minimum : binding.Maximum;
        long raw = (Fix64.FromInt64(magnitude - binding.Deadzone) / Fix64.FromInt64(denominator - binding.Deadzone)).Raw;
        return raw * (value < 0 ? -1 : 1) * binding.Polarity;
    }
    private static bool Name(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(char.IsControl);
}
