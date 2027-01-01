namespace MeatVolumePrototype;

// One session per deer. Scene changes, audio and input belong to the caller.
internal sealed partial class MeatGameProgress
{
    internal const int PullFrames = 72, HoldFrames = 90;
    internal enum Cue { None = 0, Farewell = 1, WideView = 2, Stages = 3 }
    [Flags] internal enum Routes { Bench = 1, Deer = 2 }

#if !WEB
    // Native hosts have no TypeScript runtime. Web builds use web/WebProgress.cs.
    private const int BroadcastEnd = 520;

    internal int Plated { get; private set; }
    private bool offered;
    internal bool Offering => offered && Plated > 0 && Ending < 0;
    internal int Ending { get; private set; } = -1;
    internal MeatVerdict? Verdict { get; private set; }
    internal bool Done => Verdict != null;
    internal bool PlatterShot { get; private set; }
    internal int ReviewAt { get; private set; } = -1;
    internal MeatVerdict? Review => ReviewAt >= 0 ? Verdict : null;
    private int RevealAt => PlatterShot ? PullFrames + HoldFrames : 24;

    internal void Reset()
    {
        Plated = 0;
        Resume();
    }

    // Resume keeps the food and its previous count. Only adding another piece
    // should offer completion again.
    internal void Resume()
    {
        offered = PlatterShot = false;
        Verdict = null;
        ReviewAt = Ending = -1;
    }

    internal void Offer(bool show) => offered = show;

    internal bool UpdatePlate(int count)
    {
        bool added = count > Plated;
        if (added || count == 0) offered = added;
        Plated = count;
        return added;
    }

    // Older stages end their broadcast without scoring a plate.
    internal void BeginEnding(MeatVerdict? verdict, bool longPlate)
    {
        offered = false;
        Verdict = verdict;
        PlatterShot = Done && longPlate;
        ReviewAt = -1;
        Ending = 0;
    }

    internal bool Ended(bool chosen) => Done ? Ending >= RevealAt : Ending >= BroadcastEnd && !chosen;

    internal void Reveal()
    {
        if (Done && Ending < RevealAt) Ending = RevealAt;
    }

    internal Cue Advance(bool chosen)
    {
        if (Ending < 0) return Cue.None;
        return ++Ending switch
        {
            170 or 330 => Cue.Farewell,
            230 when !Done => Cue.WideView,
            BroadcastEnd when chosen && !Done => Cue.Stages,
            _ => Cue.None
        };
    }

    internal void ShowReview(bool open, int tick)
    {
        if (Done && Ending >= RevealAt) ReviewAt = open ? tick : -1;
    }

    internal static string Replay(MeatWildSite current, bool same, string[] args) =>
        (same ? current : current.Other()).Replay(args);

    internal static Routes Navigation(bool hasDeer, bool back, bool astray, bool atDeer, bool selecting)
    {
        if (!hasDeer && !back && !astray) return 0;
        if ((back || astray) && !atDeer && hasDeer && !selecting) return Routes.Bench | Routes.Deer;
        return back || !hasDeer ? Routes.Bench : Routes.Deer;
    }
#endif
}
