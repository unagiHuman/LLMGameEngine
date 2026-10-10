using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

// Stage17.1 pure math reuse only. This same new diagnostic source is overlaid
// onto both immutable products; no preceding verification case is executed.
internal static class WorldSolverKernelChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? scheduler)
        => scheduler is null ? world.Step() : world.StepJobs(scheduler);
    private static PhysicsQuaternion Orientation(long x, long y, long z)
    {
        var q = new PhysicsQuaternion(x, y, z, S);
        Program.Require(q.TryNormalize(out q), "kernel17-normalize-orientation"); return q.Canonicalize();
    }
    private static long Support(PhysicsQuaternion q, PhysicsVector3 half)
    {
        var m = q.ToMatrix3();
        return PhysicsVector3.Dot(new(Math.Abs(m.M21Raw), Math.Abs(m.M22Raw), Math.Abs(m.M23Raw)), half).Raw;
    }
    internal static RigidDynamicsWorld Fixture(string name)
    {
        if (name is "dense64" or "dense64-moving" or "raw-contact" or "joint-fallback") return WorldColumnMemoryChecks.Fixture(name);
        if (name == "rotated-shared-correction")
        {
            var half = new PhysicsVector3(S / 2, S / 4, S / 8); var geometry = RigidGeometry.Box(half);
            var qa = Orientation(S / 4, S / 5, S / 7); var qb = Orientation(-S / 5, S / 7, S / 4);
            var a = RigidShapeMassProperties.CreateBody(11, 2 * S, geometry, new(0, Support(qa, half) - 4 * RigidContactWorld.SlopRaw, 0), orientation: qa);
            var b = RigidShapeMassProperties.CreateBody(31, 3 * S, geometry, new(2 * S, Support(qb, half) - 4 * RigidContactWorld.SlopRaw, S), orientation: qb);
            var world = new RigidDynamicsWorld([a, b], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2));
            Program.Require(ReferenceEquals(a.Geometry, b.Geometry) && a.State.Orientation != b.State.Orientation
                && world.Contacts.Any(c => c.BodyA == 11 && c.PenetrationRaw > RigidContactWorld.SlopRaw)
                && world.Contacts.Any(c => c.BodyA == 31 && c.PenetrationRaw > RigidContactWorld.SlopRaw), "kernel17-shared-geometry-real-correction-fixture");
            return world;
        }
        if (name == "sleep-fallback")
        {
            var seed = Fixture("rotated-shared-correction");
            return new(seed.Bodies, seed.Planes, seed.Settings, sleep: new(QuietTicks: 1));
        }
        if (name == "ccd-sphere-fallback")
        {
            var sphere = RigidShapeMassProperties.CreateBody(17, S, RigidGeometry.Sphere(S / 8), new(0, S / 8 - 4 * RigidContactWorld.SlopRaw, 0));
            return new([sphere], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2), continuousBodies: [17]);
        }
        if (name == "kinematic-fallback")
        {
            var half = new PhysicsVector3(S / 8, S / 8, S / 8); var geometry = RigidGeometry.Box(half);
            var a = RigidShapeMassProperties.CreateBody(17, S, geometry, new(0, S / 8 - 4 * RigidContactWorld.SlopRaw, 0));
            var b = RigidShapeMassProperties.CreateBody(71, S, geometry, new(4 * S, 4 * S, 0), isStatic: true);
            return new([a, b], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2), kinematicBodies: [71]);
        }
        throw new ArgumentException(name);
    }
    private static byte[] Contacts(RigidDynamicsWorld world)
    {
        using var memory = new MemoryStream(); using var writer = new BinaryWriter(memory);
        foreach (var c in world.Contacts)
        {
            writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.FeatureId);
            foreach (long raw in new[] { c.Point.XRaw, c.Point.YRaw, c.Point.ZRaw, c.Normal.XRaw, c.Normal.YRaw, c.Normal.ZRaw, c.PenetrationRaw }) writer.Write(raw);
            writer.Write(c.ChildA); writer.Write(c.ChildB);
        }
        return memory.ToArray();
    }
    internal static bool VerifyPosition(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var observations = new List<(string Fixture, int Workers, int Tick, int PositionJobs, int PositionRanges, bool PoseChanged)>(); string? failure = null;
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        try
        {
            foreach (string name in new[] { "dense64", "dense64-moving", "rotated-shared-correction", "raw-contact", "joint-fallback", "sleep-fallback", "ccd-sphere-fallback", "kinematic-fallback" })
            {
                var seed = Fixture(name); byte[] initial = seed.Save(); var initialBodies = seed.Bodies;
                Check(initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), name + "-initial-codec");
                hashes[name + "/initial"] = Program.Hash(initial); hashes[name + "/initial-contacts"] = Program.Hash(Contacts(seed));
                var reference = RigidDynamicsWorld.Load(initial); var expected = new (byte[] Save, byte[] Events, byte[] Contacts)[3];
                for (int tick = 0; tick < expected.Length; tick++)
                {
                    var result = reference.Step(); expected[tick] = (reference.Save(), Program.Events(result), Contacts(reference));
                    if (name == "rotated-shared-correction" && tick == 0)
                        Check(reference.Bodies.Any(b => initialBodies.Single(i => i.State.Definition.Id == b.State.Definition.Id).State.Position != b.State.Position), "kernel17-real-original-current-position-correction");
                    hashes[name + "/tick" + tick + "/save"] = Program.Hash(expected[tick].Save);
                    hashes[name + "/tick" + tick + "/events"] = Program.Hash(expected[tick].Events);
                    hashes[name + "/tick" + tick + "/contacts"] = Program.Hash(expected[tick].Contacts);
                }
                foreach (int workers in new[] { 1, 2, 4 })
                {
                    using var scheduler = new JobScheduler(workers); var actual = RigidDynamicsWorld.Load(initial);
                    for (int tick = 0; tick < expected.Length; tick++)
                    {
                        var result = actual.StepJobs(scheduler); var stats = actual.LastSolverJobStatistics;
                        Check(actual.Save().AsSpan().SequenceEqual(expected[tick].Save) && Program.Events(result).AsSpan().SequenceEqual(expected[tick].Events)
                            && Contacts(actual).AsSpan().SequenceEqual(expected[tick].Contacts), name + "-worker" + workers + "-tick" + tick);
                        bool changed = actual.Bodies.Any(b => initialBodies.Single(i => i.State.Definition.Id == b.State.Definition.Id).State.Position != b.State.Position);
                        observations.Add((name, workers, tick, stats.PositionIslandJobs, stats.PositionJobRanges, changed));
                        if (name == "rotated-shared-correction" && tick == 0)
                        {
                            Check(changed, "kernel17-worker-real-position-correction" + workers);
                            Check(stats.PositionIslandJobs > 0,
                                "kernel17-private-island-position-route-worker" + workers);
                        }
                        if (tick == 0)
                        {
                            byte[] middle = actual.Save(); var fork = actual.Fork(); var forkResult = fork.StepJobs(scheduler);
                            Check(middle.AsSpan().SequenceEqual(actual.Save()) && fork.Save().AsSpan().SequenceEqual(expected[1].Save)
                                && Program.Events(forkResult).AsSpan().SequenceEqual(expected[1].Events), name + "-mid-fork-owner-held-worker" + workers);
                            actual = RigidDynamicsWorld.Load(middle); Check(middle.AsSpan().SequenceEqual(actual.Save()), name + "-mid-load-worker" + workers);
                        }
                    }
                }
                var seedFork = seed.Fork(); var first = seedFork.Step();
                Check(seed.Save().AsSpan().SequenceEqual(initial) && seedFork.Save().AsSpan().SequenceEqual(expected[0].Save)
                    && Program.Events(first).AsSpan().SequenceEqual(expected[0].Events), name + "-initial-fork-owner-held");
            }
            FailureRetry(Check, hashes);
#if WORLD_POSITION_POSE_MATH_MEMO
            PositionMemoProperties(Check);
#endif
        }
        catch (Exception error) { failure = error.GetType().Name + ": " + error.Message; }
        writer.WriteString("failure", failure); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartArray("observations"); foreach (var item in observations)
        { writer.WriteStartObject(); writer.WriteString("fixture", item.Fixture); writer.WriteNumber("workers", item.Workers); writer.WriteNumber("tick", item.Tick); writer.WriteNumber("positionIslandJobs", item.PositionJobs); writer.WriteNumber("positionJobRanges", item.PositionRanges); writer.WriteBoolean("positionChangedFromInitial", item.PoseChanged); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
#if WORLD_POSITION_POSE_MATH_MEMO
        writer.WriteBoolean("actualPositionPoseMathHelperLinked", true);
#else
        writer.WriteBoolean("actualPositionPoseMathHelperLinked", false);
#endif
        writer.WriteString("scope", "Stage17.1 pure per-Body position math reuse: eight new scoped World traces, threeTicks workers1/2/4 exactSave/events/contacts; actual rotated/sharedGeometry unequalmass penetration aboveSlop and changedpose, serial Step owner/privateIsland Jobs1/2/4 observations, raw/Joint/sleep/CCD/kinematic fallback, midpointLoad/Fork, latefaultheld/drainedretry. Actual helper math/key/phase/failure properties are separate from full World authority. Original fullBody copy/validation and numerical formulas stay unchanged. No preceding case/suite, timing exploration, SDK/Console/GPU or general64Hz claim.");
        return failure is null;
    }
    private static void FailureRetry(Action<bool, string> check, SortedDictionary<string, string> hashes)
    {
        var half = new PhysicsVector3(S / 8, S / 8, S / 8); var geometry = RigidGeometry.Box(half);
        var edge = RigidShapeMassProperties.CreateBody(71, S, geometry, new(1024 * S - 3 * S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        var support = RigidShapeMassProperties.CreateBody(101, S, geometry, new(0, S / 8 - 4 * RigidContactWorld.SlopRaw, 0));
        var seed = new RigidDynamicsWorld([edge, support], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2));
        check(seed.Contacts.Any(c => c.BodyA == 101), "kernel17-contact-before-late-drift-failure");
        byte[] before = seed.Save(); hashes["late-bound/initial"] = Program.Hash(before);
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(before);
            string? code = null; try { Step(world, scheduler); } catch (RigidBodyException error) { code = error.Code; }
            check(code == "DYNAMICS_BOUNDS" && before.AsSpan().SequenceEqual(world.Save()), "kernel17-late-fault-owner-held-worker" + workers);
            scheduler?.Schedule(new JobGraph()).Complete();
            world = world.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(world.Save()); var expected = reference.Step(); var actual = Step(world, scheduler);
            check(reference.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)), "kernel17-late-fault-drained-retry-worker" + workers);
            hashes["late-bound/worker" + workers + "/code"] = code!; hashes["late-bound/worker" + workers + "/retry-save"] = Program.Hash(world.Save()); hashes["late-bound/worker" + workers + "/retry-events"] = Program.Hash(Program.Events(actual));
        }
    }
#if WORLD_POSITION_POSE_MATH_MEMO
    private static void PositionMemoProperties(Action<bool, string> check)
    {
        var half = new PhysicsVector3(S / 2, S / 4, S / 8); var geometry = RigidGeometry.Box(half);
        var qa = Orientation(S / 4, S / 5, S / 7); var qb = Orientation(-S / 5, S / 7, S / 4); var qc = Orientation(S / 7, -S / 9, S / 6);
        var a = RigidShapeMassProperties.CreateBody(11, 2 * S, geometry, new(0, 4 * S, 0), orientation: qa);
        var b = RigidShapeMassProperties.CreateBody(31, 3 * S, geometry, new(S, 4 * S, 0), orientation: qb);
        var currentA = a with { State = a.State with { Position = new(S / 1024, 4 * S, 0), Orientation = qc } };
        ContactBody[] roster = [a, b]; RigidPositionPoseMathMemo? reuse = null; int matrixCalls = 0, inverseCalls = 0;
        PhysicsMatrix3 Matrix(ContactBody body) { matrixCalls++; return body.State.Orientation.ToMatrix3(); }
        PhysicsMatrix3 Inverse(ContactBody body) { inverseCalls++; return RigidShapeMassProperties.BodyInverseInertia(body); }
        var scope = RigidPositionPoseMathMemo.BeginReusable(roster, true, ref reuse);
        try
        {
            var memo = RigidPositionPoseMathMemo.Current ?? throw new InvalidOperationException("position-math-scope-not-selected");
            check(ReferenceEquals(memo, reuse), "position-math-selected-private-owner");
            check(memo.Matrix(a, true, Matrix) == qa.ToMatrix3() && memo.Matrix(a, false, Matrix) == qa.ToMatrix3()
                && memo.Matrix(currentA, false, Matrix) == qc.ToMatrix3(), "position-math-original-current-independent-exact-matrices");
            check(memo.Matrix(b, true, Matrix) == qb.ToMatrix3() && memo.Matrix(b, false, Matrix) == qb.ToMatrix3(), "position-math-shared-geometry-distinct-body-pose");
            int heldCalls = matrixCalls;
            for (int i = 0; i < 16; i++)
            {
                check(memo.Matrix(a, true, Matrix) == qa.ToMatrix3() && memo.Matrix(currentA, false, Matrix) == qc.ToMatrix3()
                    && memo.Matrix(b, false, Matrix) == qb.ToMatrix3(), "position-math-original-current-alternation" + i);
            }
            check(matrixCalls == heldCalls, "position-math-alternation-keeps-each-successful-lane");
            check(memo.Inverse(a, Inverse) == RigidShapeMassProperties.BodyInverseInertia(a) && memo.Inverse(b, Inverse) == RigidShapeMassProperties.BodyInverseInertia(b), "position-math-body-specific-inverse-tensor");
            int heldInverse = inverseCalls; _ = memo.Inverse(currentA, Inverse);
            check(inverseCalls == heldInverse, "position-math-inverse-orientation-independent");
            foreach (var body in new[] { a, b, currentA }) foreach (var vector in new PhysicsVector3[] { new(17, -23, 31), new(S / 4, -S / 8, S / 16), new(-S / 9, S / 13, S / 17) })
            {
                var rotation = memo.Matrix(body, false, Matrix); var inverse = memo.Inverse(body, Inverse);
                // Keep three individually rounded transforms, never form a
                // world tensor or reassociate their fixed point operations.
                var actual = rotation.Transform(inverse.Transform(rotation.Transpose().Transform(vector)));
                var oracleRotation = body.State.Orientation.ToMatrix3();
                var expected = oracleRotation.Transform(RigidShapeMassProperties.BodyInverseInertia(body).Transform(oracleRotation.Transpose().Transform(vector)));
                check(actual == expected && actual == RigidContactSolver.WorldInverseInertia(body, vector), "position-math-three-rounded-transform-oracle-body" + body.State.Definition.Id + "-vector" + vector);
                var relative = vector - body.State.Position;
                check(rotation.Transpose().Transform(relative) == body.State.Orientation.Conjugate().Rotate(relative), "position-math-conjugate-local-exact-body" + body.State.Definition.Id + "-vector" + vector);
            }
            var changedMass = a with { State = a.State with { Definition = a.State.Definition with { MassRaw = 4 * S } } };
            int beforeMatrix = matrixCalls, beforeInverse = inverseCalls;
            _ = memo.Matrix(changedMass, true, Matrix); var massInverse = memo.Inverse(changedMass, Inverse);
            check(matrixCalls == beforeMatrix + 1 && inverseCalls == beforeInverse + 1 && massInverse != RigidShapeMassProperties.BodyInverseInertia(a), "position-math-definition-mass-key-invalidates");
            var changedGeometry = changedMass with { Geometry = RigidGeometry.Box(half) };
            beforeMatrix = matrixCalls; beforeInverse = inverseCalls; _ = memo.Matrix(changedGeometry, true, Matrix); _ = memo.Inverse(changedGeometry, Inverse);
            check(matrixCalls == beforeMatrix + 1 && inverseCalls == beforeInverse + 1, "position-math-geometry-reference-key-invalidates");
            var absent = a with { State = a.State with { Definition = a.State.Definition with { Id = 901 } } };
            beforeMatrix = matrixCalls; beforeInverse = inverseCalls;
            for (int i = 0; i < 2; i++) { _ = memo.Matrix(absent, true, Matrix); _ = memo.Inverse(absent, Inverse); }
            check(matrixCalls == beforeMatrix + 2 && inverseCalls == beforeInverse + 2, "position-math-unregistered-body-keeps-callback-fallback");
            _ = memo.Matrix(a, false, Matrix); _ = memo.Inverse(a, Inverse);
            var badMatrixBody = a with { State = a.State with { Orientation = new(0, 0, 0, 2 * S) } };
            beforeMatrix = matrixCalls;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool failed = false; try { _ = memo.Matrix(badMatrixBody, false, Matrix); } catch (ArgumentException) { failed = true; }
                check(failed, "position-math-failed-matrix-not-adopted-attempt" + attempt);
            }
            _ = memo.Matrix(a, false, Matrix); check(matrixCalls == beforeMatrix + 2, "position-math-failed-matrix-preserves-prior-success");
            var badInverseBody = a with { State = a.State with { Definition = a.State.Definition with { MassRaw = 0 } } };
            beforeInverse = inverseCalls;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool failed = false; try { _ = memo.Inverse(badInverseBody, Inverse); } catch (DivideByZeroException) { failed = true; }
                check(failed, "position-math-failed-inverse-not-adopted-attempt" + attempt);
            }
            _ = memo.Inverse(a, Inverse); check(inverseCalls == beforeInverse + 2, "position-math-failed-inverse-preserves-prior-success");
            beforeMatrix = matrixCalls;
            using (RigidPositionPoseMathMemo.BeginReusable(roster, false, ref reuse)) check(RigidPositionPoseMathMemo.Current is null, "position-math-disabled-nested-suspends-current");
            check(ReferenceEquals(memo, RigidPositionPoseMathMemo.Current), "position-math-disabled-nested-restores-current");
            _ = memo.Matrix(a, false, Matrix); check(matrixCalls == beforeMatrix, "position-math-disabled-nested-keeps-outer-receipt");
            using (RigidPositionPoseMathMemo.BeginReusable(roster, true, ref reuse))
            {
                check(!ReferenceEquals(memo, RigidPositionPoseMathMemo.Current) && ReferenceEquals(reuse, memo), "position-math-busy-nested-has-independent-owner");
                _ = RigidPositionPoseMathMemo.Current!.Matrix(a, false, Matrix);
            }
            check(ReferenceEquals(memo, RigidPositionPoseMathMemo.Current), "position-math-busy-nested-restores-owner");
            _ = memo.Matrix(a, false, Matrix); check(matrixCalls == beforeMatrix + 1, "position-math-busy-nested-does-not-overwrite-outer-proof");
        }
        finally { scope.Dispose(); }
        check(RigidPositionPoseMathMemo.Current is null, "position-math-dispose-removes-thread-current");
        int phaseMatrix = matrixCalls, phaseInverse = inverseCalls;
        using (RigidPositionPoseMathMemo.BeginReusable(roster, true, ref reuse))
        {
            _ = RigidPositionPoseMathMemo.Current!.Matrix(a, false, Matrix); _ = RigidPositionPoseMathMemo.Current.Inverse(a, Inverse);
            check(matrixCalls == phaseMatrix + 1 && inverseCalls == phaseInverse + 1, "position-math-next-phase-discards-all-prior-proofs");
        }
        check(RigidPositionPoseMathMemo.Current is null, "position-math-reused-phase-dispose-removes-current");
    }
#endif
    internal static void MeasurePosition(Utf8JsonWriter writer)
    {
        const int warm = 32, count = 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", false); writer.WriteStartArray("windows");
        foreach (string name in new[] { "dense64", "dense64-moving" })
        {
            using var scheduler = new JobScheduler(4); var world = Fixture(name); byte[] initial = world.Save();
            for (int tick = 0; tick < warm; tick++) world.StepJobs(scheduler);
            byte[] start = world.Save(); var samples = new Sample[count]; long totalAllocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)]; long window = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < count; tick++)
            {
                long allocated = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp(); _ = world.StepJobs(scheduler);
                samples[tick] = new(Stopwatch.GetElapsedTime(clock).TotalMilliseconds, GC.GetTotalAllocatedBytes(false) - allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocation = GC.GetTotalAllocatedBytes(true) - totalAllocated; int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            byte[] final = world.Save(); var reference = RigidDynamicsWorld.Load(start); var replay = RigidDynamicsWorld.Load(start); using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); bool narrow = true;
            for (int tick = 0; tick < count; tick++)
            {
                var expected = reference.Step(); var actual = replay.StepJobs(scheduler); byte[] expectedEvents = Program.Events(expected);
                Program.Require(expectedEvents.AsSpan().SequenceEqual(Program.Events(actual)), "kernel17-cost-untimed-event-replay-" + name); events.AppendData(expectedEvents);
                if (name == "dense64-moving") { var stats = replay.LastSolverJobStatistics; narrow &= stats.NarrowphaseBodyPairs > 0 && stats.NarrowphaseJobRanges > 0; }
            }
            Program.Require(final.AsSpan().SequenceEqual(reference.Save()) && final.AsSpan().SequenceEqual(replay.Save()), "kernel17-cost-untimed-full-save-replay-" + name);
            if (name == "dense64-moving") Program.Require(narrow, "kernel17-cost-real-moving-narrow-jobs");
            var ordered = samples.Select(s => s.Wall).Order().ToArray(); writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteNumber("workers", 4); writer.WriteNumber("bodies", world.Bodies.Length);
            writer.WriteString("initialSaveSha256", Program.Hash(initial)); writer.WriteString("startSaveSha256", Program.Hash(start)); writer.WriteString("finalSaveSha256", Program.Hash(final)); writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset()));
            writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(s => s.Wall)); writer.WriteNumber("medianMilliseconds", ordered[(count - 1) / 2]); writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * count) - 1]); writer.WriteNumber("maxMilliseconds", ordered[^1]); writer.WriteNumber("exceed15_625", ordered.Count(v => v > 15.625)); writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocation); writer.WriteNumber("allocatedBytesPerTick", (double)allocation / count); writer.WriteBoolean("allUntimedReplayMovingNarrowphaseAdopted", narrow);
            writer.WriteStartArray("collections"); foreach (int g in collections) writer.WriteNumberValue(g); writer.WriteEndArray(); writer.WriteStartArray("ticks"); foreach (var s in samples) { writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", s.Wall); writer.WriteNumber("allocatedBytes", s.Allocated); writer.WriteNumber("gen0", s.Gen0); writer.WriteNumber("gen1", s.Gen1); writer.WriteNumber("gen2", s.Gen2); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Only dense64Jobs4 and moving64Jobs4 one pair each. Warm32/measured32 naturalGC/JIT, no forcedGC/JITflags, full Save/getters/reflection/hash/JSON/derivedstatistics outside timedwindow. Measuredendpoint fullSave equals untimedserial+sameJobsroute and complete eventreplay. RealmovingNarrowphase observed in untimedreplay. No phaseprofile, repeatedfavorable timing, previoussuite, SDK/GPU/Console or host64Hz claim.");
    }
}
