using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    private static bool InStand(MakePart p, MakePart cut) =>
        Math.Abs(p.At.X-cut.At.X) < .138f+p.Half.X && Math.Abs(p.At.Z-cut.At.Z) < .138f+p.Half.Z;

    internal bool CanHang
    {
        get
        {
            if (Meat is not { Wrap:false } cut || cut.Half.Y > .058f ||
                Math.Abs(cut.At.X-Center.X) > .16f || Math.Abs(cut.At.Z-Center.Z) > .11f) return false;
            int free = 0;
            foreach (var p in Parts)
            {
                if (p.Kind == Branch && !p.Placed) free++;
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
        int needed = level == 0 ? 0 : 3;
        foreach (var p in Parts)
            if (p.Kind == Branch && !p.Placed)
            {
                p.Lashed = needed > 0;
                if (p.Lashed) needed--;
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
