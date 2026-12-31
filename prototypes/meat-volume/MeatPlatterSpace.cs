using System.Numerics;

namespace MeatVolumePrototype;

public sealed partial class MeatSoft
{
    // Check the nearest point on the footprint against the actual rounded rim.
    private static bool AcrossRim(MeatDish dish, Vector3 lo, Vector3 hi) =>
        dish.Over(new(Math.Clamp(dish.Middle.X, lo.X, hi.X), dish.Base,
            Math.Clamp(dish.Middle.Y, lo.Z, hi.Z)), .007f);

    private bool spansRim;

    // When the last serving leaves the platter the little bowl is already
    // back on the right, even if the roast is longer than the bare stone.
    private static Vector3 LeftOfBowl(MeatDish bowl, Vector3 at, Vector3 lo, Vector3 hi)
    {
        if (at.Z + hi.Z > bowl.Middle.Y - MeatDish.Edge && at.Z + lo.Z < bowl.Middle.Y + MeatDish.Edge)
            at.X = Math.Min(at.X, bowl.Middle.X - MeatDish.Edge - .007f - hi.X);
        return at;
    }

    // Choose a destination once when "to the stone" is pressed, so the hand
    // goes to free space directly. Check the actual footprint again on release.
    internal Vector3 AimForRock(int piece, Vector3 at)
    {
        if (Dish is not { } dish || !dish.LongPlate && carry?.FromDish == null) return at;
        var (lo, hi) = BoundsOf(piece, Quaternion.Identity, hand);
        if (lo.X > hi.X) return at;
        if (!dish.LongPlate) return LeftOfBowl(dish, at, lo, hi);
        if (!AcrossRim(dish, at + lo, at + hi)) return at;
        var rock = RockCuts(piece);
        rock.Add((piece, at + lo, at + hi));
        at += BesidePlate(dish, rock, rock.Count - 1);
        if (AcrossRim(dish, at + lo, at + hi)) at.Y += RaiseOverWood(piece, at - hand);
        return at;
    }

    internal void ClearRockByDish(int piece)
    {
        if (Dish is not { LongPlate: true } || piece < 0 || piece == NailedPiece ||
            IsServed(piece) || Pole?.On(piece) != null) return;
        SpaceForDish(-1, piece);
    }

    private List<(int Id, Vector3 Low, Vector3 High)> RockCuts(int except)
    {
        var rock = new List<(int Id, Vector3 Low, Vector3 High)>();
        int hung = NailedPiece;
        for (int id = 0; id < cellCount; id++)
        {
            if (!cells[id].Alive || cells[id].Piece != id || id == except || id == hung ||
                IsServed(id) || Pole?.On(id) != null) continue;
            var (lo, hi) = BoundsOf(id, Quaternion.Identity, default);
            var at = (lo + hi) * .5f;
            if (lo.X > hi.X || Math.Abs(at.X) > BoardHalf.X || Math.Abs(at.Z) > BoardHalf.Y ||
                lo.Y < BoardTop - .040f) continue;
            rock.Add((id, lo, hi));
        }
        return rock;
    }

    // Only on a change of plate or when putting a cut down. Leave all servings
    // and every free piece already clear of the wood where the player put them.
    private void SpaceForDish(int except, int only = -1)
    {
        if (Dish is not { } dish || HuntScene == null) return;
        bool lower = spansRim && only < 0;
        if (only < 0)
        {
            spansRim = false;
            slipping.Clear(); // Old slide destinations may now be inside the platter.
        }

        var rock = RockCuts(except);
        for (int i = 0; i < rock.Count; i++)
        {
            var (id, lo, hi) = rock[i];
            if (only >= 0 && id != only) continue;
            bool across = AcrossRim(dish, lo, hi);
            if (!across && !(lower && cells[id].Asleep && lo.Y > BoardTop + .004f)) continue;

            var by = across ? BesidePlate(dish, rock, i) : default;
            by.Y = BoardTop - lo.Y;
            if (AcrossRim(dish, lo + by, hi + by))
            {
                // In a very crowded arrangement the far end of a large cut
                // can still span the lip. Support it like a cut on the plate,
                // but keep it on the rock and out of the serving and its score.
                spansRim = true;
                by.Y += RaiseOverWood(id, by);
            }
            if (!cells[id].Asleep) by.Y = Math.Max(0, by.Y);
            if (by.LengthSquared() < 1e-10f) continue;
            Slide(id, by);
            rock[i] = (id, lo + by, hi + by);
        }
    }

    private float RaiseOverWood(int piece, Vector3 by)
    {
        float gap = Clearance(piece), lift = 0;
        foreach (var p in ServingPoints(piece, out _))
        {
            var q = p + by;
            lift = Math.Max(lift, SupportHeight(q, int.MaxValue) + gap - q.Y);
        }
        return lift;
    }

    // Prefer the closest empty patch on the stone. A hoof may project past
    // its edge, but the centre stays within reach even beside a whole roast.
    private Vector3 BesidePlate(MeatDish dish, List<(int Id, Vector3 Low, Vector3 High)> rock, int which)
    {
        var (_, lo, hi) = rock[which];
        var from = new Vector2(lo.X + hi.X, lo.Z + hi.Z) * .5f;
        var half = new Vector2(hi.X - lo.X, hi.Z - lo.Z) * .5f;
        var edge = BoardHalf - new Vector2(.035f);
        var space = Vector2.Max(default, edge - half);
        var gap = dish.Half + half + new Vector2(.009f);
        var best = Vector3.Zero;
        float least = float.MaxValue;
        var near = Vector2.Clamp(from, -space, space);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Try(dish.Middle.X + sign * gap.X, near.Y);
            Try(near.X, dish.Middle.Y + sign * gap.Y);
        }
        for (int ix = -12; ix <= 12; ix++)
            for (int iz = -6; iz <= 6; iz++) Try(edge.X * ix / 12, edge.Y * iz / 6);
        return best;

        void Try(float x, float z)
        {
            var at = Vector2.Clamp(new(x, z), -edge, edge);
            var by = new Vector3(at.X - from.X, 0, at.Y - from.Y);
            var a = lo + by; var b = hi + by;
            float cost = by.Length() + 4 * Vector2.Max(default, Vector2.Abs(at) - space).Length();
            if (AcrossRim(dish, a, b))
            {
                var over = gap - Vector2.Abs(at - dish.Middle);
                cost += 20 + 10 * Math.Min(over.X, over.Y);
            }
            if (cost >= least) return;
            float knife = dish.LongPlate ? .296f : -.235f;
            if (a.X < -.055f && b.X > -.325f && a.Z < knife + .033f && b.Z > knife - .033f) cost += 1;
            if (Net is { } net && a.Z < net.Middle.Y + net.Half.Y &&
                b.X > net.Middle.X - net.Half.X && a.X < net.Middle.X + net.Half.X) cost += 1;
            for (int j = 0; j < rock.Count && cost < least; j++)
            {
                if (j == which) continue;
                var (_, low, high) = rock[j];
                float dx = Math.Min(b.X - low.X, high.X - a.X);
                float dz = Math.Min(b.Z - low.Z, high.Z - a.Z);
                if (Math.Min(dx, dz) > -.005f) cost += 2 + 5 * Math.Min(dx, dz);
            }
            if (cost < least) (least, best) = (cost, by);
        }
    }
}
