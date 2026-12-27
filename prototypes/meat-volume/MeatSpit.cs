using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// A sharpened green stick across two forked stakes. Meat let go over the fire is brought to it, the stick is thrust through, and from then on the
/// meat turns with the stick. Nothing lies below the meat, so its juice can be seen all the way down to the embers.
/// </summary>
public sealed partial class MeatSpit
{
    /// <summary>Height of the stick above the board, its half thickness, and how far it is drawn out to the right. Metres.</summary>
    public const float High = .030f, Thick = .0042f, Out = .36f;
    /// <summary>Longest lump that fits between the stakes, metres; heaviest and lightest one, grams.</summary>
    public const float Longest = .250f, Heaviest = 650, Lightest = 25;
    private const int Bringing = 55, Steadying = 14, Thrusting = 28, Carrying = 70; private const float Fastest = 7;
    private readonly MeatVolume volume; private readonly MeatSoft soft; private readonly MeatSoft.Stick stick = new();
    private enum Doing { Nothing, Bring, Steady, Thrust, Pull, Carry }
    private Doing doing; private int tick, grain; private Vector3 from, to, board; private Quaternion turnTo; private float slide, want; private ForwardMesh? mesh; private Matrix4x4 shown;
    public MeatSpit(MeatVolume volume, MeatSoft soft, MeatFire fire, Vector3 board, bool byHand = false, int place = 0)
    {
        ByHand = byHand; this.place = place;
        (this.volume, this.soft, this.board) = (volume, soft, board); Rest = At = new(fire.Middle.X + .012f, fire.Top + High, fire.Middle.Y); soft.OnSticks.Add(stick); if (byHand) Ready(fire, fire.Top); Show();
    }

    public Vector3 Rest { get; }
    /// <summary>Where the middle of the stick is, how it is lifted, and how far it was turned.</summary>
    public Vector3 At { get; set; } public Quaternion Lift { get; set; } = Quaternion.Identity; public float Roll { get; private set; }
    /// <summary>In the eater's hands.</summary>
    public bool Held { get; set; }
    /// <summary>The sharp end.</summary>
    public Vector3 Point => tip;
    public bool Busy => doing != Doing.Nothing || driving != 0 || thread > 0;
    public bool Loaded => Find is not null || stick.Pins.Count > 0 && stick.Pins.Any(p => soft.PieceOf(p.Grain) >= 0);
    public bool Carries(int piece) => piece >= 0 && stick.Pins.Any(p => soft.PieceOf(p.Grain) == piece);
    /// <summary>A grain of the meat on the stick, or -1.</summary>
    internal int Pinned => stick.Pins.Where(p => soft.PieceOf(p.Grain) >= 0).Select(p => p.Grain).FirstOrDefault(-1);
    /// <summary>The grain on the stick, of this lump, that is nearest to a point.</summary>
    internal int Near(int piece, Vector3 at) => stick.Pins.Where(p => soft.PieceOf(p.Grain) == piece).MinBy(p => Vector3.DistanceSquared(soft.At(p.Grain), at)).Grain;
    /// <summary>Turns the stick by so much more; it follows as fast as a hand would turn it.</summary>
    public void Turn(float angle) => want += angle;

    public enum Answer { Yes, Taken, TooBig, TooSmall }
    /// <summary>Takes a lump that was let go over the fire. What cannot go on the stick is laid back on the board.</summary>
    public Answer Take(int from)
    {
        if (Busy) return Answer.Taken; int piece = soft.PieceOf(from); var own = Own(piece); float grams = own.Count * (float)(volume.H * volume.H * volume.H * 1.06e6); Vector3 mean = default; foreach (int i in own) mean += soft.At(i); mean /= own.Count;
        // The long way of the lump goes along the stick.
        Vector3 a = default, b = default, c = default; for (int n = 0; n < own.Count; n += 9) { var p = soft.At(own[n]) - mean; a += p * p.X; b += p * p.Y; c += p * p.Z; } var way = Vector3.Normalize(new Vector3(1, .1f, .2f)); for (int n = 0; n < 24; n++) way = Vector3.Normalize(a * way.X + b * way.Y + c * way.Z); if (way.X < 0) way = -way;
        float low = 0, high = 0; for (int n = 0; n < own.Count; n += 9) { float along = Vector3.Dot(soft.At(own[n]) - mean, way); low = Math.Min(low, along); high = Math.Max(high, along); }
        var answer = Loaded ? Answer.Taken : grams > Heaviest || high - low > Longest ? Answer.TooBig : grams < Lightest ? Answer.TooSmall : Answer.Yes; grain = from; if (!soft.GrabMiddle(grain)) return answer; this.from = soft.Hand;
        if (answer != Answer.Yes) { Go(Doing.Carry); return answer; }
        var axis = Vector3.Cross(way, Vector3.UnitX); turnTo = axis.Length() < 1e-4f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(way.X, -1, 1))); to = Rest + Vector3.Transform(soft.Hand - mean, turnTo); Go(Doing.Bring); return answer;
    }
    /// <summary>Picks up a lump that fell off the rock and lays it back.</summary>
    public bool PickUp(int fallen) { if (Busy || !soft.GrabMiddle(fallen)) return false; grain = fallen; from = soft.Hand; serve = null; Go(Doing.Carry); return true; }
    /// <summary>Carries a lump by hand to the grate, or from there to the plate.</summary>
    internal bool Bring(int which, Vector3 there, MeatDish? dish = null)
    {
        if (Busy || !soft.GrabMiddle(which)) return false; grain = which; from = soft.Hand; serve = dish; level = Quaternion.Identity; Go(Doing.Carry); if (dish is null) spot = there; return true;
    }
    /// <summary>Draws the stick out and lays the meat back on the board.</summary>
    public void Off(MeatDish? dish = null, Vector3? there = null) { if (Busy || !Loaded || Held || Find is not null) return; serve = dish; level = Quaternion.Identity; if (dish is not null) { var flat = dir with { Y = 0 }; float side = flat.X < 0 ? -1 : 1; level = Lead(Lift, Vector3.Normalize(new Vector3(.96f, 0, -.26f) * side)) * Quaternion.Inverse(Lift); } grain = stick.Pins.First(p => soft.PieceOf(p.Grain) >= 0).Grain; if (soft.GrabMiddle(grain)) { from = soft.Hand; stick.Pins.Clear(); if (ByHand) { tip = At + dir * ahead; Now = Hold.Back; } Go(ByHand ? Doing.Carry : Doing.Pull); if (there is { } wanted) spot = wanted; } }
    private void Go(Doing next) { doing = next; tick = 0; if (next == Doing.Carry && ByHand) spot = serve is { } d ? Space(d, soft.PieceOf(grain)) : Room(soft.PieceOf(grain)); }
    private Vector3 spot; private MeatDish? serve; private Quaternion level = Quaternion.Identity;
    /// <summary>The same on the plate: in its middle, or beside what lies there already.</summary>
    private Vector3 Space(MeatDish dish, int piece)
    {
        float most = -1, best = 0; foreach (float z in new[] { 0, .052f, -.052f }) { float near = .052f; for (int i = 0; i < volume.Inside.Length; i += 7) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var other && other != piece) { var p = soft.At(i); if (dish.Over(p) && p.Y < dish.Base + .08f) near = Math.Min(near, MathF.Abs(p.Z - dish.Middle.Y - z)); } if (near > most + .004f) (most, best) = (near, z); }
        return new(dish.Middle.X, dish.Floor + .040f, dish.Middle.Y + best);
    }
    /// <summary>Where a lump is laid down: the first place on the rock with room around it, or else the one with the most, so that lumps do not lie on each other.</summary>
    private Vector3 Room(int piece)
    {
        var best = board; float most = -1; foreach (var (x, z) in new[] { (.16f, .15f), (.03f, .16f), (-.10f, .15f), (.10f, -.16f), (-.06f, -.17f) })
        {
            float near = .07f; /* enough room */ for (int i = 0; i < volume.Inside.Length; i += 7) if (volume.Inside[i] && soft.PieceOf(i) is >= 0 and var other && other != piece) { var p = soft.At(i); near = Math.Min(near, Vector2.Distance(new(p.X, p.Z), new(x, z))); }
            if (z < 0) near -= .02f; /* behind the leg it is harder to see */ if (near > most + .004f) (most, best) = (near, board with { X = x, Z = z });
        }
        return best;
    }
    private List<int> Own(int piece) { var own = new List<int>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) own.Add(i); return own; }
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>One sixtieth of a second. Call before the meat's own step.</summary>
    public void Step()
    {
        tick++; if (Busy && doing != Doing.Thrust && !soft.Holding) doing = Doing.Nothing;
        switch (doing)
        {
            case Doing.Nothing: slide += (0 - slide) * .12f; if (slide < .0005f) slide = 0; break;
            case Doing.Bring: { float t = tick / (float)Bringing, s = Ease(t); slide = Math.Max(slide, Out * Ease(t * 1.6f)); soft.MoveHand(Vector3.Lerp(from, to, s) + new Vector3(0, .05f * 4 * s * (1 - s), 0)); soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, turnTo, s)); if (tick >= Bringing) Go(Doing.Steady); break; }
            case Doing.Steady: if (tick < Steadying) break; Roll = want = 0; At = Rest; Lift = Quaternion.Identity; soft.Pin(stick, soft.PieceOf(grain), At, Quaternion.Identity); soft.Release(); Go(Doing.Thrust); break;
            case Doing.Thrust: stick.Drawn = Ease(tick / (float)Thrusting); slide = Out * (1 - stick.Drawn); if (tick < Thrusting) break; slide = 0; stick.Drawn = 1; doing = Doing.Nothing; break;
            case Doing.Pull: slide = Out * Ease(tick / (float)Thrusting); if (tick >= Thrusting) { Go(Doing.Carry); from = soft.Hand; } break;
            case Doing.Carry: { float s = Ease(tick / (float)Carrying); soft.MoveHand(Vector3.Lerp(from, ByHand ? spot : board, s) + new Vector3(0, (serve is null ? .10f : .16f) * 4 * s * (1 - s), 0)); if (serve is not null) soft.TurnHand(Quaternion.Slerp(Quaternion.Identity, level, Ease(tick / (Carrying * .75f)))); if (tick >= Carrying + 25) { /* a heavy lump follows the hand a little later */ soft.Release(); doing = Doing.Nothing; serve = null; } break; }
        }
        if (ByHand) StepByHand(); else if (!Held) { At = Vector3.Lerp(At, Rest, .10f); if (Vector3.Distance(At, Rest) < .0002f) At = Rest; Lift = Quaternion.Slerp(Lift, Quaternion.Identity, .10f); if (Lift.W > .99999f) Lift = Quaternion.Identity; }
        float most = Fastest * MeatSoft.StepTime; Roll += Math.Clamp((want - Roll) * .30f, -most, most); if (MathF.Abs(want - Roll) < .0005f) Roll = want; soft.MoveStick(stick, At, Lift * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Roll));
    }

    /// <summary>Remembers the place for the next picture. The meat of that picture is the one before the next step.</summary>
    public void Show() => shown = ByHand ? Matrix4x4.CreateTranslation(ahead, 0, 0) * Matrix4x4.CreateFromQuaternion(stick.Turn) * Matrix4x4.CreateTranslation(stick.At) : Matrix4x4.CreateTranslation(slide, 0, 0) * Matrix4x4.CreateFromQuaternion(stick.Turn) * Matrix4x4.CreateTranslation(stick.At == default ? Rest : stick.At);
    internal (ForwardMesh Mesh, Matrix4x4 World) Draw(string hash)
    {
        if (ByHand) return (Whole(hash), shown);
        if (mesh is null) { var s = new CampShape(); s.Rod(new(-.128f, 0, 0), new(.205f, 0, 0), Thick, 12, 4, .12f, 14, 5, new(0, .0012f, 0)); s.Rod(new(-.128f, 0, 0), new(-.155f, 0, 0), Thick * .98f, 12, 8, .05f, 4, 6, default, .92f); mesh = s.Mesh("spit", hash); }
        return (mesh, shown);
    }
}
