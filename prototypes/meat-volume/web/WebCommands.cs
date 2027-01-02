using MeatVolumePrototype;

// The browser can name a discrete action. It cannot choose a grain, force an
// unavailable action or simulate a held gesture. Bit positions match progress.ts.
internal sealed class WebCommands(Func<List<MeatControl>> controls)
{
    private ControlId? pending;
    private int dial = -1;
    private bool continuation;
    private int made, goal, tries;
    private int beside;

    internal static int Bit(ControlId id) => id.Cooking switch
    {
        CookingAction.Visit or CookingAction.Clearing => 1 << 0,
        CookingAction.Side => 1 << 1,
        CookingAction.Overhead => 1 << 2,
        CookingAction.Hang => 1 << 3,
        CookingAction.Raise => 1 << 4,
        CookingAction.Lower => 1 << 5,
        CookingAction.Untie => 1 << 6,
        CookingAction.Undo => 1 << 7,
        CookingAction.Fast => 1 << 8,
        CookingAction.Normal => 1 << 9,
        CookingAction.None => id.Kind switch
        {
            ControlKind.Bench => 1 << 10,
            ControlKind.Deer => 1 << 11,
            ControlKind.Plate => 1 << 12,
            ControlKind.Finish => 1 << 13,
            ControlKind.Continue => 1 << 14,
            ControlKind.Review => 1 << 15,
            ControlKind.CloseReview => 1 << 16,
            ControlKind.Resume => 1 << 17,
            ControlKind.SameForest => 1 << 18,
            ControlKind.OtherForest => 1 << 19,
            ControlKind.Restart => 1 << 20,
            _ => 0
        },
        _ => 0
    };

    // Sent by craft.ts: a fire was made by hand, with these, and then the player wants to go there.
    private const int Kindled = 1 << 21, Pole = 1, Tripod = 2, ToYard = 4, ToBind = 8,
        Hearth = 16, Wall = 32, Pit = 64, Bury = 128, Unearth = 256, Loose = 512;
    // Where the cut hangs on a stand of the player's own: ten bits each of x, y and z, in millimetres.
    private const int Hook = 1 << 30;
    private int hook = -1;

    // Zero queries the available actions. A positive request reserves a single
    // unambiguous target until the next frame. No callbacks escape the frame.
    internal int Request(int request)
    {
        if (request == -1) { pending = null; return 0; }
        if (request > 0 && (request & Hook) != 0) { hook = request; return 1; }
        if (request > 0 && (request & Kindled) != 0) { made = request; return 1; }
        if (pending != null) return 0;
        if (request < -1)
        {
            // Keep the existing per-slot identity check on both angle controls.
            const int poses = 360*360*360;
            bool ball = request <= -1000000;
            int payload = ball ? -(request+1000000) : 0;
            int angle = ball ? payload%poses : request <= -1000 ? -(request+1000)%360 : -1;
            int handle = ball ? -2-payload/poses/2 : angle >= 0 ? -2+(request+1000)/360 : request;
            if (WebHud.Target(handle) is not { } id || ball != (id.Kind == ControlKind.MakeBall) ||
                (!ball && angle >= 0) != (id.Kind == ControlKind.MakeDial)) return 0;
            continuation = (payload/poses & 1) != 0;
            dial = angle;
            foreach (var control in controls())
                if (control.Id == id && control.Enabled) { pending = id; return 1; }
            return 0;
        }
        int seen = 0, duplicates = 0;
        ControlId? target = null;
        foreach (var control in controls())
        {
            if (!control.Enabled) continue;
            int bit = Bit(control.Id);
            duplicates |= seen & bit;
            seen |= bit;
            if (bit == request) target = control.Id;
        }
        int available = seen & ~duplicates;
        if (request == 0) return available;
        if (target == null || (request & available) == 0) return 0;
        pending = target;
        return 1;
    }

    internal void Dispatch(bool interrupted, MeatMake? yard)
    {
        if (hook >= 0 && yard != null)
        {
            yard.HangAt(new((hook & 1023) - 512, hook >> 10 & 1023, (hook >> 20 & 1023) - 512));
            hook = -1;
        }
        yard?.TellPit();
        if ((made & (Bury | Unearth)) != 0 && yard != null && !interrupted)
        {
            yard.ByHand((made & Bury) != 0, (made & Unearth) != 0);
            made = 0;
            return;
        }
        if (made != 0 && yard != null && !interrupted)
        {
            yard.TakeCampfire((made & Pole) != 0, (made & Tripod) != 0, (made & Hearth) != 0, (made & Wall) != 0, (made & Pit) != 0, (made & Loose) != 0);
            goal = made & (ToYard | ToBind);
            tries = 90;
            made = 0;
            return;
        }
        if (goal != 0 && !interrupted)
        {
            foreach (var control in controls())
                if (control.Enabled && (goal == ToYard ? Bit(control.Id) == 1 : control.Id.Kind == ControlKind.Whole))
                {
                    if (goal == ToYard) beside = 30;
                    goal = 0;
                    control.Do();
                    return;
                }
            if (--tries == 0) goal = 0;
            else if (tries == 80 && goal == ToBind)
                foreach (var control in controls())
                    if (control.Enabled && control.Id.Kind == ControlKind.Deer) { control.Do(); return; }
        }
        // Then stay beside the fire instead of looking down on it.
        if (beside > 0 && --beside < 28)
            foreach (var control in controls())
                if (control.Enabled && control.Id.Cooking == CookingAction.Side)
                {
                    beside = 0;
                    control.Do();
                    return;
                }
        if (pending is not { } id) return;
        pending = null;
        if (interrupted) return;
        foreach (var control in controls())
            if (control.Enabled && control.Id == id)
            {
                if (id.Kind != ControlKind.MakeDig) yard?.StopDigging();
                if (id.Kind == ControlKind.MakeDial) yard?.SetDial(dial);
                else if (id.Kind == ControlKind.MakeBall) yard?.SetBall(dial,continuation);
                else control.Do();
                return;
            }
    }
}
