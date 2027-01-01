using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

internal static class WebCooking
{
    [DllImport("__Internal", EntryPoint = "web_cook_limit")]
    internal static extern float Limit(int index);

    [DllImport("__Internal", EntryPoint = "web_cook_read")]
    internal static extern int Read(float core, float up, float down, float darkest, float black, float brown);

    internal enum Access { Blocked, Allowed, CheckView }
    [DllImport("__Internal", EntryPoint = "web_fire_access")]
    internal static extern Access FireAccess(int oven, int busy, int nearView, int yard, int wild, int rack);
}

// Browser-only transport. The pole owns the solver's stability limit and
// the current load, while the browser owns speed changes and their reasons.
internal sealed partial class MeatFastForward
{
    private enum Event { Cancel, Toggle, Begin, Observe, Pit, Controls }
    [DllImport("__Internal", EntryPoint = "web_cook_speed")]
    private static extern unsafe int Dispatch(Event action, int a, int b, int c, int* state);

    internal MeatFastForward() => Cancel();

    private unsafe int Send(Event action, int a = 0, int b = 0, int c = 0)
    {
        int* state = stackalloc int[3];
        int marks = Dispatch(action, a, b, c, state);
        Active = state[0] != 0;
        Ticks = state[1];
        Reason = state[2] switch
        {
            0 => null, 1 => "裏返しどき", 2 => "竿を回すころ", 3 => "食べごろ", 4 => "もうすぐ焦げる",
            _ => throw new InvalidOperationException("Unknown cooking stop")
        };
        return marks;
    }

    internal void Toggle() => Send(Event.Toggle);
    internal void Cancel() => Send(Event.Cancel);
    internal int Begin(MeatPole? pole, bool grate, float speed)
    {
        int limit = int.MaxValue;
        if (Active && pole != null)
        {
            if (pole.Busy) limit = 1;
            else foreach (var load in pole.Loads) limit = Math.Min(limit, load.Heat.Batch(speed));
        }
        Send(Event.Begin, grate ? 1 : 0, pole?.Occupied == true ? 1 : 0, limit);
        return Ticks;
    }
    internal void Observe(MeatGauge.Lump meat, bool onSpit, bool turning) =>
        meat.Marks = Send(Event.Observe, meat.Reading.Bits, meat.Marks, (onSpit ? 1 : 0) | (turning ? 2 : 0));
    internal void ObservePit(bool steaming, bool ready, bool hot, MeatEarthOven pit) =>
        Send(Event.Pit, steaming ? 1 : 0, (ready ? 1 : 0) | (hot ? 2 : 0), (pit.Ready ? 1 : 0) | (pit.Hot ? 2 : 0));
    internal void Controls(bool enabled, bool atFire) => Send(Event.Controls, enabled ? 1 : 0, atFire ? 1 : 0);
}
