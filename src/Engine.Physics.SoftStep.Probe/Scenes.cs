using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>What the probe knows about each body it created (for the measures of spec §7 / §7.1).</summary>
internal sealed record BodyInfo(uint Id, SoftShapeKind Shape, bool Static, float Extent, float Mass, float Inertia, int BirthTick, SoftVector3 Start, int Level);

/// <summary>
/// Scenes of spec §7 and §7.1.
/// J11 / J11b scenes: the same sizes, masses, gravity, spawn schedule and spawn values
/// (computed in the same Q32.32 integers, then converted to float once). Box half 0.2 m,
/// mass 1, gravity -5 m/s², initial velocity -3 m/s, 64 Hz. Angular momentum L of the old
/// scene becomes ω = L / I. S2 scenes (pyramid20, tower10, bounce-*, spheres) are placed
/// at tick 1 with gravity -9.81.
/// </summary>
internal sealed class Scene
{
    private const long S = 1L << 32;
    private enum Kind { Spawn, Pyramid, Tower, BounceBox, BounceSphere, Spheres }

    internal readonly string Name;
    internal readonly int Rate, Side, LastBirth;
    internal readonly bool Flat, Floor3000;
    internal readonly float FloorY, Gravity;
    internal readonly SoftMaterial Material;
    private readonly Kind kind;
    internal int Spawned;
    internal readonly Dictionary<uint, BodyInfo> Bodies = new();

    private Scene(string name, Kind kind, int rate, int side, int lastBirth, bool flat, bool floor3000, float floorY, float gravity, SoftMaterial material)
    {
        Name = name; this.kind = kind; Rate = rate; Side = side; LastBirth = lastBirth; Flat = flat; Floor3000 = floor3000;
        FloorY = floorY; Gravity = gravity; Material = material;
    }

    internal static readonly string[] Names = ["box1", "box1rot", "P2", "P2flat", "P1", "P1flat", "floor3000", "P2fric", "floor3000fric",
        "pyramid20", "tower10", "bounce-box", "bounce-sphere", "spheres", "floor3000fric-flat", "drop10k"];

    /// <summary>Friction 0 scenes take Q5′ instead of Q5 (spec §7.1, user decision 2026-12-18).</summary>
    internal bool Frictionless => Material.Friction == 0f;
    /// <summary>P2fric / floor3000fric: piles; Q5″ (1,200 ticks) and Q6′ replace Q5 and Q6 (spec §7.2).</summary>
    internal bool IsPile => Name is "P2fric" or "floor3000fric";
    internal bool IsStack => kind is Kind.Pyramid or Kind.Tower;
    internal bool IsBounce => kind is Kind.BounceBox or Kind.BounceSphere;
    internal bool HasSpheres => kind is Kind.BounceSphere or Kind.Spheres;
    /// <summary>Q6 limit: all boxes ≤ 0.5° (single box, stacks) or 95% ≤ 5° (piles); NaN when not judged.</summary>
    internal (double AllDegrees, double Pct95Degrees) TiltRule => kind switch
    {
        Kind.Spawn => Rate == 1 ? (0.5, double.NaN) : (double.NaN, 5.0),
        Kind.Pyramid or Kind.Tower or Kind.BounceBox => (0.5, double.NaN),
        _ => (double.NaN, double.NaN),
    };

    internal static Scene Create(string name)
    {
        var none = new SoftMaterial(0f, 0f);
        // J24c: SOFT_X_ROLL sets the rolling resistance of the friction material (probe only; the baselines use 0).
        float roll = Environment.GetEnvironmentVariable("SOFT_X_ROLL") is { } xro ? float.Parse(xro, System.Globalization.CultureInfo.InvariantCulture) : 0f;
        var fric = new SoftMaterial(Environment.GetEnvironmentVariable("SOFT_X_FRICTION") is { } xf ? float.Parse(xf, System.Globalization.CultureInfo.InvariantCulture) : 0.6f, 0f, roll);
        var bounce = new SoftMaterial(0.6f, 0.5f);
        return name switch
        {
            "box1" => new(name, Kind.Spawn, 1, 16, 1, true, false, 0f, -5f, none),
            "box1rot" => new(name, Kind.Spawn, 1, 16, 1, false, false, 0f, -5f, none),
            "P2" => new(name, Kind.Spawn, 4, 4, 16, false, false, 0f, -5f, none),
            "P2flat" => new(name, Kind.Spawn, 4, 4, 16, true, false, 0f, -5f, none),
            "P1" => new(name, Kind.Spawn, 4, 16, 250, false, false, 0f, -5f, none),
            "P1flat" => new(name, Kind.Spawn, 4, 16, 250, true, false, 0f, -5f, none),
            "floor3000" => new(name, Kind.Spawn, 40, 24, 75, false, true, -3.5f, -5f, none),
            "P2fric" => new(name, Kind.Spawn, 4, 4, 16, false, false, 0f, -5f, fric),
            "floor3000fric" => new(name, Kind.Spawn, 40, 24, 75, false, true, -3.5f, -5f, fric),
            "floor3000fric-flat" => new(name, Kind.Spawn, 40, 55, 75, false, true, -3.5f, -5f, fric),
            // S4 (spec §11.2): 10,000 boxes into a walled 25 m square, gravity 9.81.
            "drop10k" => new(name, Kind.Spawn, 40, 24, 250, false, true, 0f, -9.81f, fric),
            "pyramid20" => new(name, Kind.Pyramid, 0, 0, 1, true, false, 0f, -9.81f, fric),
            "tower10" => new(name, Kind.Tower, 0, 0, 1, true, false, 0f, -9.81f, fric),
            "bounce-box" => new(name, Kind.BounceBox, 0, 0, 1, true, false, 0f, -9.81f, bounce),
            "bounce-sphere" => new(name, Kind.BounceSphere, 0, 0, 1, true, false, 0f, -9.81f, bounce),
            "spheres" => new(name, Kind.Spheres, 0, 0, 1, true, false, 0f, -9.81f, fric),
            _ => throw new ArgumentException("unknown scene " + name),
        };
    }

    internal SoftWorld CreateWorld()
    {
        var settings = new SoftWorldSettings { Gravity = new(0f, Gravity, 0f), TickRate = 64, Substeps = 4 };
        // Experiment knobs (probe only; reports name them when used).
        if (Environment.GetEnvironmentVariable("SOFT_X_SUBSTEPS") is { } xs) settings = settings with { Substeps = int.Parse(xs) };
        if (Environment.GetEnvironmentVariable("SOFT_X_HZ") is { } xh) settings = settings with { ContactHertz = float.Parse(xh, System.Globalization.CultureInfo.InvariantCulture) };
        if (Environment.GetEnvironmentVariable("SOFT_X_PUSH") is { } xp) settings = settings with { MaxPushOutSpeed = float.Parse(xp, System.Globalization.CultureInfo.InvariantCulture) };
        // S3: SOFT_X_SLEEP=0 turns sleep off (the S2 behaviour, spec §10.2 S1).
        if (Environment.GetEnvironmentVariable("SOFT_X_SLEEP") is { } xsl) settings = settings with { SleepEnabled = xsl != "0" };
        // S6: probe-only knobs for the broad-phase margin and the speculative distance (baselines use the defaults).
        if (Environment.GetEnvironmentVariable("SOFT_X_MARGIN") is { } xm) settings = settings with { AabbMargin = float.Parse(xm, System.Globalization.CultureInfo.InvariantCulture) };
        if (Environment.GetEnvironmentVariable("SOFT_X_SPEC") is { } xsp) settings = settings with { SpeculativeDistance = float.Parse(xsp, System.Globalization.CultureInfo.InvariantCulture) };
        if (Environment.GetEnvironmentVariable("SOFT_X_REFRESH") is { } xr) settings = settings with { ContactRefreshDistance = float.Parse(xr, System.Globalization.CultureInfo.InvariantCulture) };
        var floor = new SoftPlane(kind == Kind.Spawn ? 2u : 1u, SoftVector3.UnitY, FloorY, IsBounce ? new SoftMaterial(0.6f, 0f) : Material);
        return new SoftWorld(settings, [floor]);
    }

    internal int ExpectedCount(int tick) => kind == Kind.Spawn ? Math.Min(tick, LastBirth) * Rate + (Walled ? 4 : 0) : Bodies.Count;
    /// <summary>drop10k: four static walls, inner faces at x, z = ±12.5, 2 m high.</summary>
    internal bool Walled => Name == "drop10k";

    private void Add(SoftWorld world, SoftBodyDefinition def, SoftBodyState state, int tick, int level)
    {
        world.AddBody(def, state);
        bool stat = def.Mass == 0f || def.IsStatic;
        float e = def.HalfExtents.X;
        float inertia = def.Shape == SoftShapeKind.Sphere ? 0.4f * def.Mass * e * e : def.Mass / 3f * e * e * 2f; // cube: m(2e)²/6
        Bodies[def.Id] = new BodyInfo(def.Id, def.Shape, stat, e, def.Mass, inertia, tick, state.Position, level);
        Spawned++;
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    private static float F(long raw) => (float)(raw * (1.0 / 4294967296.0));

    /// <summary>Adds this tick's births before the tick runs (tick counts from 1).</summary>
    internal void Births(SoftWorld world, int tick)
    {
        if (tick > LastBirth) return;
        if (Walled && tick == 1)
        {
            var along = new SoftVector3(12.9f, 1f, 0.2f);
            var across = new SoftVector3(0.2f, 1f, 12.9f);
            Add(world, SoftBodyDefinition.StaticBox(3, along, Material), SoftBodyState.At(new(0f, 1f, -12.7f)), tick, 0);
            Add(world, SoftBodyDefinition.StaticBox(4, along, Material), SoftBodyState.At(new(0f, 1f, 12.7f)), tick, 0);
            Add(world, SoftBodyDefinition.StaticBox(5, across, Material), SoftBodyState.At(new(-12.7f, 1f, 0f)), tick, 0);
            Add(world, SoftBodyDefinition.StaticBox(6, across, Material), SoftBodyState.At(new(12.7f, 1f, 0f)), tick, 0);
        }
        switch (kind)
        {
            case Kind.Pyramid:
                for (int row = 0, id = 100; row < 20; row++)
                    for (int i = 0; i < 20 - row; i++, id++)
                        Add(world, SoftBodyDefinition.Box((uint)id, new(0.2f, 0.2f, 0.2f), 1f, Material),
                            SoftBodyState.At(new((i - (19 - row) * 0.5f) * 0.4f, 0.2f + 0.4f * row, 0f)), tick, row);
                return;
            case Kind.Tower:
                for (int k = 0; k < 10; k++)
                    Add(world, SoftBodyDefinition.Box((uint)(100 + k), new(0.2f, 0.2f, 0.2f), 1f, Material), SoftBodyState.At(new(0f, 0.2f + 0.4f * k, 0f)), tick, k);
                return;
            case Kind.BounceBox:
                Add(world, SoftBodyDefinition.Box(100, new(0.2f, 0.2f, 0.2f), 1f, Material), SoftBodyState.At(new(0f, 1.2f, 0f)), tick, 0);
                return;
            case Kind.BounceSphere:
                Add(world, SoftBodyDefinition.Sphere(100, 0.2f, 1f, Material), SoftBodyState.At(new(0f, 1.2f, 0f)), tick, 0);
                return;
            case Kind.Spheres:
            {
                var m = Material;
                Add(world, SoftBodyDefinition.Sphere(10, 0.25f, 1f, m), new SoftBodyState(new(0f, 2f, 0f), SoftQuaternion.Identity, new(0f, -3f, 0f), default), tick, 0);
                Add(world, SoftBodyDefinition.StaticBox(11, new(0.5f, 0.25f, 0.5f), m), SoftBodyState.At(new(3f, 0.25f, 0f)), tick, 0);
                Add(world, SoftBodyDefinition.Sphere(12, 0.3f, 2f, m), SoftBodyState.At(new(3.1f, 1.5f, 0.05f)), tick, 0);
                for (uint k = 0; k < 4; k++)
                    Add(world, SoftBodyDefinition.Sphere(20 + k, 0.2f, 1f, m), SoftBodyState.At(new(-3f + 0.002f * k, 0.5f + 0.5f * k, 0f)), tick, 0);
                Add(world, SoftBodyDefinition.Box(30, new(0.2f, 0.2f, 0.2f), 1f, m), SoftBodyState.At(new(0f, 1f, 3f)), tick, 0);
                Add(world, SoftBodyDefinition.Sphere(31, 0.2f, 1f, m), new SoftBodyState(new(0.3f, 3f, 3f), SoftQuaternion.Identity, new(0f, -2f, 0f), default), tick, 0);
                Add(world, SoftBodyDefinition.StaticBox(40, new(1f, 0.05f, 0.5f), m), new SoftBodyState(new(-3f, 1f, 4f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f)), tick, 0);
                Add(world, SoftBodyDefinition.Sphere(41, 0.2f, 1f, m), SoftBodyState.At(new(-2.6f, 2f, 4f)), tick, 0);
                return;
            }
        }
        for (int i = 0; i < Rate; i++)
        {
            ulong h = Mix((ulong)tick * 64 + (ulong)i), ordinal = (ulong)tick * 64 + (ulong)i + 16;
            long cell = ((long)(tick * Rate + i) * 337) % (Side * Side);
            long x = (cell % Side - Side / 2) * S + S / 2;
            long z = (cell / Side - Side / 2) * S + S / 2;
            long y = 5 * S;
            if (!Floor3000 && Side == 4) y += (tick - 1) / 4 * (3 * S / 4);
            long lx = 0, lz = 0;
            if (!Flat)
            {
                x += (long)((h & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                z += (long)(((h >> 16) & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                y += (long)(((h >> 32) & 0xFFFF) * (ulong)(S / 2) >> 16);
                lx = ((long)((h >> 48) & 255) - 128) * (S / 1280);
                lz = ((long)((h >> 40) & 255) - 128) * (S / 1280);
            }
            // I = m/12 (0.4² + 0.4²) for the 0.4 m cube of mass 1: ω = L / I.
            const double inertia = 1.0 / 12.0 * (0.16 + 0.16);
            var w = new SoftVector3((float)(lx / 4294967296.0 / inertia), 0f, (float)(lz / 4294967296.0 / inertia));
            var def = SoftBodyDefinition.Box(checked((uint)(ordinal + 2)), new(0.2f, 0.2f, 0.2f), 1f, Material);
            Add(world, def, new SoftBodyState(new(F(x), F(y), F(z)), SoftQuaternion.Identity, new(0f, -3f, 0f), w), tick, 0);
        }
    }
}
