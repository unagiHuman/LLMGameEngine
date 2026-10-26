using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

// Same public-API source for the Stage9 baseline and later candidates. Clock
// observations are outside simulation authority; no private cache is inspected.
internal static class LargeMutableActiveCostChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int WarmTicks = 2, MeasuredTicks = 8;
    private static double Milliseconds(long elapsed) => elapsed * 1000.0 / Stopwatch.Frequency;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Require(bool value, string name)
    { if (!value) throw new InvalidOperationException("large-active-cost: " + name); }

    internal static int Run(string[] args)
    {
        string? output = null, mode = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--large-active-cost": break;
                case "--case" when i + 1 < args.Length: mode = args[++i]; break;
                case "--output" when i + 1 < args.Length: output = args[++i]; break;
                default: throw new ArgumentException("Unknown or incomplete large-active-cost option: " + args[i]);
            }
        }
        if (output is null || !Path.IsPathFullyQualified(output) || Path.Exists(output))
            throw new ArgumentException("Use --output with an absolute new directory.");
        switch (mode)
        {
            case "phase": Diagnose(output); break;
            case "verify": Verify(output); break;
            case "cost": Cost(output); break;
            case "dense-cost": DenseCost(output); break;
            default: throw new ArgumentException("Use --case phase|verify|cost|dense-cost.");
        }
        return 0;
    }

    private static RigidDynamicsWorld Sparse()
    {
        var bodies = Enumerable.Range(1, 4000).Select(i => new ContactBody(new(
            new((uint)i, RigidShape.Sphere, S, new(S / 8, 0, 0)),
            new((i - 1) % 64 * 2 * S, 4 * S, (i - 1) / 64 * 2 * S),
            default, PhysicsQuaternion.Identity, default)));
        return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: S / 2),
            sleep: new(QuietTicks: 2), scaleProfile: RigidWorldScaleProfile.Test4096);
    }

    private static byte[] SparseSleepingSeed()
    {
        var world = Sparse(); world.Step(); world.Step();
        Require(world.Tick == 2 && world.SleepStates.Length == 4000 && world.SleepStates.All(s => s.IsSleeping),
            "public-two-normal-steps-naturally-sleep4000");
        return Canonical(world, "sparse-sleeping");
    }

    private static byte[] SparseActiveSeed(byte[] sleeping, int active)
    {
        var world = RigidDynamicsWorld.Load(sleeping);
        var kicks = Enumerable.Range(1, active).Select(i => new BodyImpulse((uint)i, new(S / 8, 0, 0), default)).ToArray();
        world.Step(impulses: kicks);
        Require(world.SleepStates.Count(s => !s.IsSleeping) == active && world.Contacts.Length == 0,
            "single-public-impulse-wakes-exactly" + active + "-contact-free-bodies");
        return Canonical(world, "sparse-active" + active);
    }

    private static byte[] DenseSeed()
    {
        // Same connected8x8 Geometry Box recipe as Stage8 Dense(false).
        long spacing = S / 4 - RigidContactWorld.SlopRaw / 2;
        var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        var bodies = Enumerable.Range(0, 64).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1, S,
            geometry, new(i % 8 * spacing, S / 8, i / 8 * spacing)));
        var world = new RigidDynamicsWorld(bodies, [new(Floor, PhysicsVector3.UnitY, 0)],
            new(new(0, -S, 0), FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
        Require(world.Contacts.Length == 1096 && world.Islands.Length == 1 && world.Islands[0].BodyIds.Length == 64,
            "dense64-geometry-boxes-one-connected-island1096-initial-contacts");
        return Canonical(world, "dense64-connected");
    }

    private static byte[] Canonical(RigidDynamicsWorld world, string name)
    {
        byte[] bytes = world.Save();
        Require(bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()), name + "-full-load-reencode");
        return bytes;
    }

    private readonly record struct Sample(long Tick, double WallMilliseconds, long AllThreadAllocatedBytes,
        int Gen0, int Gen1, int Gen2, RigidStepTiming Phases);
    private sealed record Window(string Scene, int BodyCount, int ExpectedActive, long StartTick, long EndTick,
        int StartContacts, int EndContacts, int StartActive, int EndActive, double WallMilliseconds,
        long AllThreadAllocatedBytes, int Gen0, int Gen1, int Gen2, Sample[] Samples,
        int SnapshotBytes, string InitialHash, string FinalHash, string EventsHash, int EventCount);

    private static int Active(RigidDynamicsWorld world, int bodyCount)
        => world.SleepConfiguration is null ? bodyCount : world.SleepStates.Count(s => !s.IsSleeping);

    private static Window Measure(string name, byte[] seed, int bodyCount, int active)
    {
        var world = RigidDynamicsWorld.Load(seed);
        for (int i = 0; i < WarmTicks; i++) world.Step();
        long startTick = world.Tick; int startContacts = world.Contacts.Length, startActive = Active(world, bodyCount);
        Require(startActive == active, name + "-warm-active-count");
        var samples = new Sample[MeasuredTicks]; var observed = new DynamicsStepResult[MeasuredTicks];
        world.EnableStepTiming();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long allocated = GC.GetTotalAllocatedBytes(true), started = Stopwatch.GetTimestamp();
        for (int i = 0; i < MeasuredTicks; i++)
        {
            long bytes = GC.GetTotalAllocatedBytes(true);
            int c0 = GC.CollectionCount(0), c1 = GC.CollectionCount(1), c2 = GC.CollectionCount(2);
            long stepStarted = Stopwatch.GetTimestamp();
            observed[i] = world.Step();
            double elapsed = Milliseconds(Stopwatch.GetTimestamp() - stepStarted);
            samples[i] = new(world.Tick, elapsed, GC.GetTotalAllocatedBytes(true) - bytes,
                GC.CollectionCount(0) - c0, GC.CollectionCount(1) - c1, GC.CollectionCount(2) - c2, world.LastStepTiming);
        }
        double wall = Milliseconds(Stopwatch.GetTimestamp() - started);
        long totalBytes = GC.GetTotalAllocatedBytes(true) - allocated;
        int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
        world.EnableStepTiming(false);

        // Inspection, complete writer/hash and numerical replay begin only after
        // the measurement window. Replay never has timing enabled.
        int endContacts = world.Contacts.Length, endActive = Active(world, bodyCount);
        Require(world.Tick == startTick + MeasuredTicks && endActive == active, name + "-window-ticks-active-count");
        byte[] final = Canonical(world, name + "-final");
        var replay = RigidDynamicsWorld.Load(seed);
        for (int i = 0; i < WarmTicks; i++) replay.Step();
        using var eventBytes = new MemoryStream(); using var eventWriter = new BinaryWriter(eventBytes, Encoding.UTF8, true);
        int eventCount = 0;
        for (int i = 0; i < MeasuredTicks; i++)
        {
            var expected = replay.Step(); byte[] actualEvents = Events(observed[i]);
            Require(actualEvents.AsSpan().SequenceEqual(Events(expected)), name + "-untimed-replay-events-tick" + (i + 1));
            eventWriter.Write(actualEvents.Length); eventWriter.Write(actualEvents); eventCount += observed[i].Events.Length;
        }
        Require(final.AsSpan().SequenceEqual(replay.Save()), name + "-timing-on-off-final-full-save");
        eventWriter.Flush();
        return new(name, bodyCount, active, startTick, world.Tick, startContacts, endContacts, startActive, endActive,
            wall, totalBytes, d0, d1, d2, samples, final.Length, Hash(seed), Hash(final), Hash(eventBytes.ToArray()), eventCount);
    }

    internal static void Diagnose(string output)
    {
        Directory.CreateDirectory(output);
        byte[] sleeping = SparseSleepingSeed();
        var windows = new[]
        {
            Measure("sparse-sphere4000-active128", SparseActiveSeed(sleeping, 128), 4000, 128),
            Measure("sparse-sphere4000-active256", SparseActiveSeed(sleeping, 256), 4000, 256),
            Measure("geometry-box64-connected1096", DenseSeed(), 64, 64)
        };
        using var file = File.Create(Path.Combine(output, "report.json"));
        using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("case", "phase");
        writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("logicalProcessors", Environment.ProcessorCount);
        writer.WriteString("layer", "raw-world-serial"); writer.WriteNumber("warmTicks", WarmTicks); writer.WriteNumber("measuredTicks", MeasuredTicks);
        WriteEnvironment(writer);
        writer.WriteStartArray("windows"); foreach (var window in windows) WriteWindow(writer, window); writer.WriteEndArray();
        writer.WriteString("scope", "Stage9 first diagnosis, three raw serial public-API cells, warm2/measured8. Partial4000 uses the Stage5 sparse Sphere/Plane/QuietTicks2 recipe but establishes sleep using two normal successful Steps rather than private authoring, then one fixed S/8 impulse wakes128/256 independent contact-free bodies. Dense64 uses the Stage8 connected8x8 Geometry Box/Plane recipe, initially1096 contacts. Public EnableStepTiming is on only for measured Steps. Phases and clock values are derived observations outside authority; instrumentation cost is included. No Save, hash, contact/Sleep getter, Reflection, inspector or JSON occurs in the measured loop. Step-returned event arrays are retained for untimed event replay after the window; timing-off independent Load replay verifies all events and final complete Save, with full Load/reencode. All-thread allocation/GC include this process only; per-Step readings and array assignments add diagnostic overhead, window wall includes observation bookkeeping. Preparation/velocity/drift/position/validation are boundary aggregates; position joint/geometry/correction are subsets, narrow-function aggregates overlap phases and are not added to totals, narrow timing is coordinator-thread only. No Session phase, worker comparison, long tail, GPU, old suite or64Hz certification.");
        writer.WriteEndObject();
    }

    private static void WriteEnvironment(Utf8JsonWriter writer, bool stepTimingEnabled = true)
    {
        writer.WriteStartObject("environment");
        foreach (string name in new[] { "DOTNET_TieredCompilation", "COMPlus_TieredCompilation", "DOTNET_TieredPGO", "ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION" })
        { string? value = Environment.GetEnvironmentVariable(name); if (value is null) writer.WriteNull(name); else writer.WriteString(name, value); }
        writer.WriteString("gc", "natural; no forced collection"); writer.WriteBoolean("stepTimingEnabled", stepTimingEnabled); writer.WriteEndObject();
    }

    private static void WriteWindow(Utf8JsonWriter writer, Window window)
    {
        writer.WriteStartObject(); writer.WriteString("scene", window.Scene); writer.WriteNumber("bodyCount", window.BodyCount);
        writer.WriteNumber("expectedActiveBodies", window.ExpectedActive); writer.WriteNumber("startActiveBodies", window.StartActive); writer.WriteNumber("endActiveBodies", window.EndActive);
        writer.WriteNumber("startTick", window.StartTick); writer.WriteNumber("endTick", window.EndTick); writer.WriteNumber("startContacts", window.StartContacts); writer.WriteNumber("endContacts", window.EndContacts);
        writer.WriteNumber("windowWallMilliseconds", window.WallMilliseconds); writer.WriteNumber("windowAllThreadAllocatedBytes", window.AllThreadAllocatedBytes);
        writer.WriteNumber("gen0", window.Gen0); writer.WriteNumber("gen1", window.Gen1); writer.WriteNumber("gen2", window.Gen2);
        writer.WriteNumber("stepMeanMilliseconds", window.Samples.Average(s => s.WallMilliseconds)); writer.WriteNumber("stepMaximumMilliseconds", window.Samples.Max(s => s.WallMilliseconds));
        writer.WriteNumber("stepMeanAllThreadAllocatedBytes", window.Samples.Average(s => s.AllThreadAllocatedBytes));
        writer.WriteNumber("snapshotBytes", window.SnapshotBytes); writer.WriteString("initialSha256", window.InitialHash); writer.WriteString("finalSha256", window.FinalHash);
        writer.WriteString("eventsSha256", window.EventsHash); writer.WriteNumber("impulseEventCount", window.EventCount); writer.WriteBoolean("untimedReplayFullSaveEventsEqual", true);
        writer.WriteStartArray("samples");
        foreach (var sample in window.Samples)
        {
            writer.WriteStartObject(); writer.WriteNumber("tick", sample.Tick); writer.WriteNumber("wallMilliseconds", sample.WallMilliseconds);
            writer.WriteNumber("allThreadAllocatedBytes", sample.AllThreadAllocatedBytes); writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2);
            WritePhases(writer, sample.Phases); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }

    private static void WritePhases(Utf8JsonWriter writer, RigidStepTiming phases)
    {
        writer.WriteStartObject("phasesMilliseconds");
        writer.WriteNumber("preparation", phases.PreparationMilliseconds); writer.WriteNumber("velocity", phases.VelocityMilliseconds);
        writer.WriteNumber("drift", phases.DriftMilliseconds); writer.WriteNumber("position", phases.PositionMilliseconds);
        writer.WriteNumber("validation", phases.ValidationMilliseconds); writer.WriteNumber("total", phases.TotalMilliseconds);
        writer.WriteNumber("positionJoint", phases.PositionJointMilliseconds); writer.WriteNumber("positionGeometry", phases.PositionGeometryMilliseconds); writer.WriteNumber("positionCorrection", phases.PositionCorrectionMilliseconds);
        writer.WriteNumber("capsuleBox", phases.CapsuleBoxMilliseconds); writer.WriteNumber("capsuleCapsule", phases.CapsuleCapsuleMilliseconds); writer.WriteNumber("capsuleSphere", phases.CapsuleSphereMilliseconds);
        writer.WriteNumber("plane", phases.PlaneMilliseconds); writer.WriteNumber("shapeBounds", phases.ShapeBoundsMilliseconds); writer.WriteEndObject();
    }

    private static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        void Vector(PhysicsVector3 vector) { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount); writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length);
        foreach (var impulse in result.Events)
        {
            writer.Write(impulse.Substep); var contact = impulse.Contact;
            writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.ChildA); writer.Write(contact.ChildB); writer.Write(contact.FeatureId);
            Vector(contact.Point); Vector(contact.Normal); writer.Write(contact.PenetrationRaw); writer.Write(impulse.NormalImpulseRaw); Vector(impulse.TangentImpulse);
            writer.Write(impulse.Continuous); writer.Write(impulse.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var trigger in result.TriggerEvents)
        { writer.Write(trigger.Tick); writer.Write(trigger.Pair.ColliderA); writer.Write(trigger.Pair.ColliderB); writer.Write((uint)trigger.Kind); }
        writer.Flush(); return stream.ToArray();
    }

    private const ulong Seed = 0x9ac731;
    private static readonly ComponentId CounterId = ComponentId.Parse("8c920000-0000-4000-8000-000000000001");
    private static readonly FieldId NumberId = FieldId.Parse("8c930000-0000-4000-8000-000000000001");
    private static EntityId Entity(uint id) => EntityId.Parse($"8c910000-0000-4000-8000-{id:x12}");
    private static ContactBody SmallBody(uint id, long x) => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)),
        new(x, 4 * S, 0), default, PhysicsQuaternion.Identity, default));
    private static RigidDynamicsWorld Small(long? secondX = null, bool trigger = false, bool joint = false, bool kinematic = false)
    {
        var bodies = Enumerable.Range(1, 8).Select(i => SmallBody((uint)i, i == 2 && secondX is { } x ? x : (i - 1) * 2 * S)).ToList();
        if (trigger) bodies.Add(new(new(new(90, RigidShape.Sphere, S, new(S / 4, 0, 0)), new(0, 4 * S, 0), default, PhysicsQuaternion.Identity, default), true));
        if (kinematic) bodies.Add(RigidShapeMassProperties.CreateBody(100, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(20 * S, 4 * S, 0), isStatic: true));
        JointDefinition[] joints = joint ? [new(1, JointKind.BallSocket, 1, 2, new(S, 0, 0), new(-S, 0, 0), default, default, default, default)] : [];
        return new(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(default), joints: joints, sleep: new(QuietTicks: 2),
            collision: trigger ? new RigidCollisionConfiguration([new(90, 1, uint.MaxValue, true)], scaleProfile: RigidWorldScaleProfile.Test1024) : null,
            kinematicBodies: kinematic ? [100u] : null, scaleProfile: RigidWorldScaleProfile.Test1024);
    }
    private static bool Same(RigidDynamicsWorld actual, RigidDynamicsWorld reference, DynamicsStepResult a, DynamicsStepResult b)
        => actual.Save().AsSpan().SequenceEqual(reference.Save()) && Events(a).AsSpan().SequenceEqual(Events(b));
    private static string Failure(Action action)
    {
        try { action(); return ""; }
        catch (EcsException e) { return e.Code; }
        catch (RigidBodyException e) { return e.Code; }
        catch (InvalidOperationException e) { return e.Message; }
    }
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static MutableRigidSession Session(RigidDynamicsWorld world, bool systems = false) => new(world,
        world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(Floor), Floor)),
        extraSchemas: systems ? [new(CounterId, "active-cost-counter", 1, [new(NumberId, "number", EcsValueKind.Int64, EcsValue.FromInt64(0))])] : null,
        seed: Seed, systems: systems ? [new("rng", usesRandom: true), new("drain")] : null);

    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output); var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void State(string name, RigidDynamicsWorld world, DynamicsStepResult? result = null)
        { hashes.Add(name + "-save", Hash(world.Save())); if (result is { } value) hashes.Add(name + "-events", Hash(Events(value))); }
        var source = Small(); byte[] initial = Canonical(source, "small-awake");
        hashes.Add("initial-awake", Hash(initial));
        Check(source.SleepStates.All(s => !s.IsSleeping && s.QuietTicks == 0) && source.Islands.Length == 8, "initial-awake-eight-independent-islands-canonical");
        source.Step(); Check(source.SleepStates.All(s => !s.IsSleeping && s.QuietTicks == 1), "first-normal-quiet-tick-awake");
        source.Step(); byte[] sleeping = Canonical(source, "small-sleeping");
        Check(source.SleepStates.All(s => s.IsSleeping && s.QuietTicks == 2), "second-normal-quiet-tick-naturally-sleeps-eight");
        var escaped = source.Islands; escaped[0].BodyIds[0] = 999; escaped[0] = escaped[0] with { Id = 999, BodyIds = [999] };
        Check(sleeping.AsSpan().SequenceEqual(source.Save()) && source.Islands[0].BodyIds.SequenceEqual([1u]), "public-islands-and-bodyids-array-mutation-parent-held");
        var child = source.Fork(); var childReference = RigidDynamicsWorld.Load(sleeping);
        BodyImpulse[] impulse = [new(2, new(S / 8, 0, 0), default)];
        var childResult = child.Step(impulses: impulse); var expectedChild = childReference.Step(impulses: impulse);
        Check(Same(child, childReference, childResult, expectedChild) && sleeping.AsSpan().SequenceEqual(source.Save())
            && child.SleepStates.Count(s => !s.IsSleeping) == 1, "fork-child-impulse-wake-full-save-events-parent-held");
        byte[] childHeld = child.Save(); var parentReference = RigidDynamicsWorld.Load(sleeping);
        BodyWrench[] force = [new(3, new(S, 0, 0), default)];
        var parentResult = source.Step(wrenches: force); var expectedParent = parentReference.Step(wrenches: force);
        Check(Same(source, parentReference, parentResult, expectedParent) && childHeld.AsSpan().SequenceEqual(child.Save())
            && source.SleepStates.Count(s => !s.IsSleeping) == 1, "fork-parent-force-wake-full-save-events-child-held");
        State("child-wake", child, childResult); State("parent-force", source, parentResult);

        void Workers(string name, byte[] seed, int[]? workerCounts = null)
        {
            var serial = RigidDynamicsWorld.Load(seed); var expected = new List<(byte[] State, byte[] Events)>();
            for (int tick = 0; tick < 2; tick++) { var result = serial.Step(); expected.Add((serial.Save(), Events(result))); }
            bool equal = true; int[] counts = workerCounts ?? [1, 2, 4];
            foreach (int count in counts)
            {
                using var jobs = new JobScheduler(count); var subject = RigidDynamicsWorld.Load(seed);
                for (int tick = 0; tick < 2; tick++)
                {
                    var result = subject.StepJobs(jobs); equal &= expected[tick].State.AsSpan().SequenceEqual(subject.Save()) && expected[tick].Events.AsSpan().SequenceEqual(Events(result));
                    if (tick == 0) subject = RigidDynamicsWorld.Load(Canonical(subject, name + "-worker-midpoint"));
                }
            }
            Check(equal, name + "-workers" + string.Join("-", counts) + "-midpoint-full-load-full-save-events"); hashes.Add(name + "-final", Hash(expected[^1].State));
        }
        Workers("sleeping-suffix", sleeping); Workers("active-suffix", childHeld);
        Workers("dense64-coordinator-suffix", DenseSeed(), [2, 4]);

        var merging = Small(S / 4 + S / 1024); merging.Step(); merging.Step(); byte[] beforeMerge = Canonical(merging, "pre-merge");
        Check(merging.Islands.Length == 8 && merging.SleepStates.All(s => s.IsSleeping), "pre-contact-eight-isolated-sleep-islands");
        var mergeReference = RigidDynamicsWorld.Load(beforeMerge); BodyImpulse[] inward = [new(1, new(S / 8, 0, 0), default)];
        var merge = merging.Step(impulses: inward); var expectedMerge = mergeReference.Step(impulses: inward);
        Check(Same(merging, mergeReference, merge, expectedMerge) && merging.Islands.Any(i => i.BodyIds.SequenceEqual([1u, 2u]))
            && merging.SleepStates.Where(s => s.BodyId is 1 or 2).All(s => !s.IsSleeping && s.IslandId == 1), "current-contact-merges-and-wakes-sleeping-neighbor-exact");
        State("merged", merging, merge);
        var separating = Small(S / 4); separating.Step(); separating.Step(); byte[] beforeSplit = Canonical(separating, "pre-split");
        Check(separating.Islands.Any(i => i.BodyIds.SequenceEqual([1u, 2u])) && separating.SleepStates.All(s => s.IsSleeping), "touching-pair-one-sleeping-island");
        var splitReference = RigidDynamicsWorld.Load(beforeSplit); BodyImpulse[] outward = [new(1, new(-S / 8, 0, 0), default), new(2, new(S / 8, 0, 0), default)];
        var split = separating.Step(impulses: outward); var expectedSplit = splitReference.Step(impulses: outward);
        Check(Same(separating, splitReference, split, expectedSplit) && separating.Islands.Length == 8
            && separating.SleepStates.Where(s => s.BodyId is 1 or 2).All(s => !s.IsSleeping && s.IslandId == s.BodyId), "contact-disappearance-splits-islands-and-retains-both-wakes-exact");
        State("split", separating, split);

        var trigger = Small(trigger: true); var enter = trigger.Step(); var stay = trigger.Step();
        Check(enter.TriggerEvents.Any(e => e.Pair == new TriggerPair(1, 90) && e.Kind == TriggerEventKind.Enter)
            && stay.TriggerEvents.Any(e => e.Pair == new TriggerPair(1, 90) && e.Kind == TriggerEventKind.Stay)
            && trigger.SleepStates.Where(s => s.BodyId != 90).All(s => s.IsSleeping), "trigger-enter-stay-with-naturally-sleeping-dynamics");
        byte[] triggerHeld = Canonical(trigger, "trigger-sleep"); var triggerChild = trigger.Fork(); var triggerReference = RigidDynamicsWorld.Load(triggerHeld);
        var idleStay = triggerChild.Step(); var expectedStay = triggerReference.Step();
        Check(Same(triggerChild, triggerReference, idleStay, expectedStay) && idleStay.TriggerEvents.Single().Kind == TriggerEventKind.Stay
            && triggerHeld.AsSpan().SequenceEqual(trigger.Save()), "sleep-trigger-stay-fork-full-load-suffix-parent-held"); State("trigger-suffix", triggerChild, idleStay);

        using var jobs4 = new JobScheduler(4);
        var joint = Small(joint: true); joint.Step(); joint.Step(); byte[] jointSeed = Canonical(joint, "joint-sleep");
        Check(joint.Islands.Any(i => i.BodyIds.SequenceEqual([1u, 2u])) && joint.SleepStates.All(s => s.IsSleeping), "basic-ball-joint-sleep-membership-canonical");
        var jointReference = RigidDynamicsWorld.Load(jointSeed); var jointResult = joint.StepJobs(jobs4, impulses: inward); var expectedJoint = jointReference.Step(impulses: inward);
        Check(Same(joint, jointReference, jointResult, expectedJoint) && joint.LastNoChangePositionIterationCount == 0
            && joint.LastSolverJobStatistics.FallbackReasons.HasFlag(RigidSolverJobFallback.ActivityPosition), "basic-joint-wake-jobs4-old-position-fallback-exact"); State("joint-wake", joint, jointResult);
        var kin = Small(kinematic: true); kin.Step(); kin.Step(); byte[] kinHeld = Canonical(kin, "kin-sleep");
        var kinChild = kin.Fork(); kinChild.SetKinematicTargets([new(100, new(20 * S + S / 16, 4 * S, 0), PhysicsQuaternion.Identity)]);
        byte[] kinPending = Canonical(kinChild, "kin-pending"); var kinReference = RigidDynamicsWorld.Load(kinPending);
        Check(kinPending.AsSpan().SequenceEqual(kinReference.Save()) && kinHeld.AsSpan().SequenceEqual(kin.Save()) && kinChild.PendingKinematicTargets.Length == 1,
            "kinematic-target-pending-full-load-fork-parent-held");
        var kinResult = kinChild.StepJobs(jobs4); var expectedKin = kinReference.Step();
        Check(Same(kinChild, kinReference, kinResult, expectedKin) && kinChild.PendingKinematicTargets.Length == 0
            && kinChild.Bodies.Single(b => b.State.Definition.Id == 100).State.Position == new PhysicsVector3(20 * S + S / 16, 4 * S, 0)
            && kinChild.LastNoChangePositionIterationCount == 0, "kinematic-movement-old-fallback-full-state-events-exact"); State("kin-moved", kinChild, kinResult);

        var session = Session(Small(), systems: true); session.StepChanges(systems: Good()); session.StepChanges(systems: Good());
        session.QueueCreateBody(new(Entity(20), "late-pending", [new(CounterId, [new(NumberId, EcsValue.FromInt64(20))])]), new(SmallBody(20, 20 * S)));
        byte[] pending = session.Save(); var failed = session.Fork(); int drains = 0;
        string error = Failure(() => failed.StepChangesJobs(jobs4, impulses: inward,
            systems: [new("rng", c => { _ = c.NextRandomUInt32(); throw new InvalidOperationException("active-cost-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
        Check(error == "active-cost-late-ecs" && drains == 1 && pending.AsSpan().SequenceEqual(session.Save()) && pending.AsSpan().SequenceEqual(failed.Save())
            && failed.PendingCount == 1 && failed.Tick == 2 && failed.World.RngCursor == 2, "late-ecs-failure-drain-whole-physics-ecs-fifo-rng-both-forks-held");
        var sessionReference = MutableRigidSession.Load(pending); var retry = failed.StepChangesJobs(jobs4, impulses: inward, systems: Good());
        var expectedRetry = sessionReference.StepChanges(impulses: inward, systems: Good());
        Check(failed.Save().AsSpan().SequenceEqual(sessionReference.Save()) && SessionEvents(retry).AsSpan().SequenceEqual(SessionEvents(expectedRetry))
            && pending.AsSpan().SequenceEqual(session.Save()) && failed.PendingCount == 0 && failed.World.RngCursor == 3,
            "late-ecs-retry-full-load-full-save-compact-events-rng-fifo-exact");
        hashes.Add("late-held", Hash(pending)); hashes.Add("late-retry", Hash(failed.Save())); hashes.Add("late-retry-events", Hash(SessionEvents(retry)));
        using var file = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("case", "verify"); writer.WriteNumber("checkCount", checks.Count);
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartObject("semanticHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("lateFailure", error); writer.WriteString("scope", "Twenty-one aggregate public-only checks on8 dynamic Sphere fixtures: ordinary awake/quiet/sleep, force/impulse wake, contact-driven island merge/split, Trigger Enter/Stay, bidirectional Fork and public Islands.BodyIds ownership, workers1/2/4 with midpoint Load, basic Ball joint and kinematic pending/movement fallback, and one late ECS worker failure/drain with complete Physics/ECS/FIFO/RNG rollback/retry. One dense64 Geometry Box aggregate compares two serial/worker2/4 Steps with midpoint full Load, complete Save/events at each Tick. Full snapshots and all events/compact deltas are compared outside performance windows. No private cache/proof inspection, numeric boundary suite, long trace, GPU or old full suite."); writer.WriteEndObject();
    }

    private static byte[] SessionEvents(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        byte[] dynamics = Events(result.Dynamics); writer.Write(dynamics.Length); writer.Write(dynamics);
        void Handle(EcsEntityHandle handle) { writer.Write(handle.Index); writer.Write(handle.Generation); }
        void Component(EcsComponent component)
        {
            writer.Write(component.ComponentId.ToString()); var fields = component.Fields; writer.Write(fields.Length);
            foreach (var field in fields) { writer.Write(field.FieldId.ToString()); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw); writer.Write(field.Value.Text ?? ""); writer.Write(field.Value.Reference is not null); if (field.Value.Reference is { } target) writer.Write(target.ToString()); }
        }
        writer.Write(result.TopologyEvents.Length);
        foreach (var item in result.TopologyEvents) { writer.Write(item.Physics.Tick); writer.Write(item.Physics.Pair.ColliderA); writer.Write(item.Physics.Pair.ColliderB); writer.Write((uint)item.Physics.Kind); writer.Write(item.EntityA.ToString()); Handle(item.HandleA); writer.Write(item.EntityB.ToString()); Handle(item.HandleB); }
        writer.Write(result.Ecs.Tick); writer.Write(result.Ecs.CreatedEntities.Length);
        foreach (var entity in result.Ecs.CreatedEntities) { writer.Write(entity.Id.ToString()); writer.Write(entity.Name); Handle(entity.Handle); writer.Write(entity.Components.Length); foreach (var component in entity.Components) Component(component); }
        writer.Write(result.Ecs.DestroyedEntities.Length); foreach (var entity in result.Ecs.DestroyedEntities) { writer.Write(entity.EntityId.ToString()); Handle(entity.Handle); }
        writer.Write(result.Ecs.ComponentChanges.Length); foreach (var change in result.Ecs.ComponentChanges) { writer.Write(change.EntityId.ToString()); Handle(change.Handle); writer.Write(change.ComponentId.ToString()); writer.Write(change.Component is not null); if (change.Component is { } component) Component(component); }
        writer.Flush(); return stream.ToArray();
    }

    private const int CostWarmTicks = 32, CostMeasuredTicks = 96;
    private readonly record struct CostSample(long Tick, double WallMilliseconds, long AllThreadAllocatedBytes,
        int Gen0, int Gen1, int Gen2, int ComponentChanges);
    private sealed record CostWindow(string Scene, string Layer, int BodyCount, int ExpectedActive, long StartTick,
        long EndTick, int StartActive, int EndActive, int StartContacts, int EndContacts, double WallMilliseconds,
        long AllThreadAllocatedBytes, int Gen0, int Gen1, int Gen2, CostSample[] Samples, int SnapshotBytes,
        string InitialHash, string FinalHash, string EventsHash);

    private static byte[] SessionSleepingSeed()
    {
        var session = Session(Sparse()); session.StepChanges(); session.StepChanges();
        Require(session.Tick == 2 && session.SleepStates.All(s => s.IsSleeping), "cost-session-public-natural-sleep4000");
        byte[] bytes = session.Save();
        Require(bytes.AsSpan().SequenceEqual(MutableRigidSession.Load(bytes).Save()), "cost-session-natural-sleep-full-codec");
        return bytes;
    }
    private static byte[] SessionActiveSeed(byte[] sleeping, int active)
    {
        var session = MutableRigidSession.Load(sleeping);
        var kicks = Enumerable.Range(1, active).Select(i => new BodyImpulse((uint)i, new(S / 8, 0, 0), default)).ToArray();
        session.StepChanges(impulses: kicks);
        Require(session.SleepStates.Count(s => !s.IsSleeping) == active && session.Physics.Contacts.Length == 0,
            "cost-session-single-impulse-active" + active);
        byte[] bytes = session.Save();
        Require(bytes.AsSpan().SequenceEqual(MutableRigidSession.Load(bytes).Save()), "cost-session-active-seed-full-codec");
        return bytes;
    }
    private static CostWindow MeasureCost(string name, byte[] seed, int bodyCount, int active, bool paired)
    {
        var world = paired ? null : RigidDynamicsWorld.Load(seed);
        var session = paired ? MutableRigidSession.Load(seed) : null;
        // Full Load resets diagnostic clocks. This performance path never enables timing.
        for (int i = 0; i < CostWarmTicks; i++)
        { if (session is null) world!.Step(); else session.StepChanges(); }
        long startTick = session?.Tick ?? world!.Tick;
        int startActive = session is null ? Active(world!, bodyCount) : session.SleepStates.Count(s => !s.IsSleeping);
        int startContacts = session is null ? world!.Contacts.Length : session.Physics.Contacts.Length;
        Require(startActive == active, name + "-cost-warm-active-count");
        var samples = new CostSample[CostMeasuredTicks];
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long allocated = GC.GetTotalAllocatedBytes(true), started = Stopwatch.GetTimestamp();
        for (int i = 0; i < CostMeasuredTicks; i++)
        {
            long bytes = GC.GetTotalAllocatedBytes(true); int c0 = GC.CollectionCount(0), c1 = GC.CollectionCount(1), c2 = GC.CollectionCount(2);
            long stepStarted = Stopwatch.GetTimestamp();
            int componentChanges = 0;
            if (session is null) _ = world!.Step(); else componentChanges = session.StepChanges().Ecs.ComponentChanges.Length;
            double elapsed = Milliseconds(Stopwatch.GetTimestamp() - stepStarted);
            samples[i] = new(session?.Tick ?? world!.Tick, elapsed, GC.GetTotalAllocatedBytes(true) - bytes,
                GC.CollectionCount(0) - c0, GC.CollectionCount(1) - c1, GC.CollectionCount(2) - c2,
                componentChanges);
        }
        double wall = Milliseconds(Stopwatch.GetTimestamp() - started); long totalBytes = GC.GetTotalAllocatedBytes(true) - allocated;
        int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;

        long endTick = session?.Tick ?? world!.Tick;
        int endActive = session is null ? Active(world!, bodyCount) : session.SleepStates.Count(s => !s.IsSleeping);
        int endContacts = session is null ? world!.Contacts.Length : session.Physics.Contacts.Length;
        Require(endTick == startTick + CostMeasuredTicks && endActive == active, name + "-cost-window-ticks-active-count");
        byte[] final = session is null ? world!.Save() : session.Save();
        byte[] canonical = session is null ? RigidDynamicsWorld.Load(final).Save() : MutableRigidSession.Load(final).Save();
        Require(final.AsSpan().SequenceEqual(canonical), name + "-cost-final-full-codec");
        var replayWorld = paired ? null : RigidDynamicsWorld.Load(seed);
        var replaySession = paired ? MutableRigidSession.Load(seed) : null;
        for (int i = 0; i < CostWarmTicks; i++) { if (replaySession is null) replayWorld!.Step(); else replaySession.StepChanges(); }
        using var eventHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> eventLength = stackalloc byte[4];
        for (int i = 0; i < CostMeasuredTicks; i++)
        {
            byte[] events = replaySession is null ? Events(replayWorld!.Step()) : SessionEvents(replaySession.StepChanges());
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(eventLength, events.Length);
            eventHash.AppendData(eventLength); eventHash.AppendData(events);
        }
        byte[] replayFinal = replaySession is null ? replayWorld!.Save() : replaySession.Save();
        Require(final.AsSpan().SequenceEqual(replayFinal), name + "-cost-replay-full-save");
        return new(name, paired ? "mutable-session-stepchanges-serial" : "raw-world-serial", bodyCount, active,
            startTick, endTick, startActive, endActive, startContacts, endContacts, wall, totalBytes, d0, d1, d2,
            samples, final.Length, Hash(seed), Hash(final), Convert.ToHexStringLower(eventHash.GetHashAndReset()));
    }

    internal static void Cost(string output)
    {
        Directory.CreateDirectory(output); byte[] rawSleeping = SparseSleepingSeed(), sessionSleeping = SessionSleepingSeed();
        var windows = new[]
        {
            MeasureCost("sparse-sphere4000-active128-raw", SparseActiveSeed(rawSleeping, 128), 4000, 128, false),
            MeasureCost("sparse-sphere4000-active128-session", SessionActiveSeed(sessionSleeping, 128), 4000, 128, true),
            MeasureCost("sparse-sphere4000-active256-raw", SparseActiveSeed(rawSleeping, 256), 4000, 256, false),
            MeasureCost("sparse-sphere4000-active256-session", SessionActiveSeed(sessionSleeping, 256), 4000, 256, true),
            MeasureCost("geometry-box64-connected1096-raw", DenseSeed(), 64, 64, false)
        };
        WriteCostReport(output, "cost", windows, CostScope);
    }

    internal static void DenseCost(string output)
    {
        Directory.CreateDirectory(output);
        CostWindow[] windows = [MeasureCost("geometry-box64-connected1096-raw", DenseSeed(), 64, 64, false)];
        WriteCostReport(output, "dense-cost", windows,
            "One timing-OFF raw serial connected64 Geometry Box/Plane window, initially1096 contacts, warm32/measured96 once per product. Same DenseSeed/MeasureCost and report schema as the five-window cost case. Constructors, Save/Load, getters, replay, event hashing and JSON are outside the window. Performance Step-returned results are discarded; no96-Tick event arrays are retained to change the dense Stage8 window's heap conditions. A separate untimed complete replay makes the full impulse/Trigger event trace hash for product comparison; its final full Save equals the performance owner and the full codec roundtrip is exact. All-thread allocations/GC are this process only; preallocated diagnostic bookkeeping and GC queries add overhead. This world has one connected solver island. EnableStepTiming phase diagnosis is separate and is not mixed into this performance comparison. No sparse/Session windows, forced GC, long tail, jobs scalability, GPU, host cost or64Hz certification.");
    }

    private const string CostScope = "Five separate timing-OFF serial windows, warm32/measured96 once per product:4000 sparse Sphere active128/256 in raw World and Mutable Session StepChanges, plus connected64 Geometry Box/Plane initially1096 contacts. Natural public Sleep preparation/one-time wake, constructors, Save/Load, getters, replay, event hashing and JSON are outside windows. Performance Step-returned results are discarded; no96-Tick event arrays are retained to change the dense Stage8 window's heap conditions. A separate untimed complete replay makes raw all-event and Session topology/ECS compact-delta trace hashes for product comparison; its final full Save equals the performance owner, and the full codec roundtrip is exact. All-thread allocations/GC are this process only; preallocated diagnostic bookkeeping and GC queries add overhead. Partial worlds are contact-free, dense World has one connected solver island, and Session costs include Physics plus ECS mirror/validation/delta. The phase case with EnableStepTiming is a distinct instrumented diagnosis and is not mixed into this performance comparison. No forced GC, long tail, jobs scalability, GPU, host cost or64Hz certification.";

    private static void WriteCostReport(string output, string mode, CostWindow[] windows, string scope)
    {
        using var file = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("case", mode); writer.WriteNumber("processId", Environment.ProcessId);
        writer.WriteNumber("warmTicks", CostWarmTicks); writer.WriteNumber("measuredTicks", CostMeasuredTicks); WriteEnvironment(writer, stepTimingEnabled: false);
        writer.WriteBoolean("performanceStepTimingEnabled", false);
        writer.WriteStartObject("semanticHashes"); foreach (var window in windows) { writer.WriteString(window.Scene + "-initial", window.InitialHash); writer.WriteString(window.Scene + "-final", window.FinalHash); writer.WriteString(window.Scene + "-events", window.EventsHash); } writer.WriteEndObject();
        writer.WriteStartArray("windows");
        foreach (var window in windows)
        {
            writer.WriteStartObject(); writer.WriteString("scene", window.Scene); writer.WriteString("layer", window.Layer); writer.WriteNumber("bodyCount", window.BodyCount);
            writer.WriteNumber("expectedActiveBodies", window.ExpectedActive); writer.WriteNumber("startActiveBodies", window.StartActive); writer.WriteNumber("endActiveBodies", window.EndActive);
            writer.WriteNumber("startTick", window.StartTick); writer.WriteNumber("endTick", window.EndTick); writer.WriteNumber("startContacts", window.StartContacts); writer.WriteNumber("endContacts", window.EndContacts);
            writer.WriteNumber("windowWallMilliseconds", window.WallMilliseconds); writer.WriteNumber("windowAllThreadAllocatedBytes", window.AllThreadAllocatedBytes);
            writer.WriteNumber("gen0", window.Gen0); writer.WriteNumber("gen1", window.Gen1); writer.WriteNumber("gen2", window.Gen2);
            writer.WriteNumber("stepMeanMilliseconds", window.Samples.Average(s => s.WallMilliseconds)); writer.WriteNumber("stepMedianMilliseconds", Median(window.Samples.Select(s => s.WallMilliseconds).ToArray()));
            writer.WriteNumber("stepMaximumMilliseconds", window.Samples.Max(s => s.WallMilliseconds)); writer.WriteNumber("stepMeanAllThreadAllocatedBytes", window.Samples.Average(s => s.AllThreadAllocatedBytes));
            writer.WriteNumber("snapshotBytes", window.SnapshotBytes); writer.WriteBoolean("fullCodecAndReplayFinalSaveEqual", true); writer.WriteString("eventTraceSource", "separate untimed replay; compared across products");
            writer.WriteStartArray("samples"); foreach (var sample in window.Samples)
            { writer.WriteStartObject(); writer.WriteNumber("tick", sample.Tick); writer.WriteNumber("wallMilliseconds", sample.WallMilliseconds); writer.WriteNumber("allThreadAllocatedBytes", sample.AllThreadAllocatedBytes); writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteNumber("componentChanges", sample.ComponentChanges); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", scope); writer.WriteEndObject();
    }

    private static double Median(double[] values)
    { Array.Sort(values); int middle = values.Length / 2; return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle]; }
}
