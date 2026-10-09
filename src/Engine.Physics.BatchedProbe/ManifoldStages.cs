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
    private const long ManifoldRagdollEnergyGrowthCapRaw = S / 4;
    private sealed record ManifoldTrace(byte[] Initial, byte[][] Saves, BatchedSolverStatistics[] Statistics, Quality Maximum);
    private static BatchedSolverSettings ManifoldSettings(BatchedCollisionMode collision = BatchedCollisionMode.SpeculativeManifold) =>
        StageSettings(schedule: BatchedConstraintSchedule.Colored, collision: collision);

    internal static bool VerifyManifoldStages(Utf8JsonWriter writer)
    {
        bool passed = true, stopped = false; int serialPassed = 0, workerComparedTicks = 0;
        writer.WriteNumber("fixedTicks", Ticks); writer.WriteNumber("supportEnergyGrowthCapRaw", RestEnergyGrowthCapRaw);
        writer.WriteNumber("ragdollEnergyGrowthCapRaw", ManifoldRagdollEnergyGrowthCapRaw); writer.WriteStartArray("fixtures");
        foreach (string name in new[] { "ragdoll4", "dense64", "manifold-fast-gap", "rotating-box", "contact-swap", "manifold-mixed-pairs", "manifold-rotation-fallback" })
        {
            writer.WriteStartObject(); writer.WriteString("fixture", name); int ticks = name == "manifold-rotation-fallback" ? 1 : Ticks;
            writer.WriteNumber("plannedTicks", ticks);
            if (stopped) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-acceptance-failed"); writer.WriteEndObject(); continue; }
            bool fixturePassed = true;
            try
            {
                var fixture = ManifoldFixture(name); writer.WriteNumber("bodyCount", fixture.Bodies.Length); writer.WriteNumber("jointCount", fixture.Joints.Length);
                writer.WriteNumber("planeCount", fixture.Planes.Length); writer.WriteStartArray("trajectories");
                var serial = VerifyManifoldTrajectory(writer, fixture, ticks, 0, null, null);
                if (serial is null) { fixturePassed = false; WriteManifoldWorkersNotRun(writer); }
                else
                {
                    serialPassed++;
                    foreach (int workers in new[] { 1, 2, 4 })
                    {
                        var actual = VerifyManifoldTrajectory(writer, fixture, ticks, workers, serial, null);
                        if (actual is null) fixturePassed = false; else workerComparedTicks += ticks;
                    }
                }
                writer.WriteEndArray(); writer.WriteStartObject("restartAndFork");
                if (serial is null) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "serial-quality-failed"); }
                else
                {
                    try { VerifyManifoldRestart(fixture, serial); writer.WriteString("status", "passed"); writer.WriteNumber("exactSuffixTicks", ticks - ticks / 2); }
                    catch (Exception error) { fixturePassed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
                }
                writer.WriteEndObject();
            }
            catch (Exception error) { fixturePassed = false; writer.WriteString("setupFailure", Error(error)); }
            writer.WriteString("status", fixturePassed ? "passed" : "failed"); writer.WriteEndObject();
            if (!fixturePassed) { passed = false; stopped = true; }
        }
        writer.WriteEndArray(); writer.WriteStartArray("noInputEnergyFixtures");
        foreach (string name in new[] { "rest-sphere-min", "rest-box-min", "ragdoll1-no-input" })
        {
            if (stopped)
            {
                writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteString("status", "not-run");
                writer.WriteString("reason", "earlier-acceptance-failed"); writer.WriteEndObject(); continue;
            }
            var fixture = ManifoldFixture(name); long cap = name == "ragdoll1-no-input" ? ManifoldRagdollEnergyGrowthCapRaw : RestEnergyGrowthCapRaw;
            if (VerifyManifoldTrajectory(writer, fixture, 64, 0, null, cap) is null) { passed = false; stopped = true; }
        }
        writer.WriteEndArray(); writer.WriteStartObject("codecBoundsAndFailure");
        if (stopped) { writer.WriteString("status", "not-run"); writer.WriteString("reason", "earlier-acceptance-failed"); }
        else
        {
            try { VerifyManifoldBoundary(writer); VerifyManifoldLegacyV2(writer); VerifyManifoldFailure(writer); writer.WriteString("status", "passed"); }
            catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        }
        writer.WriteEndObject(); writer.WriteNumber("serialPrimaryCasesPassed", serialPassed); writer.WriteNumber("exactWorkerComparedTicks", workerComparedTicks);
        writer.WriteBoolean("remainingCoverageStoppedAfterFailure", stopped);
        writer.WriteString("scope", "Approximate contact refresh has a separate numerical contract from SweptPairs: no cross-mode bit identity. Initial overlap uses old midpoint witnesses plus baseline depth; separated contacts use closest surface witnesses. Final acceptance uses independent fresh exact geometry, fixed contact1/128m and Joint1/64 bounds, with smallest support1/1024m and fixed no-input energy caps. Same SpeculativeManifold full Save includes warm state and is exact across serial/workers1/2/4, Load/Fork and same-source runtime. Normal Step performs one solver narrowphase plus one final fresh quality narrowphase; explicit fallback attempts are counted separately. Diagnostic contact getters/oracles run outside Step and outside timing. Only the fixed approach proves no center crossing; this is not general CCD or512ragdoll certification. Remaining acceptance work is not-run after the first failed primary or energy case.");
        return passed;
    }
    private static void WriteManifoldWorkersNotRun(Utf8JsonWriter writer)
    {
        foreach (int workers in new[] { 1, 2, 4 }) { writer.WriteStartObject(); writer.WriteNumber("workers", workers); writer.WriteString("status", "not-run"); writer.WriteString("reason", "serial-quality-failed"); writer.WriteEndObject(); }
    }
    private static void ManifoldCounters(BatchedRigidWorld world)
    {
        var s = world.LastStatistics;
        Require(s.Substeps == 4 && s.VelocityIterations == 8 && s.NarrowphasePasses == s.SolverNarrowphasePasses + s.QualityNarrowphasePasses,
            "manifold-actual-narrowphase-attempt-accounting");
        Require(s.ManifoldFallbackCount is 0 or 1 && s.QualityNarrowphasePasses is 1 or 2 && s.ManifoldRefreshes is >= 0 and <= 3,
            "manifold-guarded-attempt-and-refresh-counts");
        if (s.ManifoldFallbackCount == 0) Require(s.SolverNarrowphasePasses == 1 && s.QualityNarrowphasePasses == 1
            && s.NarrowphasePasses == 2 && s.ManifoldRefreshes == 3, "one-solver-narrowphase-plus-fresh-quality-and-three-refreshes");
        else Require(s.SolverNarrowphasePasses >= 1 && s.NarrowphasePasses >= 2, "explicit-manifold-fallback-attempts-counted");
        if (world.Joints.Length > 0) Require(s.LocalBlockCount > 0 && s.BlockFallbackCount < 4 * s.LocalBlockCount, "manifold-actual-local-inverse-use");
    }
    private static void WriteManifoldStatistics(Utf8JsonWriter writer, BatchedSolverStatistics s)
    {
        WriteStageStatistics(writer, s); writer.WriteNumber("solverNarrowphasePasses", s.SolverNarrowphasePasses);
        writer.WriteNumber("qualityNarrowphasePasses", s.QualityNarrowphasePasses); writer.WriteNumber("manifoldRefreshes", s.ManifoldRefreshes);
        writer.WriteNumber("speculativeContactCount", s.SpeculativeContactCount); writer.WriteNumber("manifoldFallbackCount", s.ManifoldFallbackCount);
    }
    private static bool SameManifoldCounters(BatchedSolverStatistics a, BatchedSolverStatistics b) =>
        a.SolverNarrowphasePasses == b.SolverNarrowphasePasses && a.QualityNarrowphasePasses == b.QualityNarrowphasePasses
        && a.ManifoldRefreshes == b.ManifoldRefreshes && a.SpeculativeContactCount == b.SpeculativeContactCount
        && a.ManifoldFallbackCount == b.ManifoldFallbackCount && a.NonconflictProofCount == b.NonconflictProofCount;

    private static ManifoldTrace? VerifyManifoldTrajectory(Utf8JsonWriter writer, Fixture fixture, int ticks, int workers,
        ManifoldTrace? expected, long? energyCap)
    {
        writer.WriteStartObject(); StageFixtureFields(writer, fixture); WriteStageSettings(writer, ManifoldSettings(), workers); writer.WriteNumber("plannedTicks", ticks);
        int completed = 0, normalTicks = 0, fallbackTicks = 0, contactTicks = 0, maximumSpeculative = 0, maxJobs = 0;
        bool initialLeft = false, initialFreshContact = false, rightObserved = false, finalLeft = false, rotationChanged = false; string? failure = null;
        BigInteger maximumEnergyGrowth = 0; Quality maximum = default; byte[]? initial = null;
        var saves = new List<byte[]>(ticks); var statistics = new List<BatchedSolverStatistics>(ticks); var qualityRows = new List<Quality>(ticks);
        var energyRows = new List<BigInteger>(ticks); var observedMixedPairs = new HashSet<(uint, uint)>();
        BatchedSolverStatistics last = default;
        try
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = StageWorld(fixture, ManifoldSettings()); initial = world.Save();
            Require(world.Save().AsSpan().SequenceEqual(BatchedRigidWorld.Load(initial).Save()), "manifold-initial-complete-codec");
            if (expected is not null) Require(initial.AsSpan().SequenceEqual(expected.Initial), "manifold-worker-initial-save-exact");
            var initialContacts = world.Contacts; initialFreshContact = initialContacts.Length > 0; initialLeft = initialContacts.Any(c => c.BodyA == 1 && c.BodyB == 2);
            BigInteger initialEnergy = energyCap is null ? 0 : ManifoldEnergyRaw(fixture, world.Bodies);
            for (int tick = 0; tick < ticks; tick++)
            {
                BodyImpulse[] input = tick < fixture.Inputs.Length ? fixture.Inputs[tick] : [];
                StageStep(world, scheduler, input); last = world.LastStatistics; ManifoldCounters(world);
                var save = world.Save();
                if (expected is not null)
                    Require(save.AsSpan().SequenceEqual(expected.Saves[tick]) && SameManifoldCounters(last, expected.Statistics[tick]), "manifold-worker-full-warm-save-and-attempt-counts-tick" + (tick + 1));
                else
                {
                    var bodies = world.Bodies; var q = Inspect(fixture, bodies); maximum = MergeQuality(maximum, q); qualityRows.Add(q);
                    Require(Within(q), "manifold-independent-fresh-quality-tick" + (tick + 1)); if (q.Contacts > 0) contactTicks++;
                    var fresh = world.Contacts; rightObserved |= fresh.Any(c => c.BodyA == 2 && c.BodyB == 3); finalLeft = fresh.Any(c => c.BodyA == 1 && c.BodyB == 2);
                    foreach (var c in fresh) observedMixedPairs.Add((c.BodyA, c.BodyB));
                    rotationChanged |= bodies[0].State.Orientation != fixture.Bodies[0].State.Orientation;
                    if (fixture.Name == "manifold-fast-gap")
                    {
                        Require(bodies[0].State.Position.XRaw <= bodies[1].State.Position.XRaw, "manifold-fast-centers-do-not-cross");
                        Require(SpherePairGapRaw(bodies[0], bodies[1]) >= -ContactCap - 1, "manifold-fast-independent-sphere-distance-bound");
                        if (tick == 0) Require(fresh.Any(c => c.BodyA == 1 && c.BodyB == 2)
                            && bodies[0].State.Velocity.XRaw <= 16 * S && bodies[1].State.Velocity.XRaw >= -16 * S, "manifold-high-speed-gap-first-tick-hit-and-braking");
                    }
                    if (fixture.Name.StartsWith("rest-", StringComparison.Ordinal)) Require(q.Contact <= S / 1024, "manifold-smallest-support-fixed-target");
                    if (energyCap is not null)
                    {
                        BigInteger growth = ManifoldEnergyRaw(fixture, bodies) - initialEnergy; energyRows.Add(growth);
                        maximumEnergyGrowth = BigInteger.Max(maximumEnergyGrowth, growth); Require(growth <= energyCap.Value, "manifold-no-input-energy-fixed-growth-cap");
                    }
                }
                if (last.ManifoldFallbackCount == 0) normalTicks++; else fallbackTicks++;
                maximumSpeculative = Math.Max(maximumSpeculative, last.SpeculativeContactCount); maxJobs = Math.Max(maxJobs, last.ScheduledJobCount);
                saves.Add(save); statistics.Add(last); completed++;
            }
            if (expected is null)
            {
                if (fixture.Name == "manifold-rotation-fallback")
                {
                    Require(fallbackTicks > 0 && initialFreshContact && rotationChanged, "rotation-stale-proof-rewind-fallback-actually-adopted");
                    var swept = StageWorld(fixture, ManifoldSettings(BatchedCollisionMode.SweptPairs)); swept.Step(fixture.Inputs[0]);
                    Require(ManifoldFallbackSweptSave(saves[0]).AsSpan().SequenceEqual(swept.Save()), "failed-speculative-attempt-discarded-entire-warm-state-before-swept-retry");
                    writer.WriteBoolean("fallbackEntireWarmStateMatchesSameInitialSwept", true); writer.WriteString("fallbackReferenceSweptSaveSha256", Hash(swept.Save()));
                }
                else Require(normalTicks > 0, "normal-one-solver-narrowphase-path-actually-adopted");
                if (fixture.Name is "manifold-fast-gap" or "rotating-box" or "contact-swap" or "manifold-mixed-pairs")
                    Require(contactTicks > 0 && maximumSpeculative > 0, "initial-separated-rows-and-eventual-fresh-contact-observed");
                if (fixture.Name == "rotating-box") Require(rotationChanged, "manifold-rotating-new-contact-pose-changed");
                if (fixture.Name == "contact-swap") Require(initialLeft && rightObserved && !finalLeft, "manifold-old-contact-left-new-contact-right-observed");
                if (fixture.Name == "manifold-mixed-pairs")
                    for (uint i = 0; i < 6; i++) Require(observedMixedPairs.Contains((2 * i + 1, 2 * i + 2)), "all-six-primitive-pair-queries-reach-fresh-contact");
            }
            else maximum = expected.Maximum;
        }
        catch (Exception error) { failure = Error(error); }
        writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("completedTicks", completed);
        writer.WriteNumber("exactWorkerComparedTicks", expected is null ? 0 : completed); writer.WriteNumber("normalOneSolverNarrowphaseTicks", normalTicks);
        writer.WriteNumber("fallbackTicks", fallbackTicks); writer.WriteNumber("maximumSpeculativeContactCount", maximumSpeculative); writer.WriteNumber("maximumScheduledJobCount", maxJobs);
        writer.WriteNumber("freshContactTicks", contactTicks); writer.WriteBoolean("initialLeftContact", initialLeft); writer.WriteBoolean("rightContactObserved", rightObserved);
        writer.WriteBoolean("initialFreshContact", initialFreshContact); writer.WriteBoolean("freshQualityInheritedFromSerial", expected is not null);
        writer.WriteBoolean("finalLeftContact", finalLeft); writer.WriteBoolean("rotationChanged", rotationChanged); WriteQuality(writer, maximum); WriteManifoldStatistics(writer, last);
        writer.WriteStartArray("serialQualityTicks"); for (int i = 0; i < qualityRows.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", i + 1); WriteQuality(writer, qualityRows[i]); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteStartArray("attemptCountsByTick"); for (int i = 0; i < statistics.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", i + 1);
            writer.WriteNumber("solverNarrowphasePasses", statistics[i].SolverNarrowphasePasses); writer.WriteNumber("qualityNarrowphasePasses", statistics[i].QualityNarrowphasePasses);
            writer.WriteNumber("manifoldRefreshes", statistics[i].ManifoldRefreshes); writer.WriteNumber("manifoldFallbackCount", statistics[i].ManifoldFallbackCount); writer.WriteEndObject(); } writer.WriteEndArray();
        if (energyCap is not null)
        {
            writer.WriteNumber("energyGrowthCapRaw", energyCap.Value); writer.WriteString("maximumEnergyGrowthRaw", maximumEnergyGrowth.ToString());
            writer.WriteStartArray("noInputEnergyGrowthRawByTick"); foreach (BigInteger value in energyRows) writer.WriteStringValue(value.ToString()); writer.WriteEndArray();
        }
        if (initial is not null) writer.WriteString("initialAndCompletedSaveTraceSha256", StageDigest(initial, saves));
        if (saves.Count > 0) writer.WriteString("finalSaveSha256", Hash(saves[^1])); writer.WriteEndObject();
        return failure is null && initial is not null ? new(initial, saves.ToArray(), statistics.ToArray(), maximum) : null;
    }
    private static void VerifyManifoldRestart(Fixture fixture, ManifoldTrace trace)
    {
        int midpoint = trace.Saves.Length / 2; using var scheduler = new JobScheduler(4);
        var resumed = BatchedRigidWorld.Load(midpoint == 0 ? trace.Initial : trace.Saves[midpoint - 1]);
        for (int tick = midpoint; tick < trace.Saves.Length; tick++)
        {
            StageStep(resumed, scheduler, tick < fixture.Inputs.Length ? fixture.Inputs[tick] : []);
            Require(resumed.Save().AsSpan().SequenceEqual(trace.Saves[tick]), "manifold-loaded-suffix-complete-warm-exact");
        }
        byte[] held = resumed.Save(); var fork = resumed.Fork(); Require(fork.Save().AsSpan().SequenceEqual(held), "manifold-fork-complete-codec");
        fork.StepJobs(scheduler); Require(resumed.Save().AsSpan().SequenceEqual(held) && fork.Tick == resumed.Tick + 1, "manifold-fork-independent-owner");
    }

    private static Fixture ManifoldFixture(string name)
    {
        if (name is "ragdoll4" or "dense64" or "rest-sphere-min" or "rest-box-min") return Make(name);
        if (name is "rotating-box" or "contact-swap") return StageCollisionFixture(name);
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray();
        if (name == "ragdoll1-no-input") return Make("ragdoll1") with { Name = name, Inputs = inputs };
        if (name == "manifold-fast-gap")
        {
            var sphere = RigidGeometry.Sphere(S / 8);
            return new(name, [RigidShapeMassProperties.CreateBody(1, S, sphere, new(-3 * S / 8, S, 0), new(32 * S, 0, 0)),
                RigidShapeMassProperties.CreateBody(2, S, sphere, new(3 * S / 8, S, 0), new(-32 * S, 0, 0))], [], [], default, inputs, 0);
        }
        if (name == "manifold-mixed-pairs")
        {
            RigidGeometry[] shapes = [RigidGeometry.Sphere(S / 8), RigidGeometry.Box(new(S / 8, S / 8, S / 8)), RigidGeometry.Capsule(S / 8, S / 8)];
            (int, int)[] kinds = [(0, 0), (0, 1), (0, 2), (1, 1), (1, 2), (2, 2)]; var bodies = new List<ContactBody>();
            for (int i = 0; i < kinds.Length; i++)
            {
                bodies.Add(RigidShapeMassProperties.CreateBody((uint)(2 * i + 1), S, shapes[kinds[i].Item1], new(3 * i * S, 2 * S, 0), isStatic: true));
                bodies.Add(RigidShapeMassProperties.CreateBody((uint)(2 * i + 2), S, shapes[kinds[i].Item2], new(3 * i * S + S / 4 + S / 512, 2 * S, 0), new(-S / 4, 0, 0)));
            }
            return new(name, bodies.ToArray(), [], [], default, inputs, 0);
        }
        if (name == "manifold-rotation-fallback")
        {
            long cos45 = 3_037_000_500;
            var rotation = new PhysicsQuaternion(0, 0, PhysicsMath.Sqrt(Fix64.FromRaw((S - cos45) / 2)).Raw, PhysicsMath.Sqrt(Fix64.FromRaw((S + cos45) / 2)).Raw);
            Require(rotation.TryNormalize(out rotation), "forced-rotation-fixture-unit-quaternion"); rotation = rotation.Canonicalize();
            long support = 0;
            foreach (long x in new[] { -S / 8, S / 8 }) foreach (long y in new[] { -S / 8, S / 8 }) foreach (long z in new[] { -S / 8, S / 8 })
                support = Math.Max(support, -rotation.Rotate(new(x, y, z)).YRaw);
            var body = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, support - S / 8192, 0), orientation: rotation);
            long inverse = RigidShapeMassProperties.BodyInverseInertia(body).M33Raw;
            long momentum = checked((long)((BigInteger)16 * S * S / inverse)); body = body with { State = body.State with { AngularMomentum = new(0, 0, momentum) } };
            return new(name, [body], [new(Floor, PhysicsVector3.UnitY, 0)], [], default, inputs, 0);
        }
        throw new ArgumentException("manifold-fixture");
    }
    private static BigInteger SpherePairGapRaw(ContactBody a, ContactBody b)
    {
        var delta = b.State.Position - a.State.Position;
        BigInteger square = (BigInteger)delta.XRaw * delta.XRaw + (BigInteger)delta.YRaw * delta.YRaw + (BigInteger)delta.ZRaw * delta.ZRaw;
        return ManifoldSquareRootFloor(square) - a.State.Definition.Dimensions.XRaw - b.State.Definition.Dimensions.XRaw;
    }
    private static byte[] ManifoldFallbackSweptSave(byte[] speculative)
    {
        Require(BinaryPrimitives.ReadInt32LittleEndian(speculative.AsSpan(8, 4)) is 3 or 4
            && BinaryPrimitives.ReadInt32LittleEndian(speculative.AsSpan(108, 4)) == 2, "fallback-normalization-v3-or-v4-speculative-required");
        byte[] swept = (byte[])speculative.Clone(); BinaryPrimitives.WriteInt32LittleEndian(swept.AsSpan(108, 4), 1); Rehash(swept);
        var loaded = BatchedRigidWorld.Load(swept); byte[] canonical = loaded.Save();
        Require(loaded.Settings.CollisionMode == BatchedCollisionMode.SweptPairs && canonical.AsSpan().SequenceEqual(swept), "fallback-normalized-public-codec-canonical");
        return canonical;
    }
    private static BigInteger ManifoldSquareRootFloor(BigInteger value)
    {
        Require(value >= 0, "distance-oracle-nonnegative-square"); if (value == 0) return 0;
        BigInteger root = BigInteger.One << checked((int)((value.GetBitLength() + 1) / 2));
        while (true) { BigInteger next = (root + value / root) / 2; if (next >= root) return root; root = next; }
    }

    private static BigInteger ManifoldEnergyRaw(Fixture fixture, ContactBody[] bodies)
    {
        if (bodies.All(body => body.State.Definition.Shape is RigidShape.Sphere or RigidShape.Box)) return RestEnergyRaw(fixture, bodies);
        // Exact independent uniform primitive inertia. Capsule combines cylinder and sphere
        // masses in ratio3h:2r; no production inverse tensor or Fix64 arithmetic is used.
        StageRational energy = StageRational.Zero;
        foreach (var body in bodies.Where(body => !body.IsStatic))
        {
            var state = body.State; var d = state.Definition.Dimensions; BigInteger mass = state.Definition.MassRaw;
            BigInteger v2 = (BigInteger)state.Velocity.XRaw * state.Velocity.XRaw + (BigInteger)state.Velocity.YRaw * state.Velocity.YRaw + (BigInteger)state.Velocity.ZRaw * state.Velocity.ZRaw;
            BigInteger gravity = (BigInteger)fixture.Gravity.XRaw * state.Position.XRaw + (BigInteger)fixture.Gravity.YRaw * state.Position.YRaw + (BigInteger)fixture.Gravity.ZRaw * state.Position.ZRaw;
            energy += new StageRational(mass * (v2 - 2 * gravity), 2 * (BigInteger)S * S);
            var q = state.Orientation.ToMatrix3(); long[] rotation = [q.M11Raw, q.M12Raw, q.M13Raw, q.M21Raw, q.M22Raw, q.M23Raw, q.M31Raw, q.M32Raw, q.M33Raw];
            long[] momentum = [state.AngularMomentum.XRaw, state.AngularMomentum.YRaw, state.AngularMomentum.ZRaw];
            BigInteger r = d.XRaw, h = d.YRaw, z = d.ZRaw;
            for (int axis = 0; axis < 3; axis++)
            {
                BigInteger local = 0; for (int row = 0; row < 3; row++) local += (BigInteger)rotation[row * 3 + axis] * momentum[row];
                BigInteger numerator, denominator;
                if (state.Definition.Shape == RigidShape.Sphere) { numerator = 2 * r * r; denominator = 5; }
                else if (state.Definition.Shape == RigidShape.Box) { numerator = axis == 0 ? h * h + z * z : axis == 1 ? r * r + z * z : r * r + h * h; denominator = 3; }
                else
                {
                    Require(state.Definition.Shape == RigidShape.Capsule, "energy-oracle-supported-primitive");
                    numerator = axis == 1 ? 3 * h * 5 * r * r + 2 * r * 4 * r * r
                        : 3 * h * (15 * r * r + 20 * h * h) + 2 * r * (24 * r * r + 60 * h * h + 45 * h * r);
                    denominator = (axis == 1 ? 10 : 60) * (3 * h + 2 * r);
                }
                energy += new StageRational(local * local * denominator, 2 * mass * numerator);
            }
        }
        return StageRound(energy.N, energy.D);
    }

    private static void VerifyManifoldBoundary(Utf8JsonWriter writer)
    {
        var fixture = StageCollisionFixture("velocity-cap-gravity-boundary"); var world = StageWorld(fixture, ManifoldSettings());
        world.Step(fixture.Inputs[0]); ManifoldCounters(world);
        Require(world.Bodies[0].State.Velocity.XRaw == 32 * S + S / 512 - S / 64, "manifold-incoming-input-gravity-validation-order");
        byte[] good = world.Save(); Require(good.AsSpan().SequenceEqual(BatchedRigidWorld.Load(good).Save()), "manifold-current-mode-codec-exact");
        Require(BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(8, 4)) == 4 && BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(108, 4)) == 2
            && BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(112, 4)) == 0, "manifold-explicit-v4-snapshot-collision-and-point-mode");
        byte[] bad = (byte[])good.Clone(); BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(108, 4), 3); Rehash(bad); string? rejection = null;
        try { BatchedRigidWorld.Load(bad); } catch (Exception error) { rejection = Error(error); }
        Require(rejection == "BATCHED_SETTINGS" && good.AsSpan().SequenceEqual(world.Save()), "manifold-invalid-mode-owner-held");
        var box = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S, 0));
        long inverse = RigidShapeMassProperties.BodyInverseInertia(box).M33Raw;
        long invalidMomentum = checked((long)(((BigInteger)16 * S + S / 512) * S / inverse + 1));
        box = box with { State = box.State with { AngularMomentum = new(0, 0, invalidMomentum) } }; string? angularRejection = null;
        try { _ = new BatchedRigidWorld([box], [], [], default, ManifoldSettings()); } catch (Exception error) { angularRejection = Error(error); }
        Require(angularRejection == "RIGID_ANGULAR_SPEED", "manifold-angular-speed-above16-rejected");
        writer.WriteString("velocityBoundarySaveSha256", Hash(good)); writer.WriteString("invalidModeObservedFailure", rejection);
        writer.WriteString("aboveAngular16ObservedFailure", angularRejection);
    }
    private static void VerifyManifoldFailure(Utf8JsonWriter writer)
    {
        var chain = StageChain(); var bodies = chain.Bodies.ToList();
        bodies.Add(RigidShapeMassProperties.CreateBody(1000, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), new(S, 0, 0)));
        bodies.Add(RigidShapeMassProperties.CreateBody(2000, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 3 * S)));
        var fixture = chain with { Bodies = bodies.ToArray(), Planes = [new(Floor, PhysicsVector3.UnitY, 0)] }; var world = StageWorld(fixture, ManifoldSettings());
        byte[] held = world.Save(); var statistics = world.LastStatistics; Require(world.Contacts.Length > 0, "manifold-late-failure-initial-contact");
        using var scheduler = new JobScheduler(4); string? failure = null;
        try { world.StepJobs(scheduler); } catch (Exception error) { failure = Error(error); }
        Require(failure == "DYNAMICS_BOUNDS" && world.Tick == 0 && world.LastStatistics == statistics && held.AsSpan().SequenceEqual(world.Save()), "manifold-failed-step-complete-owner-held");
        int completed = 0; var graph = new JobGraph(); graph.Add(() => Interlocked.Increment(ref completed)); scheduler.Schedule(graph).Complete();
        Require(completed == 1, "manifold-failed-step-scheduler-drained");
        var reference = BatchedRigidWorld.Load(held); BodyImpulse[] retry = [new(1000, new(-S, 0, 0), default)]; world.StepJobs(scheduler, retry); reference.Step(retry);
        Require(world.Save().AsSpan().SequenceEqual(reference.Save()), "manifold-failed-candidate-reset-retry-warm-state-exact");
        ManifoldCounters(world); writer.WriteString("lateObservedFailure", failure); writer.WriteNumber("drainProbeCompletedJobs", completed);
        writer.WriteString("failedHeldSaveSha256", Hash(held)); writer.WriteString("exactRetrySaveSha256", Hash(world.Save()));
    }
    private static byte[] ManifoldLegacyV2Save(byte[] current)
    {
        if (BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(8, 4)) == 4) current = SurfaceLegacyV3Save(current);
        Require(BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(8, 4)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(108, 4)) is 0 or 1, "legacy-v2-only-original-collision-modes");
        byte[] legacy = (byte[])current.Clone(); BinaryPrimitives.WriteInt32LittleEndian(legacy.AsSpan(8, 4), 2);
        string contract = "physics-batched-block-color-swept-q32-v2-experimental|" + Fix64.ContractId + "|" + PhysicsMath.ContractId
            + "|" + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId;
        SHA256.HashData(Encoding.UTF8.GetBytes(contract)).CopyTo(legacy, 12); Rehash(legacy); return legacy;
    }
    private static void VerifyManifoldLegacyV2(Utf8JsonWriter writer)
    {
        var settings = ManifoldSettings(BatchedCollisionMode.SweptPairs);
        var empty = new BatchedRigidWorld([], [], [], default, settings); byte[] emptyLegacy = ManifoldLegacyV2Save(empty.Save());
        Require(BatchedRigidWorld.Load(emptyLegacy).Save().AsSpan().SequenceEqual(emptyLegacy), "empty-legacy-v2-load-save-exact");
        var fixture = Make("hinge-limit"); var current = StageWorld(fixture, settings);
        for (int tick = 0; tick < 16; tick++) current.Step(fixture.Inputs[tick]);
        byte[] legacy = ManifoldLegacyV2Save(current.Save()); var loaded = BatchedRigidWorld.Load(legacy);
        Require(legacy.AsSpan().SequenceEqual(loaded.Save()) && loaded.Settings == settings, "warm-legacy-v2-codec-and-settings-exact");
        for (int tick = 16; tick < Ticks; tick++)
        {
            current.Step(fixture.Inputs[tick]); loaded.Step(fixture.Inputs[tick]);
            Require(ManifoldLegacyV2Save(current.Save()).AsSpan().SequenceEqual(loaded.Save()) && StageBodiesEqual(current.Bodies, loaded.Bodies), "legacy-v2-future-tick-full-warm-state-exact");
        }
        byte[] held = loaded.Save(); var fork = loaded.Fork(); Require(fork.Save().AsSpan().SequenceEqual(held), "legacy-v2-fork-version-preserved");
        writer.WriteString("legacyV2Fixture", "hinge-limit"); writer.WriteNumber("legacyV2PrefixTicks", 16); writer.WriteNumber("legacyV2ExactSuffixTicks", 16);
        writer.WriteString("legacyV2EmptySaveSha256", Hash(emptyLegacy)); writer.WriteString("legacyV2WarmSaveSha256", Hash(legacy)); writer.WriteString("legacyV2FinalSaveSha256", Hash(held));
        writer.WriteString("legacyV2Scope", "Artificial predecessor schema from current SweptPairs authority by replacing only version/fingerprint; no old product rebuild or old Stages case execution. Same-source continuation preserves old format and complete warm state.");
    }

    internal static bool CostManifoldStages(Utf8JsonWriter writer)
    {
        bool passed = true, speculativePassed = true, sweptPassed = true; int passedCells = 0;
        writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "ragdoll4", "dense64" })
        foreach (BatchedCollisionMode mode in new[] { BatchedCollisionMode.SweptPairs, BatchedCollisionMode.SpeculativeManifold })
        {
            writer.WriteStartObject(); var fixture = Make(name); StageFixtureFields(writer, fixture); var settings = ManifoldSettings(mode); WriteStageSettings(writer, settings, 4);
            var samples = new List<Sample>(Measured); var replayStatistics = new List<BatchedSolverStatistics>(Measured);
            string? failure = null, digest = null; string phase = "setup"; int attempted = 0, qualityTicks = 0, normalTicks = 0, fallbackTicks = 0;
            byte[]? final = null; Quality maximum = default; BatchedSolverStatistics statistics = default;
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
                int[] collections = [GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2];
                var times = samples.Select(s => s.Milliseconds).Order().ToArray(); writer.WriteNumber("windowMilliseconds", duration); writer.WriteNumber("meanMilliseconds", times.Average());
                writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]); writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartArray("collections"); foreach (int value in collections) writer.WriteNumberValue(value); writer.WriteEndArray();
                phase = "untimed-exact-replay-and-independent-quality"; final = world.Save(); statistics = world.LastStatistics;
                var replay = StageWorld(fixture, settings); byte[] initial = replay.Save(); var saves = new byte[Ticks][];
                for (int tick = 0; tick < Ticks; tick++)
                {
                    attempted = tick + 1; replay.StepJobs(scheduler, fixture.Inputs[tick]); saves[tick] = replay.Save();
                    if (mode == BatchedCollisionMode.SpeculativeManifold) ManifoldCounters(replay);
                    if (tick < Warm) continue; var q = Inspect(fixture, replay.Bodies); maximum = MergeQuality(maximum, q); Require(Within(q), "manifold-cost-independent-measured-tick-quality"); qualityTicks++;
                    var observed = replay.LastStatistics; replayStatistics.Add(observed);
                    if (mode == BatchedCollisionMode.SpeculativeManifold) { if (observed.ManifoldFallbackCount == 0) normalTicks++; else fallbackTicks++; }
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()) && qualityTicks == Measured, "manifold-cost-complete-same-mode-replay");
                if (mode == BatchedCollisionMode.SpeculativeManifold) Require(normalTicks > 0, "manifold-cost-normal-reduction-path-used-in-measured-window");
                digest = StageDigest(initial, saves); passedCells++;
            }
            catch (Exception error) { passed = false; failure = Error(error); if (mode == BatchedCollisionMode.SpeculativeManifold) speculativePassed = false; else sweptPassed = false; }
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); if (failure is not null) { writer.WriteString("failurePhase", phase); writer.WriteNumber("failureTick", attempted); }
            writer.WriteNumber("untimedMeasuredQualityTicks", qualityTicks); writer.WriteNumber("normalSpeculativeMeasuredTicks", normalTicks); writer.WriteNumber("fallbackMeasuredTicks", fallbackTicks);
            writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", Warm + i + 1); writer.WriteNumber("milliseconds", samples[i].Milliseconds);
                writer.WriteNumber("allocatedBytes", samples[i].Bytes); writer.WriteNumber("gen0", samples[i].Gen0); writer.WriteNumber("gen1", samples[i].Gen1); writer.WriteNumber("gen2", samples[i].Gen2); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("untimedMeasuredStepStatistics"); for (int i = 0; i < replayStatistics.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", Warm + i + 1); WriteManifoldStatistics(writer, replayStatistics[i]); writer.WriteEndObject(); } writer.WriteEndArray();
            WriteQuality(writer, maximum); WriteManifoldStatistics(writer, statistics); if (final is not null) writer.WriteString("finalSaveSha256", Hash(final));
            writer.WriteString("initialAndTickSaveTraceSha256", digest); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteBoolean("allManifoldCellsPassed", speculativePassed); writer.WriteBoolean("allSweptCellsPassed", sweptPassed);
        writer.WriteNumber("passedCells", passedCells); writer.WriteNumber("plannedCells", 4); writer.WriteBoolean("comparisonComplete", passed && passedCells == 4);
        writer.WriteString("scope", "Exactly SweptPairs then SpeculativeManifold per ragdoll4/dense64, Colored Jobs4, warm16/measure16 naturalGC/JIT. Separate numerical contracts, no cross-mode state equality or speed ratio emitted. Timed StepJobs includes its final fresh exact quality guard and any explicit prediction fallback. Independent quality and full same-mode replay for every measured Tick, counter statistics, Save/getters/hash/JSON are outside timing. Normal speculative solver narrowphase1 plus final quality1 is total2; fallback attempts are reported, not hidden as a one-pass result. All-thread allocations and16 raw Tick samples retained, failed cells preserve successful samples. No host/render/512ragdoll claim.");
        return passed && passedCells == 4;
    }
}
