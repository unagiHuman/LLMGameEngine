using System.Globalization;
using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// The rib loin of a small deer: four ribs with the round eye of the loin on them. Three of them fit beside the portions of the leg in the same uncut space, so no larger lattice is needed.
/// Uncut, x runs along the back, z from the back to the sawn ends of the ribs, and the side that wore the hide is up. Made after photographs of a venison rack.
/// Each rib lies in the middle of one column of cells and the column beside it is free: so the ribs move apart as soon as a knife has been between them.
/// </summary>
public static class MeatRib
{
    public const int Racks = 3, Count = 4; public const double Pitch = .024, Back = -.105, Tip = .032; public const byte Loin = 7;
    /// <summary>The middle of the first rib of each.</summary>
    private static readonly double[] first = [-.184, -.076, .116];
    private const double EyeZ = -.078, EyeY = .0225, EyeWide = .027, EyeHigh = .0225, Half = Pitch / 2;

    /// <summary>The height of the middle of the ribs.</summary>
    public static double Arc(double z) { double t = (z - Back) / (Tip - Back); return .030 * Math.Sin(Math.PI * (.12 + .80 * t)) - .018 * t * t - .028; }
    private static double Lean(double z) => 1 / Math.Sqrt(1 + Math.Pow((Arc(z + .001) - Arc(z - .001)) / .002, 2));
    private static double Join(double a, double b, double k) { double h = Math.Max(k - Math.Abs(a - b), 0) / k; return Math.Min(a, b) - h * h * k / 4; }
    private static double Oval(double a, double b, double ha, double hb) { double k0 = Math.Sqrt(a * a / (ha * ha) + b * b / (hb * hb)), k1 = Math.Sqrt(a * a / (ha * ha * ha * ha) + b * b / (hb * hb * hb * hb)); return k0 * (k0 - 1) / Math.Max(k1, 1e-6); }

    private static (double Low, double High) Ends(int rack) => (first[rack] - Half, Math.Min(first[rack] + Pitch * Count - Half, .196));
    /// <summary>The one this place belongs to, or -1.</summary>
    public static int Of(P3 p) { if (p.Z > .0345) return -1; for (int r = 0; r < Racks; r++) { var (low, high) = Ends(r); if (p.X > low - .0018 && p.X < high + .0018) return r; } return -1; }
    /// <summary>The rib nearest to a place along the back, counted through all of them.</summary>
    public static int RibAt(double x) { int best = 0; for (int n = 1; n < Racks * Count; n++) if (Math.Abs(Middle(n) - x) < Math.Abs(Middle(best) - x)) best = n; return best; }
    public static double Middle(int rib) => first[rib / Count] + Pitch * (rib % Count);
    /// <summary>Both ends of a rib, uncut.</summary>
    public static (Vector3 A, Vector3 B) Line(int rib) => (new((float)Middle(rib), (float)Arc(-.090), -.090f), new((float)Middle(rib), (float)Arc(Tip), (float)Tip));

    public static double ToRib(int rib, P3 p) => Math.Max(Oval(p.X - Middle(rib) - .0008 * Math.Sin(p.Z * 40 + rib), (p.Y - Arc(p.Z)) * Lean(p.Z), .0050, .0037), Math.Max(p.Z - Tip, -.098 - p.Z));
    public static double ToBone(P3 p) => ToRib(RibAt(p.X), p);
    private static double Flesh(int rack, P3 p)
    {
        double off = (p.Y - Arc(Math.Clamp(p.Z, -.096, Tip))) * Lean(Math.Clamp(p.Z, -.096, Tip)), turn = Math.Cos(Math.Tau * (p.X - first[rack]) / Pitch), along = Math.Clamp((p.Z + .02) / .05, 0, 1), high = .0100 - .0030 * along, low = .0050 + .0014 * turn;
        double sheet = Math.Max(Math.Max(off - high, -off - low), Math.Max(p.Z - .0112 - .0015 * Math.Cos(Math.Tau * (p.X - first[rack]) / Pitch), -.099 - p.Z)), eye = Oval(p.Z - EyeZ, p.Y - EyeY - .25 * (p.Z - EyeZ), EyeWide, EyeHigh), d = Join(sheet, eye, .016);
        d += .0008 * Math.Sin(p.X * 61 + 1.1) * Math.Cos(p.Z * 57 - .4) + .0005 * Math.Sin(p.X * 93 - p.Y * 75 + p.Z * 61); var (from, to) = Ends(rack); return Math.Max(d, Math.Max(from - p.X, p.X - to));
    }
    /// <summary>Without the bare ends of the bones.</summary>
    public static double Meat(P3 p) { int r = Math.Max(0, Of(p with { Z = 0 })); return Flesh(r, p with { X = Math.Clamp(p.X, Ends(r).Low + .012, Ends(r).High - .012) }); }
    public static double Outer(P3 p)
    {
        int r = 0; double near = 9; for (int n = 0; n < Racks; n++) { var (low, high) = Ends(n); double d = Math.Max(low - p.X, p.X - high); if (d < near) (near, r) = (d, n); }
        return Math.Min(Flesh(r, p), Math.Max(ToBone(p), near));
    }
    public static byte Kind(P3 p) => ToBone(p) < 0 ? MeatLeg.Bone : Loin;
    public static bool Sawn(P3 p) { for (int r = 0; r < Racks; r++) { var (low, high) = Ends(r); if (p.Z < .034 && (Math.Abs(p.X - low) < 2e-5 || Math.Abs(p.X - high) < 2e-5)) return true; } return false; }
    // Drawing only. The green channel has room above the leg's entire height.
    internal const float ColourTag = .3125f;
    private const float BareFrom = .009f, BareTo = .014f, MarrowRadius = .0034f;
    internal static float BoneColour(Vector3 p, bool separate)
    {
        // An inside anchor can be bone even when the surface is covered by meat.
        float amount = separate ? 1 : Math.Clamp((p.Z - BareFrom) / (BareTo - BareFrom), 0, 1);
        if (p.Z < Tip - .002) return amount;
        int rib = RibAt(p.X);
        float x = p.X - (float)(Middle(rib) + .0008 * Math.Sin(Tip * 40 + rib));
        float y = (p.Y - (float)Arc(Tip)) * 1.34f;
        float core = 1 - (x * x + y * y) / (MarrowRadius * MarrowRadius);
        return amount + Math.Clamp(core * 1.4f, 0, 1) * Math.Clamp((p.Z - (float)Tip + .002f) * 700, 0, 1);
    }

    /// <summary>Signed distance near the eye in the original, uncut rack.</summary>
    public static string Glsl()
    {
        string F(double v) => v.ToString("0.0#####", CultureInfo.InvariantCulture);
        return $"float loinEye(vec3 p) {{ vec2 d = vec2(p.z - ({F(EyeZ)}), p.y - {F(EyeY)} - 0.25 * (p.z - ({F(EyeZ)}))), h = vec2({F(EyeWide - .003)}, {F(EyeHigh - .003)}); return (length(d / h) - 1.0) * 0.021; }}\n";
    }
}
