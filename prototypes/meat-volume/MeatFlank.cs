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
    internal static (MeatVolume, MeatSurface) Make(double h) { var v = new MeatVolume(Size, h, Outer, Kind, middle: Centre(h), within: Within, mirrored: Both) { DrawnHunt = Socket }; if (Both) v.Seam(1, Core); var s = new MeatSurface(v); s.Update(); return (v, s); }
    private static P3 Centre(double h) => new(Math.Round((Front + Tail) / 2 / h) * h, 0, 0);
#if WEB
    internal static MeatVolume Lattice(double h) => new(Size, h, Centre(h));
#endif
    /// <summary>How long the part is that can be cut, metres.</summary>
    public static double Long = .40;
    /// <summary>The part goes on over the hip into the hind leg: trunk and thigh are one flesh, without any border between them.</summary>
    public static bool Hip;
    internal static bool Socket;
    /// <summary>The real meat goes on over the shoulder and the neck to the muzzle.</summary>
    internal static bool Head;
    /// <summary>Where the real meat begins and ends along the back: towards the head and towards the hocks.</summary>
    internal static double Front => Head ? -.772 : -Long / 2; internal static double Tail => Long / 2;
    /// <summary>How far a place lies inside the two ends; below 0 beyond them.</summary>
    internal static double Within(double x) => Math.Min(x - Front, Tail - x);
    /// <summary>Both sides of the deer are real: the far one is the near one seen in a mirror, y counted from the middle plane. All shapes below are given for one side and hold for both.</summary>
    internal static bool Both;
    /// <summary>The side at which one works, 1 or -1: which leg is meant, and where a place given by its turn lies.</summary>
    internal static int Near = 1;
    internal static int SideOf(P3 p) => Both && p.Y < Core ? -1 : 1;
    private static P3 Fold(P3 p) => Both && p.Y < Core ? new(p.X, 2 * Core - p.Y, p.Z) : p;
    private static P3 Turned(P3 p, int side) => side > 0 ? p : new(p.X, 2 * Core - p.Y, p.Z);

    // One joint surface, shared by the cup and the head.
    internal const double CupRadius = .015;
    internal static double Cup(P3 p)
    {
        p = Fold(p); var d = p - Joint1;
        double r2 = (d.X * d.X + d.Z * d.Z) / (CupRadius * CupRadius);
        double hollow = .010 * (Math.Sqrt(Math.Max(.16, 1 - .84 * r2)) - .4) / .6;
        return d.Y + hollow;
    }
    private static double JointBone(P3 p) => (Fold(p) - Joint1 + new P3(0, .004, 0)).Length - .0178;
    internal static double HipSplit(P3 p)
    {
        p = Fold(p); var d = p - Joint1;
        double r = Math.Sqrt(d.X * d.X + d.Z * d.Z);
        if (r < .015) return Cup(p);
        double leg = LegMargin(p);
        if (r >= .021) return leg;
        double t = (r - .015) / .006;
        return Cup(p) + (leg - Cup(p)) * t * t * (3 - 2 * t);
    }
    public static P3 Size => new(Tail - Front + .008, Both ? .244 : Hip ? .124 : .092, .246);
    /// <summary>The middle of the trunk lies this far below the middle of the lattice.</summary>
    internal static double Core => Both ? 0 : Hip ? -.055 : -.040;
    private const double Shell = .0060;

    /// <summary>Half the height and half the width of the trunk at a place along it.</summary>
    internal static (double Out, double Round, double Off) Half(double x) { var (n, t) = Row(x); var (a, b) = (trunk.Value[n], trunk.Value[n + 1]); return (a.Out + (b.Out - a.Out) * t, a.Round + (b.Round - a.Round) * t, a.Off + (b.Off - a.Off) * t); }
    private static readonly Lazy<(double Out, double Round, double Off)[]> trunk = new(MeatKitchen.TrunkAlong);
    /// <summary>The hind leg at the same places: half its thickness and half its width, and where its middle lies. No thickness where there is no leg.</summary>
    private static readonly Lazy<(double Out, double Round, double Y, double Z)[]> thigh = new(MeatKitchen.ThighAlong);
    private static (double Out, double Round, double Y, double Z) Leg(double x) { var (n, t) = Row(x); return Mixed(thigh.Value, n, t); }
    private static (int, double) Row(double x) { double t = Math.Clamp((x - MeatKitchen.RowsFrom) / .005, 0, MeatKitchen.Rows - 1); int n = Math.Min(MeatKitchen.Rows - 2, (int)t); return (n, t - n); }
    private static (double Out, double Round, double Y, double Z) Mixed((double Out, double Round, double Y, double Z)[] rows, int n, double t) { var (a, b) = (rows[n], rows[n + 1]); if (a.Out == 0 || b.Out == 0) return default; return (a.Out + (b.Out - a.Out) * t, a.Round + (b.Round - a.Round) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t); }
    /// <summary>How far outside the leg, below 0 inside.</summary>
    internal static double ToLeg(P3 p)
    {
        if (!Hip) return 1; p = Fold(p); return Off(p, Leg(p.X));
    }
    private static readonly Lazy<(double Out, double Round, double Y, double Z)[]> shoulder = new(MeatKitchen.ShoulderAlong);
    /// <summary>The same for the foreleg, which ends just above its elbow.</summary>
    internal static double ToShoulder(P3 p) { if (!Head || p.X > -.19 || p.X < -.44) return 1; p = Fold(p); var (n, t) = Row(p.X); return Off(p, Mixed(shoulder.Value, n, t)); }
    private static double Off(P3 p, (double Out, double Round, double Y, double Z) l)
    {
        if (l.Out == 0) return 1; double y = (p.Y - Core - l.Y) / l.Out, z = (p.Z - l.Z) / l.Round, r = Math.Sqrt(y * y + z * z); if (r < 1e-6) return -Math.Min(l.Out, l.Round);
        double slope = Math.Sqrt(y * y / (l.Out * l.Out) + z * z / (l.Round * l.Round)) / r; return (r - 1) / Math.Max(slope, 1e-6);
    }
    internal static double ToTrunk(P3 p) => At(p).Off;
    private static double Join(double a, double b, double k) { double h = Math.Max(k - Math.Abs(a - b), 0) / k; return Math.Min(a, b) - h * h * k / 4; }
    /// <summary>Trunk and leg together, as they were before any cut.</summary>
    private static double Whole(P3 p) => Whole(p, At(p).Off);
    private static double Whole(P3 p, double off) { if (!Hip) return off; double all = Join(off, ToLeg(p), .014); return Head ? Join(all, ToShoulder(p), .014) : all; }
    /// <summary>Bone that goes with the leg: thigh and shin, but not the pin of the pelvis on which the thigh bone turns.</summary>
    internal static bool LegBone(P3 p)
    {
        if (!Hip) return false;
        return (Socket ? HipSplit(p) : LegMargin(p)) > 0;
    }
    private static double LegMargin(P3 p)
    {
        var q = Fold(p) - new P3(0, Core, 0); double own = 1, pin = 1; for (int n = 0; n < rods.Length; n++) { var (a, b, ra, rb) = rods[n]; var way = b - a; double t = Math.Clamp(P3.Dot(q - a, way) / P3.Dot(way, way), 0, 1), d = (q - a - way * t).Length - (ra + (rb - ra) * t); if (n == 0) pin = d; else own = Math.Min(own, d); }
        return Math.Min(.003 - own, pin + (p.X - Joint1.X) * .5 - own);
    }
    /// <summary>For the look of a cut: how far a place in the uncut side lies from the axis of thigh and shin, in shares of their thickness. Below 1 it is bone.</summary>
    internal static string Glsl()
    {
        if (!Hip) return "float legBone(vec3 p) { return 9.0; }\n";
        static string F(double v) => v.ToString("0.0#####", System.Globalization.CultureInfo.InvariantCulture);
        var body = string.Concat(rods.Skip(1).Select(r => { var w = r.B - r.A; return $"  a = p - vec3({F(r.A.X)}, {F(r.A.Y + Core)}, {F(r.A.Z)}); w = vec3({F(w.X)}, {F(w.Y)}, {F(w.Z)}); t = clamp(dot(a, w) / dot(w, w), 0.0, 1.0); d = min(d, length(a - w * t) / mix({F(r.Item3)}, {F(r.Item4)}, t));\n"; }));
        return "float legBone(vec3 p) {\n  vec3 a; vec3 w; float t; float d = 9.0;\n" + (Both ? $"  p.y = abs(p.y - ({F(Core)})) + ({F(Core)});\n" : "") + body + "  return d;\n}\n";
    }
    internal static P3[] LegMarks => MarksOf(Near);
    internal static P3[] MarksOf(int side) => [ThighOf(side), Turned((rods[2].A + rods[2].B) * .5 + new P3(0, Core, 0), side), Turned(rods[3].A * .75 + rods[3].B * .25 + new P3(0, Core, 0), side)];
    private static P3 Joint1 => rods[0].B + new P3(0, Core, 0); internal static P3 JointAt => JointOf(Near); internal static P3 JointOf(int side) => Turned(Joint1, side);
    internal static P3 ThighAt => ThighOf(Near); internal static P3 ThighOf(int side) => Turned((rods[1].A + rods[1].B) * .5 + new P3(0, Core, 0), side);
    /// <summary>Flesh that clearly belongs to the trunk: a leg that still holds on to it does not come off.</summary>
    internal static bool Trunk(P3 p) => p.X < -.03;
    /// <summary>The thigh is thicker than a piece: so far below the place that was pressed a knife which went round it also goes below it.</summary>
    internal const float Slab = .034f; internal static float Depth(P3 p) => -(float)Whole(p);
    /// <summary>The middle from which one looks round the body at a place along it: that of the trunk, and further up that of the leg.</summary>
    internal static (double Y, double Z) Middle(double x) { double off = Half(x).Off; if (!Hip) return (Core, off); double s = Legged(x); var l = Leg(x); return (Core + l.Y * s, off + (l.Z - off) * s); }
    /// <summary>0 where there is only the trunk, 1 where the leg stands alone.</summary>
    internal static double Legged(double x) { if (!Hip) return 0; double s = Math.Clamp((x - .100) / .130, 0, 1); return s * s * (3 - 2 * s); }
    // The thigh bone from its joint at the pelvis to the knee, and the shin bone.
    private static readonly (P3 A, P3 B, double Ra, double Rb)[] rods = MeatKitchen.LegBones(), blade = MeatKitchen.ShoulderBones();
    // Shoulder blade and upper arm. They stay on the deer: the foreleg hangs from them.
    private static double ShoulderBone(P3 p) { if (p.X > -.19 || p.X < -.44) return 1; double d = 1; var q = Fold(p) - new P3(0, Core, 0); foreach (var (a, b, ra, rb) in blade) { var way = b - a; double t = Math.Clamp(P3.Dot(q - a, way) / P3.Dot(way, way), 0, 1); d = Join(d, (q - a - way * t).Length - (ra + (rb - ra) * t), .008); } return d; }
    private static double Rods(P3 p) { double d = 1; if (!Hip) return d; var q = Fold(p) - new P3(0, Core, 0); foreach (var (a, b, ra, rb) in rods) { var way = b - a; double t = Math.Clamp(P3.Dot(q - a, way) / P3.Dot(way, way), 0, 1); d = Join(d, (q - a - way * t).Length - (ra + (rb - ra) * t), .008); } return d; }
    /// <summary>How thick the flesh lies on the bone. Thick beside the spine and at the rump, thin over the ribs.</summary>
    internal static double Thick(double x, double turn)
    {
        if (Hip) x += MeatKitchen.HipHigher; double back = Math.Exp(-Math.Pow((turn + 1.02) / .40, 2)), rump = 1 / (1 + Math.Exp(-(x - .125) / .020)), belly = Math.Exp(-Math.Pow((turn - 1.25) / .45, 2));
        double flesh = .0125 + .0205 * back + .0190 * rump * Math.Exp(-Math.Pow(turn / 1.1, 2)) - .0025 * belly;
        if (Head && !(x > -.19)) { x -= Hip ? MeatKitchen.HipHigher : 0; double neck = Soft((-.300 - x) / .110); if (neck > 0) { var (a, b, _) = Half(x); double round = .60 * Math.Min(a, b), skull = Soft((-.548 - x) / .070), cheek = .0050 * Math.Exp(-Math.Pow((turn - .35) / .75, 2)) * Soft((x + .735) / .05); flesh += (round + (.0072 + cheek - round) * skull - flesh) * neck; } }
        return flesh;
    }
    private static double Soft(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    /// <summary>0 where the ribs stand round a hollow; from 1 on, in neck and head, what lies below the flesh is all bone.</summary>
    private static double Filled(double x) => Head ? Math.Max(0, (-.292 - x) / .050) : 0;
    // The bones of the face: brow, orbit, cheek bone, the pit before the eye, the hollow behind the mouth, the corner of the jaw. The page draws the same: web/deer.ts.
    private static readonly (double High, double Along, double Long, double Turn, double Wide)[] face = [(.0045, .205, .022, -1.0, .28), (-.0035, .19, .02, -.5, .28), (.0035, .175, .045, -.05, .25), (-.0025, .15, .022, -.35, .3), (-.002, .12, .025, .1, .4), (.004, .265, .03, .7, .35)];
    private static double Face(double x, double turn)
    {
        if (!Head || x > -.50) return 0; double along = (x + .722 + MeatKitchen.HipHigher) / .84, sum = 0;
        foreach (var (high, at, wide, round, broad) in face) { double a = (along - at) / wide, b = (turn - round) / broad; a = a * a + b * b; if (a < 12) sum += high * Math.Exp(-a); }
        return sum;
    }
    private static (double Off, double Turn) At(P3 p)
    {
        p = Fold(p); var (a, b, c) = Half(p.X); double y = (p.Y - Core) / a, z = (p.Z - c) / b, r = Math.Sqrt(y * y + z * z); if (r < 1e-6) return (-a, 0);
        double slope = Math.Sqrt(y * y / (a * a) + z * z / (b * b)) / r; double turn = Math.Atan2(z, y); return ((r - 1) / Math.Max(slope, 1e-6) - Face(p.X, turn), turn);
    }
    private static double Edge(P3 p) => Both ? -Within(p.X) : Math.Max(-Within(p.X), Core + .006 - p.Y);
    /// <summary>The same once the leg is off: its own bones alone, or what is left of the trunk.</summary>
    internal static double ToSide(P3 p, bool leg) { double all = ToBone(p); if (all > .004) return all; return LegBone(p) == leg ? all : Math.Max(all, .004); }
    /// <summary>The same for a lump of bone that is made of some regions only: -1 the leg, 0 spine and cage, else ribs.</summary>
    internal static double ToSome(P3 p, HashSet<int> of) { double all = ToBone(p); if (all > .004) return all; return of.Contains(LegBone(p) ? LegOf(p) : Region(p, false)) ? all : Math.Max(all, .004); }
    // ---- ribs, each a bone of its own: between the joints at the spine and the gristle at the belly there is flesh from one to the next ----
    /// <summary>The ribs come off with the meat on them.</summary>
    public static bool Racks = true; internal const byte Gap = 2; internal const double RibLow = -.75, RibHigh = .75; private const double RibTail = -.030, RibFront = -.271, Pitch = .024, Slant = .012, RibThick = .0080, RibHalf = .0062;
    /// <summary>How far inside the part where the ribs are single bones; below 0 outside.</summary>
    private static double Window(double x, double turn) => Hip && Racks ? Math.Min(Math.Min((turn - RibLow) * .095, (RibHigh - turn) * .095), Head ? Math.Min(RibTail - x, x - RibFront) : RibTail - x) : -1;
    internal static double Joint(P3 p) => Window(p.X, At(p).Turn);
    private static double Hollow(double window) => Shell - .002 + .0010 * Math.Clamp(window / .010, 0, 1);
    private static double Crown(P3 p, double off, double turn) => off + Thick(p.X, turn) - .0016;
    /// <summary>The number by which the bone of a leg goes among the ribs: -1 on the near side, -2 on the far one.</summary>
    internal static int LegOf(P3 p) => SideOf(p) > 0 ? -1 : -2;
    // The ribs of the far side are counted on after those of the near one.
    private const int Far = 14; private static (int Rib, int Side) Which(int rib) => Both && rib > 100 ? (rib - Far, -1) : (rib, 1);
    /// <summary>To which rib a place in bone belongs, 0 for the spine and all else that stays; for the flesh between ribs the lower one of the two.</summary>
    internal static int Region(P3 p, bool gap) { var (_, turn) = At(p); if (Window(p.X, turn) <= 0) return 0; double k = (p.X + Slant * turn) / Pitch; return 100 + (SideOf(p) < 0 ? Far : 0) + (int)(gap ? Math.Floor(k) : Math.Round(k)); }
    /// <summary>Ribs that lie whole in the part which can be cut.</summary>
    internal static bool Entire(int rib) { if (rib < 50 || !Racks || !Hip) return false; rib = Which(rib).Rib; double x = (rib - 100) * Pitch; return x - .012 > -Long / 2 + .010 && x + .012 < RibTail - .006; }
    /// <summary>How far round the body or the leg a place lies: the back is negative, the belly positive.</summary>
    internal static float Around(Vector3 p) { var (y, z) = Middle(p.X); return MathF.Atan2(p.Z - (float)z, (Both ? MathF.Abs(p.Y - (float)Core) + (float)Core : p.Y) - (float)y); }
    internal static double TurnOf(P3 p) => At(p).Turn;
    /// <summary>The two ends of a rib in the uncut shape.</summary>
    internal static (Vector3 A, Vector3 B) RibLine(int rib) { int side; (rib, side) = Which(rib); Vector3 On(double turn) { double x = (rib - 100) * Pitch - Slant * turn; var (a, b, off) = Half(x); double c = Math.Cos(turn), s = Math.Sin(turn), r = 1 / Math.Sqrt(c * c / (a * a) + s * s / (b * b)) - Thick(x, turn) - RibThick / 2; return new((float)x, (float)(Core + side * r * c), (float)(off + r * s)); } return (On(RibLow), On(RibHigh)); }
    private static double Bar(P3 p, double off, double turn, double window)
    {
        const double round = .0030; double k = (p.X + Slant * turn) / Pitch, u = Math.Abs(k - Math.Round(k)) * Pitch - RibHalf + round, v = Math.Abs(Crown(p, off, turn) + RibThick / 2) - RibThick / 2 + round;
        double d = Math.Sqrt(Math.Max(u, 0) * Math.Max(u, 0) + Math.Max(v, 0) * Math.Max(v, 0)) + Math.Min(Math.Max(u, v), 0) - round; return Math.Max(d, -window - .004);
    }
    /// <summary>Changes its sign where the meat ends and the flesh between the ribs begins; negative there.</summary>
    internal static double ToGap(P3 p) { var (off, turn) = At(p); return ToGap(p, off, turn); }
    private static double ToGap(P3 p, double off, double turn) { return Math.Max(Crown(p, off, turn) + .0015, -Window(p.X, turn)); }
    /// <summary>The cage below the flesh: a shell with a rib every 24 mm.</summary>
    public static double ToBone(P3 p) { var (off, turn) = At(p); return ToBone(p, off, turn); }
    private static double ToBone(P3 p, double off, double turn) { double ridge = .0016 * Math.Cos(Math.Tau * (p.X + .012 * turn) / .024) * Math.Clamp((.10 - p.X - (Hip ? MeatKitchen.HipHigher : 0)) / .03, 0, 1), top = off + Thick(p.X, turn) - ridge, cage = Math.Max(top, -Shell - top - .12 * Filled(p.X)); if (Head) cage = Math.Min(cage, ShoulderBone(p)); if (Window(p.X, turn) is var w && w > -.02) cage = Math.Min(Bar(p, off, turn, w), Math.Max(cage, w)); if (Socket) cage = Math.Min(cage, JointBone(p));
        return Math.Max(Hip ? Math.Min(cage, Rods(p)) : cage, Edge(p)); }
    /// <summary>Whether <see cref="Outer"/> is below 0, which most places tell long before all of it is worked out: asked of every grain round the deer.</summary>
    internal static bool Within(P3 p)
    {
        if (!Hip) return Outer(p) < 0;
        if (!(Edge(p) < 0)) return false;
        var q = Fold(p); var (a, b, c) = Half(q.X); double y = (q.Y - Core) / a, z = (q.Z - c) / b, r = Math.Sqrt(y * y + z * z), off = -a, turn = 0;
        if (!(r < 1e-6)) { double slope = Math.Sqrt(y * y / (a * a) + z * z / (b * b)) / r; off = (r - 1) / Math.Max(slope, 1e-6); }
        if (!(r < 1e-6) && Head && p.X < -.50) { turn = Math.Atan2(z, y); off -= Face(p.X, turn); }
        if (!(Whole(p, off) + .0015 < 0)) return false;
        if (!(r < 1e-6)) turn = Math.Atan2(z, y);
        double w = Window(p.X, turn);
        return -(off + Thick(p.X, turn) + Hollow(w)) - .12 * Filled(p.X) < 0 || Head && ShoulderBone(p) - .002 < 0 || w > 0 && Bar(p, off, turn, w) < 0 || Socket && JointBone(p) - .002 < 0;
    }
    public static double Outer(P3 p)
    {
        var (off, turn) = At(p); if (Hip) { double w = Window(p.X, turn), hollow = -(off + Thick(p.X, turn) + Hollow(w)) - .12 * Filled(p.X); if (Head) hollow = Math.Min(hollow, ShoulderBone(p) - .002); if (w > 0) hollow = Math.Min(hollow, Bar(p, off, turn, w)); /* inside the cage the ribs stand out of the flesh between them */ if (Socket) hollow = Math.Min(hollow, JointBone(p) - .002);
            return Math.Max(Math.Max(Whole(p, off) + .0015, hollow), Edge(p)); }
        return Math.Max(Math.Max(off + .0015, -(off + Thick(p.X, turn) + Shell - .002)), Edge(p));
    }
    /// <summary>The inside of the cage, which nobody ever sees.</summary>
    internal static bool Inner(Vector3 q) { var p = P3.From(q); if (Head && p.X < -.340) return false; var (off, turn) = At(p); return off + Thick(p.X, turn) < (Hip && Racks ? .0015 - Hollow(Window(p.X, turn)) : -Shell + .0035); }
    /// <summary>The way from a place straight towards the bone.</summary>
    internal static Vector3 Inward(Vector3 q) { var p = P3.From(q); if (Hip) { var g = MeatLeg.Slope(Whole, p); return Vector3.Normalize(new Vector3(-(float)g.X * .5f, -(float)g.Y, -(float)g.Z)); } var (a, b, c) = Half(p.X); return Vector3.Normalize(new Vector3(0, -(float)((p.Y - Core) / (a * a)), -(float)((p.Z - c) / (b * b)))); }
    /// <summary>Where a line of sight, given in the uncut shape, meets the whole body as it was before any cut.</summary>
    internal static float? Meets(Vector3 eye, Vector3 way)
    {
        double Off(float t) => Whole(P3.From(eye + way * t)); float from = Math.Max(0, Vector3.Dot(-eye, way) - (Head ? .85f : .30f)), last = from; double before = Off(from); if (before < 0) return null;
        for (int n = 1; n <= (Head ? 150 : 60); n++) { float t = from + n * .01f; double now = Off(t); if (now < 0) { float a = last, b = t; for (int k = 0; k < 14; k++) { float m = (a + b) / 2; if (Off(m) < 0) b = m; else a = m; } var p = eye + way * b; return Within(p.X) > 0 && (Both || p.Y > Core + .006) ? b : null; } (last, before) = (t, now); }
        return null;
    }
    public static byte Kind(P3 p) { var (off, turn) = At(p); return ToBone(p, off, turn) < 0 ? MeatLeg.Bone : Hip && Racks && ToGap(p, off, turn) < 0 ? Gap : (byte)1; }
    /// <summary>Here the flesh goes on into the rest of the deer, so nothing comes loose by itself. Along the spine and the belly it simply ends.</summary>
    internal static bool Goes(P3 p) => (Head ? p.X : Math.Abs(p.X)) - Long / 2 > -.0045;
    /// <summary>A place on the outside, by how far along the back and how far round.</summary>
    internal static Vector3 Place(double x, double turn, double deep = 0)
    {
        if (Hip)
        {
            var (my, mz) = Middle(x); double cy = Math.Cos(turn), sz = Math.Sin(turn), far = .14; while (far > .004 && Whole(new(x, my + cy * far, mz + sz * far)) > 0) far -= .002; double near = far + .002; for (int n = 0; n < 14; n++) { double m = (far + near) / 2; if (Whole(new(x, my + cy * m, mz + sz * m)) > 0) near = m; else far = m; }
            var on = Turned(new P3(x, my + cy * far, mz + sz * far), Both ? Near : 1).ToVector3(); return deep == 0 ? on : on + Inward(on) * (float)deep;
        }
        var (a, b, off) = Half(x); double c = Math.Cos(turn), s = Math.Sin(turn), r = 1 / Math.Sqrt(c * c / (a * a) + s * s / (b * b)); return new((float)x, (float)(Core + (r - deep) * c), (float)(off + (r - deep) * s));
    }
    /// <summary>The place as it is packed into a colour, which reaches 24 cm to either side: along a longer body it runs to and fro, so the grain of the flesh goes on without a border.</summary>
    internal static Vector3 Packed(Vector3 p) { if (!Hip) return p; const float low = -.10f, wide = .32f; float t = (p.X - low) / wide; t -= 2 * MathF.Floor(t / 2); return p with { X = low + wide * (t > 1 ? 2 - t : t) }; }
}
