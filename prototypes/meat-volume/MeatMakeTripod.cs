using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private static bool InStand(MakePart p, MakePart cut) => InStand(p, cut.At);
    private static bool InStand(MakePart p, Vector3 at) =>
        Math.Abs(p.At.X-at.X) < .138f+p.Extent.X && Math.Abs(p.At.Z-at.Z) < .138f+p.Extent.Z;

    internal static bool FitsStand(MakePart cut) =>
        FitsStand(cut.Half);

#if !WEB
    private static bool FitsStand(Vector3 half) =>
        half.X > 0 && half.Y <= .058f && Math.Max(half.X, half.Z) <= .138f;

#endif
    // Recognise the physical layout, including earlier saved copies of the
    // three-branch example. Loose branches elsewhere stay free to use by hand.
    private const float TripodSide = .225f, TripodBack = .215f;
    private enum LegSlot { None, Left, Right, Back }
    private LegSlot TripodLeg(MakePart p)
    {
        if (p.Kind != Branch || !p.Aligned || !OnBed(p) || Math.Abs(p.Bottom - Center.Y) > .003f) return LegSlot.None;
        var d = p.At - Center;
        if ((p.Angle & 1) == 0)
            return Math.Abs(d.X) < .003f && Math.Abs(d.Z + TripodBack) < .003f ? LegSlot.Back : LegSlot.None;
        if (Math.Abs(d.Z) >= .003f || Math.Abs(Math.Abs(d.X) - TripodSide) >= .003f) return LegSlot.None;
        return d.X < 0 ? LegSlot.Left : LegSlot.Right;
    }

#if !WEB
    internal bool TripodPlan
    {
        get
        {
            if (!Wild || Meat != null) return false;
            bool wood = false, left = false, right = false, back = false;
            foreach (var p in Parts)
            {
                if (p.Kind == Coal && OnBed(p) && Math.Abs(p.At.X - Center.X) < .003f &&
                    Math.Abs(p.At.Z - Center.Z) < .003f) wood = true;
                switch (TripodLeg(p))
                {
                    case LegSlot.Left: left = true; break;
                    case LegSlot.Right: right = true; break;
                    case LegSlot.Back: back = true; break;
                }
            }
            return wood && left && right && back;
        }
    }

    internal string? TripodBlock(int grain)
    {
        if (!TripodPlan) return null;
        if (!FitsStand(SizeFor(grain))) return "肉を小さく切ろう";
        return StandClear(Center, true) ? null : "火の周りを空けよう";
    }

    // A preview has no side effects. Put lashes the three legs only after it
    // has saved a single undo point for the cut and the complete stand.
    private MakePart? TripodSeat(MakePart food)
    {
        if (!FitsStand(food) || !StandClear(Center, true)) return null;
        var place = Seat(food, Center, true);
        if (place == null) return null;
        place.Suspension = 2;
        Rest(place, Parts);
        return place;
    }

    private bool StandClear(Vector3 at, bool example)
    {
        int free = 0;
        foreach (var p in Parts)
        {
            if (p.Kind == Branch && (example ? TripodLeg(p) != LegSlot.None : Wild ? p.Placed || p.Lashed : !p.Placed))
            {
                free++;
                continue;
            }
            if (p != Meat && OnBed(p) && InStand(p,at) && (p.Kind != Coal || p.Top > Center.Y+.058f))
                return false;
        }
        return free >= 3;
    }

    internal bool CanHang
    {
        get
        {
            if (Meat is not { Wrap:false } cut || !FitsStand(cut) ||
                Math.Abs(cut.At.X-Center.X) > RadiusX-.14f || Math.Abs(cut.At.Z-Center.Z) > RadiusZ-.14f) return false;
            return StandClear(cut.At, false);
        }
    }

    private void LashTripod(bool example = true)
    {
        int needed = 3;
        foreach (var p in Parts)
            if (p.Kind == Branch && (example ? TripodLeg(p) != LegSlot.None : Wild ? p.Placed : !p.Placed))
            {
                p.Lashed = true;
                p.Placed = false;
                if (--needed == 0) break;
            }
    }

    internal void Suspend(int level)
    {
        if (Meat is not { } cut || level > 0 && !CanHang) return;
        Scene.CookOn(true);
        Remember();
        if (level > 0 && cut.Suspension == 0) LashTripod(false);
        cut.Suspension = level;
        Changed();
    }

#endif
    internal Vector3 Foot(MakePart food, int n) => Foot(food.At, n);
    internal Vector3 Foot(Vector3 middle, int n)
    {
        var (sin,cos) = MathF.SinCos(n*MathF.Tau/3 - MathF.PI/2);
        var at = middle + new Vector3(cos*TripodReach,0,sin*TripodReach);
        return at with {Y=Floor(at.X,at.Z)};
    }
}
