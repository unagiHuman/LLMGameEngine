using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Reflection;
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
    // Fixed public names root their accessors for AOT, while the same probe
    // source still compiles against the baseline without these observations.
    private static readonly PropertyInfo? ColumnBodies = typeof(RigidSolverJobStatistics).GetProperty("VelocityColumnBodies");
    private static readonly PropertyInfo? Waves = typeof(RigidSolverJobStatistics).GetProperty("VelocityWaves");
    private static readonly PropertyInfo? WaveRanges = typeof(RigidSolverJobStatistics).GetProperty("VelocityWaveJobRanges");
    private static readonly PropertyInfo? NarrowPairs = typeof(RigidSolverJobStatistics).GetProperty("NarrowphaseBodyPairs");
    private static readonly PropertyInfo? NarrowRanges = typeof(RigidSolverJobStatistics).GetProperty("NarrowphaseJobRanges");
    private static readonly MethodInfo? ExplicitVelocityWaves = typeof(RigidDynamicsWorld).GetMethod("StepJobsWithVelocityWaves",
        [typeof(JobScheduler), typeof(IEnumerable<BodyWrench>), typeof(IEnumerable<BodyImpulse>)]);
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
                throw new ArgumentException("--case capabilities|box-faces|verify|session|stats|cost|phase|residuals14|numeric14|cost14|iterations15|cost15|cost15serial|position15|cost15position|column16|islands16|cost16column|cost16islands|position17|cost17position|division17|cost17division|budget17|cost17budget|feedback-verify|feedback-cost|feedback-paired-cost --runtime CoreCLR|NativeAOT --variant baseline|candidate --output new-absolute-directory");
            Directory.CreateDirectory(output);
            using var file = File.Create(Path.Combine(output, "report.json"));
            using var writer = new Utf8JsonWriter(file, new() { Indented = true });
            bool passed = true; bool deferredStatus = mode is "position15" or "column16" or "islands16" or "position17" or "division17" or "budget17";
            writer.WriteStartObject(); writer.WriteNumber("schema", 1); if (!deferredStatus) writer.WriteString("status", "passed");
            writer.WriteString("case", mode); writer.WriteString("runtime", runtime); writer.WriteString("variant", variant);
            writer.WriteBoolean("legacyPreparation", Legacy); EnvironmentReport(writer);
            switch (mode)
            {
                case "capabilities": break;
#if BOX_FACE_CHECKS
                case "box-faces": BoxFaceChecks.Verify(writer); break;
#endif
                case "verify": Verify(writer); break;
                case "stats": DiagnoseStatistics(writer); break;
                case "feedback-verify": WorldEngineFeedbackChecks.Verify(writer); break;
                case "feedback-cost": WorldEngineFeedbackChecks.Measure(writer); break;
                case "feedback-paired-cost": WorldEngineFeedbackChecks.MeasurePaired(writer); break;
                case "residuals14": WorldResidualChecks.Verify(writer); break;
#if WORLD_ITERATION_CHECKS
                case "iterations15": WorldIterationChecks.Verify(writer); break;
                case "cost15": WorldIterationChecks.Measure(writer); break;
                case "cost15serial": WorldIterationChecks.Measure(writer, serialOnly: true); break;
#endif
#if WORLD_COLUMN_MEMORY_CHECKS
                case "column16": passed = WorldColumnMemoryChecks.Verify(writer, islands: false); break;
                case "islands16": passed = WorldColumnMemoryChecks.Verify(writer, islands: true); break;
                case "cost16column": WorldColumnMemoryChecks.Measure(writer, islands: false); break;
                case "cost16islands": WorldColumnMemoryChecks.Measure(writer, islands: true); break;
#endif
#if WORLD_SOLVER_KERNEL_CHECKS
                case "position17": passed = WorldSolverKernelChecks.VerifyPosition(writer); break;
                case "cost17position": WorldSolverKernelChecks.MeasurePosition(writer); break;
#endif
#if WORLD_PREPARED_DIVISION_CHECKS
                case "division17": passed = WorldPreparedDivisionChecks.Verify(writer); break;
                case "cost17division": WorldPreparedDivisionChecks.Measure(writer); break;
#endif
#if WORLD_FRONT_LOADED_VELOCITY_CHECKS
                case "budget17": passed = WorldFrontLoadedVelocityChecks.Verify(writer, variant); break;
                case "cost17budget": WorldFrontLoadedVelocityChecks.Measure(writer, runtime, variant); break;
#endif
#if WORLD_BOX_POSITION_CHECKS
                case "position15": passed = WorldBoxPositionChecks.Verify(writer, variant); break;
                case "cost15position": WorldBoxPositionChecks.Measure(writer, runtime, variant); break;
#endif
#if WORLD_SESSION_CHECKS
                case "session": WorldSessionChecks.Verify(writer); break;
                case "numeric14": WorldNumericChecks.Verify(writer); break;
#endif
                case "cost14": WorldResidualCost.Measure(writer, runtime); break;
                case "cost14-pool": WorldResidualCost.Measure(writer, runtime, poolOnly: true); break;
                case "cost": Measure(writer, false); break;
                case "phase": Measure(writer, true); break;
                default: throw new ArgumentException("unknown case");
            }
            if (deferredStatus) writer.WriteString("status", passed ? "passed" : "failed");
            writer.WriteEndObject(); writer.Flush();
            Console.WriteLine($"{mode} {runtime} {variant}: {(passed ? "passed" : "failed")}"); return passed ? 0 : 1;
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

    internal static RigidDynamicsWorld Fixture(string name)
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
    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static void Require(bool valid, string name) { if (!valid) throw new InvalidOperationException(name); }
    private static DynamicsStepResult Step(RigidDynamicsWorld world, JobScheduler? jobs)
        => jobs is null ? world.Step() : world.StepJobs(jobs);

    private static long? Observation(RigidSolverJobStatistics value, PropertyInfo? property)
        => property?.GetValue(value) is { } number ? Convert.ToInt64(number, System.Globalization.CultureInfo.InvariantCulture) : null;
    private static void WriteStatistics(Utf8JsonWriter writer, RigidSolverJobStatistics statistics)
    {
        writer.WriteStartObject("jobStatistics"); writer.WriteNumber("workers", statistics.WorkerCount);
        writer.WriteNumber("velocityIslandJobs", statistics.VelocityIslandJobs); writer.WriteNumber("velocityJobRanges", statistics.VelocityJobRanges);
        writer.WriteNumber("positionIslandJobs", statistics.PositionIslandJobs); writer.WriteNumber("positionJobRanges", statistics.PositionJobRanges);
        void Number(string name, PropertyInfo? property)
        { if (Observation(statistics, property) is { } value) writer.WriteNumber(name, value); else writer.WriteNull(name); }
        Number("velocityColumnBodies", ColumnBodies); Number("velocityWaves", Waves); Number("velocityWaveJobRanges", WaveRanges);
        Number("narrowphaseBodyPairs", NarrowPairs); Number("narrowphaseJobRanges", NarrowRanges); writer.WriteEndObject();
    }

    private static void DiagnoseStatistics(Utf8JsonWriter writer)
    {
        var world = Fixture("dense64"); var contacts = world.Contacts;
        var bodies = world.Bodies.ToDictionary(body => body.State.Definition.Id);
        var last = new Dictionary<uint, int>(); var widths = new List<int>();
        foreach (var row in contacts)
        {
            bool a = bodies.TryGetValue(row.BodyA, out var bodyA) && !bodyA.IsStatic;
            bool b = bodies.TryGetValue(row.BodyB, out var bodyB) && !bodyB.IsStatic;
            int wave = 1 + Math.Max(a && last.TryGetValue(row.BodyA, out int priorA) ? priorA : -1,
                b && last.TryGetValue(row.BodyB, out int priorB) ? priorB : -1);
            while (widths.Count <= wave) widths.Add(0); widths[wave]++;
            if (a) last[row.BodyA] = wave; if (b) last[row.BodyB] = wave;
        }
        const int workers = 4;
        int budget = 0, maximum = widths.Max();
        for (int i = 0; i < widths.Count;)
        {
            if (widths[i] >= 16) { budget += Math.Min(workers, (widths[i] + 2) / 3) + 1; i++; }
            else { do { i++; } while (i < widths.Count && widths[i] < 16); budget++; }
        }
        writer.WriteNumber("contactRows", contacts.Length); writer.WriteNumber("writableBodyCount", bodies.Values.Count(body => !body.IsStatic));
        writer.WriteNumber("dependencyWaveCount", widths.Count); writer.WriteNumber("maximumWaveWidth", maximum); writer.WriteNumber("nodeBudget", budget);
        writer.WriteBoolean("rowsAtLeast64", contacts.Length >= 64); writer.WriteBoolean("waveWidthAtLeast16", maximum >= 16);
        writer.WriteBoolean("within1024NodeBudget", budget <= JobGraph.MaximumJobs);
        writer.WriteBoolean("parallelGraphEligible", contacts.Length >= 64 && maximum >= 16 && budget <= JobGraph.MaximumJobs);
        using var scheduler = new JobScheduler(workers); var result = world.StepJobs(scheduler);
        WriteStatistics(writer, world.LastSolverJobStatistics);
        writer.WriteString("finalSaveSha256", Hash(world.Save())); writer.WriteString("eventSha256", Hash(Events(result)));
        writer.WriteString("scope", "One CoreCLR Tick against existing frozen candidate DLLs. Canonical dependency levels reconstructed independently from public Contacts and Bodies, respecting writable endpoints and shared Static/Plane proxies. Report all three graph gates and public LastSolverJobStatistics; no private reflection/cache mutation or cost measurement. The diagnostic executable is built separately without rebuilding production or altering original product/failure ledgers.");
    }

    private static IEnumerable<(string Name, RigidDynamicsWorld World)> StructureFixtures()
    {
        var dense = Fixture("dense64");
        var moving = dense.Bodies.Select(body => body with { State = body.State with { Velocity = new(S / 64, 0, 0) } }).ToArray();
        yield return ("dense64-moving-batch", new(moving, dense.Planes, new(default, FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024));
        var q = new PhysicsQuaternion(S / 4, S / 5, S / 7, S);
        Require(q.TryNormalize(out q), "structure-general-q-normalize"); q = q.Canonicalize();
        foreach (RigidShape shape in new[] { RigidShape.Box, RigidShape.Sphere })
        {
            var dimensions = shape == RigidShape.Box ? new PhysicsVector3(S / 8, S / 8, S / 8) : new PhysicsVector3(S / 8, 0, 0);
            var state = new FreeRigidBody(new(17, shape, S, dimensions), default, new(S / 16, 0, S / 32), q, new(S / 512, S / 768, S / 1024));
            long height = -RigidCollision.Bounds(state).Min.YRaw;
            yield return ("raw-" + shape.ToString().ToLowerInvariant() + "-general-q-friction",
                new([new(state with { Position = new(0, height, 0) })], [new(Floor, PhysicsVector3.UnitY, 0)],
                    new(new(0, -S, 0), FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test1024));
        }
        var cube = RigidGeometry.ConvexHull(RigidConvexHull.Cook(Enumerable.Range(0, 8).Select(i => new PhysicsVector3(
            (i & 1) == 0 ? -S / 8 : S / 8, (i & 2) == 0 ? -S / 8 : S / 8, (i & 4) == 0 ? -S / 8 : S / 8))));
        var compound = RigidGeometry.Compound([new(11, cube, new(-S / 4, 0, 0), PhysicsQuaternion.Identity, S),
            new(22, cube, new(S / 4, 0, 0), PhysicsQuaternion.Identity, S)]);
        yield return ("tiny-compound-hull-contact", new([RigidShapeMassProperties.CreateBody(17, S, compound, new(0, 2 * S, 0)),
            RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Sphere(S / 8), new(S / 2 - S / 65536, 2 * S, 0), isStatic: true)],
            settings: new(default, FrictionRaw: S / 3, WarmStart: false), scaleProfile: RigidWorldScaleProfile.Test1024));
        var jointBodies = Enumerable.Range(0, 16).Select(i => Box((uint)(10 + i * 7), new(i * S, S / 8, 0))).ToArray();
        var chain = Enumerable.Range(0, 15).Select(i => new JointDefinition((uint)i + 1, JointKind.BallSocket,
            jointBodies[i].State.Definition.Id, jointBodies[i + 1].State.Definition.Id,
            new(S / 2, 0, 0), new(-S / 2, 0, 0), default, default, default, default)).ToArray();
        yield return ("ordinary-joint-contact-dependency", new(jointBodies, [new(Floor, PhysicsVector3.UnitY, 0)],
            new(new(0, -S, 0), FrictionRaw: S / 2), joints: chain, scaleProfile: RigidWorldScaleProfile.Test1024));
        var large = Enumerable.Range(0, 4000).Select(i => new ContactBody(new(new((uint)i + 1, RigidShape.Sphere, S, new(S / 8, 0, 0)),
            i < 128 ? new(i % 16 * S, S / 8, i / 16 * S) : new(i % 64 * S, 8 * S, i / 64 * S),
            default, PhysicsQuaternion.Identity, default), i >= 128)).ToArray();
        yield return ("4000-roster-active128-static3872", new(large, [new(Floor, PhysicsVector3.UnitY, 0)],
            new(new(0, -S, 0), FrictionRaw: S / 2), scaleProfile: RigidWorldScaleProfile.Test4096));
    }

    internal static byte[] Events(DynamicsStepResult result)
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
        var observations = new List<(string Scene, int Tick, RigidSolverJobStatistics Statistics)>();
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
                    observations.Add((name, tick + 1, parallel.LastSolverJobStatistics));
                    if (ColumnBodies is not null && !Legacy)
                    {
                        if (name == "dense64" && workers == 4)
                            Check(Observation(parallel.LastSolverJobStatistics, ColumnBodies) == 64
                                && Observation(parallel.LastSolverJobStatistics, Waves) == 0
                                && Observation(parallel.LastSolverJobStatistics, WaveRanges) == 0,
                                "dense64-new-columns-and-automatic-thin-wave-fallback-tick" + (tick + 1));
                        if (name == "dense64-moving-batch" && workers == 4)
                            Check(Observation(parallel.LastSolverJobStatistics, NarrowPairs) > 0
                                && Observation(parallel.LastSolverJobStatistics, NarrowRanges) > 0,
                                "dense64-moving-new-pair-batch-tick" + (tick + 1));
                        if (name == "4000-roster-active128-static3872")
                            Check(Observation(parallel.LastSolverJobStatistics, ColumnBodies) == 128,
                                "4000-active128-packed-worker" + workers + "-tick" + (tick + 1));
                    }
                    if (tick == 0) parallel = RigidDynamicsWorld.Load(parallel.Save());
                }
            }
            if (name == "dense64" && ExplicitVelocityWaves is not null && !Legacy)
            {
                foreach (int workers in new[] { 1, 2, 4 })
                {
                    using var scheduler = new JobScheduler(workers); var explicitOwner = RigidDynamicsWorld.Load(initial);
                    for (int tick = 0; tick < 2; tick++)
                    {
                        var result = (DynamicsStepResult)ExplicitVelocityWaves.Invoke(explicitOwner, [scheduler, null, null])!;
                        var statistics = explicitOwner.LastSolverJobStatistics;
                        Check(expected[tick].Save.AsSpan().SequenceEqual(Canonical(explicitOwner))
                            && expected[tick].Events.AsSpan().SequenceEqual(Events(result))
                            && Observation(statistics, ColumnBodies) == 64
                            && (workers == 1 ? Observation(statistics, Waves) == 0 && Observation(statistics, WaveRanges) == 0
                                : Observation(statistics, Waves) > 0 && Observation(statistics, WaveRanges) > 0),
                            "dense64-explicit-velocity-waves-exact-and-adoption-worker" + workers + "-tick" + (tick + 1));
                        observations.Add(("dense64-explicit-velocity-waves", tick + 1, statistics));
                        if (tick == 0) explicitOwner = RigidDynamicsWorld.Load(explicitOwner.Save());
                    }
                }
            }
            var fork = source.Fork(); fork.Step(); Check(initial.AsSpan().SequenceEqual(source.Save()) && expected[0].Save.AsSpan().SequenceEqual(fork.Save()), name + "-fork-owner");
        }
        foreach (string name in FixtureNames) Trace(name, Fixture(name));
        foreach (var fixture in StructureFixtures()) Trace(fixture.Name, fixture.World);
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
#if WORLD_CONSTRAINT_WAVES
        VerifyConstraintWaves(Check);
#endif
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartArray("observations"); foreach (var observation in observations)
        { writer.WriteStartObject(); writer.WriteString("scene", observation.Scene); writer.WriteNumber("tick", observation.Tick); WriteStatistics(writer, observation.Statistics); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Existing79 focused World boundaries plus generally rotated raw Sphere/Box friction, tiny CompoundHull contact, ordinary Ball/contact dependencies and a4000-body roster with128 dynamic Floor contacts/3872 remote Static Sphere (no all-dynamic Sleep claim or large cost). Complete two-Tick Save/events, workers1/2/4, midpoint Load and Fork. Automatic dense Jobs adopts columns but keeps thin waves serial. If the fixed-signature public StepJobsWithVelocityWaves method exists, six separate derived checks verify two-Tick serial Save/event equality and explicit wave adoption on workers1/2/4; baseline absence is skipped. Public-property/method reflection is fixed-name and excluded from authority hashes. Legacy keeps exact authority but disables new adoption. No private cache/receipt reflection, scratch patch, long trace, previous broad suite or GPU. Session/ECS is a separate CoreCLR-only case.");
    }

#if WORLD_CONSTRAINT_WAVES
    // Link the product's pure helper into this diagnostic assembly. No World
    // field/cache is patched or privately reflected.
    private static void VerifyConstraintWaves(Action<bool, string> check)
    {
        var endpoints = new (int A, int B)[64]; endpoints[0] = (0, 1); endpoints[1] = (0, 2); endpoints[2] = (3, 4);
        for (int i = 3; i < endpoints.Length; i++) endpoints[i] = (5 + (i - 3) * 2, 6 + (i - 3) * 2);
        bool[] writable = Enumerable.Repeat(true, 127).ToArray();
        void Apply(long[] values, int row)
        {
            var (a, b) = endpoints[row]; long va = checked(values[a] * 17 + row + 1), vb = checked(values[b] * 19 - row - 1);
            values[a] = va; values[b] = vb; // Only a completely successful row commits.
        }
        var expected = Enumerable.Repeat(3L, writable.Length).ToArray();
        for (int i = 0; i < endpoints.Length; i++) Apply(expected, i);
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers);
            var actual = Enumerable.Repeat(3L, writable.Length).ToArray();
            var waves = new RigidConstraintWaves(endpoints, writable, scheduler); waves.Execute(row => Apply(actual, row));
            check(actual.SequenceEqual(expected) && (workers == 1 ? waves.ParallelWaveCount == 0 : waves.ParallelWaveCount > 0 && waves.JobRanges > 0),
                "pure-wave-canonical-endpoint-order-and-adoption-worker" + workers);
            int ordinal = 0, earlyWaveFailure = 0, lowRowFailure = 0, drained = 0; string? failure = null;
            var faults = new RigidConstraintWaves(endpoints, writable, scheduler);
            try
            {
                faults.Execute(row =>
                {
                    if (row == 2) { earlyWaveFailure = Interlocked.Increment(ref ordinal); throw new InvalidOperationException("later-row2-earlier-wave"); }
                    if (row == 1) { lowRowFailure = Interlocked.Increment(ref ordinal); throw new InvalidOperationException("canonical-row1-later-wave"); }
                    if (row >= 3) Interlocked.Increment(ref drained);
                });
            }
            catch (InvalidOperationException error) { failure = error.Message; }
            check(failure == "canonical-row1-later-wave" && earlyWaveFailure > 0 && lowRowFailure > earlyWaveFailure && drained == 61,
                "pure-wave-first-canonical-failure-after-earlier-wave-drain-worker" + workers);
            scheduler.Schedule(new JobGraph()).Complete();
        }
    }
#endif

    private readonly record struct Sample(double Wall, long Allocated, int Gen0, int Gen1, int Gen2, RigidStepTiming Phase);
    private static void Measure(Utf8JsonWriter writer, bool phase)
    {
        int warm = phase ? 2 : 32, count = phase ? 4 : 32;
        writer.WriteNumber("warmTicks", warm); writer.WriteNumber("measuredTicks", count); writer.WriteBoolean("timingEnabled", phase);
        writer.WriteStartArray("windows");
        foreach (string name in FixtureNames) foreach (int workers in new[] { 0, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers);
            var seed = Canonical(Fixture(name)); var owner = RigidDynamicsWorld.Load(seed);
            for (int i = 0; i < warm; i++) Step(owner, scheduler);
            byte[] start = Canonical(owner); var samples = new Sample[count]; var phaseEvents = phase ? new DynamicsStepResult[count] : null;
            owner.EnableStepTiming(phase); long windowAllocated = GC.GetTotalAllocatedBytes(true); int[] windowGc = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            long windowStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long allocated = GC.GetTotalAllocatedBytes(false); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long started = Stopwatch.GetTimestamp();
                var result = Step(owner, scheduler); if (phaseEvents is not null) phaseEvents[i] = result;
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
            writer.WriteNumber("workers", workers); if (scheduler is not null) WriteStatistics(writer, owner.LastSolverJobStatistics);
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
        writer.WriteString("scope", "Four public World windows: dense64/coupled6 times serial/automatic Jobs4, timing-OFF warm32/measured32. Optional timing-ON warm2/measured4 is separate and not requested by default. Normal JIT and natural GC, no forced collection. Constructor, Save/Load, getters, hash, JSON, new public-property observations and complete serial replay are outside windows. Measured event arrays are discarded; measured final Save equals the untimed serial replay's final Save, and event hashes compare untimed replay traces across products. Phase retained events are compared outside timing. Per-Tick clocks/GC/all-thread allocation add bookkeeping overhead. Narrow detail timers are coordinator ThreadStatic only and do not include worker Narrow calls; Tick boundary wall includes Complete. Overlapping phase fields are not added to total. Coupled6 remains an existing fallback numeric mode, not a Projection/wave speed proof. Portable x64 NativeAOT without instruction override; no GPU/host/64Hz certification.");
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
