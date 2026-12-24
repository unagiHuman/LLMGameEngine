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
    public MeatFire(MeatSoft soft) { this.soft = soft; Middle = soft.PlateMiddle; Half = soft.PlateHalf; Top = soft.PlateTop; Ground = Top - Deep; Camp = new(this); var r = new Random(7); for (int n = 0; n < flames.Length; n++) flames[n] = Fresh(r, n); }

    /// <summary>Height of the embers. The bed is a flat heap.</summary>
    public float Embers(float x, float z) { float a = (x - Middle.X) / .125f, b = (z - Middle.Y) / .150f; return Ground + .042f * Math.Max(0, 1 - MathF.Pow(a * a + b * b, 1.4f)); }
    public bool Over(Vector3 p) { float a = (p.X - Middle.X) / .140f, b = (p.Z - Middle.Y) / .165f; return a * a + b * b < 1; }

    // ---- heat ------------------------------------------------------------------------------------------------------
    /// <summary>How much of the embers a face sees, 0..1.5, and how firmly a bar presses on it, 0..1.</summary>
    internal (float Glow, float Press) At(Vector3 p, Vector3 way)
    {
        float up = p.Y - Top, x = MathF.Abs(p.X - Middle.X) / Half.X, z = MathF.Abs(p.Z - Middle.Y) / Half.Y; if (up > Reach || up < -.1f || x > 1.15f || z > 1.15f) return default;
        float sees = Math.Clamp(.36f - .64f * way.Y, 0, 1), far = .085f / (.085f + Math.Max(0, up)), edge = Math.Clamp((1.15f - Math.Max(x, z)) / .35f, 0, 1), blaze = 0;
        for (int n = 0; n < flareCount; n++) { ref readonly var f = ref flares[n]; float dx = p.X - f.At.X, dz = p.Z - f.At.Z; blaze += f.Now * MathF.Exp(-(dx * dx + dz * dz) / (.022f * .022f)); }
        float off = MathF.Abs(MathF.IEEERemainder(p.X - Middle.X - Pitch / 2, Pitch)); /* a stick below the meat keeps the glow off it */ if (way.Y < -.3f && up < .02f) sees *= 1 - .75f * Math.Clamp((Shade - off) / .002f, 0, 1) * (1 - up / .02f); return (Strength * sees * far * edge * (1 + Math.Min(.8f, .6f * blaze)), way.Y < -.3f ? Strength * MathF.Exp(-Math.Max(0, up - .0006f) / .0011f) * Math.Clamp((Bar - off) / .001f + .5f, 0, 1) : 0);
    }

    // ---- what falls in -----------------------------------------------------------------------------------------------
    private struct Flare { public Vector3 At; public float Age, Fuel, Now, Seed; }
    private struct Spark { public Vector3 At, Speed; public float Age, Life; }
    private struct Flame { public Vector2 At; public float Age, Life, Tall, Wide, Seed; }
    private readonly Flare[] flares = new Flare[14]; private int flareCount; private readonly Spark[] sparks = new Spark[70]; private int sparkCount; private readonly Flame[] flames = new Flame[13]; private float time, sparkDue;
    /// <summary>0 = not lit, 1 = burnt down to a good bed of embers.</summary>
    public float Strength { get; set; } = 1;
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

    internal void Drop(Vector3 at, float grams)
    {
        Drops++; Burnt += grams; at.Y = Embers(at.X, at.Z); if (Strength < .3f) return; Heard.Add(grams); Fumes.Add((at + new Vector3(0, .006f, 0), Math.Min(1, .35f + grams * 16))); float fuel = .15f + 8f * grams;
        int near = -1; float best = .024f * .024f; for (int n = 0; n < flareCount; n++) { float d = Vector3.DistanceSquared(flares[n].At, at); if (d < best) { best = d; near = n; } }
        if (near >= 0) { flares[near].Fuel = Math.Min(1.3f, flares[near].Fuel + fuel); flares[near].At = Vector3.Lerp(flares[near].At, at, .3f); }
        else if (flareCount < flares.Length) flares[flareCount++] = new() { At = at, Fuel = fuel, Seed = random.NextSingle() };
        for (int n = 0, many = 1 + (int)(grams * 90); n < many; n++) Throw(at);
    }
    private void Throw(Vector3 at) { if (sparkCount < sparks.Length) sparks[sparkCount++] = new() { At = at + new Vector3(0, .004f, 0), Speed = new(R(-.13f, .13f), R(.35f, .95f), R(-.13f, .13f)), Life = R(.35f, 1.1f) }; }
    private float R(float lo, float hi) => lo + (hi - lo) * random.NextSingle();
    private Flame Fresh(Random r, int n) { float a = n * 2.4f + r.NextSingle(), far = MathF.Sqrt((n + .5f) / flames.Length); return new() { At = Middle + new Vector2(MathF.Cos(a) * .112f, MathF.Sin(a) * .135f) * far, Life = .9f + 1.6f * r.NextSingle(), Age = r.NextSingle(), Tall = .05f + .06f * r.NextSingle(), Wide = .012f + .010f * r.NextSingle(), Seed = r.NextSingle() }; }

    /// <summary>One step of the fire, in real time.</summary>
    public void Step(float dt)
    {
        time += dt; if (Heard.Count > 60) Heard.Clear(); if (++beat % 4 == 1) Look(); int left = 0;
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
        sparkCount = left; sparkDue -= dt; if (sparkDue < 0 && Strength > .5f) { sparkDue = R(.10f, .7f); float a = R(0, MathF.Tau), far = R(0, .1f); Throw(new(Middle.X + MathF.Cos(a) * far, Ground + .035f, Middle.Y + MathF.Sin(a) * far)); }
        for (int n = 0; n < flames.Length; n++) { ref var f = ref flames[n]; f.Age += dt; if (f.Age < f.Life) continue; float a = R(0, MathF.Tau), far = MathF.Sqrt(R(.05f, 1)); f = new() { At = Middle + new Vector2(MathF.Cos(a) * .112f, MathF.Sin(a) * .135f) * far, Life = R(.7f, 2.2f), Tall = R(.05f, .125f), Wide = R(.011f, .023f), Seed = random.NextSingle() }; }
    }

    // ---- where the meat is in the way ----------------------------------------------------------------------------------
    private const int Nx = 32, Nz = 36; private const float Cell = .01f; private readonly float[] cover = new float[Nx * Nz], thin = new float[Nx * Nz]; private int beat;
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
    public ForwardSceneLighting Lights()
    {
        float f = Flicker * Strength, g = (2 - Flicker) * Strength, b = Math.Min(3, Blaze); var warm = new Vector3(1, .55f, .25f); var center = Vector3.Zero; float all = .001f; for (int n = 0; n < flareCount; n++) { center += flares[n].At * flares[n].Now; all += flares[n].Now; } center /= all;
        RenderLight P(string id, float x, float y, float z, Vector3 c, float power) => RenderLight.Point(id, new(Middle.X + x, y, Middle.Y + z), c, power, 3.5f);
        var lights = new List<RenderLight> { P("ember-a", -.055f, Ground + .070f, .07f, warm, .040f * f), P("ember-b", .06f, Ground + .070f, -.05f, warm, .040f * g), P("flame-back", .03f, Top + .055f, -.165f, new(1, .60f, .29f), .030f * f), P("flame-front", -.02f, Top - .005f, .175f, new(1, .58f, .27f), .020f * g), P("flame-side", .165f, Top + .045f, .03f, new(1, .58f, .27f), .024f * f),
            // The faces of those who sit around the fire throw a little of it back: food lit only from below looks dull.
            P("back", .10f, Top + .42f, .50f, Vector3.Lerp(new(.72f, .84f, 1), new(1, .86f, .74f), Math.Min(1, Strength * 2)), .050f + .075f * f + .11f * (1 - Strength)) };
        if (Torch.Power > 1e-5f) lights.Add(RenderLight.Point("torch", Torch.At, new(1, .55f, .22f), Torch.Power * Flicker, 2.5f));
        if (b > .05f) lights.Add(RenderLight.Point("flare", center + new Vector3(0, .07f, 0), new(1, .52f, .18f), .045f * b, 1.6f)); return new(new RenderLighting(lights));
    }

    // ---- drawing ------------------------------------------------------------------------------------------------------
    private const int Rows = 9, Tongues = 13 + 14 + 5, Sparks = 70, Falling = 48;
    private static readonly uint[] Corners = [.. Enumerable.Range(0, Tongues).SelectMany(n => Enumerable.Range(0, Rows - 1).SelectMany(r => new[] { 0, 1, 3, 0, 3, 2 }.Select(k => (uint)(n * Rows * 2 + r * 2 + k)))), .. Enumerable.Range(0, Sparks + Falling).SelectMany(n => new[] { 0, 1, 2, 0, 2, 3 }.Select(k => (uint)(Tongues * Rows * 2 + n * 4 + k)))];
    /// <summary>All flames as bent ribbons that face the camera, far ones first, then the sparks.</summary>
    public ForwardMesh Mesh(Vector3 eye, string hash, MeatJuice juice)
    {
        var v = new ForwardVertex[Tongues * Rows * 2 + (Sparks + Falling) * 4]; Array.Fill(v, new(eye - Vector3.UnitY, Vector3.UnitY, default)); var list = new List<(float Far, Vector3 At, float Tall, float Wide, float Strong, float Seed)>();
        for (int n = 0; n < flames.Length; n++) { ref readonly var f = ref flames[n]; float t = f.Age / f.Life, s = Math.Min(1, 5 * t) * Math.Min(1, 3.5f * (1 - t)) * MathF.Sqrt(Strength); var at = new Vector3(f.At.X, Embers(f.At.X, f.At.Y) - .012f, f.At.Y); if (s > .02f) list.Add((Vector3.Distance(at, eye), at, f.Tall * (.15f + .85f * s), f.Wide, s * .8f, f.Seed)); }
        for (int n = 0; n < flareCount; n++) { ref readonly var f = ref flares[n]; var at = f.At - new Vector3(0, .008f, 0); list.Add((Vector3.Distance(at, eye), at, .06f + .16f * f.Now, .010f + .011f * f.Now, Math.Min(1, f.Now * 2.2f), f.Seed)); }
        foreach (var e in Extra) if (list.Count < Tongues) list.Add((Vector3.Distance(e.At, eye), e.At, e.Tall, e.Wide, e.Strong, e.Seed));
        list.Sort((a, b) => b.Far.CompareTo(a.Far)); int count = 0; int clock = (int)(time * 60) & 2047;
        foreach (var (_, at, tall, wide, strong, seed) in list)
        {
            // The gas climbs until meat stops it, then runs along its underside and up beside it.
            var p = at; float step = tall / (Rows - 1); var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, eye - at)); float spread = 1, cut = 1;
            for (int r = 0; r < Rows; r++)
            {
                float t = r / (Rows - 1f); if (r > 0)
                {
                    var away = Away(p.X, p.Z); float roof = Covered(p.X, p.Z); var way = new Vector3(away.X * .9f, 1, away.Y * .9f); way = Vector3.Normalize(way); var to = p + way * step;
                    if (to.Y > roof - .002f && p.Y < roof + .03f) { var flat = away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : default; to = new(p.X + flat.X * step, Math.Min(p.Y, roof - .002f), p.Z + flat.Y * step); if (flat == default) cut *= .3f; spread = Math.Min(1.35f, spread + .1f); } p = to;
                }
                float sway = MathF.Sin(time * 9 + seed * 40 - t * 5) * .10f * t; var c = p + side * (sway * wide * 3); float q = Math.Clamp(strong * cut, 0, 1); var pack = new Vector3(1.2f * (q - .5f), 0, 0); pack.Z = MathF.Sqrt(1 - pack.X * pack.X);
                for (int k = 0; k < 2; k++) v[(count * Rows + r) * 2 + k] = new(c + side * ((k * 2 - 1) * wide * spread * 1.5f), pack, new(4 * (int)(seed * 63) + (k * 2 - 1), 4 * clock + t));
            }
            count++;
        }
        for (int n = 0; n < sparkCount; n++)
        {
            ref readonly var s = ref sparks[n]; var face = Vector3.Normalize(eye - s.At); var run = s.Speed * .010f; run -= face * Vector3.Dot(run, face); var cross = run.LengthSquared() > 1e-9f ? Vector3.Normalize(Vector3.Cross(face, run)) * .0004f : Vector3.UnitX * .0004f; float fade = Math.Clamp((1 - s.Age / s.Life) * 2, 0, 1); int i = Tongues * Rows * 2 + n * 4; var pack = Vector3.Normalize(new Vector3(0, -.9f, .3f));
            v[i] = new(s.At - cross - run / 2, pack, new(-1, fade)); v[i + 1] = new(s.At + cross - run / 2, pack, new(1, fade)); v[i + 2] = new(s.At + cross + run / 2, pack, new(1, fade)); v[i + 3] = new(s.At - cross + run / 2, pack, new(-1, fade));
        }
        // Drops on their way down: the eye sees a short bright streak, as long as the drop falls in a sixtieth of a second.
        // Liquid is drawn as such: a ball with a neck or a tail, on a quad that faces the eye. The shader makes the round body from the profile; tail and length are in radii.
        int fall = 0; void Liquid(Vector3 at, float radius, Vector3 down, float tail, float length, bool held)
        {
            if (fall >= Falling) return; var face = Vector3.Normalize(eye - at); var along = down - face * Vector3.Dot(down, face); if (along.LengthSquared() < 1e-4f) along = Vector3.Cross(face, Vector3.UnitX); along = Vector3.Normalize(along); tail = Math.Clamp(tail, 0, 8); length = Math.Clamp(length, .7f, 2.7f);
            var cross = Vector3.Normalize(Vector3.Cross(face, along)) * (radius * 1.1f); along *= radius; int i = Tongues * Rows * 2 + (Sparks + fall++) * 4; float top = length + tail + .1f, end = length + .1f, side = held ? 4 : 0; var pack = Vector3.Normalize(new Vector3(1, -1 - (length - .7f) * .25f, tail * .075f));
            v[i] = new(at - cross - along * top, pack, new(side - 1.1f, -top)); v[i + 1] = new(at + cross - along * top, pack, new(side + 1.1f, -top)); v[i + 2] = new(at + cross + along * end, pack, new(side + 1.1f, end)); v[i + 3] = new(at - cross + along * end, pack, new(side - 1.1f, end));
        }
        const float Seen = 1.12f; // drawn a little larger than life, to be read from the player's distance
        juice.Falling((at, speed, radius, age, own) =>
        {
            // The torn neck snaps back into the ball, which goes on wobbling; now and then a small drop from the neck follows.
            radius *= Seen; float quick = speed.Length(), wobble = .24f * MathF.Exp(-age * 7) * MathF.Cos(age * 120), blur = quick / 260 / 2 / radius; var down = quick > .01f ? speed / quick : -Vector3.UnitY; Liquid(at, radius, down, 2.6f * MathF.Max(0, 1 - age / .07f), 1 + wobble + blur, false);
            if ((own & 1) == 0 && age > .02f) { float small = radius * (.30f + .02f * (own >> 1 & 7)); Liquid(at - down * (radius * (3.4f + 9 * age)), small, down, 0, 1 + wobble * .5f + Math.Min(1.2f, blur * 2), false); }
        });
        juice.Hanging((at, radius, down, sag) => { radius *= Seen * (.55f + .45f * down); float low = radius * (1.7f * down - .8f) + sag * Seen; Liquid(at - Vector3.UnitY * low + Vector3.Normalize(eye - at) * (radius * .4f), radius, -Vector3.UnitY, Math.Max(0, low / radius - .75f), 1 + .10f * down, true); });
        return new ForwardMesh("flames", v, Corners, hash, "MeatFire");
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
        """ + "\n" + Fast + "\n" + """
        // Half the width of a drop at height y, downward, in radii: a ball, and above it a neck that is thin in the middle and wide where it holds on, or a tail that ends in a point.
        float profile(float y, float tall, float tail, float grip) {
            float ball = sqrt(max(0.0, 1.0 - y * y / (tall * tall))), up = -y, top = tall + tail; if (up < 0.0 || tail < 0.02) { return ball; }
            float neck = mix(0.30 * max(0.0, 1.0 - up / top), 0.42 / (1.0 + 0.75 * tail) + 0.45 * exp((up - top) * 1.8), grip) * step(up, top);
            // The ball runs into its neck without a corner, like a pear.
            float high = 1.15 + 0.75 * min(1.0, 0.6 * tail), bell = up < high * tall ? 0.5 + 0.5 * cos(3.14159 * up / (high * tall)) : 0.0; return mix(ball, neck + (1.0 - min(neck, 1.0)) * bell, smoothstep(0.0, 0.8, tail));
        }
        void main() {
            vec3 n = normalize(vNormal); gl_FragColor = vec4(0.0);
            if (n.x > 0.3 && n.y < -0.5) {
                bool held = vUv.x > 2.0; float x = held ? vUv.x - 4.0 : vUv.x, y = vUv.y, tail = n.z / n.x / 0.075, tall = 0.7 + (-n.y / n.x - 1.0) * 4.0, grip = held ? 1.0 : 0.0;
                float w = profile(y, tall, tail, grip), slope = clamp((profile(y + 0.03, tall, tail, grip) - profile(y - 0.03, tall, tail, grip)) / 0.06, -6.0, 6.0), r = abs(x) / max(w, 0.001);
                if (w > 0.01 && r < 1.0) {
                    float z = w * sqrt(max(0.0, 1.0 - r * r)); vec3 s = normalize(vec3(x, -w * slope, z + 0.02)); float rim = 1.0 - s.z;
                    // A drop is a strong lens: what lies behind appears in it upside down and squeezed. Fat takes the blue out of it.
                    vec2 bend = s.xy * vec2(0.050, 0.089) * (0.35 + 1.4 * dot(s.xy, s.xy)); vec3 through = min(textureLod(opaqueColor, clamp(vScreenUv - bend, vec2(0.002), vec2(0.998)), 0.0).rgb, vec3(4.0)) * mix(vec3(1.0), vec3(0.95, 0.62, 0.24), clamp(0.35 + 0.65 * z, 0.0, 1.0));
                    through *= 1.0 - 0.80 * smoothstep(0.45, 0.95, rim);
                    // The fire is not in that picture: upside down in the drop it stands as bright tongues in the upper half, with a clear dark belt below them.
                    float fire = mix(0.10, 1.0, smoothstep(0.45, 0.18, distance(vWorldPosition, vec3(0.425, -0.10, 0.0)))), fresnel = 0.03 + 0.97 * pow(rim, 5.0);
                    float ragged = fast(vec3(s.x * 4.5, s.y * 1.6, 3.0) + vWorldPosition * 90.0), tongue = smoothstep(0.00, 0.40, -s.y - 0.60 * ragged - 0.45 * s.x * s.x + 0.06) * (1.0 - smoothstep(0.42, 0.72, rim));
                    vec3 light = mix(vec3(0.85, 0.20, 0.015), vec3(2.0, 1.02, 0.26), tongue * tongue) * tongue * fire;
                    // Light that entered above leaves as a thin crescent at the lower edge; the sky edges the shoulder.
                    float crescent = smoothstep(0.30, 0.48, rim) * (1.0 - smoothstep(0.62, 0.86, rim)) * smoothstep(0.35, 0.85, s.y); light += vec3(2.2, 0.95, 0.22) * crescent * mix(0.35, 1.0, fire) + vec3(0.30, 0.36, 0.46) * fresnel * smoothstep(0.0, -0.7, s.y) + vec3(0.012, 0.005, 0.001);
                    light += vec3(7.0, 6.2, 5.0) * smoothstep(0.986, 0.996, dot(s, normalize(vec3(-0.40, -0.46, 0.79))));
                    float fade = held ? smoothstep(-tall - tail, -tall - tail + 0.35, y) : 1.0; float solid = clamp(0.42 + 0.60 * smoothstep(0.10, 0.60, rim) + 0.6 * max(light.r, light.b), 0.0, 0.97); gl_FragColor = vec4(through + light, solid * fade * (1.0 - smoothstep(0.90, 1.0, r)));
                }
            }
            else if (n.y < -0.5) { float x = clamp(1.0 - abs(vUv.x), 0.0, 1.0); float t = clamp(vUv.y, 0.0, 1.0); gl_FragColor = vec4(mix(vec3(1.6, 0.42, 0.05), vec3(5.0, 2.2, 0.55), x * x * t), pow(x, 3.0) * t * t * (1.0 - smoothstep(0.80, 1.0, t))); }
            else {
                float whole = floor(vUv.x / 4.0 + 0.5), seed = whole / 64.0, x = vUv.x - 4.0 * whole, beat = floor(vUv.y / 4.0) / 2048.0, t = clamp(vUv.y - 4.0 * floor(vUv.y / 4.0), 0.0, 1.0), strong = clamp(n.x / 1.2 + 0.5, 0.0, 1.0);
                // The pattern rises about a metre a second and stretches with the gas.
                vec3 at = vec3(vWorldPosition.x * 62.0 + seed * 9.0, vWorldPosition.y * 26.0 - 768.0 * beat, vWorldPosition.z * 62.0);
                float slow = fast(at * vec3(0.5, 0.5, 0.5)), wave = fast(at), small = fast(at * vec3(2.2, 2.0, 2.2) + 7.0), thread = fast(at * vec3(4.5, 2.0, 4.5) + 3.0);
                x = x * 1.5 + (slow - 0.5) * 1.9 * smoothstep(0.05, 0.8, t);
                float width = 0.95 * pow(clamp(t * 5.0 + 0.12, 0.0, 1.0), 0.5) * pow(1.0 - t, 0.62), core = 1.0 - abs(x) / max(width, 0.02);
                float body = core + 1.55 * (0.50 * wave + 0.32 * small + 0.18 * thread - 0.50) - 0.38 * t - 0.75 * (1.0 - strong), heat = smoothstep(0.02, 0.85, body);
                float behind = textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth;
                float alpha = smoothstep(0.0, 0.26, body) * clamp(behind / 0.010 + 0.15, 0.0, 1.0) * smoothstep(0.0, 0.32, t) * (1.0 - 0.35 * t) * step(abs(vUv.x - 4.0 * whole), 0.999);
                vec3 color = mix(vec3(0.95, 0.085, 0.004), vec3(2.0, 0.42, 0.030), heat); color = mix(color, vec3(3.0, 1.05, 0.16), smoothstep(0.70, 1.0, heat) * (1.0 - 0.6 * t)) * (0.45 + 0.75 * thread + 0.25 * small);
                if (alpha > 0.004) gl_FragColor = vec4(color, alpha * (0.14 + 0.44 * heat * (0.55 + 0.6 * thread)));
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
