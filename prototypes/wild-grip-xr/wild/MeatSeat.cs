using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The guest's place: a low stump laid for one, with a cloth, a round straw mat for the plate, fork and knife and a wooden cup, and a log to sit on behind it.
/// The guest is never seen. What they brought lies on the log, and changes with the order.
/// </summary>
public sealed partial class MeatDish
{
    public const float StoolWide = .078f; public Vector2 Stool => (Seat ?? default) + new Vector2(.150f, -.198f); public float StoolTop => Ground + .052f;
    public bool AtStool(Vector3 p, float more = 0) => Seat is not null && Vector2.Distance(new(p.X, p.Z), Stool) < StoolWide + more;
    /// <summary>Which of the guests sits there now.</summary>
    public int Guest { get; set; }
    private readonly Dictionary<int, ForwardMesh> brought = [];
    private ForwardMesh? laid; internal ForwardMesh? Table(string hash) { if (Seat is not { } seat) return null; if (laid is null) { var s = new CampShape(); Laid(s, seat); laid = s.Mesh("seat", hash); } return laid; }
    internal ForwardMesh? Brought(string hash) { if (Seat is null) return null; int one = Guest % 6; if (!brought.TryGetValue(one, out var mesh)) { var s = new CampShape(); Bring(s, one, new(Stool.X, StoolTop, Stool.Y)); brought[one] = mesh = s.Mesh("guest-" + one, hash); } return mesh; }

    private const float Own = 18.46f; // the material that carries its own colour, dull
    private static void Paint(CampShape s, int from, Func<Vector3, Vector3, Vector4> colour) { for (int n = from; n < s.V.Count; n++) s.C[n] = colour(s.V[n].Position, s.V[n].Normal); }
    private static void Tint(CampShape s, int from, Vector3 colour, float rough = Own) { for (int n = from; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(rough, 0) }; s.C[n] = new(colour, 1); } }
    private static void Steel(CampShape s, int from) { for (int n = from; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(18.12f, 0) }; s.C[n] = new(.47f, .49f, .52f, 1); } }
    private static void Wood(CampShape s, int from, float across = 3) { for (int n = from; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(8.3f, s.V[n].Position.X * across) }; s.C[n] = Vector4.One; } }

    // Everything on the cloth is laid for somebody who sits on the log and looks this way.
    private void Laid(CampShape s, Vector2 seat)
    {
        var to = Vector2.Normalize(Stool - seat); Vector3 ahead = new(to.X, 0, to.Y), right = new(to.Y, 0, -to.X) /* the right hand of the guest */; float low = SeatTop - .0040f; var middle = new Vector3(seat.X, low, seat.Y);
        // Linen, pale on the dark wood, with two woven stripes near its ends; its corners hang over the edge.
        const int Round = 120, In = 26; const float HalfU = .176f, HalfV = .134f, Edge0 = SeatWide + .003f; int from = s.V.Count;
        float Hem(float turn) { var (si, co) = MathF.SinCos(turn); return MathF.Pow(MathF.Pow(MathF.Abs(co) / HalfU, 9) + MathF.Pow(MathF.Abs(si) / HalfV, 9), -1 / 9f); }
        s.Smooth(Round, In, (a, b) =>
        {
            float turn = -a * MathF.Tau / Round, r = Math.Max(.0001f, Hem(turn) * (1 - b / (float)In)), over = Math.Max(0, r - Edge0), k = r > Edge0 ? Edge0 + over * .30f * (1 + .5f * MathF.Sin(turn * 9)) : r; var (si, co) = MathF.SinCos(turn);
            float fold = .0022f * (MeatJuice.Patch(new Vector3(co * r * 21, si * r * 21, 3), 1) - .3f) * Math.Clamp((r - .100f) / .03f, 0, 1); return middle + right * (co * k) + ahead * (si * k) + new Vector3(0, .0010f + Math.Max(0, fold) - over * .92f, 0);
        }, Own, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { int a = (n - from) % (Round + 1), b = (n - from) / (Round + 1); s.C[n] = new(b is 2 or 3 ? new Vector3(.33f, .075f, .050f) : new(.56f, .51f, .42f), 1); }
        // A coil of plaited straw shows where the plate goes.
        MeatLarder.Turned(s, 64, [.. Enumerable.Range(0, 49).Select(n => { float r = .1085f * (1 - n / 48f); return (r, .0014f + (n == 0 ? 0 : .0016f + .0009f * MathF.Cos(n * MathF.PI / 2))); })], Own, (b, a, r) => { float strand = .5f + .5f * MathF.Sin(a * MathF.Tau * MathF.Max(6, MathF.Round(r * 420)) + r * 900), q = .72f + .34f * strand; return new(new Vector3(.37f, .245f, .105f) * q, 1); }, null, middle);
        // Fork on the left, knife on the right, each with a handle of wood.
        Vector3 At(float u, float v, float y) => middle + right * u + ahead * v + new Vector3(0, .0030f + y, 0);
        void Handle(float u) { int w = s.V.Count; s.Rod(At(u, .058f, .0032f), At(u, -.002f, .0030f), .0052f, 10, 8, .06f, 6, 5, default, .22f); Wood(s, w); }
        const float Fork = -.1235f, Knife = .1235f; Handle(Fork); Handle(Knife); int metal = s.V.Count;
        s.Rod(At(Fork, .000f, .0030f), At(Fork, -.026f, .0042f), .0022f, 8, 8); s.Rod(At(Fork - .0068f, -.0265f, .0042f), At(Fork + .0068f, -.0265f, .0042f), .0024f, 8, 8); for (int n = -1; n <= 1; n++) s.Rod(At(Fork + n * .0062f, -.026f, .0042f), At(Fork + n * .0058f, -.060f, .0030f), .0014f, 8, 8, 0, 3, 0, new(0, -.0012f, 0), .35f);
        // The blade is broad and round at its end, as table knives are.
        s.Smooth(16, 10, (a, b) => { var (sa, ca) = MathF.SinCos(-a * MathF.Tau / 16); float t = b / 10f, wide = .0066f * MathF.Sqrt(Math.Max(0, 1 - MathF.Pow(Math.Max(0, t - .72f) / .28f, 2))) * (t < .06f ? .5f : 1); return At(Knife + ca * wide, -.001f - .066f * t, .0026f + sa * .0011f); }, 8, Vector4.One, true); Steel(s, metal);
        // A cup carved from birch, dark inside with tea.
        var cup = At(.092f, .092f, -.0020f); int wood = s.V.Count; MeatLarder.Turned(s, 36, [(.0001f, 0), (.0150f, 0), (.0190f, .006f), (.0215f, .018f), (.0222f, .034f), (.0212f, .0352f), (.0200f, .0340f), (.0192f, .0270f)], 8, (_, _, _) => Vector4.One, turn => 1 + .015f * MathF.Sin(turn * 3), cup); s.Rod(cup + right * .020f + new Vector3(0, .026f, 0), cup + right * .036f + new Vector3(0, .022f, 0), .0050f, 10, 8, .05f, 3); Wood(s, wood, 9);
        MeatLarder.Turned(s, 28, [(.0194f, .0272f), (.0100f, .0272f), (.0001f, .0272f)], 18.12f, (_, _, _) => new(.060f, .022f, .007f, 1), null, cup);
        // The log to sit on is freshly sawn: pale, not grey like the stump of the cook.
        s.Smooth(48, 5, (a, b) => { float turn = -a * MathF.Tau / 48, r = (StoolWide - .003f + .008f * Wave(turn, 2.2f, 3)) * (1 - b / 5f * .999f); return new(Stool.X + MathF.Cos(turn) * r, StoolTop + .0012f, Stool.Y + MathF.Sin(turn) * r); }, 8, Vector4.One, true);
        for (int n = s.V.Count - 49 * 6; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Normal = Vector3.UnitY, Uv = new(8.2f + (s.V[n].Position.Z - Stool.Y), (s.V[n].Position.X - Stool.X) * 3) }; s.C[n] = new(1, 1, .9f, 1); }
    }

    // What lies on the log tells who is coming.
    private static void Bring(CampShape s, int guest, Vector3 at)
    {
        at.Y += .0015f; void Ball(Vector3 p, Vector3 half, Vector3 colour, float rough = Own, float power = 2) { int f = s.V.Count; s.Stone(p, half, 5, power, 20); Tint(s, f, colour, rough); } void Bar(Vector3 a, Vector3 b, float r, Vector3 colour, float rough = Own, Vector3 bend = default) { int f = s.V.Count; s.Rod(a, b, r, 12, 8, .03f, 8, 3, bend); Tint(s, f, colour, rough); }
        void Loop(Vector3 middle, float rx, float rz, float thick, Vector3 colour, float lift = 0, float tilt = 0) { int f = s.V.Count; s.Smooth(48, 10, (a, b) => { float t = -a * MathF.Tau / 48, q = b * MathF.Tau / 10; var way = new Vector3(MathF.Cos(t), 0, MathF.Sin(t)); return middle + new Vector3(way.X * rx, lift * MathF.Sin(t * 2) + tilt * way.X, way.Z * rz) + way * (thick * MathF.Cos(q)) + new Vector3(0, thick * MathF.Sin(q), 0); }, 8, Vector4.One, true); Paint(s, f, (_, _) => new(colour, 1)); for (int n = f; n < s.V.Count; n++) s.V[n] = s.V[n] with { Uv = new(Own, 0) }; }
        switch (guest)
        {
            case 0: // The hunter's felt hat with a feather in its band.
                MeatLarder.Turned(s, 44, [(.0001f, .0005f), (.066f, .0020f), (.069f, .0040f), (.066f, .0050f), (.0440f, .0062f), (.0425f, .0066f), (.0418f, .0072f), (.0408f, .0165f), (.0400f, .0172f), (.0365f, .034f), (.0290f, .041f), (.0140f, .0385f), (.0001f, .0360f)], Own, (b, _, r) => new(b is > .48f and < .62f ? new Vector3(.060f, .030f, .014f) : new(.080f, .105f, .048f), 1), turn => 1 + .05f * MathF.Cos(turn * 2), at);
                {
                Vector3 foot = at + new Vector3(.012f, .011f, .0415f), end = at + new Vector3(.066f, .050f, .020f), side = Vector3.Normalize(Vector3.Cross(end - foot, new Vector3(-.3f, .5f, 1))); Bar(foot, end, .0011f, new(.55f, .48f, .36f));
                foreach (int face in new[] { 1, -1 }) { int f = s.V.Count; s.Smooth(8, 16, (a, b) => { float t = b / 16f, wide = .0085f * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(.08f + .92f * t, .75f))), .8f); var p = Vector3.Lerp(foot, end, .15f + .87f * t) + side * (wide * (a / 4f - 1) * face); return p + new Vector3(0, 0, .0030f * MathF.Sin(t * 3)) ; }, 8, Vector4.One, false); for (int n = f; n < s.V.Count; n++) { int b = (n - f) / 9; s.V[n] = s.V[n] with { Uv = new(Own, 0) }; s.C[n] = new(b % 5 < 2 ? new Vector3(.085f, .050f, .026f) : new(.42f, .30f, .17f), 1); } }
                break;
            }
            case 1: // Who climbed the stream: a coil of rope and a clip.
                for (int n = 0; n < 6; n++) Loop(at + new Vector3(.002f * MathF.Sin(n * 2.1f), .0055f + .0062f * (n / 2), .002f * MathF.Cos(n * 1.7f)), .046f - .011f * (n % 2), .038f - .010f * (n % 2), .0050f, n % 3 == 2 ? new(.55f, .46f, .30f) : new(.60f, .165f, .030f), .0016f); Bar(at + new Vector3(-.012f, .024f, -.050f), at + new Vector3(.010f, .024f, .050f), .0052f, new(.60f, .165f, .030f)); Loop(at + new Vector3(.030f, .026f, .040f), .011f, .018f, .0026f, new(.10f, .22f, .42f)); break;
            case 2: // The mushroom gatherer's basket.
            {
                MeatLarder.Turned(s, 60, [.. Enumerable.Range(0, 25).Select(n => { float t = n / 24f; return (n == 0 ? .0001f : .034f + .020f * t + .0011f * (n % 2), n == 0 ? 0 : .036f * t); }), (.0500f, .0350f), (.046f, .020f), (.0001f, .018f)], Own, (b, a, _) => { bool strand = ((int)(a * 60) / 2 + (int)(b * 27)) % 2 == 0; return new(strand ? new Vector3(.36f, .215f, .085f) : new(.20f, .110f, .042f), 1); }, null, at);
                int f = s.V.Count; s.Smooth(28, 10, (a, b) => { float t = a / 28f * MathF.PI, q = b * MathF.Tau / 10; var way = new Vector3(MathF.Cos(t), MathF.Sin(t), 0); return at + new Vector3(0, .034f, 0) + new Vector3(way.X * .053f, way.Y * .052f, 0) + way * (.0036f * MathF.Cos(q)) + new Vector3(0, 0, .0036f * MathF.Sin(q)); }, 8, Vector4.One, false); Tint(s, f, new(.30f, .175f, .070f));
                foreach (var (x, z, r) in new[] { (-.020f, .012f, .019f), (.018f, .018f, .017f), (.004f, -.020f, .021f), (-.026f, -.016f, .014f), (.030f, -.012f, .015f) }) { Bar(at + new Vector3(x, .016f, z), at + new Vector3(x, .036f, z), r * .33f, new(.60f, .52f, .40f)); Ball(at + new Vector3(x, .037f, z), new(r, r * .55f, r), new(.30f, .125f, .045f), 18.3f); } break;
            }
            case 3: // The keeper of the hut brings a lantern of tin.
                MeatLarder.Turned(s, 36, [(.0001f, 0), (.030f, 0), (.031f, .010f), (.022f, .014f), (.020f, .016f)], 18.2f, (_, _, _) => new(.42f, .105f, .040f, 1), null, at); MeatLarder.Turned(s, 32, [(.0190f, .015f), (.0245f, .028f), (.0235f, .044f), (.0165f, .056f)], 18.1f, (b, _, _) => new(Vector3.Lerp(new(.80f, .54f, .20f), new(.52f, .42f, .27f), b), 1), null, at); MeatLarder.Turned(s, 32, [(.0165f, .056f), (.026f, .058f), (.024f, .064f), (.012f, .072f), (.0001f, .073f)], 18.2f, (_, _, _) => new(.42f, .105f, .040f, 1), null, at);
                foreach (int side in new[] { -1, 1 }) Bar(at + new Vector3(side * .028f, .006f, 0), at + new Vector3(side * .024f, .062f, 0), .0022f, new(.30f, .080f, .030f), 18.2f, new(side * .007f, 0, 0)); Loop(at + new Vector3(0, .073f, 0), .016f, .003f, .0016f, new(.40f, .41f, .43f)); break;
            case 4: // The photographer's camera on its strap.
            {
                int f = s.V.Count; s.Stone(at + new Vector3(0, .021f, 0), new(.041f, .0200f, .0145f), 8, 9, 26); Paint(s, f, (p, _) => new(p.Y - at.Y > .031f ? new Vector3(.50f, .51f, .53f) : new(.030f, .027f, .025f), 1)); for (int n = f; n < s.V.Count; n++) s.V[n] = s.V[n] with { Uv = new(18.18f, 0) };
                Ball(at + new Vector3(0, .043f, 0), new(.014f, .0065f, .011f), new(.46f, .47f, .49f), 18.15f, 5); Bar(at + new Vector3(0, .0205f, .010f), at + new Vector3(0, .0205f, .038f), .0165f, new(.055f, .055f, .058f), 18.14f); Bar(at + new Vector3(0, .0205f, .034f), at + new Vector3(0, .0205f, .0392f), .0178f, new(.50f, .51f, .53f), 18.12f); Bar(at + new Vector3(0, .0205f, .0388f), at + new Vector3(0, .0205f, .0398f), .0125f, new(.050f, .085f, .150f), 18.10f); Ball(at + new Vector3(-.026f, .043f, 0), new(.006f, .0035f, .006f), new(.55f, .56f, .58f), 18.12f, 5);
                Loop(at + new Vector3(.004f, .0040f, .020f), .062f, .040f, .0034f, new(.30f, .125f, .040f)); break;
            }
            default: // The old man's cushion, and his stick leaning on the log.
            {
                int f = s.V.Count; s.Stone(at + new Vector3(0, .010f, 0), new(.056f, .012f, .050f), 14, 5, 66); Paint(s, f, (p, _) => { var q = p - at; bool line = MathF.Abs(MathF.IEEERemainder(q.X, .022f)) < .0032f || MathF.Abs(MathF.IEEERemainder(q.Z, .022f)) < .0032f; return new(line ? new Vector3(.46f, .40f, .30f) : new(.115f, .060f, .155f), 1); }); for (int n = f; n < s.V.Count; n++) s.V[n] = s.V[n] with { Uv = new(Own, 0) };
                Bar(at + new Vector3(-.100f, -.050f, .060f), at + new Vector3(.052f, .060f, -.020f), .0050f, new(.24f, .115f, .045f), 18.25f); int h = s.V.Count; s.Smooth(20, 10, (a, b) => { float t = a / 20f * MathF.PI, q = b * MathF.Tau / 10; var way = new Vector3(MathF.Cos(t) * .8f, MathF.Sin(t), -.3f * MathF.Cos(t)); return at + new Vector3(.064f, .062f, -.026f) + way * .015f + Vector3.Normalize(way) * (.0050f * MathF.Cos(q)) + new Vector3(0, 0, .0050f * MathF.Sin(q)); }, 8, Vector4.One, false); Tint(s, h, new(.24f, .115f, .045f), 18.25f); break;
            }
        }
    }
}
