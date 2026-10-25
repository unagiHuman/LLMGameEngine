using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record RiceLocalFixtureStep(int AttemptedTick, bool Accepted, string? Refusal,
    bool Passed, bool WorkerExact, bool? LoadSuffixExact, bool? Atomic, bool BoundsAndOracle,
    bool? ResponseObserved, double MaximumPairMillimetres, double MaximumBowlMillimetres,
    int LocalGroups, int BodyIntegrations, int PredictionRestarts, int JobPhases, int JobBatches,
    bool? UnaffectedPileExact = null, int? AdditionalBodyIntegrations = null);
internal sealed record RiceLocalFixtureResult(string Name, string Description, string Expectation,
    int Grains, string InputSha256, bool Passed, string Finding, RiceLocalFixtureStep[] Steps);
internal sealed record RiceLocalFixtureReport(string Contract, string SimulationContract, string Runtime,
    int[] Workers, int MaximumTicksPerFixture, bool Passed, bool DispatchedJobsObserved,
    bool PredictionRestartLimitExercised, string PredictionRestartLimitFinding, RiceLocalFixtureResult[] Fixtures);
[JsonSerializable(typeof(RiceLocalFixtureReport))]
internal partial class LocalFixtureJson : JsonSerializerContext { }

internal static partial class Program
{
    private const long FixtureUnit = 65536;
    private readonly record struct FixtureVector(long X = 0, long Y = 0, long Z = 0);
    private readonly record struct FixtureBody(FixtureVector Position, FixtureVector Axis,
        FixtureVector Velocity = default, FixtureVector Momentum = default);
    private sealed record LocalFixture(string Name, string Description, FixtureBody[] Bodies,
        string Expectation = "accepted-or-atomic-boundary-guard", int Ticks = 4,
        Func<RiceGrainWorld, bool>? Response = null, bool Toss = false);
    private sealed record FixtureAttempt(bool Accepted, string? Refusal, byte[] Save,
        bool Atomic, bool BoundsAndOracle, double Pair, double Bowl);
    private sealed record FixtureRun(RiceLocalFixtureResult Result, byte[][] Saves);

    // These are deliberately short input contracts, separate from the normal throughput run.
    // All custom bytes are cold W05; the first accepted Tick supplies a real warm load checkpoint.
    private static int RunLocalFixtures(string output)
    {
        const long s = FixtureUnit;
        var z = new FixtureVector(0, 0, s);
        FixtureBody Body(long x, long y, long zz, long vx = 0, long vy = 0, long vz = 0,
            long mx = 0, long my = 0, long mz = 0, FixtureVector? direction = null)
            => new(new(x, y, zz), direction ?? z, new(vx, vy, vz), new(mx, my, mz));
        var pile = new FixtureBody[16];
        for (int row = 0; row < 4; row++) for (int column = 0; column < 4; column++)
            pile[row * 4 + column] = Body((2 * column - 3) * 11 * s / 100, s / 5, (2 * row - 3) * 26 * s / 100);
        FixtureBody[] mixed = [.. pile, Body(-8 * s, 20 * s, 0, 399 * s)];
        var overflow = new FixtureBody[1000]; Array.Fill(overflow, Body(0, 8 * s, 0));
        LocalFixture[] fixtures =
        [
            new("stationary-pile-baseline", "Sixteen initially resting grains; baseline for the independent fast Body.", pile, "accepted"),
            new("fast-isolated-with-pile", "A 399 cm/s Body high above the lip must not add microsteps to the resting pile.", mixed, "accepted"),
            new("out-of-cell-crossing", "Centers start 2 cm apart, outside the old Cell neighborhood. Ballistic endpoints would exchange order and separate again within one Tick.",
                [Body(-s, 8 * s, 0, 96 * s), Body(s, 8 * s, 0, -96 * s)], "accepted-collision",
                Response: w => PairResponse(w, 96 * s)),
            new("out-of-cell-fast-crossing", "The same crossing at relative 320 cm/s requires predictive contact impulses to reduce nearby motion before acceptance.",
                [Body(-s, 8 * s, 0, 160 * s), Body(s, 8 * s, 0, -160 * s)], "accepted-collision",
                Response: w => PairResponse(w, 160 * s)),
            new("separating-speed-guard", "Centers initially overlap by approximately 0.2 mm, within the unchanged 0.25 mm cap, and move apart at relative 798 cm/s without closing impulses. Overlapping start bounds retain one local group; the minimum nearby-motion budget must refuse atomically. This is a guard check, not completed CCD coverage.",
                [Body(-9 * s / 100, 8 * s, 0, -399 * s), Body(9 * s / 100, 8 * s, 0, 399 * s)], "atomic-speed-guard", Ticks: 1),
            new("three-body-impulse-direction", "Two unequal incoming impulses redirect the central Body and invalidate its original motion envelope.",
                [Body(-55 * s / 100, 8 * s, 0, 60 * s), Body(0, 8 * s, 0), Body(55 * s / 100, 8 * s, s / 25, -35 * s)],
                "accepted-or-atomic-boundary-or-restart-guard"),
            new("stationary-com-endpoint-rotation", "Zero initial COM velocity with transverse angular momentum; rotating capsule endpoints must participate in the local sweep.",
                [Body(0, s / 4, 0, my: 2 * s)],
                Response: w => w.Grains[0].Axis.XRaw != 0),
            new("fast-floor-drop", "An initially horizontal capsule falls 160 cm/s toward the independent floor outside the bowl.",
                [Body(12 * s, -3 * s / 2, 0, vy: -160 * s, direction: new FixtureVector(s, 0, 0))], "accepted-collision",
                Response: w => w.Grains[0].Velocity.YRaw > (-160 * s << 16)),
            new("lip-minus-one-raw", "Both segment endpoints start one Q16 raw below the open lip, with outward and upward velocity.",
                [Body(7 * s, 3 * s - 1, 0, 4 * s, 16 * s)]),
            new("lip-plus-one-raw", "The neighboring placement is one Q16 raw above the open lip; gravity and prescribed finite contact features still apply.",
                [Body(7 * s, 3 * s + 1, 0, 4 * s, 16 * s)]),
            new("candidate-capacity-atomic", "One thousand coincident swept bounds exceed the 65,536 candidate limit before publication, including a proposed toss.",
                overflow, "atomic-candidate-overflow", Ticks: 1, Toss: true)
        ];
        using var one = new JobScheduler(1); using var four = new JobScheduler(4);
        var runs = new List<FixtureRun>();
        foreach (var fixture in fixtures) runs.Add(RunLocalFixture(fixture, one, four));
        var baseline = runs[0]; var independent = runs[1];
        var comparedSteps = independent.Result.Steps.ToArray();
        for (int i = 0; i < comparedSteps.Length; i++)
        {
            bool exact = i < baseline.Result.Steps.Length && baseline.Result.Steps[i].Accepted && comparedSteps[i].Accepted
                && baseline.Saves[i].AsSpan(44, pile.Length * 96).SequenceEqual(independent.Saves[i].AsSpan(44, pile.Length * 96));
            int extra = i < baseline.Result.Steps.Length
                ? comparedSteps[i].BodyIntegrations - baseline.Result.Steps[i].BodyIntegrations : int.MaxValue;
            bool separateGroup = i < baseline.Result.Steps.Length && comparedSteps[i].LocalGroups == baseline.Result.Steps[i].LocalGroups + 1;
            comparedSteps[i] = comparedSteps[i] with
            { Passed = comparedSteps[i].Passed && exact && separateGroup && extra is >= 0 and <= 1, UnaffectedPileExact = exact, AdditionalBodyIntegrations = extra };
        }
        runs[1] = independent with { Result = independent.Result with
        { Passed = comparedSteps.All(t => t.Passed), Steps = comparedSteps,
            Finding = comparedSteps.All(t => t.Passed) ? "Pile body bytes match the baseline; the independent Body adds at most one integration per Tick."
                : "Independent-body microstep or pile-authority comparison failed; inspect each short Tick." } };
        var limitRefusals = runs.SelectMany(r => r.Result.Steps).Where(t => t.Refusal == "RICE_PREDICTION_RESTART_LIMIT").ToArray();
        bool restartLimit = limitRefusals.Length > 0;
        var report = new RiceLocalFixtureReport("physics-rice-local-fixtures-v1", RiceGrainWorld.LocalContactsContractId,
            "CoreCLR", [1, 4], 4, runs.All(r => r.Result.Passed),
            runs.SelectMany(r => r.Result.Steps).Any(t => t.JobBatches > 0), restartLimit,
            restartLimit ? limitRefusals.All(t => t.Atomic == true && t.WorkerExact && t.LoadSuffixExact != false)
                ? "The restart-limit refusal retained Save, statistics and timings."
                : "A restart-limit refusal failed its atomic or worker/load comparison."
                : "No public-input fixture reached all 16 prediction restarts; the limit-refusal branch remains unexercised.",
            runs.Select(r => r.Result).ToArray());
        string json = JsonSerializer.Serialize(report, LocalFixtureJson.Default.RiceLocalFixtureReport);
        File.WriteAllText(Path.Combine(output, "local-fixtures.json"), json); Console.WriteLine(json);
        return report.Passed ? 0 : 1;
    }

    private static bool PairResponse(RiceGrainWorld world, long incoming)
    {
        var grains = world.Grains;
        return grains[0].Position.XRaw <= grains[1].Position.XRaw + RiceGrainWorld.MaximumPenetrationRaw
            && grains[0].Velocity.XRaw < (incoming << 16) && grains[1].Velocity.XRaw > (-incoming << 16);
    }

    private static byte[] ColdLocalSnapshot(FixtureBody[] bodies)
    {
        byte[] source = new RiceGrainWorld(bodies.Length, RiceSolverMode.LocalContacts, RiceCollisionShape.Capsule, 64).Save();
        if (SnapshotDataOffset(source) != 44 || BitConverter.ToInt32(source, 32) != 0 || BitConverter.ToInt64(source, 36) != 0)
            throw new InvalidOperationException("RICE_LOCAL_FIXTURE_COLD_FORMAT");
        static void Put(byte[] bytes, int offset, FixtureVector vector)
        {
            BitConverter.GetBytes(vector.X).CopyTo(bytes, offset); BitConverter.GetBytes(vector.Y).CopyTo(bytes, offset + 8);
            BitConverter.GetBytes(vector.Z).CopyTo(bytes, offset + 16);
        }
        for (int i = 0; i < bodies.Length; i++)
        {
            int offset = 44 + i * 96; var body = bodies[i];
            Put(source, offset, body.Position); Put(source, offset + 24, body.Axis);
            Put(source, offset + 48, body.Velocity); Put(source, offset + 72, body.Momentum);
        }
        return source;
    }

    private static FixtureRun RunLocalFixture(LocalFixture fixture, JobScheduler one, JobScheduler four)
    {
        byte[] input = ColdLocalSnapshot(fixture.Bodies);
        var first = RiceGrainWorld.Load(input); var parallel = RiceGrainWorld.Load(input);
        RiceGrainWorld? suffix = null;
        var steps = new List<RiceLocalFixtureStep>(); var saves = new List<byte[]>();
        for (int tick = 1; tick <= fixture.Ticks; tick++)
        {
            bool toss = fixture.Toss && tick == 1;
            var a = AttemptLocalFixture(first, one, toss); var b = AttemptLocalFixture(parallel, four, toss);
            bool workers = a.Accepted == b.Accepted && a.Refusal == b.Refusal && a.Save.AsSpan().SequenceEqual(b.Save);
            bool? load = null;
            if (suffix is not null)
            {
                var loaded = AttemptLocalFixture(suffix, four, toss);
                load = loaded.Accepted == a.Accepted && loaded.Refusal == a.Refusal && loaded.Save.AsSpan().SequenceEqual(a.Save)
                    && (loaded.Accepted || loaded.Atomic);
            }
            else if (a.Accepted)
            { suffix = RiceGrainWorld.Load(a.Save); load = suffix.Save().AsSpan().SequenceEqual(a.Save); }
            bool expected = a.Accepted
                ? fixture.Expectation is not ("atomic-speed-guard" or "atomic-candidate-overflow")
                : fixture.Expectation switch
                {
                    "atomic-speed-guard" => a.Refusal == "RICE_SWEEP_SPEED",
                    "atomic-candidate-overflow" => a.Refusal == "RICE_PAIR_COUNT",
                    "accepted-or-atomic-boundary-guard" => a.Refusal is "RICE_SWEEP_SPEED" or "RICE_LOCAL_REPAIR_MOVEMENT" or "RICE_LOCAL_CONTACT_RESIDUAL",
                    "accepted-or-atomic-boundary-or-restart-guard" => a.Refusal is "RICE_SWEEP_SPEED" or "RICE_LOCAL_REPAIR_MOVEMENT" or "RICE_LOCAL_CONTACT_RESIDUAL" or "RICE_PREDICTION_RESTART_LIMIT",
                    _ => false
                };
            bool? response = a.Accepted && fixture.Response is not null && tick == 1 ? fixture.Response(first) : null;
            bool valid = a.Accepted ? a.BoundsAndOracle && b.BoundsAndOracle : a.Atomic && b.Atomic;
            bool passed = expected && valid && workers && load != false && response != false;
            var work = first.LastStatistics;
            steps.Add(new(tick, a.Accepted, a.Refusal, passed, workers, load, a.Accepted ? null : a.Atomic && b.Atomic,
                a.BoundsAndOracle && b.BoundsAndOracle, response, a.Pair, a.Bowl, work.LocalGroups,
                work.BodyIntegrations, work.PredictionRestarts, work.JobPhases, work.JobBatches));
            saves.Add(a.Save);
            if (!a.Accepted || !b.Accepted) break;
        }
        bool all = steps.Count > 0 && steps.All(s => s.Passed);
        string finding = steps.Any(s => !s.Accepted)
            ? "Refusal retained accepted state when Atomic is true; this route did not demonstrate a completed CCD collision."
            : fixture.Response is not null ? "Accepted short trajectory, response, worker equality and warm load suffix checked."
                : "Accepted short trajectory, fresh geometric bounds, worker equality and warm load suffix checked.";
        return new(new(fixture.Name, fixture.Description, fixture.Expectation, fixture.Bodies.Length,
            Convert.ToHexStringLower(SHA256.HashData(input)), all, finding, steps.ToArray()), saves.ToArray());
    }

    private static FixtureAttempt AttemptLocalFixture(RiceGrainWorld world, JobScheduler scheduler, bool toss)
    {
        byte[] before = world.Save(); var statistics = world.LastStatistics; var timings = world.LastTimings; long tick = world.Tick;
        try
        {
            world.StepJobs(scheduler, toss); var oracle = Oracle(world);
            bool bounds = world.Tick == tick + 1 && oracle.Pair <= .2501 && oracle.Bowl <= .2501;
            foreach (var grain in world.Grains)
            {
                bool Bound(Engine.Physics.PhysicsVector3 vector, long limit) => Math.Abs(vector.XRaw) <= limit
                    && Math.Abs(vector.YRaw) <= limit && Math.Abs(vector.ZRaw) <= limit;
                bounds &= Bound(grain.Position, 64L << 32) && Bound(grain.Velocity, 400L << 32)
                    && Bound(grain.AngularVelocity, 512L << 32);
            }
            return new(true, null, world.Save(), true, bounds, oracle.Pair, oracle.Bowl);
        }
        catch (RigidBodyException error)
        {
            byte[] after = world.Save();
            return new(false, error.Message, after, world.Tick == tick && before.AsSpan().SequenceEqual(after)
                && world.LastStatistics == statistics && world.LastTimings == timings, false, 0, 0);
        }
    }
}
