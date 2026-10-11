using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceCcdFixture(string Name, bool Passed, bool Accepted, string? Refusal, bool ReplayExact,
    bool Atomic, double PairMillimetres, double BowlMillimetres, RiceGrainStatistics Work);
internal sealed record RiceCcdReport(string Contract, bool Passed, bool FastBodyPileExact, int BaselineSubsteps,
    int MixedSubsteps, RiceCcdFixture[] Fixtures);
[JsonSerializable(typeof(RiceCcdReport))]
internal partial class CcdFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunSphereCcdFixtures(string output)
    {
        const long s = FixtureUnit; const RiceSolverMode solver = RiceSolverMode.SphereCcd;
        long r = new RiceGrainWorld(1, solver, RiceCollisionShape.Sphere).RadiusRaw >> 16;
        FixtureBody Body(long x, long y, long z = 0, long vx = 0, long vy = 0, long vz = 0)
            => new(new(x, y, z), new(0, 0, s), new(vx, vy, vz));
        var results = new List<RiceCcdFixture>();
        RiceGrainWorld Run(string name, FixtureBody[] bodies, Func<RiceGrainWorld, bool>? response = null,
            bool toss = false, string? refusal = null)
        {
            byte[] input = ColdSphereSnapshot(solver, bodies); var first = RiceGrainWorld.Load(input); var other = RiceGrainWorld.Load(input);
            byte[] before = first.Save(); var statistics = first.LastStatistics; var timings = first.LastTimings;
            string? failure = null, otherFailure = null;
            try { first.Step(toss); } catch (RigidBodyException e) { failure = e.Code; }
            try { other.Step(toss); } catch (RigidBodyException e) { otherFailure = e.Code; }
            bool exact = failure == otherFailure && first.Save().AsSpan().SequenceEqual(other.Save());
            bool atomic = failure is null || first.Save().AsSpan().SequenceEqual(before) && first.Tick == 0
                && first.LastStatistics == statistics && first.LastTimings == timings;
            if (failure is not null)
            {
                for (int retry = 0; retry < 2; retry++)
                {
                    string? repeated = null;
                    try { first.Step(toss); } catch (RigidBodyException e) { repeated = e.Code; }
                    exact &= repeated == failure && first.Save().AsSpan().SequenceEqual(before);
                    atomic &= first.LastStatistics == statistics && first.LastTimings == timings && first.Tick == 0;
                }
            }
            var oracle = Oracle(first); bool passed = failure == refusal && atomic && exact && oracle.Pair <= .2501 && oracle.Bowl <= .2501
                && (response is null || response(first));
            if (failure is null)
            {
                // Three suffix Ticks begin with a real W08 warm state. Compare
                // every accepted save, and any refusal must be transactional.
                var loaded = RiceGrainWorld.Load(first.Save());
                for (int tick = 0; tick < 3; tick++)
                {
                    byte[] snapshot = first.Save(); var stats = first.LastStatistics; var times = first.LastTimings;
                    string? a = null, b = null;
                    try { first.Step(); } catch (RigidBodyException e) { a = e.Code; }
                    try { loaded.Step(); } catch (RigidBodyException e) { b = e.Code; }
                    exact &= a == b && first.Save().AsSpan().SequenceEqual(loaded.Save());
                    if (a is not null) { atomic &= first.Save().AsSpan().SequenceEqual(snapshot) && first.LastStatistics == stats && first.LastTimings == times; break; }
                    var suffix = Oracle(first); passed &= suffix.Pair <= .2501 && suffix.Bowl <= .2501;
                    loaded = RiceGrainWorld.Load(first.Save());
                }
                passed &= exact && atomic;
            }
            results.Add(new(name, passed, failure is null, failure, exact, atomic, oracle.Pair, oracle.Bowl, other.LastStatistics));
            return other; // first accepted Tick, for performance/response comparison
        }
        var pile = new FixtureBody[16];
        for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++)
            pile[row * 4 + column] = Body(12 * s + column * 31 * s / 100, -4 * s + r, row * 31 * s / 100);
        var baseline = Run("stationary-floor-pile", pile);
        var mixed = Run("isolated-399cm-s-pile", [.. pile, Body(-8 * s, 20 * s, vx: 399 * s)]);
        bool pileExact = baseline.Save().AsSpan(48, 16 * 96).SequenceEqual(mixed.Save().AsSpan(48, 16 * 96))
            && baseline.LastStatistics.Substeps == mixed.LastStatistics.Substeps;
        Run("out-of-cell-192cm-s-crossing", [Body(-s, 8 * s, vx: 96 * s), Body(s, 8 * s, vx: -96 * s)],
            w => w.Tick == 1 && w.Grains[0].Position.XRaw < w.Grains[1].Position.XRaw
                && Math.Abs(w.Grains[0].Velocity.XRaw >> 16) < 96 * s);
        Run("post-impulse-new-partner", [Body(-2 * r - 32, 8 * s, vx: 120 * s), Body(0, 8 * s), Body(3 * s / 5, 8 * s)],
            w => w.Tick == 1 && w.LastStatistics.CandidateExpansions > 0);
        Run("terminal-repair-outside-body", [Body(0, 8 * s), Body(2 * r + 128, 8 * s),
            Body(4 * r + 256, 8 * s, vx: -4 * s), Body(20 * s, 0)],
            w => w.Tick == 1 && w.LastStatistics.PositionIterations > 0 && (w.Grains[3].Position.XRaw >> 16) == 20 * s
                && w.Grains[3].Position.ZRaw == 0);
        Run("coherent-64cm-s-translation", [Body(-s, 8 * s, vx: 64 * s), Body(s, 8 * s, vx: 64 * s)],
            w => w.Tick == 1 && w.LastStatistics.Substeps == 1);
        Run("fast-floor-approach", [Body(12 * s, -4 * s + r + s / 2, vy: -160 * s)],
            w => w.Tick == 1 && w.Grains[0].Position.YRaw >> 16 >= -4 * s + r - 1638);
        Run("fast-bowl-approach", [Body(0, r + s / 2, vy: -160 * s)], w => w.Tick == 1);
        Run("curved-bowl-toss", [Body(0, r + s / 20), Body(s / 2, r + s / 10)], w => w.Tick == 1, toss: true);
        Run("separating-near-speed-atomic", [Body(-r + 32, 8 * s, vx: -399 * s), Body(r - 32, 8 * s, vx: 399 * s)],
            refusal: "RICE_SWEEP_SPEED");
        Run("late-position-atomic", [Body(64 * s - 128, 20 * s, vx: 20 * s)], refusal: "RICE_POSITION");
        // 16 is a legal historical warm-step input. It is only a hint: v8 must
        // never choose a width below S/32 or skip its finite refusal boundary.
        byte[] tinyWarm = baseline.Save(); BitConverter.GetBytes(16L).CopyTo(tinyWarm, 40);
        var tiny = RiceGrainWorld.Load(tinyWarm); var tinyLoad = RiceGrainWorld.Load(tinyWarm);
        byte[] tinyBefore = tiny.Save(); string? tinyFailure = null, tinyOtherFailure = null;
        try { tiny.Step(); } catch (RigidBodyException e) { tinyFailure = e.Code; }
        try { tinyLoad.Step(); } catch (RigidBodyException e) { tinyOtherFailure = e.Code; }
        bool tinyExact = tinyFailure == tinyOtherFailure && tiny.Save().AsSpan().SequenceEqual(tinyLoad.Save());
        bool tinyAtomic = tinyFailure is null || tiny.Save().AsSpan().SequenceEqual(tinyBefore)
            && tiny.LastStatistics == default && tiny.LastTimings == default;
        long tinyStep = BitConverter.ToInt64(tiny.Save(), 40); var tinyOracle = Oracle(tiny);
        bool tinyPassed = tinyExact && tinyAtomic && (tinyFailure is null ? (tinyStep == 0 || tinyStep >= 32)
            && tiny.LastStatistics.Substeps <= 32 : tinyFailure == "RICE_SWEEP_SPEED" || tinyFailure == "RICE_CONTACT_RESIDUAL")
            && tinyOracle.Pair <= .2501 && tinyOracle.Bowl <= .2501;
        results.Add(new("saved-16raw-step-hint-bound", tinyPassed, tinyFailure is null, tinyFailure, tinyExact, tinyAtomic,
            tinyOracle.Pair, tinyOracle.Bowl, tiny.LastStatistics));
        var report = new RiceCcdReport("physics-rice-sphere-ccd-fixtures-v1", pileExact && results.All(x => x.Passed), pileExact,
            baseline.LastStatistics.Substeps, mixed.LastStatistics.Substeps, results.ToArray());
        string json = JsonSerializer.Serialize(report, CcdFixtureJson.Default.RiceCcdReport);
        File.WriteAllText(Path.Combine(output, "ccd-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }
}
