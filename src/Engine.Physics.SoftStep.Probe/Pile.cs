using System.Globalization;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

// J24d: soft-probe pile <frustum|box|rock|wedge> [--count 200] [--ticks 3000] [--threads n] [--watch id]
// A pile of dressed stones (the frustum of the convex self-test, 1.0 × 0.8 × 1.0 m at the base) or of the same-size boxes,
// dropped in five columns of 5 × 8 on a plane (friction 0.5, gravity 9.82, 64 Hz). Prints the awake count every 100 ticks,
// the tick all sleep, and for the bodies still awake: their speeds and how often the feature ids of their contacts change.
internal static class Pile
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    internal static SoftVector3[] FrustumV => [new(-.5f, -.4f, -.5f), new(.5f, -.4f, -.5f), new(.35f, .4f, -.3f), new(-.35f, .4f, -.3f), new(-.5f, -.4f, .5f), new(.5f, -.4f, .5f), new(.35f, .4f, .3f), new(-.35f, .4f, .3f)];
    internal static int[][] CubeF => SelfTests.CubeF;

    internal static SoftWorld Build(string kind, int count, out uint[] ids, string layout = "heap", float scale = 1f, float mass = 2f, float friction = 0.5f, float restitution = 0f, int rate = 64, float sleepSpeed = 0.01f, float sleepTime = 0.5f, uint seed0 = 5u)
    {
        var m = new SoftMaterial(friction, restitution);
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f), TickRate = rate, SleepSpeed = sleepSpeed, SleepTime = sleepTime }, [new SoftPlane(1, SoftVector3.UnitY, 0f, m)]);
        SoftConvexShape? hull = kind switch
        {
            "frustum" => SoftConvexShape.Create(FrustumV.Select(v => v * scale).ToArray(), CubeF),
            "rock" => SoftConvexShape.Create(SelfTests.RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f)), SelfTests.HullFaces(SelfTests.RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f)))),
            "cube" => SoftConvexShape.Create(SelfTests.CubeV, CubeF),
            _ => null,
        };
        ids = new uint[count];
        uint seed = seed0;
        float R() { seed = seed * 1664525u + 1013904223u; return (seed >> 8) / 16777216f; }
        for (int k = 0; k < count; k++)
        {
            float x, y, z; SoftQuaternion q;
            if (layout == "columns")
            {
                int layer = k / 25, cell = k % 25;
                x = ((cell % 5 - 2) * 1.15f + 0.1f * (R() - 0.5f)) * scale; z = ((cell / 5 - 2) * 1.15f + 0.1f * (R() - 0.5f)) * scale;
                y = (0.5f + 0.9f * layer) * scale;
                q = SoftQuaternion.FromAxisAngle(new SoftVector3(R() - 0.5f, 4f, R() - 0.5f).NormalizeOr(SoftVector3.UnitY), 6.28f * R());
            }
            else if (layout == "spread")
            {
                // spread: 16 per layer on a 4 x 4 grid of 2 m cells with jitter, layers 1 m apart, any rotation
                int layer = k / 16, cell = k % 16;
                x = ((cell % 4 - 1.5f) * 2f + 1.2f * (R() - 0.5f)) * scale; z = ((cell / 4 - 1.5f) * 2f + 1.2f * (R() - 0.5f)) * scale;
                y = (0.8f + 1.0f * layer) * scale;
                q = SoftQuaternion.FromAxisAngle(new SoftVector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).NormalizeOr(SoftVector3.UnitY), 6.28f * R());
            }
            else
            {
                // heap: rings of 8 around a 1.6 m circle, 1.2 m apart in height, any rotation; they fall into a cone
                int layer = k / 8, slot = k % 8;
                float a = 6.2832f * (slot + 0.5f * (layer & 1)) / 8f;
                float rad = layout == "narrow" ? 0.7f : 1.6f;
                x = (rad * MathF.Cos(a) + 0.2f * (R() - 0.5f)) * scale; z = (rad * MathF.Sin(a) + 0.2f * (R() - 0.5f)) * scale;
                y = (1f + 1.2f * layer) * scale;
                q = SoftQuaternion.FromAxisAngle(new SoftVector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).NormalizeOr(SoftVector3.UnitY), 6.28f * R());
            }
            uint id = (uint)(10 + k);
            var def = hull is not null ? SoftBodyDefinition.ConvexHull(id, hull, mass, m)
                : kind == "cylinder" ? SoftBodyDefinition.Cylinder(id, 0.4f * scale, 0.5f * scale, 0.8f * scale, 12, mass, m)
                : SoftBodyDefinition.Box(id, new SoftVector3(0.5f, 0.4f, 0.5f) * scale, mass, m);
            world.AddBody(def, new SoftBodyState(new(x, y, z), q));
            ids[k] = id;
        }
        return world;
    }

    internal static int Run(string[] args)
    {
        string kind = args.Length > 1 ? args[1] : "frustum";
        int count = int.Parse(Program.Option(args, "--count") ?? "200", C);
        int ticks = int.Parse(Program.Option(args, "--ticks") ?? "3000", C);
        int threads = int.Parse(Program.Option(args, "--threads") ?? "1", C);
        float F(string o, string d) => float.Parse(Program.Option(args, o) ?? d, C);
        var world = Build(kind, count, out var ids, Program.Option(args, "--layout") ?? "heap", F("--scale", "1"), F("--mass", "2"), F("--friction", "0.5"), F("--restitution", "0"), (int)F("--rate", "64"), F("--sleep-speed", "0.01"), F("--sleep-time", "0.5"), (uint)F("--seed", "5"));
        using var jobs = threads > 1 ? new Engine.Core.Jobs.JobScheduler(threads) : null;
        if (jobs is not null) world.Scheduler = jobs;
        int allAsleep = 0;
        var lastFeatures = new Dictionary<(uint, uint), HashSet<uint>>();
        var churn = new Dictionary<uint, int>();
        var touched = new Dictionary<uint, int>();
        int report = int.Parse(Program.Option(args, "--churn-from") ?? "1000", C);
        for (int t = 1; t <= ticks; t++)
        {
            world.Step();
            int awake = world.AwakeBodyCount;
            if (awake == 0 && allAsleep == 0) allAsleep = t;
            if (t % 100 == 0) Console.WriteLine($"tick {t} awake {awake}");
            if (t >= report && t < report + 200)
            {
                // Feature churn: a pair whose set of point features differs from the last tick.
                var now = new Dictionary<(uint, uint), HashSet<uint>>();
                foreach (var p in world.ContactDiagnostics())
                {
                    var key = (p.BodyA, p.BodyB);
                    if (!now.TryGetValue(key, out var set)) now[key] = set = new HashSet<uint>();
                    set.Add(p.Feature);
                }
                foreach (var (key, set) in now)
                {
                    foreach (uint id in new[] { key.Item1, key.Item2 }) touched[id] = touched.GetValueOrDefault(id) + 1;
                    if (lastFeatures.TryGetValue(key, out var old) && !old.SetEquals(set))
                        foreach (uint id in new[] { key.Item1, key.Item2 }) churn[id] = churn.GetValueOrDefault(id) + 1;
                }
                lastFeatures = now;
            }
            if (awake == 0 && t > report + 200) break;
        }
        // The loud bodies: for 64 more ticks, who resets the quiet count, with its speeds and contacts.
        if (world.AwakeBodyCount > 0 && Program.Option(args, "--loud") is { } loudText)
        {
            int loudTicks = int.Parse(loudText, C);
            var hits = new Dictionary<uint, int>();
            for (int t = 0; t < loudTicks; t++)
            {
                world.Step();
                foreach (uint id in ids)
                {
                    var st = world.GetSleepState(id);
                    if (st.Asleep || st.QuietTicks > 0) continue;
                    hits[id] = hits.GetValueOrDefault(id) + 1;
                    if (hits[id] <= 3)
                    {
                        var v = world.GetVelocity(id); var p = world.GetPose(id);
                        Console.WriteLine($"  loud t+{t} {id} p ({p.Position.X:F3},{p.Position.Y:F3},{p.Position.Z:F3}) v ({v.Linear.X:F4},{v.Linear.Y:F4},{v.Linear.Z:F4}) w ({v.Angular.X:F4},{v.Angular.Y:F4},{v.Angular.Z:F4})");
                        foreach (var cp in world.ContactDiagnostics().Where(cp => cp.BodyA == id || cp.BodyB == id))
                            Console.WriteLine($"      pair {cp.BodyA}/{cp.BodyB} f 0x{cp.Feature:x8} sep {cp.Separation:F5} s0 {cp.InitialSeparation:F5} n ({cp.Normal.X:F3},{cp.Normal.Y:F3},{cp.Normal.Z:F3}) λ {cp.NormalImpulse:F5}");
                    }
                }
            }
            Console.WriteLine("loud counts: " + string.Join(' ', hits.OrderByDescending(h => h.Value).Take(20).Select(h => $"{h.Key}:{h.Value}")));
        }
        Console.WriteLine($"kind {kind} count {count} allAsleep {(allAsleep > 0 ? allAsleep.ToString(C) : "never")} awake {world.AwakeBodyCount}");
        // The awake bodies: speeds, and the share of their pair-ticks whose features changed (ticks report..report+199).
        var awakeIds = ids.Where(id => !world.GetSleepState(id).Asleep).ToArray();
        float ra = 0f;
        foreach (uint id in awakeIds.Take(12))
        {
            var v = world.GetVelocity(id); var p = world.GetPose(id);
            Console.WriteLine($"  awake {id} y {p.Position.Y:F3} |v| {v.Linear.Length():F4} |w| {v.Angular.Length():F4} quiet {world.GetSleepState(id).QuietTicks} churn {churn.GetValueOrDefault(id)}/{touched.GetValueOrDefault(id)}");
            ra = Math.Max(ra, v.Angular.Length());
        }
        long ch = churn.Values.Sum(x => (long)x), to = touched.Values.Sum(x => (long)x);
        Console.WriteLine($"churn all bodies {ch}/{to} = {(to > 0 ? (double)ch / to : 0):P1}");
        return 0;
    }
}
