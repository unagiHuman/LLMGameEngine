using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// Only a proposal, drawn for still pictures (`campcheck --deer`): a whole small deer without its head, hung at the tree by the hocks.
/// The second state shows the place where the rib loin was taken out. The game never draws it.
/// </summary>
internal sealed partial class MeatKitchen
{
    /// <summary>0 not there, 1 whole, 2 without the rib loin of one side, 3 the stage that is only about the deer.</summary>
    internal static int Deer;
    private const float DeerTurn = .50f; private static float Small => Hunt ? HuntSize : .70f; private Vector3 DeerFoot => Hunt ? HuntFoot : new(Tree.X + .47f, ground, Tree.Y - .12f);
    private const int BodyAround = 136, BodyRows = 192, CoatLot = 4000, HindTufts = 1100, FrontTufts = 800, TailTufts = 200;
    private const float BellyDepth = .101f, NeckEnd = .032f, RumpWhite = .74f, BellyLight = .26f, JointShade = .32f;
    private const float BodyHair = .017f, HairWidth = .00132f, HairRise = .245f, ShinLength = .41f;
    private const float ShortHairWidth = .00052f, ShortHairRise = .14f;
    private const float BedHalf = .137f, BedEdge = .155f, BedDepth = .023f, RibPitch = .0335f, RibHeight = .007f, RibLight = .64f;
    private const float LipThickness = .0023f, ShoulderClearance = .759f, RibFilm = .18f;
    private const float BarX = -.046f, BarY = 1.448f;

#if !WEB // the page makes the deer: see web/deer.ts
    // Cross sections are denser over the ribs.
    private static Func<float, float, Vector3> Loft(params (float X, float Y, float Z, float Deep, float Wide)[] k)
    {
        return (u, v) =>
        {
            float t = Math.Clamp(v, 0, 1) * (k.Length - 1); int i = Math.Min(k.Length - 2, (int)t); t -= i;
            var a = k[Math.Max(0, i - 1)]; var b = k[i]; var c = k[i + 1]; var d = k[Math.Min(k.Length - 1, i + 2)];
            float At(float f, float g, float h, float j) => g + .5f * t * (h - f + t * (2 * f - 5 * g + 4 * h - j + t * (3 * (g - h) + j - f)));
            var (sn, cs) = MathF.SinCos(u * MathF.Tau);
            return new(At(a.X, b.X, c.X, d.X) + cs * At(a.Deep, b.Deep, c.Deep, d.Deep), At(a.Y, b.Y, c.Y, d.Y),
                At(a.Z, b.Z, c.Z, d.Z) + sn * At(a.Wide, b.Wide, c.Wide, d.Wide));
        };
    }

#endif
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
#if !WEB // the page makes the deer: see web/deer.ts
    private static readonly Func<float, float, Vector3> Torso = Loft(
        (-.035f, 1.292f, 0, .002f, .002f), (-.030f, 1.254f, 0, .064f, .066f),
        (-.016f, 1.160f, 0, .098f, .089f), (-.012f, 1.055f, 0, .097f, .077f),
        (-.005f, .960f, 0, BellyDepth, .071f), (-.002f, .925f, 0, .104f, .073f),
        (.001f, .890f, 0, .108f, .076f), (.004f, .855f, 0, .113f, .080f),
        (.008f, .820f, 0, .119f, .084f), (.013f, .785f, 0, .125f, .088f),
        (.018f, .750f, 0, .131f, .091f), (.022f, .715f, 0, .135f, .093f),
        (.024f, .680f, 0, .136f, .093f), (.023f, .645f, 0, .133f, .090f),
        (.021f, .610f, 0, .127f, .084f), (.015f, .555f, 0, .110f, .071f),
        (.003f, .490f, 0, .083f, .056f), (-.010f, .421f, 0, .060f, .044f),
        (-.020f, .360f, 0, .047f, .036f), (-.026f, .294f, 0, .038f, .030f),
        (-.025f, .242f, 0, NeckEnd, .026f));
    private static Vector3 Trunk1(float u, float v)
    {
        if (Hunt) return MeatFlank.Head ? Chest(u, v) : Necked(u, v); var p = Torso(u, v);
        p.Y += Ease((v - .87f) / .13f) * (.41f * (p.X + .025f) - .19f * p.Z);
        return p;
    }

    // A tapered bed along the back. Each rib arches from the spine towards the breast.
    private static (float Depth, float Ridge) Bed(float u, Vector3 p)
    {
        if (Deer != 2 || p.Y < .61f || p.Y > .99f || u < .14f || u > .52f) return default;
        float h = (p.Y - .801f) / .143f, a = (u - .333f - .022f * h) / (BedHalf - .013f * h);
        float b = h - .18f * a + .08f * a * a;
        float edge = 1 - a * a * (.68f + .32f * a * a) - b * b * (.60f + .40f * b * b) + .095f * (Spot(p * 48) - .5f);
        // Turn up over the shoulder before the chest meets the foreleg.
        edge -= 1.05f * Ease((ShoulderClearance + .058f - p.Y) / .122f) * Ease((p.X + .078f) / .063f);
        if (edge <= 0) return default;
        float sweep = p.Y - .803f - .024f * a + .014f * a * a + .002f * (Spot(p * 24) - .5f);
        float turn = sweep / (RibPitch - .0018f * a);
        float rib = Ease((.38f - MathF.Abs(turn - MathF.Round(turn))) / .33f) * Ease((.90f - a) / .40f);
        return (Ease(edge / BedEdge), rib);
    }

    private static Vector3 Hull(float u, float v)
    {
        var p = Trunk1(u, v); if (Hunt) return Bedded(p).At; var (g, ridge) = Bed(u, p);
        if (g == 0) return p;
        var radial = Vector3.Normalize(new Vector3(p.X - .012f, 0, p.Z * 1.35f));
        return p - radial * (g * (BedDepth - RibHeight * ridge));
    }

    private static float Shin(Vector3 p) => Math.Max(Ease((p.Y - 1.295f) / .135f), Ease((.47f - p.Y) / .13f) * Ease((p.X - .035f) / .06f));
    private static Vector3 DeerColour(Vector3 p)
    {
        float noise = Spot(p * 24), streak = Spot(p * new Vector3(176, 38, 176));
        float side = Ease((p.X + .089f + .026f * (noise - .5f)) / .089f);
        float rump = Ease((p.Y - 1.105f + .027f * (noise - .5f)) / .095f) * Ease((-.028f - p.X) / .054f) * Ease((1.355f - p.Y) / .09f);
        float chest = Ease((p.X - .035f) / .086f) * Ease((p.Y - .48f) / .12f) * Ease((1.17f - p.Y) / .18f);
        float inner = Ease((.085f - MathF.Abs(p.Z)) / .052f) * Ease((p.Y - 1.10f) / .09f) * Ease((p.X + .04f) / .08f);
        var c = Mix(new(.034f, .027f, .022f), new(.098f, .052f, .027f), side);
        c = Mix(c, new(.535f, .442f, .333f), Math.Max(RumpWhite * rump, BellyLight * Math.Max(chest, inner)));
        if (Hunt) { c = Mix(c * new Vector3(1.40f, 1.14f, .92f), new(.50f, .40f, .29f), .62f * Fleck(p)); }
        c = Mix(c, new(.050f, .035f, .027f), Shin(p));
        // Soft occlusion where the legs meet the trunk and at the joints.
        float Hollow(float x, float y, float w, float h) => Ease(1 - new Vector2((p.X - x) / w, (p.Y - y) / h).Length());
        float shade = Hollow(.010f, .622f, .056f, .12f) + Hollow(-.025f, 1.100f, .052f, .105f)
            + Hollow(-.023f, 1.395f, .064f, .066f) + Hollow(.085f, .453f, .054f, .056f);
        return c * (.50f + .62f * streak + .38f * noise) * (1 - JointShade * shade);
    }

    // Around each leg, follow the hair towards the hoof. The same angular coordinate
    // at successive cross sections keeps the streaks on the bent leg, without a seam.
    private static Vector3 ShortCoat(Vector3 p, float u, bool tail)
    {
        var (sn, cs) = MathF.SinCos(u * MathF.Tau);
        float streak = Spot(new(sn * 3.8f, p.Y * 16, cs * 3.8f));
        if (tail)
        {
            float tucked = Ease((p.Y - 1.228f) / .024f), under = Ease((cs - .54f) / .44f);
            return Mix(new(.56f, .49f, .38f), new(.070f, .039f, .023f), .50f * tucked + .32f * under)
                * (.89f + .22f * streak);
        }
        bool fore = p.Y < .60f;
        float down = fore ? ElbowDrawn - p.Y : p.Y - HindTop;
        float inner = Ease(((p.Z < 0 ? sn : -sn) - .18f) / .76f);
        float joint = Ease(1 - MathF.Abs(p.Y - (fore ? .285f : 1.408f)) / .052f);
        float ankle = Ease((fore ? .164f - p.Y : p.Y - 1.631f) / .056f);
        var coat = Mix(new(.265f, .082f, .032f), new(.12f, .080f, .055f), .56f + .44f * Ease(down / .105f));
        coat = Mix(coat, new(.29f, .219f, .15f), .38f * inner);
        return coat * (.88f + .24f * streak) * (1 - .18f * joint - .28f * ankle - .14f * Ease(cs));
    }

    private static void DeerSkin(CampShape s, Func<float, float, Vector3> at, int across, int down, bool body)
    {
        int start = s.V.Count, first = s.I.Count;
        bool shortCoat = !body && Hunt && Sleeved, tail = at == Brush;
        var depth = body && Deer >= 2 ? new float[(across + 1) * (down + 1)] : null;
        int sample = 0;
        Skin(s, across, down, (a, b) => at(a / (float)across, b / (float)down), Gloss(.72f), (a, b, p) =>
        {
            if (shortCoat) return ShortCoat(p, a / (float)across, tail);
            if (depth is null) return DeerColour(p);
            float u = a / (float)across; var raw = Trunk1(u, b / (float)down);
            if (Hunt) { float sunk = depth[sample++] = Bedded(raw).Depth; if (sunk == 0) return DeerColour(raw); float grain = Spot(raw * 156), fog = Spot(raw * new Vector3(53, 200, 65)); return Mix(DeerColour(raw), Mix(Mix(new(.060f, .006f, .008f), new(.150f, .028f, .025f), .6f * fog + .4f * grain), new(.30f, .17f, .16f), .30f * Ease((fog - .45f) / .4f)), Ease(sunk / .004f)); }
            var (g, ridge) = Bed(u, raw);
            depth[sample++] = g * (BedDepth - RibHeight * ridge) * Small;
            if (g == 0) return DeerColour(p);
            float fine = Spot(p * 156), cloud = Spot(p * 32);
            var valley = Mix(new(.097f, .009f, .014f), new(.209f, .043f, .038f), .6f * cloud + .4f * fine);
            float veil = Spot(new Vector3(p.X * 53, p.Y * 270, p.Z * 65));
            valley = Mix(valley, new(.360f, .218f, .217f), RibFilm * Ease((veil + .22f * cloud - .28f) / .64f));
            var bone = Mix(new(.39f, .255f, .226f), new(.62f, .508f, .412f), .55f * fine + .45f * cloud);
            var flesh = Mix(valley, bone, RibLight * ridge * (.76f + .32f * cloud));
            return Mix(DeerColour(raw), flesh, Ease(g * 3));
        }, true, _ => -Vector3.UnitX);
        if (depth is not null) BedLip(s, start, first, depth);
        if (!body) for (int i = start; i < s.V.Count; i++)
        {
            var vertex = s.V[i]; s.V[i] = vertex with { Uv = new(Gloss(shortCoat ? .65f - .05f * Shin(vertex.Position) : .72f - .28f * Shin(vertex.Position)), 0) };
        }
    }

    // Clip each sloping triangle to the shallow strip of exposed hide.
    private static void BedLip(CampShape s, int start, int first, float[] depth)
    {
        const float top = .00030f;
        var random = new Random(541);
        static Vector3 Point(Vector4 p) => new(p.X, p.Y, p.Z);
        static int Clip(ReadOnlySpan<Vector4> source, Span<Vector4> target, float limit, bool below)
        {
            int count = 0; var a = source[^1];
            foreach (var b in source)
            {
                if ((a.W < limit) != (b.W < limit))
                    target[count++] = Vector4.Lerp(a, b, (limit - a.W) / (b.W - a.W)) with { W = limit };
                if ((b.W < limit) == below) target[count++] = b;
                a = b;
            }
            return count;
        }
        Span<Vector4> face = stackalloc Vector4[5], strip = stackalloc Vector4[4];
        int end = s.I.Count;
        for (int i = first; i < end; i += 3)
        {
            for (int j = 0; j < 3; j++) { int at = (int)s.I[i + j]; face[j] = new(s.V[at].Position, depth[at - start]); }
            // The inward wall of the open hip meets the muscle, not the colour of the coat.
            bool hip = MeatFlank.Socket && face[0].Y * HuntSize > FlankHigh + .005f &&
                Math.Max(face[0].W, Math.Max(face[1].W, face[2].W)) > top;
            if (hip)
            {
                for (int j = 0; j < 3; j++)
                {
                    int at = (int)s.I[i + j]; var q = Point(face[j]);
                    float grain = Spot(q * new Vector3(170, 55, 100));
                    var dark = Mix(new(.044f, .005f, .009f), new(.139f, .020f, .023f), grain);
                    if (face[j].W <= top)
                    {
                        // Split the colour at the turn without staining the outer coat.
                        s.I[i + j] = (uint)s.V.Count; s.V.Add(s.V[at]); s.C.Add(new(dark, 1));
                    }
                    else s.C[at] = new(dark, 1);
                }
            }
            int n = Clip(face[..3], strip, top, false);
            if (n < 3) continue;
            n = Clip(strip[..n], face, top + LipThickness, true);
            if (n < 3) continue;
            uint k = (uint)s.V.Count;
            var p = Point(face[0]);
            var radial = Vector3.Normalize(new Vector3(p.X - .012f, 0, p.Z * 1.35f));
            var normal = Vector3.Cross(Point(face[1]) - p, Point(face[2]) - p);
            if (normal.LengthSquared() < 1e-20f) continue;
            normal = Vector3.Normalize(normal);
            var shade = Vector3.Normalize(radial + normal * .6f);
            for (int j = 0; j < n; j++)
            {
                var q = Point(face[j]);
                s.V.Add(new(q + radial * .00032f, shade, new(Gloss(.54f), 0)));
                { var pale = Mix(new(.46f, .315f, .250f), new(.69f, .565f, .456f), Spot(q * 134)); s.C.Add(new(hip ? new Vector3(.105f, .017f, .020f) : Hunt ? Mix(DeerColour(q) * .6f, pale, .06f) : pale, 1)); }
                if (j >= 2) s.I.AddRange([k, k + (uint)j - 1, k + (uint)j]);
            }
            for (int j = 0; j < n; j++)
            {
                var a = face[j]; var b = face[(j + 1) % n];
                if (a.W != top || b.W != top) continue;
                var edge = Point(b) - Point(a);
                if (edge.LengthSquared() < .0008f * .0008f) continue;
                var inward = Vector3.Normalize(Vector3.Cross(radial, edge));
                var root = Point(a) + edge * random.NextSingle() - inward * .0028f + radial * .0008f;
                Tuft(s, random, root, radial, Vector3.Normalize(inward + .53f * Vector3.UnitY), .0045f, 0);
            }
        }
    }

    // Three tips share four roots. Vary the angle and the light within the lock.
    private static void Tuft(CampShape s, Random random, Vector3 p, Vector3 up, Vector3 way, float length, float shin, Vector3? tone = null)
    {
        float Next() => random.NextSingle();
        bool fine = Hunt && Sleeved && tone.HasValue;
        var side = Vector3.Normalize(Vector3.Cross(up, way));
        float span = length * (.79f + .39f * Next()) * float.Lerp(1, ShinLength, shin);
        var root = p + up * .00019f;
        var spread = (side + up * (.58f * (Next() - .5f))) * ((fine ? ShortHairWidth : HairWidth) * (.80f + .32f * Next()));
        var shine = Vector3.Normalize(up - way * .13f + side * ((fine ? .20f : .38f) * (Next() - .5f)));
        var c = (tone ?? DeerColour(p)) * (fine ? .86f + .27f * Next() : .78f + .50f * Next());
        float kind = Gloss(fine ? .61f - .06f * shin : .69f - .23f * shin);
        uint k = (uint)s.V.Count;
        for (int j = 0; j < 4; j++)
        {
            s.V.Add(new(root + spread * (j - 1.5f), shine, new(kind, 0)));
            s.C.Add(new(c * (fine ? .68f + .18f * Next() : .52f + .38f * Next()), 1));
        }
        for (int j = 0; j < 3; j++)
        {
            var tip = root + spread * (j - 1) + (way + side * (.11f * (Next() - .5f)) + up * ((fine ? ShortHairRise : HairRise) * (.7f + .6f * Next()))) * (span * (.84f + .26f * Next()));
            s.V.Add(new(tip, shine, new(kind, 0)));
            float light = fine ? (j == 1 ? 1.04f : 1.08f + .23f * Next()) : (j == 1 ? .77f : 1.40f + .56f * Next());
            s.C.Add(new(Vector3.Min(c * light, new(.94f)), 1));
            uint a = k + (uint)j; s.I.AddRange([a, a + 4, a + 1]);
        }
    }

    private static void DeerHair(CampShape s, int many, Func<float, float, Vector3> at, int seed, float length, float direction, bool body = false, bool far = false)
    {
        var random = new Random(seed);
        float Next() => random.NextSingle();
        bool shortCoat = !body && Hunt && Sleeved, tail = at == Brush;
        float turn = at(.25f, .51f).Y < at(.25f, .50f).Y ? 1 : -1;
        for (int n = 0, tries = 0; n < many && tries < many * 8; tries++)
        {
            float u = Next(), v = Next(), facing = MathF.Sin(u * MathF.Tau - DeerTurn);
            if (far ? facing >= -.10f : facing < -.20f) continue; // the side that one sees first, or the other one
            var (p, up, du, dv) = Sheet(at, turn, u, v);
            float sweep = .54f * (Spot(p * 27) - .5f) + .22f * (Next() - .5f);
            if (shortCoat) sweep *= tail ? .65f : .38f;
            var way = Vector3.Normalize(Vector3.Normalize(dv) * direction + Vector3.Normalize(du) * sweep);
            float span = length;
            if (!body && Hunt && MeatFlank.On && MeatFlank.Hip && direction > 0 && (p.Z > 0 || MeatFlank.Both) && p.X > -.066f && p.Y < (FlankHigh + (float)MeatFlank.Long / 2 - .004f) / HuntSize) continue;
            if (body && Hunt && Bedded(Trunk1(u, v)).Depth > 0) continue; if (body && Deer == 2)
            {
                if (Bed(u, p).Depth > 0) continue;
                if (Bed(u, p + way * length).Depth > 0) span *= .34f;
            }
            if (shortCoat) Tuft(s, random, p, up, way, span * .72f, tail ? 0 : .78f + .22f * Shin(p), ShortCoat(p, u, tail));
            else Tuft(s, random, p, up, way, span, Shin(p));
            n++;
        }
    }

    private static Func<float, float, Vector3> Hind(int side) => Loft(
        (.020f, 1.004f, side * .039f, .023f, .014f), (.019f, 1.071f, side * .052f, .067f, .037f),
        (.009f, 1.163f, side * .068f, .082f, .046f), (.003f, 1.246f, side * .087f, .069f, .035f),
        (.009f, 1.301f, side * .099f, .046f, .025f), (-.012f, 1.361f, side * .109f, .028f, .018f),
        (-.028f, 1.408f, side * .114f, .020f, .014f), (-.022f, 1.454f, side * .118f, .014f, .011f),
        (-.006f, 1.523f, side * .122f, .012f, .010f), (.014f, 1.614f, side * .124f, .011f, .009f),
        (.024f, 1.662f, side * .125f, .014f, .012f), (.034f, 1.694f, side * .125f, .011f, .010f));

    // The shoulder starts inside the chest. The elbow turns forwards below it.
    private static Func<float, float, Vector3> Front(int side) => Loft(
        Hunt ? (.010f, .733f, side * .046f, .018f, .009f) : (.008f, .784f, side * .042f, .018f, .009f), Hunt ? (.014f, .712f, side * .056f, .040f, .017f) : (.014f, .723f, side * .056f, .043f, .018f),
        (.035f, .662f, side * .067f, .064f, .027f), (.063f, .586f, side * .073f, .058f, .029f),
        (.079f, .517f, side * .073f, .040f, .023f), (.081f, .462f, side * .070f, .027f, .018f),
        (.099f, .412f, side * .064f, .018f, .015f), (.123f, .328f, side * .060f, .014f, .012f),
        (.133f, .285f, side * .059f, .016f, .013f), (.141f, .205f, side * .057f, .010f, .009f),
        (.145f, .139f, side * .056f, .013f, .011f), (.148f, .104f, side * .056f, .011f, .009f));

    private static readonly Func<float, float, Vector3> Brush = Loft(
        (-.069f, 1.252f, 0, .010f, .015f), (-.091f, 1.237f, 0, .016f, .024f),
        (-.107f, 1.210f, 0, .015f, .023f), (-.118f, 1.183f, 0, .010f, .015f), (-.120f, 1.163f, 0, .001f, .002f));

    private static void Hooves(CampShape s, Vector3 ankle, float direction)
    {
        foreach (float half in new[] { -1f, 1f })
        {
            var toe = Loft((-.002f, -.010f, half * .004f, .008f, .005f), (.001f, .003f, half * .005f, .012f, .007f),
                (.006f, .021f, half * .007f, .010f, .006f), (.011f, .034f, half * .008f, .006f, .004f),
                (.013f, .038f, half * .009f, .0005f, .0005f));
            Skin(s, 12, 9, (a, b) => ankle + toe(a / 12f, b / 9f) * new Vector3(1, direction, 1), Gloss(.43f),
                (_, b, _) => Mix(new(.040f, .033f, .026f), new(.017f, .015f, .014f), b / 7f), true, _ => -Vector3.UnitX);
        }
    }

    /// <summary>The near hind leg can be a part of its own, as it may leave the deer.</summary>
    private static bool Apart => Hunt && MeatFlank.On && MeatFlank.Hip;
    private static void Limbs(CampShape s, bool shank = false, bool loop = false, int only = 1)
    {
        foreach (int side in new[] { 1, -1 })
        {
            if (loop) { if (side != only) continue; goto Loop; }
            bool real = side > 0 || MeatFlank.Both; if (shank && side != only) continue;
            if (Apart && shank != real) { if (!shank && !Sleeved) { DeerSkin(s, FrontDrawn(side), 26, 52, false); Hooves(s, new(.148f, .104f, side * .056f), -1); } continue; }
            DeerSkin(s, HindDrawn(side), Hunt ? 26 : 32, Hunt ? 52 : 68, false); if (!shank) DeerSkin(s, Front(side), Hunt ? 26 : 32, Hunt ? 52 : 68, false);
            Hooves(s, new(.034f, 1.694f, side * .125f), 1); if (!shank) Hooves(s, new(.148f, .104f, side * .056f), -1);
            Loop: if (shank && !loop) continue; // the loop it hangs by is a part of its own: off the bar it is gone
            var tendon = Loft((-.026f, 1.375f, side * .111f, .010f, .008f), (-.047f, 1.414f, side * .114f, .007f, .006f),
                (-.060f, BarY, side * .117f, .0045f, .005f), (-.040f, 1.493f, side * .120f, .005f, .004f),
                (-.006f, 1.539f, side * .122f, .006f, .004f));
            Skin(s, 12, 20, (a, b) => tendon(a / 12f, b / 20f), Gloss(.46f),
                (_, _, p) => Mix(DeerColour(p), new(.28f, .199f, .123f), .35f), true, _ => -Vector3.UnitX);
        }
        if (shank) return; DeerSkin(s, Brush, 20, 14, false);
        if (Hunt) return;
        // Dark cloth follows the slant of the neck and tucks under it.
        Vector3 centre = new(-.025f, .242f, 0);
        Skin(s, 52, 10, (a, b) =>
        {
            float u = a / 52f, wrap = Math.Min(1, b / 6f); var p = Trunk1(u, .96f + .04f * wrap);
            var side = new Vector3(p.X - centre.X, 0, p.Z);
            float fold = .0020f * MathF.Sin(b * 2.3f + MathF.Sin(u * 3 * MathF.Tau));
            p += Vector3.Normalize(side) * (b == 0 ? -.001f : .0028f + fold);
            p.Y -= .005f * wrap;
            return Vector3.Lerp(p, centre - new Vector3(0, .010f, 0), Math.Max(0, (b - 6) / 4f));
        }, Gloss(.90f), (_, b, p) => Mix(new(.025f, .021f, .018f), new(.096f, .068f, .044f), Spot(p * 125) * (1 - b / 12f)), true, _ => -Vector3.UnitX);
    }

#endif
    private IEnumerable<(string Name, Action<CampShape> Draw)> DeerParts()
    {
        var world = Matrix4x4.CreateScale(Small) * Matrix4x4.CreateRotationY(DeerTurn) * Matrix4x4.CreateTranslation(DeerFoot);
#if !WEB
        void On(CampShape s, Action what) { int from = s.V.Count; what(); Place(s, from, world); }
#endif
#if WEB
        foreach (string own in new[] { "deer-body", "deer-legs", "deer-loop-far", "deer-loop", "deer-leg-coat", "deer-far-legs", "deer-shank", "deer-shank-far", "deer-fore", "deer-fore-far" }) yield return (own, _ => { });
#else
        yield return ("deer-body", s => On(s, () => { DeerSkin(s, Hull, MeatFlank.Head ? 56 : Hunt ? 80 : BodyAround, MeatFlank.Head ? 60 : Hunt ? 110 : BodyRows, true); if (Hunt) Behind(s); }));
        if (!MeatFlank.Head) for (int lot = 0; lot < (Hunt ? 3 : 2); lot++)
        {
            int seed = 115 + lot;
            yield return ($"deer-coat-{lot}", s => On(s, () => DeerHair(s, Hunt ? 2230 : CoatLot, Hunt ? Hull : Trunk1, seed, BodyHair, -1, true)));
        }
        yield return ("deer-legs", s => On(s, () => Limbs(s)));
        if (Sleeved) foreach (string own in new[] { "deer-shank", "deer-shank-far", "deer-fore", "deer-fore-far" }) yield return (own, _ => { }); // their hide can be drawn off: see LegMeshes
        if (Apart && !Sleeved) yield return ("deer-shank", s => On(s, () => { Limbs(s, true); DeerHair(s, 520, HindDrawn(1), 52, .0145f, 1); if (MeatFlank.Both) DeerHair(s, 420, HindDrawn(1), 152, .0145f, 1, false, true); }));
        if (Apart && MeatFlank.Both && !Sleeved) yield return ("deer-shank-far", s => On(s, () => { Limbs(s, true, false, -1); DeerHair(s, 420, HindDrawn(-1), 50, .0145f, 1); DeerHair(s, 520, HindDrawn(-1), 150, .0145f, 1, false, true); }));
        if (Apart && MeatFlank.Both) yield return ("deer-loop-far", s => On(s, () => Limbs(s, true, true, -1)));
        if (Apart) yield return ("deer-loop", s => On(s, () => Limbs(s, true, true)));
        yield return ("deer-leg-coat", s => On(s, () =>
        {
            foreach (int side in new[] { 1, -1 })
            {
                if (!Apart || side < 0 && !MeatFlank.Both) DeerHair(s, Hunt ? 520 : HindTufts, HindDrawn(side), 51 + side, .0145f, 1);
                if (!Sleeved) DeerHair(s, MeatFlank.Head ? 240 : Hunt ? 380 : FrontTufts, FrontDrawn(side), 63 + side, .0125f, 1);
            }
            DeerHair(s, TailTufts, Brush, 84, .015f, 1);
        }));
        if (Hunt && !MeatFlank.Head) for (int lot = 0; lot < 2; lot++) { int seed = 215 + lot; yield return ($"deer-far-{lot}", s => On(s, () => DeerHair(s, 2230, Hull, seed, BodyHair, -1, true, true))); }
        if (Hunt) yield return ("deer-far-legs", s => On(s, () => { foreach (int side in new[] { 1, -1 }) { if (!Apart || side < 0 && !MeatFlank.Both) DeerHair(s, 420, HindDrawn(side), 151 + side, .0145f, 1, false, true); if (!Sleeved) DeerHair(s, MeatFlank.Head ? 190 : 300, FrontDrawn(side), 163 + side, .0125f, 1, false, true); } DeerHair(s, 90, Brush, 184, .015f, 1, false, true); }));
#endif
        if (Hunt) yield return ("deer-trunk", Stem);
        void Stem(CampShape s)
        {
            var foot = new Vector3(TreeAt.X - .02f, ground, TreeAt.Y - .10f); s.Rod(foot - new Vector3(0, .03f, 0), foot + new Vector3(-.05f, 2.3f, -.08f), Hunt ? .084f : .120f, 38, 1, .30f, 40, 91, new(.02f, 0, .01f), .20f); for (int n = 0; n < 7; n++) { float a = n * .9f, l = .20f + .05f * (n % 3); var way = new Vector3(MathF.Cos(a), 0, MathF.Sin(a)); s.Rod(foot + way * .060f + new Vector3(0, .090f, 0), foot + way * l - new Vector3(0, .012f, 0), .046f, 16, 1, .30f, 7, n + 93, new(0, -.012f, 0), .62f); }
        }
        yield return ("deer-tree", s =>
        {
            var foot = new Vector3(TreeAt.X - .02f, ground, TreeAt.Y - .10f); if (!Hunt) Stem(s);
            // A branch above the hooves, with the stretcher through the two tendon loops.
            Vector3 top = DeerFoot + new Vector3(0, 1.72f * Small, 0), a0 = foot + new Vector3(-.01f, 1.30f, -.02f);
            var a1 = top + new Vector3(-.085f, .080f, 0); var a2 = top + new Vector3(.40f, .035f, .16f);
            s.Rod(a0, a1, .042f, 22, 1, .30f, 12, 101, new(0, .015f, 0), .12f);
            s.Rod(a1, a2, .037f, 22, 1, .30f, 12, 101, new(0, .008f, 0), .2f);
            Sawn(s, a2, Vector3.Normalize(a2 - a1), .0290f, 5);
            if (Hunt) Sawn(s, a0, Vector3.Normalize(a0 - a1), .041f, 5); // seen while the trunk is left out of the picture
            Vector3 OnBar(float z) => Vector3.Transform(new Vector3(BarX, BarY, z), world);
            var bar = Vector3.Normalize(OnBar(1) - OnBar(0)); var limb = Vector3.Normalize(a2 - a1);
            s.Rod(OnBar(-.175f), OnBar(.175f), .0069f, 16, 1, .16f, 14, 17, default, .08f);
            foreach (int side in new[] { 1, -1 })
            {
                float t = side > 0 ? .22f : .064f;
                Vector3 lower = OnBar(side * .148f), upper = Vector3.Lerp(a1, a2, t) + Vector3.UnitY * (.032f * t * (1 - t));
                Vector3 Low(float q) => WrapCord(lower, bar, .0093f, q, -1.24f, side);
                Vector3 High(float q) => WrapCord(upper, limb, .039f, q, 1.32f, side);
                Cord(s, Low, bar, 48); Cord(s, High, limb, 60);
                Vector3 start = Low(1), end = High(0), taut = Vector3.Normalize(end - start);
                Cord(s, q => Vector3.Lerp(start, end, q), Vector3.UnitX, 24);
                var knot = start + taut * .014f;
                Cord(s, q => WrapCord(knot, taut, .005f, q, .5f, side), taut, 36);
                var tail = knot + bar * (.009f * side) - taut * .022f;
                s.Rod(knot, tail, .0026f, 7, Gloss(.87f), .12f, 6, side, bar * (.005f * side), .23f, new(.185f, .125f, .074f, 1));
            }
        });
    }

    private static Vector3 WrapCord(Vector3 at, Vector3 axis, float radius, float t, float angle, float side)
    {
        var across = Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitY));
        var (sn, cs) = MathF.SinCos(angle + side * 3 * MathF.Tau * t);
        return at + (across * cs + Vector3.Cross(axis, across) * sn) * radius + axis * ((t - .5f) * .0165f);
    }

    private static void Cord(CampShape s, Func<float, Vector3> path, Vector3 guide, int steps)
    {
        // A continuous tube has no bright caps between turns.
        const int around = 7;
        var rings = new Vector3[steps + 1, around];
        for (int b = 0; b <= steps; b++)
        {
            float t = b / (float)steps;
            var tangent = Vector3.Normalize(path(Math.Min(1, t + .001f)) - path(Math.Max(0, t - .001f)));
            var right = Vector3.Normalize(Vector3.Cross(tangent, guide)); var up = Vector3.Cross(tangent, right);
            for (int a = 0; a < around; a++)
            {
                var (sn, cs) = MathF.SinCos(a * MathF.Tau / around);
                rings[b, a] = path(t) + (right * cs + up * sn) * .0028f;
            }
        }
        Skin(s, around, steps, (a, b) => rings[b, a], Gloss(.87f),
            (a, b, _) => new Vector3(.278f, .198f, .116f) * (.92f + .17f * MathF.Sin(a * MathF.Tau * 2 / around - b * 1.6f)),
            true, p => p - path(.5f));
    }
}
