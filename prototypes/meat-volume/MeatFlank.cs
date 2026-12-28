using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// The side of the deer that one sees, from behind the shoulder to the rump, as real meat: flesh of changing thickness over the cage of the ribs.
/// Uncut, x runs along the back towards the tail, y looks out of the body and z runs from the back (-) round to the belly (+). Its shape is that of the trunk, so nothing is bent when it is let into the deer.
/// There are no lines in it at which it would come apart: where it parts is where a knife has been.
/// </summary>
public static class MeatFlank
{
    /// <summary>The meat of the running stage is this side of the deer, and not a leg.</summary>
    public static bool On;
    internal static (MeatVolume, MeatSurface) Make(double h) { var v = new MeatVolume(Size, h, Outer, Kind); var s = new MeatSurface(v); s.Update(); return (v, s); }
    /// <summary>How long the part is that can be cut, metres.</summary>
    public static double Long = .40;
    /// <summary>The part goes on over the hip into the hind leg: trunk and thigh are one flesh, without any border between them.</summary>
    public static bool Hip;
    public static P3 Size => new(Long + .008, Hip ? .124 : .092, .246);
    /// <summary>The middle of the trunk lies this far below the middle of the lattice.</summary>
    internal static double Core => Hip ? -.055 : -.040;
    private const double Shell = .0060;

    /// <summary>Half the height and half the width of the trunk at a place along it.</summary>
    internal static (double Out, double Round, double Off) Half(double x) { double t = Math.Clamp((x + .30) / .60, 0, 1) * 120; int n = Math.Min(119, (int)t); t -= n; var (a, b) = (trunk.Value[n], trunk.Value[n + 1]); return (a.Out + (b.Out - a.Out) * t, a.Round + (b.Round - a.Round) * t, a.Off + (b.Off - a.Off) * t); }
    private static readonly Lazy<(double Out, double Round, double Off)[]> trunk = new(MeatKitchen.TrunkAlong);
    /// <summary>The hind leg at the same places: half its thickness and half its width, and where its middle lies. No thickness where there is no leg.</summary>
    private static readonly Lazy<(double Out, double Round, double Y, double Z)[]> thigh = new(MeatKitchen.ThighAlong);
    private static (double Out, double Round, double Y, double Z) Leg(double x) { double t = Math.Clamp((x + .30) / .60, 0, 1) * 120; int n = Math.Min(119, (int)t); t -= n; var (a, b) = (thigh.Value[n], thigh.Value[n + 1]); if (a.Out == 0 || b.Out == 0) return default; return (a.Out + (b.Out - a.Out) * t, a.Round + (b.Round - a.Round) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t); }
    /// <summary>How far outside the leg, below 0 inside.</summary>
    internal static double ToLeg(P3 p)
    {
        if (!Hip) return 1; var l = Leg(p.X); if (l.Out == 0) return 1; double y = (p.Y - Core - l.Y) / l.Out, z = (p.Z - l.Z) / l.Round, r = Math.Sqrt(y * y + z * z); if (r < 1e-6) return -Math.Min(l.Out, l.Round);
        double slope = Math.Sqrt(y * y / (l.Out * l.Out) + z * z / (l.Round * l.Round)) / r; return (r - 1) / Math.Max(slope, 1e-6);
    }
    internal static double ToTrunk(P3 p) => At(p).Off;
    private static double Join(double a, double b, double k) { double h = Math.Max(k - Math.Abs(a - b), 0) / k; return Math.Min(a, b) - h * h * k / 4; }
    /// <summary>Trunk and leg together, as they were before any cut.</summary>
    private static double Whole(P3 p) => Hip ? Join(At(p).Off, ToLeg(p), .014) : At(p).Off;
    /// <summary>Bone that goes with the leg: thigh and shin, but not the pin of the pelvis on which the thigh bone turns.</summary>
    internal static bool LegBone(P3 p)
    {
        if (!Hip) return false; var q = p - new P3(0, Core, 0); double own = 1, pin = 1; for (int n = 0; n < rods.Length; n++) { var (a, b, ra, rb) = rods[n]; var way = b - a; double t = Math.Clamp(P3.Dot(q - a, way) / P3.Dot(way, way), 0, 1), d = (q - a - way * t).Length - (ra + (rb - ra) * t); if (n == 0) pin = d; else own = Math.Min(own, d); }
        return own < .003 && own < pin + (p.X - JointAt.X) * .5;
    }
    internal static P3[] LegMarks => [ThighAt, (rods[2].A + rods[2].B) * .5 + new P3(0, Core, 0), rods[3].A * .75 + rods[3].B * .25 + new P3(0, Core, 0)];
    internal static P3 JointAt => rods[0].B + new P3(0, Core, 0); internal static P3 ThighAt => (rods[1].A + rods[1].B) * .5 + new P3(0, Core, 0);
    /// <summary>Flesh that clearly belongs to the trunk: a leg that still holds on to it does not come off.</summary>
    internal static bool Trunk(P3 p) => p.X < -.03;
    /// <summary>The thigh is thicker than a piece: so far below the place that was pressed a knife which went round it also goes below it.</summary>
    internal const float Slab = .034f; internal static float Depth(P3 p) => -(float)Whole(p);
    /// <summary>The middle from which one looks round the body at a place along it: that of the trunk, and further up that of the leg.</summary>
    internal static (double Y, double Z) Middle(double x) { double off = Half(x).Off; if (!Hip) return (Core, off); double s = Legged(x); var l = Leg(x); return (Core + l.Y * s, off + (l.Z - off) * s); }
    /// <summary>0 where there is only the trunk, 1 where the leg stands alone.</summary>
    internal static double Legged(double x) { if (!Hip) return 0; double s = Math.Clamp((x - .100) / .130, 0, 1); return s * s * (3 - 2 * s); }
    // The thigh bone from its joint at the pelvis to the knee, and the shin bone.
    private static readonly (P3 A, P3 B, double Ra, double Rb)[] rods = MeatKitchen.LegBones();
    private static double Rods(P3 p) { double d = 1; if (!Hip) return d; var q = p - new P3(0, Core, 0); foreach (var (a, b, ra, rb) in rods) { var way = b - a; double t = Math.Clamp(P3.Dot(q - a, way) / P3.Dot(way, way), 0, 1); d = Join(d, (q - a - way * t).Length - (ra + (rb - ra) * t), .008); } return d; }
    /// <summary>How thick the flesh lies on the bone. Thick beside the spine and at the rump, thin over the ribs.</summary>
    internal static double Thick(double x, double turn)
    {
        if (Hip) x += MeatKitchen.HipHigher; double back = Math.Exp(-Math.Pow((turn + 1.02) / .40, 2)), rump = 1 / (1 + Math.Exp(-(x - .125) / .020)), belly = Math.Exp(-Math.Pow((turn - 1.25) / .45, 2));
        return .0125 + .0205 * back + .0190 * rump * Math.Exp(-Math.Pow(turn / 1.1, 2)) - .0025 * belly;
    }
    private static (double Off, double Turn) At(P3 p)
    {
        var (a, b, c) = Half(p.X); double y = (p.Y - Core) / a, z = (p.Z - c) / b, r = Math.Sqrt(y * y + z * z); if (r < 1e-6) return (-a, 0);
        double slope = Math.Sqrt(y * y / (a * a) + z * z / (b * b)) / r; return ((r - 1) / Math.Max(slope, 1e-6), Math.Atan2(z, y));
    }
    private static double Edge(P3 p) => Math.Max(Math.Abs(p.X) - Long / 2, Core + .006 - p.Y);
    /// <summary>The same once the leg is off: its own bones alone, or what is left of the trunk.</summary>
    internal static double ToSide(P3 p, bool leg) { double all = ToBone(p); if (all > .004) return all; return LegBone(p) == leg ? all : Math.Max(all, .004); }
    /// <summary>The cage below the flesh: a shell with a rib every 24 mm.</summary>
    public static double ToBone(P3 p) { var (off, turn) = At(p); double ridge = .0016 * Math.Cos(Math.Tau * (p.X + .012 * turn) / .024) * Math.Clamp((.10 - p.X - (Hip ? MeatKitchen.HipHigher : 0)) / .03, 0, 1), top = off + Thick(p.X, turn) - ridge, cage = Math.Max(top, -Shell - top); return Math.Max(Hip ? Math.Min(cage, Rods(p)) : cage, Edge(p)); }
    public static double Outer(P3 p)
    {
        var (off, turn) = At(p); if (Hip) { double hollow = -(off + Thick(p.X, turn) + Shell - .002); return Math.Max(Math.Max(Whole(p) + .0015, hollow), Edge(p)); }
        return Math.Max(Math.Max(off + .0015, -(off + Thick(p.X, turn) + Shell - .002)), Edge(p));
    }
    /// <summary>The inside of the cage, which nobody ever sees.</summary>
    internal static bool Inner(Vector3 q) { var p = P3.From(q); var (off, turn) = At(p); return off + Thick(p.X, turn) < -Shell + .0035; }
    /// <summary>The way from a place straight towards the bone.</summary>
    internal static Vector3 Inward(Vector3 q) { var p = P3.From(q); if (Hip) { var g = MeatLeg.Slope(Whole, p); return Vector3.Normalize(new Vector3(-(float)g.X * .5f, -(float)g.Y, -(float)g.Z)); } var (a, b, c) = Half(p.X); return Vector3.Normalize(new Vector3(0, -(float)((p.Y - Core) / (a * a)), -(float)((p.Z - c) / (b * b)))); }
    /// <summary>Where a line of sight, given in the uncut shape, meets the whole body as it was before any cut.</summary>
    internal static float? Meets(Vector3 eye, Vector3 way)
    {
        double Off(float t) => Whole(P3.From(eye + way * t)); float from = Math.Max(0, Vector3.Dot(-eye, way) - .30f), last = from; double before = Off(from); if (before < 0) return null;
        for (int n = 1; n <= 60; n++) { float t = from + n * .01f; double now = Off(t); if (now < 0) { float a = last, b = t; for (int k = 0; k < 14; k++) { float m = (a + b) / 2; if (Off(m) < 0) b = m; else a = m; } var p = eye + way * b; return Math.Abs(p.X) < Long / 2 && p.Y > Core + .006 ? b : null; } (last, before) = (t, now); }
        return null;
    }
    public static byte Kind(P3 p) => ToBone(p) < 0 ? MeatLeg.Bone : (byte)1;
    /// <summary>Here the flesh goes on into the rest of the deer, so nothing comes loose by itself. Along the spine and the belly it simply ends.</summary>
    internal static bool Goes(P3 p) => Math.Abs(p.X) - Long / 2 > -.0045;
    /// <summary>A place on the outside, by how far along the back and how far round.</summary>
    internal static Vector3 Place(double x, double turn, double deep = 0)
    {
        if (Hip)
        {
            var (my, mz) = Middle(x); double cy = Math.Cos(turn), sz = Math.Sin(turn), far = .14; while (far > .004 && Whole(new(x, my + cy * far, mz + sz * far)) > 0) far -= .002; double near = far + .002; for (int n = 0; n < 14; n++) { double m = (far + near) / 2; if (Whole(new(x, my + cy * m, mz + sz * m)) > 0) near = m; else far = m; }
            var on = new P3(x, my + cy * far, mz + sz * far).ToVector3(); return deep == 0 ? on : on + Inward(on) * (float)deep;
        }
        var (a, b, off) = Half(x); double c = Math.Cos(turn), s = Math.Sin(turn), r = 1 / Math.Sqrt(c * c / (a * a) + s * s / (b * b)); return new((float)x, (float)(Core + (r - deep) * c), (float)(off + (r - deep) * s));
    }
    /// <summary>The place as it is packed into a colour, which reaches 24 cm to either side: along a longer body it runs to and fro, so the grain of the flesh goes on without a border.</summary>
    internal static Vector3 Packed(Vector3 p) { if (!Hip) return p; const float low = -.10f, wide = .32f; float t = (p.X - low) / wide; t -= 2 * MathF.Floor(t / 2); return p with { X = low + wide * (t > 1 ? 2 - t : t) }; }
}
