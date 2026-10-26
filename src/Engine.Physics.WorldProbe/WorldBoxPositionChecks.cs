#if WORLD_BOX_POSITION_CHECKS
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.WorldProbe;

// Stage15 Step3 compares two intentionally different solvers. Public metadata
// is bound once; neither reflection nor quality metrics enter the cost window.
internal static class WorldBoxPositionChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int Ticks = 32;
    private static readonly MethodInfo? FactoryMethod = typeof(RigidDynamicsWorld).GetMethod("WithConvergedBoxPosition16", Type.EmptyTypes);
    private static readonly Func<RigidDynamicsWorld, RigidDynamicsWorld>? Factory = FactoryMethod?.CreateDelegate<Func<RigidDynamicsWorld, RigidDynamicsWorld>>();
    private static readonly PropertyInfo? EnabledProperty = typeof(RigidDynamicsWorld).GetProperty("ConvergedBoxPosition16Enabled");
    private static readonly PropertyInfo? CountProperty = typeof(RigidDynamicsWorld).GetProperty("LastConvergedBoxPositionIterationCount");
    private static readonly FieldInfo? StopField = typeof(RigidDynamicsWorld).GetField("ConvergedBoxPosition16StopResidualRaw");
    private static readonly string[] Names = ["dense64", "dense64-moving", "anisotropic6"];
    private sealed record Trace(byte[] Initial, byte[][] Saves, byte[][] Events);
    private readonly record struct Quality(string Fixture, int Tick, uint PositionBody, double PositionMetres,
        uint RotationBody, double RotationDegrees, long FreshContactRaw, long SupportRaw, int FreshContacts,
        int NewPairs, double OldKinetic, double ModeKinetic, double OldPotential, double ModePotential, int Iterations);
    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2);
    private static bool Enabled(RigidDynamicsWorld world) => EnabledProperty?.GetValue(world) is true;
    private static int Iterations(RigidDynamicsWorld world) => CountProperty?.GetValue(world) is int value ? value : 0;
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs) => jobs is null ? world.Step() : world.StepJobs(jobs);
    private static RigidDynamicsWorld Mode(RigidDynamicsWorld world)
        => Factory is { } factory ? factory(world) : throw new InvalidOperationException("candidate-mode-public-api-missing");

    private static RigidDynamicsWorld Fixture(string name)
    {
        if (name != "anisotropic6") return WorldIterationChecks.Fixture(name);
        var bodies = new ContactBody[6];
        for (int i = 0; i < bodies.Length; i++)
        {
            var q = new PhysicsQuaternion(S / (4 + i), S / (5 + i), S / (7 + i), S);
            Program.Require(q.TryNormalize(out q), "box16-anisotropic-normalize"); q = q.Canonicalize();
            var dimensions = new PhysicsVector3(S / 2, S / 4, S / 8 + i * S / 64); var matrix = q.ToMatrix3();
            long height = PhysicsVector3.Dot(new(Math.Abs(matrix.M21Raw), Math.Abs(matrix.M22Raw), Math.Abs(matrix.M23Raw)), dimensions).Raw;
            bodies[i] = RigidShapeMassProperties.CreateBody((uint)i + 101, (i + 1) * S, RigidGeometry.Box(dimensions),
                new(i * S, height - RigidContactWorld.SlopRaw / 2, i % 2 * S), velocity: new(S / 128, 0, -S / 256),
                orientation: q, angularMomentum: new(S / 4096, -S / 8192, S / 12288));
        }
        return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2));
    }

    private static Trace DefaultTrace(string name, SortedDictionary<string, string> hashes)
    {
        var world = Fixture(name); byte[] initial = world.Save(); var saves = new byte[Ticks][]; var events = new byte[Ticks][];
        hashes[name + "/initial"] = Program.Hash(initial);
        for (int tick = 0; tick < Ticks; tick++)
        {
            events[tick] = Program.Events(world.Step()); saves[tick] = world.Save();
            hashes[name + "/tick" + tick + "/save"] = Program.Hash(saves[tick]);
            hashes[name + "/tick" + tick + "/events"] = Program.Hash(events[tick]);
        }
        return new(initial, saves, events);
    }

    private static BigInteger DotRaw(PhysicsVector3 a, PhysicsVector3 b)
        => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    // Energy uses exact common Q32 numerators, without a rounded-up tolerance.
    private static BigInteger Kinetic(ContactBody[] bodies)
    {
        BigInteger sum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
            sum += body.State.Definition.MassRaw * DotRaw(body.State.Velocity, body.State.Velocity)
                + S * DotRaw(body.State.AngularMomentum, RigidContactSolver.AngularVelocity(body));
        return sum;
    }
    private static double Potential(ContactBody[] bodies, PhysicsVector3 gravity)
    {
        BigInteger sum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
            sum -= body.State.Definition.MassRaw * DotRaw(gravity, body.State.Position);
        return (double)sum / ((double)S * S * S);
    }
    private static bool EnergyWithin(BigInteger oldEnergy, BigInteger modeEnergy, int bodies)
    {
        BigInteger scaleCubed = BigInteger.Pow(S, 3), delta = modeEnergy - oldEnergy;
        return oldEnergy * 100_000 >= bodies * 200 * scaleCubed
            ? delta * 100 <= oldEnergy : delta * 100_000 <= bodies * 2 * scaleCubed;
    }
    private static double RotationDegrees(PhysicsQuaternion a, PhysicsQuaternion b)
    {
        BigInteger dot = (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw + (BigInteger)a.WRaw * b.WRaw;
        BigInteger aa = (BigInteger)a.XRaw * a.XRaw + (BigInteger)a.YRaw * a.YRaw + (BigInteger)a.ZRaw * a.ZRaw + (BigInteger)a.WRaw * a.WRaw;
        BigInteger bb = (BigInteger)b.XRaw * b.XRaw + (BigInteger)b.YRaw * b.YRaw + (BigInteger)b.ZRaw * b.ZRaw + (BigInteger)b.WRaw * b.WRaw;
        double cosine = (double)BigInteger.Abs(dot) / Math.Sqrt((double)aa * (double)bb);
        return 2 * Math.Acos(Math.Clamp(cosine, 0, 1)) * 180 / Math.PI;
    }
    private static long SupportResidual(ContactBody[] bodies, RigidPlane[] planes)
    {
        long maximum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
        {
            var d = body.State.Definition.Dimensions; var r = body.State.Orientation.ToMatrix3();
            foreach (var plane in planes)
            for (int bits = 0; bits < 8; bits++)
            {
                var vertex = body.State.Position + r.Transform(new((bits & 1) != 0 ? d.XRaw : -d.XRaw,
                    (bits & 2) != 0 ? d.YRaw : -d.YRaw, (bits & 4) != 0 ? d.ZRaw : -d.ZRaw));
                maximum = Math.Max(maximum, plane.OffsetRaw - PhysicsVector3.Dot(plane.Normal, vertex).Raw);
            }
        }
        return maximum;
    }

    internal static bool Verify(Utf8JsonWriter writer, string variant)
    {
        var defaults = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var modes = new SortedDictionary<string, string>(StringComparer.Ordinal); var quality = new List<Quality>(); var checks = new List<string>();
        string? failure = null; bool executed = false;
        void Check(bool valid, string name) { Program.Require(valid, name); checks.Add(name); }
        try
        {
            var traces = Names.ToDictionary(name => name, name => DefaultTrace(name, defaults), StringComparer.Ordinal);
            Check(defaults.Count == 195, "box16-default32Tick-195-full-authorities");
            if (variant == "candidate")
            {
                Check(Factory is not null && EnabledProperty is not null && CountProperty is not null, "box16-public-mode-api");
                Check(StopField?.GetRawConstantValue() is long stop && stop == 3 * S / 8192, "box16-stop-residual-fixed-3Sover8192");
                executed = true;
                foreach (string name in Names)
                {
                    var world = Mode(Fixture(name)); byte[] initial = world.Save(); modes[name + "/initial"] = Program.Hash(initial);
                    Check(Enabled(world) && Enabled(RigidDynamicsWorld.Load(initial)) && Iterations(RigidDynamicsWorld.Load(initial)) == 0
                        && initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), name + "-mode-initial-codec");
                    var expected = new Trace(initial, new byte[Ticks][], new byte[Ticks][]);
                    var priorPairs = new RigidContactWorld(world.Bodies, world.Planes).Contacts.Select(contact => (contact.BodyA, contact.BodyB)).ToHashSet();
                    for (int tick = 0; tick < Ticks; tick++)
                    {
                        var result = world.Step(); var bodies = world.Bodies; var old = RigidDynamicsWorld.Load(traces[name].Saves[tick]).Bodies;
                        var byId = old.ToDictionary(body => body.State.Definition.Id); BigInteger maxDistance = 0; uint positionBody = 0, rotationBody = 0;
                        double maxRotation = 0; int dynamicCount = 0;
                        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
                        {
                            dynamicCount++; var before = byId[body.State.Definition.Id]; var delta = body.State.Position - before.State.Position;
                            BigInteger distance = DotRaw(delta, delta); if (distance > maxDistance) { maxDistance = distance; positionBody = body.State.Definition.Id; }
                            double rotation = RotationDegrees(body.State.Orientation, before.State.Orientation);
                            if (rotation > maxRotation) { maxRotation = rotation; rotationBody = body.State.Definition.Id; }
                        }
                        // A new public ContactWorld rebuilds all pairs from the final pose;
                        // no accepted World contact cache or private witness receipt is used.
                        var fresh = new RigidContactWorld(bodies, world.Planes).Contacts;
                        long penetration = fresh.Select(contact => contact.PenetrationRaw).DefaultIfEmpty().Max();
                        long support = SupportResidual(bodies, world.Planes); var pairs = fresh.Select(contact => (contact.BodyA, contact.BodyB)).ToHashSet();
                        int newPairs = pairs.Count(pair => !priorPairs.Contains(pair)); priorPairs = pairs;
                        BigInteger oldEnergy = Kinetic(old), modeEnergy = Kinetic(bodies); int iterations = Iterations(world);
                        quality.Add(new(name, tick + 1, positionBody, Math.Sqrt((double)maxDistance) / S, rotationBody, maxRotation,
                            penetration, support, fresh.Length, newPairs, (double)oldEnergy / (2 * (double)S * S * S),
                            (double)modeEnergy / (2 * (double)S * S * S), Potential(old, world.Settings.Gravity), Potential(bodies, world.Settings.Gravity), iterations));
                        expected.Saves[tick] = world.Save(); expected.Events[tick] = Program.Events(result);
                        modes[name + "/tick" + tick + "/save"] = Program.Hash(expected.Saves[tick]); modes[name + "/tick" + tick + "/events"] = Program.Hash(expected.Events[tick]);
                        Check(maxDistance <= (BigInteger)(S / 512) * (S / 512), name + "-position-Sover512-tick" + tick);
                        Check(maxRotation <= .5, name + "-sign-invariant-quaternion-half-degree-tick" + tick);
                        Check(EnergyWithin(oldEnergy, modeEnergy, dynamicCount), name + "-dynamic-kinetic-1percent-or10microJ-tick" + tick);
                        Check(penetration <= S / 2048 && support <= S / 2048, name + "-fresh-contact-and-support-Sover2048-tick" + tick);
                        Check(iterations is >= 4 and <= 64, name + "-successful-four-phase-iteration-count-tick" + tick);
                    }
                    foreach (int workers in new[] { 1, 2, 4 })
                    {
                        using var scheduler = new JobScheduler(workers); var actual = RigidDynamicsWorld.Load(initial);
                        for (int tick = 0; tick < Ticks; tick++)
                        {
                            var result = actual.StepJobs(scheduler);
                            Check(actual.Save().AsSpan().SequenceEqual(expected.Saves[tick]) && Program.Events(result).AsSpan().SequenceEqual(expected.Events[tick]),
                                name + "-mode-exact-worker" + workers + "-tick" + tick);
                            if (tick == 15)
                            {
                                int count = Iterations(actual); var fork = actual.Fork(); byte[] midpoint = actual.Save();
                                Check(Enabled(fork) && Iterations(fork) == count, name + "-fork-derived-count-worker" + workers);
                                var forkResult = fork.Step();
                                Check(actual.Save().AsSpan().SequenceEqual(midpoint) && fork.Save().AsSpan().SequenceEqual(expected.Saves[16])
                                    && Program.Events(forkResult).AsSpan().SequenceEqual(expected.Events[16]), name + "-mid-fork-owner-held-worker" + workers);
                                actual = RigidDynamicsWorld.Load(midpoint);
                                Check(Enabled(actual) && Iterations(actual) == 0 && actual.Save().AsSpan().SequenceEqual(midpoint), name + "-mid-load-flag-count-worker" + workers);
                            }
                        }
                    }
                }
                ProfileAndFailure(Check, modes); Session(Check, modes);
            }
        }
        catch (Exception error) { failure = error is RigidBodyException rigid ? rigid.Code + ": " + error.Message : error.Message; }
        writer.WriteBoolean("modeAvailable", Factory is not null); writer.WriteBoolean("modeExecuted", executed);
        writer.WriteBoolean("modeQualityPassed", variant == "candidate" && executed && failure is null);
        writer.WriteString("failure", failure); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        WriteHashes(writer, "defaultAuthorityHashes", defaults); WriteHashes(writer, "modeAuthorityHashes", modes);
        writer.WriteStartArray("quality"); foreach (var row in quality)
        {
            writer.WriteStartObject(); writer.WriteString("fixture", row.Fixture); writer.WriteNumber("tick", row.Tick);
            writer.WriteNumber("maxPositionBody", row.PositionBody); writer.WriteNumber("maxPositionMetres", row.PositionMetres);
            writer.WriteNumber("maxRotationBody", row.RotationBody); writer.WriteNumber("maxRotationDegrees", row.RotationDegrees);
            writer.WriteNumber("freshContactMaxResidualRaw", row.FreshContactRaw); writer.WriteNumber("supportMaxResidualRaw", row.SupportRaw);
            writer.WriteNumber("freshContactCount", row.FreshContacts); writer.WriteNumber("newPairCount", row.NewPairs);
            writer.WriteNumber("oldKineticJoules", row.OldKinetic); writer.WriteNumber("modeKineticJoules", row.ModeKinetic);
            writer.WriteNumber("oldPotentialJoules", row.OldPotential); writer.WriteNumber("modePotentialJoules", row.ModePotential);
            writer.WriteNumber("positionIterationCount", row.Iterations); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Stage15 Step3: unchanged default32Tick traces are common authority, candidate explicit mode alone must satisfy immutable per-body maximum COM S/512, sign-invariant quaternion0.5degree, each-Tick Dynamic kinetic old+max(1percent,10microJ*DynamicCount), fresh all-contact/support S/2048. Potential recorded separately. dense64/moving64/general3D anisotropic6, workers1/2/4 exact mode Save/events, midLoad/Fork, mode profile and transactional rejection/retry plus one actual Session. Baseline absence is not mode execution or mode success. First quality failure preserves valid failed JSON and forbids Native/Cost; thresholds are not relaxed. No old143/Numeric/GPU/Console/SDK or general quality/64Hz certification.");
        return failure is null;
    }

    private static void WriteHashes(Utf8JsonWriter writer, string name, SortedDictionary<string, string> hashes)
    { writer.WriteStartObject(name); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject(); }
    private static string? Failure(Action action)
    { try { action(); return null; } catch (RigidBodyException error) { return error.Code; } catch (EcsException error) { return error.Code; } }
    private static void ProfileAndFailure(Action<bool, string> check, SortedDictionary<string, string> hashes)
    {
        foreach (string name in new[] { "raw-fallback", "joint-fallback" })
        {
            var rejected = WorldIterationChecks.Fixture(name); byte[] before = rejected.Save();
            check(Failure(() => Mode(rejected)) == "BOX_POSITION16_PROFILE_UNSUPPORTED" && before.AsSpan().SequenceEqual(rejected.Save()), name + "-mode-profile-reject-owner-held");
        }
        var ccd = Fixture("anisotropic6").WithContactManifoldCcd(); byte[] ccdSave = ccd.Save();
        check(Failure(() => Mode(ccd)) == "BOX_POSITION16_PROFILE_UNSUPPORTED" && ccdSave.AsSpan().SequenceEqual(ccd.Save()), "box16-ccd-profile-reject-owner-held");
        var seed = Fixture("anisotropic6"); var mode = Mode(seed); byte[] modeSave = mode.Save();
        check(Failure(() => mode.Restore(seed.Save())) == "DYNAMICS_SNAPSHOT_TOPOLOGY" && modeSave.AsSpan().SequenceEqual(mode.Save()), "box16-world-restore-profile-reject-held");
        mode.Step(); byte[] ticked = mode.Save();
        check(Failure(() => Mode(mode)) == "BOX_POSITION16_INITIAL_TICK" && ticked.AsSpan().SequenceEqual(mode.Save()), "box16-ticked-factory-reject-held");
        var edge = RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            new(1024 * S - S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        byte[] initial = Mode(new([edge], settings: new(default, FrictionRaw: S / 2))).Save();
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial); int count = Iterations(world);
            check(Failure(() => Step(world, scheduler)) == "DYNAMICS_BOUNDS" && initial.AsSpan().SequenceEqual(world.Save())
                && Iterations(world) == count && Enabled(world), "box16-late-bound-owner-and-derived-count-held-worker" + workers);
            world = world.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(world.Save()); var expected = reference.Step(); var actual = Step(world, scheduler);
            check(Enabled(world) && reference.Save().AsSpan().SequenceEqual(world.Save()) && Program.Events(expected).AsSpan().SequenceEqual(Program.Events(actual)), "box16-late-bound-retry-worker" + workers);
            hashes["late-bound/worker" + workers + "/save"] = Program.Hash(world.Save()); hashes["late-bound/worker" + workers + "/events"] = Program.Hash(Program.Events(actual));
        }
    }

    private static EntityId Entity(uint id) => EntityId.Parse($"a7150000-0000-4000-8000-{id:x12}");
    private static MutableRigidSession MakeSession(bool mode)
    {
        var world = Fixture("anisotropic6"); if (mode) world = Mode(world);
        var bindings = world.Bodies.Select(body => new PhysicsEntityBinding(Entity(body.State.Definition.Id), body.State.Definition.Id))
            .Concat(world.Planes.Select(plane => new PhysicsEntityBinding(Entity(plane.Id), plane.Id)));
        return new(world, bindings, seed: 0x715ec5, systems: [new("rng", usesRandom: true), new("peer")]);
    }
    private static EcsSystemInvocation[] Good() => [new("rng", context => _ = context.NextRandomUInt32()), new("peer", _ => { })];
    private static void Session(Action<bool, string> check, SortedDictionary<string, string> hashes)
    {
        var owner = MakeSession(true); owner.QueueCreate(new(Entity(2_000_000), "stage15-mode-pending")); byte[] pending = owner.Save();
        check(Enabled(owner.Physics) && pending.AsSpan().SequenceEqual(MutableRigidSession.Load(pending).Save()), "box16-real-session-mode-codec");
        check(Failure(() => owner.Restore(MakeSession(false).Save())) == "MUTABLE_RESTORE_PROFILE" && pending.AsSpan().SequenceEqual(owner.Save()), "box16-session-restore-profile-reject-held");
        int drained = 0; ulong rng = owner.World.RngCursor; string? failure = null; using var jobs = new JobScheduler(4);
        try { owner.StepChangesJobs(jobs, systems: [new("rng", context => { _ = context.NextRandomUInt32(); throw new InvalidOperationException("stage15-late-mode-ecs"); }), new("peer", _ => Interlocked.Increment(ref drained))]); }
        catch (Exception error) { while (error is JobExecutionException && error.InnerException is not null) error = error.InnerException; failure = error.Message; }
        check(failure == "stage15-late-mode-ecs" && drained == 1 && pending.AsSpan().SequenceEqual(owner.Save()) && owner.World.RngCursor == rng
            && owner.PendingCount == 1 && Enabled(owner.Physics), "box16-session-late-ecs-drain-physics-fifo-rng-mode-held");
        var reference = MutableRigidSession.Load(pending); var expected = reference.StepChanges(systems: Good()); var actual = owner.StepChangesJobs(jobs, systems: Good());
        check(reference.Save().AsSpan().SequenceEqual(owner.Save()) && WorldSessionChecks.ResultHash(expected) == WorldSessionChecks.ResultHash(actual), "box16-session-retry-exact-save-result");
        byte[] midpoint = owner.Save(); var loaded = MutableRigidSession.Load(midpoint); var next = owner.StepChanges(systems: Good()); var resumed = loaded.StepChangesJobs(jobs, systems: Good());
        check(Enabled(loaded.Physics) && loaded.Save().AsSpan().SequenceEqual(owner.Save()) && WorldSessionChecks.ResultHash(next) == WorldSessionChecks.ResultHash(resumed), "box16-session-mid-load-exact-suffix");
        owner.Restore(midpoint); check(Enabled(owner.Physics) && midpoint.AsSpan().SequenceEqual(owner.Save()), "box16-session-same-profile-restore-mode-preserved");
        hashes["session/pending"] = Program.Hash(pending); hashes["session/retry-save"] = Program.Hash(midpoint);
        hashes["session/retry-result"] = WorldSessionChecks.ResultHash(actual); hashes["session/suffix-save"] = Program.Hash(loaded.Save());
        hashes["session/suffix-result"] = WorldSessionChecks.ResultHash(resumed);
    }

    internal static void Measure(Utf8JsonWriter writer, string runtime, string variant)
    {
        const int warm = 32, count = 32; bool useMode = variant == "candidate";
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("explicitMode", useMode);
        writer.WriteString("costScope", runtime == "NativeAOT" ? "ModeDense" : "ModeAll"); writer.WriteStartArray("windows");
        foreach (string name in runtime == "NativeAOT" ? ["dense64"] : new[] { "dense64", "dense64-moving" })
        {
            using var scheduler = new JobScheduler(4); var world = Fixture(name); if (useMode) world = Mode(world); byte[] initial = world.Save();
            for (int tick = 0; tick < warm; tick++) world.StepJobs(scheduler);
            byte[] start = world.Save(); var samples = new Sample[count]; long allocation = GC.GetTotalAllocatedBytes(true);
            int[] gc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)]; long window = Stopwatch.GetTimestamp();
            for (int tick = 0; tick < count; tick++)
            {
                long bytes = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                _ = world.StepJobs(scheduler); double wall = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                samples[tick] = new(wall, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
            }
            double elapsed = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - allocation;
            int[] collections = [GC.CollectionCount(0) - gc[0], GC.CollectionCount(1) - gc[1], GC.CollectionCount(2) - gc[2]];
            byte[] final = world.Save(); var serial = RigidDynamicsWorld.Load(start); var replay = RigidDynamicsWorld.Load(start);
            using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); int minIterations = int.MaxValue, maxIterations = 0; bool allMode = useMode;
            for (int tick = 0; tick < count; tick++)
            {
                var expected = serial.Step(); var actual = replay.StepJobs(scheduler); byte[] bytes = Program.Events(expected);
                Program.Require(bytes.AsSpan().SequenceEqual(Program.Events(actual)), "box16-cost-same-mode-untimed-exact-events"); events.AppendData(bytes);
                if (useMode) { allMode &= Enabled(replay); int iterations = Iterations(replay); minIterations = Math.Min(minIterations, iterations); maxIterations = Math.Max(maxIterations, iterations); }
            }
            Program.Require(final.AsSpan().SequenceEqual(serial.Save()) && final.AsSpan().SequenceEqual(replay.Save()), "box16-cost-same-mode-complete-replay");
            Program.Require(!useMode || allMode && minIterations >= 4 && maxIterations <= 64, "box16-cost-mode-adopted-untimed");
            var ordered = samples.Select(sample => sample.Wall).Order().ToArray(); writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteNumber("workers", 4);
            writer.WriteBoolean("explicitMode", useMode); writer.WriteString("initialSaveSha256", Program.Hash(initial)); writer.WriteString("startSaveSha256", Program.Hash(start));
            writer.WriteString("finalSaveSha256", Program.Hash(final)); writer.WriteString("untimedEventTraceSha256", Convert.ToHexStringLower(events.GetHashAndReset()));
            writer.WriteNumber("windowMilliseconds", elapsed); writer.WriteNumber("meanMilliseconds", samples.Average(sample => sample.Wall));
            writer.WriteNumber("medianMilliseconds", ordered[(count - 1) / 2]); writer.WriteNumber("p95Milliseconds", ordered[(int)Math.Ceiling(.95 * count) - 1]);
            writer.WriteNumber("maxMilliseconds", ordered[^1]); writer.WriteNumber("exceed15_625", ordered.Count(value => value > 15.625));
            writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / count);
            writer.WriteStartArray("collections"); foreach (int value in collections) writer.WriteNumberValue(value); writer.WriteEndArray();
            writer.WriteStartArray("ticks"); foreach (var row in samples) { writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", row.Wall); writer.WriteNumber("allocatedBytes", row.Allocated); writer.WriteNumber("gen0", row.Gen0); writer.WriteNumber("gen1", row.Gen1); writer.WriteNumber("gen2", row.Gen2); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteBoolean("allUntimedReplayModeEnabled", allMode); writer.WriteNumber("untimedMinPositionIterations", useMode ? minIterations : 0); writer.WriteNumber("untimedMaxPositionIterations", maxIterations); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "Stage15 explicit-mode cost only after fixed Core quality passes: Core dense/moving Jobs4, Native dense Jobs4, one warm32/measured32 pair. Baseline default and candidate mode Save/events intentionally differ. Each measured final full Save matches untimed serial and same-route replay in the same mode; complete events match, common cells compare across runtimes within a variant. No getter/Save/JSON/hash/reflection/metric/counter inside measurement, only clocks and all-thread GC bookkeeping. No repeated timing, old143/Numeric/Session/GPU/Console/SDK, overall64Hz or general accuracy certification.");
    }
}
#endif
