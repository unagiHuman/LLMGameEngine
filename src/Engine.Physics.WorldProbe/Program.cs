using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.WorldProbe;

internal static class Program
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private static readonly string[] FixtureNames = ["dense64", "coupled6"];
    private static bool Legacy => Environment.GetEnvironmentVariable("ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION") == "1";

    private static int Main(string[] args)
    {
        string? output = null;
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length || !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("paired unique flags required");
            }
            if (options.Count != 4 || !options.TryGetValue("--case", out string? mode)
                || !options.TryGetValue("--runtime", out string? runtime) || runtime is not "CoreCLR" and not "NativeAOT"
                || !options.TryGetValue("--variant", out string? variant) || variant is not "baseline" and not "candidate"
                || !options.TryGetValue("--output", out output) || !Path.IsPathFullyQualified(output) || Directory.Exists(output))
                throw new ArgumentException("--case capabilities|verify|cost|phase --runtime CoreCLR|NativeAOT --variant baseline|candidate --output new-absolute-directory");
            Directory.CreateDirectory(output);
            using var file = File.Create(Path.Combine(output, "report.json"));
            using var writer = new Utf8JsonWriter(file, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteNumber("schema", 1); writer.WriteString("status", "passed");
            writer.WriteString("case", mode); writer.WriteString("runtime", runtime); writer.WriteString("variant", variant);
            writer.WriteBoolean("legacyPreparation", Legacy); EnvironmentReport(writer);
            switch (mode)
            {
                case "capabilities": break;
                case "verify": Verify(writer); break;
                case "cost": Measure(writer, false); break;
                case "phase": Measure(writer, true); break;
                default: throw new ArgumentException("unknown case");
            }
            writer.WriteEndObject(); writer.Flush();
            Console.WriteLine($"{mode} {runtime} {variant}: passed"); return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            if (output is not null && Directory.Exists(output))
            {
                using var stream = File.Create(Path.Combine(output, "failure.json")); using var writer = new Utf8JsonWriter(stream);
                writer.WriteStartObject(); writer.WriteString("status", "failed"); writer.WriteString("type", error.GetType().Name);
                writer.WriteString("message", error.Message); writer.WriteEndObject();
            }
            return 1;
        }
    }

    private static void EnvironmentReport(Utf8JsonWriter writer)
    {
        writer.WriteString("framework", RuntimeInformation.FrameworkDescription); writer.WriteString("os", RuntimeInformation.OSDescription);
        writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString()); writer.WriteNumber("processorCount", Environment.ProcessorCount);
        writer.WriteBoolean("dynamicCodeSupported", RuntimeFeature.IsDynamicCodeSupported); writer.WriteBoolean("serverGc", GCSettings.IsServerGC);
        writer.WriteBoolean("vector128HardwareAccelerated", Vector128.IsHardwareAccelerated); writer.WriteBoolean("vector256HardwareAccelerated", Vector256.IsHardwareAccelerated);
        writer.WriteBoolean("avx2Supported", Avx2.IsSupported); writer.WriteString("nativeAotTarget", "win-x64 default portable x64 instruction set; no IlcInstructionSet override");
        writer.WriteStartObject("jitEnvironment");
        foreach (string key in new[] { "DOTNET_TieredCompilation", "COMPlus_TieredCompilation", "DOTNET_TieredPGO", "COMPlus_TieredPGO", "DOTNET_TC_QuickJit", "COMPlus_TC_QuickJit" })
            writer.WriteString(key, Environment.GetEnvironmentVariable(key));
        writer.WriteEndObject();
    }

    private static ContactBody Box(uint id, PhysicsVector3 position, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), position, isStatic: isStatic);

    private static RigidDynamicsWorld Fixture(string name)
    {
        if (name == "dense64")
        {
            long spacing = S / 4 - RigidContactWorld.SlopRaw / 2;
            var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            var bodies = Enumerable.Range(0, 64).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1, S, geometry,
                new(i % 8 * spacing, S / 8, i / 8 * spacing))).ToArray();
            var world = new RigidDynamicsWorld(bodies, [new(Floor, PhysicsVector3.UnitY, 0)],
                new(new(0, -S, 0), FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024);
            Require(world.Contacts.Length == 1096, "dense-initial1096"); return world;
        }
        if (name == "coupled6")
        {
            var bodies = Enumerable.Range(0, 6).Select(i => Box((uint)i + 1, new(i * S, S / 8, 0))).ToArray();
            var joints = Enumerable.Range(0, 3).Select(i => new JointDefinition((uint)i + 1, JointKind.BallSocket,
                (uint)(2 * i + 1), (uint)(2 * i + 2), new(S / 2, 0, 0), new(-S / 2, 0, 0), default, default, default, default)).ToArray();
            var world = new RigidDynamicsWorld(bodies, [new(Floor, PhysicsVector3.UnitY, 0)],
                new(new(0, -S, 0), FrictionRaw: S / 2), joints: joints).WithCoupledJointPosition64();
            Require(world.Contacts.Length == 24 && world.Joints.Length == 3, "coupled-initial24-and3"); return world;
        }
        throw new ArgumentException(name);
    }

    private static byte[] Canonical(RigidDynamicsWorld world)
    {
        byte[] bytes = world.Save(); Require(bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()), "full-codec-roundtrip"); return bytes;
    }
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Require(bool valid, string name) { if (!valid) throw new InvalidOperationException(name); }
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs)
        => jobs is null ? world.Step() : world.StepJobs(jobs);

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

    private static void Verify(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Check(bool valid, string name) { Require(valid, name); checks.Add(name); }
        void Trace(string name, RigidDynamicsWorld source, Action<RigidDynamicsWorld>? checkScene = null)
        {
            checkScene?.Invoke(source); byte[] initial = Canonical(source); hashes[name + "/initial"] = Hash(initial);
            var expected = new (byte[] Save, byte[] Events)[2]; var serial = RigidDynamicsWorld.Load(initial);
            for (int tick = 0; tick < 2; tick++)
            {
                var result = serial.Step(); expected[tick] = (Canonical(serial), Events(result));
                hashes[name + "/tick" + (tick + 1) + "/save"] = Hash(expected[tick].Save);
                hashes[name + "/tick" + (tick + 1) + "/events"] = Hash(expected[tick].Events);
            }
            foreach (int workers in new[] { 1, 2, 4 })
            {
                using var scheduler = new JobScheduler(workers); var parallel = RigidDynamicsWorld.Load(initial);
                for (int tick = 0; tick < 2; tick++)
                {
                    var result = parallel.StepJobs(scheduler);
                    Check(expected[tick].Save.AsSpan().SequenceEqual(Canonical(parallel)) && expected[tick].Events.AsSpan().SequenceEqual(Events(result)), name + "-worker" + workers + "-tick" + (tick + 1));
                    if (tick == 0) parallel = RigidDynamicsWorld.Load(parallel.Save());
                }
            }
            var fork = source.Fork(); fork.Step(); Check(initial.AsSpan().SequenceEqual(source.Save()) && expected[0].Save.AsSpan().SequenceEqual(fork.Save()), name + "-fork-owner");
        }
        foreach (string name in FixtureNames) Trace(name, Fixture(name));
        var orientation = new PhysicsQuaternion(S / 4, S / 5, S / 7, S);
        Require(orientation.TryNormalize(out orientation), "hinge-normalize"); orientation = orientation.Canonicalize();
        foreach (bool geometry in new[] { false, true })
        {
            ContactBody Rotated(uint id, long x, PhysicsVector3 momentum) => geometry
                ? RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(x, 4 * S, 0), orientation: orientation, angularMomentum: momentum)
                : new(new(new(id, RigidShape.Box, S, new(S / 8, S / 8, S / 8)), new(x, 4 * S, 0), default, orientation, momentum));
            var inverse = orientation.Conjugate(); var axis = inverse.Rotate(PhysicsVector3.UnitZ); var reference = inverse.Rotate(PhysicsVector3.UnitY);
            var hinge = new JointDefinition(91, JointKind.Hinge, 10, 70, inverse.Rotate(new(S / 4, 0, 0)), inverse.Rotate(new(-S / 4, 0, 0)), axis, axis, reference, reference);
            ContactBody[] hingeBodies = geometry
                ? [Rotated(10, 0, new(S / 256, S / 512, S / 768)), Rotated(70, S / 2, default)]
                : [Rotated(10, 0, new(S / 256, S / 512, S / 768)), Rotated(70, S / 2, default), Box(9000, new(10 * S, 4 * S, 0), true)];
            Trace("rotated-hinge-" + (geometry ? "geometry" : "raw"), new(hingeBodies, joints: [hinge]));
        }
        var material = new RigidDynamicsWorld([Box(10, new(0, S / 8, 0)), Box(70, new(2 * S, S / 8, 0))],
            [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2),
            materials: [new(10, new(S / 2, S / 4)), new(Floor, new(S / 3, S / 5))]);
        Trace("material-plane", material, w => Check(w.Contacts.Any(c => c.BodyB == Floor), "material-plane-proxy-present"));
        var mesh = RigidStaticMesh.Cook([new(1, new(-2 * S, 0, -2 * S), new(2 * S, 0, 2 * S), new(2 * S, 0, -2 * S)),
            new(2, new(-2 * S, 0, -2 * S), new(-2 * S, 0, 2 * S), new(2 * S, 0, 2 * S))]);
        Trace("mesh-proxy", new([Box(10, new(0, S / 8, 0))], settings: new(new(0, -S, 0), FrictionRaw: S / 2), meshes: [new(800, mesh, default)]),
            w => Check(w.Contacts.Any(c => c.BodyB == 800), "mesh-proxy-present"));

        long p = S / 65536;
        var shared = new RigidDynamicsWorld([Box(10, new(-S / 4 + p, 2 * S, 0)), Box(70, new(S / 4 - p, 2 * S, 0)),
            Box(999, new(0, 2 * S, 0), true), Box(1001, new(4 * S, 2 * S, 0), true)], settings: new(default, FrictionRaw: S / 2));
        byte[] sharedInitial = Canonical(shared); var expectedOwner = RigidDynamicsWorld.Load(sharedInitial);
        var expectedFirst = expectedOwner.Step(); byte[] firstSave = Canonical(expectedOwner); byte[] firstEvents = Events(expectedFirst);
        ContactBody moved = expectedOwner.Bodies.Single(b => b.State.Definition.Id == 70);
        var change = new BodyStateChange(70, moved.State, moved.State with { Position = new(4 * S - S / 4 + p, 2 * S, 0) });
        expectedOwner = expectedOwner.WithBodyStateChanges([change]).World; int changedContactCount = expectedOwner.Contacts.Length;
        Check(changedContactCount == RigidDynamicsWorld.Load(firstSave).Contacts.Length && expectedOwner.Contacts.Any(c => c.BodyB == 1001 || c.BodyA == 1001), "same-count-replaced-endpoint");
        byte[] changedSave = Canonical(expectedOwner); var changedResult = expectedOwner.Step(); byte[] finalSave = Canonical(expectedOwner); byte[] finalEvents = Events(changedResult);
        hashes["shared-static/first-save"] = Hash(firstSave); hashes["shared-static/first-events"] = Hash(firstEvents);
        hashes["shared-static/changed"] = Hash(changedSave); hashes["shared-static/final"] = Hash(finalSave); hashes["shared-static/final-events"] = Hash(finalEvents);
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var owner = RigidDynamicsWorld.Load(sharedInitial); var result = owner.StepJobs(scheduler);
            Check(firstSave.AsSpan().SequenceEqual(owner.Save()) && firstEvents.AsSpan().SequenceEqual(Events(result)), "shared-static-worker" + workers);
            Check(owner.LastSolverJobStatistics.VelocityIslandJobs >= 2 && owner.LastSolverJobStatistics.VelocityJobRanges > 0, "shared-static-worker" + workers + "-scheduled-private-layouts");
            owner = RigidDynamicsWorld.Load(owner.Save()).WithBodyStateChanges([change]).World; result = owner.StepJobs(scheduler);
            Check(finalSave.AsSpan().SequenceEqual(Canonical(owner)) && finalEvents.AsSpan().SequenceEqual(Events(result)), "changed-endpoint-worker" + workers);
        }

        var separated = RigidDynamicsWorld.Load(changedSave);
        var contactBody = separated.Bodies.Single(b => b.State.Definition.Id == 10);
        separated = separated.WithBodyStateChanges([new(10, contactBody.State, contactBody.State with { Position = new(-2 * S, 2 * S, 0) })]).World;
        Check(separated.Contacts.Length < changedContactCount, "contact-split-after-replaced-endpoint");
        Trace("contact-split", separated);
        var mergedBody = separated.Bodies.Single(b => b.State.Definition.Id == 10);
        var merged = separated.WithBodyStateChanges([new(10, mergedBody.State, mergedBody.State with { Position = new(-S / 4 + p, 2 * S, 0) })]).World;
        Check(merged.Contacts.Length == changedContactCount, "contact-merge-restores-count"); Trace("contact-merge", merged);

        var edge = RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(1024 * S - S / 512, 4 * S, 0), velocity: new(S, 0, 0));
        var failure = new RigidDynamicsWorld([edge, Box(10, new(-S / 4 + p, 2 * S, 0)), Box(999, new(0, 2 * S, 0), true)], settings: new(default, FrictionRaw: S / 2));
        Check(failure.Contacts.Length != 0, "late-bound-rigid-contact-preparation-present"); byte[] beforeFailure = Canonical(failure); string? errorCode = null;
        foreach (int workers in new[] { 0, 1, 2, 4 })
        {
            var owner = RigidDynamicsWorld.Load(beforeFailure); using var scheduler = workers == 0 ? null : new JobScheduler(workers);
            string? code = null; try { Step(owner, scheduler); } catch (RigidBodyException error) { code = error.Code; }
            errorCode ??= code; Check(code is not null && code == errorCode && owner.Tick == 0 && beforeFailure.AsSpan().SequenceEqual(owner.Save()), "late-bound-held-worker" + workers);
            var retry = owner.WithBodyStateChanges([new(71, edge.State, edge.State with { Velocity = default })]).World;
            var reference = RigidDynamicsWorld.Load(retry.Save()); var expectedResult = reference.Step(); var actualResult = Step(retry, scheduler);
            Check(reference.Save().AsSpan().SequenceEqual(Canonical(retry)) && Events(expectedResult).AsSpan().SequenceEqual(Events(actualResult)), "late-bound-retry-worker" + workers);
        }
        hashes["late-bound/initial"] = Hash(beforeFailure); hashes["late-bound/error"] = errorCode!;
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Public raw World only: connected64 GeometryBox/Plane1096 contacts, coupled6Box/3Ball/Plane24 contacts, full two-Tick Save/events with workers1/2/4 and midpoint Load, independent Fork, generally rotated raw/Geometry Hinge, non-contiguous IDs and shared Static closure with same-count endpoint replacement/merge/split, explicit materials, Plane/Mesh proxy fallback, legal initial state then late drift-bound failure/full rollback and successful retry. Same checks can run under process-fixed Legacy preparation. No private reflection, Session/ECS, broad prior suite or GPU.");
    }

    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2, RigidStepTiming Phase);
    private static void Measure(Utf8JsonWriter writer, bool phase)
    {
        int warm = phase ? 2 : 32, count = phase ? 4 : 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", phase);
        writer.WriteStartArray("windows");
        foreach (string name in FixtureNames)
        {
            var seed = Canonical(Fixture(name)); var owner = RigidDynamicsWorld.Load(seed);
            for (int i = 0; i < warm; i++) owner.Step();
            byte[] start = Canonical(owner); var samples = new Sample[count]; var phaseEvents = phase ? new DynamicsStepResult[count] : null;
            owner.EnableStepTiming(phase); long windowAllocated = GC.GetTotalAllocatedBytes(true); int[] windowGc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            long windowStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long allocated = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long started = Stopwatch.GetTimestamp();
                var result = owner.Step(); if (phaseEvents is not null) phaseEvents[i] = result;
                double wall = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                samples[i] = new(wall, GC.GetTotalAllocatedBytes(false) - allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, phase ? owner.LastStepTiming : default);
            }
            double windowWall = Stopwatch.GetElapsedTime(windowStart).TotalMilliseconds; long allocatedBytes = GC.GetTotalAllocatedBytes(true) - windowAllocated;
            int[] collections = [GC.CollectionCount(0) - windowGc[0], GC.CollectionCount(1) - windowGc[1], GC.CollectionCount(2) - windowGc[2]];
            owner.EnableStepTiming(false); byte[] final = Canonical(owner); var replay = RigidDynamicsWorld.Load(start);
            using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < count; i++)
            {
                byte[] replayEvent = Events(replay.Step()); events.AppendData(replayEvent);
                if (phaseEvents is not null) Require(replayEvent.AsSpan().SequenceEqual(Events(phaseEvents[i])), name + "-phase-events-tick" + i);
            }
            Require(final.AsSpan().SequenceEqual(Canonical(replay)), name + "-window-untimed-full-replay");
            string eventHash = Convert.ToHexStringLower(events.GetHashAndReset());
            var times = samples.Select(s => s.Wall).Order().ToArray();
            writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteNumber("bodies", name == "dense64" ? 64 : 6);
            writer.WriteNumber("initialContacts", name == "dense64" ? 1096 : 24); writer.WriteNumber("initialJoints", name == "dense64" ? 0 : 3);
            writer.WriteString("startSaveSha256", Hash(start)); writer.WriteString("finalSaveSha256", Hash(final)); writer.WriteString("untimedEventTraceSha256", eventHash);
            writer.WriteNumber("windowMilliseconds", windowWall); writer.WriteNumber("meanMilliseconds", samples.Average(s => s.Wall)); writer.WriteNumber("medianMilliseconds", Percentile(times, .5));
            writer.WriteNumber("p95Milliseconds", Percentile(times, .95)); writer.WriteNumber("maxMilliseconds", times[^1]); writer.WriteNumber("exceed15_625", times.Count(t => t > 15.625));
            writer.WriteNumber("hostManagedAllThreadAllocatedBytes", allocatedBytes); writer.WriteNumber("allocatedBytesPerTick", (double)allocatedBytes / count);
            writer.WriteStartArray("collections"); foreach (int collection in collections) writer.WriteNumberValue(collection); writer.WriteEndArray();
            writer.WriteStartArray("ticks");
            foreach (var sample in samples)
            {
                writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", sample.Wall); writer.WriteNumber("allocatedBytes", sample.Allocated);
                writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2);
                if (phase) WritePhases(writer, sample.Phase); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteString("scope", "Two public raw serial World windows only; timing-OFF warm32/measured32 is a short whole-Tick cost comparison, separate timing-ON warm2/measured4 is instrumented phase diagnosis. Normal CoreCLR JIT flags unset and natural GC, no forced collection. Constructor, Save/Load, getters, hash, JSON and complete replay are outside windows. Step results are discarded in cost windows; event hashes are from untimed complete replay, whose final Save equals the measured owner. Phase windows retain four returned event arrays and compare them to that replay outside timing. Per-Tick clocks/GC/all-thread allocation observations add bookkeeping overhead. Phase boundaries partition the Tick; position/narrow-function fields overlap and are not added to total. Default portable x64 NativeAOT executable without instruction-set override, no shared native DLL or host/GPU/64Hz certification.");
    }

    private static double Percentile(double[] sorted, double percentile) => sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * percentile) - 1, 0, sorted.Length - 1)];
    private static void WritePhases(Utf8JsonWriter writer, RigidStepTiming phase)
    {
        writer.WriteStartObject("phasesMilliseconds");
        writer.WriteNumber("preparation", phase.PreparationMilliseconds); writer.WriteNumber("velocity", phase.VelocityMilliseconds);
        writer.WriteNumber("drift", phase.DriftMilliseconds); writer.WriteNumber("position", phase.PositionMilliseconds); writer.WriteNumber("validation", phase.ValidationMilliseconds); writer.WriteNumber("total", phase.TotalMilliseconds);
        writer.WriteNumber("positionJoint", phase.PositionJointMilliseconds); writer.WriteNumber("positionGeometry", phase.PositionGeometryMilliseconds); writer.WriteNumber("positionCorrection", phase.PositionCorrectionMilliseconds);
        writer.WriteNumber("capsuleBox", phase.CapsuleBoxMilliseconds); writer.WriteNumber("capsuleCapsule", phase.CapsuleCapsuleMilliseconds); writer.WriteNumber("capsuleSphere", phase.CapsuleSphereMilliseconds); writer.WriteNumber("plane", phase.PlaneMilliseconds); writer.WriteNumber("shapeBounds", phase.ShapeBoundsMilliseconds);
        writer.WriteEndObject();
    }
}
