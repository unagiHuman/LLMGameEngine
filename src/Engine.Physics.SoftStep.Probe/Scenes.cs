using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>
/// The J11 / J11b scenes with the same sizes, masses, gravity, spawn schedule and
/// spawn values (computed in the same Q32.32 integers, then converted to float once).
/// Box half 0.2 m, mass 1, gravity -5 m/s², initial velocity -3 m/s, friction and
/// restitution 0, 64 Hz. Angular momentum L of the old scene becomes ω = L / I.
/// </summary>
internal sealed class Scene
{
    private const long S = 1L << 32;
    internal readonly string Name;
    internal readonly int Rate, Side, LastBirth;
    internal readonly bool Flat, Floor3000;
    internal readonly float FloorY;
    internal readonly SoftMaterial Material;
    internal int Spawned;

    private Scene(string name, int rate, int side, int lastBirth, bool flat, bool floor3000, float floorY, SoftMaterial material)
    {
        Name = name; Rate = rate; Side = side; LastBirth = lastBirth; Flat = flat; Floor3000 = floor3000; FloorY = floorY; Material = material;
    }

    internal static readonly string[] Names = ["box1", "box1rot", "P2", "P2flat", "P1", "P1flat", "floor3000", "P2fric", "floor3000fric"];

    internal static Scene Create(string name)
    {
        var none = new SoftMaterial(0f, 0f);
        var fric = new SoftMaterial(0.6f, 0f);
        return name switch
        {
            "box1" => new(name, 1, 16, 1, true, false, 0f, none),
            "box1rot" => new(name, 1, 16, 1, false, false, 0f, none),
            "P2" => new(name, 4, 4, 16, false, false, 0f, none),
            "P2flat" => new(name, 4, 4, 16, true, false, 0f, none),
            "P1" => new(name, 4, 16, 250, false, false, 0f, none),
            "P1flat" => new(name, 4, 16, 250, true, false, 0f, none),
            "floor3000" => new(name, 40, 24, 75, false, true, -3.5f, none),
            "P2fric" => new(name, 4, 4, 16, false, false, 0f, fric),
            "floor3000fric" => new(name, 40, 24, 75, false, true, -3.5f, fric),
            _ => throw new ArgumentException("unknown scene " + name),
        };
    }

    internal SoftWorld CreateWorld()
    {
        var settings = new SoftWorldSettings { Gravity = new(0f, -5f, 0f), TickRate = 64, Substeps = 4 };
        // Experiment knobs (probe only; reports name them when used).
        if (Environment.GetEnvironmentVariable("SOFT_X_SUBSTEPS") is { } xs) settings = settings with { Substeps = int.Parse(xs) };
        if (Environment.GetEnvironmentVariable("SOFT_X_HZ") is { } xh) settings = settings with { ContactHertz = float.Parse(xh, System.Globalization.CultureInfo.InvariantCulture) };
        if (Environment.GetEnvironmentVariable("SOFT_X_PUSH") is { } xp) settings = settings with { MaxPushOutSpeed = float.Parse(xp, System.Globalization.CultureInfo.InvariantCulture) };
        return new SoftWorld(settings, [new SoftPlane(2, SoftVector3.UnitY, FloorY, Material)]);
    }

    internal int ExpectedCount(int tick) => Math.Min(tick, LastBirth) * Rate;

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
            world.AddBody(def, new SoftBodyState(new(F(x), F(y), F(z)), SoftQuaternion.Identity, new(0f, -3f, 0f), w));
            Spawned++;
        }
    }
}
