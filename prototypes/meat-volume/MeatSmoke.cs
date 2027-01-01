using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

public sealed partial class MeatHeat
{
    // On the shaft the temperature belongs to the coarse cell. A second sear
    // takes over the same gradient on the grate (see Watch).
    internal float ServingTemperature(int grain)
    {
        var r = Saved(grain);
        return r.Peak > Peak[grain] ? r.T : Temperature[grain];
    }
}

public sealed partial class MeatSoft
{
    // Once at the start of the portrait. Aim for the shoulder, loin and haunch
    // in the uncut animal, then find the upper surface in the actual plate pose.
    internal void SteamSources(MeatHeat heat, Span<Vector3> sources)
    {
        sources.Fill(new Vector3(0, float.NegativeInfinity, 0));
        for (int n = 0; n < cellCount; n++)
        {
            ref readonly var cell = ref cells[n];
            if (!cell.Alive || !served.TryGetValue(cell.Piece, out var seat)) continue;
            int g = cell.First;
            if (volume.IsBone(g) || volume.Kind?[g] == MeatFlank.Gap) continue;
            double x = Uncut(g).X;
            int slot = x switch { >= -.342 and <= -.268 => 0, >= -.119 and <= -.046 => 1, >= .091 and <= .168 => 2, _ => -1 };
            // Use the game's cached temperature limit for this per-cell geometry pass.
            if (slot < 0 || heat.ServingTemperature(g) < MeatGauge.Ready) continue;
            var p = At(g);
            float top = seat.Above(p);
            // Ignore a buried piece, an empty column or an antler above the meat.
            if (top <= sources[slot].Y || top < p.Y - .003f || top > p.Y + .024f ||
                served.Count > 1 && SupportHeight(p, int.MaxValue) > top + .001f) continue;
            sources[slot] = p with { Y = top };
        }
    }
}

/// <summary>
/// Steam and smoke above frying meat. Small soft clouds leave the foot of a lump, rise, swirl, grow and thin out.
/// How many and how dense follows what <see cref="MeatHeat"/> says leaves the meat. Nothing here feeds back into the meat.
/// </summary>
public sealed class MeatSmoke(MeatHeat heat)
{
    /// <summary>Clouds in the air when much is frying. Every cloud is drawn over the others, which is what smoke costs.</summary>
    public const int Plenty = 95, Most = 200;
#if WEB
    private readonly ForwardVertex[] cloudVertices = new ForwardVertex[Most * 8];
#endif
    private struct Puff { public Vector3 At, Speed; public float Age, Life, Size, Grow, Thick, Seed, Smoke; public byte Vent; }
    private readonly Puff[] puffs = new Puff[Most]; private int count; private readonly Dictionary<(int Piece, bool AtPlate), float> owed = []; private readonly Random random = new(5); private float time;
    public int Count => count;
    // Negative seeds distinguish the few stationary, rising ribbons in the same
    // cloud budget. They need neither a second emitter nor their own mesh.
    internal int PlateWisps
    {
        get { int k = 0; for (int n = 0; n < count; n++) if (puffs[n].Seed < 0 && puffs[n].Vent == 0) k++; return k; }
    }
    internal void ClearPlateSteam()
    {
        int left = 0;
        for (int n = 0; n < count; n++) if (puffs[n].Seed >= 0 || puffs[n].Vent != 0) puffs[left++] = puffs[n];
        count = left;
    }
    internal void PlateSteam(MeatSoft soft, float core)
    {
        ClearPlateSteam();
        // Same coarse core sample and tolerance used for 食べごろ in MeatVerdict.
        if (!MeatGauge.Read(core).PlatterSteam) return;
        Span<Vector3> sources = stackalloc Vector3[3];
        soft.SteamSources(heat, sources);
        for (int n = 0; n < sources.Length && count < Most; n++)
        {
            if (!float.IsFinite(sources[n].Y)) continue;
            puffs[count++] = new() { At = sources[n], Size = n == 1 ? .029f : .034f,
                Thick = n == 1 ? .105f : .125f, Seed = -.22f - n * .31f, Life = 30 };
        }
    }
    public float Highest { get { float y = float.NegativeInfinity; for (int n = 0; n < count; n++) y = Math.Max(y, puffs[n].At.Y); return y; } }

    public void Step(float dt, MeatJuice? juice = null)
    {
        time += dt; int left = 0;
        for (int n = 0; n < count; n++)
        {
            ref var p = ref puffs[n]; p.Age += dt; if (p.Age >= p.Life) continue;
            if (p.Seed < 0) { puffs[left++] = p; continue; }
            // Warm gas speeds up to walking pace; eddies push it aside more the higher it is.
            float t = p.Age / p.Life; p.Speed.Y += (.40f - .08f * p.Smoke - p.Speed.Y) * Math.Min(1, 3.2f * dt); p.Speed.X *= 1 - 1.6f * dt; p.Speed.Z *= 1 - 1.6f * dt;
            p.Speed += Eddy(p.At * 14 + new Vector3(0, -time * 2.2f, 0)) * (.30f + .75f * t) * dt + Eddy(p.At * 37 + new Vector3(p.Seed, -time * 5, 0)) * .5f * dt;
            p.At += p.Speed * dt; p.Size += p.Grow * dt; puffs[left++] = p;
        }
        count = left;
        // Steam from below a lump and smoke of its crust leave by the same way and share their clouds. Many lumps share one budget of clouds, which then are denser.
        float Rate(MeatHeat.Vent v) => 48 * MathF.Sqrt(Math.Min(1, v.Boiling / .25f + v.Smoke / .08f)); float all = 0; foreach (var v in heat.Vents) if (v.Contact > 1e-5f) all += Rate(v);
        float few = Math.Min(1, Plenty / Math.Max(1, all * 1.15f)), more = MathF.Pow(few, -.6f);
        foreach (var vent in heat.Vents)
        {
            if (vent.Contact > 1e-5f && Rate(vent) > 2) { float steam = .20f + vent.Boiling * 1.4f, fume = vent.Smoke * 6; Emit(vent, true, Rate(vent) * few, Math.Min(.7f, (steam + fume) * 1.15f * more), fume / (steam + fume), dt); }
            if (vent.Steaming > .0015f) Emit(vent, false, 14 * MathF.Sqrt(Math.Min(1, vent.Steaming / .05f)) * few, .14f * more, 0, dt);
        }
        // The pool on the plate steams too.
        if (juice is { Boiling: > .004f })
        {
            float due = owed.GetValueOrDefault((-1, true)) + 14 * Math.Min(1, juice.Boiling / .15f) * few * dt;
            for (; due >= 1; due--) if (count < Most && juice.Plate.Place(random) is { } p) puffs[count++] = new() { At = new(p.X, juice.Ground + .004f, p.Y), Speed = new(0, .08f, 0), Life = .5f + .5f * random.NextSingle(), Size = .008f, Grow = .036f, Thick = Math.Min(.12f, .06f * more), Seed = random.NextSingle() };
            owed[(-1, true)] = due;
        }
        if (owed.Count > 60) owed.Clear();
    }

    /// <summary>One small cloud of wood smoke.</summary>
    internal void Wisp(Vector3 at, float thick, float rise)
    {
        if (count < Most) puffs[count++] = new() { At = at, Speed = new((random.NextSingle() - .5f) * .05f, rise, (random.NextSingle() - .5f) * .05f), Life = 1.1f + .9f * random.NextSingle(), Size = .005f + .006f * thick, Grow = .022f + .030f * thick, Thick = .5f * thick, Seed = random.NextSingle(), Smoke = .7f };
    }

    /// <summary>One small cloud of clean steam.</summary>
    internal void Steam(Vector3 at, float thick)
    {
        if (count < Most) puffs[count++] = new() { At = at, Speed = new((random.NextSingle() - .5f) * .05f, .06f + .08f * random.NextSingle(), (random.NextSingle() - .5f) * .05f), Life = .8f + .8f * random.NextSingle(), Size = .012f, Grow = .045f, Thick = thick, Seed = random.NextSingle() };
    }

    // Reserve no permanent capacity. If a fire has filled the entire pool,
    // replace one of its oldest fading clouds, never another steam ribbon.
    private int SteamSlot()
    {
        if (count < Most) return count++;
        int slot = -1;
        float age = 0;
        for (int i = 0; i < count; i++)
        {
            ref readonly var p = ref puffs[i];
            if (p.Smoke <= 0 || p.Age <= age * p.Life) continue;
            age = p.Age / p.Life;
            slot = i;
        }
        return slot;
    }

    internal void SoilSteam(MeatEarthOven pit, float strength)
    {
        int seen = 0;
        for (int k = 0; k < count; k++)
        {
            ref var p = ref puffs[k];
            if (p.Seed >= 0 || p.Vent == 0) continue;
            if (strength <= 0) { p.Age = p.Life; p.Thick = 0; continue; }
            int i = p.Vent - 1;
            seen |= 1 << i;
            p.At = MeatEarthView.Vent(pit, i);
            p.Thick = (.54f + .065f * i) * strength;
        }
        if (strength <= 0) return;
        for (int i = 0; i < 3; i++)
        {
            if ((seen & (1 << i)) != 0) continue;
            int slot = SteamSlot();
            if (slot < 0) break;
            puffs[slot] = new() { Vent = (byte)(i + 1), At = MeatEarthView.Vent(pit, i),
                Seed = -.17f - .37f * i, Size = .024f + .004f * i, Life = 7 + i * 1.8f };
        }
    }

    internal void Unfurl(Vector3 at, Vector3 drift, float strength)
    {
        int slot = SteamSlot();
        if (slot < 0) return;
        puffs[slot] = new() { Vent = 4, At = at, Speed = drift,
            Size = .023f + .013f * random.NextSingle(), Grow = .065f + .024f * random.NextSingle(),
            Life = .85f + .47f * random.NextSingle(), Thick = strength, Seed = random.NextSingle() };
    }

    /// <summary>A drop that burns in the embers.</summary>
    internal void Burst(Vector3 at, float thick)
    {
        for (int n = 0; n < 2 && count < Most; n++) puffs[count++] = new() { At = at + new Vector3(random.NextSingle() - .5f, random.NextSingle(), random.NextSingle() - .5f) * .010f, Speed = new(0, .22f + .2f * random.NextSingle(), 0), Life = .8f + .8f * random.NextSingle(), Size = .008f, Grow = .040f, Thick = .42f * thick, Seed = random.NextSingle(), Smoke = .8f };
    }

    private void Emit(MeatHeat.Vent vent, bool atPlate, float perSecond, float thick, float smoke, float dt)
    {
        float due = owed.GetValueOrDefault((vent.Piece, atPlate)) + perSecond * dt;
        for (; due >= 1; due--)
        {
            if (count >= Most || heat.Mouth(vent, atPlate, random) is not { } mouth) { due = 0; break; }
            float R(float lo, float hi) => lo + (hi - lo) * random.NextSingle(); var side = mouth.Way with { Y = 0 };
            puffs[count++] = new() { At = mouth.Point + mouth.Way * .002f, Speed = side * R(.01f, .06f) + new Vector3(R(-.02f, .02f), R(.05f, .16f), R(-.02f, .02f)), Life = R(.6f, 1.3f) * (1 + .7f * smoke) * (atPlate ? 1 : .8f), Size = R(.009f, .014f), Grow = R(.030f, .048f), Thick = thick * R(.6f, 1), Seed = random.NextSingle(), Smoke = smoke };
        }
        owed[(vent.Piece, atPlate)] = due;
    }

    /// <summary>A smooth wandering push without sources, so clouds curl instead of bunching.</summary>
    private static Vector3 Eddy(Vector3 p) => new(MathF.Sin(p.Y * 1.1f + 1.3f * MathF.Sin(p.Z)) + .6f * MathF.Cos(p.Z * 1.7f + p.Y * .6f), .35f * MathF.Sin(p.X * 1.3f + p.Z), MathF.Cos(p.Y * .9f + 1.2f * MathF.Sin(p.X * 1.1f)) + .6f * MathF.Sin(p.X * 1.6f + p.Y * .7f));

    /// <summary>For the cost test: how often the plates cover a 16:9 picture altogether.</summary>
    public float Painted(Vector3 eye, Vector3 target, float fov)
    {
        var ahead = Vector3.Normalize(target - eye); float sum = 0, half = MathF.Tan(fov / 2);
        for (int n = 0; n < count; n++) { float far = Vector3.Dot(puffs[n].At - eye, ahead); if (far > .02f) sum += 3.314f * Aspect(puffs[n]) * puffs[n].Size * puffs[n].Size / (4 * far * far * half * half * 16 / 9); }
        return sum;
    }

    private static float Aspect(in Puff p) => p.Seed < 0 ? 2.6f : 1.7f;
    /// <summary>One mesh of eight-sided plates that face the camera, far ones first. Null when the air is clear.</summary>
    public ForwardMesh? Mesh(Vector3 eye, Vector3 target, string hash)
    {
        if (count == 0) return null; var ahead = Vector3.Normalize(target - eye); var right = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitY)); var up = Vector3.Cross(right, ahead);
        Span<int> order = stackalloc int[count]; Span<float> depth = stackalloc float[count];
        for (int n = 0; n < count; n++) { order[n] = n; depth[n] = -Vector3.Dot(puffs[n].At - eye, ahead); } depth.Sort(order);
#if WEB
        var v = cloudVertices;
#else
        // Always the same number of points: the plates not in use are folded into one point of the first cloud.
        var v = new ForwardVertex[Most * 8];
#endif
        for (int n = 0; n < count; n++)
        {
            ref readonly var p = ref puffs[order[n]]; float t = p.Age / p.Life, height = p.Size * Aspect(p);
            var centre = p.Seed < 0 ? p.At + Vector3.UnitY * height : p.At;
            // The same gas spread over a larger plate is thinner.
            float thick = p.Seed < 0 ? p.Thick * Math.Min(1, p.Age * 3) * Math.Min(1, (1 - t) * 2)
                : p.Thick * Math.Min(1, t * 9) * (1 - t) * Math.Min(1, MathF.Pow((p.Vent == 4 ? .034f : .0125f) / p.Size, .8f));
            // Blended materials get no vertex colours. Age and density travel in the normal, seed and kind in whole steps of the picture coordinates.
            float x = .6f * (t * 2 - 1), y = .6f * (Math.Clamp(thick, 0, 1) * 2 - 1); var packed = new Vector3(x, y, MathF.Sqrt(1 - x * x - y * y)); float seed = 4 * (int)(p.Seed * 63.9f), kind = 4 * ((int)(p.Smoke * 3.99f) + 4 * ((int)(time * 60) & 2047));
            // Rising clouds are a little taller than wide.
            for (int k = 0; k < 8; k++) { var (b, a) = MathF.SinCos((k + .5f) * MathF.PI / 4); a *= 1.0824f; b *= 1.0824f; v[n * 8 + k] = new(centre + right * (a * p.Size) + up * (b * height), packed, new(seed + a, kind + b)); }
        }
#if WEB
        return new ForwardMesh("smoke", v, Corners, hash, "MeatSmoke") { Active = (count * 8, count * 18) };
#else
        v.AsSpan(count * 8).Fill(v[0]);
        return new ForwardMesh("smoke", v, Corners, hash, "MeatSmoke");
#endif
    }
    private static readonly uint[] Corners = [.. Enumerable.Range(0, Most).SelectMany(n => Enumerable.Range(1, 6).SelectMany(k => new[] { 0, k, k + 1 }).Select(k => (uint)(n * 8 + k)))];

    public const string Glsl = """
        varying vec2 vUv;
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        uniform sampler2D noise;
        uniform sampler2D opaqueViewDepth;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        void main() {
            vec2 whole = floor(vUv / 4.0 + 0.5), face = vUv - 4.0 * whole; vec3 n = normalize(vNormal);
            float seed = whole.x / 64.0, age = clamp(n.x / 1.2 + 0.5, 0.0, 1.0), thick = clamp(n.y / 1.2 + 0.5, 0.0, 1.0), smoke = mod(whole.y, 4.0) / 3.0, beat = floor(whole.y / 4.0) / 2048.0, round = dot(face, face);
            gl_FragColor = vec4(0.0); if (round < 0.98 && thick > 0.004) {
            float behind = textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth;
            float visible = clamp(behind / 0.018, 0.0, 1.0) * smoothstep(0.05, 0.16, vViewDepth);
            if (seed < 0.0) {
                // One slow curl per hot spot. Advect the noise up the ribbon
                // at about 5 cm/s; keep the foot fixed and let the tip vanish.
                float h = 0.5 + 0.5 * face.y;
                vec3 air = vec3(37.0 * seed, 3.2 * h - 30.0 * age, 9.0 * age);
                float axis = (fast(air) - 0.5) * (0.2 + 1.1 * h);
                float veil = fast(air * 2.3 + vec3(face.x * 2.0, 0.0, 7.0));
                float ribbon = 1.0 - smoothstep(0.03, 0.32 + 0.24 * h, abs(face.x - axis));
                float fade = smoothstep(0.02, 0.16, h) * (1.0 - smoothstep(0.30, 0.93, h));
                gl_FragColor = vec4(0.88, 0.72, 0.56, thick * visible * ribbon * fade * (0.25 + 0.75 * veil));
            } else {
            // One pattern fills the whole space and rises with the gas, so neighbouring clouds join into streaks. It repeats after 256 steps, as the clock does.
            vec3 at = vec3(vWorldPosition.x * 34.0, vWorldPosition.y * 15.0 - 256.0 * beat, vWorldPosition.z * 34.0 + 0.35 * seed);
            float bend = fast(at + vec3(19.0, 0.0, 7.0)); at.x += 1.5 * bend; at.z += 1.1 * (1.0 - bend);
            float big = fast(at), small = fast(at * vec3(2.3, 2.0, 2.3) + vec3(5.0, 0.0, 11.0)), fine = fast(at * vec3(5.0, 4.0, 5.0));
            float streak = 1.0 - abs(2.0 * small - 1.0);
            float shape = 0.44 * big + 0.34 * streak + 0.22 * fine;
            // The pattern also eats into the edge, so that no round outline shows from near.
            float body = (1.0 - round) * clamp(1.35 - 1.2 * sqrt(round) + 1.7 * (shape - 0.55), 0.0, 1.0);
            float wisp = smoothstep(0.32 + 0.16 * age, 0.86, shape);
            float alpha = thick * body * (0.03 + 0.97 * wisp) * visible;
            float lit = 0.86 + 0.12 * face.y + 0.35 * (big - 0.5);
            vec3 color = mix(vec3(0.74, 0.53, 0.34), vec3(0.37, 0.34, 0.32), smoke) * lit;
            gl_FragColor = vec4(color, clamp(alpha * 0.55, 0.0, 0.6)); } }
        }
        """;
}
