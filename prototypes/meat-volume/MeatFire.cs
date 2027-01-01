using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// A bed of embers below a grate of green sticks. It heats the meat from below, flames find their way round it, and every drop of juice and fat
/// that falls into the embers hisses, smokes and flares up; a flare in turn browns the meat above it.
/// </summary>
public sealed class MeatFire
{
    public const float Deep = .135f, Pitch = .020f, Bar = .0020f, Shade = .0044f, Reach = .15f;
    /// <summary>Radiant heat of the embers at the grate, W/m2, and the temperature of the gas between the bars. Set so that a thin steak browns in one to two minutes a side, not measured.</summary>
    public const float Radiance = 22000, Gas = 240, GasContact = 26, BarTemperature = 105;
    public readonly Vector2 Middle, Half; public readonly float Top, Ground; private readonly MeatSoft soft; private readonly Random random = new(29);
    /// <summary>Meat turns on a stick over the embers, and no grate lies between.</summary>
    public readonly bool Spit;
    /// <summary>The meat leans over the fire on a stick set into the ground beside it.</summary>
    public bool Stake { get; init; }
    /// <summary>A small grate over the back of that fire, for meat that is laid down instead of speared. Its top is level with the rock.</summary>
    public bool Net { get; init; } public Vector2 NetMiddle => Middle + new Vector2(0, -.100f); public static readonly Vector2 NetHalf = new(.110f, .056f);
    /// <summary>Stones at the right edge of the embers that carry a pot over the end of a burning log, so that the grate stays free.</summary>
    public Vector2 Hearth => Middle + new Vector2(.155f, .060f); public float HearthTop => Ground + .058f; private const float HearthOut = .066f, HearthStone = .024f;
    internal Vector2 Stone(int n) { var (s, c) = MathF.SinCos(.37f + (n < 2 ? -1 : 1) * (n % 2 == 0 ? .96f : 2.18f)); return Hearth + new Vector2(c, s) * HearthOut; }
    /// <summary>Whether a lump with its middle here lies on that grate.</summary>
    /// <summary>The flat stone on the hearth of the wide kitchen.</summary>
    public float SlabTop => Ground + MeatKitchen.SlabHigh; public bool OnSlab(Vector3 p, float room = 0) => Open && MeatKitchen.OnSlab(new(p.X, p.Z), room) && p.Y > SlabTop - .02f;
    /// <summary>A drop on the hot stone: it hisses and is gone.</summary>
    internal void Hiss(Vector3 at, float grams) { if (Strength < .3f) return; Heard.Add(grams * .5f); if (Fumes.Count < 40) Fumes.Add((at with { Y = SlabTop + .003f }, Math.Min(.7f, .20f + grams * 9))); }
    public bool OnNet(Vector3 p, float room = .012f) => Net && MathF.Abs(p.X - NetMiddle.X) < NetHalf.X + room && MathF.Abs(p.Z - NetMiddle.Y) < NetHalf.Y + room && p.Y > Top - .012f && p.Y < Top + .09f;
    public MeatFire(MeatSoft soft, bool spit = false) { this.soft = soft; Spit = spit; Middle = soft.PlateMiddle; Half = soft.PlateHalf; Top = soft.PlateTop; Ground = Top - Deep; Camp = new(this); var r = new Random(7); for (int n = 0; n < flames.Length; n++) flames[n] = Fresh(r, n); }

    /// <summary>Height of the embers. The bed is a flat heap.</summary>
    public float Embers(float x, float z) { float a = (x - Middle.X) / .125f, b = (z - Middle.Y) / .150f; return Ground + .042f * Math.Max(0, 1 - MathF.Pow(a * a + b * b, 1.4f)); }
    public bool Over(Vector3 p) { float a = (p.X - Middle.X) / .140f, b = (p.Z - Middle.Y) / .165f; return a * a + b * b < 1; }

    /// <summary>The logs: direction, where the inner and the outer end lie, thickness.</summary>
    internal static readonly (float Angle, float Near, float Far, float Thick)[] Logs = [(.35f, .045f, .29f, .019f), (1.95f, .070f, .27f, .016f), (2.65f, .055f, .20f, .015f), (-.75f, .050f, .20f, .020f), (-1.75f, .055f, .19f, .017f), (1.20f, .085f, .30f, .014f)];
    /// <summary>Meat may be laid straight on the embers.</summary>
    public bool Open { get; init; }
    /// <summary>The height of embers and logs below a point, and the way out of them; null beside the fire.</summary>
    public (float High, Vector3 Way)? Bed(Vector3 p)
    {
        float dx = p.X - Middle.X, dz = p.Z - Middle.Y; if (dx * dx + dz * dz > .32f * .32f) return null; float high = Over(p) ? Embers(p.X, p.Z) + .004f : Ground; var way = Vector3.UnitY;
        foreach (var (angle, near, far, thick) in Logs) { var (s, c) = MathF.SinCos(angle); float along = dx * c + dz * s, aside = dz * c - dx * s; if (along < near || along > far || MathF.Abs(aside) >= thick) continue; float t = (along - near) / (far - near), rise = MathF.Sqrt(thick * thick - aside * aside), y = Ground + .046f + (thick * .8f - .046f) * t + rise; if (y > high) { high = y; way = Vector3.Normalize(new Vector3(-s * aside, Math.Max(rise, thick * .4f), c * aside)); } }
        if (Open) for (int n = 0; n < 4; n++) { var by = new Vector2(p.X, p.Z) - Stone(n); float off = by.Length() / HearthStone; if (off >= 1) continue; float y = Ground + .010f + (HearthTop - Ground - .010f) * MathF.Sqrt(1 - off * off * off); if (y > high) { high = y; way = Vector3.Normalize(new Vector3(by.X, HearthStone * (1.3f - off), by.Y)); } }
        return high > Ground ? (high, way) : null;
    }

    // ---- heat ------------------------------------------------------------------------------------------------------
    /// <summary>How much of the embers a face sees, 0..1.5, and how firmly a bar presses on it, 0..1.</summary>
    internal (float Glow, float Press) At(Vector3 p, Vector3 way)
    {
        if (Wild) return default;
        // The flat stone is hot all over: what lies on it browns evenly, without the marks of bars, and its foot is warmed a little.
        if (OnSlab(p, .02f) && p.Y - SlabTop is > -.02f and < .09f and var over2) return (Strength * (way.Y < -.3f ? 1.05f * MathF.Exp(-Math.Max(0, over2 - .0015f) / .0035f) : .16f * MathF.Exp(-Math.Max(0, over2) / .02f)), 0);
        if (Stake)
        {
            // Glowing embers and the flames above them, seen from a distance: the square of it counts, and only faces turned to the fire are warmed.
            var to = new Vector3(Middle.X, Ground + .060f, Middle.Y) - p; float d2 = to.LengthSquared(), warm = Strength * Math.Min(1.35f, .0215f / (d2 + .004f)) * Math.Clamp(.28f + .72f * Vector3.Dot(way, to) / MathF.Sqrt(d2 + 1e-9f), 0, 1), flare = 0; if (warm < .004f) return default;
            for (int n = 0; n < flareCount; n++) { ref readonly var f = ref flares[n]; float dx = p.X - f.At.X, dz = p.Z - f.At.Z; flare += f.Now * MathF.Exp(-(dx * dx + dz * dz) / (.026f * .026f)); } float bar = 0; if (way.Y < -.3f && p.Y < Top + .02f && OnNet(p, 0)) { float over = Math.Max(0, p.Y - Top), aside = MathF.Abs(MathF.IEEERemainder(p.X - NetMiddle.X, Pitch)); warm *= 1 - .75f * Math.Clamp((Shade - aside) / .002f, 0, 1) * (1 - over / .02f); bar = Strength * MathF.Exp(-Math.Max(0, over - .0006f) / .0011f) * Math.Clamp((Bar - aside) / .001f + .5f, 0, 1); }
            if (Open && Over(p) && p.Y - Embers(p.X, p.Z) is < .100f and var above) return (Math.Max(warm, Strength * (way.Y < .3f ? 2.1f : 1.1f) * Math.Clamp(1.25f - above / .08f, 0, 1)), 0); // laid on the embers it chars
            return (warm * (1 + Math.Min(.8f, .6f * flare)), bar);
        }
        float up = p.Y - Top, x = MathF.Abs(p.X - Middle.X) / Half.X, z = MathF.Abs(p.Z - Middle.Y) / Half.Y; if (up > Reach || up < -.1f || x > 1.15f || z > 1.15f) return default;
        float sees = Math.Clamp(.36f - .64f * way.Y, 0, 1), far = .085f / (.085f + Math.Max(0, up)), edge = Math.Clamp((1.15f - Math.Max(x, z)) / .35f, 0, 1), blaze = 0;
        for (int n = 0; n < flareCount; n++) { ref readonly var f = ref flares[n]; float dx = p.X - f.At.X, dz = p.Z - f.At.Z; blaze += f.Now * MathF.Exp(-(dx * dx + dz * dz) / (.022f * .022f)); }
        if (Spit) return (Strength * sees * far * edge * (1 + Math.Min(.8f, .6f * blaze)), 0); float off = MathF.Abs(MathF.IEEERemainder(p.X - Middle.X - Pitch / 2, Pitch)); /* a stick below the meat keeps the glow off it */ if (way.Y < -.3f && up < .02f) sees *= 1 - .75f * Math.Clamp((Shade - off) / .002f, 0, 1) * (1 - up / .02f); return (Strength * sees * far * edge * (1 + Math.Min(.8f, .6f * blaze)), way.Y < -.3f ? Strength * MathF.Exp(-Math.Max(0, up - .0006f) / .0011f) * Math.Clamp((Bar - off) / .001f + .5f, 0, 1) : 0);
    }

    // ---- what falls in -----------------------------------------------------------------------------------------------
    private struct Flare { public Vector3 At; public float Age, Fuel, Now, Seed; }
    private struct Spark { public Vector3 At, Speed; public float Age, Life; }
    private struct Flame { public Vector2 At; public float Age, Life, Tall, Wide, Seed; }
    private readonly Flare[] flares = new Flare[14]; private int flareCount; private readonly Spark[] sparks = new Spark[70]; private int sparkCount; private readonly Flame[] flames = new Flame[13]; private float time, sparkDue;
    /// <summary>0 = not lit, 1 = burnt down to a good bed of embers.</summary>
    public float Strength { get; set; } = 1;
    // Keep the legacy hearth cold. The movable fires supply their own heat paths.
    internal bool Wild { get; init; }
    internal float WoodFire { get; set; }
    /// <summary>1 while the hands work at the board: firelight thrown back by the people around it reaches the board, 0 while the eye is at the fire.</summary>
    public float AtBoard { get; set; }
    /// <summary>Flames of something else that burns, and its light: where, height, half width, strength 0..1, seed.</summary>
    internal readonly List<(Vector3 At, float Tall, float Wide, float Strong, float Seed)> Extra = []; internal (Vector3 At, float Power) Torch;
    public int Drops { get; private set; }
    public double Burnt { get; private set; }
    public int Flares => flareCount;
    public float Blaze { get { float b = 0; for (int n = 0; n < flareCount; n++) b += flares[n].Now; return b; } }
    /// <summary>Grams of the drops that fell since the sound last asked.</summary>
    internal readonly List<float> Heard = [];
    /// <summary>Where smoke starts, and how much.</summary>
    internal readonly List<(Vector3 At, float Thick)> Fumes = [];

    internal void Drop(Vector3 at, float grams, bool show = true)
    {
        Drops++; Burnt += grams; if (!show) return; at.Y = soft.Pole is { } spit && at.Z < -1 ? spit.Coal.Y : Embers(at.X, at.Z); if (Strength < .3f) return; Heard.Add(grams); Fumes.Add((at + new Vector3(0, .006f, 0), Math.Min(1, .35f + grams * 16))); float fuel = .15f + 8f * grams;
        int near = -1; float best = .024f * .024f; for (int n = 0; n < flareCount; n++) { float d = Vector3.DistanceSquared(flares[n].At, at); if (d < best) { best = d; near = n; } }
        if (near >= 0) { flares[near].Fuel = Math.Min(1.3f, flares[near].Fuel + fuel); flares[near].At = Vector3.Lerp(flares[near].At, at, .3f); }
        else if (flareCount < flares.Length) flares[flareCount++] = new() { At = at, Fuel = fuel, Seed = random.NextSingle() };
        for (int n = 0, many = 1 + (int)(grams * 90); n < many; n++) Throw(at);
    }
    private void Throw(Vector3 at) { if (sparkCount < sparks.Length) sparks[sparkCount++] = new() { At = at + new Vector3(0, .004f, 0), Speed = new(R(-.13f, .13f), R(.35f, .95f), R(-.13f, .13f)), Life = R(.35f, 1.1f) }; }
    private float R(float lo, float hi) => lo + (hi - lo) * random.NextSingle();
    /// <summary>Under a spit the logs burn at the back, and the meat hangs over the glowing embers in front of them.</summary>
    private Vector2 Spot(float a, float far) { var p = new Vector2(MathF.Cos(a) * .112f, MathF.Sin(a) * .135f) * far; if (Spit) { /* fire climbs from three places where logs meet, not evenly from everywhere */ float u = a / MathF.Tau; u = (u - MathF.Floor(u)) * 3; int k = Math.Min(2, (int)u); p = new((k == 0 ? -.066f : k == 1 ? .002f : .062f) + (u - k - .5f) * .050f * far, (Stake ? .005f : -.045f) - (Stake ? .070f : .085f) * MathF.Abs(p.Y) / .135f); } return Middle + p; }
    private Flame Fresh(Random r, int n) { float a = n * 2.4f + r.NextSingle(), far = MathF.Sqrt((n + .5f) / flames.Length); return new() { At = Spot(a, far), Life = .9f + 1.6f * r.NextSingle(), Age = r.NextSingle(), Tall = .05f + .06f * r.NextSingle(), Wide = .012f + .010f * r.NextSingle(), Seed = r.NextSingle() }; }

    /// <summary>One step of the fire, in real time.</summary>
    public void Step(float dt)
    {
        time += dt; if (Heard.Count > 60) Heard.Clear(); if (Wild) return;
        if (++beat % 4 == 1) Look(); int left = 0;
        for (int n = 0; n < flareCount; n++)
        {
            ref var f = ref flares[n]; f.Age += dt; f.Fuel -= dt * (.45f + 1.3f * f.Fuel); f.Now += (Math.Min(1, 1.6f * Math.Max(0, f.Fuel)) - f.Now) * Math.Min(1, 16 * dt); if (f.Fuel > 0 || f.Now > .03f) flares[left++] = f;
        }
        flareCount = left; left = 0;
        for (int n = 0; n < sparkCount; n++)
        {
            ref var s = ref sparks[n]; s.Age += dt; if (s.Age > s.Life) continue; s.Speed *= 1 - 1.1f * dt; s.Speed += new Vector3(MathF.Sin(s.At.Y * 60 + n * 2.1f + time * 5), .25f, MathF.Cos(s.At.Y * 53 + n * 1.3f)) * (1.3f * dt); s.At += s.Speed * dt;
            if (s.At.Y > Top - .004f && Covered(s.At.X, s.At.Z) < s.At.Y) continue; sparks[left++] = s;
        }
        sparkCount = left;
        int previous = sparkClock;
        sparkClock += Math.Max(1, (int)MathF.Round(dt / MeatSoft.StepTime));
        if (soft.Pole is { } pole && previous / 19 != sparkClock / 19)
        {
            var point = pole.Coal + new Vector3(MathF.Sin(beat * .233f) * .59f, .022f, .031f * MathF.Sin(beat));
            // Leave the original fire's random stream alone.
            if (sparkCount < sparks.Length) sparks[sparkCount++] = new()
            {
                At = point, Speed = new(.12f * MathF.Sin(beat), .70f + .24f * MathF.Cos(beat), .09f * MathF.Cos(beat * 1.67f)),
                Life = .74f + .3f * MathF.Sin(beat * .74f)
            };
            if (previous / 38 != sparkClock / 38 && Fumes.Count < 40) Fumes.Add((point, .12f));
        }
        sparkDue -= dt; if (sparkDue < 0 && Strength > .5f) { sparkDue = R(.10f, .7f); float a = R(0, MathF.Tau), far = R(0, .1f); Throw(new(Middle.X + MathF.Cos(a) * far, Ground + .035f, Middle.Y + MathF.Sin(a) * far)); }
        for (int n = 0; n < flames.Length; n++) { ref var f = ref flames[n]; f.Age += dt; if (f.Age < f.Life) continue; float a = R(0, MathF.Tau), far = MathF.Sqrt(R(.05f, 1)); f = new() { At = Spot(a, far), Life = R(.7f, 2.2f), Tall = R(.05f, .125f), Wide = R(.011f, .023f), Seed = random.NextSingle() }; }
    }

    // ---- where the meat is in the way ----------------------------------------------------------------------------------
    private const int Nx = 32, Nz = 36; private const float Cell = .01f; private readonly float[] cover = new float[Nx * Nz], thin = new float[Nx * Nz]; private int beat, sparkClock;
    private void Look()
    {
        Array.Fill(cover, float.PositiveInfinity); soft.Below(Top - .01f, Top + .22f, p => { int x = (int)MathF.Floor((p.X - Middle.X) / Cell + Nx / 2f), z = (int)MathF.Floor((p.Z - Middle.Y) / Cell + Nz / 2f); if (x < 0 || z < 0 || x >= Nx || z >= Nz) return; ref float c = ref cover[z * Nx + x]; c = Math.Min(c, p.Y); });
        for (int z = 0; z < Nz; z++) for (int x = 0; x < Nx; x++) { float sum = 0; for (int b = -2; b <= 2; b++) for (int a = -2; a <= 2; a++) if (cover[Math.Clamp(z + b, 0, Nz - 1) * Nx + Math.Clamp(x + a, 0, Nx - 1)] < float.PositiveInfinity) sum++; thin[z * Nx + x] = sum / 25; }
    }
    private int Place(float x, float z) => Math.Clamp((int)MathF.Floor((z - Middle.Y) / Cell + Nz / 2f), 1, Nz - 2) * Nx + Math.Clamp((int)MathF.Floor((x - Middle.X) / Cell + Nx / 2f), 1, Nx - 2);
    private float Covered(float x, float z) => cover[Place(x, z)];
    private Vector2 Away(float x, float z) { int i = Place(x, z); return new Vector2(thin[i - 1] - thin[i + 1], thin[i - Nx] - thin[i + Nx]); }

    // ---- light --------------------------------------------------------------------------------------------------------
    public float Flicker => 1 + .10f * MathF.Sin(time * 11.3f) * MathF.Sin(time * 7.1f) + .07f * MathF.Sin(time * 23.7f + 1) + .05f * MathF.Sin(time * 3.1f);
    /// <summary>Where along the kitchen the eye looks.</summary>
    public float? Seen { get; set; } internal Func<IEnumerable<RenderLight>>? Hunt { get; set; }
    public ForwardSceneLighting Lights()
    {
        float flicker = Flicker, f = flicker * Strength, g = (2 - flicker) * Strength, b = Math.Min(3, Blaze); var warm = new Vector3(1, .55f, .25f); var center = Vector3.Zero; float all = .001f; for (int n = 0; n < flareCount; n++) { center += flares[n].At * flares[n].Now; all += flares[n].Now; } center /= all;
        RenderLight P(string id, float x, float y, float z, Vector3 c, float power) => RenderLight.Point(id, new(Middle.X + x, y, Middle.Y + z), c, power, 3.5f);
        var lights = new List<RenderLight> { P("ember-a", -.055f, Ground + .070f, .07f, warm, (Spit ? .022f : .040f) * f), P("ember-b", .06f, Ground + .070f, -.05f, warm, (Spit ? .022f : .040f) * g), P("flame-back", .03f, Top + .055f, -.165f, new(1, .60f, .29f), .030f * f), P("flame-front", -.02f, Top - .005f, .175f, new(1, .58f, .27f), .020f * g), P("flame-side", .165f, Top + .045f, .03f, new(1, .58f, .27f), .024f * f),
            // The faces of those who sit around the fire throw a little of it back: food lit only from below looks dull.
            P("back", .10f, Top + .42f, .50f, Vector3.Lerp(new(.72f, .84f, 1), new(1, .86f, .74f), Math.Min(1, Strength * 2)), .050f + .075f * f + .11f * (1 - Strength)) };
        // Of the lamps along the wide kitchen only those burn that light something in the picture: each one costs time for every point of it. They fade as one goes by.
        if (MeatKitchen.Hunt) lights.AddRange(Hunt!()); else if (MeatKitchen.On && !MeatKitchen.Less.Contains("lights"))
        {
            void Lamp(string id, Vector3 at, Vector3 c, float power, float range) { float near = Seen is { } x ? Math.Clamp((1.15f - MathF.Abs(at.X - x)) / .40f, 0, 1) : 1; near *= near * (3 - 2 * near); if (near > .002f) lights.Add(RenderLight.Point(id, at, c, power * near, range)); }
            var h = MeatKitchen.Hearth; Lamp("hearth", new(h.X, Ground + .055f, h.Y + .060f), warm, .030f * g, 1.6f); Lamp("hearth-front", new(h.X - .02f, Ground + .150f, h.Y + .230f), new(1, .60f, .30f), .020f * f, 2); Lamp("lantern-box", new(MeatKitchen.Box.X + .10f, Top + .45f, MeatKitchen.Box.Y + .26f), new(1, .93f, .80f), .16f, 2); Lamp("lantern-tree", new(MeatKitchen.Tree.X + .42f, Ground + .55f, MeatKitchen.Tree.Y + .80f), new(1, .90f, .74f), MeatKitchen.Deer > 0 ? 7f : 1.5f, 4f); Lamp("lantern-guest", new(MeatKitchen.Guest.X - .22f, Ground + .60f, MeatKitchen.Guest.Y + .12f), new(1, .88f, .70f), 1.1f, 4f);
        }
        if (!Wild && soft.Pole is { } pole)
            for (int i = -1; i <= 1; i += 2)
                lights.Add(RenderLight.Point(i < 0 ? "pole-a" : "pole-b", pole.Coal + new Vector3(i * .28f, .105f, .03f), new(1, .46f, .16f), i < 0 ? .35f * f : .32f * g, 2.65f));
        if (AtBoard > .01f) lights.Add(P("board", -.34f, Top + .50f, .30f, new(1, .82f, .64f), .115f * AtBoard * (.92f + .08f * f) * Math.Max(.35f, Strength)));
        // A lantern hangs over the place where the cook works, whiter than the fire: under firelight alone green leaves are black and everything else is orange.
        if (AtBoard > 1.5f) lights.Add(RenderLight.Point("lantern", new(Middle.X - .625f, Top + .56f, Middle.Y + .46f), new(1, .93f, .80f), .38f, 4f));
        if (Torch.Power > 1e-5f) lights.Add(RenderLight.Point("torch", Torch.At, new(1, .55f, .22f), Torch.Power * flicker, 2.5f));
        if (b > .05f) lights.Add(RenderLight.Point("flare", center + new Vector3(0, .07f, 0), new(1, .52f, .18f), .045f * b, 1.6f)); return new(new RenderLighting(lights));
    }

    // ---- drawing ------------------------------------------------------------------------------------------------------
    private const int Rows = 9, Sparks = 70, Falling = 48;
    // The fixed terrace, extra lights and flame slots belong only to the old
    // hearth. Keep the cached flame indices stable while a wild rack comes and goes.
    internal bool HasPole => !Wild && soft.Pole != null;
    private static ReadOnlySpan<float> Fires => [-.565f, -.287f, -.095f, .083f, .269f, .534f];
    private static ReadOnlySpan<int> Tips => [4, 6, 3, 4, 5, 4];
    internal IEnumerable<(Vector3 At, float Tall, float Wide, float Strong, float Seed)> PoleFlames(MeatPole pole)
    {
        // One broad low sheet per log, then three to five licking tips.
        int i = 0;
        for (int j = 0; j < Fires.Length; j++)
        for (int k = 0; k < Tips[j]; k++, i++)
        {
            float phase = i * 1.63f + time * (3.3f + i % 4);
            float x = Fires[j] + (k == 0 ? 0 : (k - Tips[j] * .5f) * .041f + .014f * MathF.Sin(phase));
            float power = MeatPole.Fuel(Fires[j]) * (.72f + .26f * MathF.Sin(phase) + .12f * MathF.Sin(.61f * phase));
            var at = pole.Coal + new Vector3(x, -.024f + .009f * MathF.Cos(phase), .044f * MathF.Sin(i * 2.9f));
            float tall = k == 0 ? .061f + .051f * power : .067f + .222f * power * (.84f + .18f * MathF.Cos(i * 3.7f));
            float wide = k == 0 ? .108f + .036f * power : .027f + .026f * power;
            yield return (at, tall, wide, .45f + power * .48f, (i * 23 % 61) / 61f);
        }
    }
    private int Tongues => HasPole ? 58 : 32;
#if WEB
    private ForwardVertex[]? flameVertices;
    // Ribbons use strips of quads. Sparks and liquid use independent quads,
    // so their first index moves only when the number of ribbons changes.
    private readonly Dictionary<int, uint[]> flameIndices = [];
    private uint[] IndicesFor(int ribbons)
    {
        if (flameIndices.TryGetValue(ribbons, out var found)) return found;
        var indices = new uint[(ribbons * (Rows - 1) + Sparks + Falling) * 6];
        int at = 0;
        for (int n = 0; n < ribbons; n++)
            for (int row = 0; row < Rows - 1; row++)
            {
                uint i = (uint)((n * Rows + row) * 2);
                indices[at++] = i; indices[at++] = i + 1; indices[at++] = i + 3;
                indices[at++] = i; indices[at++] = i + 3; indices[at++] = i + 2;
            }
        for (int n = 0; n < Sparks + Falling; n++)
        {
            uint i = (uint)(ribbons * Rows * 2 + n * 4);
            indices[at++] = i; indices[at++] = i + 1; indices[at++] = i + 2;
            indices[at++] = i; indices[at++] = i + 2; indices[at++] = i + 3;
        }
        return flameIndices[ribbons] = indices;
    }
#else
    private uint[]? corners;
    private uint[] Corners => corners ??= [.. Enumerable.Range(0, Tongues).SelectMany(n => Enumerable.Range(0, Rows - 1).SelectMany(r => new[] { 0, 1, 3, 0, 3, 2 }.Select(k => (uint)(n * Rows * 2 + r * 2 + k)))), .. Enumerable.Range(0, Sparks + Falling).SelectMany(n => new[] { 0, 1, 2, 0, 2, 3 }.Select(k => (uint)(Tongues * Rows * 2 + n * 4 + k)))];
#endif
    /// <summary>All flames as bent ribbons that face the camera, far ones first, then the sparks.</summary>
    public ForwardMesh Mesh(Vector3 eye, string hash, MeatJuice juice)
    {
#if WEB
        int capacity = Tongues * Rows * 2 + (Sparks + Falling) * 4;
        if (flameVertices?.Length != capacity) flameVertices = new ForwardVertex[capacity];
        var v = flameVertices;
#else
        var v = new ForwardVertex[Tongues * Rows * 2 + (Sparks + Falling) * 4]; Array.Fill(v, new(eye - Vector3.UnitY, Vector3.UnitY, default));
#endif
        var list = new List<(float Far, Vector3 At, float Tall, float Wide, float Strong, float Seed)>();
        for (int n = 0; n < flames.Length; n++) { ref readonly var f = ref flames[n]; float t = f.Age / f.Life, s = Math.Min(1, 5 * t) * Math.Min(1, 3.5f * (1 - t)) * MathF.Sqrt(Strength); var at = new Vector3(f.At.X, Embers(f.At.X, f.At.Y) - .012f, f.At.Y); if (s > .02f) list.Add((Vector3.Distance(at, eye), at, f.Tall * (.15f + .85f * s) * (Spit ? 1.10f : 1), f.Wide * (Spit ? 1.35f : 1), s * .8f, f.Seed)); }
        for (int n = 0; n < flareCount; n++) { ref readonly var f = ref flares[n]; var at = f.At - new Vector3(0, .008f, 0); list.Add((Vector3.Distance(at, eye), at, .06f + .16f * f.Now, .010f + .011f * f.Now, Math.Min(1, f.Now * 2.2f), f.Seed)); }
        foreach (var e in Extra) if (list.Count < Tongues) list.Add((Vector3.Distance(e.At, eye), e.At, e.Tall, e.Wide, e.Strong, e.Seed));
        if (!Wild && soft.Pole is { } pole)
        {
            foreach (var f in PoleFlames(pole))
            {
                if (list.Count >= Tongues) break;
                // Keep the reach used by MeatPole.Near. Only the drawing breaks up the six groups:
                // low sheets between logs, narrow jets in the updraughts and a lull just right of centre.
                float x = f.At.X - pole.Centre.X;
                float draft = x < -.44f ? .74f : x < -.16f ? 1.14f : x < 0 ? .88f : x < .16f ? .58f : x < .43f ? 1f : .86f;
                bool sheet = f.Wide > .08f;
                float tall = sheet ? f.Tall * (1.30f - .26f * f.Seed) : Math.Min(.27f, f.Tall * draft * (.73f + .65f * f.Seed));
                float wide = f.Wide * (sheet ? .90f + .12f * f.Seed : 1.34f - .68f * f.Seed);
                list.Add((Vector3.Distance(f.At, eye), f.At, tall, wide, f.Strong, f.Seed));
            }
        }
        list.Sort((a, b) => b.Far.CompareTo(a.Far)); int count = 0; int clock = (int)(time * 60) & 2047;
        foreach (var (_, at, tall, wide, strong, seed) in list)
        {
            // The gas climbs until meat stops it, then runs along its underside and up beside it.
            var p = at; float free = Spit && !Wild ? Covered(at.X, at.Z) - at.Y : float.PositiveInfinity, step = (Spit && free < 1 ? Math.Min(tall, Math.Max(.03f, free)) : tall) / (Rows - 1); var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, eye - at)); float spread = 1, cut = 1;
            bool straight = Spit || (soft.Pole != null && at.Z < -1);
            float phase = time * (7 + seed * 4) + seed * 40;
            for (int r = 0; r < Rows; r++)
            {
                float t = r / (Rows - 1f);
                if (r > 0 && straight) p.Y += step;
                else if (r > 0)
                {
                    var away = Away(p.X, p.Z); float roof = Covered(p.X, p.Z); var way = Vector3.Normalize(new Vector3(away.X * .9f, 1, away.Y * .9f)); var to = p + way * step;
                    if (to.Y > roof - .002f && p.Y < roof + .03f) { var flat = away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : default; to = new(p.X + flat.X * step, Math.Min(p.Y, roof - .002f), p.Z + flat.Y * step); if (flat == default) cut *= .3f; spread = Math.Min(1.35f, spread + .1f); } p = to;
                }
                float sway = MathF.Sin(phase - t * 5) * .13f * t; var c = p + side * (sway * wide * 3); float q = Math.Clamp(strong * cut, 0, 1); var pack = new Vector3(1.2f * (q - .5f), 0, 0); pack.Z = MathF.Sqrt(1 - pack.X * pack.X);
                for (int k = 0; k < 2; k++) v[(count * Rows + r) * 2 + k] = new(c + side * ((k * 2 - 1) * wide * spread * 1.5f), pack, new(4 * (int)(seed * 63) + (k * 2 - 1), 4 * clock + t));
            }
            count++;
        }
#if WEB
        int sparkStart = count * Rows * 2, dropStart = sparkStart + sparkCount * 4;
#else
        int sparkStart = Tongues * Rows * 2, dropStart = sparkStart + Sparks * 4;
#endif
        for (int n = 0; n < sparkCount; n++)
        {
            ref readonly var s = ref sparks[n]; var face = Vector3.Normalize(eye - s.At); var run = s.Speed * .0075f; run -= face * Vector3.Dot(run, face);
            var cross = (run.LengthSquared() > 1e-9f ? Vector3.Normalize(Vector3.Cross(face, run)) : Vector3.UnitX) * (s.At.Z < -1 ? .00115f : .00056f);
            float fade = 1 - s.Age / s.Life; int i = sparkStart + n * 4; var pack = Vector3.Normalize(new Vector3(0, -.9f, .3f));
            v[i] = new(s.At - cross - run / 2, pack, new(-1, fade)); v[i + 1] = new(s.At + cross - run / 2, pack, new(1, fade)); v[i + 2] = new(s.At + cross + run / 2, pack, new(1, fade)); v[i + 3] = new(s.At - cross + run / 2, pack, new(-1, fade));
        }
        // Drops on their way down: the eye sees a short bright streak, as long as the drop falls in a sixtieth of a second.
        // Liquid is drawn as such: a ball with a neck or a tail, on a quad that faces the eye. The shader makes the round body from the profile; tail and length are in radii.
        int fall = 0; void Liquid(Vector3 at, float radius, Vector3 down, float tail, float length, bool held)
        {
            if (fall >= Falling) return; var face = Vector3.Normalize(eye - at); var along = down - face * Vector3.Dot(down, face); if (along.LengthSquared() < 1e-4f) along = Vector3.Cross(face, Vector3.UnitX); along = Vector3.Normalize(along); tail = Math.Clamp(tail, 0, 8); length = Math.Clamp(length, .7f, 3.4f);
            float half = held ? 1.75f : 1.1f; var cross = Vector3.Normalize(Vector3.Cross(face, along)) * (radius * half); along *= radius; int i = dropStart + fall++ * 4; float top = held ? .15f : length + tail + .1f, end = held ? tail + .1f : length + .1f, side = held ? 4 : 0; var pack = Vector3.Normalize(new Vector3(1, -1 - (length - .7f) * .25f, tail * .075f));
            v[i] = new(at - cross - along * top, pack, new(side - half, -top)); v[i + 1] = new(at + cross - along * top, pack, new(side + half, -top)); v[i + 2] = new(at + cross + along * end, pack, new(side + half, end)); v[i + 3] = new(at - cross + along * end, pack, new(side - half, end));
        }
        static float Read(float r) => Math.Min(.0050f, 1.2f * (r + Math.Max(0, .0026f - r) * .40f)); // a little larger than life, small ones more so; under a whole leg much juice meets in one place, but no drop hangs together beyond a centimetre
        if (soft.Pole is { } shaft)
            foreach (var l in shaft.Loads)
                if (l.Prepared && l.Heat.Bulb > 0)
                    Liquid(l.Heat.Outlet, l.Heat.Bulb, -Vector3.UnitY, l.Heat.Neck, 1, true);
        juice.Falling((at, speed, radius, age, own) =>
        {
            // The torn thread runs into the ball, which goes on wobbling between flat and long. The thread leaves two or three far smaller drops. The faster, the longer the streak that an eye or a camera sees.
            if (at.Z >= -1 || soft.Pole == null) radius = Read(radius); float quick = speed.Length(), wobble = .26f * MathF.Exp(-age * 9) * MathF.Cos(age * 95), streak = quick / 260 / 2 / radius; Liquid(at, radius, -Vector3.UnitY, 2.2f * MathF.Max(0, 1 - age / .045f), 1 + wobble + streak, false);
            for (int k = 0; k < (own % 5 == 0 ? 0 : 1 + own / 5 % 2); k++) { float luck = MathF.Abs(MathF.Sin(own * 7.13f + k * 2.7f)), small = radius * (k == 0 ? .20f + .16f * luck : .12f + .06f * luck), back = radius * (2.0f + 1.9f * luck + 2.8f * k) * Math.Min(1, .4f + age * 14) + .25f * age * (.05f + .03f * k); if (age > .012f) Liquid(at + new Vector3(0, back, 0), small, -Vector3.UnitY, 0, 1 + Math.Min(1.6f, quick / 260 / 2 / small), false); }
        });
        juice.Hanging((at, radius, deep) => { radius = Read(radius); Liquid(at + Vector3.UnitY * .0006f + Vector3.Normalize(eye - at) * (radius * .4f), radius, -Vector3.UnitY, deep, 1, true); });
#if WEB
        return new ForwardMesh("flames", v, IndicesFor(count), hash, "MeatFire")
            { Active = (dropStart + fall * 4, (count * (Rows - 1) + sparkCount + fall) * 6) };
#else
        return new ForwardMesh("flames", v, Corners, hash, "MeatFire");
#endif
    }

    internal MeatCamp Camp { get; }
    /// <summary>What burns, drawn as it is now.</summary>
    internal ForwardMesh Bed(string hash) => Camp.Bed(hash, beat, at => { float glow = 0; for (int n = 0; n < flareCount; n++) glow += flares[n].Now * MathF.Exp(-Vector3.DistanceSquared(flares[n].At, at) / .0006f); return glow; }, time);

    internal const string Fast = """
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        """;
    public static readonly string FlameGlsl = """
        varying vec2 vUv;
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        uniform sampler2D opaqueViewDepth;
        uniform sampler2D opaqueColor;
        varying vec3 vViewDirection;
        """ + "\n" + Fast + "\n" + Mirror + "\n" + """
        // A soft maximum: two bodies of liquid that touch run into one another without an edge.
        float join(float a, float b, float k) { float h = max(k - abs(a - b), 0.0) / k; return max(a, b) + h * h * k * 0.25; }
        // Half the width, in radii, at a depth y. Hanging: the wide foot on the wet skin, a neck that thins as it is drawn out, the bag below. Falling: a ball, at first with the rest of its thread above.
        float profile(float y, float tall, float tail, bool held) {
            if (held) {
                float c = tail - 1.0, bag = sqrt(max(0.0, 1.0 - (y - c) * (y - c))), out2 = max(0.0, tail - 1.9), thin = 0.86 / (1.0 + 1.7 * out2 * sqrt(out2) + 0.6 * out2);
                float neck = (thin + (0.95 - 0.35 * thin) * exp(-max(y, 0.0) / (0.30 + 0.10 * out2))) * (1.0 - smoothstep(c - 0.2, c + 0.35, y)); // Above, the bag tapers into the neck: a pear, later a tear.
                float pear = (1.0 - smoothstep(c - 0.85, c - 0.05, y)) * 0.70 * exp(-max(0.0, c - y - 0.70) * 1.9); neck = max(neck, pear); return y > tail ? 0.0 : join(bag, neck, 0.90) * smoothstep(0.0, 0.06, tail - y + 0.03);
            }
            float ball = sqrt(max(0.0, 1.0 - y * y / (tall * tall))), up = -y, top = tall + tail; if (tail < 0.02) { return ball; }
            return join(ball, 0.16 * smoothstep(0.0, 0.5, top - up) * step(0.0, up), 0.30 * step(0.0, up) + 0.001);
        }
        void main() {
            vec3 n = normalize(vNormal); gl_FragColor = vec4(0.0);
            if (n.x > 0.3 && n.y < -0.5) {
                bool held = vUv.x > 2.0; float x = held ? vUv.x - 4.0 : vUv.x, y = vUv.y, tail = n.z / n.x / 0.075, tall = 0.7 + (-n.y / n.x - 1.0) * 4.0, w = profile(y, tall, tail, held), r = abs(x) / max(w, 0.001);
                if (w > 0.01 && r < 1.0) {
                    float slope = clamp((profile(y + 0.04, tall, tail, held) - profile(y - 0.04, tall, tail, held)) / 0.08, -5.0, 5.0), z = w * sqrt(max(0.0, 1.0 - r * r)), streak = held ? 0.0 : max(0.0, tall - 1.25);
                    // The body of the drop in the world: v points to the eye.
                    vec3 v = normalize(vViewDirection), up = normalize(vec3(0.0, 1.0, 0.0) - v * v.y), right = cross(up, v), s = normalize(vec3(x, -w * slope, z + 0.02)), front = right * s.x - up * s.y + v * s.z;
                    // A clear ball turns the picture behind it upside down and gathers it. Several samples: melted fat is a little cloudy, and nothing in so small a drop has a hard border.
                    float nv = clamp(dot(front, v), 0.0, 1.0), fresnel = 0.035 + 0.965 * pow(1.0 - nv, 5.0), path = 2.0 * z; vec2 bend = -vec2(x, w * slope * 0.6) / max(w, 0.05) * (0.35 + 0.65 * r * r) * vec2(0.030, 0.053) * min(w, 1.0); vec3 behind = vec3(0.0);
                    for (int k = 0; k < 5; k++) { vec2 aside = k == 0 ? vec2(0.0) : vec2(k < 3 ? 1.0 : -1.0, k == 1 || k == 3 ? 1.0 : -1.0) * vec2(0.006, 0.010); behind += min(textureLod(opaqueColor, clamp(vScreenUv + bend + aside, vec2(0.002), vec2(0.998)), 0.0).rgb, vec3(1.5)) * 0.2; }
                    // The fire below lights the drop from within: strongest near the rim that faces away from it, upside down like all the rest, and a little everywhere.
                    float warm = vWorldPosition.z < -1.0 ? 0.98 : smoothstep(0.45, 0.16, distance(vWorldPosition, vec3(0.425, -0.10, 0.0))), rise = dot(s, vec3(0.0, -1.0, 0.0)), flicker = 0.8 + 0.4 * fast(vWorldPosition * 45.0);
                    vec3 glow = vec3(1.15, 0.36, 0.045) * warm * flicker * (0.10 + 0.42 * smoothstep(-0.2, 0.95, -rise) * (1.0 - 0.6 * nv) + 0.55 * smoothstep(0.35, 1.0, rise) * (1.0 - 0.5 * nv));
                    vec3 amber = exp(-path * vec3(0.04, 0.26, 0.80)), shine = min(mirror(reflect(-v, front), 0.0), vec3(1.2)) * min(fresnel, 0.45);
                    // Two small gleams: the fire's brightest place, and the pale sky.
                    vec3 bounce = reflect(-v, front); shine += vec3(5.5, 5.0, 4.2) * smoothstep(0.965, 0.995, dot(bounce, normalize(-right * 0.50 + up * 0.66 + v * 0.56))) + vec3(1.5, 0.72, 0.22) * smoothstep(0.86, 0.99, dot(bounce, normalize(right * 0.30 - up * 0.80 + v * 0.52)));
                    vec3 light = (behind * 1.2 * amber + glow) * (1.0 - 0.55 * smoothstep(0.62, 0.97, r)) + shine; // seen through its edge, a drop is dark
                    // At speed the picture smears along the fall and lets the background through.
                    float cover = (1.0 - smoothstep(0.86, 1.0, r)) / (1.0 + 1.1 * streak) * mix(1.0, smoothstep(0.0, 0.45, 1.0 - abs(y) / (tall + tail)), min(1.0, 2.0 * streak));
                    if (held) { cover *= smoothstep(-0.12, 0.30, y); } gl_FragColor = vec4(light, 0.95 * cover);
                }
            }
            else if (n.y < -0.5) {
                // The spark is hottest as it leaves the wood, then cools to a dull red.
                float x = 1.0 - abs(vUv.x), t = clamp(vUv.y, 0.0, 1.0);
                gl_FragColor = vec4(mix(vec3(1.3, 0.14, 0.008), vec3(4.6, 1.8, 0.34), x * t), smoothstep(0.0, 1.0, x) * t);
            }
            else {
                float whole = floor(vUv.x / 4.0 + 0.5), seed = whole / 64.0, x = vUv.x - 4.0 * whole, beat = floor(vUv.y / 4.0) / 2048.0, t = clamp(vUv.y - 4.0 * floor(vUv.y / 4.0), 0.0, 1.0), strong = clamp(n.x / 1.2 + 0.5, 0.0, 1.0);
                // The slow eddies bend the whole plume. All layers rise by whole noise periods per clock cycle.
                vec3 at = vec3(vWorldPosition.x * 62.0 + seed * 9.0, vWorldPosition.y * 26.0 - 768.0 * beat, vWorldPosition.z * 62.0);
                float slow = fast(at * vec3(0.43, 0.3333333, 0.43)), wave = fast(at), small = fast(at * vec3(2.2, 2.0, 2.2) + 7.0), thread = 0.5;
                if (vViewDepth < 2.4) thread += (fast(at * vec3(4.5, 2.0, 4.5) + 3.0) - 0.5) * (1.0 - smoothstep(1.3, 2.4, vViewDepth));
                float bend = (slow - 0.5) * 1.85 + (seed - 0.5) * 0.58;
                float across = x * 1.5 + bend * smoothstep(0.05, 0.90, t);
                float width = (1.10 - 0.96 * t) * sqrt(min(1.0, 0.16 + 4.9 * t)), core = 1.0 - abs(across) / width;
                // Thin the flame at the troughs in the rising wave so the bright tips can break free.
                float gap = smoothstep(0.38, 0.91, t) * (1.26 - 1.14 * wave);
                float body = core + 1.5 * (0.58 * wave + 0.28 * small + 0.14 * thread - 0.5) - 0.29 * t - 0.82 * (1.0 - strong) - gap;
                float heat = smoothstep(0.02, 0.90, body);
                float behind = textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth;
                float alpha = smoothstep(0.0, 0.26, body) * clamp(behind / 0.010 + 0.15, 0.0, 1.0) * smoothstep(0.0, 0.21, t);
                alpha *= (1.0 - smoothstep(0.87, 1.0, t)) * (1.0 - smoothstep(0.86, 1.0, abs(x)));
                if (alpha > 0.004) {
                    vec3 color = mix(vec3(0.98, 0.062, 0.004), vec3(2.1, 0.46, 0.028), heat);
                    float gold = smoothstep(0.53, 0.98, heat) * (1.0 - 0.82 * t);
                    color = mix(color, vec3(3.6, 1.50, 0.29), gold) * (0.55 + 0.66 * thread + 0.18 * small);
                    gl_FragColor = vec4(color, alpha * (0.13 + 0.46 * heat) * (1.0 - 0.33 * t));
                }
            }
        }
        """;
    /// <summary>What a wet surface mirrors at night beside the fire. Takes the place of the kitchen.</summary>
    public const string Mirror = """
        vec3 mirror(vec3 d, float lamp) {
            vec3 c = mix(vec3(0.010, 0.010, 0.013), vec3(0.028, 0.034, 0.050), clamp(d.y * 0.8 + 0.35, 0.0, 1.0));
            float back = max(0.0, dot(d, vec3(-0.3029, 0.5426, -0.7835))), moon = max(0.0, dot(d, vec3(-0.6272, 0.7108, -0.3178))), low = exp(-pow((d.y - 0.10) / 0.30, 2.0));
            // The bed of embers fills the view below meat on the grill, but is one patch in one direction for meat held up to the mouth.
            vec3 way = vec3(0.425, -0.150, 0.0) - vWorldPosition; float far = max(length(way), 0.02), size = 0.16 / far, edge = 1.0 / sqrt(1.0 + size * size), seen = smoothstep(edge - 0.30, edge + 0.08, dot(d, way / far)), near = smoothstep(0.35, 1.0, size);
            c += vec3(2.6, 0.95, 0.20) * low * near * (0.55 + 0.45 * sin(d.x * 7.0 + 1.0) * sin(d.z * 6.0)) + vec3(3.4, 0.95, 0.14) * seen * mix(1.0, smoothstep(0.1, -0.5, d.y), near);
            c += lamp * (vec3(1.0, 0.74, 0.42) * 40.0 * pow(back, 900.0) + vec3(1.0, 0.50, 0.17) * (3.0 * pow(back, 70.0) + 0.8 * pow(back, 9.0)));
            return c + vec3(0.62, 0.74, 1.0) * (14.0 * pow(moon, 600.0) + 0.8 * pow(moon, 40.0));
        }
        """;
}
