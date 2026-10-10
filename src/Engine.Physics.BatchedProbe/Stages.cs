using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    // Fixed before the first run. The inverse bound applies to these well-conditioned systems,
    // not to every positive definite input. The World keeps its existing experimental bounds.
    private const long InverseOracleTolerance = 128, SolutionOracleTolerance = 1024;
    private const long BlockResidualCap = S / 65536, RestEnergyGrowthCapRaw = S / 1024;
    private sealed record StageCell(string Name, BatchedSolverSettings Settings, int Workers);
    private sealed record StageTrace(byte[] Initial, byte[][] Saves, Quality Maximum, string Digest, int[] ProofCounts);
    private static BatchedSolverSettings StageSettings(BatchedJointSolveMode joint = BatchedJointSolveMode.LocalBlocks,
        BatchedConstraintSchedule schedule = BatchedConstraintSchedule.Canonical,
        BatchedCollisionMode collision = BatchedCollisionMode.FullSubsteps) => new()
        { JointSolveMode = joint, ConstraintSchedule = schedule, CollisionMode = collision };
    private static StageCell[] StageCells() =>
    [
        new("scalar-canonical-full", StageSettings(BatchedJointSolveMode.ScalarRows), 0),
        new("block-canonical-full", StageSettings(), 0),
        new("block-colored-serial-full", StageSettings(schedule: BatchedConstraintSchedule.Colored), 0),
        new("block-colored-jobs4-full", StageSettings(schedule: BatchedConstraintSchedule.Colored), 4),
        new("block-colored-jobs4-swept", StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: BatchedCollisionMode.SweptPairs), 4)
    ];
    private static BatchedRigidWorld StageWorld(Fixture fixture, BatchedSolverSettings settings) =>
        new(fixture.Bodies, fixture.Planes, fixture.Joints, fixture.Gravity, settings);
    private static void StageStep(BatchedRigidWorld world, JobScheduler? scheduler, BodyImpulse[] inputs)
    { if (scheduler is null) world.Step(inputs); else world.StepJobs(scheduler, inputs); }
    private static Quality MergeQuality(Quality a, Quality b) => new(Math.Max(a.Contact, b.Contact), Math.Max(a.Anchor, b.Anchor),
        Math.Max(a.Axis, b.Axis), Math.Max(a.Limit, b.Limit), Math.Max(a.Contacts, b.Contacts), b.JointId,
        Math.Max(a.AbsoluteHingeAngle, b.AbsoluteHingeAngle));
    private static string StageDigest(byte[] initial, IEnumerable<byte[]> saves)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); hash.AppendData(SHA256.HashData(initial));
        foreach (byte[] save in saves) hash.AppendData(SHA256.HashData(save));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static bool StageBodiesEqual(ContactBody[] first, ContactBody[] second) => first.Length == second.Length
        && first.Zip(second).All(pair => pair.First.State == pair.Second.State && pair.First.IsStatic == pair.Second.IsStatic
            && pair.First.Geometry?.ShapeKind == pair.Second.Geometry?.ShapeKind && pair.First.Geometry?.Dimensions == pair.Second.Geometry?.Dimensions);
    private static void WriteStageSettings(Utf8JsonWriter writer, BatchedSolverSettings settings, int workers)
    {
        writer.WriteString("jointSolveMode", settings.JointSolveMode.ToString()); writer.WriteString("constraintSchedule", settings.ConstraintSchedule.ToString());
        writer.WriteString("collisionMode", settings.CollisionMode.ToString()); writer.WriteNumber("workers", workers);
        writer.WriteNumber("substeps", settings.Substeps); writer.WriteNumber("velocityIterations", settings.VelocityIterations);
    }
    private static void StageFixtureFields(Utf8JsonWriter writer, Fixture fixture)
    {
        writer.WriteString("fixture", fixture.Name); writer.WriteNumber("bodyCount", fixture.Bodies.Length); writer.WriteNumber("jointCount", fixture.Joints.Length);
        writer.WriteNumber("planeCount", fixture.Planes.Length); writer.WriteNumber("ragdollCount", fixture.Ragdolls);
        writer.WriteStartArray("gravityRaw"); writer.WriteNumberValue(fixture.Gravity.XRaw); writer.WriteNumberValue(fixture.Gravity.YRaw); writer.WriteNumberValue(fixture.Gravity.ZRaw); writer.WriteEndArray();
        writer.WriteString("fixtureScope", "Fixed public primitive metadata and impulse sequence; no sleep/motors; adjacent Joint endpoint pairs excluded. Ragdoll fixtures retain the existing15Body/14Joint recipe. Chain and pair fixtures have their own explicit zero or boundary gravity.");
    }
    private static void WriteStageStatistics(Utf8JsonWriter writer, BatchedSolverStatistics statistics)
    {
        writer.WriteNumber("localBlockCount", statistics.LocalBlockCount); writer.WriteNumber("blockFallbackCount", statistics.BlockFallbackCount);
        writer.WriteNumber("colorCount", statistics.ColorCount); writer.WriteNumber("maximumColorWidth", statistics.MaximumColorWidth);
        writer.WriteNumber("scheduledJobCount", statistics.ScheduledJobCount); writer.WriteBoolean("scheduleReused", statistics.ScheduleReused);
        writer.WriteNumber("broadphaseBuilds", statistics.BroadphaseBuilds); writer.WriteNumber("narrowphasePasses", statistics.NarrowphasePasses);
        writer.WriteNumber("candidatePairCount", statistics.CandidatePairCount); writer.WriteNumber("contactCount", statistics.ContactCount);
        writer.WriteNumber("constraintCount", statistics.ConstraintCount); writer.WriteNumber("rowCount", statistics.RowCount);
        writer.WriteNumber("nonconflictProofCount", statistics.NonconflictProofCount);
    }
    private static void StageCounters(BatchedRigidWorld world, BatchedSolverSettings settings)
    {
        var statistics = world.LastStatistics;
        Require(statistics.Substeps == 4 && statistics.VelocityIterations == 8 && statistics.NarrowphasePasses == 5, "stage-selected-budget-and-fresh-narrowphase");
        Require(statistics.BroadphaseBuilds == (settings.CollisionMode == BatchedCollisionMode.SweptPairs ? 2 : 5), "stage-actual-broadphase-builds-including-final-quality");
        if (settings.ConstraintSchedule == BatchedConstraintSchedule.Colored && statistics.ConstraintCount > 0)
            Require(statistics.NonconflictProofCount > 0, "actual-colored-dynamic-endpoint-proof");
    }

    internal static bool VerifyStages(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteNumber("fixedTicks", Ticks); writer.WriteNumber("inverseOracleToleranceRaw", InverseOracleTolerance);
        writer.WriteNumber("solutionOracleToleranceRaw", SolutionOracleTolerance); writer.WriteNumber("blockResidualCapRaw", BlockResidualCap);
        writer.WriteStartObject("localBlockMath");
        try { VerifyLocalBlockMath(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteStartArray("stageFixtures");
        foreach (string name in new[] { "ragdoll4", "ragdoll1", "hinge-limit", "dense64", "connected-chain43" })
        {
            writer.WriteStartObject(); Fixture fixture = name == "connected-chain43" ? StageChain() : Make(name); StageFixtureFields(writer, fixture);
            writer.WriteStartArray("trajectories");
            var canonical = VerifyStageTrajectory(writer, fixture, StageSettings(), 0, null, false);
            var colored = VerifyStageTrajectory(writer, fixture, StageSettings(schedule: BatchedConstraintSchedule.Colored), 0, null, false);
            passed &= canonical is not null && colored is not null;
            foreach (int workers in new[] { 1, 2, 4 })
                passed &= VerifyStageTrajectory(writer, fixture, StageSettings(schedule: BatchedConstraintSchedule.Colored), workers, colored, name == "connected-chain43") is not null;
            writer.WriteEndArray(); writer.WriteStartObject("restartAndFork");
            try
            {
                Require(canonical is not null && colored is not null, "restart-requires-complete-authority");
                VerifyStageRestart(fixture, canonical!, 0); VerifyStageRestart(fixture, colored!, 4);
                writer.WriteNumber("exactSuffixTicks", 32); writer.WriteNumber("forkIndependentOwners", 2); writer.WriteString("status", "passed");
            }
            catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
            writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("legacyCodecAndRejections");
        try { VerifyStageCodec(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteStartObject("lateFailureHeldRetry");
        try { VerifyStageFailure(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteStartArray("sweptPairFixtures");
        foreach (string name in new[] { "fast-approach", "rotating-box", "contact-swap", "velocity-cap-gravity-boundary", "rest-sphere-min", "rest-box-min" })
            passed &= VerifyStageCollision(writer, name);
        writer.WriteEndArray();
        writer.WriteString("scope", "Fixed experimental bounds and primitive fixtures. LocalBlocks and ScalarRows are different numerical methods; Canonical and Colored can differ by constraint order. Colored serial and workers1/2/4 compare complete Save at every Tick; worker count is excluded from snapshots. FullSubsteps and SweptPairs compare complete warm/state authority after public Load/Save normalization of the collision mode alone. Fresh exact narrowphase remains at every substep and final quality. No CCD/tunneling certification outside the fixed approach fixture, no host/512ragdoll certification.");
        return passed;
    }

    private static StageTrace? VerifyStageTrajectory(Utf8JsonWriter writer, Fixture fixture, BatchedSolverSettings settings,
        int workers, StageTrace? expected, bool requireParallel)
    {
        writer.WriteStartObject(); WriteStageSettings(writer, settings, workers);
        int completed = 0, reusedTicks = 0, maxBlocks = 0, maxColors = 0, maxWidth = 0, maxJobs = 0; string? failure = null;
        Quality maximum = default; byte[]? initial = null; var saves = new List<byte[]>(Ticks); var qualities = new List<Quality>(Ticks); var proofs = new List<int>(Ticks);
        BatchedSolverStatistics statistics = default;
        try
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = StageWorld(fixture, settings); initial = world.Save();
            if (workers > 0) Require(expected is not null && initial.AsSpan().SequenceEqual(expected.Initial), "worker-initial-full-save-exact");
            for (int tick = 0; tick < Ticks; tick++)
            {
                StageStep(world, scheduler, fixture.Inputs[tick]); byte[] save = world.Save();
                if (expected is not null) Require(save.AsSpan().SequenceEqual(expected.Saves[tick]), "colored-worker-full-save-tick" + (tick + 1));
                else { var quality = Inspect(fixture, world.Bodies); qualities.Add(quality); maximum = MergeQuality(maximum, quality); Require(Within(quality), "stage-fresh-quality-tick" + (tick + 1)); }
                StageCounters(world, settings); statistics = world.LastStatistics;
                if (fixture.Joints.Length > 0) Require(statistics.LocalBlockCount > 0
                    && statistics.BlockFallbackCount < settings.Substeps * statistics.LocalBlockCount, "actual-inverted-local-block-used-this-tick");
                if (expected is not null) Require(statistics.NonconflictProofCount == expected.ProofCounts[tick], "worker-nonconflict-proof-count-exact");
                maxBlocks = Math.Max(maxBlocks, statistics.LocalBlockCount); maxColors = Math.Max(maxColors, statistics.ColorCount);
                maxWidth = Math.Max(maxWidth, statistics.MaximumColorWidth); maxJobs = Math.Max(maxJobs, statistics.ScheduledJobCount);
                if (statistics.ScheduleReused) reusedTicks++;
                saves.Add(save); proofs.Add(statistics.NonconflictProofCount); completed++;
            }
            if (fixture.Joints.Length > 0) Require(maxBlocks > 0, "actual-local-block-adoption");
            if (settings.ConstraintSchedule == BatchedConstraintSchedule.Colored) Require(maxColors > 0, "actual-color-schedule");
            if (requireParallel) Require(maxColors >= 2 && maxWidth >= 17 && maxJobs > 0 && reusedTicks > 0, "connected-chain-multiple-fixed16-ranges-and-reuse-adopted");
            if (expected is not null) maximum = expected.Maximum;
        }
        catch (Exception error) { failure = Error(error); }
        writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("completedTicks", completed);
        writer.WriteNumber("maximumLocalBlockCount", maxBlocks); writer.WriteNumber("maximumColorCount", maxColors); writer.WriteNumber("maximumObservedColorWidth", maxWidth);
        writer.WriteNumber("maximumScheduledJobCount", maxJobs); writer.WriteNumber("scheduleReusedTicks", reusedTicks);
        writer.WriteNumber("exactWorkerComparedTicks", expected is not null ? completed : 0); WriteStageStatistics(writer, statistics); WriteQuality(writer, maximum);
        writer.WriteStartArray("nonconflictProofCountByTick"); foreach (int proof in proofs) writer.WriteNumberValue(proof); writer.WriteEndArray();
        writer.WriteStartArray("serialQualityTicks"); for (int i = 0; i < qualities.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", i + 1); WriteQuality(writer, qualities[i]); writer.WriteEndObject(); } writer.WriteEndArray();
        string? digest = initial is null ? null : StageDigest(initial, saves); writer.WriteString("initialAndTickSaveTraceSha256", digest);
        if (saves.Count > 0) writer.WriteString("finalSaveSha256", Hash(saves[^1])); writer.WriteEndObject();
        return failure is null && initial is not null && digest is not null ? new(initial, saves.ToArray(), maximum, digest, proofs.ToArray()) : null;
    }

    private static void VerifyStageRestart(Fixture fixture, StageTrace trace, int workers)
    {
        using var scheduler = workers == 0 ? null : new JobScheduler(workers);
        var resumed = BatchedRigidWorld.Load(trace.Saves[15]); Require(resumed.Save().AsSpan().SequenceEqual(trace.Saves[15]), "stage-midpoint-codec-exact");
        for (int tick = 16; tick < Ticks; tick++) { StageStep(resumed, scheduler, fixture.Inputs[tick]); Require(resumed.Save().AsSpan().SequenceEqual(trace.Saves[tick]), "stage-mid-load-full-save-suffix"); }
        var fork = resumed.Fork(); byte[] held = resumed.Save(); Require(fork.Save().AsSpan().SequenceEqual(held), "stage-fork-complete-warm-save");
        StageStep(fork, scheduler, []); Require(resumed.Save().AsSpan().SequenceEqual(held) && fork.Tick == resumed.Tick + 1, "stage-fork-independent-owner");
    }
    private static Fixture StageChain()
    {
        var shape = RigidGeometry.Sphere(S / 8); var bodies = Enumerable.Range(0, 44).Select(i =>
            RigidShapeMassProperties.CreateBody((uint)i + 1, S, shape, new((i - 22) * S / 2, 2 * S, 0), isStatic: i == 0)).ToArray();
        var joints = Enumerable.Range(0, 43).Select(i => new JointDefinition((uint)i + 1, JointKind.BallSocket, (uint)i + 1, (uint)i + 2,
            new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default)).ToArray();
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray(); inputs[0] = [new(44, new(0, S / 256, 0), default)];
        return new("connected-chain43", bodies, [], joints, default, inputs, 0);
    }

    // This changes only the documented V2/V3/V4 collision enum and exercises the public codec.
    // It retains every Body, contact warm lane, Joint warm lane and Tick byte.
    private static byte[] FullCollisionSave(byte[] save)
    {
        Require(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8, 4)) is 2 or 3 or 4, "normalization-v2-v3-or-v4-required");
        int mode = BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(108, 4)); Require(mode is 0 or 1, "normalization-known-collision-mode");
        byte[] normalized = (byte[])save.Clone(); BinaryPrimitives.WriteInt32LittleEndian(normalized.AsSpan(108, 4), 0); Rehash(normalized);
        var world = BatchedRigidWorld.Load(normalized); byte[] canonical = world.Save();
        Require(world.Settings.CollisionMode == BatchedCollisionMode.FullSubsteps && canonical.AsSpan().SequenceEqual(normalized), "public-normalized-codec-canonical");
        return canonical;
    }
    private static byte[] LegacyScalarSave(byte[] save)
    {
        if (BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8, 4)) == 4) save = SurfaceLegacyV3Save(save);
        Require(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8, 4)) is 2 or 3
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(100, 4)) == 0 && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(104, 4)) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(108, 4)) == 0, "legacy-normalization-scalar-canonical-full-v2-or-v3");
        byte[] legacy = new byte[save.Length - 12]; save.AsSpan(0, 100).CopyTo(legacy); save.AsSpan(112, save.Length - 112 - 32).CopyTo(legacy.AsSpan(100));
        BinaryPrimitives.WriteInt32LittleEndian(legacy.AsSpan(8, 4), 1);
        string contract = "physics-batched-local-q32-bias-softness-sub4-v1-experimental|" + Fix64.ContractId + "|" + PhysicsMath.ContractId + "|"
            + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId;
        SHA256.HashData(Encoding.UTF8.GetBytes(contract)).CopyTo(legacy, 12); Rehash(legacy); return legacy;
    }
    // V2 has the same payload layout as V3; only its contract fingerprint and
    // version change. Its collision enum still excludes the new speculative mode.
    private static byte[] LegacyV2Save(byte[] save)
    {
        if (BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8, 4)) == 4) save = SurfaceLegacyV3Save(save);
        Require(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8, 4)) is 2 or 3
            && BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(108, 4)) is 0 or 1, "legacy-v2-known-layout-and-collision-mode");
        byte[] legacy = (byte[])save.Clone(); BinaryPrimitives.WriteInt32LittleEndian(legacy.AsSpan(8, 4), 2);
        string contract = "physics-batched-block-color-swept-q32-v2-experimental|" + Fix64.ContractId + "|" + PhysicsMath.ContractId + "|"
            + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId;
        SHA256.HashData(Encoding.UTF8.GetBytes(contract)).CopyTo(legacy, 12); Rehash(legacy); return legacy;
    }
    private static void VerifyStageCodec(Utf8JsonWriter writer)
    {
        var settings = StageSettings(BatchedJointSolveMode.ScalarRows); var empty = new BatchedRigidWorld([], [], [], default, settings);
        byte[] emptyLegacy = LegacyScalarSave(empty.Save()); var emptyLoaded = BatchedRigidWorld.Load(emptyLegacy);
        Require(emptyLoaded.Save().AsSpan().SequenceEqual(emptyLegacy), "empty-legacy-codec-exact");
        byte[] emptyLegacyV2 = LegacyV2Save(empty.Save()); var emptyLoadedV2 = BatchedRigidWorld.Load(emptyLegacyV2);
        Require(emptyLoadedV2.Save().AsSpan().SequenceEqual(emptyLegacyV2), "empty-legacy-v2-codec-exact");
        var fixture = Make("hinge-limit"); var scalar = StageWorld(fixture, settings);
        for (int tick = 0; tick < 16; tick++) { scalar.Step(fixture.Inputs[tick]); Require(scalar.LastStatistics.LocalBlockCount == 0, "scalar-mode-local-block-count-zero"); }
        byte[] legacy = LegacyScalarSave(scalar.Save()); var loaded = BatchedRigidWorld.Load(legacy);
        Require(loaded.Save().AsSpan().SequenceEqual(legacy) && loaded.Settings.JointSolveMode == BatchedJointSolveMode.ScalarRows
            && loaded.Settings.ConstraintSchedule == BatchedConstraintSchedule.Canonical && loaded.Settings.CollisionMode == BatchedCollisionMode.FullSubsteps, "warm-legacy-codec-and-settings");
        byte[] legacyV2 = LegacyV2Save(scalar.Save()); var loadedV2 = BatchedRigidWorld.Load(legacyV2);
        Require(loadedV2.Save().AsSpan().SequenceEqual(legacyV2) && loadedV2.Settings == settings, "warm-legacy-v2-codec-and-settings");
        for (int tick = 16; tick < Ticks; tick++)
        {
            scalar.Step(fixture.Inputs[tick]); loaded.Step(fixture.Inputs[tick]); loadedV2.Step(fixture.Inputs[tick]);
            Require(LegacyScalarSave(scalar.Save()).AsSpan().SequenceEqual(loaded.Save()) && StageBodiesEqual(scalar.Bodies, loaded.Bodies), "legacy-full-warm-suffix-exact");
            Require(LegacyV2Save(scalar.Save()).AsSpan().SequenceEqual(loadedV2.Save()) && StageBodiesEqual(scalar.Bodies, loadedV2.Bodies), "legacy-v2-full-warm-suffix-exact");
        }
        byte[] owner = scalar.Save(); string? Reject(byte[] bytes) { try { BatchedRigidWorld.Load(bytes); return null; } catch (Exception error) { return Error(error); } }
        foreach (int offset in new[] { 100, 104, 108 })
        {
            byte[] invalid = (byte[])owner.Clone(); BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(offset, 4), offset == 108 ? 3 : 2); Rehash(invalid);
            Require(Reject(invalid) == "BATCHED_SETTINGS", "invalid-mode-enum-rejected");
        }
        byte[] version = (byte[])owner.Clone(); BinaryPrimitives.WriteInt32LittleEndian(version.AsSpan(8, 4), 5); Rehash(version);
        Require(Reject(version) == "BATCHED_SNAPSHOT_VERSION" && owner.AsSpan().SequenceEqual(scalar.Save()), "unknown-version-rejected-owner-held");
        var sweptSettings = StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: BatchedCollisionMode.SweptPairs);
        byte[] oldSwept = LegacyV2Save(StageWorld(fixture, sweptSettings).Save()); var oldSweptLoaded = BatchedRigidWorld.Load(oldSwept);
        Require(oldSweptLoaded.Save().AsSpan().SequenceEqual(oldSwept) && oldSweptLoaded.Settings == sweptSettings, "legacy-v2-block-colored-swept-codec-and-settings");
        byte[] oldFull = LegacyV2Save(StageWorld(fixture, StageSettings(schedule: BatchedConstraintSchedule.Colored)).Save());
        Require(FullCollisionSave(oldSwept).AsSpan().SequenceEqual(oldFull), "legacy-v2-normalization-retains-version-fingerprint-and-payload");
        byte[] oldSpeculative = (byte[])oldSwept.Clone(); BinaryPrimitives.WriteInt32LittleEndian(oldSpeculative.AsSpan(108, 4), 2); Rehash(oldSpeculative);
        Require(Reject(oldSpeculative) == "BATCHED_SNAPSHOT_MODE", "legacy-v2-speculative-mode-refused");
        writer.WriteString("legacyFixture", "hinge-limit"); writer.WriteNumber("legacyPrefixTicks", 16); writer.WriteNumber("legacyExactSuffixTicks", 16);
        writer.WriteString("legacyEmptySaveSha256", Hash(emptyLegacy)); writer.WriteString("legacyWarmSaveSha256", Hash(legacy));
        writer.WriteString("legacyFinalSaveSha256", Hash(loaded.Save())); writer.WriteString("legacyV2EmptySaveSha256", Hash(emptyLegacyV2));
        writer.WriteString("legacyV2WarmSaveSha256", Hash(legacyV2)); writer.WriteString("legacyV2FinalSaveSha256", Hash(loadedV2.Save()));
        writer.WriteNumber("invalidEnumsRejected", 3); writer.WriteNumber("legacyV2ModesPreserved", 3); writer.WriteNumber("legacyV2NewModesRefused", 1);
        writer.WriteString("legacyScope", "Artificial V1/V2 schemas from current scalar warm authority using the documented old fingerprints; V2 also preserves block/color/swept modes and rejects speculative mode. Prior products are not rebuilt or timed.");
    }
    private static void VerifyStageFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S)));
        var fixture = chain with { Name = "late-drift-chain-and-contact", Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] };
        var settings = StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: BatchedCollisionMode.SweptPairs);
        var world = StageWorld(fixture, settings); Require(world.Contacts.Length > 0, "late-failure-initial-contact-present");
        byte[] held = world.Save(); var statistics = world.LastStatistics; string? observed = null; using var scheduler = new JobScheduler(4);
        try { world.StepJobs(scheduler); } catch (Exception error) { observed = Error(error); }
        Require(observed == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()), "late-drift-canonical-failure-complete-owner-held");
        int drained = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref drained)); scheduler.Schedule(graph).Complete();
        Require(drained == 1, "failed-step-scheduler-drained-and-reusable");
        var reference = BatchedRigidWorld.Load(held); BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)];
        world.StepJobs(scheduler, retry); reference.Step(retry);
        Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "failed-candidate-reset-and-retry-full-warm-save-exact");
        Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0, "retry-actual-chain-jobs");
        writer.WriteString("observedFailure", observed); writer.WriteString("heldSaveSha256", Hash(held)); writer.WriteString("retrySaveSha256", Hash(world.Save()));
        writer.WriteNumber("drainProbeCompletedJobs", drained); WriteStageStatistics(writer, world.LastStatistics);
    }

    private static Fixture StageCollisionFixture(string name)
    {
        if (name.StartsWith("rest-", StringComparison.Ordinal)) return Make(name);
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray(); var sphere = RigidGeometry.Sphere(S / 8);
        if (name == "velocity-cap-gravity-boundary")
        {
            inputs[0] = [new(1, new(S / 512, 0, 0), default)];
            return new(name, [RigidShapeMassProperties.CreateBody(1, S, sphere, new(0, S, 0), new(32 * S, 0, 0))], [], [], new(-S, 0, 0), inputs, 0);
        }
        if (name == "fast-approach") return new(name,
            [RigidShapeMassProperties.CreateBody(1, S, sphere, new(-S / 8 - S / 64, S, 0), new(S, 0, 0)),
             RigidShapeMassProperties.CreateBody(2, S, sphere, new(S / 8 + S / 64, S, 0), new(-S, 0, 0))], [], [], default, inputs, 0);
        if (name == "contact-swap") return new(name,
            [RigidShapeMassProperties.CreateBody(1, S, sphere, new(-S / 4 + S / 2048, S, 0), isStatic: true),
             RigidShapeMassProperties.CreateBody(2, S, sphere, new(0, S, 0), new(S / 8, 0, 0)),
             RigidShapeMassProperties.CreateBody(3, S, sphere, new(S / 4 + S / 128, S, 0), isStatic: true)], [], [], default, inputs, 0);
        if (name == "rotating-box")
        {
            var box = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S / 4, S / 8, S / 8)), new(-S / 4, S, 0));
            box = box with { State = box.State with { AngularMomentum = new(0, 0, RigidShapeMassProperties.BodyInertia(box).M33Raw / 2) } };
            return new(name, [box, RigidShapeMassProperties.CreateBody(2, S, sphere, new(S / 8 + S / 2048, S, 0), isStatic: true)], [], [], default, inputs, 0);
        }
        throw new ArgumentException("stage-collision-fixture");
    }
    private static bool VerifyStageCollision(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject(); var fixture = StageCollisionFixture(name); StageFixtureFields(writer, fixture); bool rest = name.StartsWith("rest-", StringComparison.Ordinal);
        bool velocityBoundary = name == "velocity-cap-gravity-boundary";
        int ticks = rest ? 64 : velocityBoundary ? 1 : 8, completed = 0, contactTicks = 0; string? failure = null; Quality maximum = default;
        bool initialLeft = false, observedRight = false, finalLeft = false, orientationChanged = false; BigInteger energyMaximum = 0;
        var full = StageWorld(fixture, StageSettings(schedule: BatchedConstraintSchedule.Colored));
        var swept = StageWorld(fixture, StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: BatchedCollisionMode.SweptPairs));
        using var scheduler = new JobScheduler(4); var normalizedSaves = new List<byte[]>(ticks);
        BigInteger initialEnergy = rest ? RestEnergyRaw(fixture, full.Bodies) : 0;
        try
        {
            initialLeft = full.Contacts.Any(c => c.BodyA == 1 && c.BodyB == 2);
            for (int tick = 0; tick < ticks; tick++)
            {
                BodyImpulse[] input = tick < fixture.Inputs.Length ? fixture.Inputs[tick] : [];
                full.StepJobs(scheduler, input); swept.StepJobs(scheduler, input);
                byte[] normalized = FullCollisionSave(swept.Save()); Require(normalized.AsSpan().SequenceEqual(full.Save()) && StageBodiesEqual(full.Bodies, swept.Bodies), "full-vs-swept-complete-warm-state-tick" + (tick + 1));
                StageCounters(full, full.Settings); StageCounters(swept, swept.Settings); var q = Inspect(fixture, swept.Bodies); maximum = MergeQuality(maximum, q);
                Require(Within(q), "swept-fresh-quality"); if (q.Contacts > 0) contactTicks++;
                var contacts = swept.Contacts; observedRight |= contacts.Any(c => c.BodyA == 2 && c.BodyB == 3);
                finalLeft = contacts.Any(c => c.BodyA == 1 && c.BodyB == 2);
                var current = swept.Bodies; orientationChanged |= current[0].State.Orientation != fixture.Bodies[0].State.Orientation;
                if (name == "fast-approach") Require(current[0].State.Position.XRaw <= current[1].State.Position.XRaw, "approach-centers-did-not-pass-through");
                if (rest)
                {
                    Require(q.Contact <= S / 1024, "rest-independent-Sover1024-target");
                    BigInteger growth = RestEnergyRaw(fixture, current) - initialEnergy; energyMaximum = BigInteger.Max(energyMaximum, growth);
                    Require(growth <= RestEnergyGrowthCapRaw, "no-input-rest-energy-growth-fixed-cap");
                }
                normalizedSaves.Add(normalized); completed++;
            }
            if (!rest && !velocityBoundary) Require(contactTicks > 0 && swept.LastStatistics.CandidatePairCount > 0, "actual-new-body-pair-contact-and-swept-candidates");
            if (velocityBoundary) Require(swept.Bodies[0].State.Velocity.XRaw == 32 * S + S / 512 - S / 64, "boundary-input-gravity-order-preserved");
            if (name == "fast-approach") Require(swept.Bodies[0].State.Velocity.XRaw <= S / 2 && swept.Bodies[1].State.Velocity.XRaw >= -S / 2, "approach-normal-response-observed");
            if (name == "rotating-box") Require(orientationChanged, "actual-rotation-observed");
            if (name == "contact-swap") Require(initialLeft && observedRight && !finalLeft, "old-contact-left-and-new-contact-right-observed");
            var loaded = BatchedRigidWorld.Load(swept.Save()); byte[] held = loaded.Save(); loaded.StepJobs(scheduler);
            var fork = swept.Fork(); fork.StepJobs(scheduler); Require(loaded.Save().AsSpan().SequenceEqual(fork.Save()) && swept.Tick == ticks && held.AsSpan().SequenceEqual(swept.Save()), "swept-load-fork-independent-exact-continuation");
        }
        catch (Exception error) { failure = Error(error); }
        writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("plannedTicks", ticks);
        writer.WriteNumber("completedTicks", completed); writer.WriteNumber("normalizedFullSaveComparedTicks", completed); writer.WriteNumber("bodyContactTicks", contactTicks);
        writer.WriteBoolean("initialLeftContact", initialLeft); writer.WriteBoolean("newRightContactObserved", observedRight); writer.WriteBoolean("finalLeftContact", finalLeft);
        writer.WriteBoolean("orientationChanged", orientationChanged); WriteQuality(writer, maximum); WriteStageStatistics(writer, swept.LastStatistics);
        writer.WriteString("normalizedCompletedSaveDigest", StageDigest(FullCollisionSave(StageWorld(fixture, swept.Settings).Save()), normalizedSaves));
        if (rest) { writer.WriteNumber("restEnergyGrowthCapRaw", RestEnergyGrowthCapRaw); writer.WriteString("maximumRestEnergyGrowthRaw", energyMaximum.ToString()); }
        writer.WriteEndObject(); return failure is null;
    }
    private static BigInteger RestEnergyRaw(Fixture fixture, ContactBody[] bodies)
    {
        // Translation, potential and uniform primitive angular energy are independent exact
        // BigInteger rationals. Local momentum uses the public quaternion matrix without
        // intermediate rounded transforms; the complete energy is rounded once.
        StageRational energy = StageRational.Zero;
        foreach (var body in bodies.Where(b => !b.IsStatic))
        {
            var state = body.State;
            BigInteger v2 = (BigInteger)state.Velocity.XRaw * state.Velocity.XRaw + (BigInteger)state.Velocity.YRaw * state.Velocity.YRaw + (BigInteger)state.Velocity.ZRaw * state.Velocity.ZRaw;
            BigInteger gravityDot = (BigInteger)fixture.Gravity.XRaw * state.Position.XRaw + (BigInteger)fixture.Gravity.YRaw * state.Position.YRaw + (BigInteger)fixture.Gravity.ZRaw * state.Position.ZRaw;
            energy += new StageRational(state.Definition.MassRaw * (v2 - 2 * gravityDot), 2 * (BigInteger)S * S);
            var rotation = state.Orientation.ToMatrix3(); long[] r = [rotation.M11Raw, rotation.M12Raw, rotation.M13Raw, rotation.M21Raw, rotation.M22Raw, rotation.M23Raw, rotation.M31Raw, rotation.M32Raw, rotation.M33Raw];
            long[] momentum = [state.AngularMomentum.XRaw, state.AngularMomentum.YRaw, state.AngularMomentum.ZRaw]; var dimensions = state.Definition.Dimensions;
            BigInteger[] squared = [(BigInteger)dimensions.XRaw * dimensions.XRaw, (BigInteger)dimensions.YRaw * dimensions.YRaw, (BigInteger)dimensions.ZRaw * dimensions.ZRaw];
            for (int axis = 0; axis < 3; axis++)
            {
                BigInteger local = 0; for (int row = 0; row < 3; row++) local += (BigInteger)r[row * 3 + axis] * momentum[row];
                energy += state.Definition.Shape == RigidShape.Sphere
                    ? new StageRational(5 * local * local, 4 * state.Definition.MassRaw * squared[0])
                    : new StageRational(3 * local * local, 2 * state.Definition.MassRaw * (squared[(axis + 1) % 3] + squared[(axis + 2) % 3]));
            }
        }
        return StageRound(energy.N, energy.D);
    }

    internal static bool CostStages(Utf8JsonWriter writer)
    {
        bool passed = true; int passedCells = 0, workerComparisons = 0, sweptComparisons = 0;
        writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "ragdoll4", "dense64" })
        {
            var fixture = Make(name); byte[][]? coloredAuthority = null;
            foreach (StageCell cell in StageCells())
            {
                writer.WriteStartObject(); StageFixtureFields(writer, fixture); writer.WriteString("stage", cell.Name); WriteStageSettings(writer, cell.Settings, cell.Workers);
                var samples = new List<Sample>(Measured); string? failure = null; string phase = "setup"; int attemptedTick = 0, qualityTicks = 0;
                Quality maximum = default; BatchedSolverStatistics statistics = default; byte[]? final = null; string? replayDigest = null;
                try
                {
                    using var scheduler = cell.Workers == 0 ? null : new JobScheduler(cell.Workers); var world = StageWorld(fixture, cell.Settings);
                    phase = "warmup"; for (int tick = 0; tick < Warm; tick++) { attemptedTick = tick + 1; StageStep(world, scheduler, fixture.Inputs[tick]); }
                    long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long window = Stopwatch.GetTimestamp();
                    phase = "measurement";
                    for (int tick = Warm; tick < Ticks; tick++)
                    {
                        attemptedTick = tick + 1; long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                        StageStep(world, scheduler, fixture.Inputs[tick]); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                        samples.Add(new(elapsed, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                    }
                    double duration = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - allocation;
                    int[] collections = [GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2];
                    var times = samples.Select(s => s.Milliseconds).Order().ToArray(); writer.WriteNumber("windowMilliseconds", duration); writer.WriteNumber("meanMilliseconds", times.Average());
                    writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]); writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                    writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                    writer.WriteStartArray("collections"); foreach (int value in collections) writer.WriteNumberValue(value); writer.WriteEndArray();
                    phase = "untimed-replay-quality-and-authority"; final = world.Save(); statistics = world.LastStatistics; var replay = StageWorld(fixture, cell.Settings);
                    byte[] initial = replay.Save(); var saves = new byte[Ticks][];
                    for (int tick = 0; tick < Ticks; tick++)
                    {
                        attemptedTick = tick + 1; StageStep(replay, scheduler, fixture.Inputs[tick]); saves[tick] = replay.Save(); StageCounters(replay, cell.Settings);
                        if (cell.Name is "block-colored-jobs4-full" or "block-colored-jobs4-swept")
                        {
                            Require(coloredAuthority is not null, "cost-colored-serial-authority-required");
                            byte[] comparable = cell.Settings.CollisionMode == BatchedCollisionMode.SweptPairs ? FullCollisionSave(saves[tick]) : saves[tick];
                            Require(comparable.AsSpan().SequenceEqual(coloredAuthority![tick]), "cost-worker-or-swept-full-warm-state-exact-tick" + (tick + 1));
                        }
                        if (tick < Warm) continue; var q = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, q); Require(Within(q), "cost-independent-measured-tick-quality"); qualityTicks++;
                    }
                    Require(final.AsSpan().SequenceEqual(replay.Save()) && qualityTicks == Measured, "cost-exact-complete-replay"); replayDigest = StageDigest(initial, saves);
                    if (cell.Name == "block-colored-serial-full") coloredAuthority = saves;
                    if (cell.Name == "block-colored-jobs4-full") workerComparisons++;
                    if (cell.Name == "block-colored-jobs4-swept") sweptComparisons++;
                    passedCells++;
                }
                catch (Exception error) { passed = false; failure = Error(error); }
                writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; writer.WriteStartObject(); writer.WriteNumber("tick", Warm + i + 1);
                    writer.WriteNumber("milliseconds", sample.Milliseconds); writer.WriteNumber("allocatedBytes", sample.Bytes); writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteEndObject(); } writer.WriteEndArray();
                writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("untimedMeasuredQualityTicks", qualityTicks);
                if (failure is not null) { writer.WriteString("failurePhase", phase); writer.WriteNumber("failureTick", attemptedTick); }
                if (final is not null) writer.WriteString("finalSaveSha256", Hash(final)); writer.WriteString("untimedInitialAndTickSaveTraceSha256", replayDigest);
                WriteQuality(writer, maximum); WriteStageStatistics(writer, statistics); writer.WriteEndObject();
            }
        }
        writer.WriteEndArray(); writer.WriteNumber("passedCells", passedCells); writer.WriteNumber("plannedCells", 10); writer.WriteNumber("workerFullTraceComparisons", workerComparisons);
        writer.WriteNumber("sweptFullTraceComparisons", sweptComparisons); writer.WriteBoolean("comparisonComplete", passed && passedCells == 10 && workerComparisons == 2 && sweptComparisons == 2);
        writer.WriteString("scope", "Five fixed stages per ragdoll4/dense64, one window each, warm16/measure16, naturalGC/JIT. Scalar/LocalBlocks and Canonical/Colored have separate quality contracts with the same experimental hardcaps; their states need not be identical. Colored serial/Jobs4 and Full/Swept compare32 replay snapshots exactly, normalizing only collision-mode bytes through public Load/Save. Timed body includes Step/StepJobs and its own final fresh quality check; Save/getter/hash/JSON/independent oracle are outside timing. All-thread allocation and16 raw Tick samples retained, failed cells retain successful samples without speed ratios. No previous production comparison or512ragdoll result.");
        return passed && passedCells == 10 && workerComparisons == 2 && sweptComparisons == 2;
    }

    private readonly struct StageRational
    {
        internal readonly BigInteger N, D;
        internal StageRational(BigInteger n, BigInteger d)
        {
            if (d == 0) throw new DivideByZeroException(); if (d.Sign < 0) { n = -n; d = -d; }
            BigInteger gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(n), d); N = n / gcd; D = d / gcd;
        }
        internal static StageRational Zero => new(0, 1);
        public static StageRational operator +(StageRational a, StageRational b) => new(a.N * b.D + b.N * a.D, a.D * b.D);
        public static StageRational operator -(StageRational a, StageRational b) => new(a.N * b.D - b.N * a.D, a.D * b.D);
        public static StageRational operator *(StageRational a, StageRational b) => new(a.N * b.N, a.D * b.D);
        public static StageRational operator /(StageRational a, StageRational b) => new(a.N * b.D, a.D * b.N);
    }
    private static BigInteger StageRound(BigInteger numerator, BigInteger denominator)
    {
        Require(denominator > 0, "oracle-positive-denominator"); bool negative = numerator.Sign < 0;
        BigInteger quotient = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out BigInteger remainder);
        if (2 * remainder > denominator || 2 * remainder == denominator && !quotient.IsEven) quotient++;
        return negative ? -quotient : quotient;
    }
    private static StageRational[] StageInverseOracle(long[] raw, int dimension)
    {
        // Exact rational Gauss-Jordan with pivot row exchange: independent of the helper's
        // quantized LDL and triangular solves. No Fix64 arithmetic is used by this oracle.
        var rows = new StageRational[dimension, 2 * dimension];
        for (int i = 0; i < dimension; i++) for (int j = 0; j < 2 * dimension; j++) rows[i, j] = j < dimension ? new(raw[i * dimension + j], S) : new(j - dimension == i ? 1 : 0, 1);
        for (int column = 0; column < dimension; column++)
        {
            int pivot = column; while (pivot < dimension && rows[pivot, column].N == 0) pivot++; Require(pivot < dimension, "oracle-nonsingular-system");
            if (pivot != column) for (int j = 0; j < 2 * dimension; j++) (rows[pivot, j], rows[column, j]) = (rows[column, j], rows[pivot, j]);
            StageRational scale = rows[column, column]; for (int j = 0; j < 2 * dimension; j++) rows[column, j] /= scale;
            for (int i = 0; i < dimension; i++) if (i != column)
            { StageRational factor = rows[i, column]; for (int j = 0; j < 2 * dimension; j++) rows[i, j] -= factor * rows[column, j]; }
        }
        var inverse = new StageRational[dimension * dimension]; for (int i = 0; i < dimension; i++) for (int j = 0; j < dimension; j++) inverse[i * dimension + j] = rows[i, j + dimension];
        return inverse;
    }
    private static void VerifyLocalBlockMath(Utf8JsonWriter writer)
    {
        long[][] systems =
        [
            [2 * S, 0, 0, 0, 4 * S, 0, 0, 0, 8 * S],
            [4 * S, S, S, S, 3 * S, S, S, S, 2 * S],
            Enumerable.Range(0, 25).Select(i => i / 5 == i % 5 ? 6 * S : S).ToArray(),
            Enumerable.Range(0, 25).Select(i => i / 5 == i % 5 ? 4 * S : Math.Abs(i / 5 - i % 5) == 1 ? S : 0).ToArray()
        ];
        int checks = 0, values = 0; long maximumInverseError = 0, maximumSolutionError = 0;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); Span<byte> digestBytes = stackalloc byte[8];
        foreach (long[] matrix in systems)
        {
            int dimension = matrix.Length == 9 ? 3 : 5; var actual = new long[matrix.Length];
            Require(BatchedLocalBlock.TryInvertSymmetric(matrix, dimension, actual), "helper-spd-system-adopted"); checks++;
            StageRational[] oracle = StageInverseOracle(matrix, dimension);
            for (int i = 0; i < actual.Length; i++)
            {
                BigInteger ideal = StageRound(oracle[i].N * S, oracle[i].D); long error = checked((long)BigInteger.Abs(actual[i] - ideal));
                maximumInverseError = Math.Max(maximumInverseError, error); Require(error <= InverseOracleTolerance, "helper-vs-independent-rational-inverse-value" + i); values++;
                Require(actual[i] == actual[i % dimension * dimension + i / dimension], "helper-explicit-symmetric-inverse");
            }
            long[] residual = Enumerable.Range(0, dimension).Select(i => i % 2 == 0 ? S / (i + 2) : -S / (i + 2)).ToArray(); var delta = new long[dimension];
            BatchedLocalBlock.Multiply(actual, dimension, residual, delta);
            for (int i = 0; i < dimension; i++)
            {
                StageRational ideal = StageRational.Zero; for (int j = 0; j < dimension; j++) ideal += oracle[i * dimension + j] * new StageRational(residual[j], S);
                long error = checked((long)BigInteger.Abs(delta[i] - StageRound(ideal.N * S, ideal.D))); maximumSolutionError = Math.Max(maximumSolutionError, error);
                Require(error <= SolutionOracleTolerance, "helper-vs-independent-rational-solution-value" + i); values++;
            }
            var aliased = (long[])residual.Clone(); BatchedLocalBlock.Multiply(actual, dimension, aliased, aliased); Require(aliased.SequenceEqual(delta), "multiply-residual-output-alias"); checks++;
            var aliasedMatrix = (long[])matrix.Clone(); Require(BatchedLocalBlock.TryInvertSymmetric(aliasedMatrix, dimension, aliasedMatrix) && aliasedMatrix.SequenceEqual(actual), "inverse-input-output-alias"); checks++;
            foreach (long value in actual.Concat(delta)) { BinaryPrimitives.WriteInt64LittleEndian(digestBytes, value); digest.AppendData(digestBytes); }
        }
        foreach (long[] bad in new long[][] { new long[9], [-S, 0, 0, 0, S, 0, 0, 0, S], [S, 2 * S, 0, 2 * S, S, 0, 0, 0, S], Enumerable.Repeat(S, 25).ToArray() })
        {
            long[] output = Enumerable.Repeat(123L, bad.Length).ToArray(); Require(!BatchedLocalBlock.TryInvertSymmetric(bad, bad.Length == 9 ? 3 : 5, output) && output.All(x => x == 0), "non-spd-rejected-zero-result"); checks++;
        }
        bool invalid = false; try { BatchedLocalBlock.TryInvertSymmetric([S, 1, 0, 0, S, 0, 0, 0, S], 3, new long[9]); } catch (ArgumentException) { invalid = true; }
        Require(invalid, "asymmetric-matrix-rejected"); checks++;
        invalid = false; try { BatchedLocalBlock.TryInvertSymmetric(new long[4], 2, new long[4]); } catch (ArgumentException) { invalid = true; }
        Require(invalid, "unsupported-dimension-rejected"); checks++;
        bool overflow = false; try { BatchedLocalBlock.TryInvertSymmetric([1, 0, 0, 0, 1, 0, 0, 0, 1], 3, new long[9]); } catch (OverflowException) { overflow = true; }
        Require(overflow, "inverse-range-overflow-propagated"); checks++;
        long[] unchanged = [7, 8, 9]; overflow = false;
        try { BatchedLocalBlock.Multiply(Enumerable.Repeat(long.MaxValue, 9).ToArray(), 3, [long.MaxValue, long.MaxValue, long.MaxValue], unchanged); } catch (OverflowException) { overflow = true; }
        Require(overflow && unchanged.SequenceEqual(new long[] { 7, 8, 9 }), "multiply-overflow-no-partial-output"); checks++;
        foreach ((long a, long b) in new (long, long)[] { (0, 1), (1, 2), (-1, 0), (-2, -1), (long.MinValue, long.MaxValue), (long.MaxValue, long.MaxValue), (long.MinValue, long.MinValue) })
        { Require(BatchedLocalBlock.SymmetricAverage(a, b) == StageRound((BigInteger)a + b, 2), "signed-symmetric-average-independent-rne"); checks++; }
        long[] dense = [4 * S, S, S, S, 3 * S, S, S, S, 2 * S], rhs = [S, -S / 2, S / 3]; var inverse = new long[9]; var block = new long[3];
        Require(BatchedLocalBlock.TryInvertSymmetric(dense, 3, inverse), "dense-coupling-spd"); BatchedLocalBlock.Multiply(inverse, 3, rhs, block);
        var diagonal = new long[3]; for (int i = 0; i < 3; i++) diagonal[i] = checked((long)StageRound((BigInteger)rhs[i] * S, dense[i * 3 + i]));
        BigInteger Residual(long[] solution)
        {
            BigInteger maximum = 0; for (int i = 0; i < 3; i++) { BigInteger sum = 0; for (int j = 0; j < 3; j++) sum += (BigInteger)dense[i * 3 + j] * solution[j]; maximum = BigInteger.Max(maximum, BigInteger.Abs(StageRound(sum, S) - rhs[i])); } return maximum;
        }
        BigInteger blockResidual = Residual(block), diagonalResidual = Residual(diagonal);
        Require(blockResidual <= BlockResidualCap && diagonalResidual > S / 16 && blockResidual < diagonalResidual, "dense-coupling-block-residual-fixed-gate"); checks++;
        writer.WriteNumber("systems", systems.Length); writer.WriteNumber("dimension3Systems", 2); writer.WriteNumber("dimension5Systems", 2); writer.WriteNumber("oracleValuesCompared", values);
        writer.WriteNumber("passedChecks", checks); writer.WriteNumber("maximumInverseErrorRaw", maximumInverseError); writer.WriteNumber("maximumSolutionErrorRaw", maximumSolutionError);
        writer.WriteString("blockResidualRaw", blockResidual.ToString()); writer.WriteString("diagonalOnlyResidualRaw", diagonalResidual.ToString());
        writer.WriteString("actualInverseAndSolutionDigest", Convert.ToHexStringLower(digest.GetHashAndReset()));
        writer.WriteString("oracleScope", "Four fixed well-conditioned SPD3/5 systems and four nonSPD inputs; exact BigInteger rational Gauss-Jordan oracle, dense coupling gate independent of helper LDL. Direct helper property counts do not claim World reuse or performance.");
    }
}
