using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private static bool InStand(MakePart p, MakePart cut) =>
        Math.Abs(p.At.X-cut.At.X) < .138f+p.Half.X && Math.Abs(p.At.Z-cut.At.Z) < .138f+p.Half.Z;

    internal static bool FitsStand(MakePart cut) =>
        cut.Half.Y <= .058f && Math.Max(cut.Half.X, cut.Half.Z) <= .138f;

    internal bool CanHang
    {
        get
        {
            if (Meat is not { Wrap:false } cut || !FitsStand(cut) ||
                Math.Abs(cut.At.X-Center.X) > RadiusX-.14f || Math.Abs(cut.At.Z-Center.Z) > RadiusZ-.14f) return false;
            int free = 0;
            foreach (var p in Parts)
            {
                if (p.Kind == Branch && (Wild ? p.Placed || p.Lashed : !p.Placed)) { free++; continue; }
                if (p != cut && OnBed(p) && InStand(p,cut) &&
                    (p.Kind != Coal || p.Top > Center.Y+.058f)) return false;
            }
            return free >= 3;
        }
    }

    internal void Suspend(int level)
    {
        if (Meat is not { } cut || level > 0 && !CanHang) return;
        Scene.CookOn(true);
        Remember();
        if (level > 0 && cut.Suspension == 0)
        {
            int needed = 3;
            foreach (var p in Parts)
                if (p.Kind == Branch && (Wild ? p.Placed : !p.Placed))
                {
                    p.Lashed = true;
                    p.Placed = false;
                    if (--needed == 0) break;
                }
        }
        cut.Suspension = level;
        Changed();
    }

    internal Vector3 Foot(MakePart food, int n)
    {
        var (sin,cos) = MathF.SinCos(n*MathF.Tau/3 - MathF.PI/2);
        var at = food.At + new Vector3(cos*.133f,0,sin*.133f);
        return at with {Y=Floor(at.X,at.Z)};
    }
}
