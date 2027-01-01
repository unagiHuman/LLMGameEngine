using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// Juice that the heat presses out of the meat. It wells up as beads that ride on the moving skin, grow, join, run down when they are heavy,
/// drip from lifted meat, and gather on plate and board. On the hot plate it boils away and leaves a brown glaze.
/// Every gram comes from <see cref="MeatHeat"/> and is counted until it has boiled off or fallen beside the plate.
/// </summary>
public sealed class MeatJuice
{
    public const int Most = 420;
    private struct Bead { public int Grain, Piece; public Vector3 Rest, Normal, At, Way, Speed; public float Grams, Shown, Red, Let, Left, Age; public bool Falls; }
    private readonly Bead[] beads = new Bead[Most]; private int count; private readonly MeatVolume volume; private readonly MeatSoft soft; private readonly MeatHeat heat; private readonly Random random = new(3);
    private sealed class Well { public float Skin, Cut; public List<MeatHeat.Site> Wounds = []; }
    private readonly Dictionary<int, Well> wells = []; public readonly Pool Plate, Board; private int beat;
    public double Received { get; private set; }
    public double Lost { get; private set; }
    public double Dried { get; private set; }
    public int Count => count;
    public double Riding { get { double g = 0; for (int n = 0; n < count; n++) g += beads[n].Grams; return g; } }
    public double Waiting => springs + cuts + wells.Values.Sum(w => (double)w.Skin + w.Cut);
    /// <summary>Grams that boil away on the open plate per second of cooking.</summary>
    public float Boiling { get; private set; }
    internal float Sizzle => Boiling + (soft.Pole?.Sizzle ?? 0);
    public float Ground => soft.PlateTop;
    /// <summary>Drops in the air: place, speed, radius, seconds since they came loose, and a number of their own.</summary>
    internal void Falling(Action<Vector3, Vector3, float, float, int> see) { for (int n = 0; n < count; n++) if (beads[n].Falls) see(beads[n].At, beads[n].Speed, beads[n].At.Z < -1 && soft.Pole != null ? PoleRadius(beads[n].Grams) : Ball(beads[n].Grams), beads[n].Age, beads[n].Grain); }
    /// <summary>Beads that have swollen below the lump: the point where they hold on, the radius of the liquid as a ball, and how far it reaches down, in such radii.</summary>
internal void Hanging(Action<Vector3, float, float> see)
    {
        for (int n = 0; n < count; n++)
        {
            ref readonly var b = ref beads[n]; if (b.Falls || OnDish(b.At)) continue; float below = b.Let > 0 ? 1 : Math.Clamp((-b.Way.Y - .30f) / .35f, 0, 1) * Math.Clamp((b.Shown - .006f) / .010f, 0, 1); if (below < .02f) continue;
            // It swells from a low dome to a full bag; then its neck runs out. What stays behind after a drop fell springs back and trembles.
            float full = Math.Clamp(b.Shown / (.045f * Hold(b)), 0, 1.2f), radius = Ball(b.Shown), deep = (.30f + 1.55f * MathF.Pow(full, .8f)) * below; if (b.Left > 0) { float since = beat / 60f - b.Left; deep += (1.5f * MathF.Exp(-since * 16) + .30f * MathF.Exp(-since * 5) * MathF.Sin(since * 55)) * below; }
            see(b.At, radius * (1 + .45f * Math.Max(0, 1 - deep / 1.8f)), Math.Max(.12f, deep) + Sag(b) / radius);
        }
    }
    private float Hold(in Bead b) { if (Fire is null) return 1; float chance = MathF.Abs(MathF.Sin(b.Grain * 12.9898f)); return Fire.Spit ? .30f + 1.15f * chance * chance : .50f + .45f * chance; }
    /// <summary>Seconds in which the neck of a drop thins until it breaks, and how far the drop sinks meanwhile. Fat is thick, so it draws a thread.</summary>
    private float Necking => Fire is { Spit: true } ? .55f : .30f; private float Sag(in Bead b) => b.Let <= 0 ? 0 : 5.2f * Ball(b.Grams) * MathF.Pow(Math.Min(1, b.Let / Necking), 2.4f);
    /// <summary>Set: no plate catches the juice; it drips between the bars into the embers.</summary>
    public MeatFire? Fire;
    public int Running { get; private set; }
    public int Fallen { get; private set; }

    public MeatJuice(MeatVolume volume, MeatSoft soft, MeatHeat heat)
    {
        (this.volume, this.soft, this.heat) = (volume, soft, heat); Plate = new(soft.PlateMiddle - soft.PlateHalf, soft.PlateMiddle + soft.PlateHalf, .003f, true); Board = new(-soft.BoardHalf, soft.BoardHalf, soft.BoardHalf.X > .5f ? .006f : .004f, false); if (soft.Dish is { } dish)
        {
            Dish = dish.Basin = new(dish.Home - new Vector2(MeatDish.Level), dish.Home + new Vector2(MeatDish.Level), .0022f, false, true);
            if (dish.LongPlate) Dish.Fit(dish, default);
        }
    }

    /// <summary>Call after every <see cref="MeatHeat.Advance"/> with the same seconds.</summary>
    public void Take(float seconds)
    {
        foreach (var v in heat.Vents)
        {
            if (v.Juice + v.Bleeding <= 0) continue; if (!wells.TryGetValue(v.Piece, out var w)) wells[v.Piece] = w = new(); Received += v.Juice + v.Bleeding; w.Skin += v.Juice; w.Cut += v.Bleeding;
            if (v.Wounds.Count > 0) { if (w.Wounds.Count > 4000) w.Wounds.Clear(); w.Wounds.AddRange(v.Wounds); }
        }
        foreach (var v in heat.Vents)
        {
            if (v.Boiling <= 0 || v.Rim.Count == 0) continue; float grams = v.Boiling * .3f * seconds; v.Boiling *= .7f; Received += grams; if (heat.Workshop is { Meat: { } cut } yard && yard.Piece == v.Piece)
            {
                yard.MarkStone(.6f * grams + .04f * v.Boiling);
                float force = Math.Clamp(MathF.Sqrt(v.Boiling / .035f),0,1);
                if (random.NextSingle() < force && spitCount < spits.Length)
                {
                    float angle = random.NextSingle() * MathF.Tau;
                    var outwards = new Vector3(MathF.Sin(angle),0,MathF.Cos(angle));
                    spits[spitCount++] = new()
                    {
                        At = cut.At + outwards * (cut.Half + new Vector3(.002f)) -
                            Vector3.UnitY * (cut.Half.Y - .003f),
                        Speed = outwards * (.045f + .12f * random.NextSingle()) +
                            Vector3.UnitY * (.32f + .38f * random.NextSingle()),
                        Size = .0006f + .00048f * force, Base = cut.Bottom
                    };
                }
            }
            if (Fire is not null) { if (!wells.TryGetValue(v.Piece, out var under)) wells[v.Piece] = under = new(); under.Skin += grams; continue; }
            float fierce = Math.Clamp(MathF.Sqrt(v.Boiling / .08f), 0, 1); const int Mouths = 24;
            for (int n = 0; n < Mouths; n++) { if (heat.Mouth(v, true, random) is { } at) { Plate.Add(at.Point + at.Way with { Y = 0 } * (.001f + .005f * random.NextSingle()), grams / Mouths, .25f + .75f * fierce); if (random.NextSingle() < .35f * fierce && spitCount < spits.Length) spits[spitCount++] = new() { At = at.Point + at.Way with { Y = 0 } * .002f, Speed = at.Way with { Y = 0 } * (.15f * random.NextSingle()) + new Vector3(random.NextSingle() - .5f, 0, random.NextSingle() - .5f) * .25f + new Vector3(0, .22f + .65f * MathF.Pow(random.NextSingle(), 2.5f), 0), Size = .00022f + .00032f * random.NextSingle() }; } else Lost += grams / Mouths; }
        }
        if (Dish is not null) foreach (var v in heat.Vents) if (heat.Pore(v.Piece, random) is { } any && soft.FaceAt(any.Grain, any.Axis, any.Way * any.Depth) is { } lies && soft.Dish!.Over(lies.Point) && lies.Point.Y < soft.Dish.Floor + .07f && heat.Weep(v.Piece, seconds) is > 0 and var wept) { Received += wept; feet[v.Piece] = feet.GetValueOrDefault(v.Piece) + wept; }
        float flux = heat.PlateContact * (heat.PlateTemperature - 100) / MeatHeat.BoilHeat / 1000; // metres of water per second
        Boiling = Plate.Boil(flux * seconds) / seconds;
    }

    private readonly Dictionary<int, float> feet = [];
    /// <summary>What a resting lump lets go of comes out below it, all round its foot.</summary>
    private void Seep(float dt)
    {
        foreach (var (piece, grams) in feet)
        {
            float a = Math.Min(grams, grams * dt * 1.2f + .001f * dt); if (a <= 0) continue;
            for (int n = 0; n < 12; n++) { if (heat.Pore(piece, random) is not { } site || soft.FaceAt(site.Grain, site.Axis, site.Way * site.Depth) is not { } at || at.Point.Y > soft.Dish!.Floor + .009f || !soft.Dish.Over(at.Point, -.02f)) continue; Dish!.Add(at.Point - soft.Dish.Moved + at.Way with { Y = 0 } * .003f, a); feet[piece] = grams - a; break; }
        }
    }
    /// <summary>Over the plate a drop does not swell and hang as it does over the fire.</summary>
    private bool OnDish(Vector3 p) => Hollow(p) is not null;

    public void Step(float dt)
    {
        if (Dish is not null) Seep(dt);
        beat++; foreach (var (piece, w) in wells)
        {
            // What was pressed out reaches the skin within about a second; a cut bleeds for some seconds.
            float a = Math.Min(w.Skin, w.Skin * dt * 1.6f + .0004f * dt), b = Math.Min(w.Cut, w.Cut * dt * .9f + .0004f * dt); w.Skin -= a; w.Cut -= b; Spring(piece, a, null); Spring(piece, b, w.Wounds);
        }
        int left = 0, running = 0; for (int n = 0; n < count; n++) { if (Move(ref beads[n], dt)) running++; if (beads[n].Grams > 0) beads[left++] = beads[n]; } count = left; Running = running;
        int stay = 0; for (int n = 0; n < spitCount; n++) { ref var s = ref spits[n]; s.Speed.Y -= 9.81f * dt; s.At += s.Speed * dt; if (s.At.Y > (s.Base ?? soft.PlateTop) + .0004f) spits[stay++] = s; } spitCount = stay;
        Join(); Plate.Flow(); Board.Flow(); Dish?.Flow();
    }

    private float springs; private float cuts;
    private void Spring(int piece, float grams, List<MeatHeat.Site>? wounds)
    {
        if (grams <= 0) return; ref float held = ref springs; if (wounds is not null) held = ref cuts; const float drop = .0016f; float gone = grams; int most = (int)(grams / drop) + (random.NextSingle() < grams / drop % 1 ? 1 : 0); if (most == 0) { held += grams; return; } gone += held; held = 0;
        for (int n = 0; n < most; n++)
        {
            float part = gone / most; if ((wounds is { Count: > 0 } ? wounds[random.Next(wounds.Count)] : heat.Pore(piece, random)) is not { } site || soft.PieceOf(site.Grain) != piece) { Lost += part; continue; }
            int g = site.Grain, nx = volume.Nx, ny = volume.Ny; var rest = volume.Position(g % nx, g / nx % ny, g / (nx * ny)).ToVector3(); rest[site.Axis] += site.Way * site.Depth * (float)volume.H; Vector3 normal = default; normal[site.Axis] = site.Way; if (wounds is null) for (int again = 0; again < 6 && Patch(rest, 105) < .62f; again++) { if (heat.Pore(piece, random) is not { } other || soft.PieceOf(other.Grain) != piece) break; g = other.Grain; site = other; rest = volume.Position(g % nx, g / nx % ny, g / (nx * ny)).ToVector3(); rest[site.Axis] += site.Way * site.Depth * (float)volume.H; normal = default; normal[site.Axis] = site.Way; } rest += new Vector3(R(), R(), R()) * .0008f;
            // A pore feeds the bead that already sits there.
            int near = -1; float best = .0042f * .0042f; for (int k = 0; k < count; k++) if (beads[k].Piece == piece && !beads[k].Falls) { float d = Vector3.DistanceSquared(beads[k].Rest, rest); if (d < best) { best = d; near = k; } }
            if (near < 0 && count >= Most) { float least = float.MaxValue; for (int k = 0; k < count; k++) if (beads[k].Piece == piece && !beads[k].Falls) { float d = Vector3.DistanceSquared(beads[k].Rest, rest); if (d < least) { least = d; near = k; } } }
            if (near >= 0) { beads[near].Grams += part; continue; }
            if (count >= Most) { held += part; continue; } // no bead of this lump to join: it waits below the skin
            var bead = new Bead { Grain = g, Piece = piece, Rest = rest, Normal = normal, Grams = part, Red = 1 - heat.Cooked[g] }; Settle(ref bead); beads[count++] = bead;
        }
        float R() => random.NextSingle() * 2 - 1;
    }

    /// <summary>Base radius of a bead, metres. Heavy beads spread instead of growing taller.</summary>
    private static float Radius(float grams) { float a = .01084f * MathF.Cbrt(grams); return a < .0026f ? a : Math.Min(.0068f, .0026f * MathF.Pow(a / .0026f, 1.4f)); } // Where much juice of a whole leg meets, a drop on the skin stays a drop.
    /// <summary>Radius of a free ball of juice. On the meat a bead is flat and wide, so <see cref="Radius"/> is larger.</summary>
    private static float Ball(float grams) => .0062f * MathF.Cbrt(grams);
    private const float Heavy = .0045f;
    /// <summary>On a level face juice lies as a film over half a millimetre deep; on a wall it hangs together as a drop.</summary>
    private static float Reach(in Bead b, float grams) { float wall = Radius(grams) * 1.5f, flat = Math.Min(.012f, .034f * MathF.Sqrt(grams)), t = Math.Clamp((b.Way.Y - .6f) / .3f, 0, 1); return wall + (Math.Max(wall, flat) - wall) * t; }

    // The film as it is drawn: millimetres of juice on the points of the meat's own lattice. "damp" stays behind where juice has been.
    private ushort[]?[]? bricks; private int across, along; private const float Fine = 1 / 8192f; private static ushort Kept(float d) => (ushort)Math.Clamp(d * 8192 + .5f, d > 0 ? 1 : 0, 65535); /* In cubes of 16 grains, each with the first layer of the next ones, so that whatever a drawn point asks for lies in one of them; only where it was ever wet. First the film of a grain, then what stays. */
    private const int Cube = 17; private static int Spot(int x, int y, int z) => (x + Cube * (y + Cube * z)) * 2;
    private int Wet(int x, int y, int z, int which) => bricks![(x >> 4) + across * ((y >> 4) + along * (z >> 4))] is { } b ? b[Spot(x & 15, y & 15, z & 15) + which] : 0;
    private void Wet(int x, int y, int z, int which, ushort value)
    {
        for (int c = z >> 4, lz = z & 15, k = 0; k < (lz == 0 && c > 0 ? 2 : 1); k++) for (int b = y >> 4, ly = y & 15, j = 0; j < (ly == 0 && b > 0 ? 2 : 1); j++) for (int a = x >> 4, lx = x & 15, i = 0; i < (lx == 0 && a > 0 ? 2 : 1); i++)
        {
            ref var brick = ref bricks![a - i + across * (b - j + along * (c - k))]; if (brick is null) { if (value == 0) continue; brick = new ushort[Cube * Cube * Cube * 2]; }
            brick[Spot(i == 1 ? 16 : lx, j == 1 ? 16 : ly, k == 1 ? 16 : lz) + which] = value;
        }
    }
    private int Wet(int i, int which) => Wet(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny), which);
    private void Wet(int i, int which, ushort value) => Wet(i % volume.Nx, i / volume.Nx % volume.Ny, i / (volume.Nx * volume.Ny), which, value);
    private readonly List<int> filmed = [], damped = []; private Vector3 origin; private float unit;
    /// <summary>How often the film was made anew. In between it stays the same on every point of the uncut shape.</summary>
    internal int Spreads { get; private set; }
    /// <summary>Spreads the beads out as a film. Call once per picture.</summary>
    public void Spread()
    {
        Spreads++;
        if (bricks is null)
        {
            (across, along) = ((volume.Nx + 15) >> 4, (volume.Ny + 15) >> 4); bricks = new ushort[]?[across * along * ((volume.Nz + 15) >> 4)]; origin = volume.Origin.ToVector3(); unit = (float)volume.H;
        }
        foreach (int i in filmed) Wet(i, 0, 0); filmed.Clear(); int left = 0; float dries = Fire is { Spit: true } ? .22f : 1; // melted fat does not dry
        for (int n = 0; n < damped.Count; n++) { int i = damped[n]; float was = Wet(i, 1) * Fine, now = was - (.0072f + .036f * was) * dries; if (now <= 0) Wet(i, 1, 0); else { Wet(i, 1, Kept(now)); damped[left++] = i; } } damped.RemoveRange(left, damped.Count - left);
        for (int n = 0; n < count; n++)
        {
            ref readonly var b = ref beads[n]; if (b.Falls || b.Shown <= 0) continue; float r = Math.Max(.0021f, Reach(b, b.Shown)), wide = r / unit; var g = (b.Rest - origin) / unit; float top = Math.Min(1.1f, b.Shown * 1e-6f / (MathF.PI * r * r * .5f) * 1000); int k = (int)MathF.Ceiling(wide) + 1; int x0 = (int)g.X, y0 = (int)g.Y, z0 = (int)g.Z;
            for (int z = Math.Max(0, z0 - k); z <= Math.Min(volume.Nz - 1, z0 + k + 1); z++) for (int y = Math.Max(0, y0 - k); y <= Math.Min(volume.Ny - 1, y0 + k + 1); y++) for (int x = Math.Max(0, x0 - k); x <= Math.Min(volume.Nx - 1, x0 + k + 1); x++)
            {
                var d = new Vector3(x, y, z) - g; float off = Vector3.Dot(d, b.Normal); if (MathF.Abs(off) > 3) continue; float t = 1 - (d - b.Normal * off).LengthSquared() / (wide * wide); if (t <= 0) continue; int i = volume.Index(x, y, z);
                int had = Wet(x, y, z, 0), left0 = Wet(x, y, z, 1); if (had == 0) filmed.Add(i); ushort has = Kept(had * Fine + top * t * (.4f + .6f * t)); Wet(x, y, z, 0, has); float stays = Math.Min(.3f, .5f * Fine * has); if (stays > left0 * Fine) { if (left0 == 0) damped.Add(i); Wet(x, y, z, 1, Kept(stays)); }
            }
        }
    }
    /// <summary>Millimetres of juice at a point of the uncut shape, and the way it thickens (mm per lattice step).</summary>
    internal (float Deep, Vector3 Rise) FilmAt(Vector3 rest)
    {
        if (bricks is null) return default; var g = (rest - origin) / unit; float d = Read(g); if (d <= 0) return default;
        return (d, new Vector3(Read(g + Vector3.UnitX) - Read(g - Vector3.UnitX), Read(g + Vector3.UnitY) - Read(g - Vector3.UnitY), Read(g + Vector3.UnitZ) - Read(g - Vector3.UnitZ)) / 2);
    }
    private float Read(Vector3 g)
    {
        int x = Math.Clamp((int)g.X, 0, volume.Nx - 2), y = Math.Clamp((int)g.Y, 0, volume.Ny - 2), z = Math.Clamp((int)g.Z, 0, volume.Nz - 2); if (bricks![(x >> 4) + across * ((y >> 4) + along * (z >> 4))] is not { } f) return 0; int i = Spot(x & 15, y & 15, z & 15); const int sx = 2, sy = Cube * 2, sz = Cube * Cube * 2; float a = Math.Clamp(g.X - x, 0, 1), b = Math.Clamp(g.Y - y, 0, 1), c = Math.Clamp(g.Z - z, 0, 1);
        int j = i + sz; if ((f[i] | f[i + 2] | f[i + sy] | f[i + sy + 2] | f[j] | f[j + 2] | f[j + sy] | f[j + sy + 2] | f[i + 1] | f[i + 3] | f[i + sy + 1] | f[i + sy + 3] | f[j + 1] | f[j + 3] | f[j + sy + 1] | f[j + sy + 3]) == 0) return 0; // most of the meat is dry
        float V(int n) => (f[n] + f[n + 1]) * Fine; float L(int n) => V(n) + (V(n + sx) - V(n)) * a; float P(int n) => L(n) + (L(n + sy) - L(n)) * b; return P(i) + (P(i + sz) - P(i)) * c;
    }
    /// <summary>0..1, in patches about a centimetre wide: where the meat lets juice through, and where a film clings.</summary>
    internal static float Patch(Vector3 p, float per)
    {
        p = p * per + new Vector3(50); int x = (int)p.X, y = (int)p.Y, z = (int)p.Z; float a = p.X - x, b = p.Y - y, c = p.Z - z; a *= a * (3 - 2 * a); b *= b * (3 - 2 * b); c *= c * (3 - 2 * c);
        static float H(int x, int y, int z) { uint h = (uint)(x * 374761393 + y * 668265263 + z * 1274126177); h = (h ^ h >> 13) * 1274126177; return ((h ^ h >> 16) & 0xffff) / 65535f; }
        float L(int y, int z) => H(x, y, z) + (H(x + 1, y, z) - H(x, y, z)) * a; float P(int z) => L(y, z) + (L(y + 1, z) - L(y, z)) * b; return P(z) + (P(z + 1) - P(z)) * c;
    }

    internal static float PoleRadius(float grams) => Math.Clamp(Ball(grams) * 1.95f, .0021f, .0056f);
    internal bool FromPole(Vector3 at, int grain, float grams, Vector3 speed)
    {
        if (count >= Most) return false;
        beads[count++] = new() { Falls = true, Grain = grain, At = at, Grams = grams, Shown = grams, Speed = speed - Vector3.UnitY * .06f };
        Received += grams;
        return true;
    }

    // During a time skip only airborne spit drops need the gravity step.
    internal void SkipPole()
    {
        for (int i = count - 1; i >= 0; i--)
        {
            if (!beads[i].Falls || beads[i].At.Z >= -1) continue;
            Move(ref beads[i], MeatSoft.StepTime, false);
            if (beads[i].Grams <= 0) beads[i] = beads[--count];
        }
    }

    private bool Move(ref Bead b, float dt, bool show = true)
    {
        b.Shown += (b.Grams - b.Shown) * Math.Min(1, 7 * dt);
        if (b.Falls)
        {
            b.Age += dt; b.Speed.Y -= 9.81f * dt; b.At += b.Speed * dt;
            if (b.At.Z < -1 && soft.Pole is { } pole && Fire != null)
            {
                if (b.At.Y <= pole.Coal.Y)
                {
                    Fire.Drop(b.At, b.Grams, show);
                    if (pole.On(soft.PieceOf(b.Grain)) is { Prepared: true } on) on.Heat.Hits++;
                    Fallen++; b.Grams = 0;
                }
                return true;
            }
            if (Hollow(b.At) is { } hollow) { if (b.At.Y < soft.Dish!.Floor + .001f) { hollow.Add(b.At - soft.Dish!.Moved, b.Grams); b.Grams = 0; } return true; } if (Fire is not null && Fire.OnSlab(b.At)) { if (b.At.Y < Fire.SlabTop + .001f) { Fire.Hiss(b.At, b.Grams); Fallen++; b.Grams = 0; } return true; } if (Fire is not null && MathF.Abs(b.At.X) > soft.BoardHalf.X) { if (Fire.Over(b.At) ? b.At.Y < Fire.Embers(b.At.X, b.At.Z) : b.At.Y < Fire.Ground) { if (Fire.Over(b.At)) { Fire.Drop(b.At, b.Grams); Fallen++; } else Lost += b.Grams; b.Grams = 0; } return true; } if (Over(b.At) is { } pool) { if (b.At.Y < soft.PlateTop + .001f) { pool.Add(b.At, b.Grams); Fallen++; b.Grams = 0; } } else if (b.At.Y < soft.TableTop) { Lost += b.Grams; b.Grams = 0; } return true;
        }
        if (soft.Carry(b.Grain, b.Rest, b.Normal) is not { } now || soft.PieceOf(b.Grain) is var piece && piece < 0) { Lost += b.Grams; b.Grams = 0; return true; } // it went with its mouthful or crumb
        b.Piece = piece; b.At = now.At; b.Way = now.Way;
        if (soft.Pole?.On(piece) is { } load)
        {
            var pose = soft.Pole.Pose(load);
            b.At = Vector3.Transform(b.At, pose); b.Way = Vector3.TransformNormal(b.Way, pose);
            b.Falls = !soft.Pole.Busy && b.Way.Y < -.5f;
            return true;
        }
        if (b.Let > 0) { b.Let += dt; if (b.Let >= Necking)
            {
                // The thread breaks. On the spit a quarter of the juice stays, draws back, and the next drop swells at the same place; from the grate all of it falls.
                float ball = Ball(b.Grams), part = Fire is { Spit: true } ? .76f : 1; var drop = b with { Grams = b.Grams * part, Shown = b.Grams * part, At = b.At - Vector3.UnitY * (Sag(b) + .85f * ball), Speed = new(0, -.12f, 0), Falls = true, Age = 0, Let = 0 }; if (left2 >= behind.Length) return true; behind[left2++] = drop; b.Grams *= 1 - part; b.Shown = b.Grams; b.Let = 0; b.Left = beat / 60f; b.Speed = default;
            }
            return true;
        } if (b.Grams < .0009f) { float dry = Math.Min(b.Grams, b.Grams * .05f * dt + 1e-6f); b.Grams -= dry; Dried += dry; }
        var down = new Vector3(0, -1, 0); var along = down - b.Way * Vector3.Dot(down, b.Way); float steep = along.Length();
        // At the foot of the lump the bead joins the pool.
        if (Hollow(b.At) is { } dish && b.At.Y < soft.Dish!.Top(b.At)!.Value.High + .0032f) { dish.Add(b.At - soft.Dish!.Moved + b.Way with { Y = 0 } * .004f, b.Grams); b.Grams = 0; return false; }
        if (Fire is not null && Fire.OnSlab(b.At) && b.At.Y < Fire.SlabTop + .0032f) { Fire.Hiss(b.At, b.Grams); b.Grams = 0; return false; }
        if (b.At.Y < soft.PlateTop + .0032f && Over(b.At) is { } ground && (Fire is null || ground != Plate)) { ground.Add(b.At + b.Way with { Y = 0 } * .004f, b.Grams); b.Grams = 0; return false; }
        // Over the fire few heavy drops fall, one here and one there, each after it has swollen; no two places let go at the same weight.
        bool open = Fire is null || OnDish(b.At); float hold = open ? 1 : Hold(b); if (b.Way.Y < -.55f && b.Grams > (open ? .016f : .045f) * hold || b.Way.Y < -.1f && steep < .35f && b.Grams > (open ? .011f : .012f) * hold) { if (open) b.Falls = true; else b.Let = 1e-4f; b.Speed = default; return true; }
        float drive = b.Grams * steep / Heavy; if (drive < 1 || steep < .02f) { b.Speed *= MathF.Exp(-9 * dt); return false; }
        var speed = along / steep * Math.Min(.085f, .006f + .022f * (drive - 1)); b.Speed += (speed - b.Speed) * Math.Min(1, 10 * dt); b.Rest += soft.Uncarry(b.Grain, b.Speed * dt); Settle(ref b);
        // A runner leaves a few small beads behind.
        if (count < Most - 40 && random.NextSingle() < b.Speed.Length() * dt * 130 && b.Grams > .008f) { b.Grams -= .0007f; if (left2 < behind.Length) behind[left2++] = b with { Grams = .0007f, Shown = .0002f, Speed = default }; }
        return true;
    }
    /// <summary>Specks of fat that hop around the foot of the meat. For the eye only: they carry no weight.</summary>
    private struct Spit { public Vector3 At, Speed; public float Size; public float? Base; }
    internal int Specks => spitCount;
    private readonly Spit[] spits = new Spit[60]; private int spitCount;
    private readonly Bead[] behind = new Bead[32]; private int left2;

    /// <summary>What gathers in the wooden plate.</summary>
    public Pool? Dish { get; }
    private Pool? Hollow(Vector3 p) => Dish is not null && soft.Dish!.Over(p, -.006f) && p.Y < soft.Dish.Floor + .062f ? Dish : null;
    private Pool? Over(Vector3 p) => MathF.Abs(p.X - soft.PlateMiddle.X) < soft.PlateHalf.X && MathF.Abs(p.Z - soft.PlateMiddle.Y) < soft.PlateHalf.Y ? Plate : MathF.Abs(p.X) < soft.BoardHalf.X && MathF.Abs(p.Z) < soft.BoardHalf.Y ? Board : null;

    private void Join()
    {
        for (int n = 0; n < left2 && count < Most; n++) beads[count++] = behind[n]; left2 = 0;
        for (int a = 0; a < count; a++)
        {
            if (beads[a].Grams <= 0 || beads[a].Falls || beads[a].Speed.LengthSquared() < 1e-7f && (a + beat) % 6 != 0) continue; float ra = Reach(beads[a], beads[a].Grams);
            for (int b = 0; b < count; b++)
            {
                if (a == b || beads[b].Grams <= 0 || beads[b].Falls || beads[b].Piece != beads[a].Piece) continue; float reach = (ra + Reach(beads[b], beads[b].Grams)) * .5f; if (Vector3.DistanceSquared(beads[a].At, beads[b].At) > reach * reach) continue;
                if (beads[a].Speed.LengthSquared() < 1e-7f && beads[b].Grams > beads[a].Grams) continue; // the smaller flows into the larger, unless it runs
                float all = beads[a].Grams + beads[b].Grams, t = beads[b].Grams / all; beads[a].Red += (beads[b].Red - beads[a].Red) * t; beads[a].Shown = Math.Max(beads[a].Shown, beads[b].Shown); beads[a].Grams = all; beads[b].Grams = 0; ra = Reach(beads[a], all);
            }
        }
        if (Fire is { Spit: true }) for (int a = beat % 4; a < count; a += 4)
        {
            // Below the lump juice does not wait where it came out: the film carries it to the nearest heavier drop, so it drips from few places.
            if (beads[a].Grams <= 0 || beads[a].Falls || beads[a].Let > 0 || beads[a].Way.Y > -.45f) continue; int to = -1; float near = .024f * .024f; for (int b = 0; b < count; b++) { if (a == b || beads[b].Falls || beads[b].Piece != beads[a].Piece || beads[b].Grams <= beads[a].Grams || beads[b].Way.Y > -.45f) continue; float d = Vector3.DistanceSquared(beads[a].At, beads[b].At); if (d < near) { near = d; to = b; } }
            if (to < 0) continue; var way = beads[to].At - beads[a].At; way -= beads[a].Way * Vector3.Dot(way, beads[a].Way); if (way.LengthSquared() < 1e-9f) continue; beads[a].Rest += soft.Uncarry(beads[a].Grain, Vector3.Normalize(way) * (.040f * 4 / 60)); Settle(ref beads[a]);
        }
        int left = 0; for (int n = 0; n < count; n++) if (beads[n].Grams > 0) beads[left++] = beads[n]; count = left;
    }

    /// <summary>Puts a bead back onto the skin of its lump: the mean plane of the open faces around it.</summary>
    private void Settle(ref Bead b)
    {
        float h = (float)volume.H; var o = volume.Origin.ToVector3(); var g = (b.Rest - o) / h; int x = Math.Clamp((int)g.X, 1, volume.Nx - 3), y = Math.Clamp((int)g.Y, 1, volume.Ny - 3), z = Math.Clamp((int)g.Z, 1, volume.Nz - 3); Vector3 mean = default, normal = default; float all = 0, nearest = 99; int grain = -1;
        for (int dz = -1; dz <= 2; dz++) for (int dy = -1; dy <= 2; dy++) for (int dx = -1; dx <= 2; dx++)
        {
            int i = volume.Index(x + dx, y + dy, z + dz); if (!volume.Inside[i] || soft.PieceOf(i) != b.Piece) continue; var at = new Vector3(x + dx, y + dy, z + dz);
            for (int axis = 0; axis < 3; axis++) for (int way = -1; way <= 1; way += 2)
            {
                int other = i + way * volume.Step(axis), low = Math.Min(i, other); if (volume.Linked(low, axis) && volume.Inside[other]) continue; float depth = .5f; Vector3 n = default; n[axis] = way;
                if (volume.Crossed(low, axis)) { ref readonly var c = ref volume.SeenFrom(low, axis, way < 0); depth = way > 0 ? c.T : 1 - c.T; n = new(c.Nx, c.Ny, c.Nz); if (n[axis] * way < 0) n = -n; }
                var p = at; p[axis] += way * depth; float far = Vector3.DistanceSquared(p, g), w = 1 - far / 4.4f; if (w <= 0) continue; w = w * w * Math.Max(.05f, Vector3.Dot(n, b.Normal) + .3f); mean += p * w; normal += n * w; all += w; if (far < nearest) { nearest = far; grain = i; }
            }
        }
        if (grain < 0 || normal.LengthSquared() < 1e-9f) { b.Falls = true; b.Speed = default; return; }
        normal = Vector3.Normalize(normal); mean /= all; b.Rest = o + (g - normal * Vector3.Dot(g - mean, normal)) * h; b.Normal = normal; b.Grain = grain;
    }

    // ---- drawing ---------------------------------------------------------------------------------------------------

    private const int Around = 9, Points = 1 + 2 * Around, Domes = 200;
#if WEB
    private ForwardVertex[]? beadVertices;
#endif
    private static readonly uint[] Corners = [.. Enumerable.Range(0, Domes).SelectMany(n => Enumerable.Range(0, Around).SelectMany(k => { int j = (k + 1) % Around; return new[] { 0, 1 + k, 1 + j, 1 + k, 1 + Around + k, 1 + Around + j, 1 + k, 1 + Around + j, 1 + j }; }).Select(k => (uint)(n * Points + k)))];

    /// <summary>For checks: the farthest any riding bead is from the nearest grain of its own lump, metres.</summary>
    internal float WorstOff()
    {
        float worst = 0; for (int n = 0; n < count; n++)
        {
            ref readonly var b = ref beads[n]; if (b.Falls) continue; var g = (b.Rest - volume.Origin.ToVector3()) / (float)volume.H; float near = 9; for (int z = -2; z <= 3; z++) for (int y = -2; y <= 3; y++) for (int x = -2; x <= 3; x++)
            { var p = new Vector3((int)g.X + x, (int)g.Y + y, (int)g.Z + z); int i = volume.Index((int)p.X, (int)p.Y, (int)p.Z); if (i >= 0 && i < volume.Inside.Length && volume.Inside[i] && soft.PieceOf(i) == b.Piece) near = Math.Min(near, Vector3.Distance(p, g)); }
            worst = Math.Max(worst, near * (float)volume.H);
        }
        return worst;
    }
    /// <summary>All beads as one mesh of small domes. Null when there are none.</summary>
    public ForwardMesh? Mesh(Vector3 eye, string hash)
    {
        Span<int> seen = stackalloc int[Domes]; int shown = 0; for (int n = 0; n < count && shown < Domes - spits.Length; n++) if (beads[n].Falls && Fire is null || !beads[n].Falls && beads[n].Shown > .0025f && beads[n].Way.Y < .62f) seen[shown++] = n;
        if (shown + spitCount == 0) return null;
#if WEB
        var v = beadVertices ??= new ForwardVertex[Domes * Points];
        int spitStart = shown, end = shown + spitCount;
#else
        var v = new ForwardVertex[Domes * Points]; Array.Fill(v, new(eye, Vector3.UnitY, default));
        int spitStart = Domes - spits.Length, end = Domes;
#endif
        for (int n = 0; n < end; n++)
        {
            if (n >= spitStart)
            {
                int k = n - spitStart; if (k >= spitCount) continue; ref readonly var s = ref spits[k]; var face = Vector3.Normalize(eye - s.At); var run = s.Speed - face * Vector3.Dot(s.Speed, face); float quick = run.Length(); run = quick > .01f ? run / quick : Vector3.Normalize(Vector3.Cross(face, Vector3.UnitX)); var wide = Vector3.Cross(face, run); float length = s.Size + quick * .0035f;
                v[n * Points] = new(s.At, face, new(-1, 1)); for (int m = 0; m < Around; m++) { var (si, co) = MathF.SinCos(m * MathF.Tau / Around); var flat = run * (co * length) + wide * (si * s.Size); v[n * Points + 1 + m] = new(s.At + flat * .6f, face, new(-1, .7f)); v[n * Points + 1 + Around + m] = new(s.At + flat, face, new(-1, 0)); }
                continue;
            }
            if (n >= shown) continue;
            ref readonly var b = ref beads[seen[n]]; float a = n < shown ? Radius(b.Shown) * (b.Falls ? 1 : Math.Clamp((b.Shown - .0025f) / .004f, 0, 1) * Math.Clamp((.62f - b.Way.Y) / .25f, 0, 1)) : 0, tall = Math.Min(.46f * a, .0019f); if (Fire is not null && !b.Falls && !OnDish(b.At)) a *= 1 - Math.Clamp((-b.Way.Y - .30f) / .35f, 0, 1) * Math.Clamp((b.Shown - .006f) / .010f, 0, 1); /* below, it is drawn as a hanging drop */ Vector3 at = b.At, up = b.Way;
            if (b.Falls) { up = Vector3.Normalize(eye - at); a *= .8f; tall = a * .9f; }
            // Beads follow the skin that is drawn, which lies up to half a millimetre outside the smooth one.
            var side = b.Speed - up * Vector3.Dot(b.Speed, up); float fast = side.Length(), pull = Math.Min(1.7f, fast * 24); var x = fast > .001f ? side / fast : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < .8f ? Vector3.UnitX : Vector3.UnitZ)); var z = Vector3.Cross(x, up); at += up * .00025f;
            float red = Math.Clamp(b.Red, 0, 1); v[n * Points] = new(at + up * tall, up, new(red, 1));
            for (int k = 0; k < Around; k++)
            {
                var (s, c) = MathF.SinCos(k * MathF.Tau / Around); float tail = c < 0 ? 1 + pull : 1, thin = c < 0 ? 1 - .35f * MathF.Min(1, pull) * -c : 1; var flat = x * (c * tail) + z * (s * thin); var lean = Vector3.Normalize(x * c / tail + z * s);
                v[n * Points + 1 + k] = new(at + flat * (a * .62f) + up * (tall * .66f), Vector3.Normalize(up + lean * .62f), new(red, .66f)); v[n * Points + 1 + Around + k] = new(at + flat * a - up * .0002f, Vector3.Normalize(up * .55f + lean), new(red, 0));
            }
        }
#if WEB
        return new ForwardMesh("juice-beads", v, Corners, hash, "MeatJuice") { Active = (end * Points, end * Around * 9) };
#else
        return new ForwardMesh("juice-beads", v, Corners, hash, "MeatJuice");
#endif
    }

    /// <summary>A thin layer of juice on a flat surface, kept as depths on a grid.</summary>
    public sealed class Pool
    {
        public readonly bool Hot; private Vector2 low, pitch; private bool platter; private readonly float cell; private readonly int nx, nz; private readonly float[] glaze, hold, fat, fizz; private float[] depth, next; private readonly uint[] quads; private int beat; private bool wet; private readonly Vector2 middle; private readonly float reach;
        /// <summary>In a round hollow the rising wood holds the juice.</summary>
        private bool Shut(int i) => reach > 0 && !platter && Vector2.DistanceSquared(low + new Vector2(i % nx, i / nx) * cell, middle) > reach * reach;
        public Pool(Vector2 low, Vector2 high, float cell, bool hot, bool bowl = false)
        {
            pitch = new(cell); middle = (low + high) / 2; reach = bowl ? (high.X - low.X) / 2 - 1.5f * cell : 0;
            (this.low, this.cell, Hot) = (low, cell, hot); nx = (int)((high.X - low.X) / cell) + 1; nz = (int)((high.Y - low.Y) / cell) + 1; depth = new float[nx * nz]; next = new float[depth.Length]; fat = new float[depth.Length]; fizz = new float[depth.Length]; glaze = new float[depth.Length]; hold = new float[depth.Length]; var random = new Random(17);
            for (int n = 0; n < hold.Length; n++) hold[n] = random.NextSingle(); for (int round = 0; round < 2; round++) for (int z = 1; z < nz - 1; z++) for (int x = 1; x < nx - 1; x++) { int i = z * nx + x; hold[i] = (hold[i] * 2 + hold[i - 1] + hold[i + 1] + hold[i - nx] + hold[i + nx]) / 6; }
            var q = new List<uint>(); for (int z = 0; z < nz - 1; z++) for (int x = 0; x < nx - 1; x++) { uint i = (uint)(z * nx + x), r = i + 1, d = i + (uint)nx, e = d + 1; q.AddRange((x + z & 1) == 0 ? [i, d, r, r, d, e] : [i, d, e, i, e, r]); } quads = [.. q];
        }
        // Keep the cold grid and its topology. Even the corners of this rectangle lie on flat wood.
        internal void Fit(MeatDish dish, Vector2 shift)
        {
            var start = low + shift;
            var step = pitch;
            platter = dish.LongPlate;
            var half = platter ? dish.Half - new Vector2(.058f) : new Vector2(MeatDish.Level);
            low = dish.Home - half;
            pitch = platter ? 2 * half / new Vector2(nx - 1, nz - 1) : new Vector2(cell);
            if (!wet) return;
            // Put down a clean small plate. When growing the platter, keep juice beneath the previous cuts.
            if (!platter) { Wipe(); return; }
            (depth, next) = (next, depth);
            Array.Clear(depth);
            float grams = step.X * step.Y * 1e6f;
            for (int i = 0; i < next.Length; i++)
                if (next[i] > 0) Add(new(start.X + i % nx * step.X, 0, start.Y + i / nx * step.Y), next[i] * grams);
        }
        public double Grams { get { double s = 0; foreach (float d in depth) s += d; foreach (float d in fat) s += d; return s * pitch.X * pitch.Y * 1e6; } }
        /// <summary>The share of juice that is fat and stays liquid on the plate. More than lean venison gives, for the look.</summary>
        private const float Fat = .09f;
        public double Boiled { get; private set; }
        /// <summary>Square metres that look wet: water and fat, weighted as they are drawn.</summary>
        public double WetArea { get { int n = 0; for (int i = 0; i < depth.Length; i++) if (depth[i] + 2 * fat[i] > .00012f) n++; return n * (double)pitch.X * pitch.Y; } }
        /// <summary>Someone wiped it dry.</summary>
        public void Wipe() { Array.Clear(depth); Array.Clear(fat); wet = false; }
        public float Brownest => glaze.Max();
        public void Add(Vector3 p, float grams, float boils = .6f)
        {
            if (reach > 0 && !platter) { var off = new Vector2(p.X, p.Z) - middle; float far = off.Length(); if (far > reach - cell) { off = middle + off * ((reach - cell) / far); p.X = off.X; p.Z = off.Y; } }
            float gx = Math.Clamp((p.X - low.X) / pitch.X, 1, nx - 2.01f), gz = Math.Clamp((p.Z - low.Y) / pitch.Y, 1, nz - 2.01f); int x = (int)gx, z = (int)gz; float fx = gx - x, fz = gz - z, d = grams * 1e-6f / (pitch.X * pitch.Y); int i = z * nx + x; if (Hot) for (int b = 0; b < 2; b++) for (int a = 0; a < 2; a++) fizz[i + b * nx + a] = Math.Min(1.2f, fizz[i + b * nx + a] + boils); if (Hot) { float o = d * Fat; d -= o; fat[i] += o * (1 - fx) * (1 - fz); fat[i + 1] += o * fx * (1 - fz); fat[i + nx] += o * (1 - fx) * fz; fat[i + nx + 1] += o * fx * fz; } depth[i] += d * (1 - fx) * (1 - fz); depth[i + 1] += d * fx * (1 - fz); depth[i + nx] += d * (1 - fx) * fz; depth[i + nx + 1] += d * fx * fz; wet = true;
        }
        /// <summary>Juice spreads into wet neighbours freely, but wets dry ground only once it stands high enough at the edge.</summary>
        public void Flow()
        {
            beat++; if (!wet) return; for (int i = 0; i < fizz.Length; i++) fizz[i] *= .982f; Array.Copy(depth, next, depth.Length); bool any = false;
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x; float d = depth[i]; if (d <= 1e-7f) continue; any = true; if (x + 1 < nx) Pass(i, i + 1); if (x > 0) Pass(i, i - 1); if (z + 1 < nz) Pass(i, i + nx); if (z > 0) Pass(i, i - nx);
                void Pass(int a, int b) { float over = depth[a] - depth[b]; if (over <= 0 || Shut(b) || depth[b] < 5e-5f && glaze[b] < .02f && depth[a] < (reach > 0 ? .0011f + .0008f * hold[b] : .0007f + .0006f * hold[b])) return; float q = .13f * over; next[a] -= q; next[b] += q; }
            }
            Array.Copy(next, depth, depth.Length); wet = any;
            if (!Hot) return; Array.Copy(fat, next, fat.Length); // hot fat is thin and creeps outward until it is a fifth of a millimetre deep
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x; float d = fat[i]; if (d <= 1e-7f) continue; if (x + 1 < nx) Creep(i, i + 1); if (x > 0) Creep(i, i - 1); if (z + 1 < nz) Creep(i, i + nx); if (z > 0) Creep(i, i - nx);
                void Creep(int a, int b) { float over = fat[a] - fat[b]; if (over <= 0 || fat[b] < 3e-5f && fat[a] < .00016f + .00014f * hold[b]) return; float q = .10f * over; next[a] -= q; next[b] += q; }
            }
            Array.Copy(next, fat, fat.Length);
        }
        /// <summary>Takes away what the heat of the plate boils off, leaves its solids as glaze, and returns the grams.</summary>
        public float Boil(float metres)
        {
            if (!Hot || !wet) return 0; double gone = 0; for (int i = 0; i < depth.Length; i++) { float d = depth[i]; if (d <= 0) continue; float q = Math.Min(d, metres * .75f * Math.Min(1, .15f + d / .0006f)); depth[i] = d - q; gone += q; if (d > .00025f) fizz[i] = Math.Max(fizz[i], .35f); glaze[i] = Math.Min(1.6f, glaze[i] + q * 210); } Boiled += gone * cell * cell * 1e6; return (float)(gone * cell * cell * 1e6);
        }
        /// <summary>A random wet place, for steam.</summary>
        public Vector2? Place(Random random) { for (int n = 0; n < 30; n++) { int i = random.Next(depth.Length); if (depth[i] > .0002f) return low + new Vector2(i % nx, i / nx) * pitch; } return null; }
        private static readonly float[] Bell = [.0625f, .25f, .375f, .25f, .0625f];
        public ForwardMesh? Mesh(string id, float y, string hash)
        {
            if (!wet && (!Hot || glaze.Max() < .02f)) return null; var v = new ForwardVertex[depth.Length];
            // Negative beats mark the platter. Its footprint crosses the old kitchen zones.
            float clock = 4 * ((beat & 1023) - (platter ? 1024 : 0));
            float round = reach > 0 ? 3.2f : 1.6f, across = round * (pitch.X / pitch.Y);
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x; float D(int a, int b) { int k = Math.Clamp(z + b, 0, nz - 1) * nx + Math.Clamp(x + a, 0, nx - 1); return depth[k] + fat[k] * 2; } float soft = 0, boil = 0; for (int b = -2; b <= 2; b++) for (int a = -2; a <= 2; a++) { float w = Bell[a + 2] * Bell[b + 2]; soft += D(a, b) * w; boil += fizz[Math.Clamp(z + b, 0, nz - 1) * nx + Math.Clamp(x + a, 0, nx - 1)] * w; }
                var slope = new Vector3(D(-1, 0) - D(1, 0), 2 * pitch.X, D(0, -1) - D(0, 1)); slope.X *= round; slope.Z *= across; v[i] = new(new(low.X + x * pitch.X, y + .0003f + .6f * soft, low.Y + z * pitch.Y), Vector3.Normalize(slope), new(Math.Min(4, soft * 1000), clock + 1.2f + (soft * 1000 > .12f ? -Math.Min(1, boil) : Math.Min(1.4f, glaze[i]))));
            }
            return MeatFlank.Both ? Wet9(id, v, hash) : new ForwardMesh(id, v, quads, hash, "MeatJuice");
        }
        private bool[]? wetTiles; private (int[] Places, uint[] Faces) shown9;
        /// <summary>Only the tiles of 8 by 8 places where juice lies or has lain: the whole rock would take 28,000 corners for one drop.</summary>
        private ForwardMesh? Wet9(string id, ForwardVertex[] v, string hash)
        {
            int tx = (nx + 7) / 8, tz = (nz + 7) / 8; bool more = wetTiles is null; wetTiles ??= new bool[tx * tz];
            for (int i = 0; i < v.Length; i++) { if (v[i].Uv.X < .004f && glaze[i] < .004f) continue; int x = i % nx, z = i / nx; for (int b = -1; b <= 1; b++) for (int a = -1; a <= 1; a++) { int px = Math.Clamp(x + a, 0, nx - 1) / 8, pz = Math.Clamp(z + b, 0, nz - 1) / 8; if (!wetTiles[pz * tx + px]) wetTiles[pz * tx + px] = more = true; } }
            if (more) { var own = new int[v.Length]; Array.Fill(own, -1); var places = new List<int>(); var faces = new List<uint>(); for (int k = 0; k + 5 < quads.Length; k += 6) { uint low = Math.Min(quads[k], Math.Min(quads[k + 1], quads[k + 2])); int x = (int)low % nx, z = (int)low / nx; if (!wetTiles[z / 8 * tx + x / 8]) continue; for (int q = 0; q < 6; q++) { int n = (int)quads[k + q]; if (own[n] < 0) { own[n] = places.Count; places.Add(n); } faces.Add((uint)own[n]); } } shown9 = ([.. places], [.. faces]); }
            if (shown9.Places.Length == 0) return null; var drawn = new ForwardVertex[shown9.Places.Length]; for (int n = 0; n < drawn.Length; n++) drawn[n] = v[shown9.Places[n]]; return new ForwardMesh(id, drawn, shown9.Faces, hash, "MeatJuice");
        }
    }

    /// <summary>The kitchen of <see cref="MeatScene"/> as a wet surface mirrors it: lamp, window and the key light.</summary>
    internal const string Mirror = """
        float panel(vec3 d, vec3 at, vec3 right, vec3 up, vec2 size, float edge) {
            float t = dot(d, at); vec3 o = d / max(t, 0.05);
            return step(0.05, t) * clamp((size.x - abs(dot(o, right))) * edge + 0.5, 0.0, 1.0) * clamp((size.y - abs(dot(o, up))) * edge + 0.5, 0.0, 1.0);
        }
        vec3 mirror(vec3 d, float lamp) {
            vec3 c = mix(vec3(0.030, 0.022, 0.016), vec3(0.060, 0.045, 0.032), clamp(d.y * 0.8 + 0.35, 0.0, 1.0));
            c += vec3(7.0, 6.0, 4.6) * panel(d, vec3(0.0, 1.0, 0.0), vec3(1.0, 0.0, 0.0), vec3(0.0, 0.0, 1.0), vec2(0.42, 0.09), 5.0);
            float key = max(0.0, dot(d, vec3(-0.6272, 0.7108, -0.3178)));
            // A warm lamp low behind the plate, as food is photographed: it is what makes a wet surface glisten.
            float back = max(0.0, dot(d, vec3(-0.3029, 0.5426, -0.7835)));
            c += lamp * (vec3(1.0, 0.90, 0.74) * 70.0 * pow(back, 1100.0) + vec3(1.0, 0.62, 0.30) * (4.5 * pow(back, 90.0) + 0.6 * pow(back, 12.0)));
            return c + vec3(1.0, 0.82, 0.58) * (90.0 * pow(key, 700.0) + 6.0 * pow(key, 50.0));
        }
        """;

    public const string BeadGlsl = """
        varying vec2 vUv;
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        varying vec3 vViewDirection;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        """ + "\n" + Mirror + "\n" + """
        void main() {
            if (vUv.x < -0.5) { float glow = smoothstep(0.0, 0.7, vUv.y); gl_FragColor = vec4(vec3(1.5, 0.95, 0.48), 0.85 * glow); }
            // Above 1.5 this is the clear wet coat over the meat. x: millimetres of juice, y - 2: 0 raw .. 1 browned.
            else if (vUv.y > 1.5) {
                float deep = vUv.x, brown = clamp(vUv.y - 2.0, 0.0, 1.0), wet = smoothstep(0.03, 0.13, deep); gl_FragColor = vec4(0.0);
                if (wet > 0.002) {
                    // A thin film follows the bumps below it; a deep one is smooth.
                vec3 p = vWorldPosition, bump = vec3(fast(p * 520.0), 0.5, fast(p * 520.0 + 40.0)) + 0.6 * vec3(fast(p * 1300.0 + 9.0), 0.5, fast(p * 1300.0 + 70.0)) - vec3(0.8, 0.8, 0.8);
                vec3 n = normalize(normalize(vNormal) + bump * mix(1.0, 0.30, smoothstep(0.10, 0.60, deep))), v = normalize(vViewDirection); float nv = clamp(dot(n, v), 0.0, 1.0), fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0);
                    vec3 shine = mirror(reflect(-v, n), 1.0) * min(fresnel, 0.5) * wet;
                    // Wet meat is darker and richer than dry meat.
                    vec3 body = mix(vec3(0.110, 0.005, 0.004), vec3(0.140, 0.036, 0.005), brown); float cover = wet * (1.0 - exp(-0.60 * deep - 0.28));
                    float alpha = clamp(cover + max(shine.r, shine.b), 0.0, 0.95);
                    if (alpha > 0.003) { gl_FragColor = vec4((body * cover + shine) / alpha, alpha); }
                }
            } else {
                vec3 n = normalize(vNormal), v = normalize(vViewDirection), light = vec3(-0.6272, 0.7108, -0.3178); float nv = clamp(dot(n, v), 0.0, 1.0), red = vUv.x, thick = clamp(vUv.y, 0.0, 1.0);
                float fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0);
                vec3 shine = mirror(reflect(-v, n), 1.0) * min(fresnel, 0.5);
                float gather = pow(clamp(dot(normalize(n + vec3(0.0, 0.25, 0.0)), normalize(vec3(-light.x, 0.55, -light.z))), 0.0, 1.0), 3.0);
                vec3 body = mix(vec3(0.34, 0.110, 0.020), vec3(0.30, 0.022, 0.012), red * 0.85) * (0.35 + 1.1 * gather);
                float edge = smoothstep(0.0, 0.30, thick), cover = edge * (0.10 + 0.08 * thick), alpha = clamp(cover + max(shine.r, shine.b) * edge, 0.02, 0.95);
                gl_FragColor = vec4((body * cover + shine * edge) / alpha, alpha);
            }
        }
        """;

    public const string PoolGlsl = """
        varying vec2 vUv;
        varying vec3 vNormal;
        varying vec3 vWorldPosition;
        varying vec3 vViewDirection;
        uniform sampler2D opaqueViewDepth;
        uniform sampler2D opaqueColor;
        uniform sampler2D noise;
        float fast(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            vec2 two = textureLod(noise, (i.xy + vec2(37.0, 239.0) * i.z + f.xy + 0.5) / 256.0, 0.0).yx;
            return mix(two.x, two.y, f.z);
        }
        """ + "\n" + Mirror + "\n" + """
        // How much of a way from a may be gone before it leaves a circle about c.
        float within(vec2 a, vec2 s, vec2 c, float r) { vec2 o = a - c; float k = max(dot(s, s), 1e-12), b = dot(o, s), q = b * b - k * (dot(o, o) - r * r); return q <= 0.0 ? 0.0 : clamp((sqrt(q) - b) / k, 0.0, 1.0); }
        // Bubbles sit on a jittered grid; each swells, bursts and comes back elsewhere. x, y: lean of the dome; z: how much of a bubble; w: its wall.
        vec4 bubbles(vec2 p, float size, float time, float many) {
            vec2 g = p / size, id = floor(g), f = fract(g); vec4 best = vec4(0.0);
            for (int k = 0; k < 4; k++) {
                vec2 o = vec2(mod(float(k), 2.0), floor(float(k) / 2.0)) - step(f, vec2(0.5)), cell = id + o;
                vec4 r = textureLod(noise, (cell + 0.5) / 256.0, 0.0); float run = time * (1.6 + 2.2 * r.x) + r.y * 7.0, turn = floor(run), age = run - turn;
                vec4 q = textureLod(noise, (cell + 0.5 + turn * vec2(17.0, 29.0)) / 256.0, 0.0);
                if (q.x > many) { continue; }
                vec2 d = f - o - 0.5 - 0.5 * (vec2(q.y, r.x) - 0.5); float radius = (0.14 + 0.30 * r.y) * sqrt(age), t = length(d) / max(radius, 0.01);
                if (t < 1.0) { best = vec4(d / max(radius, 0.01) * t, 1.0 - smoothstep(0.92, 1.0, t), smoothstep(0.62, 0.95, t)); }
            }
            return best;
        }
        void main() {
            // uv.y: beat * 4 + 1.2 + (brown stain where dry, minus boiling where wet).
            float beat = floor(vUv.y / 4.0), state = vUv.y - 4.0 * beat - 1.2, time = (beat < 0.0 ? beat + 1024.0 : beat) / 60.0, depth = vUv.x, glaze = max(state, 0.0), fizz = clamp(-state, 0.0, 1.0);
            vec2 p = vWorldPosition.xz; bool hot = beat >= 0.0 && p.x > 0.29, wood = beat < 0.0 || p.y > 0.32;
            gl_FragColor = vec4(0.0);
            if (depth > 8.0) {
                // Water in a pot. What lies below is seen bent through its moving face; the wall of the pot and the night lie on it. It turns into a golden broth.
                float miso = floor((depth - 10.0) / 100.0); depth -= 100.0 * miso; miso /= 20.0; float deep = floor(depth) - 10.0, strong = clamp((depth - 10.0 - deep) / 0.9, 0.0, 1.0), full = deep * 0.001; vec2 at = vNormal.xz / max(vNormal.y, 0.1) * 0.084; float out1 = length(at) / 0.084; vec3 v = normalize(vViewDirection);
                // Slopes of the face: slow swells that cross, finer ones on top; boiling, it heaves.
                float quick = time * (0.45 + 2.2 * fizz); vec2 swell = vec2(fast(vec3(p * 42.0, 1.0 + quick)), fast(vec3(p * 42.0 + 9.0, 21.0 + quick))) - 0.5, small = vec2(fast(vec3(p * 130.0, 5.0 + 1.7 * quick)), fast(vec3(p * 130.0 + 5.0, 31.0 + 1.7 * quick))) - 0.5;
                vec2 slope = swell * (0.36 + 0.14 * fizz) + small * (0.13 + 0.25 * fizz); float wall = smoothstep(0.955, 1.0, out1); slope -= at / 0.084 * wall * 0.75;
                vec4 bubble = vec4(0.0); if (fizz > 0.05) { bubble = bubbles(p, 0.0125, time * 1.1, 0.62 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 3.1, 0.0062, time * 1.5, 0.8 * fizz); } slope = mix(slope, bubble.xy * 1.1, 0.9 * bubble.z);
                vec3 n = normalize(vec3(slope.x, 1.0, slope.y)); float nv = clamp(dot(n, v), 0.02, 1.0), fresnel = 0.055 + 0.945 * pow(1.0 - nv, 5.0), high = max(v.y, 0.15);
                // From a shift on the face of the water to a shift in the picture.
                vec2 wx = dFdx(p), wy = dFdy(p), ux = dFdx(vScreenUv), uy = dFdy(vScreenUv); float det = wx.x * wy.y - wx.y * wy.x; det = abs(det) < 1e-12 ? 1e-12 : det;
                float under = clamp((textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth) * high, 0.0, full); vec3 bent = refract(-v, n, 0.75); vec2 shift = bent.xz / max(-bent.y, 0.2) * under + v.xz / high * under;
                // It stays on the face of the water, and on that part of it which the near rim does not hide.
                shift *= min(within(at, shift, vec2(0.0), 0.0835), within(at, shift, -v.xz / high * (0.071 - full), 0.0825));
                vec2 px = vec2(shift.x * wy.y - shift.y * wy.x, shift.y * wx.x - shift.x * wx.y) / det; vec2 uv = clamp(vScreenUv + ux * px.x + uy * px.y, vec2(0.002), vec2(0.998));
                float there = textureLod(opaqueViewDepth, uv, 0.0).r - vViewDepth; if (there < 0.001) { uv = vScreenUv; there = under / high; } vec3 below = min(textureLod(opaqueColor, uv, 0.0).rgb, vec3(1.6)); float path = clamp(there, 0.0, 0.10);
                // Light that the swells gather draws a moving net on the bottom.
                vec2 q = p + shift * 0.5; float net1 = fast(vec3(q * 78.0 + 1.6 * swell, 13.0 + 0.8 * quick)), net2 = fast(vec3(q * 118.0 - 1.4 * swell, 43.0 + 0.9 * quick)), web = (1.0 - smoothstep(0.0, 0.13, abs(net1 - 0.5))) + 0.7 * (1.0 - smoothstep(0.0, 0.12, abs(net2 - 0.5)));
                below *= 0.94 + 0.12 * web * smoothstep(0.004, 0.030, path) * (1.0 - 0.8 * strong) * (1.0 - 0.6 * fizz);
                // Before it boils, small bubbles sit on the steel below.
                float warm = fizz > 0.0 ? 1.0 - fizz : clamp(glaze / 0.9, 0.0, 1.0); for (int k = 0; k < 2; k++) {
                    vec2 g = (q + float(k) * 0.37) / (k == 0 ? 0.0052 : 0.0029), id = floor(g); vec3 one = fract(sin(vec3(dot(id, vec2(127.1, 311.7)), dot(id, vec2(269.5, 183.3)), dot(id, vec2(419.2, 371.9)))) * 437.585); float crowd = fast(vec3(q * 55.0, 77.0)), radius = 0.07 + 0.13 * one.z * warm; vec2 lean = (fract(g) - 0.5 - (0.8 - 2.0 * radius) * (one.xy - 0.5)) / radius; float away = length(lean);
                    if (fract(one.x * 91.7) < warm * smoothstep(0.35, 0.75, crowd) * 1.1 && away < 1.0 && path > 0.004) { below = below * (0.80 + 0.45 * away * away) + vec3(0.30, 0.27, 0.22) * smoothstep(0.55, 0.10, length(lean - vec2(-0.30, -0.35))); }
                }
                vec3 light = below * exp(-path * mix(vec3(5.5, 2.4, 2.8), vec3(4.0, 9.0, 24.0), strong)); float cloud = (1.0 - exp(-path * 30.0)) * strong; light = mix(light, vec3(0.230, 0.150, 0.058), 0.50 * cloud);
                // Miso does not dissolve: it hangs in the water in clouds that rise and sink, and hides the bottom.
                if (miso > 0.0) { float drift = 0.6 * fast(vec3(p * 34.0 + 1.5 * swell, 60.0 + 0.5 * quick)) + 0.4 * fast(vec3(p * 85.0, 66.0 + 0.8 * quick)), thick = 1.0 - exp(-path * miso * mix(160.0, 420.0, drift)); light = mix(light * mix(vec3(1.0), vec3(0.95, 0.70, 0.40), thick), mix(vec3(0.185, 0.088, 0.027), vec3(0.310, 0.168, 0.060), drift), thick * 0.94); }
                // Fat in small round eyes, and scum along the wall.
                float eyes = smoothstep(0.66, 0.70, fast(vec3(p * 330.0 + small * 1.2, 9.0))) * strong; light = mix(light, light * 1.25 + vec3(0.075, 0.042, 0.010), 0.7 * eyes); float froth = smoothstep(0.86, 0.99, out1) * strong * smoothstep(0.35, 0.65, fast(vec3(p * 260.0, 2.0 + 0.3 * time))); light = mix(light, vec3(0.30, 0.21, 0.11), 0.65 * froth);
                // Reflection: up to its rim the wall of the pot, where the picture shows it, above that the night.
                vec3 r = reflect(-v, n); r.y = max(r.y, 0.03); float a = max(dot(r.xz, r.xz), 1e-5), b = dot(at, r.xz), hit = (-b + sqrt(max(0.0, b * b + a * (0.084 * 0.084 - dot(at, at))))) / a, climb = hit * r.y, rest = 0.071 - full; vec3 above = mix(vec3(0.030, 0.034, 0.042), vec3(0.075, 0.095, 0.130), clamp(r.y, 0.0, 1.0)); // the trees and the night above them
                // The flames are seen in the water only where they really stand, over the rim, and the lantern as one soft gleam.
                vec3 flames = vec3(0.425, 0.10, 0.0) - vWorldPosition; float beside = clamp(length(flames.xz) / max(flames.y + 0.25, 0.05), 0.0, 1.0); above += vec3(1.5, 0.80, 0.34) * beside * beside * pow(max(0.0, dot(r, normalize(flames))), 40.0);
                above += vec3(5.0, 4.5, 3.7) * pow(max(0.0, dot(r, normalize(vec3(-0.20, 0.62, 0.36) - vWorldPosition))), 260.0);
                vec2 move = r.xz * hit - v.xz / high * climb; vec2 rx = vec2(move.x * wy.y - move.y * wy.x, move.y * wx.x - move.x * wx.y) / det; vec2 ruv = vScreenUv + ux * rx.x + uy * rx.y; vec3 steel = min(textureLod(opaqueColor, clamp(ruv, vec2(0.002), vec2(0.998)), 0.0).rgb, vec3(1.2)); above = mix(steel, above, smoothstep(rest - 0.004, rest + 0.004, climb));
                light = light * (1.0 - fresnel) + above * min(1.6 * fresnel, 0.75); light += vec3(0.30, 0.27, 0.22) * wall * (0.45 + 0.55 * fast(vec3(p * 60.0, 3.0))) * 0.70; light = mix(light, light * 1.15 + vec3(0.105, 0.092, 0.070), 0.75 * bubble.w * bubble.z);
                gl_FragColor = vec4(light, 0.97);
            } else if (depth > 0.01 || glaze > 0.01) {
                float rough = fast(vec3(p * 120.0, 3.0)), fine = fast(vec3(p * 900.0, 7.0));
                float edge = 0.09 + 0.26 * rough, wet = smoothstep(edge, edge + 0.07, depth), rim = wet * (1.0 - smoothstep(edge + 0.07, edge + 0.30, depth));
                vec3 v = normalize(vViewDirection); vec2 ripple = vec2(fast(vec3(p * 75.0, 1.0 + time)), fast(vec3(p * 75.0, 21.0 + time))) + 0.5 * vec2(fast(vec3(p * 260.0, 5.0 + 2.0 * time)), fast(vec3(p * 260.0, 31.0 + 2.0 * time))) - 0.75;
                vec3 n = normalize(vNormal + vec3(ripple.x, 0.0, ripple.y) * (wood ? 0.035 : 0.22 + 0.35 * fizz)); float eye = 0.0, ring = 0.0;
                if (wood) {
                    // Melted fat swims on the juice in small round lenses.
                    vec2 g = p / 0.0052, id = floor(g); vec4 r = textureLod(noise, (id + 0.5) / 256.0, 0.0); vec2 d = fract(g) - 0.5 - 0.42 * (r.xy - 0.5); float size = 0.10 + 0.24 * r.w * r.w, far = length(d) / size;
                    if (r.z > 0.40) { eye = (1.0 - smoothstep(0.90, 1.0, far)) * smoothstep(0.35, 0.70, depth); ring = eye * smoothstep(0.55, 0.92, far); n = normalize(n + vec3(d.x, 0.0, d.y) / size * 0.30 * eye); }
                }
                // Small clear bubbles crowd where the juice boils: thin bright walls, dark inside.
                vec4 bubble = vec4(0.0);
                if (hot && fizz > 0.05 && wet > 0.0) {
                    bubble = bubbles(p, 0.0062, time * 1.5, 0.75 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 3.1, 0.0034, time * 2.0, 1.1 * fizz); if (bubble.z < 0.01) bubble = bubbles(p + 7.7, 0.0019, time * 2.6, 1.3 * fizz);
                    bubble *= wet;
                }
                n = normalize(mix(n, vec3(bubble.x, 0.75, bubble.y), 0.9 * bubble.z));
                float nv = clamp(dot(n, v), 0.0, 1.0), fresnel = 0.03 + 0.97 * pow(1.0 - nv, 5.0); vec3 shine = mirror(reflect(-v, n), wood ? 1.0 : 0.45) * min(wood ? fresnel * 1.5 : fresnel, wood ? 0.60 : 0.24);
                // Clear fat and juice: the black iron shows through, only thick or frothing juice has colour of its own.
                vec3 juice = hot ? mix(vec3(0.120, 0.038, 0.006), vec3(0.150, 0.052, 0.010), fizz) : mix(vec3(0.36, 0.050, 0.030), vec3(0.20, 0.012, 0.008), clamp(depth * 0.5, 0.0, 1.0));
                float cover = wet * (hot ? 0.20 + 0.36 * (1.0 - exp(-0.45 * depth)) : 1.0 - exp(-0.95 * (depth + 0.10)));
                // A clear liquid stands on the wood: amber where it is thin, deep red where it is deep, its edge drawn sharp; around it the grain is stained.
                if (wood) { float full = 1.0 - exp(-1.7 * max(0.0, depth - 0.12)); juice = mix(vec3(0.210, 0.046, 0.008), vec3(0.120, 0.0060, 0.0030), full); cover = wet * (0.44 + 0.48 * full); juice *= 1.0 - 0.45 * rim; cover = max(cover, 0.60 * rim); juice = mix(juice, vec3(0.30, 0.135, 0.030), 0.45 * eye + 0.35 * ring); cover += 0.20 * smoothstep(0.02, 0.10, depth) * (1.0 - wet); }
                juice = mix(juice, vec3(0.62, 0.33, 0.12), 0.8 * bubble.w * bubble.z); cover = max(cover, 0.55 * bubble.w * bubble.z);
                float stain = hot ? smoothstep(0.05, 0.9, glaze * (0.45 + 0.9 * rough)) * 0.55 * (1.0 - wet) : 0.0; vec3 fond = mix(vec3(0.070, 0.024, 0.008), vec3(0.022, 0.008, 0.004), smoothstep(0.4, 1.3, glaze)) * (0.8 + 0.4 * fine);
                float shown = clamp(max(shine.r, shine.b), 0.0, 1.0) * wet, alpha = clamp(cover + stain + shown, 0.0, 0.97);
                if (alpha > 0.003) { gl_FragColor = vec4((juice * cover + fond * stain + shine * wet) / alpha, alpha); }
            }
        }
        """;
}
