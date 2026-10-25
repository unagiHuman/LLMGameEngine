using System.Numerics;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public enum PointerInteractionKind { Enter, Exit, Down, Up, Click, DragStart, Drag, DragEnd, Cancel }
public readonly record struct PointerInteractionEvent(PointerInteractionKind Kind, PointerKey Pointer, RenderPickIdentity Target,
    Vector2 ScreenPosition, Vector3 WorldPosition, Vector3 WorldDelta, RenderPickHit? Hit);

/// <summary>Ordered click/drag events over an immutable CPU-mesh frame. Capture holds a registration incarnation,
/// not a reusable ObjectId. Drag projects onto the camera-facing plane through the original grab point.</summary>
public sealed class PointerInteraction
{
    private sealed class State
    {
        internal RenderPickHit? Hover, Press;
        internal Vector2 PressPixel;
        internal Vector2 LastPixel;
        internal Vector3 PlaneNormal, LastWorld;
        internal bool Dragging;
        internal ScreenViewport PressViewport;
    }
    private readonly Dictionary<PointerKey, State> states = [];
    private readonly float threshold;
    private readonly PointerButton button;
    private long sequence;
    public PointerInteraction(float dragThresholdPixels = 4, PointerButton button = PointerButton.Primary)
    {
        if (!float.IsFinite(dragThresholdPixels) || dragThresholdPixels < 0 || dragThresholdPixels > 1024 || !Enum.IsDefined(button))
            throw new GameException("POINTER_SETTINGS");
        threshold = dragThresholdPixels; this.button = button;
    }
    public long Sequence => sequence;
    public PointerInteractionEvent[] Process(PointerSample sample, RenderScenePicker picker, ScreenViewport viewport,
        Predicate<RenderPickIdentity>? filter = null)
    {
        ArgumentNullException.ThrowIfNull(picker);
        if (sample.Kind is not (PointerEventKind.Cancel or PointerEventKind.CancelAll)) viewport.Validate();
        if (sample.Sequence <= sequence || sample.Sequence <= 0) throw new GameException("POINTER_SEQUENCE");
        if (!Enum.IsDefined(sample.Kind) || !Enum.IsDefined(sample.Button) || !Enum.IsDefined(sample.Pointer.Source)
            || string.IsNullOrWhiteSpace(sample.Pointer.Device) || sample.Pointer.Device.Length > 128 || sample.Pointer.Id < 0
            || !float.IsFinite(sample.Position.X) || !float.IsFinite(sample.Position.Y)) throw new GameException("POINTER_SAMPLE");
        var output = new List<PointerInteractionEvent>();
        if (sample.Kind == PointerEventKind.CancelAll)
        {
            foreach (var entry in states) Cancel(entry.Key, entry.Value, sample.Position, output);
            states.Clear(); sequence = sample.Sequence; return output.ToArray();
        }
        if (sample.Kind is PointerEventKind.Down or PointerEventKind.Up && sample.Button != button)
        { sequence = sample.Sequence; return []; }
        bool exists = states.TryGetValue(sample.Pointer, out var state);
        if (sample.Kind == PointerEventKind.Cancel)
        {
            if (exists) { Cancel(sample.Pointer, state!, sample.Position, output); states.Remove(sample.Pointer); }
            sequence = sample.Sequence; return output.ToArray();
        }
        if (!exists && states.Count >= 32) throw new GameException("POINTER_COUNT");
        RenderPickHit? hover = picker.TryPick(sample.Position, viewport, out var hit, filter) ? hit : null;
        state ??= new(); if (!exists) states.Add(sample.Pointer, state); state.LastPixel = sample.Position;
        if (state.Press is { } previous && (!picker.Contains(previous.Identity) || state.PressViewport != viewport || filter is not null && !filter(previous.Identity)))
        {
            output.Add(Event(PointerInteractionKind.Cancel, sample.Pointer, previous, sample.Position, state.LastWorld));
            state.Press = null; state.Dragging = false;
        }
        if (state.Hover?.Identity != hover?.Identity)
        {
            if (state.Hover is { } old) output.Add(Event(PointerInteractionKind.Exit, sample.Pointer, old, sample.Position, old.Position));
            if (hover is { } next) output.Add(Event(PointerInteractionKind.Enter, sample.Pointer, next, sample.Position, next.Position));
        }
        state.Hover = hover;
        if (sample.Kind == PointerEventKind.Down)
        {
            if (state.Press is { } old) output.Add(Event(PointerInteractionKind.Cancel, sample.Pointer, old, sample.Position, state.LastWorld));
            state.Press = hover; state.Dragging = false; state.PressPixel = sample.Position; state.PressViewport = viewport;
            if (hover is { } down)
            {
                state.PlaneNormal = -Vector3.Normalize(picker.Camera.ViewDirection); state.LastWorld = down.Position;
                output.Add(Event(PointerInteractionKind.Down, sample.Pointer, down, sample.Position, down.Position));
            }
        }
        else if (state.Press is { } press)
        {
            if ((state.Dragging || Vector2.Distance(sample.Position, state.PressPixel) >= threshold)
                && ScreenRay.TryCreate(picker.Camera, sample.Position, viewport, out var ray, allowOutside: true)
                && ray.TryPlane(press.Position, state.PlaneNormal, out var world))
            {
                if (!state.Dragging)
                {
                    state.Dragging = true;
                    output.Add(Event(PointerInteractionKind.DragStart, sample.Pointer, press, sample.Position, press.Position));
                }
                if (world != state.LastWorld)
                {
                    output.Add(new(PointerInteractionKind.Drag, sample.Pointer, press.Identity, sample.Position, world, world - state.LastWorld, press));
                    state.LastWorld = world;
                }
            }
            if (sample.Kind == PointerEventKind.Up)
            {
                output.Add(Event(PointerInteractionKind.Up, sample.Pointer, press, sample.Position, state.LastWorld));
                if (state.Dragging) output.Add(Event(PointerInteractionKind.DragEnd, sample.Pointer, press, sample.Position, state.LastWorld));
                else if (hover?.Identity == press.Identity) output.Add(Event(PointerInteractionKind.Click, sample.Pointer, press, sample.Position, hover.Value.Position));
                state.Press = null; state.Dragging = false;
            }
        }
        if (sample.Kind == PointerEventKind.Up && sample.Pointer.Source == InputSource.Touch)
        {
            if (state.Hover is { } last) output.Add(Event(PointerInteractionKind.Exit, sample.Pointer, last, sample.Position, last.Position));
            states.Remove(sample.Pointer);
        }
        sequence = sample.Sequence; return output.ToArray();
    }
    public PointerInteractionEvent[] CancelAll()
    {
        var output = new List<PointerInteractionEvent>();
        foreach (var pair in states) Cancel(pair.Key, pair.Value, pair.Value.PressPixel, output);
        states.Clear(); return output.ToArray();
    }
    /// <summary>Reconcile stationary pointers with a new frame. Does not consume or invent native input sequence numbers.</summary>
    public PointerInteractionEvent[] Refresh(RenderScenePicker picker, ScreenViewport viewport, Predicate<RenderPickIdentity>? filter = null)
    {
        ArgumentNullException.ThrowIfNull(picker); viewport.Validate();
        var observations = states.Select(pair => (pair.Key, State: pair.Value,
            Hover: picker.TryPick(pair.Value.LastPixel, viewport, out var hit, filter) ? (RenderPickHit?)hit : null,
            Alive: pair.Value.Press is not { } press || pair.Value.PressViewport == viewport && picker.Contains(press.Identity) && (filter is null || filter(press.Identity)))).ToArray();
        var output = new List<PointerInteractionEvent>();
        foreach (var observation in observations)
        {
            var state = observation.State;
            if (!observation.Alive && state.Press is { } press)
            {
                output.Add(Event(PointerInteractionKind.Cancel, observation.Key, press, state.LastPixel, state.LastWorld));
                state.Press = null; state.Dragging = false;
            }
            if (state.Hover?.Identity != observation.Hover?.Identity)
            {
                if (state.Hover is { } old) output.Add(Event(PointerInteractionKind.Exit, observation.Key, old, state.LastPixel, old.Position));
                if (observation.Hover is { } next) output.Add(Event(PointerInteractionKind.Enter, observation.Key, next, state.LastPixel, next.Position));
            }
            state.Hover = observation.Hover;
        }
        return output.ToArray();
    }
    private static PointerInteractionEvent Event(PointerInteractionKind kind, PointerKey pointer, RenderPickHit hit, Vector2 pixel, Vector3 world)
        => new(kind, pointer, hit.Identity, pixel, world, Vector3.Zero, hit);
    private static void Cancel(PointerKey pointer, State state, Vector2 pixel, List<PointerInteractionEvent> output)
    {
        if (state.Press is { } press) output.Add(Event(PointerInteractionKind.Cancel, pointer, press, pixel, state.LastWorld));
        if (state.Hover is { } hover) output.Add(Event(PointerInteractionKind.Exit, pointer, hover, pixel, hover.Position));
    }
}
