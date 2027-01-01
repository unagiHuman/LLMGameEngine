using Engine.Gameplay;
using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

[Flags]
internal enum PlayResult
{
    Still = 1, Tap = 2, Deer = 4, Reveal = 8, Place = 16, Move = 32,
    Pit = 64, Button = 128, Accept = 256, Start = 512, Pinch = 1024, Wait = 2048
}

// Geometry and frame-local control identity stay with the scene. The browser
// reads one synchronous snapshot per transition, including within a single frame.
internal sealed class MeatInteraction
{
    internal int Selected { get; private set; } = -1;
    internal int Contact { get; private set; } = -1;
    internal MeatControl? Pressed { get; private set; }
    internal bool Closed => (flags & Flag.Closed) != 0;
    internal bool Extra => (flags & Flag.Extra) != 0;
    internal bool Knot => (flags & Flag.Knot) != 0;
    internal bool Manual => (flags & Flag.Manual) != 0;
    internal bool FromRock => (flags & Flag.FromRock) != 0;

    private enum Event { Reset, Inspect, Select, Contact, Rock, Plate, More, Tie, Camera,
        Deer, Reveal, Press, DropPress, Sample, Button, Travel, Begin }
    [Flags] private enum Flag { Closed = 1, Extra = 2, Knot = 4, Manual = 8, FromRock = 16, Pressed = 32 }
    [Flags] private enum Input { Down = 1, Up = 2, Cancel = 4, Flow = 8, Finger = 16, Still = 32,
        Placing = 64, Moving = 128, Pit = 256, Outside = 512, Same = 1024, Known = 2048, Owner = 4096, Pending = 8192 }
    private Flag flags;

    internal MeatInteraction() => Reset();
    internal void Reset() => Send(Event.Reset);
    internal void Travel() => Send(Event.Travel);
    internal void Inspect() => Send(Event.Inspect);
    internal void Select(int grain) => Send(Event.Select, grain);
    internal void Dismiss() => Select(-1);
    internal void Touch(int grain) => Send(Event.Contact, grain);
    internal void StartRockDrag() => Send(Event.Rock);
    internal void Plate(int grain) => Send(Event.Plate, grain);
    internal void More(bool open) => Send(Event.More, open ? 1 : 0);
    internal void Tie() => Send(Event.Tie);
    internal void Camera(bool manual) => Send(Event.Camera, manual ? 1 : 0);
    internal void Deer() => Send(Event.Deer);
    internal void Reveal() => Send(Event.Reveal);
    internal void Press(MeatControl control) { Pressed = control; Send(Event.Press); }
    internal void DropPress() => Send(Event.DropPress);

    private static Input Phase(PointerEventKind kind) => kind switch
    {
        PointerEventKind.Down => Input.Down, PointerEventKind.Up => Input.Up,
        PointerEventKind.Cancel or PointerEventKind.CancelAll => Input.Cancel, _ => 0
    };

    internal PlayResult Begin(int count, bool known, bool owner, bool pending)
    {
        Input input = (known ? Input.Known : 0) | (owner ? Input.Owner : 0) | (pending ? Input.Pending : 0);
        return Send(Event.Begin, (int)input, count);
    }

    internal PlayResult Sample(PointerEventKind kind, bool flow, bool finger, bool still,
        int age, float distance, MeatMake? yard, bool pit)
    {
        Input input = Phase(kind);
        if (flow) input |= Input.Flow;
        if (finger) input |= Input.Finger;
        if (still) input |= Input.Still;
        if (yard is { PlacingGrain: >= 0 }) input |= Input.Placing;
        if (yard is { Dragging:true, Held: not -2 }) input |= Input.Moving;
        if (pit) input |= Input.Pit;
        return Send(Event.Sample, (int)input, age, distance);
    }

    internal bool Button(PointerEventKind kind, bool outside, bool same) =>
        Send(Event.Button, (int)(Phase(kind) | (outside ? Input.Outside : 0) | (same ? Input.Same : 0))) == PlayResult.Accept;

#if WEB
    [DllImport("__Internal", EntryPoint = "web_interaction")]
    private static extern unsafe PlayResult Dispatch(Event action, int value, int detail, float distance, int* snapshot);
    private unsafe PlayResult Send(Event action, int value = 0, int detail = 0, float distance = 0)
    {
        int* snapshot = stackalloc int[3];
        var result = Dispatch(action, value, detail, distance, snapshot);
        Selected = snapshot[0];
        Contact = snapshot[1];
        flags = (Flag)snapshot[2];
        if ((flags & Flag.Pressed) == 0) Pressed = null;
        return result;
    }
#else
    private PlayResult onTap;
    private PlayResult Send(Event action, int value = 0, int detail = 0, float distance = 0)
    {
        Input input = (Input)value;
        switch (action)
        {
            case Event.Reset: Selected = Contact = -1; flags = 0; Pressed = null; onTap = 0; break;
            case Event.Travel: Dismiss(); flags &= ~(Flag.Manual | Flag.Closed); break;
            case Event.Inspect:
                flags &= ~(Flag.Closed | Flag.Extra);
                if (Selected >= 0) flags |= Flag.Closed;
                break;
            case Event.Select: Selected = value; flags &= ~(Flag.Knot | Flag.Extra); break;
            case Event.Contact: Contact = value; break;
            case Event.Rock: flags |= Flag.FromRock; break;
            case Event.Plate: Select(value); Contact = value; flags &= ~Flag.Closed; break;
            case Event.More: Set(Flag.Extra, value != 0); break;
            case Event.Tie: flags |= Flag.Knot; break;
            case Event.Camera: Set(Flag.Manual, value != 0); break;
            case Event.Deer: onTap = PlayResult.Deer; break;
            case Event.Reveal: onTap = PlayResult.Reveal; break;
            case Event.Press: break;
            case Event.DropPress: Pressed = null; break;
            case Event.Button:
                if ((input & Input.Outside) != 0) Pressed = null;
                bool accept = Pressed != null && (input & (Input.Up | Input.Same)) == (Input.Up | Input.Same);
                if ((input & (Input.Up | Input.Cancel)) != 0) Pressed = null;
                return accept ? PlayResult.Accept : 0;
            case Event.Begin:
                if ((input & Input.Pending) != 0) return PlayResult.Wait;
                if ((input & Input.Known) != 0 || detail >= 2) return 0;
                if (detail == 0) return PlayResult.Start;
                return (input & Input.Owner) != 0 ? PlayResult.Pinch : 0;
            case Event.Sample:
                if ((input & Input.Down) != 0)
                {
                    Contact = -1; flags &= ~Flag.FromRock; Pressed = null; onTap = 0;
                    return PlayResult.Still;
                }
                bool flow = (input & Input.Flow) != 0;
                bool still = (input & Input.Still) != 0 && distance <= (flow && (input & Input.Finger) != 0 ? .022f : .012f);
                PlayResult result = still ? PlayResult.Still : 0;
                if (still && (input & Input.Up) != 0 && (flow || detail < 30)) result |= PlayResult.Tap | onTap;
                if ((input & (Input.Up | Input.Cancel)) != 0)
                {
                    if (flow) Contact = -1;
                    onTap = 0;
                }
                if (!flow) return result;
                if ((input & Input.Placing) != 0 && Pressed == null) return result | PlayResult.Place;
                if ((input & Input.Moving) != 0) return result | PlayResult.Move;
                if ((input & Input.Pit) != 0) return result | PlayResult.Pit;
                return Pressed != null ? result | PlayResult.Button : result;
        }
        return 0;
    }

    private void Set(Flag flag, bool enabled) => flags = enabled ? flags | flag : flags & ~flag;
#endif
}
