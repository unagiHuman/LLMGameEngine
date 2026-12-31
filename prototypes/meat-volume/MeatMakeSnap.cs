using System.Numerics;
using static MeatVolumePrototype.MakeKind;

namespace MeatVolumePrototype;

internal sealed partial class MeatMake
{
    // Aim at the height of the supports, even over the empty gap at
    // their far ends. A ray through that gap can miss both on the floor.
    private Vector3 BridgePoint(MakePart source, Vector2 at, Vector3 point)
    {
        if (source.Upright || source.Kind is not (Branch or Slab or Food)) return point;
        var (eye, ray) = Scene.Ray(at);
        if (ray.Y >= -.035f) return point;
        int along = source.Angle % 2 == 0 ? 0 : 2;
        float highest = point.Y;
        foreach (var b in Parts)
        {
            if (!b.Placed || b.InFire || b.Id == source.Id || b.Top <= highest) continue;
            if (source.Kind == Food ? b.Kind != Branch : b.Kind != Stone) continue;
            var hit = eye + ray*((b.Top-eye.Y)/ray.Y);
            bool Under(MakePart q) =>
                Math.Abs(hit.X-q.At.X) < q.Half.X + source.Half.X - Epsilon &&
                Math.Abs(hit.Z-q.At.Z) < q.Half.Z + source.Half.Z - Epsilon;
            if (!Under(b)) continue;
            if (source.Kind != Food)
            {
                bool spanning = false;
                foreach (var s in Parts)
                {
                    if (s == b || s.Kind != Stone || !s.Placed || s.InFire ||
                        Math.Abs(s.Top-b.Top) > .001f || !Under(s)) continue;
                    if ((s.At[along]-hit[along]) * (b.At[along]-hit[along]) > 0) continue;
                    spanning = true;
                    break;
                }
                if (!spanning) continue;
            }
            point = hit;
            highest = b.Top;
        }
        return point;
    }

    private static bool OnBed(MakePart p) => p.Placed && !p.InFire && !p.OnPlate;

    // Only snap the moving piece. Re-settling after a support is pulled
    // changes heights, never the lateral positions of the remaining parts.
    private void Land(MakePart p, List<MakePart> below)
    {
        Rest(p, below);
        if (!Assist || p.Upright) return;
        if (p.Kind == Food) AcrossBranches(p, below);
        else if (p.Kind is Branch or Slab) Alongside(p, below);
    }

    private void Alongside(MakePart p, List<MakePart> below)
    {
        int side = p.Angle % 2 == 0 ? 2 : 0, along = 2-side;
        MakePart? row = null;
        foreach (var q in below)
            if (q.Id != p.Id && !q.Upright && OnBed(q) && q.Kind == p.Kind && q.Angle%2 == p.Angle%2 &&
                q.Tilt == 0 && Overlaps(p,q) && (row == null || q.Top > row.Top)) row = q;
        if (row == null) return;

        // For a fixed lengthwise position, each obstacle excludes an
        // interval. The closest free position must lie on one of its ends.
        float limit = (side == 2 ? RadiusZ : RadiusX) - p.Half[side];
        float best = Creating ? .016f : float.PositiveInfinity;
        var trial = p.Copy();
        float start = p.At[side];
        foreach (var q in below)
        {
            if (q.Id == p.Id || !OnBed(q) || q.Top <= row.Bottom + Epsilon ||
                Math.Abs(q.At[along]-p.At[along]) >= q.Half[along]+p.Half[along]-Epsilon) continue;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float next = q.At[side]+sign*(p.Half[side]+q.Half[side]);
                float distance = Math.Abs(next-start);
                if (distance >= best || Math.Abs(next-Center[side]) > limit+Epsilon) continue;
                trial.At[side] = next;
                Rest(trial, below);
                if (trial.Tilt != 0 || Math.Abs(trial.Bottom-row.Bottom) > .001f) continue;
                p.At = trial.At;
                p.Tilt = 0;
                p.Half.Y = trial.Half.Y;
                best = distance;
            }
        }
    }

    private void AcrossBranches(MakePart food, List<MakePart> below)
    {
        bool Supports(MakePart b) => b.Kind == Branch && OnBed(b) && Math.Abs(b.Top-food.Bottom)<.001f;
        bool onBranch = false;
        foreach (var q in below)
            if (Supports(q) && Overlaps(food,q)) { onBranch = true; break; }
        if (!onBranch) return;
        var aim = food.At;
        var result = aim;
        float best = Creating ? .045f * .045f : float.PositiveInfinity;
        MakePart? trial = null;
        foreach (var a in below)
        {
            if (!Supports(a)) continue;
            int side = a.Angle % 2 == 0 ? 2 : 0, along = 2-side;
            foreach (var b in below)
            {
                if (a.Id >= b.Id || !Supports(b) || a.Angle%2 != b.Angle%2) continue;
                if (!Overlaps(food,a) && !Overlaps(food,b)) continue;
                var at = aim;
                at[side] = (a.At[side] + b.At[side]) * .5f;
                if (Math.Abs(at[side]-a.At[side]) >= a.Half[side]+food.Half[side]-Epsilon) continue;
                float lo = Math.Max(a.At[along]-a.Half[along],b.At[along]-b.Half[along]);
                float hi = Math.Min(a.At[along]+a.Half[along],b.At[along]+b.Half[along]);
                if (lo > hi) continue;
                at[along] = Math.Clamp(aim[along],lo,hi);
                if (Math.Abs(at.X-Center.X)+food.Half.X > RadiusX || Math.Abs(at.Z-Center.Z)+food.Half.Z > RadiusZ) continue;
                float score = Vector3.DistanceSquared(at, aim);
                if (score >= best) continue;
                // A pair with a third stick between them would put a thin
                // slice back on the middle stick, only grazing the outer two.
                bool between = false;
                foreach (var c in below)
                    if (Supports(c) && c.Angle%2 == a.Angle%2 &&
                        Math.Abs(at[along]-c.At[along]) <= c.Half[along] &&
                        (a.At[side]-c.At[side])*(b.At[side]-c.At[side]) < 0)
                    { between = true; break; }
                if (between) continue;
                trial ??= food.Copy();
                trial.At = at;
                Rest(trial, below);
                if (Math.Abs(trial.Bottom-a.Top) > .001f) continue;
                result = trial.At;
                best = score;
            }
        }
        food.At = result;
    }
}
