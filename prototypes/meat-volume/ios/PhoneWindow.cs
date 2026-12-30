using System.Numerics;
using Engine.Gameplay;

namespace MeatVolumePrototype.Ios;

/// <summary>What the game sees instead of a desktop window. The game runs on a thread of its own; the screen's thread fills in the fingers and the pauses.</summary>
internal sealed class PhoneWindow(InputActionMap actions) : IDisposable
{
    private static readonly object gate = new();
    private static readonly List<PointerSample> waiting = [];
    private static bool open = true, paused, parked;
    private static PointerKey? finger;
    private static nint layer;
    /// <summary>All fingers count, not only the first; millimetres across the picture, on a panel with 460 points to the inch.</summary>
    public static volatile bool Both; 

    /// <summary>Finishes the picture under way before a pause: iOS stops an app that draws in the background.</summary>
    public Action? Parking;
    public nint Handle => layer;
    public bool IsOpen => Running;
    public static bool Running { get { lock (gate) return open; } }
#pragma warning disable CS0067 // no wheel on a phone
    public event Action<int>? PresentationWheel;
#pragma warning restore CS0067

    public InputActionSnapshot PumpEvents()
    {
        bool park; lock (gate) park = paused && open;
        if (park)
        {
            Parking?.Invoke();
            lock (gate) { parked = true; Monitor.PulseAll(gate); while (paused && open) Monitor.Wait(gate); parked = false; }
        }
        return actions.TakeSnapshot();
    }
    public PointerSample[] TakePointerEvents() { lock (gate) { var all = waiting.ToArray(); waiting.Clear(); return all; } }
    public void Dispose() { }

    // ---- the screen's thread ----
    public static void Show(nint to) => layer = to;
    /// <summary>One finger plays, like the left button. The picture is 16:9 in the middle of the screen; a finger beside it counts from its edge.</summary>
    public static void Touch(IReadOnlyList<PointerSample> samples, int width, int height)
    {
        float wide = Math.Min(width, height * 16f / 9), high = wide * 9 / 16; var corner = new Vector2(width - wide, height - high) / 2;
        lock (gate) foreach (var s in samples)
        {
            if (s.Kind == PointerEventKind.CancelAll) { finger = null; waiting.Add(s); continue; }
            if (s.Kind == PointerEventKind.Down && finger is null) finger = s.Pointer; else if (s.Pointer != finger && !Both) continue;
            var at = s.Position - corner;
            var kind = MeatFlank.Socket && s.Kind == PointerEventKind.Up &&
                (at.X < 0 || at.X >= wide || at.Y < 0 || at.Y >= high) ? PointerEventKind.Cancel : s.Kind;
            var own = s with { Kind = kind, Position = Vector2.Clamp(at, Vector2.Zero, new(wide - 1, high - 1)), SurfaceWidth = (int)wide, SurfaceHeight = (int)high };
            if (s.Kind == PointerEventKind.Down) waiting.Add(own with { Kind = PointerEventKind.Move }); // the place is known before the press, as with a mouse
            waiting.Add(own); if (s.Kind is PointerEventKind.Up or PointerEventKind.Cancel && s.Pointer == finger) finger = null;
        }
    }
    /// <summary>Returns when the game stands still. While it is still loading it can take longer; then iOS decides.</summary>
    public static bool Pause()
    {
        lock (gate)
        {
            paused = true; long until = Environment.TickCount64 + 3000;
            while (!parked && open && until - Environment.TickCount64 is > 0 and var left) Monitor.Wait(gate, (int)left);
            return parked;
        }
    }
    public static void Go() { lock (gate) { paused = false; Monitor.PulseAll(gate); } }
    public static void Close() { lock (gate) { open = false; Monitor.PulseAll(gate); } }
}
