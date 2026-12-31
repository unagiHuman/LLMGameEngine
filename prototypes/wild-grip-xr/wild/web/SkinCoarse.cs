using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

public sealed partial class MeatSkin
{
    // Totals per simulated step (not per solver sweep). The counts only
    // include steps in which at least one point was actually interpolated.
    public static long CoarseSteps, CoarsePoints, CoarseLinks, CoarseActive;

    private readonly record struct Diamond(int Center, int A, int B, int C, int D);
    private Diamond[] diamonds = [];
    private readonly List<Diamond> interpolated = [];
    private readonly List<Link> coarseLinks = [];
    private bool[] omitted = [], inContact = [];
    private int savedLinks;

    // Wrap alternates the diagonals. Odd points have four neighbours, all
    // even, so these patches can share corners but never depend on one
    // another's interpolated centre. The cut and display mesh stay intact.
    private void RecordDiamonds(int[] slot, int width, int height)
    {
        var patches = new List<Diamond>(slot.Length / 2);
        for (int row = 1; row < height - 1; row++)
        for (int col = 1 + (row & 1); col < width - 1; col += 2)
        {
            int i = row * width + col;
            int n = slot[i], a = slot[i - 1], b = slot[i - width], c = slot[i + 1], d = slot[i + width];
            if (n < 0 || a < 0 || b < 0 || c < 0 || d < 0) continue;
            // Alternate the new diagonal to avoid a preferred bend direction.
            patches.Add((row & 1) == 0 ? new(n,a,b,c,d) : new(n,b,c,d,a));
        }
        diamonds = [.. patches];
    }

    private void ReduceSheet(bool[] known, bool[] fingers)
    {
        int count = x.Count;
        if (omitted.Length != count)
        {
            omitted = new bool[count];
            inContact = new bool[count];
            changed = true;
        }
        Array.Clear(inContact);
        foreach (var contact in layers)
        {
            var (a,b,c) = faces[contact.Face];
            inContact[contact.Point] = inContact[a] = inContact[b] = inContact[c] = true;
        }
        var at = CollectionsMarshal.AsSpan(x);
        int active = 0;
        foreach (bool free in known) if (free) ++active;
        interpolated.Clear();
        foreach (var patch in diamonds)
        {
            var (n,a,b,c,d) = patch;
            // Newly split corners are on the rim. Keep them, the entire grip
            // and the attached front at full resolution. Also retain sharply
            // folded or freshly detached points near the meat.
            bool reduce = known[n] && !rim[n] && drawn[n] && !inContact[n] && !fingers[n]
                && Interior(a) && Interior(b) && Interior(c) && Interior(d)
                && sheet[n] == sheet[a] && sheet[n] == sheet[b] && sheet[n] == sheet[c] && sheet[n] == sheet[d]
                && Vector3.DistanceSquared(at[n], place[n]) > .004f * .004f
                && Vector3.DistanceSquared(at[n], (at[a]+at[b]+at[c]+at[d])*.25f) < .002f * .002f;
            if (omitted[n] != reduce) { omitted[n] = reduce; changed = true; }
            if (!reduce) continue;
            known[n] = false;
            interpolated.Add(patch);
        }
        if (changed)
        {
            changed = false;
            coarseLinks.Clear();
            int original = 0;
            bool removedSide = false;
            // Knit emits each side followed by its optional fold. Removing
            // the four spokes also removes the folds they used to carry.
            foreach (ref readonly var l in links.AsSpan())
            {
                if (l.Firm == 1) removedSide = omitted[l.A] || omitted[l.B];
                if ((stuck[l.A] && stuck[l.B]) || Sleeps(l.A)) continue;
                ++original;
                if (!removedSide && !omitted[l.A] && !omitted[l.B]) coarseLinks.Add(l);
            }
            foreach (var (_,a,b,c,d) in interpolated)
            {
                coarseLinks.Add(new(a,c,Vector3.Distance(home[a],home[c]),1));
                coarseLinks.Add(new(b,d,Vector3.Distance(home[b],home[d]),fold));
            }
            savedLinks = original - coarseLinks.Count;
            busy = Apiece(coarseLinks);
        }
        if (interpolated.Count == 0) return;
        ++CoarseSteps;
        CoarsePoints += interpolated.Count;
        CoarseActive += active;
        CoarseLinks += savedLinks;

        bool Interior(int i) => known[i] && drawn[i] && !rim[i] && !fingers[i];
    }

    // Restore the fine mesh once for rendering, next-step collision detection
    // and the blade. Blend velocities as well so a reactivated point doesn't
    // inherit a speed from before the pull.
    private void FillSheet()
    {
        var at = CollectionsMarshal.AsSpan(x);
        var speed = CollectionsMarshal.AsSpan(v);
        foreach (var (n,a,b,c,d) in interpolated)
        {
            at[n] = (at[a]+at[b]+at[c]+at[d])*.25f;
            speed[n] = (speed[a]+speed[b]+speed[c]+speed[d])*.25f;
        }
    }
}
