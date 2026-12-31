using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// Making fire with a bow drill. Rubbing heats the foot of the spindle and grinds off dark dust; once enough dust is hot enough it glows by itself.
/// The ember goes into a nest of dry fibres, breath makes it spread until the nest bursts into flame, and the nest lights the wood.
/// The temperatures follow a single lump of wood that gains heat with rubbing speed; its numbers are set so that brisk strokes take about ten seconds, not measured.
/// </summary>
public sealed class MeatKindle
{
    public enum Step { Drill, Carry, Blow, Lay, Grow, Done }
    /// <summary>Half the way the bow can travel, metres, and the fastest an arm moves it.</summary>
    public const float Reach = .15f, Fastest = 1.8f, Lights = 380, Enough = .10f; private const float Radius = .0085f, Board = .017f, Tall = .155f;
    private readonly MeatFire fire; private readonly Vector3 kit, nestAt; private readonly Random random = new(83); private float wisp, time, idle;
    public MeatKindle(MeatFire fire) { this.fire = fire; fire.Strength = 0; kit = new(fire.Middle.X - .01f, fire.Ground + .012f, fire.Middle.Y + .385f); nestAt = kit + new Vector3(.125f, .030f, .030f); }

    public Step Now { get; private set; }
    /// <summary>Seconds in this step.</summary>
    public float Since { get; private set; }
    /// <summary>Bow position and speed, m and m/s; turn of the spindle, rad.</summary>
    public float Bow { get; private set; }
    public float Speed { get; private set; }
    public float Turn { get; private set; }
    /// <summary>Degrees at the foot of the spindle and in the dust; grams of dust; how far the dust glows by itself, 0..1.</summary>
    public float Tip { get; private set; } = 14;
    public float DustHeat { get; private set; } = 14;
    public float Dust { get; private set; }
    public float Ember { get; private set; }
    /// <summary>Air left in the lungs, 0..1, the stream of breath, 0..1, and how far the glow has spread through the nest: at 1 it bursts into flame, at 0 it is dead.</summary>
    public float Air { get; private set; } = 1;
    public float Breath { get; private set; }
    public float Glow { get; private set; }
    public float Flame { get; private set; }
    public int Lost { get; private set; }
    public bool Active => Now != Step.Done;
    /// <summary>The wood has taken the flame: it needs nobody any more, though it still grows for some seconds.</summary>
    public bool Caught => Now == Step.Done || Now == Step.Grow && Since > 2.5f;
    /// <summary>Smoke that starts now: where, how dense, how fast.</summary>
    internal readonly List<(Vector3 At, float Thick, float Rise)> Smoke = [];
    private float rubbing; private bool turned;
    /// <summary>What the player does now.</summary>
    public float? Hand; public bool Blowing;
    /// <summary>One moment with what the player does. Returns true when the bow just changed its direction.</summary>
    internal bool Advance(float dt) { float was = Speed; Advance(dt, Hand, Blowing); turned = was * Speed < 0; return turned; }
    public float Rubbing => rubbing;

    /// <param name="bow">Where the hand wants the bow, -1..1, or nothing when it lets go.</param>
    public void Advance(float dt, float? bow, bool blow)
    {
        time += dt; Since += dt; float was = Bow; if (Now == Step.Drill && bow is { } to) Bow += Math.Clamp(Math.Clamp(to, -1, 1) * Reach - Bow, -Fastest * dt, Fastest * dt); Speed = (Bow - was) / dt; Turn += (Bow - was) / Radius; rubbing += (MathF.Abs(Speed) - rubbing) * (1 - MathF.Exp(-dt / .25f));
        Tip += (14 + 800 * rubbing - Tip) * (1 - MathF.Exp(-dt / 4));
        if (Now == Step.Drill)
        {
            if (Tip > 150) Dust += .034f * rubbing * Math.Min(1, (Tip - 150) / 200) * dt; DustHeat += (Tip * (rubbing > .1f ? .97f : .3f) - DustHeat) * (1 - MathF.Exp(-dt / (rubbing > .1f ? 1.2f : 5)));
            if (Dust > Enough && DustHeat > Lights || Ember > .5f) Ember = Math.Min(1, Ember + .45f * dt); else Ember = Math.Max(0, Ember - .3f * dt);
            idle = rubbing < .06f ? idle + dt : 0; if (Ember >= 1 || Ember > .5f && idle > .4f) { Ember = 1; Go(Step.Carry); }
        }
        else if (Now == Step.Carry) { Glow = .30f; if (Since > 2.2f) Go(Step.Blow); }
        else if (Now == Step.Blow)
        {
            bool can = blow && Air > 0 && !spent; if (Air <= 0) spent = true; if (!blow || Air > .6f) spent = false; Breath += ((can ? 1 : 0) - Breath) * (1 - MathF.Exp(-dt / .12f)); Air = Math.Clamp(Air + (can ? -dt / 2.1f : dt / 1.2f), 0, 1);
            Glow += (.17f * Breath * (.6f + Glow) - .035f) * dt; if (Glow >= 1) { Glow = 1; Flame = .02f; Go(Step.Lay); }
            else if (Glow <= .02f) { Lost++; Glow = Ember = Dust = 0; Tip = DustHeat = 40; Air = 1; Breath = 0; Go(Step.Drill); }
        }
        else if (Now == Step.Lay) { Breath = 0; Flame = Math.Min(1, Flame + dt / 1.1f); if (Since > 3.2f) Go(Step.Grow); }
        else if (Now == Step.Grow) { float t = Math.Clamp(Since / 15, 0, 1); fire.Strength = Math.Max(.03f, t * t * (3 - 2 * t)); Flame = Math.Clamp((13 - Since) / 6, 0, 1); climb = Ease(Since / 5); if (t >= 1) { fire.Strength = 1; Go(Step.Done); } }
        // Smoke: thin and blue from the socket, thick and white from the nest and from wood that catches.
        float much = Now switch { Step.Drill => Math.Clamp((Tip - 170) / 260, 0, 1) * (.4f + .6f * Math.Min(1, rubbing)) + .5f * Ember, Step.Carry => .5f, Step.Blow => .35f + 1.1f * Glow * (.45f + Breath), Step.Lay => 1.2f * (1 - .5f * Flame), Step.Grow => 1.9f * Math.Clamp(Since / 1.5f, 0, 1) * Math.Max(0, 1 - Since / 11), _ => 0 };
        wisp += much * 24 * dt; for (; wisp >= 1; wisp--) { bool wood = Now == Step.Grow; var at = Now == Step.Drill ? Foot : wood ? new Vector3(fire.Middle.X + R(-.05f, .05f), fire.Ground + .05f, fire.Middle.Y + R(-.05f, .05f)) : Nest + new Vector3(R(-.02f, .02f), .02f, R(-.02f, .02f)); Smoke.Add((at, Math.Min(1, .22f + .5f * much) * (wood ? 1.2f : 1), wood ? .30f : .16f + .3f * Breath)); }
        fire.Extra.Clear(); if (Flame > 0) for (int n = 0; n < 5; n++) { float a = n * 2.4f, d = .010f * MathF.Sqrt(n); fire.Extra.Add((Nest + new Vector3(MathF.Cos(a) * d * (1 + 2 * climb), .006f + .018f * climb, MathF.Sin(a) * d * (1 + 2 * climb) - .035f * climb), (.05f + .055f * ((n * 7 % 5) / 4f)) * (1 + .7f * climb) * MathF.Sqrt(Flame), .009f + .006f * Flame, Math.Min(1, Flame * 1.6f), .17f * n + .05f)); }
        fire.Torch = (Nest + new Vector3(0, .05f, 0), Now is Step.Blow ? .0010f * Glow * (.3f + Breath) : (.016f + .030f * climb) * Flame);
    }
    private bool spent; private float climb;
    private void Go(Step next) { Now = next; Since = 0; idle = 0; }
    private float R(float lo, float hi) => lo + (hi - lo) * random.NextSingle();
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    private Vector3 Foot => kit + new Vector3(0, Board, 0);
    /// <summary>The nest: beside the board, held up while it is blown on, then below the wood.</summary>
    public Vector3 Nest { get { var held = kit + new Vector3(.02f, .115f, .01f); return Now switch { Step.Drill => nestAt, Step.Carry => Vector3.Lerp(nestAt, held, Ease((Since - 1.2f) / 1.0f)), Step.Blow => held + new Vector3(0, .003f * MathF.Sin(time * 1.3f), 0), Step.Lay => Arc(held, Under, Ease((Since - .9f) / 1.9f)), _ => Under }; } }
    private Vector3 Under => new(fire.Middle.X, fire.Ground + .020f, fire.Middle.Y + .055f);
    private static Vector3 Arc(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, t) + new Vector3(0, .035f * MathF.Sin(MathF.PI * t), 0);

    /// <summary>Where the eye should be for this step.</summary>
    public (float Yaw, float Pitch, float Distance, Vector3 Target) View => Now switch
    {
        Step.Drill => (.16f, .42f, .66f, kit + new Vector3(.01f, .060f, -.01f)),
        Step.Carry or Step.Blow => (.16f, .46f, .44f, kit + new Vector3(.02f, .110f, 0)),
        Step.Lay => (.24f, .36f, .80f, new(fire.Middle.X, fire.Ground + .07f, fire.Middle.Y + .15f)),
        Step.Grow => (.34f, .30f, .80f, new(fire.Middle.X - .02f, fire.Ground + .10f, fire.Middle.Y)),
        _ => (.30f, .42f, .85f, new(.17f, fire.Top + .02f, 0)),
    };
    public (string Title, string Text) Hint => Now switch
    {
        Step.Drill when Ember > 0 => ("", "火種ができた！ そのまま"),
        Step.Drill when Tip > 300 => ("", "その調子。焦げた粉がたまっている"),
        Step.Drill when Tip > 170 => ("", "煙が出てきた。もっと速く"),
        Step.Drill => Lost > 0 ? ("", "火種が消えた。もう一度、左右に大きくこする") : ("", "弓をつかんで、左右に大きく動かす"),
        Step.Carry => ("", "火種を火口へ移す"),
        Step.Blow when spent || Air < .05f => ("", "息を吸って"),
        Step.Blow => ("", "押している間、息を吹きかける"),
        Step.Lay => ("着火！", ""),
        _ => ("", ""),
    };

    // ---- drawing ------------------------------------------------------------------------------------------------------
    private ForwardMesh? still, spindle, bow, cord, press, dust, nest; private ForwardMesh? coil, tail; private CampShape? powder, straw; private float[]? inside; private float dustShown = -1, nestShown = -1;
    /// <summary>Everything of the kit, with its place in the world.</summary>
    internal IEnumerable<(ForwardMesh Mesh, Matrix4x4 World)> Draw(string hash)
    {
        Make(hash); float away = Now == Step.Drill ? 0 : Ease(Since / .9f) * (Now == Step.Carry ? 1 : 0) + (Now > Step.Carry ? 1 : 0); var put = new Vector3(-.12f, 0, .05f) * away;
        yield return (still!, Matrix4x4.CreateTranslation(kit));
        // Set aside, spindle and bow lie flat beside the board.
        var lying = Matrix4x4.CreateRotationZ(1.5f * away) * Matrix4x4.CreateRotationY(.5f * away); yield return (spindle!, Matrix4x4.CreateRotationY(-Turn) * lying * Matrix4x4.CreateTranslation(kit + new Vector3(0, Board - .004f, 0) + put + new Vector3(0, -.008f * away, 0)));
        yield return (press!, Matrix4x4.CreateTranslation(kit + Vector3.Lerp(new(0, Board + Tall - .006f, 0), new(-.15f, .004f, -.02f), away)));
        var hold = kit + new Vector3(Bow * (1 - away), .100f * (1 - away) + .010f * away, 0) + new Vector3(-.08f, 0, .085f) * away; yield return (bow!, Matrix4x4.CreateTranslation(hold));
        // The cord runs from both ends of the bow to the spindle and once round it; when the bow is put down it hangs straight.
        Vector3 one = hold + new Vector3(-.239f, 0, .034f), two = hold + new Vector3(.239f, 0, .034f), wrap = kit + new Vector3(0, .100f, 0), rest = (one + two) / 2; bool wound = away < .05f; if (wound) yield return (coil!, Matrix4x4.CreateTranslation(wrap));
        foreach (var (part, from, to) in new[] { (cord!, one, wound ? wrap + new Vector3(0, -.0035f, Radius + .001f) : rest), (tail!, wound ? wrap + new Vector3(0, .0035f, -Radius - .001f) : rest, two) }) { var d = to - from; yield return (part, new Matrix4x4(d.X, d.Y, d.Z, 0, 0, 1, 0, 0, 0, 0, 1, 0, from.X, from.Y, from.Z, 1)); }
        // The dust grows in the notch and rides to the nest on its leaf.
        float size = MathF.Cbrt(Math.Min(1.4f, Dust / Enough)); if (size > .05f && Now <= Step.Carry)
        {
            var heat = MathF.Round(Math.Clamp(Ember * .9f, 0, .99f) * 24) / 24; if (dust is null || heat != dustShown) { dustShown = heat; dust = powder!.Mesh("kindle-dust", hash) with { VertexColors = [.. powder.V.Select((v, i) => new Vector4(Math.Max(.051f, heat * (.05f + .95f * MathF.Pow(powder.C[i].X, 1.3f))), .051f, 1, 1))] }; }
            float ride = Now == Step.Carry ? Ease((Since - .2f) / 1.0f) : 0; yield return (dust, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(Arc(kit + new Vector3(0, .0035f, .0245f), Nest + new Vector3(0, .006f, 0), ride)));
        }
        float lit = Now is Step.Drill or Step.Carry ? 0 : Now == Step.Blow ? Glow * (.55f + .45f * Breath) : 1, step = MathF.Round(lit * 40) / 40, gone = Now switch { Step.Lay => Math.Clamp(Since / 6, 0, 1), Step.Grow => Math.Clamp((3.2f + Since) / 6, 0, 1), Step.Done => 1, _ => 0 };
        if (nest is null || step != nestShown) { nestShown = step; nest = straw!.Mesh("kindle-nest", hash) with { VertexColors = [.. inside!.Select(d => { float h = Math.Clamp(1.5f * step - d * 1.35f, 0, .99f); return new Vector4(Math.Max(.051f, h), Math.Clamp(1 - 2.2f * h - .4f * gone, .051f, 1), 1, 1); })] }; }
        if (gone < 1) yield return (nest, Matrix4x4.CreateScale(1 - .3f * gone, 1 - .75f * gone, 1 - .3f * gone) * Matrix4x4.CreateTranslation(Nest));
    }

    private void Make(string hash)
    {
        if (still is not null) return; var r = new Random(4); float Q(float lo, float hi) => lo + (hi - lo) * r.NextSingle(); var dry = new Vector4(1, 1, 1, 1); var burnt = new Vector4(.051f, .051f, 1, 1); var pale = new Vector4(1, .85f, 1, 1);
        // The board, with a notch at the foot of the spindle, older sockets beside it, a leaf below the notch and a stone that holds it down.
        var s = new CampShape(); void Block(float x0, float x1, float z0, float z1) => Box(s, new(x0, 0, z0), new(x1, Board - .002f, z1), 8, pale);
        Block(-.105f, -.0045f, -.022f, .020f); Block(.0045f, .115f, -.022f, .020f); Block(-.0045f, .0045f, -.022f, .006f);
        foreach (float x in new[] { 0, .030f, .058f }) { Ring(s, new(x, Board - .0015f, 0), .0098f, burnt); }
        s.Smooth(6, 10, (a, b) => { float t = b / 10f, w = .020f * MathF.Sin(MathF.PI * MathF.Pow(t, .8f)), u = a / 3f - 1; return new(-.045f + .105f * t, .0012f + .004f * MathF.Abs(u) + .003f * t * t, .030f - u * w); }, 5, new(.075f, .115f, .035f, 1), false);
        s.Stone(new(-.093f, Board + .012f, -.004f), new(.026f, .017f, .024f), 5, 2.6f);
        // What presses the spindle down: a short branch with a hollow.
        still = s.Mesh("kindle-board", hash); s = new(); s.Rod(new(-.050f, .008f, .008f), new(.052f, .011f, -.006f), .0135f, 16, 4, .3f, 8, 3); press = s.Mesh("kindle-press", hash);
        s = new(); s.Rod(new(0, .010f, 0), new(0, Tall - .010f, 0), Radius, 8, 8, .10f, 10, 1, default, 0, dry); s.Rod(new(0, 0, 0), new(0, .012f, 0), Radius * .93f, 8, 8, 0, 2, 1, default, 0, burnt); s.Rod(new(0, Tall - .010f, 0), new(0, Tall + .002f, 0), Radius, 8, 8, 0, 3, 1, default, .6f, pale); spindle = s.Mesh("kindle-spindle", hash);
        // A bent branch and a cord that takes one turn round the spindle.
        s = new(); Vector3 left = new(-.245f, 0, .034f), right = new(.245f, 0, .034f); s.Rod(left, right, .0066f, 11, 4, .25f, 24, 12, new(0, .006f, .052f), .2f); bow = s.Mesh("kindle-bow", hash); s = new(); s.Rod(new(0, 0, 0), new(1, 0, 0), .0013f, 6, 5, 0, 2, 0, default, 0, new(.30f, .235f, .150f, 1)); cord = s.Mesh("kindle-cord", hash); tail = s.Mesh("kindle-tail", hash);
        s = new(); for (int n = 0; n < 40; n++) { float a = n * MathF.Tau * 1.5f / 40, b = (n + 1) * MathF.Tau * 1.5f / 40; Vector3 On(float w) => new(MathF.Sin(w) * (Radius + .001f), -.0035f + .007f * w / (MathF.Tau * 1.5f), MathF.Cos(w) * (Radius + .001f)); s.Rod(On(a), On(b), .0013f, 5, 5, 0, 1, 0, default, 0, new(.30f, .235f, .150f, 1)); } coil = s.Mesh("kindle-coil", hash);
        // Dust: a small heap of dark grains. Red holds how deep a grain lies.
        powder = new(); for (int n = 0; n < 130; n++) { float a = Q(0, MathF.Tau), d = MathF.Sqrt(Q(0, 1)), y = Q(0, 1) * (1 - d); powder.Chunk(new(MathF.Cos(a) * d * .0085f, y * .0075f, MathF.Sin(a) * d * .0085f), new(Q(.0007f, .0016f)), Quaternion.Normalize(new(Q(-1, 1), Q(-1, 1), Q(-1, 1), 1)), r, 8, new(1 - d, .051f, 1, 1)); }
        // The nest: fine fibres wound into a bowl, short ends sticking out.
        straw = new(); var deep = new List<float>(); for (int n = 0; n < 520; n++)
        {
            float ring = MathF.Pow(Q(0, 1), .7f), a = Q(0, MathF.Tau), turn = Q(.5f, 1.5f) * (r.Next(2) * 2 - 1), rise = Q(-.009f, .009f), tilt = Q(-.010f, .010f), wide = Q(.0003f, .0008f), stray = n % 5 == 0 ? Q(.006f, .022f) : 0; const int along = 6; uint from = (uint)straw.V.Count;
            Vector3 At(float t) { float g = a + turn * (t - .5f), d = .010f + .036f * ring + stray * t * t; return new(MathF.Cos(g) * d, .030f * ring * ring - .010f + rise + tilt * (t - .5f) * 2 + stray * .3f * t, MathF.Sin(g) * d); }
            for (int k = 0; k <= along; k++) { var p = At(k / (float)along); var way = Vector3.Normalize(At(k / (float)along + .02f) - p); var out0 = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitY)); for (int q = 0; q < 3; q++) { var (si, co) = MathF.SinCos(q * MathF.Tau / 3); var o = out0 * co + Vector3.Cross(out0, way) * si; straw.V.Add(new(p + o * wide, o, new(8 + k * .02f, q / 3f))); straw.C.Add(Vector4.One); deep.Add(Math.Clamp(ring + p.Y * 6, 0, 1.3f)); } }
            for (uint k = 0; k < along; k++) for (uint q = 0; q < 3; q++) { uint i = from + k * 3 + q, j = from + k * 3 + (q + 1) % 3; straw.I.AddRange([i, j, j + 3, i, j + 3, i + 3, i, j + 3, j, i, i + 3, j + 3]); }
        }
        inside = [.. deep];
    }
    private static void Box(CampShape s, Vector3 lo, Vector3 hi, float kind, Vector4 colour)
    {
        Vector3 P(int n) => new((n & 1) == 0 ? lo.X : hi.X, (n & 2) == 0 ? lo.Y : hi.Y, (n & 4) == 0 ? lo.Z : hi.Z);
        foreach (var (a, b, c, d) in new[] { (0, 2, 3, 1), (4, 5, 7, 6), (0, 1, 5, 4), (2, 6, 7, 3), (0, 4, 6, 2), (1, 3, 7, 5) }) s.Face(kind, colour, P(a), P(b), P(c), P(d));
    }
    private static void Ring(CampShape s, Vector3 at, float radius, Vector4 colour) { var p = new Vector3[16]; for (int n = 0; n < 16; n++) { var (si, co) = MathF.SinCos(-n * MathF.Tau / 16); p[n] = at + new Vector3(co * radius, 0, si * radius); } s.Face(8, colour, p); }
}
