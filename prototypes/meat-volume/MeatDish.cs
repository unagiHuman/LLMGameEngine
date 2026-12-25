using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// A tree stump beside the rock and on it a shallow wooden plate, carved by hand: wide enough for a roast, with a rim that says "plate" at once.
/// Meat rests on its hollow, juice gathers there, and salt from the little heap beside it sticks where it falls.
/// </summary>
public sealed class MeatDish
{
    /// <summary>Metres: the stump, the plate to its outer edge, the level floor, the thickness of the wood below it and the height of the rim.</summary>
    public const float Stump = .195f, Edge = .122f, Level = .078f, Thick = .008f, Rim = .021f;
    /// <summary>The middle of the plate over the ground, the top of the stump, the foot of the stump.</summary>
    public readonly Vector2 Middle; public readonly float Base, Ground; public readonly Vector2 Trunk; public readonly Vector3 Heap;
    /// <summary>The plate is in use: something was laid on it.</summary>
    public bool Out { get; set; }
    public MeatDish(float board, float ground) { Trunk = new(.015f, .480f); Middle = Trunk + new Vector2(-.040f, 0); Base = board - .050f; Ground = ground; Heap = new(Trunk.X + .137f, Base + .006f, Trunk.Y + .040f); }

    public float Floor => Base + Thick;
    public bool Over(Vector3 p, float more = 0) => Vector2.DistanceSquared(new(p.X, p.Z), Middle) < (Edge + more) * (Edge + more);
    public bool OnStump(Vector3 p) => Vector2.DistanceSquared(new(p.X, p.Z), Trunk) < Stump * Stump;
    /// <summary>Height of the wood over the stump at a distance from the middle of the plate, and its slope outward.</summary>
    private static (float High, float Slope) Bowl(float r)
    {
        if (r < Level) return (Thick, 0); float wide = Edge - .008f - Level, t = (r - Level) / wide; if (t < 1) return (Thick + (Rim - Thick) * t * t * (3 - 2 * t), (Rim - Thick) * 6 * t * (1 - t) / wide); return r < Edge ? (Rim, 0) : (0, 0);
    }
    /// <summary>The level of the wood below a point: plate or stump; and the way out of it. Null beside the stump.</summary>
    public (float High, Vector3 Way)? Top(Vector3 p)
    {
        var d = new Vector2(p.X, p.Z) - Middle; float r = d.Length(); if (r < Edge) { var (high, slope) = Bowl(r); return (Base + high, r > 1e-5f ? Vector3.Normalize(new(-slope * d.X / r, 1, -slope * d.Y / r)) : Vector3.UnitY); }
        return OnStump(p) ? (Base, Vector3.UnitY) : null;
    }

    /// <summary>The stump and the flat stone with the salt stand still; so does the plate, which waits there from the beginning.</summary>
    internal void Still(CampShape s)
    {
        float Wave(float a, float f, float shift) => MeatJuice.Patch(new Vector3(MathF.Cos(a) * f + shift, MathF.Sin(a) * f, shift), 1) - .5f; int from = s.V.Count; const int Around = 72;
        // The trunk: bark, then a sawn top with rings, darkened by weather, so that the plate stands out from it.
        s.Smooth(Around, 7, (a, b) => { float t = b / 7f, turn = -a * MathF.Tau / Around, r = Stump * (1 + .10f * (1 - t) * (1 - t)) + (b == 7 ? -.004f : 0) + .012f * Wave(turn, 2.2f, 3) + (b == 7 ? .3f : 1) * .010f * Wave(turn, 9, 7 + t * .6f); return new(Trunk.X + MathF.Cos(turn) * r, Ground - .02f + (Base - Ground + .02f) * MathF.Min(1, t * 1.05f), Trunk.Y + MathF.Sin(turn) * r); }, 1, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { var p = s.V[n].Position; float turn = MathF.Atan2(p.Z - Trunk.Y, p.X - Trunk.X); s.V[n] = s.V[n] with { Uv = new(1 + .9f * Math.Clamp((p.Y - Ground) / .3f, 0, 1), (turn / MathF.Tau + .5f)) }; }
        from = s.V.Count; s.Smooth(Around, 6, (a, b) => { float turn = -a * MathF.Tau / Around, r = Stump - .004f + .012f * Wave(turn, 2.2f, 3) + .003f * Wave(turn, 9, 7.6f); r *= 1 - b / 6f * .999f; return new(Trunk.X + MathF.Cos(turn) * r, Base, Trunk.Y + MathF.Sin(turn) * r); }, 1, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) s.V[n] = s.V[n] with { Normal = Vector3.UnitY, Uv = new(1, 3) };
        Plate(s);
        s.Stone(Heap - new Vector3(0, .003f, 0), new(.031f, .0055f, .026f), 91, 2.6f, 22);
        // Coarse salt.
        s.Smooth(20, 6, (a, b) => { float turn = -a * MathF.Tau / 20, t = b / 6f, r = .0185f * (1 - t) * (1 + .22f * Wave(turn, 2, 5)); return Heap + new Vector3(MathF.Cos(turn) * r, .0015f + .0085f * t * (2 - t) + .0012f * Wave(turn + t * 9, 6, 2), MathF.Sin(turn) * r); }, 5, new(.86f, .85f, .83f, 1), true);
        var random = new Random(8); for (int n = 0; n < 120; n++) { float a = random.NextSingle() * MathF.Tau, d = .021f * MathF.Sqrt(random.NextSingle()), t = 1 - d / .0185f; Crystal(s, Heap + new Vector3(MathF.Cos(a) * d, .0022f + .0085f * Math.Max(0, t * (2 - t)), MathF.Sin(a) * d), .0011f + .0008f * random.NextSingle(), n); }
    }
    private void Plate(CampShape s)
    {
        const int Around = 144, Down = 44; int from = s.V.Count;
        // From under the rim outward, over it, and down into the hollow. Every stroke of the gouge left a shallow scoop; the outline is not quite round.
        Vector3 At(int a, int b)
        {
            float turn = -a * MathF.Tau / Around, oval = 1 + .020f * (MeatJuice.Patch(new Vector3(MathF.Cos(turn) * 1.4f + 5, MathF.Sin(turn) * 1.4f, 2), 1) - .5f), r, y;
            if (b < 5) { float t = b / 4f; r = float.Lerp(Edge - .022f, Edge, MathF.Sin(t * MathF.PI / 2)); y = float.Lerp(.0004f, Rim - .0025f, t * t); }
            else if (b < 9) { float t = (b - 5) / 3f * MathF.PI; r = Edge - .004f + .004f * MathF.Cos(t * .9f); y = Rim - .0025f + .0025f * MathF.Sin(t); }
            else { r = (Edge - .008f) * (1 - (b - 9f) / (Down - 9)); y = Bowl(r).High; float ring = r / .0135f, row = MathF.Floor(ring), many = MathF.Max(5, MathF.Round(row * 4.6f)), across = ring - row - .5f, along = turn / MathF.Tau * many + row * .37f; along -= MathF.Floor(along) + .5f; y += .0011f * (across * across + along * along) * Math.Clamp(r / .012f, 0, 1) - .0003f; }
            return new(Middle.X + MathF.Cos(turn) * r * oval, Base + y, Middle.Y + MathF.Sin(turn) * r * oval);
        }
        s.Smooth(Around, Down, At, 8, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++)
        {
            var p = s.V[n].Position; float turn = MathF.Atan2(p.Z - Middle.Y, p.X - Middle.X), r = Vector2.Distance(new(p.X, p.Z), Middle); s.V[n] = s.V[n] with { Uv = new(8.3f, p.X * 3) }; if (r < Edge - .006f) { var way = s.V[n].Normal; var smooth = Top(p)!.Value.Way; s.V[n] = s.V[n] with { Normal = Vector3.Normalize(smooth + 2.6f * (way - smooth)) }; } // low light, so that every scoop is seen
            // The edge was held in the fire to harden it.
            float scorch = Math.Clamp((r - Edge + .010f) / .008f, 0, 1) * Math.Clamp(.25f + 1.5f * (MeatJuice.Patch(new Vector3(MathF.Cos(turn) * 3, MathF.Sin(turn) * 3, 9), 1) - .35f), 0, .8f); float foot = .30f * Math.Clamp(1 - MathF.Abs(r - Level - .012f) / .016f, 0, 1); s.C[n] = new(1, 1 - .62f * scorch - foot, 1, 1);
        }
    }

    // ---- salt ------------------------------------------------------------------------------------------------------
    private struct Grain { public Vector3 At, Rest, Normal; public int Anchor; public float Speed, To, Size; public int Seed; }
    private const int Most = 420; private readonly List<Grain> grains = []; private readonly Random random = new(31);
    /// <summary>Grains that lie on meat; all that were strewn.</summary>
    public int OnMeat { get; private set; } public int Strewn => grains.Count;
    /// <summary>Grams that one drawn grain stands for: a few of the real, finer ones.</summary>
    public const float Pinch = .015f;
    internal float SaltOn(HashSet<int> meat) { int n = 0; foreach (var g in grains) if (g.Anchor >= 0 && meat.Contains(g.Anchor)) n++; return n * Pinch; }
    /// <summary>One grain begins to fall above a point. Anchor: the grain of meat there and the open side it lies on, or -1 for wood.</summary>
    internal void Strew(Vector3 point, int anchor, Vector3 rest, Vector3 normal) { if (grains.Count >= Most && grains.FindIndex(g => g.Anchor < 0) is >= 0 and var old) grains.RemoveAt(old); /* what lies on the wood makes room */ if (grains.Count < Most) grains.Add(new() { At = point + new Vector3(0, .055f + .02f * random.NextSingle(), 0), Rest = rest, Normal = normal, Anchor = anchor, To = point.Y, Size = .0008f + .0007f * random.NextSingle(), Seed = random.Next(1000) }); }
    internal void Step(MeatSoft soft, float dt)  // anchor -2: what falls there melts
    {
        OnMeat = 0; for (int n = grains.Count - 1; n >= 0; n--)
        {
            var g = grains[n]; if (g.Speed >= 0) { g.Speed += 9.81f * dt; g.At.Y -= g.Speed * dt; if (g.At.Y <= g.To) { g.At.Y = g.To; g.Speed = -1; if (g.Anchor == -2) { grains.RemoveAt(n); continue; } } }
            if (g.Speed < 0 && g.Anchor >= 0) { if (soft.PieceOf(g.Anchor) < 0 || soft.Carry(g.Anchor, g.Rest, g.Normal) is not { } now) { grains.RemoveAt(n); continue; } g.At = now.At + now.Way * g.Size * .45f; OnMeat++; }
            grains[n] = g;
        }
    }
    private static void Crystal(CampShape s, Vector3 at, float size, int seed)
    {
        var turn = Quaternion.CreateFromYawPitchRoll(seed * 1.7f, seed * 2.9f, seed * .7f); var colour = new Vector4(.95f, .94f, .92f, 1); float h = size / 2; Span<Vector3> c = stackalloc Vector3[8]; for (int n = 0; n < 8; n++) c[n] = at + Vector3.Transform(new Vector3((n & 1) * 2 - 1, (n >> 1 & 1) * 2 - 1, (n >> 2) * 2 - 1) * h, turn);
        foreach (var (a, b, d, e) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) }) s.Face(5, colour, c[a], c[b], c[d], c[e]);
    }
    internal ForwardMesh? Salt(string hash) { if (grains.Count == 0) return null; var s = new CampShape(); foreach (var g in grains) Crystal(s, g.At, g.Size, g.Seed); return s.Mesh("salt", hash); }
}
