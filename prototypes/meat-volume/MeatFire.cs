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
        int fall = 0; juice.Falling((at, speed, radius) =>
        {
            if (fall >= Falling) return; var face = Vector3.Normalize(eye - at); var run = speed / 60; run -= face * Vector3.Dot(run, face); var along = run.LengthSquared() > 1e-9f ? Vector3.Normalize(run) : -Vector3.UnitY; var cross = Vector3.Normalize(Vector3.Cross(face, along)) * (radius * .85f); run = run / 2 + along * radius; int i = Tongues * Rows * 2 + (Sparks + fall++) * 4; var pack = Vector3.Normalize(new Vector3(.6f, -.75f, .2f));
            v[i] = new(at - cross - run, pack, new(-1, 0)); v[i + 1] = new(at + cross - run, pack, new(1, 0)); v[i + 2] = new(at + cross + run, pack, new(1, 1)); v[i + 3] = new(at - cross + run, pack, new(-1, 1));
        });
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
        """ + "\n" + Fast + "\n" + """
        void main() {
            vec3 n = normalize(vNormal); gl_FragColor = vec4(0.0);
            if (n.y < -0.5) { float x = clamp(1.0 - abs(vUv.x), 0.0, 1.0); float down = vUv.y, body = down < 0.82 ? 0.12 + 0.88 * pow(down / 0.82, 2.0) : sqrt(max(0.0, 1.0 - pow((down - 0.82) / 0.18, 2.0))), off = abs(vUv.x) / max(body, 0.02);
                gl_FragColor = n.x > 0.3 ? vec4(mix(vec3(0.42, 0.085, 0.018), vec3(1.7, 0.62, 0.17), pow(clamp(1.0 - abs(vUv.x / max(body, 0.02) + 0.3) * 1.6, 0.0, 1.0), 2.0)), (0.30 + 0.60 * down) * (1.0 - smoothstep(0.7, 1.0, off))) : vec4(vec3(5.0, 1.9, 0.38), x * vUv.y); }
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
            c += vec3(2.6, 0.95, 0.20) * low * (0.55 + 0.45 * sin(d.x * 7.0 + 1.0) * sin(d.z * 6.0)) + vec3(3.4, 0.95, 0.14) * smoothstep(-0.1, -0.7, d.y);
            c += lamp * (vec3(1.0, 0.74, 0.42) * 40.0 * pow(back, 900.0) + vec3(1.0, 0.50, 0.17) * (3.0 * pow(back, 70.0) + 0.8 * pow(back, 9.0)));
            return c + vec3(0.62, 0.74, 1.0) * (14.0 * pow(moon, 600.0) + 0.8 * pow(moon, 40.0));
        }
        """;
}
