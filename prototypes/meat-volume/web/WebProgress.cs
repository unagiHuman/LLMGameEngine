using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

// Web-only adapter. The scene reads the last synchronous snapshot, and keeps
// the verdict payload for rendering. Only GameSession advances the session.
internal sealed unsafe partial class MeatGameProgress
{
    private enum Event { Reset = 0, Resume = 1, Offer = 2, Plate = 3, Finish = 4, Reveal = 5, Advance = 6, Review = 7 }
    [Flags] private enum Flag { Offering = 1, Scored = 2, PlatterShot = 4, Results = 8, BroadcastOver = 16 }

    [DllImport("__Internal", EntryPoint = "web_session")]
    private static extern int Dispatch(Event action, int value, int* snapshot);
    [DllImport("__Internal", EntryPoint = "web_forest")]
    internal static extern int Forest(int current, int same);
    [DllImport("__Internal", EntryPoint = "web_routes")]
    private static extern Routes QueryRoutes(int hasDeer, int back, int astray, int atDeer, int selecting);

    internal static Routes Navigation(bool hasDeer, bool back, bool astray, bool atDeer, bool selecting) =>
        QueryRoutes(hasDeer ? 1 : 0, back ? 1 : 0, astray ? 1 : 0, atDeer ? 1 : 0, selecting ? 1 : 0);

    private Flag flags;
    internal int Plated { get; private set; }
    internal int Ending { get; private set; }
    internal int ReviewAt { get; private set; }
    internal MeatVerdict? Verdict { get; private set; }
    internal MeatVerdict? Review => ReviewAt >= 0 ? Verdict : null;
    internal bool Done => (flags & Flag.Scored) != 0;
    internal bool Offering => (flags & Flag.Offering) != 0;
    internal bool PlatterShot => (flags & Flag.PlatterShot) != 0;
    internal bool Ended(bool chosen) => (flags & (chosen ? Flag.Results : Flag.Results | Flag.BroadcastOver)) != 0;

    internal MeatGameProgress() => Reset();

    private int Send(Event action, int value = 0)
    {
        int* snapshot = stackalloc int[4];
        int result = Dispatch(action, value, snapshot);
        Plated = snapshot[0];
        Ending = snapshot[1];
        ReviewAt = snapshot[2];
        flags = (Flag)snapshot[3];
        if (!Done) Verdict = null;
        return result;
    }

    internal void Reset() => Send(Event.Reset);
    internal void Resume() => Send(Event.Resume);
    internal void Offer(bool show) => Send(Event.Offer, show ? 1 : 0);
    internal bool UpdatePlate(int count) => Send(Event.Plate, count) != 0;
    internal void BeginEnding(MeatVerdict? verdict, bool longPlate)
    {
        Verdict = verdict;
        Send(Event.Finish, verdict == null ? -1 : longPlate ? PullFrames : 0);
    }
    internal void Reveal() => Send(Event.Reveal);
    internal Cue Advance(bool chosen) => Ending < 0 ? Cue.None : (Cue)Send(Event.Advance, chosen ? 1 : 0);
    internal void ShowReview(bool open, int tick) => Send(Event.Review, open ? tick : -1);
    internal static string Replay(MeatWildSite current, bool same, string[] args) =>
        new MeatWildSite(Forest(current.Number, same ? 1 : 0)).Replay(args);
}
