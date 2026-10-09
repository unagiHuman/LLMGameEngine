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
    private sealed record SurfaceTrace(byte[] Initial, byte[][] Saves, BatchedSolverStatistics[] Statistics, Quality Maximum);
    private static BatchedSolverSettings SurfaceSettings(BatchedContactSolveMode contact = BatchedContactSolveMode.SurfaceManifolds,
        BatchedCollisionMode collision = BatchedCollisionMode.SweptPairs) =>
        StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: collision) with { ContactSolveMode = contact };
    private static void WriteSurfaceSettings(Utf8JsonWriter writer, BatchedSolverSettings settings, int workers)
    { WriteStageSettings(writer, settings, workers); writer.WriteString("contactSolveMode", settings.ContactSolveMode.ToString()); }
    private static void WriteSurfaceStatistics(Utf8JsonWriter writer, BatchedSolverStatistics s)
    {
        WriteManifoldStatistics(writer, s); writer.WriteNumber("contactManifoldCount", s.ContactManifoldCount);
        writer.WriteNumber("surfaceFrictionFallbackCount", s.SurfaceFrictionFallbackCount);
    }
    private static void SurfaceCounters(BatchedRigidWorld world)
    {
        var s = world.LastStatistics;
        Require(s.ContactManifoldCount >= 0 && s.SurfaceFrictionFallbackCount >= 0, "surface-nonnegative-actual-counters");
        if (world.Settings.CollisionMode == BatchedCollisionMode.SpeculativeManifold) ManifoldCounters(world);
        else StageCounters(world, world.Settings);
        if (world.Settings.ContactSolveMode == BatchedContactSolveMode.PointRows)
            Require(s.ContactManifoldCount == 0 && s.SurfaceFrictionFallbackCount == 0, "point-mode-does-not-adopt-surface-scratch");
        else Require(s.ContactManifoldCount <= s.ContactCount, "surface-manifolds-retain-feature-normal-count");
    }

    internal static bool VerifySurfaceStages(Utf8JsonWriter writer)
    {
        bool passed = true, stopped = false; int serialTicks = 0, workerTicks = 0;
        writer.WriteNumber("fixedTicks", Ticks); writer.WriteNumber("supportEnergyGrowthCapRaw", RestEnergyGrowthCapRaw);
        writer.WriteNumber("ragdollEnergyGrowthCapRaw", ManifoldRagdollEnergyGrowthCapRaw);
        writer.WriteStartObject("surfaceMathOracle");
        try { VerifySurfaceMath(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; stopped = true; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteStartArray("fixtures");
        foreach (string name in new[] { "dense64", "ragdoll4", "ragdoll1", "surface-sliding-box", "surface-spinning-box",
            "surface-stack", "rest-box-min", "rest-sphere-min", "manifold-mixed-pairs", "surface-separated-no-friction" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name);
            if (stopped) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-acceptance-failed"); writer.WriteEndObject(); continue; }
            bool fixturePassed = true; var fixture = SurfaceFixture(name);
            var settings = SurfaceSettings(collision: name is "manifold-mixed-pairs" or "surface-separated-no-friction"
                ? BatchedCollisionMode.SpeculativeManifold : BatchedCollisionMode.SweptPairs);
            writer.WriteStartArray("trajectories"); var serial = VerifySurfaceTrajectory(writer, fixture, settings, Ticks, 0, null, null);
            if (serial is null) { fixturePassed = false; WriteManifoldWorkersNotRun(writer); }
            else
            {
                serialTicks += Ticks;
                foreach (int workers in new[] { 1, 2, 4 })
                {
                    if (VerifySurfaceTrajectory(writer, fixture, settings, Ticks, workers, serial, null) is null) fixturePassed = false;
                    else workerTicks += Ticks;
                }
            }
            writer.WriteEndArray(); writer.WriteStartObject("restartAndFork");
            if (serial is null) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "serial-quality-failed"); }
            else
            {
                try { VerifySurfaceRestart(fixture, serial); writer.WriteString("status", "passed"); writer.WriteNumber("exactLoadSuffixTicks", 8); writer.WriteNumber("exactForkSuffixTicks", 8); }
                catch (Exception error) { fixturePassed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
            }
            writer.WriteEndObject(); writer.WriteString("status", fixturePassed ? "passed" : "failed"); writer.WriteEndObject();
            if (!fixturePassed) { passed = false; stopped = true; }
        }
        writer.WriteEndArray(); writer.WriteStartArray("noInputEnergyFixtures");
        foreach (string name in new[] { "rest-box-min", "rest-sphere-min", "ragdoll1-no-input" })
        {
            if (stopped) { writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-acceptance-failed"); writer.WriteEndObject(); continue; }
            long cap = name == "ragdoll1-no-input" ? ManifoldRagdollEnergyGrowthCapRaw : RestEnergyGrowthCapRaw;
            if (VerifySurfaceTrajectory(writer, SurfaceFixture(name), SurfaceSettings(), 64, 0, null, cap) is null) { passed = false; stopped = true; }
            else serialTicks += 64;
        }
        writer.WriteEndArray(); writer.WriteStartObject("codecAndHeldFailure");
        if (stopped) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-acceptance-failed"); }
        else
        {
            try { VerifySurfaceCodec(writer); VerifySurfaceFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        }
        writer.WriteEndObject(); writer.WriteNumber("serialAcceptedTicks", serialTicks); writer.WriteNumber("exactWorkerComparedTicks", workerTicks);
        writer.WriteString("scope", "Focused SurfaceManifolds: all feature normal rows remain; one shared centroid circular friction pair and radius-bounded twist per eligible manifold. Fixed public fresh contact1/128m and Joint1/64 bounds, unchanged support1/1024m and no-input energy caps. Colored serial/workers1/2/4 compare complete Save on every32Tick; Load and two independent Fork owners compare complete8Tick suffixes. PointRows/SweptPairs and Surface/SweptPairs are different numerical contracts. Speculative mixed and initially separated cases are explicit quality checks, not cost adoption. Old suites/products are not rerun; no general feature stability, long-term energy, host64Hz or512ragdoll certification.");
        return passed;
    }

    private static Fixture SurfaceFixture(string name)
    {
        if (name is "dense64" or "ragdoll4" or "ragdoll1" or "rest-box-min" or "rest-sphere-min") return Make(name);
        if (name is "manifold-mixed-pairs" or "ragdoll1-no-input") return ManifoldFixture(name);
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray();
        if (name is "surface-sliding-box" or "surface-spinning-box")
        {
            var box = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S / 4, S / 8, 3 * S / 16)),
                new(0, S / 8, 0), name == "surface-sliding-box" ? new(S / 4, 0, S / 8) : default);
            if (name == "surface-spinning-box") box = box with { State = box.State with { AngularMomentum = new(0, RigidShapeMassProperties.BodyInertia(box).M22Raw / 2, 0) } };
            return new(name, [box], [new(Floor, PhysicsVector3.UnitY, 0)], [], new(0, -2 * S, 0), inputs, 0);
        }
        if (name == "surface-stack")
        {
            var box = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            var bodies = Enumerable.Range(0, 3).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1, S, box,
                new(0, (2 * i + 1) * S / 8, 0))).ToArray(); inputs[8] = [new(3, new(S / 128, 0, S / 256), default)];
            return new(name, bodies, [new(Floor, PhysicsVector3.UnitY, 0)], [], new(0, -2 * S, 0), inputs, 0);
        }
        if (name == "surface-separated-no-friction")
        {
            var sphere = RigidGeometry.Sphere(S / 8);
            return new(name, [RigidShapeMassProperties.CreateBody(1, S, sphere, new(-9 * S / 64, S, 0), new(S / 4, 0, S / 4)),
                RigidShapeMassProperties.CreateBody(2, S, sphere, new(9 * S / 64, S, 0), new(-S / 4, 0, -S / 4))], [], [], default, inputs, 0);
        }
        throw new ArgumentException("surface-fixture");
    }

    private static SurfaceTrace? VerifySurfaceTrajectory(Utf8JsonWriter writer, Fixture fixture, BatchedSolverSettings settings,
        int ticks, int workers, SurfaceTrace? expected, long? energyCap)
    {
        writer.WriteStartObject(); StageFixtureFields(writer, fixture); WriteSurfaceSettings(writer, settings, workers); writer.WriteNumber("plannedTicks", ticks);
        int completed = 0, contactTicks = 0, maximumManifolds = 0, maximumFeatures = 0, totalFrictionFallbacks = 0, maxJobs = 0;
        bool multiplePoints = false, separatedNoFrictionChecked = false; string? failure = null; Quality maximum = default;
        BigInteger maximumEnergyGrowth = 0; byte[]? initial = null; BatchedSolverStatistics last = default;
        var saves = new List<byte[]>(ticks); var statistics = new List<BatchedSolverStatistics>(ticks); var qualities = new List<Quality>(ticks); var energy = new List<BigInteger>(ticks);
        try
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = StageWorld(fixture, settings); initial = world.Save();
            Require(initial.AsSpan().SequenceEqual(BatchedRigidWorld.Load(initial).Save()), "surface-initial-full-codec-exact");
            if (expected is not null) Require(initial.AsSpan().SequenceEqual(expected.Initial), "surface-worker-initial-save-exact");
            BigInteger initialEnergy = energyCap is null ? 0 : ManifoldEnergyRaw(fixture, fixture.Bodies);
            if (fixture.Name == "surface-separated-no-friction") Require(world.Contacts.Length == 0, "surface-separated-fixture-starts-with-no-fresh-contact");
            for (int tick = 0; tick < ticks; tick++)
            {
                StageStep(world, scheduler, tick < fixture.Inputs.Length ? fixture.Inputs[tick] : []); byte[] save = world.Save(); SurfaceCounters(world); last = world.LastStatistics;
                if (expected is not null)
                {
                    Require(save.AsSpan().SequenceEqual(expected.Saves[tick]), "surface-worker-complete-warm-save-tick" + (tick + 1));
                    var authority = expected.Statistics[tick];
                    Require(last.ContactManifoldCount == authority.ContactManifoldCount && last.SurfaceFrictionFallbackCount == authority.SurfaceFrictionFallbackCount
                        && SameManifoldCounters(last, authority), "surface-worker-deterministic-contact-and-attempt-counters");
                }
                else
                {
                    var bodies = world.Bodies; var q = Inspect(fixture, bodies); maximum = MergeQuality(maximum, q); qualities.Add(q); Require(Within(q), "surface-independent-fresh-quality-tick" + (tick + 1));
                    if (q.Contacts > 0) contactTicks++;
                    var fresh = world.Contacts; multiplePoints |= fresh.GroupBy(c => (c.BodyA, c.BodyB, c.ChildA, c.ChildB)).Any(group => group.Count() > 1);
                    if (fixture.Name.StartsWith("rest-", StringComparison.Ordinal)) Require(q.Contact <= S / 1024, "surface-smallest-support-fixed-target");
                    if (fixture.Name == "surface-separated-no-friction" && tick == 0)
                    {
                        Require(last.SpeculativeContactCount > 0 && fresh.Length == 0, "surface-separated-predictive-normal-rows-exercised");
                        Require(bodies.Zip(fixture.Bodies).All(pair => pair.First.State.Velocity.ZRaw == pair.Second.State.Velocity.ZRaw
                            && pair.First.State.AngularMomentum == pair.Second.State.AngularMomentum), "surface-positive-gap-excludes-tangent-and-twist-friction");
                        separatedNoFrictionChecked = true;
                    }
                    if (energyCap is not null)
                    {
                        BigInteger growth = ManifoldEnergyRaw(fixture, bodies) - initialEnergy; energy.Add(growth); maximumEnergyGrowth = BigInteger.Max(maximumEnergyGrowth, growth);
                        Require(growth <= energyCap.Value, "surface-no-input-energy-fixed-growth-cap");
                    }
                }
                maximumManifolds = Math.Max(maximumManifolds, last.ContactManifoldCount); maximumFeatures = Math.Max(maximumFeatures, last.ContactCount);
                totalFrictionFallbacks = checked(totalFrictionFallbacks + last.SurfaceFrictionFallbackCount); maxJobs = Math.Max(maxJobs, last.ScheduledJobCount);
                saves.Add(save); statistics.Add(last); completed++;
            }
            if (expected is null)
            {
                if (fixture.Name is "surface-sliding-box" or "surface-spinning-box" or "surface-stack" or "dense64" or "rest-box-min")
                    Require(multiplePoints && maximumManifolds > 0 && maximumFeatures > maximumManifolds, "surface-multiple-feature-normals-share-fewer-friction-manifolds");
                if (fixture.Name is "surface-sliding-box" or "surface-spinning-box") Require(totalFrictionFallbacks == 0, "surface-targeted-centroid-2x2-path-no-scalar-fallback");
                if (fixture.Name == "surface-sliding-box")
                {
                    var start = fixture.Bodies[0].State.Velocity; var end = world.Bodies[0].State.Velocity;
                    Require((BigInteger)end.XRaw * end.XRaw + (BigInteger)end.ZRaw * end.ZRaw < (BigInteger)start.XRaw * start.XRaw + (BigInteger)start.ZRaw * start.ZRaw,
                        "surface-sliding-box-horizontal-speed-dissipates");
                }
                if (fixture.Name == "surface-spinning-box") Require(BigInteger.Abs(world.Bodies[0].State.AngularMomentum.YRaw)
                    < BigInteger.Abs(fixture.Bodies[0].State.AngularMomentum.YRaw), "surface-multiple-point-box-twist-dissipates");
                if (fixture.Name == "manifold-mixed-pairs") Require(contactTicks > 0 && maximumManifolds > 0, "surface-speculative-mixed-primitive-contact-observed");
                if (fixture.Name == "surface-separated-no-friction") Require(separatedNoFrictionChecked, "surface-separated-friction-exclusion-actually-checked");
            }
            else maximum = expected.Maximum;
        }
        catch (Exception error) { failure = Error(error); }
        writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("completedTicks", completed);
        writer.WriteNumber("exactWorkerComparedTicks", expected is null ? 0 : completed); writer.WriteNumber("serialFreshQualityTicks", qualities.Count);
        writer.WriteNumber("freshContactTicks", contactTicks); writer.WriteBoolean("multipleFreshFeaturePointsObserved", multiplePoints);
        writer.WriteBoolean("positiveGapTangentAndTwistExclusionChecked", separatedNoFrictionChecked); writer.WriteBoolean("qualityInheritedFromSerial", expected is not null);
        writer.WriteNumber("maximumContactManifolds", maximumManifolds); writer.WriteNumber("maximumFeatureNormalRows", maximumFeatures);
        writer.WriteNumber("totalSurfaceFrictionFallbacks", totalFrictionFallbacks); writer.WriteNumber("maximumScheduledJobs", maxJobs); WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, last);
        writer.WriteStartArray("serialQualityRawByTick"); foreach (var q in qualities) { writer.WriteStartArray(); writer.WriteNumberValue(q.Contact); writer.WriteNumberValue(q.Anchor); writer.WriteNumberValue(q.Axis); writer.WriteNumberValue(q.Limit); writer.WriteNumberValue(q.Contacts); writer.WriteEndArray(); } writer.WriteEndArray();
        writer.WriteStartArray("contactAndAttemptCountsByTick"); foreach (var s in statistics) { writer.WriteStartArray(); writer.WriteNumberValue(s.ContactCount); writer.WriteNumberValue(s.ContactManifoldCount); writer.WriteNumberValue(s.SurfaceFrictionFallbackCount);
            writer.WriteNumberValue(s.SolverNarrowphasePasses); writer.WriteNumberValue(s.QualityNarrowphasePasses); writer.WriteNumberValue(s.ManifoldFallbackCount); writer.WriteEndArray(); } writer.WriteEndArray();
        if (energyCap is not null)
        {
            writer.WriteNumber("energyGrowthCapRaw", energyCap.Value); writer.WriteString("maximumEnergyGrowthRaw", maximumEnergyGrowth.ToString());
            writer.WriteStartArray("noInputEnergyGrowthRawByTick"); foreach (BigInteger raw in energy) writer.WriteStringValue(raw.ToString()); writer.WriteEndArray();
        }
        if (initial is not null) writer.WriteString("initialAndCompletedSaveTraceSha256", StageDigest(initial, saves));
        if (saves.Count > 0) writer.WriteString("finalSaveSha256", Hash(saves[^1])); writer.WriteEndObject();
        return failure is null && initial is not null ? new(initial, saves.ToArray(), statistics.ToArray(), maximum) : null;
    }

    private static void VerifySurfaceRestart(Fixture fixture, SurfaceTrace trace)
    {
        int prefix = trace.Saves.Length - 8; byte[] held = trace.Saves[prefix - 1]; using var scheduler = new JobScheduler(4);
        var loaded = BatchedRigidWorld.Load(held); Require(loaded.Save().AsSpan().SequenceEqual(held), "surface-load-full-warm-codec-exact");
        var fork = loaded.Fork(); var serialFork = loaded.Fork(); Require(fork.Save().AsSpan().SequenceEqual(held) && serialFork.Save().AsSpan().SequenceEqual(held), "surface-two-fork-complete-warm-codec");
        for (int tick = prefix; tick < trace.Saves.Length; tick++)
        {
            BodyImpulse[] input = tick < fixture.Inputs.Length ? fixture.Inputs[tick] : [];
            loaded.StepJobs(scheduler, input); Require(fork.Save().AsSpan().SequenceEqual(tick == prefix ? held : trace.Saves[tick - 1]), "surface-fork-owner-independent-before-advance");
            fork.StepJobs(scheduler, input); serialFork.Step(input);
            Require(loaded.Save().AsSpan().SequenceEqual(trace.Saves[tick]) && fork.Save().AsSpan().SequenceEqual(trace.Saves[tick])
                && serialFork.Save().AsSpan().SequenceEqual(trace.Saves[tick]), "surface-load-and-fork-complete8tick-suffix");
        }
    }

    private static byte[] SurfaceLegacyV3Save(byte[] current)
    {
        Require(BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(8, 4)) == 4 && BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(112, 4)) == 0,
            "surface-v3-predecessor-only-point-rows-layout");
        byte[] legacy = new byte[current.Length - 4]; current.AsSpan(0, 112).CopyTo(legacy); current.AsSpan(116, current.Length - 116 - 32).CopyTo(legacy.AsSpan(112));
        BinaryPrimitives.WriteInt32LittleEndian(legacy.AsSpan(8, 4), 3);
        string contract = "physics-batched-speculative-manifold-q32-v3-experimental|" + Fix64.ContractId + "|" + PhysicsMath.ContractId + "|"
            + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId;
        SHA256.HashData(Encoding.UTF8.GetBytes(contract)).CopyTo(legacy, 12); Rehash(legacy); return legacy;
    }
    private static void VerifySurfaceCodec(Utf8JsonWriter writer)
    {
        Require(new BatchedSolverSettings().ContactSolveMode == BatchedContactSolveMode.PointRows, "surface-default-remains-point-rows");
        var fixture = SurfaceFixture("surface-sliding-box"); var surface = StageWorld(fixture, SurfaceSettings());
        for (int tick = 0; tick < 8; tick++) surface.Step(); byte[] good = surface.Save();
        Require(BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(8, 4)) == 4 && BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(112, 4)) == 1
            && BatchedRigidWorld.Load(good).Save().AsSpan().SequenceEqual(good), "surface-v4-explicit-mode-and-warm-codec-exact");
        byte[] bad = (byte[])good.Clone(); BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(112, 4), 2); Rehash(bad); string? rejected = null;
        try { BatchedRigidWorld.Load(bad); } catch (Exception error) { rejected = Error(error); }
        Require(rejected == "BATCHED_SETTINGS" && surface.Save().AsSpan().SequenceEqual(good), "surface-invalid-contact-mode-rejected-owner-held");
        // This controlled single Body/Plane owner has one trailing153byte surface record.
        // Validate its key/count before mutating only its radius and twist fields.
        int surfaceRecord = good.Length - 32 - 153;
        Require(BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(surfaceRecord - 4, 4)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(surfaceRecord, 4)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(surfaceRecord + 4, 4)) == Floor
            && BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(surfaceRecord + 24, 4)) == 0,
            "surface-codec-tamper-controlled-one-trailing-record-layout");
        byte[] badTwist = (byte[])good.Clone(); BinaryPrimitives.WriteInt64LittleEndian(badTwist.AsSpan(surfaceRecord + 137, 8), 1);
        BinaryPrimitives.WriteInt64LittleEndian(badTwist.AsSpan(surfaceRecord + 145, 8), 0); Rehash(badTwist); string? twistRejected = null;
        try { BatchedRigidWorld.Load(badTwist); } catch (Exception error) { twistRejected = Error(error); }
        Require(twistRejected == "BATCHED_SURFACE_WARM_IMPULSE" && surface.Save().AsSpan().SequenceEqual(good), "surface-rehashed-zero-radius-nonzero-twist-rejected-owner-held");
        string? invalidSettings = null; try { StageWorld(fixture, SurfaceSettings() with { ContactSolveMode = (BatchedContactSolveMode)(-1) }); }
        catch (Exception error) { invalidSettings = Error(error); } Require(invalidSettings == "BATCHED_SETTINGS", "surface-negative-contact-enum-rejected");
        writer.WriteString("surfaceWarmSaveSha256", Hash(good)); writer.WriteString("invalidModeObservedFailure", rejected); writer.WriteString("invalidSettingsObservedFailure", invalidSettings);
        writer.WriteString("zeroRadiusNonzeroTwistObservedFailure", twistRejected); writer.WriteString("rehashedInvalidTwistSaveSha256", Hash(badTwist));
        var empty = new BatchedRigidWorld([], [], [], default, StageSettings(BatchedJointSolveMode.ScalarRows));
        byte[] emptyV1 = LegacyScalarSave(empty.Save()), emptyV2 = LegacyV2Save(empty.Save());
        Require(BatchedRigidWorld.Load(emptyV1).Save().AsSpan().SequenceEqual(emptyV1), "surface-v1-empty-predecessor-roundtrip-exact");
        Require(BatchedRigidWorld.Load(emptyV2).Save().AsSpan().SequenceEqual(emptyV2), "surface-v2-empty-predecessor-roundtrip-exact");
        writer.WriteString("legacyV1EmptySaveSha256", Hash(emptyV1)); writer.WriteString("legacyV2EmptySaveSha256", Hash(emptyV2));
        writer.WriteStartArray("legacyV3PointModes");
        foreach (var collision in new[] { BatchedCollisionMode.SweptPairs, BatchedCollisionMode.SpeculativeManifold })
        {
            var settings = SurfaceSettings(BatchedContactSolveMode.PointRows, collision); var current = StageWorld(fixture, settings);
            for (int tick = 0; tick < 8; tick++) current.Step(); byte[] legacy = SurfaceLegacyV3Save(current.Save()); var loaded = BatchedRigidWorld.Load(legacy);
            Require(loaded.Settings == settings && loaded.Settings.ContactSolveMode == BatchedContactSolveMode.PointRows
                && loaded.Save().AsSpan().SequenceEqual(legacy), "surface-oldv3-implicit-point-mode-roundtrip");
            var suffix = new List<byte[]>(8);
            for (int tick = 0; tick < 8; tick++) { current.Step(); loaded.Step(); byte[] save = loaded.Save(); Require(SurfaceLegacyV3Save(current.Save()).AsSpan().SequenceEqual(save), "surface-oldv3-point-complete-warm-suffix"); suffix.Add(save); }
            byte[] held = loaded.Save(); Require(loaded.Fork().Save().AsSpan().SequenceEqual(held), "surface-oldv3-fork-retains-schema");
            writer.WriteStartObject(); writer.WriteString("collisionMode", collision.ToString()); writer.WriteNumber("prefixTicks", 8); writer.WriteNumber("exactSuffixTicks", 8);
            writer.WriteString("warmSaveSha256", Hash(legacy)); writer.WriteString("warmAndSuffixTraceSha256", StageDigest(legacy, suffix)); writer.WriteString("finalSaveSha256", Hash(held)); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("legacyScope", "Artificial v3 predecessor from same-product PointRows warm authority by removing only the new4byte contact enum and replacing version/fingerprint. Complete old point payload is retained; no old product build or full old suite.");
    }
    private static void VerifySurfaceFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S), new(S / 8, 0, 0)));
        var fixture = chain with { Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] }; var world = StageWorld(fixture, SurfaceSettings());
        byte[] held = world.Save(); var statistics = world.LastStatistics; Require(world.Contacts.Length > 1, "surface-failure-fixture-has-multiple-contact-features");
        using var scheduler = new JobScheduler(4); string? failure = null;
        try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
        Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()), "surface-failed-candidate-complete-authority-held");
        int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete(); Require(completed == 1, "surface-failed-worker-drain-and-reuse");
        var reference = BatchedRigidWorld.Load(held); BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
        Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "surface-failed-warm-candidate-discarded-and-retry-exact"); SurfaceCounters(world);
        Require(world.LastStatistics.MaximumColorWidth >= 17 && world.LastStatistics.ScheduledJobCount > 0 && world.LastStatistics.ContactManifoldCount > 0, "surface-retry-adopts-real-jobs-and-contact-manifold");
        writer.WriteString("lateObservedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed); writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save()));
    }

    private static void VerifySurfaceMath(Utf8JsonWriter writer)
    {
        var matrices = new List<(long X, long C, long Y)> { (S, 0, S), (2 * S, S / 4, 3 * S), (3 * S, -S / 3, S), (65, 0, S), (long.MaxValue, 0, S) };
        for (int i = 1; i <= 32; i++) matrices.Add(((i % 9 + 1) * S + i, (i % 7 - 3) * S / 8, (i % 11 + 2) * S + i * 3));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); int inverseCases = 0, multiplyCases = 0, diskCases = 0, guardCases = 0;
        void Append(params long[] rows) { Span<byte> bytes = stackalloc byte[8]; foreach (long row in rows) { BinaryPrimitives.WriteInt64LittleEndian(bytes, row); hash.AppendData(bytes); } }
        foreach (var m in matrices)
        {
            Require(BatchedSurfaceFriction.TryInvert(m.X, m.C, m.Y, out long xx, out long xy, out long yy), "surface-oracle-positive-conditioned-matrix");
            BigInteger determinant = (BigInteger)m.X * m.Y - (BigInteger)m.C * m.C;
            Require(xx == (long)StageRound((BigInteger)m.Y * S * S, determinant) && xy == (long)StageRound(-(BigInteger)m.C * S * S, determinant)
                && yy == (long)StageRound((BigInteger)m.X * S * S, determinant), "surface-inverse-independent-exact-rational-rne"); inverseCases++; Append(xx, xy, yy);
            foreach (var rhs in new[] { (S / 7, -S / 3), (-S / 5, S / 8), (1L, -1L), (S / 2 + 1, 3 * S / 4) })
            {
                BatchedSurfaceFriction.Multiply(xx, xy, yy, rhs.Item1, rhs.Item2, out long dx, out long dy);
                Require(dx == (long)StageRound((BigInteger)xx * rhs.Item1 + (BigInteger)xy * rhs.Item2, S)
                    && dy == (long)StageRound((BigInteger)xy * rhs.Item1 + (BigInteger)yy * rhs.Item2, S), "surface-multiply-independent-single-rounding"); multiplyCases++; Append(dx, dy);
            }
        }
        foreach (var m in new[] { (0L, 0L, S), (-S, 0L, S), (S, S, S), (S, S, S + 64), (64L, 0L, S), (S, 2 * S, S) })
        {
            Require(!BatchedSurfaceFriction.TryInvert(m.Item1, m.Item2, m.Item3, out long xx, out long xy, out long yy) && xx == 0 && xy == 0 && yy == 0,
                "surface-invalid-or-tiny-pivot-clears-fallback-result"); guardCases++;
        }
        foreach (long radius in new[] { 0L, 1L, S / 8, S, 512 * S })
        foreach (var input in new[] { (0L, 0L), (S / 8, -S / 7), (-2 * S, 3 * S), (long.MinValue, long.MaxValue), (1L, -1L), (512 * S, 512 * S) })
        {
            long x = input.Item1, y = input.Item2; BigInteger square = (BigInteger)x * x + (BigInteger)y * y;
            BigInteger length = ManifoldSquareRootFloor(square); if (length * length < square) length++;
            long expectedX = square <= (BigInteger)radius * radius ? x : radius == 0 ? 0 : (long)((BigInteger)x * radius / length);
            long expectedY = square <= (BigInteger)radius * radius ? y : radius == 0 ? 0 : (long)((BigInteger)y * radius / length);
            BatchedSurfaceFriction.ClampDisk(ref x, ref y, radius); Require(x == expectedX && y == expectedY
                && (BigInteger)x * x + (BigInteger)y * y <= (BigInteger)radius * radius, "surface-circle-projection-independent-ceil-length-and-toward-zero");
            long heldX = x, heldY = y; BatchedSurfaceFriction.ClampDisk(ref x, ref y, radius); Require(x == heldX && y == heldY, "surface-circle-projection-idempotent"); diskCases++; Append(x, y);
        }
        long invalidX = S, invalidY = S; bool negativeRejected = false;
        try { BatchedSurfaceFriction.ClampDisk(ref invalidX, ref invalidY, -1); } catch (ArgumentOutOfRangeException) { negativeRejected = true; }
        Require(negativeRejected && invalidX == S && invalidY == S, "surface-negative-radius-held-input-rejection");
        writer.WriteNumber("inverseExactOracleCases", inverseCases); writer.WriteNumber("multiplyExactOracleCases", multiplyCases);
        writer.WriteNumber("singularAndQuantizedGuardCases", guardCases); writer.WriteNumber("circleProjectionOracleCases", diskCases); writer.WriteBoolean("negativeRadiusHeldRejection", negativeRejected);
        writer.WriteString("mathAuthoritySha256", Convert.ToHexStringLower(hash.GetHashAndReset()));
        writer.WriteStartObject("diagonalFallbackEnergy"); VerifySurfaceFallbackEnergy(writer); writer.WriteEndObject();
    }

    private static void VerifySurfaceFallbackEnergy(Utf8JsonWriter writer)
    {
        const long xx = S, xy = 8_589_934_583, yy = 4 * S, cap = 16;
        const long oldX = 4_292_350_917, oldY = 149_892_196, slipX = -137_355_229_344, slipY = -4_796_550_272;
        Require(!BatchedSurfaceFriction.TryInvert(xx, xy, yy, out long ix, out long ixy, out long iy)
            && ix == 0 && ixy == 0 && iy == 0, "surface-near-singular-energy-counterexample-adopts-diagonal-fallback");
        long Scalar(long metric, long velocity, long impulse, long bound)
        {
            long inverse = (Fix64.One / Fix64.FromRaw(metric)).Raw;
            long oracleInverse = (long)StageRound((BigInteger)S * S, metric);
            long delta = (Fix64.FromRaw(inverse) * Fix64.FromRaw(-velocity)).Raw;
            Require(inverse == oracleInverse && delta == (long)StageRound(-(BigInteger)oracleInverse * velocity, S),
                "surface-diagonal-scalar-row-independent-two-stage-rne");
            return Math.Clamp(checked(impulse + delta), -bound, bound);
        }
        long Bound(long radius, long other)
        {
            long actual = BatchedSurfaceFriction.CoordinateBound(radius, other);
            BigInteger remaining = (BigInteger)radius * radius - (BigInteger)other * other;
            Require(actual == (long)ManifoldSquareRootFloor(remaining) && (BigInteger)actual * actual <= remaining
                && (BigInteger)(actual + 1) * (actual + 1) > remaining, "surface-coordinate-bound-independent-exact-floor-sqrt");
            return actual;
        }
        BigInteger EnergyNumerator(long vx, long vy, long dx, long dy) =>
            2 * (BigInteger)S * ((BigInteger)vx * dx + (BigInteger)vy * dy)
            + (BigInteger)xx * dx * dx + 2 * (BigInteger)xy * dx * dy + (BigInteger)yy * dy * dy;
        BigInteger denominator = 2 * (BigInteger)S * S;
        int boundCases = 0;
        foreach (var c in new[] { (0L, 0L), (S, 0L), (S, S), (S, -S), (S, S / 2) }) { Bound(c.Item1, c.Item2); boundCases++; }
        int rejectedBounds = 0;
        foreach (var c in new[] { (-1L, 0L), (S, S + 1), (S, -S - 1) })
        {
            bool rejected = false; try { BatchedSurfaceFriction.CoordinateBound(c.Item1, c.Item2); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected, "surface-coordinate-bound-rejects-negative-radius-or-outside-other"); rejectedBounds++;
        }
        writer.WriteNumber("coordinateBoundOracleCases", boundCases); writer.WriteNumber("coordinateBoundRejectedCases", rejectedBounds);
        writer.WriteNumber("fixedExactEnergyGrowthCapRaw", cap); writer.WriteStartArray("sequentialCases");
        var cases = new[] { ("near-singular-counterexample", S, oldX, oldY, slipX, slipY), ("zero-radius", 0L, 0L, 0L, -S, S),
            ("zero-slip", S, 0L, 0L, 0L, 0L), ("axis-circle-boundary", S, S, 0L, -S, 0L),
            ("interior", S, S / 8, -S / 8, -S / 4, S / 2), ("reflected-counterexample", S, -oldX, -oldY, -slipX, -slipY) };
        foreach (var c in cases)
        {
            long x = c.Item3, y = c.Item4; Require((BigInteger)x * x + (BigInteger)y * y <= (BigInteger)c.Item2 * c.Item2,
                "surface-diagonal-energy-case-initial-circle-feasible");
            long nextX = Scalar(xx, c.Item5, x, Bound(c.Item2, y)), dx = checked(nextX - x);
            long crossVelocity = (Fix64.FromRaw(xy) * Fix64.FromRaw(dx)).Raw;
            Require(crossVelocity == (long)StageRound((BigInteger)xy * dx, S), "surface-sequential-x-updates-y-slip-independent-rne");
            long nextY = Scalar(yy, checked(c.Item6 + crossVelocity), y, Bound(c.Item2, nextX)), dy = checked(nextY - y);
            Require((BigInteger)nextX * nextX + (BigInteger)nextY * nextY <= (BigInteger)c.Item2 * c.Item2, "surface-sequential-coordinate-fallback-circle-feasible");
            BigInteger numerator = EnergyNumerator(c.Item5, c.Item6, dx, dy);
            Require(numerator <= cap * denominator, "surface-sequential-exact-energy-growth-at-most-fixed16raw");
            writer.WriteStartObject(); writer.WriteString("name", c.Item1); writer.WriteNumber("finalXImpulseRaw", nextX); writer.WriteNumber("finalYImpulseRaw", nextY);
            writer.WriteString("exactEnergyChangeNumerator", numerator.ToString()); writer.WriteString("energyChangeRawNearestEven", StageRound(numerator, denominator).ToString()); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        long jacobiX = checked(oldX + (Fix64.FromRaw(-slipX) * Fix64.FromRaw(S)).Raw);
        long jacobiY = checked(oldY + (Fix64.FromRaw(-slipY) * Fix64.FromRaw(S / 4)).Raw);
        BatchedSurfaceFriction.ClampDisk(ref jacobiX, ref jacobiY, S);
        BigInteger jacobiEnergy = EnergyNumerator(slipX, slipY, checked(jacobiX - oldX), checked(jacobiY - oldY));
        Require(jacobiEnergy > 0 && StageRound(jacobiEnergy, denominator) == 49_682_668,
            "surface-old-simultaneous-jacobi-radial-projection-injects-fixed-counterexample-energy");
        writer.WriteNumber("oldJacobiFinalXImpulseRaw", jacobiX); writer.WriteNumber("oldJacobiFinalYImpulseRaw", jacobiY);
        writer.WriteString("oldJacobiExactEnergyChangeNumerator", jacobiEnergy.ToString()); writer.WriteString("exactEnergyDenominator", denominator.ToString());
        writer.WriteString("oldJacobiEnergyGrowthRawNearestEven", StageRound(jacobiEnergy, denominator).ToString());
    }

    internal static bool CostSurfaceStages(Utf8JsonWriter writer)
    {
        bool passed = true; int passedCells = 0; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "ragdoll4" })
        foreach (var contact in new[] { BatchedContactSolveMode.PointRows, BatchedContactSolveMode.SurfaceManifolds })
        {
            writer.WriteStartObject(); var fixture = Make(name); StageFixtureFields(writer, fixture); var settings = SurfaceSettings(contact); WriteSurfaceSettings(writer, settings, 4);
            var samples = new List<Sample>(Measured); var replayStats = new List<BatchedSolverStatistics>(Measured); Quality maximum = default;
            string? failure = null, digest = null; string phase = "setup"; int attempted = 0, qualityTicks = 0; byte[]? final = null; BatchedSolverStatistics last = default;
            try
            {
                using var scheduler = new JobScheduler(4); var world = StageWorld(fixture, settings);
                phase = "warmup"; for (int tick = 0; tick < Warm; tick++) { attempted = tick + 1; world.StepJobs(scheduler, fixture.Inputs[tick]); }
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long window = Stopwatch.GetTimestamp();
                phase = "measurement";
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    attempted = tick + 1; long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.StepJobs(scheduler, fixture.Inputs[tick]); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(elapsed, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                }
                double duration = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - allocation;
                int[] collections = [GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2]; var times = samples.Select(s => s.Milliseconds).Order().ToArray();
                writer.WriteNumber("windowMilliseconds", duration); writer.WriteNumber("meanMilliseconds", times.Average()); writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]);
                writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]); writer.WriteNumber("allThreadAllocatedBytes", allocated);
                writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured); writer.WriteStartArray("collections"); foreach (int count in collections) writer.WriteNumberValue(count); writer.WriteEndArray();
                phase = "untimed-exact-replay-and-independent-quality"; final = world.Save(); last = world.LastStatistics;
                var replay = StageWorld(fixture, settings); byte[] initial = replay.Save(); var saves = new byte[Ticks][];
                for (int tick = 0; tick < Ticks; tick++)
                {
                    attempted = tick + 1; replay.StepJobs(scheduler, fixture.Inputs[tick]); saves[tick] = replay.Save(); SurfaceCounters(replay);
                    if (tick < Warm) continue; var q = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, q); Require(Within(q), "surface-cost-independent-every-measured-tick-quality"); qualityTicks++;
                    replayStats.Add(replay.LastStatistics);
                }
                Require(qualityTicks == Measured && final.AsSpan().SequenceEqual(replay.Save()), "surface-cost-complete-same-mode-replay");
                if (contact == BatchedContactSolveMode.SurfaceManifolds) Require(replayStats.Any(s => s.ContactManifoldCount > 0), "surface-cost-friction-manifold-adopted-in-measured-window");
                digest = StageDigest(initial, saves); passedCells++;
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            if (failure is not null) { writer.WriteString("failurePhase", phase); writer.WriteNumber("failureTick", attempted); }
            writer.WriteNumber("untimedMeasuredQualityTicks", qualityTicks); WriteQuality(writer, maximum); WriteSurfaceStatistics(writer, last);
            writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { writer.WriteStartArray(); writer.WriteNumberValue(Warm + i + 1); writer.WriteNumberValue(samples[i].Milliseconds); writer.WriteNumberValue(samples[i].Bytes);
                writer.WriteNumberValue(samples[i].Gen0); writer.WriteNumberValue(samples[i].Gen1); writer.WriteNumberValue(samples[i].Gen2); writer.WriteEndArray(); } writer.WriteEndArray();
            writer.WriteStartArray("untimedMeasuredStepStatistics"); for (int i = 0; i < replayStats.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", Warm + i + 1); WriteSurfaceStatistics(writer, replayStats[i]); writer.WriteEndObject(); } writer.WriteEndArray();
            if (final is not null) writer.WriteString("finalSaveSha256", Hash(final)); writer.WriteString("initialAndTickSaveTraceSha256", digest); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteNumber("plannedCells", 4); writer.WriteNumber("passedCells", passedCells); writer.WriteBoolean("comparisonComplete", passed && passedCells == 4);
        writer.WriteString("scope", "Same frozen product PointRows then SurfaceManifolds for dense64 and ragdoll4. BOTH use SweptPairs, LocalBlocks, Colored Jobs4, identical fixture/input sequence, warm16/measure16 naturalGC/JIT. Different friction numerical contracts; no cross-mode state equality. Timed StepJobs includes final exact acceptance. Full same-mode replay and independent every-measured-Tick quality, Save/getters/hash/JSON and counters run outside timing. All-thread allocation and16raw samples retained. SpeculativeManifold is excluded from these main cost cells. One short ordered window is not stable64Hz, host or512ragdoll certification.");
        return passed && passedCells == 4;
    }
}
