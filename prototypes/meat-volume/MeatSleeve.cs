using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The hide of the four lower legs, which are only drawn: below the elbow and the hock there is hardly any meat, but skin, sinew and bone.
/// It comes off as it does in earnest, like a stocking: from its upper edge it is turned inside out and drawn down over the hoof.
/// It begins to go by itself when the hide of the body above it is off, or from a cut that was made round the leg.
/// </summary>
internal sealed partial class MeatKitchen
{
    /// <summary>One lower leg. Places on it are given from 0, where the real meat ends, to 1 at the hoof.</summary>
    private sealed class LegHide
    {
        public required bool Fore; public required int Side; public required Func<float, float, Vector3> At; public required float Y0, Y1;
        public float[] Rows = []; public ForwardMesh? Coat, Bare; public float[] Along = [];
        /// <summary>How far the edge of the hide has come, from above and from a cut; a part that is gone ends where the next begins.</summary>
        public float Upper, Lower = 1, Cut = 1, Speed, SpeedLow; public bool Going, GoingLow, Covered;
        public (ForwardMesh Mesh, int Age, float Turn)? Falls; public ForwardMesh? Now; public (float, float, float, int) Drawn = (-1, -1, -1, -1);
        public bool Whole => Upper == 0 && Cut == 1;
        public float Long => MathF.Abs(Y1 - Y0);
    }
    private LegHide[]? legs; private const int LegAround = 26, LegRows = 52;
    private Matrix4x4 DeerWorld => Matrix4x4.CreateScale(HuntSize) * Matrix4x4.CreateRotationY(DeerTurn) * Matrix4x4.CreateTranslation(HuntFoot);
    internal static bool Sleeved => MeatFlank.Head && MeatFlank.Both && MeatFlank.Hip;
    private LegHide[] Legs => legs ??= [.. new[] { (false, 1), (false, -1), (true, 1), (true, -1) }.Select(q => Made(q.Item1, q.Item2))];
    private static LegHide Made(bool fore, int side)
    {
        var at = fore ? FrontDrawn(side) : HindDrawn(side); var leg = new LegHide { Fore = fore, Side = side, At = at, Y0 = fore ? ElbowDrawn - .006f : HindTop, Y1 = fore ? .118f : 1.680f };
        // Along the leg its height only grows or only falls: which row of the drawing lies at a place.
        const int n = 80; leg.Rows = new float[n + 1]; bool up = leg.Y1 > leg.Y0;
        for (int i = 0; i <= n; i++) { float y = leg.Y0 + (leg.Y1 - leg.Y0) * i / n, lo = 0, hi = 1; if (at(.25f, 1).Y > at(.25f, 0).Y != up) (lo, hi) = (1, 0); for (int k = 0; k < 22; k++) { float m = (lo + hi) / 2; if ((at(0, m) + at(.5f, m)).Y / 2 > y == up) hi = m; else lo = m; } leg.Rows[i] = lo; }
        return leg;
    }
    private static float RowOf(LegHide l, float s) { float t = Math.Clamp(s, 0, 1) * (l.Rows.Length - 1); int i = Math.Min(l.Rows.Length - 2, (int)t); return float.Lerp(l.Rows[i], l.Rows[i + 1], t - i); }
    /// <summary>The middle of the leg at a place, also beyond the hoof.</summary>
    private static Vector3 Core(LegHide l, float s) { Vector3 M(float q) { float v = RowOf(l, q); return (l.At(0, v) + l.At(.5f, v)) / 2; } var p = M(s); if (s > 1) p += (M(1) - M(.90f)) / .10f * (s - 1); return p; }
    private static Vector3 Arm(LegHide l, float u, float s) { float v = RowOf(l, s); return l.At(u, v) - (l.At(0, v) + l.At(.5f, v)) / 2; }
    private static float PlaceOn(LegHide l, float y) => (y - l.Y0) / (l.Y1 - l.Y0);

    private ForwardMesh CoatOf(LegHide l, int n, string hash)
    {
        if (l.Coat is not null) return l.Coat; var s = new CampShape(); DeerSkin(s, l.At, LegAround, LegRows, false); Toes(s, l);
        if (l.Fore) { DeerHair(s, 240, l.At, 63 + l.Side, .0125f, 1); DeerHair(s, 190, l.At, 163 + l.Side, .0125f, 1, false, true); }
        else { DeerHair(s, l.Side > 0 ? 520 : 420, l.At, l.Side > 0 ? 52 : 50, .0145f, 1); DeerHair(s, l.Side > 0 ? 420 : 520, l.At, l.Side > 0 ? 152 : 150, .0145f, 1, false, true); }
        l.Along = [.. s.V.Select(v => PlaceOn(l, v.Position.Y))]; Place(s, 0, DeerWorld); return l.Coat = s.Mesh($"hunt-leg-{n}", hash);
    }
    private static void Toes(CampShape s, LegHide l) { if (l.Fore) Hooves(s, new(.148f, .104f, l.Side * .056f), -1); else Hooves(s, new(.034f, 1.694f, l.Side * .125f), 1); }

    /// <summary>What is below: near the body still some red muscle, which soon runs out into white sinews on pale bone.</summary>
    private ForwardMesh BareOf(LegHide l, int n, string hash)
    {
        if (l.Bare is not null) return l.Bare; var s = new CampShape(); float ends = l.Fore ? .40f : .24f, joint = l.Fore ? .50f : .36f;
        Vector3 On(int a, int b) { float v = b / (float)(LegRows + 16); var p = l.At(a / (float)LegAround, v); var m = (l.At(0, v) + l.At(.5f, v)) / 2; float q = PlaceOn(l, p.Y), thin = float.Lerp(.95f, .70f, Ease((q - ends + .20f) / .36f)) + .12f * Ease(1 - MathF.Abs(q - joint) / .10f) + .20f * Ease((q - .84f) / .14f); return m + (p - m) * Math.Min(.95f, thin); }
        Skin(s, LegAround, LegRows + 16, On, Gloss(.36f), (a, _, p) =>
        {
            float q = PlaceOn(l, p.Y), fibre = Spot(p * new Vector3(190, 26, 190)), cloud = Spot(p * new Vector3(64, 20, 64)), back = .5f - .5f * MathF.Cos(a * MathF.Tau / LegAround);
            var red = Mix(new(.150f, .020f, .020f), new(.315f, .052f, .044f), .75f * fibre + .25f * cloud); red = Mix(red, new(.56f, .43f, .39f), .60f * Ease((cloud - .56f) / .22f));
            var pale = Mix(new(.56f, .40f, .34f), new(.70f, .59f, .50f), .55f * cloud + .45f * fibre); pale = Mix(pale, new(.76f, .70f, .63f), .75f * Ease((back - .72f) / .16f)); /* the sinew behind the bone */ pale = Mix(pale, new(.42f, .13f, .11f), .55f * Ease((Spot(p * 74 + new Vector3(5, 1, 3)) - .66f) / .16f));
            return Mix(red, pale, Ease((q - ends + .14f + .16f * (fibre - .5f) + .10f * back) / .15f)) * (.78f + .22f * fibre);
        }, true, _ => -Vector3.UnitX);
        Toes(s, l); Place(s, 0, DeerWorld); return l.Bare = s.Mesh($"hunt-leg-{n}", hash);
    }

    /// <summary>The part that is turned inside out: its milky inner side looks outwards and it gathers in folds.</summary>
    private ForwardMesh Cuff(LegHide l, float edge, float begun, string id, string hash)
    {
        var s = new CampShape(); const int down = 15; float far = Math.Clamp((edge - begun) * l.Long, .004f, .080f);
        Vector3 On(int a, int b)
        {
            float u = a / (float)LegAround, t = Math.Min(1, b / (float)(down - 2)), q = edge + t * far / l.Long; var arm = Arm(l, u, q); float r = Math.Max(1e-4f, arm.Length()); var (sn, cs) = MathF.SinCos(u * MathF.Tau * 3 + edge * 9);
            float over = .0022f + .0085f * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(.10f + .80f * t, 0, 1)), .7f) + Math.Min(1, far / .03f) * .0022f * MathF.Sin(t * 19 + sn * 1.6f) * Ease(t * 4) + .0016f * cs * t; if (b >= down - 1) over = b == down ? -.001f : .0010f;
            return Core(l, q) + arm / r * (r + over);
        }
        Skin(s, LegAround, down, On, Gloss(.42f), (_, b, p) => { if (b >= down - 1) return new(.055f, .034f, .021f); float cloud = Spot(p * 70), web = Spot(p * 210 + new Vector3(9)); return Mix(new(.62f, .515f, .440f), new(.52f, .300f, .250f), (cloud - .45f) * 1.9f) * (.80f + .30f * web) * (b == 0 ? .6f : 1); }, true, _ => -Vector3.UnitX);
        Place(s, 0, DeerWorld); return s.Mesh(id, hash);
    }

    /// <summary>A leg as it is now, always one mesh under one name: the renderer never gives a name back, and it takes 128 of them.</summary>
    internal ForwardMesh LegMesh(int n, string hash)
    {
        var l = Legs[n]; if (l.Whole && l.Falls is null) return CoatOf(l, n, hash); var bare = BareOf(l, n, hash); var state = (l.Upper, l.Lower, l.Cut, l.Falls?.Age ?? -1); if (l.Drawn == state && l.Now is { } same) return same; l.Drawn = state;
        var coat = CoatOf(l, n, hash); var (points, tints, corners, along) = (coat.Vertices.ToArray(), coat.VertexColors!.ToArray(), coat.Indices.ToArray(), l.Along); var v = new List<ForwardVertex>(bare.Vertices); var c = new List<Vector4>(bare.VertexColors!); var idx = new List<uint>(bare.Indices); const float slit = .010f; float low = l.Cut < 1 ? l.Lower > l.Cut ? l.Lower : l.Cut + slit : 1; bool any = false;
        var place = new uint[points.Length]; uint Own(uint i) { if (place[i] == 0) { v.Add(points[(int)i]); c.Add(tints[(int)i]); place[i] = (uint)v.Count; } return place[i] - 1; }
        for (int i = 0; i < corners.Length; i += 3)
        {
            float p = along[corners[i]], q = along[corners[i + 1]], r = along[corners[i + 2]], q0 = Math.Min(p, Math.Min(q, r)), q1 = Math.Max(p, Math.Max(q, r)); if (q0 > 1.004f) continue; // the hoof is drawn with the bare leg
            if (l.Upper < l.Cut && q0 >= l.Upper && (l.Cut == 1 || q1 <= l.Cut) || l.Cut < 1 && l.Lower < 1 && q0 >= low) { idx.Add(Own(corners[i])); idx.Add(Own(corners[i + 1])); idx.Add(Own(corners[i + 2])); any = true; }
        }
        void Join(ForwardMesh m, Matrix4x4 move) { uint from = (uint)v.Count; foreach (var q in m.Vertices) v.Add(q with { Position = Vector3.Transform(q.Position, move), Normal = Vector3.TransformNormal(q.Normal, move) }); c.AddRange(m.VertexColors!); foreach (uint i in m.Indices) idx.Add(from + i); any = true; }
        if (l.Going && l.Upper < l.Cut) Join(Cuff(l, l.Upper, 0, "cuff", hash), Matrix4x4.Identity); if (l.GoingLow && l.Lower < 1) Join(Cuff(l, l.Lower, l.Cut, "cuff", hash), Matrix4x4.Identity);
        if (l.Falls is { } f) { float t = f.Age / 60f; var mid = Vector3.Zero; foreach (var q in f.Mesh.Vertices) mid += q.Position / f.Mesh.Vertices.Length; Join(f.Mesh, Matrix4x4.CreateTranslation(-mid) * Matrix4x4.CreateRotationX(f.Turn * t) * Matrix4x4.CreateTranslation(mid + new Vector3(.02f * t, -.25f * t - 4.905f * t * t, .10f * t))); }
        return l.Now = any ? new ForwardMesh($"hunt-leg-{n}", [.. v], [.. idx], hash, "MeatSleeve") { VertexColors = [.. c] } : bare;
    }
    /// <summary>For the parts of the deer that are drawn as they are: which leg one of them stands for.</summary>
    internal static int LegOf(string part) => !Sleeved ? -1 : part switch { "hunt-deer-shank" => 0, "hunt-deer-shank-far" => 1, "hunt-deer-fore" => 2, "hunt-deer-fore-far" => 3, _ => -1 };
    internal bool Bared(int n) => Legs[n] is var l && l.Upper >= l.Cut && (l.Cut >= 1 || l.Lower >= 1);
    internal static int SideOfLeg(int n) => n % 2 == 0 ? 1 : -1;

    /// <summary>One sixtieth of a second. Holds: whether the hide of that side still lies at a place of the uncut meat. Returns how many are on the move.</summary>
    internal int StepLegs(Func<int, Vector3, bool> holds, Func<int, bool> bare, int beat, Action<int> done)
    {
        if (!Sleeved) return 0; int busy = 0;
        for (int n = 0; n < Legs.Length; n++)
        {
            var l = Legs[n]; if (l.Falls is { } f) l.Falls = f.Age >= 30 ? null : f with { Age = f.Age + 1 };
            if (!l.Going && (beat + n) % 5 == 0)
            {
                bool on = false; foreach (float u in new[] { 0f, .25f, .5f, .75f }) { var p = Core(l, .01f) + Arm(l, u, .03f); p.Y += l.Fore ? .012f : -.012f; if (holds(n, Rest(p))) { on = true; break; } }
                if (on) l.Covered = true; else if (l.Covered || bare(n)) l.Going = true;
            }
            if (l.Going && l.Upper < l.Cut) { l.Speed = Math.Min(1.9f, l.Speed + .055f); l.Upper = Math.Min(l.Cut, l.Upper + l.Speed / 60 * .44f / l.Long); busy++; if (l.Upper >= l.Cut) { l.Falls = (Cuff(l, l.Cut, 0, "falls", MeatScene.Hash), 0, 3.0f); done(n); } }
            if (l.Cut < 1 && l.Upper >= l.Cut && l.Falls is null) l.GoingLow = true; // what is left below a cut comes along
            if (l.GoingLow && l.Lower < 1) { l.SpeedLow = Math.Min(1.9f, l.SpeedLow + .055f); l.Lower = Math.Min(1, l.Lower + l.SpeedLow / 60 * .44f / l.Long); busy++; if (l.Lower >= 1) { l.Falls = (Cuff(l, 1, l.Cut, "falls", MeatScene.Hash), 0, -3.0f); done(n); } }
        }
        return busy;
    }
    /// <summary>A new deer: every leg has its hide again.</summary>
    internal void DressLegs() { foreach (var l in legs ?? []) { l.Upper = l.Speed = l.SpeedLow = 0; l.Lower = l.Cut = 1; l.Going = l.GoingLow = l.Covered = false; l.Falls = null; l.Now = null; l.Drawn = (-1, -1, -1, -1); } }
    internal bool Slit(int n, float s) { var l = Legs[n]; if (l.Cut < 1 || l.Going || s is < .03f or > .93f) return false; l.Cut = l.Lower = s; return true; }
    internal bool Strip(int n) { var l = Legs[n]; if (l.Cut >= 1 || l.GoingLow) return false; return l.GoingLow = true; }
    /// <summary>The edge below a cut that can be drawn down, or nothing.</summary>
    internal float? Lip(int n) { var l = Legs[n]; return l.Cut < 1 && !l.GoingLow ? l.Cut + .012f : null; }
    internal bool Hairy(int n, float s) { var l = Legs[n]; return s < l.Cut ? s >= l.Upper && !l.Going : l.Cut >= 1 ? !l.Going : !l.GoingLow; }
    internal int LegCount => Sleeved ? 4 : 0;
    /// <summary>A place on the outside of a leg, in the world.</summary>
    internal Vector3 OnLeg(int n, float s, float u, float over = 0) { var l = Legs[n]; var arm = Arm(l, u, s); return Vector3.Transform(Core(l, s) + arm + Vector3.Normalize(arm) * over, DeerWorld); }
    internal (Vector3 At, float Wide) LegAt(int n, float s) { var l = Legs[n]; return (Vector3.Transform(Core(l, s), DeerWorld), Math.Max(Arm(l, 0, s).Length(), Arm(l, .25f, s).Length()) * HuntSize); }
}
