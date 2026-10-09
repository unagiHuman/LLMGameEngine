using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

// One unchanged diagnostic overlay is used for each exact predecessor/candidate
// pair. Numerical authority includes full saves and complete ordered events.
internal static class WorldColumnMemoryChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    private readonly record struct Observation(string Fixture, int Workers, int Tick,
        RigidSolverJobStatistics Stats, int[] SubstepContactRows, string[] SubstepClosures);
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs)
        => jobs is null ? world.Step() : world.StepJobs(jobs);
    private static ContactBody Box(uint id, PhysicsVector3 position, bool isStatic = false,
        PhysicsVector3 velocity = default, PhysicsQuaternion? orientation = null, PhysicsVector3 momentum = default)
        => RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            position, velocity: velocity, orientation: orientation ?? PhysicsQuaternion.Identity,
            angularMomentum: momentum, isStatic: isStatic);

    internal static RigidDynamicsWorld Fixture(string name)
    {
        if (name is "dense64" or "dense64-moving")
        {
            var dense = Program.Fixture("dense64");
            return name == "dense64" ? dense : new(dense.Bodies.Select(body => body with
                { State = body.State with { Velocity = new(S / 64, 0, S / 128), AngularMomentum = new(S / 16384, S / 32768, S / 24576) } }),
                dense.Planes, new(default, FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
        }
        if (name == "rotated-unreferenced")
        {
            var q = new PhysicsQuaternion(S / 4, S / 5, S / 7, S);
            Program.Require(q.TryNormalize(out q), "column16-rotation-normalize"); q = q.Canonicalize();
            var m = q.ToMatrix3();
            long height = PhysicsVector3.Dot(new(Math.Abs(m.M21Raw), Math.Abs(m.M22Raw), Math.Abs(m.M23Raw)),
                new(S / 8, S / 8, S / 8)).Raw - RigidContactWorld.SlopRaw / 2;
            var world = new RigidDynamicsWorld([Box(17, new(0, height, 0), velocity: new(S / 32, 0, S / 64),
                orientation: q, momentum: new(S / 8192, S / 12288, S / 16384)),
                Box(37, new(0, -S / 8, 0), true), Box(71, new(12 * S, 4 * S, 0), velocity: new(S / 64, 0, 0)),
                Box(97, new(14 * S, 5 * S, 0), true)], [new(Floor, PhysicsVector3.UnitY, 0)],
                new(new(0, -S, 0), FrictionRaw: S / 2));
            Program.Require(world.Contacts.Any(c => c.BodyB == Floor) && world.Contacts.Any(c => c.BodyB == 37)
                && world.Contacts.All(c => c.BodyA is not 71 and not 97 && c.BodyB is not 71 and not 97),
                "column16-shared-plane-static-and-unreferenced-fixture");
            return world;
        }
        if (name == "raw-contact") return WorldIterationChecks.Fixture("raw-fallback");
        if (name == "joint-fallback") return Program.Fixture("coupled6");
        if (name == "box16") return Program.Fixture("dense64").WithConvergedBoxPosition16();
        if (name == "islands-shared-static")
        {
            var slab = RigidShapeMassProperties.CreateBody(901, S, RigidGeometry.Box(new(4 * S, S / 8, S)),
                new(7 * S / 2, -S / 8, 0), isStatic: true);
            var world = new RigidDynamicsWorld(Enumerable.Range(0, 8).Select(i => Box((uint)i + 1,
                new(i * S, S / 8, 0), velocity: new(0, -S / 64, 0))).Append(slab),
                [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2));
            Program.Require(world.Contacts.Count(c => c.BodyB == 901) >= 8 && world.Contacts.Any(c => c.BodyB == Floor),
                "islands16-actual-shared-static-slab-and-plane"); return world;
        }
        if (name is "many-islands" or "islands-changing" or "islands-joint")
        {
            int count = name == "many-islands" ? 64 : 8;
            var bodies = new List<ContactBody>(); var joints = new List<JointDefinition>();
            for (int i = 0; i < count; i++)
            {
                uint id = (uint)(4 * i + 1); long x = i * 2 * S;
                long elevation = name == "islands-changing" && i % 2 == 0 ? S / 1024 : 0;
                // Different first-contact substeps and separating pair endpoints
                // force changing exact dimensions/closures within one Tick.
                var velocity = name == "islands-changing" ? new PhysicsVector3(i % 2 == 0 ? S / 8 : -S / 16, -S / 8, 0) : default;
                bodies.Add(Box(id, new(x, S / 8 + elevation, 0), velocity: velocity));
                bodies.Add(Box(id + 1, new(x + S / 4 - RigidContactWorld.SlopRaw / 2, S / 8, 0), true));
                if (name == "islands-joint")
                {
                    bodies.Add(Box(id + 2, new(x, 3 * S / 4, 0), velocity: new(S / 64, 0, 0)));
                    joints.Add(new((uint)i + 1, JointKind.BallSocket, id, id + 2,
                        new(0, S / 4, 0), new(0, -3 * S / 8, 0), default, default, default, default));
                }
            }
            var world = new RigidDynamicsWorld(bodies, [new(Floor, PhysicsVector3.UnitY, 0)],
                new(default, FrictionRaw: S / 2), joints: joints, scaleProfile: RigidWorldScaleProfile.Test1024);
            return name == "islands-joint" ? world.WithCoupledJointPosition64() : world;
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
    private static (int[] Rows, string[] Closures) ContactDimensions(DynamicsStepResult result)
    {
        var rows = new int[4]; var closures = new string[4];
        for (int substep = 0; substep < 4; substep++)
        {
            var contacts = result.Events.Where(e => e.Substep == substep).Select(e => e.Contact).ToArray();
            rows[substep] = contacts.Length;
            closures[substep] = string.Join(',', contacts.SelectMany(c => new[] { c.BodyA, c.BodyB }).Distinct().Order());
        }
        return (rows, closures);
    }

    internal static bool Verify(Utf8JsonWriter writer, bool islands)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var observations = new List<Observation>(); string? failure = null;
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        try
        {
            string[] fixtures = islands ? ["many-islands", "islands-changing", "islands-shared-static", "islands-joint", "raw-contact"]
                : ["dense64", "dense64-moving", "rotated-unreferenced", "raw-contact", "joint-fallback", "box16"];
            foreach (string name in fixtures)
            {
                var seed = Fixture(name); byte[] initial = seed.Save();
                Check(initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), name + "-initial-codec");
                hashes[name + "/initial"] = Program.Hash(initial); hashes[name + "/initial-contacts"] = Program.Hash(Contacts(seed));
                var reference = RigidDynamicsWorld.Load(initial); var expected = new (byte[] Save, byte[] Events, byte[] Contacts)[3];
                for (int tick = 0; tick < expected.Length; tick++)
                {
                    var result = reference.Step(); expected[tick] = (reference.Save(), Program.Events(result), Contacts(reference));
                    if (name == "islands-joint" && tick == 0)
                        Check(reference.JointStates.Any(s => s.LinearImpulse != default || s.AlignmentImpulse != default
                            || s.LimitImpulseRaw != 0 || s.MotorImpulseRaw != 0), "islands-joint-real-current-nonzero-joint-state-first-tick");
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
                        Check(actual.Save().AsSpan().SequenceEqual(expected[tick].Save)
                            && Program.Events(result).AsSpan().SequenceEqual(expected[tick].Events)
                            && Contacts(actual).AsSpan().SequenceEqual(expected[tick].Contacts), name + "-worker" + workers + "-tick" + tick);
                        var dimensions = ContactDimensions(result); observations.Add(new(name, workers, tick, stats, dimensions.Rows, dimensions.Closures));
                        if (islands && workers > 1 && (name.StartsWith("islands", StringComparison.Ordinal) || name == "many-islands"))
                            Check(stats.VelocityIslandJobs > 0 && stats.VelocityJobRanges > 0, name + "-real-independent-island-jobs-worker" + workers + "-tick" + tick);
                        if (islands && name == "islands-changing" && tick == 0)
                            Check(dimensions.Rows.Distinct().Count() > 1 && dimensions.Closures.Distinct().Count() > 1,
                                "islands-changing-nonzero-impulse-event-dimensions-and-closure-worker" + workers);
                        if (name == "box16") Check(actual.ConvergedBoxPosition16Enabled, "box16-explicit-mode-kept-worker" + workers + "-tick" + tick);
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
            LateBound(Check, hashes, islands);
            ContactArithmeticFailure(Check, hashes);
            GraphFaults(Check);
#if WORLD_COLUMN_ITERATION_MEMO
            if (!islands) MemoProperties(Check);
#endif
#if WORLD_VELOCITY_ISLAND_ARRAYS
            if (islands) IslandArrayProperties(Check);
#endif
        }
        catch (Exception error) { failure = error.GetType().Name + ": " + error.Message; }
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteString("failure", failure);
        writer.WriteStartArray("observations"); foreach (var item in observations)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", item.Fixture); writer.WriteNumber("workers", item.Workers); writer.WriteNumber("tick", item.Tick);
            writer.WriteNumber("velocityIslandJobs", item.Stats.VelocityIslandJobs); writer.WriteNumber("velocityJobRanges", item.Stats.VelocityJobRanges);
            writer.WriteNumber("velocityColumnBodies", item.Stats.VelocityColumnBodies); writer.WriteNumber("velocityWaves", item.Stats.VelocityWaves);
            writer.WriteStartArray("substepNonzeroImpulseEventRows"); foreach (int row in item.SubstepContactRows) writer.WriteNumberValue(row); writer.WriteEndArray();
            writer.WriteStartArray("substepNonzeroImpulseEventClosures"); foreach (string closure in item.SubstepClosures) writer.WriteStringValue(closure); writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
#if WORLD_COLUMN_ITERATION_MEMO
        writer.WriteBoolean("actualColumnMemoHelperLinked", true);
#else
        writer.WriteBoolean("actualColumnMemoHelperLinked", false);
#endif
#if WORLD_VELOCITY_ISLAND_ARRAYS
        writer.WriteBoolean("actualIslandArrayHelperLinked", true);
#else
        writer.WriteBoolean("actualIslandArrayHelperLinked", false);
#endif
        writer.WriteString("scope", islands ? "Step2 focused exact independent-island input reuse. Shared static Body/Plane/Joint, actual Jobs2/4, changing per-substep nonzero impulse event row count and endpoint closure (not a direct solver-array dimension observation), linked actual pool properties, full Save/events/contact records, midpoint Load/Fork, late-bound held/retry, canonical wave failure after peer drain. No dense cost or previous suite rerun."
            : "Step1 focused exact column-memory optimization. Dense/moving friction, rotated Geometry Box with shared static Body/Plane and unreferenced Bodies, raw contact, mixed Joint, explicit BoxPosition16 mode, actual helper equality properties, full Save/events/contact records, workers1/2/4, midpoint Load/Fork, late-bound held/retry, canonical wave failure after peer drain. No previous suite rerun.");
        return failure is null;
    }

    private static void LateBound(Action<bool, string> check, SortedDictionary<string, string> hashes, bool islands)
    {
        var edge = Box(71, new(1024 * S - S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        IEnumerable<ContactBody> peers = Enumerable.Range(0, islands ? 8 : 1)
            .Select(i => Box((uint)i + 101, new(i * 2 * S, S / 8, 0), velocity: new(0, -S / 64, 0)));
        var seed = new RigidDynamicsWorld(peers.Append(edge), [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2));
        check(seed.Contacts.Length > 0, "late-bound-contact-phase-before-drift-fault");
        byte[] before = seed.Save(); hashes["late-bound/initial"] = Program.Hash(before);
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(before);
            string? code = null; try { Step(world, scheduler); } catch (RigidBodyException error) { code = error.Code; }
            check(code == "DYNAMICS_BOUNDS" && before.AsSpan().SequenceEqual(world.Save()), "late-bound-owner-held-worker" + workers);
            scheduler?.Schedule(new JobGraph()).Complete();
            world = world.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(world.Save()); var expected = reference.Step(); var actual = Step(world, scheduler);
            check(reference.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)), "late-bound-retry-worker" + workers);
            hashes["late-bound/worker" + workers + "/code"] = code!;
            hashes["late-bound/worker" + workers + "/retry-save"] = Program.Hash(world.Save());
            hashes["late-bound/worker" + workers + "/retry-events"] = Program.Hash(Program.Events(actual));
        }
    }

    private static void GraphFaults(Action<bool, string> check)
    {
#if WORLD_CONSTRAINT_WAVES
        var endpoints = new (int A, int B)[64]; endpoints[0] = (0, 1); endpoints[1] = (0, 2); endpoints[2] = (3, 4);
        for (int i = 3; i < endpoints.Length; i++) endpoints[i] = (5 + (i - 3) * 2, 6 + (i - 3) * 2);
        bool[] writable = Enumerable.Repeat(true, 127).ToArray();
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); int drained = 0, sequence = 0, early = 0, canonical = 0; string? failure = null;
            var waves = new RigidConstraintWaves(endpoints, writable, scheduler);
            try { waves.Execute(row =>
                {
                    if (row == 2) { early = Interlocked.Increment(ref sequence); throw new InvalidOperationException("later-row-early-wave"); }
                    if (row == 1) { canonical = Interlocked.Increment(ref sequence); throw new InvalidOperationException("first-canonical-row"); }
                    if (row >= 3) Interlocked.Increment(ref drained);
                }); }
            catch (InvalidOperationException error) { failure = error.Message; }
            check(failure == "first-canonical-row" && early > 0 && canonical > early && drained == 61, "column16-canonical-error-after-peer-drain-worker" + workers);
            scheduler.Schedule(new JobGraph()).Complete();
        }
#endif
    }

#if WORLD_VELOCITY_ISLAND_ARRAYS
    private static void IslandArrayProperties(Action<bool, string> check)
    {
        // Directly link and exercise the production allocator and cleanup. The
        // full World traces above test coordinator refill/merge semantics.
        static object[] Arrays(RigidVelocityIslandArrays a)
            => [a.Bodies, a.WorldIndices, a.Contacts, a.Target, a.States, a.Normal, a.Tangent];
        void Dimensions(RigidVelocityIslandArrays a, int bodies, int contacts, int joints, string name)
            => check(a.Bodies.Length == bodies && a.WorldIndices.Length == bodies && a.Contacts.Length == contacts
                && a.Target.Length == contacts && a.Normal.Length == contacts && a.Tangent.Length == contacts && a.States.Length == joints, name);
        void Distinct(RigidVelocityIslandArrays a, RigidVelocityIslandArrays b, string name)
            => check(!ReferenceEquals(a, b) && Arrays(a).Zip(Arrays(b)).All(pair => !ReferenceEquals(pair.First, pair.Second)), name);
        var pool = new RigidVelocityIslandArrayPool(); var first = pool.Get(3, 2, 1);
        Dimensions(first, 3, 2, 1, "island-pool-exact-initial-dimensions");
        var same = pool.Get(3, 2, 1);
        check(ReferenceEquals(first, same) && Arrays(first).Zip(Arrays(same)).All(pair => ReferenceEquals(pair.First, pair.Second)), "island-pool-same-exact-tuple-reuses-all-arrays");
        foreach (var size in new[] { (B: 4, C: 2, J: 1), (B: 3, C: 3, J: 1), (B: 3, C: 2, J: 2) })
        {
            var changed = pool.Get(size.B, size.C, size.J); Dimensions(changed, size.B, size.C, size.J, "island-pool-changed-dimension-" + size);
            Distinct(first, changed, "island-pool-different-exact-tuple-no-alias-" + size);
        }
        var separate = new RigidVelocityIslandArrayPool().Get(3, 2, 1);
        Distinct(first, separate, "island-pool-concurrent-owner-no-alias");
        var empty = pool.Get(0, 0, 0); Dimensions(empty, 0, 0, 0, "island-pool-zero-dimensions");
        var bounded = new RigidVelocityIslandArrayPool(); var retained = new RigidVelocityIslandArrays[16];
        for (int i = 0; i < retained.Length; i++) retained[i] = bounded.Get(i + 1, 1, 1);
        for (int i = 0; i < retained.Length; i++) check(ReferenceEquals(retained[i], bounded.Get(i + 1, 1, 1)), "island-pool-retained-shape" + i);
        var overflow = bounded.Get(17, 1, 1); Dimensions(overflow, 17, 1, 1, "island-pool-overflow-fresh-exact-dimensions");
        Distinct(overflow, bounded.Get(17, 1, 1), "island-pool-seventeenth-shape-not-retained");
        bool rejected = false; try { _ = pool.Get(-1, 2, 1); } catch (Exception error) when (error is OverflowException or ArgumentOutOfRangeException) { rejected = true; }
        check(rejected && ReferenceEquals(first, pool.Get(3, 2, 1)), "island-pool-invalid-dimensions-preserve-held-shape");
        void Refill(int seed)
        {
            for (int i = 0; i < first.Bodies.Length; i++) { first.Bodies[i] = Box((uint)(seed + i), new(i * S, 4 * S, 0)); first.WorldIndices[i] = seed + i; }
            for (int i = 0; i < first.Contacts.Length; i++)
            {
                first.Contacts[i] = new((uint)(seed + i), Floor, (ulong)(seed + i), new(seed, i, 0), PhysicsVector3.UnitY, i);
                first.Target[i] = seed + i; first.Normal[i] = seed + i + 1; first.Tangent[i] = new(seed, i, -seed);
            }
            for (int i = 0; i < first.States.Length; i++) first.States[i] = new((uint)(seed + i), new(seed, i, 0), new(0, seed, i), seed, seed + 1);
        }
        Refill(101); check(first.Bodies.All(body => body.Geometry is not null), "island-pool-body-reference-fixture");
        first.ClearBodyReferences();
        check(first.Bodies.All(body => body == default) && first.WorldIndices.SequenceEqual(new[] { 101, 102, 103 })
            && first.Normal.SequenceEqual(new long[] { 102, 103 }), "island-pool-drained-clear-releases-only-body-references");
        Refill(201);
        check(first.Bodies.Select(body => body.State.Definition.Id).SequenceEqual(new uint[] { 201, 202, 203 })
            && first.WorldIndices.SequenceEqual(new[] { 201, 202, 203 })
            && first.Contacts.Select(c => c.FeatureId).SequenceEqual(new ulong[] { 201, 202 })
            && first.Target.SequenceEqual(new long[] { 201, 202 }) && first.Normal.SequenceEqual(new long[] { 202, 203 })
            && first.Tangent.SequenceEqual(new PhysicsVector3[] { new(201, 0, -201), new(201, 1, -201) })
            && first.States[0] == new JointState(201, new(201, 0, 0), new(0, 201, 0), 201, 202), "island-pool-all-seven-arrays-accept-complete-current-phase-refill");
        first.ClearBodyReferences(); check(first.Bodies.All(body => body.Geometry is null), "island-pool-final-body-reference-clear");
    }
#endif

    private static void ContactArithmeticFailure(Action<bool, string> check, SortedDictionary<string, string> hashes)
    {
        // Legal maximum mass and restitution yield one centered support row:
        // target24 - incoming(-24), divided by 1/16 = 768 > impulse bound512.
        // Sphere center contact contributes zero angular effective mass.
        var heavy = RigidShapeMassProperties.CreateBody(71, 16 * S, RigidGeometry.Sphere(S / 8),
            new(-2 * S, S / 8, 0), velocity: new(0, -24 * S, 0));
        var peers = Enumerable.Range(0, 16).Select(i => Box((uint)i + 101, new(i * 2 * S, S / 8, 0)));
        var seed = new RigidDynamicsWorld(peers.Append(heavy), [new(Floor, PhysicsVector3.UnitY, 0)], new(default, RestitutionRaw: S, FrictionRaw: S / 2));
        check(seed.Contacts.Count(c => c.BodyA == 71 && c.BodyB == Floor) == 1, "contact-arithmetic-centered-sphere-support-row-present");
        byte[] before = seed.Save(); hashes["contact-arithmetic/initial"] = Program.Hash(before);
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(before);
            string? code = null; try { Step(world, scheduler); } catch (RigidBodyException error) { code = error.Code; }
            check(code == "DYNAMICS_IMPULSE_BOUNDS" && before.AsSpan().SequenceEqual(world.Save()), "contact-arithmetic-owner-held-worker" + workers);
            scheduler?.Schedule(new JobGraph()).Complete();
            world = world.WithBodyStateChanges([new(71, heavy.State, heavy.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(world.Save()); var expected = reference.Step(); var actual = Step(world, scheduler);
            check(reference.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)), "contact-arithmetic-drained-retry-worker" + workers);
            hashes["contact-arithmetic/worker" + workers + "/code"] = code!;
            hashes["contact-arithmetic/worker" + workers + "/retry-save"] = Program.Hash(world.Save());
            hashes["contact-arithmetic/worker" + workers + "/retry-events"] = Program.Hash(Program.Events(actual));
        }
    }

#if WORLD_COLUMN_ITERATION_MEMO
    private static void MemoProperties(Action<bool, string> check)
    {
        // This tests the linked production predicate as a mathematical contract,
        // including changes which cancel. It does not reconstruct its loop.
        long[][] columns = Enumerable.Range(0, 6).Select(i => new long[] { i + 1, long.MaxValue - i, long.MinValue + i }).ToArray();
        long[] normal = [0, S / 4]; PhysicsVector3[] tangent = [new(1, 2, 3), new(-4, 5, -6)];
        var memo = new RigidVelocityColumnIterationMemo(3, 2);
        void Begin() => memo.Begin(columns[0], columns[1], columns[2], columns[3], columns[4], columns[5], normal, tangent);
        bool Same() => memo.Unchanged(columns[0], columns[1], columns[2], columns[3], columns[4], columns[5], normal, tangent);
        Begin(); check(Same(), "column-memo-exact-initial-equality");
        for (int component = 0; component < columns.Length; component++)
        {
            columns[component][0]++; check(!Same(), "column-memo-reject-component" + component);
            columns[component][0]--; check(Same(), "column-memo-accept-cancel-component" + component);
        }
        normal[0]++; check(!Same(), "column-memo-reject-normal-only"); normal[0]--; check(Same(), "column-memo-accept-normal-cancel");
        for (int axis = 0; axis < 3; axis++)
        {
            var old = tangent[1]; tangent[1] = axis switch { 0 => old with { XRaw = old.XRaw + 1 }, 1 => old with { YRaw = old.YRaw + 1 }, _ => old with { ZRaw = old.ZRaw + 1 } };
            check(!Same(), "column-memo-reject-tangent-axis" + axis); tangent[1] = old; check(Same(), "column-memo-accept-tangent-cancel-axis" + axis);
        }
        check(!memo.Unchanged(columns[0].AsSpan(1), columns[1], columns[2], columns[3], columns[4], columns[5], normal, tangent), "column-memo-reject-body-dimension");
        check(!memo.Unchanged(columns[0], columns[1], columns[2], columns[3], columns[4], columns[5], normal.AsSpan(1), tangent), "column-memo-reject-normal-dimension");
        check(!memo.Unchanged(columns[0], columns[1], columns[2], columns[3], columns[4], columns[5], normal, tangent.AsSpan(1)), "column-memo-reject-tangent-dimension");
        string? failure = null;
        try { memo.Begin(columns[0].AsSpan(1), columns[1], columns[2], columns[3], columns[4], columns[5], normal, tangent); }
        catch (ArgumentException error) { failure = error.Message; }
        check(failure == "VELOCITY_COLUMN_MEMO_DIMENSIONS" && Same(), "column-memo-invalid-begin-preserves-prior-snapshot");
        columns[5][0] += 7; normal[1] += 11; tangent[0] = new(8, 9, 10); Begin();
        check(Same(), "column-memo-phase-reuse-overwrites-all-fields"); columns[5][0] -= 7;
        check(!Same(), "column-memo-new-snapshot-does-not-use-old-phase");
    }
#endif

    internal static void Measure(Utf8JsonWriter writer, bool islands)
    {
        const int warm = 32, count = 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", false);
        writer.WriteStartArray("windows");
        (string Name, int Workers)[] cells = islands ? [("many-islands", 4)] : [("dense64", 0), ("dense64", 4), ("dense64-moving", 4)];
        foreach (var cell in cells)
        {
            using var scheduler = cell.Workers == 0 ? null : new JobScheduler(cell.Workers);
            var world = Fixture(cell.Name); byte[] initial = world.Save();
            for (int i = 0; i < warm; i++) Step(world, scheduler);
            byte[] start = world.Save(); var samples = new Sample[count];
            long totalAllocated = GC.GetTotalAllocatedBytes(true); int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            long window = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long allocation = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                long clock = Stopwatch.GetTimestamp(); _ = Step(world, scheduler);
                double wall = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                samples[i] = new(wall, GC.GetTotalAllocatedBytes(false) - allocation, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - totalAllocated;
            int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            byte[] final = world.Save(); var reference = RigidDynamicsWorld.Load(start); var replay = RigidDynamicsWorld.Load(start);
            using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); bool adopted = true;
            for (int i = 0; i < count; i++)
            {
                var expected = reference.Step(); var actual = Step(replay, scheduler); byte[] expectedEvents = Program.Events(expected);
                Program.Require(expectedEvents.AsSpan().SequenceEqual(Program.Events(actual)), "column16-cost-untimed-event-replay-" + cell.Name);
                events.AppendData(expectedEvents); var stats = replay.LastSolverJobStatistics;
                if (islands) adopted &= stats.VelocityIslandJobs > 0 && stats.VelocityJobRanges > 0;
                else if (cell.Name == "dense64-moving") adopted &= stats.NarrowphaseBodyPairs > 0 && stats.NarrowphaseJobRanges > 0;
            }
            Program.Require(final.AsSpan().SequenceEqual(reference.Save()) && final.AsSpan().SequenceEqual(replay.Save()), "column16-cost-untimed-full-save-replay-" + cell.Name);
            if (islands || cell.Name == "dense64-moving") Program.Require(adopted, "column16-cost-real-jobs-replay-" + cell.Name);
            writer.WriteStartObject(); writer.WriteString("fixture", cell.Name); writer.WriteNumber("workers", cell.Workers); writer.WriteNumber("bodies", world.Bodies.Length);
            writer.WriteString("initialSaveSha256", Program.Hash(initial)); writer.WriteString("startSaveSha256", Program.Hash(start)); writer.WriteString("finalSaveSha256", Program.Hash(final));
            writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset())); var ordered = samples.Select(s => s.Wall).Order().ToArray();
            writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(s => s.Wall)); writer.WriteNumber("medianMilliseconds", ordered[(count - 1) / 2]);
            writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * count) - 1]); writer.WriteNumber("maxMilliseconds", ordered[^1]); writer.WriteNumber("exceed15_625", ordered.Count(v => v > 15.625));
            writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / count);
            writer.WriteBoolean("allUntimedReplayRelevantJobsAdopted", adopted); writer.WriteStartArray("collections"); foreach (int g in collections) writer.WriteNumberValue(g); writer.WriteEndArray();
            writer.WriteStartArray("ticks"); foreach (var s in samples)
            { writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", s.Wall); writer.WriteNumber("allocatedBytes", s.Allocated); writer.WriteNumber("gen0", s.Gen0); writer.WriteNumber("gen1", s.Gen1); writer.WriteNumber("gen2", s.Gen2); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "One warm32/measured32 pair per relevant whole-Tick cell. Natural GC/JIT, JIT flags unset. Save/getters/reflection/JSON/hash/constructor and full event replay stay outside measured window. All-thread GC and clock bookkeeping observed during timing. No repeated favorable timing search, previous suite, dense Step2 cell, host64Hz or long-play certification.");
    }
}
