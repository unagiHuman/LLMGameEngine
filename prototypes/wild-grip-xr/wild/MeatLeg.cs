using System.Globalization;
using System.Text;

namespace MeatVolumePrototype;

/// <summary>
/// The hind leg of a small deer, lying on its inner side: six muscles that touch each other along seams, around one run of bones.
/// The hip is at +x, the hock at -x, the shin (front) at -z. Made after photographs of a venison hindquarter taken apart along its seams.
/// Each muscle is a stretched ball or a cone; a place belongs to the muscle whose skin it lies deepest under.
/// </summary>
public static class MeatLeg
{
    public static readonly P3 Size = new(.396, .124, .216);
    /// <summary>Colours carry the place in the uncut shape; a leg needs a wider scale than the lump.</summary>
    public const float Scale = .48f;
    public const byte Bone = 9; public const int Muscles = 6;
    public static readonly string[] Names = ["", "シンタマ", "外モモ", "内モモ", "シキンボ", "ランプ", "スネ"];

    private readonly record struct Ball(P3 Middle, P3 Half, double Yaw);
    // Knuckle, bottom round, top round, eye of round, rump. Yaw turns the thin end towards the knee.
    private static readonly Ball[] balls =
    [
        new(new(.036, .005, -.045), new(.124, .046, .045), -.24), new(new(.034, .021, .021), new(.138, .034, .052), .12), new(new(.046, -.022, .022), new(.128, .033, .056), .12),
        new(new(.040, .000, .069), new(.122, .027, .024), .20), new(new(.136, .004, -.006), new(.052, .044, .064), 0)
    ];
    private readonly record struct Rod(P3 A, P3 B, double Ra, double Rb);
    private static readonly Rod shank = new(new(-.066, .013, .017), new(-.158, .007, .006), .032, .0120), core = new(new(.130, 0, .006), new(-.052, .002, .002), .036, .030);
    // Thigh bone, its head, the two halves of the knee, shin bone, hock.
    private static readonly Rod[] bones =
    [
        new(new(.158, -.002, -.010), new(-.060, 0, -.012), .0125, .0125), new(new(.166, -.003, .002), new(.160, -.003, -.004), .0170, .0150), new(new(-.064, 0, -.016), new(-.068, 0, .002), .0195, .0180),
        new(new(-.084, 0, -.006), new(-.110, 0, -.003), .0165, .0100), new(new(-.110, 0, -.003), new(-.176, 0, 0), .0100, .0092), new(new(-.176, 0, -.003), new(-.180, 0, .004), .0125, .0115)
    ];

    private static double To(in Ball b, P3 p)
    {
        double c = Math.Cos(b.Yaw), s = Math.Sin(b.Yaw), dx = p.X - b.Middle.X, y = p.Y - b.Middle.Y, dz = p.Z - b.Middle.Z, x = c * dx + s * dz, z = c * dz - s * dx;
        double k0 = new P3(x / b.Half.X, y / b.Half.Y, z / b.Half.Z).Length, k1 = new P3(x / (b.Half.X * b.Half.X), y / (b.Half.Y * b.Half.Y), z / (b.Half.Z * b.Half.Z)).Length; return k0 * (k0 - 1) / Math.Max(k1, 1e-6);
    }
    private static double To(in Rod r, P3 p) { var way = r.B - r.A; double t = Math.Clamp(P3.Dot(p - r.A, way) / P3.Dot(way, way), 0, 1); return (p - r.A - way * t).Length - (r.Ra + (r.Rb - r.Ra) * t); }
    private static double Join(double a, double b, double k) { double h = Math.Max(k - Math.Abs(a - b), 0) / k; return Math.Min(a, b) - h * h * k / 4; }

    /// <summary>Signed distance, roughly, to one muscle, 1 to 6.</summary>
    public static double Muscle(int n, P3 p) => n == 6 ? To(shank, p) : To(balls[n - 1], p);
    public static double ToBone(P3 p) { if (MeatFlank.On) return MeatFlank.ToBone(p); double d = 1; foreach (var r in bones) d = Join(d, To(r, p), .010); return d; }
    /// <summary>The muscles alone, with shallow furrows where two meet, sawn off at the hip.</summary>
    private static double ToMeat(P3 p)
    {
        double d = To(core, p); for (int n = 1; n <= Muscles; n++) d = Join(d, Muscle(n, p), .015);
        d += .0012 * Math.Sin(p.X * 41 + 1.3) * Math.Cos(p.Z * 47 - .4) + .0008 * Math.Sin(p.X * 73 - p.Y * 65 + p.Z * 51);
        return -Join(-d, .163 - .10 * p.Z - p.X, .010);
    }
    /// <summary>The whole leg; the ends of the bones look out of the meat.</summary>
    public static double Outer(P3 p) => MeatFlank.On ? MeatFlank.Outer(p) : Math.Min(ToMeat(p), ToBone(p));

    public static byte Kind(P3 p)
    {
        if (MeatFlank.On) return MeatFlank.Kind(p); if (ToBone(p) < 0) return Bone; int best = 1; double near = double.MaxValue; for (int n = 1; n <= Muscles; n++) if (Muscle(n, p) is var d && d < near) { near = d; best = n; } return (byte)best;
    }
    /// <summary>Changes its sign where one kind meets the other; negative in the first.</summary>
    public static double Between(int a, int b, P3 p) => a == Bone ? ToBone(p) : b == Bone ? -ToBone(p) : MeatFlank.On ? a == MeatFlank.Gap ? MeatFlank.ToGap(p) : -MeatFlank.ToGap(p) : Muscle(a, p) - Muscle(b, p);
    public static P3 Slope(Func<P3, double> f, P3 p) { const double e = 2e-4; return new P3(f(p + new P3(e, 0, 0)) - f(p - new P3(e, 0, 0)), f(p + new P3(0, e, 0)) - f(p - new P3(0, e, 0)), f(p + new P3(0, 0, e)) - f(p - new P3(0, 0, e))).Unit(); }

    // ---- the leg after the butcher: four pieces, each off the bone and apart from the others, still at the place it had in the leg ----
    private const double Clear = .0030;
    /// <summary>The muscle and, for a slice, between which two places along the leg it was sawn off.</summary>
    private static readonly (int Muscle, double From, double To)[] portions = [(4, -1, 1), (2, .012, .040), (1, .018, .044), (3, .050, .098)];
    /// <summary>The lowest point of the whole leg: the rock lies there, also below the pieces.</summary>
    public const float Low = -.0553f;
    public static double Portions(P3 p)
    {
        double best = 1; Span<double> d = stackalloc double[Muscles + 1]; for (int n = 1; n <= Muscles; n++) d[n] = Muscle(n, p); double bone = ToBone(p), rough = .0010 * Math.Sin(p.X * 41 + 1.3) * Math.Cos(p.Z * 47 - .4) + .0006 * Math.Sin(p.X * 73 - p.Y * 65 + p.Z * 51);
        foreach (var (m, from, to) in portions) { double next = 1; for (int n = 1; n <= Muscles; n++) if (n != m) next = Math.Min(next, d[n]); best = Math.Min(best, Math.Max(-Join(Math.Min(-d[m] - rough, bone - Clear), (next - d[m]) / 2 - Clear, .006), Math.Max(from - p.X, p.X - to))); } return best;
    }
    public static byte Portion(P3 p) { int best = 1; double near = double.MaxValue; foreach (var (m, from, to) in portions) { double d = Math.Max(Muscle(m, p), Math.Max(from - p.X, p.X - to)); if (d < near) (near, best) = (d, m); } return (byte)best; }
    public static bool Sawn(P3 p) { foreach (var (m, from, to) in portions) if (Muscle(m, p) < 0 && (Math.Abs(p.X - from) < 2e-5 || Math.Abs(p.X - to) < 2e-5)) return true; return false; }

    /// <summary>The same muscles for the picture: which one a place belongs to, and how far the nearest seam is.</summary>
    public static string Glsl()
    {
        var t = new StringBuilder(); string F(double v) => v.ToString("0.0#####", CultureInfo.InvariantCulture); string V(P3 p) => $"vec3({F(p.X)}, {F(p.Y)}, {F(p.Z)})";
        t.Append("float ball(vec3 p, vec3 m, vec3 h, float c, float s) { vec3 d = p - m; d = vec3(c * d.x + s * d.z, d.y, c * d.z - s * d.x); float k = length(d / h); return k * (k - 1.0) / max(length(d / (h * h)), 1e-6); }\n");
        t.Append("vec2 muscle(vec3 p) {\n float near = 1.0, next = 1.0, id = 0.0, d;\n");
        for (int n = 1; n <= Muscles; n++)
        {
            if (n < 6) { var b = balls[n - 1]; t.Append($" d = ball(p, {V(b.Middle)}, {V(b.Half)}, {F(Math.Cos(b.Yaw))}, {F(Math.Sin(b.Yaw))});\n"); }
            else { var way = shank.B - shank.A; t.Append($" {{ vec3 a = p - {V(shank.A)}, w = {V(way)}; float u = clamp(dot(a, w) / {F(P3.Dot(way, way))}, 0.0, 1.0); d = length(a - w * u) - mix({F(shank.Ra)}, {F(shank.Rb)}, u); }}\n"); }
            t.Append($" if (d < near) {{ next = near; near = d; id = {n}.0; }} else if (d < next) next = d;\n");
        }
        return t.Append(" return vec2(id, next - near);\n}\n").ToString();
    }
}
