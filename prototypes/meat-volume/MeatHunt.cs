using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The stage that is only about the deer. A whole deer with its head hangs in the middle,
/// a flat rock with the knife lies before it. Only the older stages have a ready-made hearth.
/// The rib loin of the side one sees is no drawing: it is the lump of `MeatRib` in its hide, let into the back of the deer until the knife has gone round it.
/// The head was made after photographs of sika deer: a long narrow muzzle with a black nose, ears that are pale inside, thin antlers that sweep back.
/// </summary>
internal sealed partial class MeatKitchen
{
    internal static bool Hunt => Deer == 3;
    private const float Lift = .115f, HeadTufts = 650, HuntSize = .84f;
    /// <summary>The rock is where the board of the other stages is, so that everything that falls and rolls there goes by the same rules. The fire stands behind it to the right.</summary>
    internal static readonly Vector2 HuntBoard = new(.735f, .345f), HuntFire = new(.100f, -.645f), HuntDish = new(.545f, .020f);
    /// <summary>The part of the rock on which meat is laid: all of it but the side where the plate stands.</summary>
    internal static readonly (Vector2 Middle, Vector2 Half) HuntLay = (new(-.135f, 0), new(.545f, .295f));
    private static readonly Vector2 HuntStand = new(-.500f, -.520f);
    private Vector3 HuntFoot => new(HuntStand.X, ground + Lift, HuntStand.Y);
    internal Vector3 HuntAt => HuntFoot - new Vector3(0, Lift, 0);
    private Vector2 TreeAt => Hunt ? new(HuntFoot.X - .62f, HuntFoot.Z - .12f) : Tree;
    private const float RockWide = .755f, RockDeep = .360f, RockHigh = MeatFire.Deep;
    private Vector3 RockAt => new(0, ground, 0);
    /// <summary>The knife on the rock: the handle, the tip and the way its back lies.</summary>
    internal (Vector3 A, Vector3 B, Vector3 Along) HuntKnife { get { var at = RockAt + new Vector3(-.190f, RockHigh + .0022f, -.235f); var way = Vector3.Normalize(new Vector3(-1, 0, -.10f)); return (at - way * .110f, at + way * .110f, new(-way.Z, 0, way.X)); } }

    // ---- the loin in the deer ----------------------------------------------------------------------------------------
    /// <summary>In the deer, scaled: the middle of the loin's own place, the way out of the body and the way from the spine round to the belly. Reckoned so that the top of the loin and the round of the back lie closest.</summary>
    private const float LoinHigh = .672f, LoinZ = -.045f; private static readonly Vector3 LoinAt = new(-.0158f, LoinHigh, .0496f), LoinOut = new(-.7314f, 0, .6820f), LoinRound = new(LoinOut.Z, 0, -LoinOut.X);
    private static readonly Vector3 LoinFrom = new((float)(MeatRib.Middle(0) + 1.5 * MeatRib.Pitch), 0, LoinZ);
    // ---- the side that can be cut anywhere ----------------------------------------------------------------------------
    internal const float HipHigher = .104f; private static float FlankHigh => MeatFlank.Hip ? .722f + HipHigher : .722f; private const float FlankAcross = .019f; // the middle of it, scaled: how high, and how far towards the belly
    /// <summary>Half the width and the depth of the trunk, and how far its middle lies from the middle of the side, every 5 mm from the muzzle to the hocks.</summary>
    internal const double RowsFrom = -.80; internal const int Rows = 221; private static float RowHigh(int n) => FlankHigh + (float)RowsFrom + n * .005f;
#if !WEB // the page makes the deer: see web/deer.ts
    internal static (double Out, double Round, double Off)[] TrunkAlong()
    {
        var rows = Enumerable.Range(0, 1201).Select(n => { float v = n / 1200f; Vector3 a = Necked(0, v) * HuntSize, b = Necked(.5f, v) * HuntSize, c = Necked(.25f, v) * HuntSize; return (High: a.Y, Out: c.Z, Round: (a.X - b.X) / 2, Off: (a.X + b.X) / 2 - FlankAcross); }).ToArray();
        // Below the throat the skull takes over from the neck.
        var skull = Enumerable.Range(0, 801).Select(n => { float v = n / 800f; Vector3 a = Skull(0, v) * HuntSize, b = Skull(.5f, v) * HuntSize, c = Skull(.25f, v) * HuntSize; return (High: a.Y, Out: c.Z, Round: (a.X - b.X) / 2, Off: (a.X + b.X) / 2 - FlankAcross); }).ToArray();
        return [.. Enumerable.Range(0, Rows).Select(n => { float high = RowHigh(n), over = MeatFlank.Head ? Ease((.345f * HuntSize - high) / (.050f * HuntSize)) : 0; var r = rows.MinBy(q => MathF.Abs(q.High - high)); var h = skull.MinBy(q => MathF.Abs(q.High - high)); return ((double)float.Lerp(r.Out, h.Out, over), (double)float.Lerp(r.Round, h.Round, over), (double)float.Lerp(r.Off, h.Off, over)); })];
    }
    /// <summary>The near hind leg at the same places as the trunk: half its thickness and width, and its middle, out of the body and towards the belly.</summary>
    internal static (double Out, double Round, double Y, double Z)[] ThighAlong()
    {
        var hind = Hind(1); var rows = Enumerable.Range(0, 1601).Select(n => { float v = n / 1600f * .82f; Vector3 a = hind(0, v) * HuntSize, b = hind(.5f, v) * HuntSize, c = hind(.25f, v) * HuntSize, d = hind(.75f, v) * HuntSize; return (High: a.Y, Out: (c.Z - d.Z) / 2, Round: (a.X - b.X) / 2, Y: (c.Z + d.Z) / 2, Z: (a.X + b.X) / 2 - FlankAcross); }).ToArray(); float low = rows.Min(r => r.High);
        return [.. Enumerable.Range(0, Rows).Select(n => { float high = RowHigh(n); if (high < low) return default; var r = rows.MinBy(q => MathF.Abs(q.High - high)); return ((double)r.Out, (double)r.Round, (double)r.Y, (double)r.Z); })];
    }
    /// <summary>The foreleg down to its elbow, given like the hind leg. Below that it is drawn.</summary>
    internal static (double Out, double Round, double Y, double Z)[] ShoulderAlong()
    {
        var front = Front(1); var rows = Enumerable.Range(0, 1601).Select(n => { float v = n / 1600f; Vector3 a = front(0, v) * HuntSize, b = front(.5f, v) * HuntSize, c = front(.25f, v) * HuntSize, d = front(.75f, v) * HuntSize; return (High: a.Y, Out: (c.Z - d.Z) / 2, Round: (a.X - b.X) / 2, Y: (c.Z + d.Z) / 2, Z: (a.X + b.X) / 2 - FlankAcross); }).ToArray(); float top = rows.Max(r => r.High);
        return [.. Enumerable.Range(0, Rows).Select(n => { float high = RowHigh(n), end = Ease((high / HuntSize - ElbowEnd) / .040f); if (high > top || end <= .02f) return default; var r = rows.MinBy(q => MathF.Abs(q.High - high)); return ((double)r.Out * end, (double)r.Round * end, (double)r.Y, (double)r.Z); })];
    }
    private const float ElbowEnd = .500f, ElbowDrawn = .548f;
    internal static (P3 A, P3 B, double Ra, double Rb)[] ShoulderBones()
    {
        P3 At(float x, float y, float z) => new(y * HuntSize - (.722f + HipHigher), z * HuntSize, x * HuntSize - FlankAcross);
        return [(At(.026f, .655f, .058f), At(.060f, .592f, .070f), .0070, .0110), (At(.060f, .592f, .070f), At(.080f, .505f, .073f), .0100, .0085)];
    }
    /// <summary>The foreleg as it is drawn: only from the elbow on.</summary>
    private static Func<float, float, Vector3> FrontDrawn(int side)
    {
        var front = Front(side); if (!MeatFlank.Head) return front; Vector3 Middle(float v) => (front(0, v) + front(.5f, v)) / 2; float lo = 0, hi = 1; for (int n = 0; n < 24; n++) { float v = (lo + hi) / 2; if (Middle(v).Y > ElbowDrawn) lo = v; else hi = v; }
        return (u, v) => { float at = lo + (1 - lo) * v, open = Ease(v / .035f); return Vector3.Lerp(Middle(at), front(u, at), .04f + .96f * open); };
    }
    /// <summary>Thigh and shin of the near leg, with the joint at the pelvis: from the middle of the side, half as thick as they are.</summary>
    internal static (P3 A, P3 B, double Ra, double Rb)[] LegBones()
    {
        P3 At(float x, float y, float z) => new(y * HuntSize - (.722f + HipHigher), z * HuntSize, x * HuntSize - FlankAcross);
        return [(At(-.012f, 1.105f, .040f), At(-.010f, 1.110f, .058f), .0120, .0135), (At(-.010f, 1.110f, .058f), At(.020f, 1.262f, .086f), .0095, .0100), (At(.020f, 1.262f, .086f), At(.022f, 1.282f, .094f), .0150, .0140), (At(.020f, 1.285f, .095f), At(-.014f, 1.400f, .112f), .0100, .0080)];
    }
#endif
    /// <summary>The drawn end of the near leg as it hangs: where it leaves the real meat, and the hoof.</summary>
    internal (Vector3 A, Vector3 B) ShankLine => ShankOf(MeatFlank.Near);
    internal (Vector3 A, Vector3 B) ShankOf(int side) { { var world = Matrix4x4.CreateScale(HuntSize) * Matrix4x4.CreateRotationY(DeerTurn) * Matrix4x4.CreateTranslation(HuntFoot); return (Vector3.Transform(new Vector3(-.005f, (FlankHigh + (float)MeatFlank.Long / 2) / HuntSize, side * .102f), world), Vector3.Transform(new Vector3(.034f, 1.70f, side * .125f), world)); } }
#if !WEB // the page makes the deer: see web/deer.ts
    /// <summary>The near leg as it is drawn: thin and out of sight where the real meat is.</summary>
    private static Func<float, float, Vector3> HindDrawn(int side) { var hind = Hind(side); if (!Hunt || !MeatFlank.On || !MeatFlank.Hip || side < 0 && !MeatFlank.Both) return hind; float top = HindTop; Vector3 Middle(float v) => (hind(0, v) + hind(.5f, v)) / 2; float lo = 0, hi = 1; bool up = Middle(1).Y > Middle(0).Y; for (int n = 0; n < 24; n++) { float v = (lo + hi) / 2; if (Middle(v).Y > top - .012f == up) hi = v; else lo = v; } var end = Middle(lo);
        return (u, v) => { var p = hind(u, v); if (p.Y >= top) return p; float t = (top - p.Y) / .012f; return t >= 1 ? end : Vector3.Lerp(p, Vector3.Lerp(Middle(v), end, t), Ease(t)); }; } // it closes there: drawn on as a thin line it would hang from the leg like a thread
#endif
    private static float HindTop => (FlankHigh + (float)MeatFlank.Long / 2 - .007f) / HuntSize;
#if !WEB // the page makes the deer: see web/deer.ts
    /// <summary>The drawn end of the near leg as it hangs, as balls from the real meat to the hoof: it lies on things like the rest of the leg.</summary>
    internal (Vector3 At, float Wide)[] ShankBalls()
    {
        var hind = Hind(1); var world = Matrix4x4.CreateScale(HuntSize) * Matrix4x4.CreateRotationY(DeerTurn) * Matrix4x4.CreateTranslation(HuntFoot); var all = new List<(Vector3, float)>(); float last = -9;
        foreach (float v in Enumerable.Range(0, 401).Select(n => n / 400f).OrderBy(v => hind(0, v).Y)) { var middle = (hind(0, v) + hind(.5f, v) + hind(.25f, v) + hind(.75f, v)) / 4; if (middle.Y < HindTop || middle.Y - last < .028f) continue; last = middle.Y; all.Add((Vector3.Transform(middle, world), Math.Min(Vector3.Distance(hind(0, v), hind(.5f, v)), Vector3.Distance(hind(.25f, v), hind(.75f, v))) / 2 * HuntSize)); }
        all.Add((ShankOf(1).B, .010f)); return [.. all];
    }
    /// <summary>Below the real meat the drawn body gives way.</summary>
    private static (Vector3 At, float Depth) Sunk(Vector3 p)
    {
        var q = p * HuntSize; float a = .007f - (float)MeatFlank.Within(q.Y - FlankHigh), side = MeatFlank.Both ? -9 : .015f - q.Z, off = Math.Max(a, side); if (off >= 0) return (p, 0);
        float sink = .052f * Ease(-off / .014f); var (o, r, _) = MeatFlank.Half(q.Y - FlankHigh); var middle = Necked(0, 0) with { Y = p.Y }; middle.X = (float)(MeatFlank.Half(q.Y - FlankHigh).Off + FlankAcross) / HuntSize; middle.Z = 0; var way = p - middle; float far = way.Length(); return (p - way / far * Math.Min(far * .8f, sink / HuntSize), sink);
    }
#endif
    /// <summary>How the lump is turned to lie in the deer, the place in it that stays, and where that comes to be in the world.</summary>
    internal (Quaternion Turn, Vector3 From, Vector3 To) LoinSet
    {
        get
        {
            var turn = Matrix4x4.CreateRotationY(DeerTurn); if (MeatFlank.On) return (Turned(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitZ, turn), Vector3.TransformNormal(Vector3.UnitX, turn)), new(0, (float)MeatFlank.Core, 0), Vector3.Transform(new Vector3(FlankAcross, FlankHigh, 0), turn) + HuntFoot);
            Vector3 x = Vector3.UnitY, y = Vector3.TransformNormal(LoinOut, turn), z = Vector3.TransformNormal(LoinRound, turn);
            return (Turned(x, y, z), LoinFrom, Vector3.Transform(LoinAt, turn) + HuntFoot);
        }
    }
    /// <summary>The turn that takes the three axes to these; the page in a browser has no such function of its own.</summary>
    internal static Quaternion Turned(Vector3 x, Vector3 y, Vector3 z)
    {
        float t = x.X + y.Y + z.Z; if (t > 0) { float s = 2 * MathF.Sqrt(1 + t); return Quaternion.Normalize(new((y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4)); }
        if (x.X > y.Y && x.X > z.Z) { float s = 2 * MathF.Sqrt(1 + x.X - y.Y - z.Z); return Quaternion.Normalize(new(s / 4, (x.Y + y.X) / s, (x.Z + z.X) / s, (y.Z - z.Y) / s)); }
        if (y.Y > z.Z) { float s = 2 * MathF.Sqrt(1 + y.Y - x.X - z.Z); return Quaternion.Normalize(new((x.Y + y.X) / s, s / 4, (y.Z + z.Y) / s, (z.X - x.Z) / s)); }
        float r = 2 * MathF.Sqrt(1 + z.Z - x.X - y.Y); return Quaternion.Normalize(new((x.Z + z.X) / r, (y.Z + z.Y) / r, r / 4, (x.Y - y.X) / r));
    }
    /// <summary>The way out of the deer at that place, in the world.</summary>
    internal Vector3 LoinFace => MeatFlank.On ? Vector3.UnitZ : Vector3.TransformNormal(LoinOut, Matrix4x4.CreateRotationY(DeerTurn));
    /// <summary>A place in the world as seen on the loin: along the spine, and round the body from the spine to the belly.</summary>
    internal Vector2 OnLoin(Vector3 p) { var set = LoinSet; var d = Vector3.Transform(p - set.To, Quaternion.Conjugate(set.Turn)) + set.From; return new(d.X - set.From.X, d.Z); }
    /// <summary>The way of the knife round the loin, 0 to 1: down along the spine, below it, up along the ribs, and back above.</summary>
    internal Vector3 Rim(float t)
    {
        float l = LoinLong, w = LoinBelly - LoinSpine, all = 4 * l + 2 * w, s = Math.Clamp(t, 0, 1) * all; var (a, z) = s < 2 * l ? (l - s, LoinSpine) : s < 2 * l + w ? (-l, LoinSpine + s - 2 * l) : s < 4 * l + w ? (-l + s - 2 * l - w, LoinBelly) : (l, LoinBelly - (s - 4 * l - w)); var set = LoinSet; return set.To + Vector3.Transform(new Vector3(a, Crest(z) + .003f, z - LoinZ), set.Turn);
    }
    // How high the loin rises over its own middle, from the spine to the ribs, and its outline there.
    private const float LoinLong = .0485f, LoinSpine = -.0985f, LoinBelly = .0125f;
    private static readonly Lazy<float[]> crest = new(() => { var all = new float[60]; for (int n = 0; n < 60; n++) { double z = LoinSpine + (LoinBelly - LoinSpine) * n / 59.0, x = MeatRib.Middle(1) + MeatRib.Pitch / 2, y = .07; while (y > -.08 && MeatRib.Outer(new(x, y, Math.Clamp(z, -.0965, .0100))) > 0) y -= .0005; all[n] = (float)y; } for (int turn = 0; turn < 6; turn++) { var was = all.ToArray(); for (int n = 1; n < 59; n++) all[n] = (was[n - 1] + 2 * was[n] + was[n + 1]) / 4; } return all; });
    private static float Crest(float z) { float t = Math.Clamp((z - LoinSpine) / (LoinBelly - LoinSpine), 0, 1) * 59; int n = Math.Min(58, (int)t); return float.Lerp(crest.Value[n], crest.Value[n + 1], t - n); }
    /// <summary>A place on the hide of the deer beside the loin: along the spine, round the body, out of it, and how far outside the outline of the loin (below 0: inside).</summary>
    private static (float Along, float Round, float Out, float Off) ByLoin(Vector3 p) { var d = p * HuntSize - LoinAt; float a = d.Y, z = Vector3.Dot(d, LoinRound) + LoinZ, h = Vector3.Dot(d, LoinOut); float u = MathF.Abs(a) - LoinLong, w = MathF.Abs(z - (LoinSpine + LoinBelly) / 2) - (LoinBelly - LoinSpine) / 2; return (a, z, h, u > 0 && w > 0 ? MathF.Sqrt(u * u + w * w) : Math.Max(u, w)); }
#if !WEB // the page makes the deer: see web/deer.ts
    /// <summary>The back of the deer goes smoothly over into the loin; where the loin lies there is a shallow bed for it.</summary>
    private static (Vector3 At, float Depth) Bedded(Vector3 p)
    {
        if (MeatFlank.On) return Sunk(p); const float round = .045f, deep = .021f; var (_, z, h, off) = ByLoin(p); if (off > round || h < -.075f) return (p, 0); float high = Crest(z) + .0012f; float to = off > 0 ? float.Lerp(high, h, Ease(off / round)) : high;
        float sink = deep * Ease(-off / .0045f); return (p + LoinOut * ((to - sink - h) / HuntSize), sink);
    }

    /// <summary>Round the bed, below the hide, stands dark flesh: where the edge of the hide leaves a chink one does not look into an empty deer.</summary>
    private static void Behind(CampShape s)
    {
        if (MeatFlank.On) return;
        Vector3 At(float a, float z, float deep) => (LoinAt + Vector3.UnitY * a + LoinOut * (Crest(z) - deep) + LoinRound * (z - LoinZ)) / HuntSize; const float beside = .0052f; float l = LoinLong + beside, z0 = LoinSpine, z1 = LoinBelly - .004f;
        void Wall(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { var tone = new Vector4(.085f, .010f, .011f, 1); s.Face(Gloss(.6f), tone, a, b, c, d); s.Face(Gloss(.6f), tone, d, c, b, a); }
        for (int n = 0; n < 10; n++) { float p = z0 + (z1 - z0) * n / 10, q = z0 + (z1 - z0) * (n + 1) / 10; foreach (float a in new[] { -l, l }) Wall(At(a, p, .0022f), At(a, q, .0022f), At(a, q, .026f), At(a, p, .026f)); }
    }
#endif
    /// <summary>The colour of the coat where a point of the uncut loin lies in the deer: 0 to 1 from the dark of the back to the brown of the flank, and from there to 2 into a light spot.</summary>
    internal static float CoatAt(Vector3 rest)
    {
        var d = rest - LoinFrom; var p = (LoinAt + Vector3.UnitY * d.X + LoinOut * d.Y + LoinRound * d.Z) / HuntSize; if (MeatFlank.On) p = new Vector3(rest.Z + FlankAcross, rest.X + FlankHigh, MeatFlank.Both ? MathF.Abs(rest.Y - (float)MeatFlank.Core) : rest.Y - (float)MeatFlank.Core) / HuntSize; float spot = Fleck(p); if (MeatFlank.Hip) { float pale = Ease((p.Y - 1.105f) / .095f) * Ease((-.028f - p.X) / .054f) * Ease((1.355f - p.Y) / .09f), inner = Ease((.085f - p.Z) / .052f) * Ease((p.Y - 1.10f) / .09f) * Ease((p.X + .04f) / .08f); spot = Math.Max(spot, Math.Max(pale, .35f * inner)); } if (MeatFlank.Head && p.Y < .60f)
        {
            // Neck and head: a dark line along the back and on the brow, brown sides, a pale throat and chin, a light band before the nose.
            float back = Ease((p.X + .070f + .020f * (Spot(p * 24) - .5f)) / .050f), brow = .75f * Ease((-.052f - p.X) / .022f) * Ease((p.Y - .09f) / .05f) * Ease((.30f - p.Y) / .06f), throat = .55f * Ease((p.X + .012f) / .020f) * Ease((.235f - p.Y) / .07f), band = .5f * Ease((.074f - p.Y) / .012f), under = .30f * Ease((p.X - .030f) / .040f) * Ease((p.Y - .20f) / .08f) * Ease((.53f - p.Y) / .07f);
            float light = Math.Max(spot, Math.Max(throat, Math.Max(band, under))); float body = Ease((p.X + .089f + .026f * (Spot(p * 24) - .5f)) / .089f); return light > .02f ? 1 + light : float.Lerp(body, Math.Clamp(.30f + .70f * back - brow, 0, 1), Ease((.60f - p.Y) / .14f));
        }
        return spot > .02f ? 1 + spot : Ease((p.X + .089f + .026f * (Spot(p * 24) - .5f)) / .089f);
    }

#if !WEB // the page makes the deer: see web/deer.ts
    // The trunk of the other pictures ends in a cloth; here the neck goes on into the head.
    private static readonly Func<float, float, Vector3> Necked = Loft(
        (-.035f, 1.292f, 0, .002f, .002f), (-.030f, 1.254f, 0, .064f, .066f),
        (-.016f, 1.160f, 0, .098f, .089f), (-.012f, 1.055f, 0, .097f, .077f),
        (-.005f, .960f, 0, BellyDepth, .071f), (-.002f, .925f, 0, .104f, .073f),
        (.001f, .890f, 0, .108f, .076f), (.004f, .855f, 0, .113f, .080f),
        (.008f, .820f, 0, .119f, .084f), (.013f, .785f, 0, .125f, .088f),
        (.018f, .750f, 0, .131f, .091f), (.022f, .715f, 0, .135f, .093f),
        (.024f, .680f, 0, .136f, .093f), (.023f, .645f, 0, .133f, .090f),
        (.021f, .610f, 0, .127f, .084f), (.014f, .545f, 0, .108f, .072f),
        (.000f, .465f, 0, .083f, .059f), (-.012f, .375f, 0, .068f, .052f), (-.022f, .285f, 0, .056f, .043f));
    private static readonly Func<float, float, Vector3> Skull = Loft(
        (-.024f, .33f, 0, .052f, .04f), (-.024f, .285f, 0, .06f, .0445f), (-.025f, .245f, 0, .0655f, .049f), (-.026f, .208f, 0, .063f, .0495f), (-.024f, .172f, 0, .054f, .042f), (-.021f, .135f, 0, .0425f, .031f), (-.02f, .095f, 0, .0325f, .0245f), (-.021f, .06f, 0, .028f, .0225f),
        (-.022f, .036f, 0, .023f, .0195f),
        (-.023f, .024f, 0, .013f, .012f), (-.023f, .021f, 0, .001f, .001f));

    private static Vector3 HeadColour(Vector3 p)
    {
        float noise = Spot(p * 40), streak = Spot(p * new Vector3(210, 60, 210)); var c = Mix(new(.105f, .064f, .037f), new(.160f, .102f, .060f), noise); c = Vector3.Lerp(c, DeerColour(p) * 1.15f, Ease((p.Y - .13f) / .15f)); /* no border where the neck begins */
        c = Mix(c, new(.052f, .036f, .026f), .55f * Ease((-.052f - p.X) / .022f) * Ease((p.Y - .09f) / .05f)); // a darker brow
        c = Mix(c, new(.58f, .50f, .39f), Ease((p.X + .014f) / .021f) * Ease((.215f - p.Y) / .05f)); // the throat and the chin
        c = Mix(c, new(.56f, .49f, .38f), Ease((.092f - p.Y) / .023f) * Ease((p.Y - .038f) / .024f));
        float pad = Ease((.064f - p.Y + .003f * (streak - .5f)) / .014f) * Ease((.006f - p.X) / .013f);
        float nostril = Ease(1 - new Vector2((p.X + .035f) / .009f, (p.Y - .042f - .4f * (p.X + .035f)) / .004f).Length());
        c = Mix(c, new Vector3(.016f, .012f, .012f) * (1 - .76f * nostril), pad);
        // Shadow under the lash line, blending into the cheek.
        float ex = (p.X + .046f) / .025f, ey = (p.Y - .196f - .0035f * ex * ex) / .019f, side = Ease((MathF.Abs(p.Z) - .020f) / .010f), ring = 1 - MathF.Sqrt(ex * ex + ey * ey);
        c = Mix(c, new(.043f, .023f, .012f), .83f * side * Ease((ring + .24f) / .5f));
        c = Mix(c, new(.008f, .006f, .005f), side * Ease((ring - .38f - .38f * MathF.Abs(ey)) / .18f));
        return c * (.62f + .50f * streak + .25f * noise);
    }
#endif
    /// <summary>Light spots in loose rows along the back and the flanks, as sika deer carry them in summer.</summary>
    private static float Fleck(Vector3 p)
    {
        float room = Ease((p.Y - .50f) / .07f) * Ease((1.19f - p.Y) / .06f) * Ease((.062f - p.X) / .035f); if (room <= 0) return 0;
        float round = MathF.Atan2(p.Z, .02f - p.X) * .095f / .036f, high = p.Y / .046f, best = 9; int i0 = (int)MathF.Floor(round), j0 = (int)MathF.Floor(high);
        for (int i = i0 - 1; i <= i0 + 1; i++) for (int j = j0 - 1; j <= j0 + 1; j++) { float a = MathF.Sin(i * 127.1f + j * 311.7f) * 43758.55f, b = MathF.Sin(i * 269.5f + j * 183.3f) * 43758.55f; a -= MathF.Floor(a); b -= MathF.Floor(b); if (a + b < .42f) continue; var d = new Vector2((round - i - .5f - .42f * (a - .5f)) * .036f, (high - j - .5f - .5f * (b - .5f)) * .046f * .8f); best = Math.Min(best, d.Length() / (.0062f + .0035f * a)); }
        return room * Ease((1.25f - best) / .5f);
    }

#if !WEB // the page makes the deer: see web/deer.ts
    private static void Sweep(CampShape s, Vector3[] way, float thick, float thin)
    {
        const int around = 12; int steps = (way.Length - 1) * 7; Vector3 At(float t) { t = Math.Clamp(t, 0, way.Length - 1 - 1e-4f); int i = (int)t; t -= i; Vector3 f = way[Math.Max(0, i - 1)], g = way[i], h = way[i + 1], j = way[Math.Min(way.Length - 1, i + 2)]; return g + .5f * t * (h - f + t * (2 * f - 5 * g + 4 * h - j + t * (3 * (g - h) + j - f))); }
        Skin(s, around, steps, (a, b) => { float t = b / 7f; var m = At(t); var along = Vector3.Normalize(At(t + .05f) - At(t - .05f)); var u = Vector3.Normalize(Vector3.Cross(along, new(.2f, .3f, 1))); var w = Vector3.Cross(along, u); var (sn, cs) = MathF.SinCos(a * MathF.Tau / around); float q = b / (float)steps, wide = float.Lerp(thick, thin, q) * (b == steps ? .1f : 1) * (1 + .22f * (Spot(new Vector3(cs * 2, sn * 2, t * 1.5f) + m * 30) - .5f)); return m + (u * cs + w * sn) * wide; }, Gloss(.62f),
            (a, b, p) => Mix(new Vector3(.108f, .055f, .027f) * (.59f + .76f * Spot(p * 260)), new(.62f, .54f, .414f), Ease((b / (float)steps - .66f) / .29f)), true, p => p - At(way.Length / 2f - .5f));
    }

    /// <summary>With real meat up to the muzzle only the inside of the chest is left of the drawn trunk.</summary>
    private static Vector3 Chest(float u, float v) { float end = chestEnd.Value; var p = Necked(u, v * end); float shut = Ease((v - .94f) / .06f); return shut > 0 ? Vector3.Lerp(p, (Necked(0, v * end) + Necked(.5f, v * end)) / 2, shut * .98f) : p; }
    private static float Down(Func<float, float, Vector3> of, float high) { float lo = 0, hi = 1; bool falls = of(.25f, 1).Y < of(.25f, 0).Y; for (int n = 0; n < 24; n++) { float v = (lo + hi) / 2; if (of(.25f, v).Y > high == falls) lo = v; else hi = v; } return lo; }
    private static readonly Lazy<float> chestEnd = new(() => Down(Necked, .640f));
    /// <summary>The place of the real meat's end at the muzzle, as the deer is drawn.</summary>
    private static float MuzzleEnd => (FlankHigh + (float)MeatFlank.Front) / HuntSize;
    /// <summary>How long the hair is, 1 on the body: short on the face, none on the lids of the eyes.</summary>
    internal static float NapAt(Vector3 rest)
    {
        if (!MeatFlank.Head || rest.X > -.45f) return 1; var p = Drawn(rest); float ex = (p.X + .046f) / .030f, ey = (p.Y - .196f) / .020f; float eye = p.Z > .018f ? Ease((MathF.Sqrt(ex * ex + ey * ey) - .75f) / .5f) : 1;
        return float.Lerp(1, .40f, Ease((.37f - p.Y) / .11f)) * (.05f + .95f * eye);
    }
#endif
    /// <summary>A place of the uncut meat in the measures in which the deer is drawn, on its near side.</summary>
    private static Vector3 Drawn(Vector3 rest) => new Vector3(rest.Z + FlankAcross, rest.X + FlankHigh, MeatFlank.Both ? MathF.Abs(rest.Y - (float)MeatFlank.Core) : rest.Y - (float)MeatFlank.Core) / HuntSize;
    private static Vector3 Rest(Vector3 p) => new(p.Y * HuntSize - FlankHigh, p.Z * HuntSize + (float)MeatFlank.Core, p.X * HuntSize - FlankAcross);
#if !WEB // the page makes the deer: see web/deer.ts
    internal static Vector3 EarAt(int side) => Rest(new(-.068f, .284f, side * .030f)); internal static Vector3 EyeAt(int side) => Rest(new(-.046f, .196f, side * .047f));
    internal static Vector3 HornAt(int side) => Rest(new(-.066f, .238f, side * .022f));
#endif
    internal static int FaceOf(string id) => id switch
    {
        "hunt-deer-head" => 0, "hunt-deer-horn" => 1, "hunt-deer-horn-far" => 2,
        "hunt-deer-ear" => 3, "hunt-deer-ear-far" => 4, "hunt-deer-eye" => 5, "hunt-deer-eye-far" => 6, _ => -1
    };
#if !WEB // the page makes the deer: see web/deer.ts
    /// <summary>The eye follows the cheek. The cornea reflects the lamps, while the lids remain matte.</summary>
    private static void Eye(CampShape s, int side)
    {
        Vector3 At(float q, float t)
        {
            float ex = q * 1.08f, x = -.046f + ex * .025f, y = .196f + .0035f * ex * ex + t * .0205f, v = Down(Skull, y); Vector3 a = Skull(0, v), b = Skull(.5f, v); float u = MathF.Acos(Math.Clamp((x - (a.X + b.X) / 2) / ((a.X - b.X) / 2), -1, 1)) / MathF.Tau;
            var p = Skull(u, v); var du = Skull(u + .004f, v) - Skull(u - .004f, v); var dv = Skull(u, v + .004f) - Skull(u, v - .004f); var out1 = Vector3.Normalize(Vector3.Cross(du, dv)); if (out1.Z < 0) out1 = -out1;
            // A continuous dome across the pupil for a small, moving highlight.
            float dome = Math.Max(0, 1 - q * q - t * t);
            p += out1 * (.0030f + .0068f * dome * dome); p.Z *= side; return p;
        }
        static float Opening(float t, float sn) => t * (1 + .31f * MathF.Abs(sn));
        int start = s.V.Count;
        Skin(s, 22, 16, (a, b) => { float t = b / 16f, w = a * MathF.Tau / 22; return At(MathF.Cos(w) * t, MathF.Sin(w) * t); }, Gloss(.62f), (a, b, p) =>
        {
            var (sn, cs) = MathF.SinCos(a * MathF.Tau / 22);
            float t = b / 16f, d = Opening(t, sn);
            float pupil = Ease((.40f - t * (1 + 1.5f * MathF.Abs(cs))) / .10f);
            var iris = Mix(new(.022f, .010f, .005f), new(.005f, .004f, .004f), Math.Max(pupil, Ease((d - .49f) / .14f)));
            var lid = Mix(new(.009f, .006f, .004f), new(.041f, .019f, .009f), Ease((d - .75f) / .26f));
            return Mix(iris, lid * (.81f + .41f * Spot(p * 180)), Ease((d - .62f) / .08f));
        }, true, _ => new Vector3(-.3f, 0, side));
        for (int i = start; i < s.V.Count; i++)
        {
            var v = s.V[i];
            // Wet up to the lid, independently of pigment. Reversing either eye preserves |sin|.
            int k = i - start;
            float d = Opening((k / 23) / 16f, MathF.Sin((k % 23) * MathF.Tau / 22));
            s.V[i] = v with { Uv = new(Gloss(.24f + .43f * Ease((d - .61f) / .13f)), 0) };
        }
    }
    private static void Head(CampShape s) => Head(s, 0);
    /// <param name="only">0 whole; 2 muzzle; signed 1 ear, 3 antler, 4 eyelid.</param>
    private static void Head(CampShape s, int only)
    {
        if (only == 2)
        {
            int first = s.V.Count; float from = Down(Skull, MuzzleEnd + .008f);
            Skin(s, 40, 26, (a, b) => { float v = from + (1 - from) * b / 26f; var p = Skull(a / 40f, v); var m = (Skull(0, v) + Skull(.5f, v)) / 2; float wide = b == 0 ? .5f : 1 + .13f * Ease((p.Y - .040f) / .020f); return m + (p - m) * wide; }, Gloss(.58f), (_, _, p) => HeadColour(p), true, _ => -Vector3.UnitX);
            for (int i = first; i < s.V.Count; i++)
            {
                var v = s.V[i];
                s.V[i] = v with { Uv = new(Gloss(.25f + .38f * Ease((s.C[i].X - .026f) / .17f)), 0) };
            }
            return;
        }
        if (Math.Abs(only) == 4) { Eye(s, Math.Sign(only)); return; }
        if (only == 0) Skin(s, 52, 64, (a, b) => Skull(a / 52f, b / 64f), Gloss(.66f), (_, _, p) => HeadColour(p), true, _ => -Vector3.UnitX);
        foreach (int side in new[] { 1, -1 })
        {
            if (only != 0 && side != Math.Sign(only)) continue; bool ears = Math.Abs(only) <= 1, horns = only == 0 || Math.Abs(only) == 3;
            int startEar = s.V.Count;
            // The ears stand out behind the antlers, their open side to the front.
            Vector3 root = only == 0 ? new(-.060f, .284f, side * .034f) : new(-.062f, .288f, side * .044f) /* out on the hide, which is thicker than the drawn skull */, way = Vector3.Normalize(new(-.74f, .20f, side * (only == 0 ? .58f : .36f))), open = Vector3.Normalize(new(-.40f, -.42f, side * .80f)); open = Vector3.Normalize(open - way * Vector3.Dot(open, way)); var over = Vector3.Cross(way, open); const float length = .118f;
            Vector3 Ear(float q, float t, float back) { float wide = .029f * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(.10f + .90f * t, .72f))), .62f); if (only != 0) wide *= .34f + .66f * Ease(t / .34f); /* a narrow stalk */ return root + way * (length * t) + over * (q * wide) + open * (.55f * wide * q * q - back - .010f * t * t) - Vector3.UnitY * (.016f * t * t); }
            if (ears) Skin(s, 14, 20, (a, b) => Ear(a / 7f - 1, b / 20f, 0), Gloss(.64f), (a, b, p) =>
            {
                float u = a / 7f - 1, v = b / 20f;
                float tuft = Spot(new Vector3(7 * u + 1.7f * u * v, 3 * v, 2));
                float trim = Math.Max(Ease((MathF.Abs(u) - .68f) / .23f), Ease((v - .81f) / .14f));
                var lining = Mix(new(.265f, .137f, .078f), new(.735f, .658f, .544f), .31f + .75f * tuft);
                return Mix(lining, new(.034f, .019f, .011f), trim);
            }, false, _ => open);
            if (ears) Skin(s, 14, 20, (a, b) => Ear(a / 7f - 1, b / 20f, .0007f), Gloss(.72f), (a, b, p) => HeadColour(new(-.03f, .27f, 0)) * (.55f + .8f * Spot(p * 190)), false, _ => -open);
            // A paper-thin ear can face the camera even at the very edge.
            // Mark its actual border in the unused second coordinate of Gloss.
            for (int i = startEar; i < s.V.Count; i++)
            {
                int local = (i - startEar) % (15 * 21);
                float trim = Math.Max(Math.Abs(local % 15 - 7) / 7f, local / 15 / 20f);
                var v = s.V[i];
                s.V[i] = v with { Uv = new(v.Uv.X, -3 - trim) };
            }
            if (!horns) continue; Vector3 P(float x, float y, float z) => new(x, y, side * z);
            int startHorn = s.V.Count;
            Sweep(s, [P(-.066f, .238f, .022f), P(-.108f, .262f, .040f), P(-.165f, .270f, .072f), P(-.222f, .246f, .096f), P(-.268f, .196f, .102f)], .0092f, .0028f);
            Sweep(s, [P(-.100f, .258f, .037f), P(-.122f, .222f, .042f), P(-.152f, .184f, .043f)], .0062f, .0022f);
            Sweep(s, [P(-.196f, .262f, .086f), P(-.226f, .286f, .104f), P(-.264f, .292f, .116f)], .0056f, .0020f);
            for (int i = startHorn; i < s.V.Count; i++)
            {
                var v = s.V[i];
                s.V[i] = v with { Uv = new(v.Uv.X, -2) };
            }
        }
    }

    private static void HeadHair(CampShape s, int many, float length)
    {
        var random = new Random(231); for (int n = 0, tries = 0; n < many && tries < many * 8; tries++)
        {
            float u = random.NextSingle(), v = n % 2 == 0 ? .05f + .24f * random.NextSingle() /* over the place where the neck begins */ : .03f + .80f * random.NextSingle(); var (p, up, du, dv) = Sheet(Skull, Skull(.25f, .51f).Y < Skull(.25f, .50f).Y ? 1 : -1, u, v); if (p.Y < .070f || HeadColour(p).X < .035f) continue; // not on the nose and the eyelids
            Tuft(s, random, p, up, Vector3.Normalize(-Vector3.Normalize(dv) + Vector3.Normalize(du) * (.3f * (random.NextSingle() - .5f))), length * Math.Clamp(p.Y / .22f, .45f, 1.35f), 0, HeadColour(p)); n++;
        }
    }

#endif

    private ForwardMesh? bowSaw;
    internal ForwardMesh BowSaw(string hash)
    {
        if (bowSaw is not null) return bowSaw;
        var s = new CampShape();
        // X runs along the teeth. The bow rises in the XY plane.
        const float half = .110f;
        for (int side = -1; side <= 1; side += 2)
        {
            float z = .0007f * side;
            Vector3 Point(float x, float y) => new(x * side, y, z);
            s.Face(10, Vector4.One, Point(-half, 0), Point(half, 0), Point(half, .012f), Point(-half, .012f));
            const int teeth = 47;
            for (int j = 0; j < teeth; j++)
            {
                float x = -half + 2 * half * j / teeth;
                s.Face(10, Vector4.One, Point(x, 0), Point(x + .0023f, -.0031f), Point(x + 2 * half / teeth, 0));
            }
        }
        s.Face(10, Vector4.One, new(-half, .012f, .0007f), new(half, .012f, .0007f), new(half, .012f, -.0007f), new(-half, .012f, -.0007f));
        int rim = s.V.Count;
        // A bent steel strip with rolled corners.
        Skin(s, 10, 48, (a, b) =>
        {
            var (sn, cs) = MathF.SinCos(a * MathF.Tau / 10);
            float t = MathF.PI * b / 48;
            return new((half + .001f + .0048f * cs) * MathF.Cos(t),
                .005f + (.048f + .0048f * cs) * MathF.Sin(t), sn * .0045f);
        }, 10, (_, _, _) => Vector3.One, true, _ => -Vector3.UnitY);
        for (int j = 0; j < s.V.Count; j++)
        {
            var v = s.V[j]; var p = v.Position;
            s.V[j] = v with { Uv = new(10.25f + p.X * 2, j < rim ? p.Y / .012f : .54f + v.Normal.Z * .28f) };
        }
        Vector3 grip = new(-.129f, .027f, 0);
        var axis = Vector3.Normalize(new Vector3(-.66f, .75f, 0));
        var across = new Vector3(axis.Y, -axis.X, 0);
        Skin(s, 14, 18, (a, b) =>
        {
            float u = b / 9f - 1;
            var (sn, cs) = MathF.SinCos(a * MathF.Tau / 14);
            float taper = MathF.Sqrt(Math.Max(0, 1 - MathF.Pow(Math.Abs(u), 8))) * (.92f + .14f * u * u);
            return grip + axis * (u * .045f) + (across * (.014f * cs) + Vector3.UnitZ * (.010f * sn)) * taper;
        }, Gloss(.42f), (_, _, p) => Mix(new(.069f, .027f, .009f), new(.27f, .135f, .045f),
            Spot(new(Vector3.Dot(p, axis) * 30, Vector3.Dot(p, across) * 380, p.Z * 250))), true, p => p - grip);
        foreach (float u in new[] { -.021f, .021f })
        {
            var at = grip + u * axis;
            Vector4 brass = new(.54f, .36f, .12f, 1);
            s.Rod(at - Vector3.UnitZ * .0103f, at + Vector3.UnitZ * .0103f, .003f, 8, Gloss(.25f), colour: brass);
            for (int side = -1; side <= 1; side += 2)
            {
                var cap = new Vector3[8];
                for (int k = 0; k < cap.Length; k++)
                {
                    var (sn, cs) = MathF.SinCos(k * MathF.Tau / 8);
                    cap[k] = at + new Vector3(cs * .003f, side * sn * .003f, side * .0103f);
                }
                s.Face(Gloss(.25f), brass, cap);
            }
        }
        return bowSaw = s.Mesh("hunt-bow-saw", hash);
    }

    private ForwardMesh[]? hunt;
    /// <summary>Everything of this stage but the fire, the knife and the words.</summary>
    public ForwardMesh[] HuntMeshes(string hash) => hunt ??= [.. HuntParts().Select(p => {
#if WEB
        if (Array.IndexOf(remote, p.Name) is >= 0 and var part) return Remote(part, "hunt-" + p.Name, hash);
#endif
        var s = new CampShape(); p.Draw(s); return s.Mesh("hunt-" + p.Name, hash); })];
    private IEnumerable<(string Name, Action<CampShape> Draw)> HuntParts()
    {
        foreach (var part in DeerParts()) yield return part;
#if WEB
        foreach (string own in remote.Skip(6)) yield return (own, _ => { });
#else
        var world = Matrix4x4.CreateScale(Small) * Matrix4x4.CreateRotationY(DeerTurn) * Matrix4x4.CreateTranslation(DeerFoot);
        if (MeatFlank.Head)
        {
            yield return ("deer-head", s => { int from = s.V.Count; Head(s, 2); Place(s, from, world); });
            foreach (int side in new[] { 1, -1 })
            {
                string suffix = side > 0 ? "" : "-far";
                yield return ("deer-horn" + suffix, s => { Head(s, 3 * side); Place(s, 0, world); });
                yield return ("deer-eye" + suffix, s => { Head(s, 4 * side); Place(s, 0, world); });
            }
            yield return ("deer-ear", s => { int from = s.V.Count; Head(s, 1); Place(s, from, world); }); yield return ("deer-ear-far", s => { int from = s.V.Count; Head(s, -1); Place(s, from, world); });
        }
        else yield return ("deer-head", s => { int from = s.V.Count; Head(s); HeadHair(s, (int)HeadTufts, .0105f); Place(s, from, world); });
#endif
        yield return ("rock", s => { int from = s.V.Count; s.Table(RockWide, RockDeep, RockHigh, 0, fire.Wild ? MeatMake.ForestFloor : new(1 + (fire.Middle.X - .425f) / 2, 1 + fire.Middle.Y / 2, 1, 1), natural: fire.Wild); Place(s, from, Matrix4x4.CreateRotationY(-.03f) * Matrix4x4.CreateTranslation(RockAt)); });
        if (!fire.Wild) yield return ("grate", s => fire.Camp.Grate(s));
        // The grip of the knife: wood, a little thicker than the steel in it.
        yield return ("grip", s => { var (tip0, tip1, back) = HuntKnife; var way = Vector3.Normalize(tip1 - tip0); var c = tip0 + way * .034f - back * .0175f + new Vector3(0, .0014f, 0); Skin(s, 20, 24, (a, b) => { var (sn, cs) = MathF.SinCos(a * MathF.Tau / 20); float t = b / 12f - 1, wide = MathF.Pow(Math.Max(0, 1 - MathF.Pow(MathF.Abs(t), 7)), .5f) * (1 - .10f * MathF.Sin((t + 1) * 2.6f)); return c + way * (t * .0365f) + back * (cs * .0172f * wide) + Vector3.UnitY * (sn * .0088f * wide); }, Gloss(.48f), (_, _, p) => Mix(new(.060f, .028f, .013f), new(.170f, .088f, .042f), Spot(new Vector3(Vector3.Dot(p, way) * 24, Vector3.Dot(p, back) * 330, p.Y * 200))), true, p => p - c); });
        yield return ("ground", Floor); for (int part = 0; part < 3; part++) { int own = part; yield return ($"wood-{part}", s => Wood(s, own)); }
    }
    private const int FloorSteps = 12;
    private static float FloorStrip(int n) => float.Lerp(MeatPole.FarEdge, MeatPole.NearEdge, n / (float)FloorSteps);
    // Match the actual triangles of the hollow. The smooth curve alone can miss by millimetres.
    private float FloorY(float z)
    {
        if (!fire.HasPole) return ground;
        if (z <= MeatPole.FarEdge || z >= MeatPole.NearEdge) return ground - MeatPole.Lower(z);
        float t = (z - MeatPole.FarEdge) / (MeatPole.NearEdge - MeatPole.FarEdge) * FloorSteps;
        int i = Math.Min((int)t, FloorSteps - 1);
        return ground - float.Lerp(MeatPole.Lower(FloorStrip(i)), MeatPole.Lower(FloorStrip(i + 1)), t - i);
    }
    private void FallenLeaf(CampShape s, Vector3 at, Vector3 u, Vector3 w, float curl, float skew, Vector3 tone, int steps)
    {
        float clearance = .25f * (at.Y - FloorY(at.Z));
        s.Smooth(2, steps, (a, b) =>
        {
            float t = b / (float)steps, along = 2 * t - 1;
            float across = b == 0 || b == steps ? 0 : (a - 1) * MathF.Sin(MathF.PI * MathF.Pow(t, skew));
            var p = at + u * along + w * across;
            float fold = .10f * curl * (along * along + MathF.Abs(across));
            p.Y = FloorY(p.Z) + clearance + fold + .035f * (p.Y - at.Y);
            return p;
        }, 5.25f, new(tone, 1), false);
    }
    private void Floor(CampShape s)
    {
        var m = HuntAt;
        var burns = fire.Wild ? MeatMake.ForestFloor : new Vector4(1 + (fire.Middle.X - .425f) / 2, 1 + fire.Middle.Y / 2, 1, 1);
        void Strip(float a, float b) => s.Face(3, burns, new(m.X - 5, FloorY(a), a), new(m.X - 5, FloorY(b), b),
            new(m.X + 5, FloorY(b), b), new(m.X + 5, FloorY(a), a));
        if (fire.Wild)
        {
            // The diggable grid replaces this patch of the ground, with no raised platform.
            var lo = MeatMake.Clearing - MeatMake.ClearingHalf;
            var hi = MeatMake.Clearing + MeatMake.ClearingHalf;
            Strip(m.Z - 5, lo.Y);
            Strip(hi.Y, m.Z + 5);
            void Flank(float a, float b) => s.Face(3, burns, new(a, ground, lo.Y), new(a, ground, hi.Y),
                new(b, ground, hi.Y), new(b, ground, lo.Y));
            Flank(m.X - 5, lo.X);
            Flank(hi.X, m.X + 5);
        }
        else if (fire.HasPole)
        {
            // A soft hollow: lit like level ground, or the slope would show as a dark band.
            int first = s.V.Count;
            Strip(m.Z - 5, MeatPole.FarEdge);
            for (int n = 0; n < FloorSteps; n++) Strip(FloorStrip(n), FloorStrip(n + 1));
            Strip(MeatPole.NearEdge, m.Z + 5);
            for (int n = first; n < s.V.Count; n++) s.V[n] = s.V[n] with { Normal = Vector3.UnitY };
        }
        else Strip(m.Z - 5, m.Z + 5);
        bool Clear(float x, float z) => MathF.Abs(x - RockAt.X) < RockWide * 1.03f && MathF.Abs(z - RockAt.Z) < RockDeep * 1.05f || !fire.Wild && Vector2.Distance(new(x, z), fire.Middle) < .19f || Vector2.Distance(new(x, z), TreeAt) < .13f;
        for (int n = 0; n < 270; n++)
        {
            float x = m.X + R(-1.9f, 1.9f), z = m.Z + .75f - 3.1f * MathF.Pow(r.NextSingle(), 1.3f); if (Clear(x, z) || fire.Wild && MathF.Abs(x - MeatMake.Clearing.X) < MeatMake.ClearingHalf.X && MathF.Abs(z - MeatMake.Clearing.Y) < MeatMake.ClearingHalf.Y) continue;
            float size = R(.009f, .033f), turn = R(0, 6.28f), curl = R(.08f, .45f), skew = R(.65f, 1.4f), dry = r.NextSingle();
            var at = new Vector3(x, FloorY(z) + R(.0005f, .002f), z);
            var u = new Vector3(MathF.Cos(turn), R(-.12f, .12f), MathF.Sin(turn)) * size;
            var w = new Vector3(-MathF.Sin(turn), R(-.22f, .22f), MathF.Cos(turn)) * size * R(.30f, .61f);
            var tone = Vector3.Lerp(new(.058f, .026f, .012f), new(.265f, .141f, .052f), dry * dry) * R(.65f, 1.10f);
            if (fire.HasPole && MathF.Abs(x - .29f) < .77f && MathF.Abs(z + 2.115f) < .17f) continue;
            // Trade some of the leaves for low, weathered pebbles. Both fit in the old 18 vertices.
            if (n % 4 == 1)
            {
                s.Smooth(5, 2, (a, b) => {
                    var (sn, cs) = MathF.SinCos(a * MathF.Tau / 5);
                    return at + (u * cs + w * (sn * 1.35f)) * (b == 0 ? 0 : b == 1 ? .52f : .62f)
                        + Vector3.UnitY * (size * (b == 0 ? .27f : b == 1 ? .13f : -.32f));
                }, 2, burns, true);
                continue;
            }
            FallenLeaf(s, at, u, w, size * curl, skew, tone, 4);
        }
        if (!fire.Wild) for (int n = 0; n < 11; n++) { float a = .3f + n * MathF.Tau / 11; s.Stone(new(fire.Middle.X + MathF.Cos(a) * .185f, ground + .010f, fire.Middle.Y + MathF.Sin(a) * .195f), new Vector3(.040f, .028f, .034f) * R(.8f, 1.2f), n, 3.2f); }
        for (int n = 0; n < 22; n++)
        {
            float x = m.X - 2.3f + n * .21f + R(0, .2f), z = m.Z - 2.1f - 1.8f * r.NextSingle();
            float w = R(.026f, .102f), lean = R(-.17f, .17f);
            var root = Aside(new(x, z), w, n + 20);
            ForestTree(s, new(root.X, FloorY(root.Y) - .02f, root.Y), lean, w, n + 20);
        }
    }
    /// <summary>The eye that sees the whole deer stands among these trees. From its four places none may stand in the way.</summary>
    private Vector2 Aside(Vector2 root, float girth, int seed)
    {
        var off = root - new Vector2(HuntAt.X, HuntAt.Z); float free = .52f + girth + .03f * (seed * 7 % 11);
        // The lines of sight run along x and z. Lean and bend stay within the free width.
        if (MathF.Abs(off.X) < free && MathF.Abs(off.Y) < 4.1f) off.X = off.X < 0 ? -free : free;
        else if (MathF.Abs(off.Y) < free && MathF.Abs(off.X) < 4.1f) off.Y = off.Y < 0 ? -free : free;
        return new Vector2(HuntAt.X, HuntAt.Z) + off;
    }
    // Fewer sides leave room for a fork without increasing the vertex or triangle count.
    private static void ForestTree(CampShape s, Vector3 root, float lean, float girth, int seed)
    {
        var bend = new Vector3(lean * -.33f, 0, .05f * MathF.Sin(seed));
        var tip = root + new Vector3(lean, 3.40f + 1.2f * girth, -.08f);
        var tint = new Vector4(1, 1, .70f, 1);
        s.Rod(root, tip, girth, 9, 1, .38f, 4, seed, bend, .40f, tint);
        float t = .25f + .30f * (seed * 31 % 17) / 16f;
        var joint = Vector3.Lerp(root, tip, t) + bend * (4 * t * (1 - t));
        float angle = seed * 2.40f;
        var end = joint + new Vector3(.62f * MathF.Cos(angle), .48f + .24f * MathF.Cos(seed), .43f * MathF.Sin(angle));
        s.Rod(joint, end, girth * .42f, 5, 1, .38f, 1, seed, taper: .90f, colour: tint);
    }
    /// <summary>The wood behind whoever stands before the deer: one sees it when one walks round.</summary>
    private void Wood(CampShape s, int part)
    {
        var m = HuntAt; var dice = new Random(400 + part); float Any(float a, float b) => a + (b - a) * dice.NextSingle();
        for (int n = 0; n < 13; n++)
        {
            // Three parts of a ring: right, before the deer, left.
            float a = (-.62f + part * 1.45f + n * 1.45f / 13 + Any(0, .08f)), far = Any(2.7f, 4.4f); var at = new Vector2(m.X + MathF.Cos(a) * far, m.Z + MathF.Sin(a) * far);
            float lean = Any(-.18f, .18f), girth = Any(.030f, .107f); at = Aside(at, girth, n + 60 + part * 20);
            ForestTree(s, new(at.X, ground - .02f - (fire.HasPole ? MeatPole.Lower(at.Y) : 0), at.Y), lean, girth, n + 60 + part * 20);
        }
        // The last light between the trees, all the way round.
        for (int n = 0; n < 6; n++)
        {
            Vector3 On(int k, float up) { float a = ((part * 6 + k) % 18) * MathF.Tau / 18; return new(m.X + MathF.Cos(a) * 4.7f, ground - .1f + up, m.Z + MathF.Sin(a) * 4.7f); }
            int first = s.V.Count; float foot = fire.HasPole ? -MeatPole.Drop : 0;
            s.Face(6, Vector4.One, On(n + 1, foot), On(n + 1, 4.5f), On(n, 4.5f), On(n, foot));
            // Exactly one repeat of the existing 256-wide noise texture around the ring.
            for (int k = 0; k < 4; k++) s.V[first + k] = s.V[first + k] with { Uv = new(6, (part * 6 + (k < 2 ? n + 1 : n)) * (256f / 18)) };
        }
        for (int n = 0; n < 60; n++)
        {
            float a = -.62f + part * 1.45f + Any(0, 1.45f), far = Any(.9f, 2.6f), z = m.Z + MathF.Sin(a) * far;
            var at = new Vector3(m.X + MathF.Cos(a) * far, FloorY(z) + Any(.0005f, .002f), z); if (MathF.Abs(at.X - RockAt.X) < RockWide * 1.03f && MathF.Abs(at.Z - RockAt.Z) < RockDeep * 1.05f) continue;
            float size = Any(.012f, .030f), turn = Any(0, 6.28f), curl = Any(.1f, .55f), dry = dice.NextSingle(); var u = new Vector3(MathF.Cos(turn), Any(-.25f, .25f), MathF.Sin(turn)) * size; var w = new Vector3(-MathF.Sin(turn), Any(-.3f, .3f), MathF.Cos(turn)) * size * Any(.35f, .6f); var tone = Vector3.Lerp(new(.105f, .050f, .024f), new(.25f, .165f, .085f), dry * dry) * Any(.6f, 1.1f);
            FallenLeaf(s, at, u, w, size * curl, 1, tone, 5);
        }
    }
    /// <summary>The trunk the deer hangs from, for the eye that walks round: where it stands and how thick it is.</summary>
    internal (Vector2 At, float Wide) Stem => (TreeAt + new Vector2(-.02f, -.10f), .10f);
    internal Vector3? Portrait;
    /// <summary>Lamps for the camera: a warm white one from the upper left, a weaker one from the right, so that the shape of the deer and its hair can be read.</summary>
    internal IEnumerable<RenderLight> HuntLights()
    {
        var m = HuntAt;
        if (Portrait is { } dish)
        {
            // Rake the fat from behind the shoulder. Keep the foreground warm and the forest unlit.
            yield return RenderLight.Point("hunt-key", dish + new Vector3(-.27f, .81f, -.55f), new(1, .70f, .38f), 1.48f, 2);
            yield return RenderLight.Point("hunt-fill", dish + new Vector3(.16f, .62f, .88f), new(1, .85f, .67f), 1.22f, 2);
            yield return RenderLight.Point("hunt-rim", dish + new Vector3(-.18f, .25f, -.69f), new(1, .36f, .070f), 1.03f, 1.55f);
        }
        else
        {
            yield return RenderLight.Point("hunt-key", m + new Vector3(-.62f, 1.10f, .95f), new(1, .95f, .87f), 3.5f, 5);
            yield return RenderLight.Point("hunt-fill", m + new Vector3(.95f, .75f, 1.05f), new(1, .88f, .74f), .85f, 4);
            yield return RenderLight.Point("hunt-rim", m + new Vector3(.69f, .68f, -.61f), new(1, .445f, .155f), 1.52f, 3);
        }
        yield return RenderLight.Point("hunt-wood", m + new Vector3(-.66f, 1.18f, -.84f), new(.36f, .57f, 1), 1.24f, 4);
        yield return RenderLight.Point("hunt-behind", m + new Vector3(.25f, 1.15f, -1.35f), new(1, .93f, .84f), 2.2f, 4);
    }
}
