using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The stick in the player's own hand. It lies on the rock; taken up, its point turns to the meat, dents the skin and goes in where and as deep as the hand
/// pushes it. Then stick and meat are carried to the fire and the blunt end is set into the ground, nearer or further away, the meat leaning over the heat.
/// The origin of the stick, <see cref="At"/>, is the middle of the meat on it; <c>ahead</c> is how far the point sticks out beyond that.
/// </summary>
public sealed partial class MeatSpit
{
    /// <summary>Length of the stick; how far the skin gives before the point goes in; the least depth that carries. Metres.</summary>
    public const float Length = .44f, Gives = .010f, Shallow = .045f;
    /// <summary>How near to the middle of the fire the meat may stand, and how far, over the ground. Metres.</summary>
    public const float Nearest = .045f, Furthest = .165f;
    private const float Fork = .26f, Plunged = .17f;
    public enum Hold { Lying, Threading, Hand, Press, Inside, Laid, Carried, Planted, Back }
    /// <summary>Set: the player does it all by hand, and there are no forked stakes.</summary>
    public bool ByHand { get; init; }
    public Hold Now { get; private set; }
    /// <summary>For play without lessons: a stick let go at the meat goes in by itself, it is laid down where the hand leaves it, and a finger finds it more easily.</summary>
    public bool Eager { get; init; } private int driving; private bool close; private Hold raisedFrom;
    /// <summary>Back to where it was before it was raised, as when the meat on it is eaten.</summary>
    public void Return() { if (Now == Hold.Carried) Now = raisedFrom == Hold.Planted ? Hold.Planted : Hold.Laid; }
    /// <summary>The blunt and the sharp end as drawn.</summary>
    internal (Vector3 A, Vector3 B) Ends => (Vector3.Transform(new(-Length, 0, 0), shown), Vector3.Transform(default, shown));
    /// <summary>In the hand and shown standing at the fire: let go now, it stays there.</summary>
    public bool Standing => Now == Hold.Carried && nearFire;
    /// <summary>In the hand, with meat, and not over the fire.</summary>
    public bool Away => Now == Hold.Carried && !nearFire;
    /// <summary>How deep the point is in the meat, how long its way through is, metres; how much of that is enough to carry it.</summary>
    public float Depth { get; private set; } public float Through { get; private set; }
    public bool Enough => Depth >= Math.Min(Shallow, .6f * Through);
    /// <summary>The point is at a lump that is too heavy for the stick.</summary>
    public bool Refused { get; private set; } private HashSet<int> tooHeavy = [];
    /// <summary>The point went through the skin just now: 1 in, 2 out at the far side. Read once.</summary>
    public int Popped { get; set; }
    /// <summary>The direction of the meat from the fire, 0 towards the front, and its distance, metres.</summary>
    public float Angle { get; private set; } = .30f; public float Far { get; private set; } = .11f;

    private Vector3 tip, dir = Vector3.UnitX, point, entry, pressed; private Vector3 pushed; private float grip, ahead, off, inward; private int lump = -1; private Vector3 laidAt, laidWay, carry, last, run; private bool nearFire;
    private readonly List<(int Anchor, Vector3 Middle, Vector3 Way, float Half, int[] Own)> lumps = []; private Vector3 middle; private float ground, table; private ForwardMesh? whole;
    private readonly int place; private Vector3 LyingTip => new(.20f - .035f * place, table + Thick + .0006f, .222f + .017f * place);
    /// <summary>The other stick. When both stand at the fire they stand side by side and lean the same way, so that their upper ends do not meet.</summary>
    public MeatSpit? Other; private int side; private const float Apart = .056f;
    private bool AtFire => Loaded && (Now == Hold.Planted || Now == Hold.Carried && nearFire);
    public bool Roasting => Now == Hold.Planted && Loaded;
    /// <summary>In the hand, or on the rock with meat on it.</summary>
    public bool Handled => ByHand && Now is Hold.Hand or Hold.Press or Hold.Inside or Hold.Laid or Hold.Carried;
    private void Ready(MeatFire fire, float top) { middle = new(fire.Middle.X, 0, fire.Middle.Y); (ground, table) = (fire.Ground, top); tip = LyingTip; At = tip; Lift = Quaternion.Identity; Pose(); Show(); }

    /// <summary>Where the ray passes the stick, or null. The bare stock only.</summary>
    public float? Under(Vector3 eye, Vector3 way) => Under(eye, way, out _);
    /// <param name="reach">How far beside it still counts, as a part of the distance; 0: the usual few millimetres.</param>
    public float? Under(Vector3 eye, Vector3 way, out float best, float reach = 0)
    {
        best = reach > 0 ? reach * Vector3.Distance(eye, At) : Eager ? .021f : .013f; float? far = null; for (int n = 0; n <= 36; n++) { float s = n / 36f * Length; if (Loaded && MathF.Abs(s - ahead) < Through / 2 + .004f) continue; var p = tip - dir * s - eye; float along = Vector3.Dot(p, way), miss = (p - way * along).Length(); if (along > 0 && miss < best) (best, far) = (miss, along); }
        return far;
    }
    /// <summary>The height at which the hand moves the stick.</summary>
    public float Level => Now is Hold.Carried ? table + .06f : table + .020f;

    /// <summary>Takes up the stick at a point. The lumps are those that may be skewered: a grain of each.</summary>
    public bool Seize(Vector3 at, IEnumerable<int> anchors, IEnumerable<int> heavy, bool fish = false)
    {
        if (Now != Hold.Lying || Busy) return false; lumps.Clear(); driving = aimed = 0; close = Missed = Refused = false; tooHeavy = [.. heavy];
        foreach (int anchor in anchors.Concat(tooHeavy))
        {
            int piece = soft.PieceOf(anchor); var own = Own(piece).Where((_, n) => n % 7 == 0).ToArray(); if (own.Length < 40) continue; Vector3 mean = default; foreach (int i in own) mean += soft.At(i); mean /= own.Length; float xx = 0, xz = 0, zz = 0; foreach (int i in own) { var p = soft.At(i) - mean; xx += p.X * p.X; xz += p.X * p.Z; zz += p.Z * p.Z; }
            float turn = .5f * MathF.Atan2(2 * xz, xx - zz); var way = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); float half = own.Max(i => MathF.Abs(Vector3.Dot(soft.At(i) - mean, way))); lumps.Add((anchor, mean, way, half, own));
        }
        if (lumps.Count == 0 && !fish) return false; grip = Math.Clamp(Vector3.Dot(tip - at, dir), .13f, .20f); point = tip - dir * grip; pressed = at - point; last = point; run = default; Now = Hold.Hand; lump = -1; return true;
    }
    /// <summary>Moves the hand to a point on the level of <see cref="Level"/>.</summary>
    public void Move(Vector3 to) { pressed *= .94f; point = to - pressed; }
    /// <summary>The place aimed at: the nearest one along the long way of a lump. From the side the point goes across, from an end it goes lengthwise.</summary>
    private Vector3 Aim(Vector3 from)
    {
        float best = float.MaxValue; var aim = from + dir; foreach (var l in lumps) { var p = l.Middle + l.Way * Math.Clamp(Vector3.Dot(from - l.Middle, l.Way), -.62f * l.Half, .62f * l.Half); float d = Vector2.DistanceSquared(new(p.X, p.Z), new(from.X, from.Z)); if (d < best) (best, aim, lump) = (d, p, l.Anchor); } return aim;
    }
    /// <summary>Where a straight way through the nearest lump goes in and out, at half the height of the meat around it.</summary>
    private (Vector3 In, Vector3 Out)? Chord(Vector3 from, Vector3 flat)
    {
        var own = lumps.First(l => l.Anchor == lump).Own; float low = float.MaxValue, high = float.MinValue, n = 0, s1 = 0, s2 = 0, y1 = 0, sy = 0; foreach (int i in own) { var p = soft.At(i) - from; float s = p.X * flat.X + p.Z * flat.Z, miss = MathF.Abs(p.X * flat.Z - p.Z * flat.X); if (miss > .007f) continue; low = Math.Min(low, s); high = Math.Max(high, s); n++; s1 += s; s2 += s * s; y1 += p.Y; sy += s * p.Y; }
        if (n < 5) return null; float slope = Math.Clamp((n * sy - s1 * y1) / Math.Max(1e-6f, n * s2 - s1 * s1), -.25f, .25f), mid = y1 / n - slope * s1 / n; Vector3 On(float s) => from + flat * s + new Vector3(0, mid + slope * s, 0); return (On(low), On(high));
    }

    internal bool Missed;
    /// <summary>What the player means with the meat in the hand: true to the fire, false elsewhere. Null: the place of the hand decides.</summary>
    public bool? ToFire { get; set; }
    /// <summary>Let go, it is on its way into the meat by itself.</summary>
    public bool Driven => driving > 0 || aimed > 0;
    private int aimed; private Vector3 aimWay;
    /// <summary>Goes through that lump by itself, wherever the stick is now: it is drawn back, set to the side it points from and pushed in to the end. False: it cannot.</summary>
    public bool Drive(int grain)
    {
        int piece = soft.PieceOf(grain); if (Now is not (Hold.Hand or Hold.Press or Hold.Inside) || Refused && soft.PieceOf(lump) == piece || !lumps.Any(l => soft.PieceOf(l.Anchor) == piece && !tooHeavy.Contains(l.Anchor))) return false;
        if (Now != Hold.Hand) { if (soft.PieceOf(lump) == piece) { if (driving == 0) driving = 1; return true; } soft.PokeEnd(); soft.Release(); tip -= dir * .01f; Now = Hold.Hand; }
        lumps.RemoveAll(l => soft.PieceOf(l.Anchor) != piece || tooHeavy.Contains(l.Anchor)); var one = lumps[0]; lump = one.Anchor; Refused = false;
        // From the side it points from already; where that way misses the lump, or is a short corner of it, along the lump.
        aimWay = Vector3.Normalize(dir with { Y = 0 }); if (Entry() is not { } c || Vector3.Distance(c.In, c.Out) < .012f) aimWay = one.Way * (Vector3.Dot(one.Way, aimWay) < 0 ? -1 : 1); aimed = 1; return true;
    }
    private (Vector3 In, Vector3 Out)? Entry() { var own = lumps[0].Own; Vector3 mean = default; foreach (int i in own) mean += soft.At(i); mean /= own.Length; return Chord(mean - aimWay * .25f, aimWay); }
    private void Aimed()
    {
        const float dt = MeatSoft.StepTime; if (soft.PieceOf(lump) < 0 || Entry() is not { } c) { aimed = 0; Missed = true; Now = Hold.Back; return; }
        var way = Vector3.Normalize(c.Out - c.In); var goal = c.In - way * .022f; var apart = (goal - tip) with { Y = 0 }; float far = apart.Length(); dir = Vector3.Normalize(Vector3.Lerp(dir, way, .14f));
        // High over the meat while it is drawn back, then down.
        if (far > .015f) goal.Y = Math.Max(goal.Y, table + .085f); tip += Limit((goal - tip) * .22f, 1.1f * dt);
        if (++aimed < 240 && (far > .004f || Vector3.Distance(tip, goal) > .004f || Vector3.Dot(dir, way) < .9995f)) return;
        aimed = 0; entry = c.In; Through = Vector3.Distance(c.In, c.Out); dir = way; tip = entry; Depth = inward = 0; point = tip - dir * grip; off = Vector3.Dot(point, Vector3.Normalize(dir with { Y = 0 })); pushed = point; Now = Hold.Press; if (soft.GrabMiddle(lump)) soft.Poke(entry, .016f); driving = 1;
    }
    // The last pointer event may come before the next physics step.
    internal void SetDown(Vector3 at, bool plant)
    {
        if (Now != Hold.Carried) return;
        if (!nearFire && plant) Place(Warm((at - middle) with { Y = 0 }), 0);
        nearFire = plant; ToFire = null;
        LetGo();
        if (!plant) laidAt = new(Math.Clamp(at.X, -.20f, .19f), laidAt.Y, Math.Clamp(at.Z, -.19f, .19f));
    }
    internal void CancelHand()
    {
        if (Now == Hold.Carried) { Return(); return; }
        if (Now is Hold.Press or Hold.Inside) { soft.PokeEnd(); soft.Release(); }
        if (Now is Hold.Hand or Hold.Press or Hold.Inside) { driving = aimed = 0; Now = Hold.Back; }
    }

    /// <summary>The hand opens. False: the point was not deep enough, and the stick goes back.</summary>
    public bool LetGo()
    {
        switch (Now)
        {
            case Hold.Hand: if (Eager && driving == 0 && close && !Refused) { driving = 1; return true; } Now = Hold.Back; return true;
            case Hold.Press: case Hold.Inside:
                if (Eager && driving == 0 && Depth < Through) { driving = 1; return true; } soft.PokeEnd(); if (!Enough || Now == Hold.Press) { soft.Release(); Now = Hold.Back; return false; }
                float inside = Math.Min(Depth, Through); ahead = Depth - inside / 2; At = tip - dir * ahead; Lift = Lead(Quaternion.Identity, dir); Roll = want = 0; int held = soft.PinAlong(stick, soft.PieceOf(lump), At, Lift, inside / 2); soft.Release(); if (held < 4) { stick.Pins.Clear(); Now = Hold.Back; return false; }
                Through = inside; Now = Hold.Laid; (laidAt, laidWay) = (At, dir); return true;
            case Hold.Carried: if (nearFire) { Now = Hold.Planted; Popped = 3; } else { Now = Hold.Laid; if (Eager) laidAt = new(Math.Clamp(At.X, -.20f, .19f), laidAt.Y, Math.Clamp(At.Z, -.19f, .19f)); } return true; case Hold.Threading: return true;
            default: return true;
        }
    }
    /// <summary>Lifts stick and meat, with the hand at a point.</summary>
    public void Raise(Vector3 at) { if (Now is not (Hold.Laid or Hold.Planted) || Busy || Held) return; raisedFrom = Now; Now = Hold.Carried; carry = at - At; point = at; }
    /// <summary>How far round the fire a stick may stand: from the edge of the rock, along the front, to the stones behind it.</summary>
    public const float Leftmost = -.62f, Rightmost = 1.75f; private Vector3 foot;
    /// <summary>How far to the right there is room now: less while a pot stands on its stones there.</summary>
    public float Right { get; set; } = Rightmost;
    /// <summary>Beside the fire: the hand takes the foot of the stick, and moves it over the ground, the meat with it.</summary>
    public void Take() => foot = Outward * (Far + Reach) + Aside * (side * Apart);
    public void Shift(Vector3 move) { foot += move with { Y = 0 }; float far = foot.Length(); if (far > Furthest + Reach + .04f) foot *= (Furthest + Reach + .04f) / far; Place(foot, Reach); }
    /// <summary>Finds the place at the fire for a stick that is wanted there: its own, or, close to the other one, beside that.</summary>
    // Let go anywhere about the fire, it stands where it cooks: farther than this the glow, which falls with the square, hardly warms it.
    private static Vector3 Warm(Vector3 from) { var to = from * .6f; float far = to.Length(); return far > .105f ? to * (.105f / far) : to; }
    private void Place(Vector3 want, float reach)
    {
        float far = want.Length(), angle = far > .001f ? Math.Clamp(MathF.Atan2(want.X, want.Z), Leftmost, Right) : Angle; far = Math.Clamp(far - reach, Nearest, Furthest);
        if (Other?.Roasting != true) { (Angle, Far, side) = (angle, far, 0); return; }
        float apart = angle - Other.Angle; if (MathF.Abs(apart) > (side != 0 ? .44f : .34f))
        {
            // Each leans over the fire from its own side: as near as wanted, but never so that the points or the meats meet.
            float least = .12f; (float Angle, float Far)? found = null; var (oa, ow) = Other.Stood(Other.Angle, Other.Far, 0); var (o0, o1) = (oa - ow * (Other.Through / 2), oa + ow * Other.ahead);
            for (float turn = 0; turn < .8f && turn * .15f < least; turn += .04f) for (float more = 0; turn * .15f + more < least; more += .01f)
            {
                float a = angle + MathF.Sign(apart) * turn, f = far + more; if (a < Leftmost || a > Right || f > Furthest + .0001f) break; var (at, way) = Stood(a, f, 0); if (Between(at - way * (Through / 2), at + way * ahead, o0, o1) >= Apart) { (found, least) = ((a, f), turn * .15f + more); break; }
            }
            if (found is { } free) { (Angle, Far) = free; side = Other.side = 0; return; }
        }
        Angle = Other.Angle; if (side == 0) { side = Vector3.Dot(want, Aside) >= 0 ? 1 : -1; Other.side = -side; } Far = Math.Clamp(Vector3.Dot(want, Outward) - reach, Nearest, Furthest);
    }
    /// <summary>The least distance between two straight pieces.</summary>
    private static float Between(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { float best = float.MaxValue; for (int n = 0; n <= 16; n++) { var p = Vector3.Lerp(a, b, n / 16f); var w = d - c; best = Math.Min(best, Vector3.Distance(p, c + w * Math.Clamp(Vector3.Dot(p - c, w) / Math.Max(1e-8f, w.LengthSquared()), 0, 1))); } return best; }
    /// <summary>The eye beside the fire sees the meat and the flames next to each other, not one behind the other.</summary>
    public (float Yaw, float Pitch, float Distance, Vector3 Target) View(Vector3 meat) { if (Other?.Roasting == true && Roasting) { float mid = (Angle + Other.Angle) / 2, wide = Math.Clamp(MathF.Abs(Angle - Other.Angle) / .9f, 0, 1); return (mid + (mid >= 0 ? -.46f : .46f) * (1 - wide), .27f + .05f * wide, .60f + .06f * wide, Vector3.Lerp(meat, middle with { Y = ground + .10f }, .30f)); } var to = Vector3.Lerp(meat, middle with { Y = ground + .10f }, .42f); return (Angle >= 0 ? Angle - .80f : Angle + .80f, .23f, .54f, to); }

    private Vector3 Outward => new(MathF.Sin(Angle), 0, MathF.Cos(Angle)); private Vector3 Aside => new(MathF.Cos(Angle), 0, -MathF.Sin(Angle));
    private float Stock => Length - ahead - .02f; private float Lean => MathF.Acos(Math.Clamp(Plunged / Stock, .55f, .94f)); private float Reach => Stock * MathF.Sin(Lean);
    /// <summary>The pose at the fire: always about as high, so a stick with a long blunt end leans more.</summary>
    private (Vector3 At, Vector3 Way) Stood() => Stood(Angle, Far, side);
    private (Vector3 At, Vector3 Way) Stood(float angle, float far, int side) { float lean = Lean; var (s, c) = MathF.SinCos(angle); var outward = new Vector3(s, 0, c); var way = Vector3.Normalize(Vector3.UnitY * MathF.Cos(lean) - outward * MathF.Sin(lean)); return (middle with { Y = ground + Stock * MathF.Cos(lean) } + outward * far + new Vector3(c, 0, -s) * (side * Apart), way); }
    /// <summary>The same turning, led on by the shortest way until the stick points where it should.</summary>
    private static Quaternion Lead(Quaternion turn, Vector3 to, float part = 1)
    {
        var from = Vector3.Transform(Vector3.UnitX, turn); var axis = Vector3.Cross(from, to); float s = axis.Length(), c = Vector3.Dot(from, to); if (s < 1e-5f) { if (c > 0) return turn; axis = Vector3.UnitY; s = 1; } return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis / s, MathF.Atan2(axis.Length(), c) * part) * turn);
    }
    private static Vector3 Limit(Vector3 v, float most) { float l = v.Length(); return l > most ? v * (most / l) : v; }

    private void StepByHand()
    {
        if (side != 0 && Other?.AtFire != true) side = 0;
        const float dt = MeatSoft.StepTime; if (Now is Hold.Laid or Hold.Planted or Hold.Carried && !Loaded && !Busy && !Held) { Now = Hold.Back; stick.Pins.Clear(); tip = At + dir * ahead; }
        if (driving > 0) { driving++; point += Vector3.Normalize(dir with { Y = 0 }) * (.24f * dt); if (Now == Hold.Inside && Depth >= Through + .012f || driving > 200) { driving = -1; Missed = !LetGo() || Now == Hold.Back; driving = 0; } }
        switch (Now)
        {
            case Hold.Lying: tip = LyingTip; dir = Vector3.UnitX; break;
            case Hold.Threading: Threaded(); break;
            case Hold.Hand:
            {
                if (aimed > 0) { Aimed(); break; }
                run = Vector3.Lerp(run, (point - last) / dt, .18f); last = point;
                var aim = Aim(point); var flat = (aim - point) with { Y = 0 }; float far = flat.Length(); if (far > .01f) { flat /= far; float turn = MathF.Atan2(Vector3.Cross(dir with { Y = 0 }, flat).Y, Vector3.Dot(dir with { Y = 0 }, flat)); dir = Vector3.Normalize(Vector3.Transform(dir, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Math.Clamp(turn, -6 * dt, 6 * dt)))); }
                flat = Vector3.Normalize(dir with { Y = 0 }); var chord = lumps.Count == 0 ? null : Chord(point, flat); Refused = false; close = chord is { } gate && Vector3.Distance(tip, gate.In) < .05f; var goal = point with { Y = table + .030f } + flat * grip; Vector3 way = flat;
                if (chord is { } c && Vector3.Dot(c.In - point, flat) is var gap && gap - grip < .06f) { way = Vector3.Normalize(c.Out - c.In); goal = c.In + way * (grip - gap); if (tooHeavy.Contains(lump)) Refused = gap <= grip + .004f; else if (gap <= grip && Vector3.Distance(tip, c.In) < .02f && Vector3.Dot(run, flat) is > .012f and var ahead1 && ahead1 > .80f * (run with { Y = 0 }).Length()) /* pushed at, not brushed along */ { entry = c.In; Through = Vector3.Distance(c.In, c.Out); dir = way; tip = entry; Depth = inward = 0; off = Vector3.Dot(point, flat); pushed = point; Now = Hold.Press; if (soft.GrabMiddle(lump)) soft.Poke(entry, .016f); break; } if (gap < grip) goal = c.In - way * .002f; }
                dir = Vector3.Normalize(Vector3.Lerp(dir, way, .25f)); tip += Limit((goal - tip) * .35f, 1.4f * dt); break;
            }
            case Hold.Press:
            {
                float push = Vector3.Dot(point, Vector3.Normalize(dir with { Y = 0 })) - off; var aside = (point - pushed) with { Y = 0 }; aside -= Vector3.Normalize(dir with { Y = 0 }) * Vector3.Dot(aside, Vector3.Normalize(dir with { Y = 0 })); if (push < -.012f || aside.Length() > .012f + Math.Max(0, push)) { run = default; last = point; soft.PokeEnd(); soft.Release(); tip -= dir * .01f; Now = Hold.Hand; break; }
                inward += (Math.Clamp(push * .55f, 0, Gives) - inward) * .3f; tip = entry + dir * inward; soft.PokeBy(dir * inward); if (push > Gives * 2 && inward > .9f * Gives) { Now = Hold.Inside; Depth = inward; Popped = 1; } break;
            }
            case Hold.Inside:
            {
                // The meat holds the stick: it follows the hand, only slower, and the skin springs back around it.
                float push = Vector3.Dot(point, Vector3.Normalize(dir with { Y = 0 })) - off, was = Depth; Depth += Math.Clamp((Math.Clamp(push * 1.15f, 0, Through + .055f) - Depth) * .16f, -.25f * dt, .20f * dt);
                inward += ((Depth > was ? .0025f : 0) - inward) * .35f; float left = Through - Depth;
                if (was < Through - .012f != Depth < Through - .012f && Depth > was) { soft.PokeEnd(); soft.Poke(entry + dir * Through, .013f); }
                if (Depth > Through - .012f && left > -.005f) soft.PokeBy(dir * Math.Clamp(.007f - left * .58f, 0, .008f)); else if (Depth > Through - .012f) { if (was <= Through + .005f && Depth > Through + .005f) Popped = 2; soft.PokeBy(default); } else soft.PokeBy(dir * inward);
                tip = entry + dir * Depth; if (Depth < .004f && push < 0) { soft.PokeEnd(); soft.Release(); tip -= dir * .01f; Now = Hold.Hand; } break;
            }
            case Hold.Laid: if (Held) break; At += Limit((laidAt - At) * .14f, .6f * dt); Lift = Lead(Lift, laidWay, .12f); break;
            case Hold.Carried:
            {
                var to = point - carry * .5f; var from = (to - middle) with { Y = 0 }; float far = from.Length(); nearFire = Eager ? far < .33f && to.X > middle.X - .17f : far < Fork && to.X > middle.X - .17f || to.X > middle.X - .10f; if (ToFire is { } meant) nearFire = meant; if (nearFire) Place(Eager ? Warm(from) : from, 0); else { if (side != 0 && Other is not null) Other.side = 0; side = 0; }
                var (at, way) = Stood(); if (!nearFire) { at = to with { Y = table + .105f }; way = Vector3.Normalize(laidWay with { Y = 0 } * .92f + Vector3.UnitY * .38f); } At += Limit((at - At) * .13f, .75f * dt); Lift = Lead(Lift, way, .09f); break;
            }
            case Hold.Planted: { if (Angle > Right + .001f && Loaded) Place(Outward * Far, 0); var (at, way) = Stood(); if (!Held) { At += Limit((at - At) * .12f, .5f * dt); Lift = Lead(Lift, way, .10f); } break; }
            case Hold.Back: tip += Limit((LyingTip - tip) * .12f, .9f * dt); dir = Vector3.Transform(Vector3.UnitX, Lead(Lead(Quaternion.Identity, dir), Vector3.UnitX, .12f)); if (Vector3.Distance(tip, LyingTip) < .002f) { Now = Hold.Lying; Roll = want = 0; } break;
        }
        Pose();
    }
    private void Pose() { if (Loaded) { dir = Vector3.Transform(Vector3.UnitX, Lift); tip = At + dir * ahead; } else if (!Held) { ahead = 0; At = tip; Lift = Lead(Quaternion.Identity, dir); } }
    private ForwardMesh Whole(string hash)
    {
        if (whole is not null) return whole; var s = new CampShape(); s.Rod(new(-Length, 0, 0), new(-.030f, 0, 0), Thick, 12, 4, .14f, 14, 5, new(0, .0016f, 0)); s.Rod(new(-.030f, 0, 0), default, Thick * .97f, 12, 8, .05f, 5, 6, default, .93f); return whole = s.Mesh("stake-" + place, hash);
    }
}
