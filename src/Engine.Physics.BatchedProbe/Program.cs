using System.Diagnostics;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Batched;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int Ticks = 32, Warm = 16, Measured = 16;
    private const long ContactCap = S / 128, JointCap = S / 64;
    private sealed record Fixture(string Name, ContactBody[] Bodies, RigidPlane[] Planes, JointDefinition[] Joints,
        PhysicsVector3 Gravity, BodyImpulse[][] Inputs, int Ragdolls);
    private readonly record struct Quality(long Contact, long Anchor, long Axis, long Limit, int Contacts, uint JointId, long AbsoluteHingeAngle);
    private readonly record struct Sample(double Milliseconds, long Bytes, int Gen0, int Gen1, int Gen2);
    private sealed class World
    {
        private readonly BatchedRigidWorld? _batched;
        private readonly RigidDynamicsWorld? _old;
        internal World(Fixture fixture, bool batched)
        {
            if (batched) _batched = new(fixture.Bodies, fixture.Planes, fixture.Joints, fixture.Gravity);
            else _old = new(fixture.Bodies, fixture.Planes, new(fixture.Gravity, 0, S / 2), joints: fixture.Joints);
        }
        private World(BatchedRigidWorld batched) => _batched = batched;
        internal long Tick => _batched?.Tick ?? _old!.Tick;
        internal ContactBody[] Bodies => _batched?.Bodies ?? _old!.Bodies;
        internal void Step(BodyImpulse[] inputs) { if (_batched is not null) _batched.Step(inputs); else _old!.Step(impulses: inputs); }
        internal byte[] Save() => _batched?.Save() ?? _old!.Save();
        internal World Fork() => new(_batched!.Fork());
        internal static World Load(byte[] bytes) => new(BatchedRigidWorld.Load(bytes));
        internal BatchedRigidWorld Batched => _batched ?? throw new InvalidOperationException("batched-world-required");
    }
    private static void Require(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Error(Exception error) => error is RigidBodyException rigid ? rigid.Message : error.GetType().Name + ": " + error.Message;

    private static int Main(string[] args)
    {
        string? output = null;
        try
        {
            var flags = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i += 2)
                if (i + 1 == args.Length || !flags.TryAdd(args[i], args[i + 1])) throw new ArgumentException("paired unique flags required");
            if (flags.Count != 2 || !flags.TryGetValue("--case", out string? mode) || mode is not ("verify" or "cost" or "stages-verify" or "stages-cost" or "manifold-verify" or "manifold-cost" or "surface-verify" or "surface-cost" or "body-access-verify" or "body-access-cost" or "bulk-box-verify" or "bulk-box-cost" or "preparation-jobs-verify" or "preparation-jobs-cost" or "surface-metric-verify" or "surface-metric-cost" or "budget-verify" or "budget-cost" or "schedule-verify" or "schedule-cost" or "fresh-quality-verify" or "fresh-quality-cost" or "crowd-verify" or "crowd-diagnose" or "octagon-verify" or "octagon-cost" or "joint-diagonal-verify" or "joint-diagonal-cost")
                || !flags.TryGetValue("--output", out output) || !Path.IsPathFullyQualified(output) || Directory.Exists(output))
                throw new ArgumentException("--case verify|cost|stages-verify|stages-cost|manifold-verify|manifold-cost|surface-verify|surface-cost|body-access-verify|body-access-cost|bulk-box-verify|bulk-box-cost|preparation-jobs-verify|preparation-jobs-cost|surface-metric-verify|surface-metric-cost|budget-verify|budget-cost|schedule-verify|schedule-cost|fresh-quality-verify|fresh-quality-cost|crowd-verify|crowd-diagnose|octagon-verify|octagon-cost|joint-diagonal-verify|joint-diagonal-cost --output new-absolute-directory");
            Directory.CreateDirectory(output);
            using var stream = File.Create(Path.Combine(output, "report.json"));
            using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteNumber("schema", 1); writer.WriteString("case", mode);
            writer.WriteString("framework", RuntimeInformation.FrameworkDescription); writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
            writer.WriteString("os", RuntimeInformation.OSDescription); writer.WriteNumber("processorCount", Environment.ProcessorCount);
            writer.WriteNumber("contactCapRaw", ContactCap); writer.WriteNumber("anchorAxisLimitCapRaw", JointCap);
            writer.WriteString("qualityContract", "Experimental velocity-only solver: final-pose contact <=1/128m; anchor <=1/64m, hinge axis-vector error and angle-limit violation <=1/64. Looser than the existing strict contact1/2048m contract. Worker and collision equivalence claims are limited to the explicit stage fixtures. No cross-backend bit identity, crossCPU, host64Hz or512ragdoll certification.");
            bool passed = mode switch { "verify" => Verify(writer), "cost" => Cost(writer), "stages-verify" => VerifyStages(writer),
                "stages-cost" => CostStages(writer), "manifold-verify" => VerifyManifoldStages(writer), "manifold-cost" => CostManifoldStages(writer),
                "surface-verify" => VerifySurfaceStages(writer), "surface-cost" => CostSurfaceStages(writer),
                "body-access-verify" => VerifyBodyAccess(writer), "body-access-cost" => CostBodyAccess(writer),
                "bulk-box-verify" => VerifyBulkBox(writer), "bulk-box-cost" => CostBulkBox(writer),
                "preparation-jobs-verify" => VerifyPreparationJobs(writer), "preparation-jobs-cost" => CostPreparationJobs(writer),
                "surface-metric-verify" => VerifySurfaceMetric(writer), "surface-metric-cost" => CostSurfaceMetric(writer),
                "budget-verify" => VerifyBudgetStages(writer), "budget-cost" => CostBudgetStages(writer, output),
                "schedule-verify" => VerifyScheduleStages(writer), "schedule-cost" => CostScheduleStages(writer),
                "fresh-quality-verify" => VerifyFreshQualityStages(writer), "fresh-quality-cost" => CostFreshQualityStages(writer),
                "crowd-verify" => VerifyCrowdStages(writer), "crowd-diagnose" => DiagnoseCrowdStages(writer),
                "octagon-verify" => VerifyOctagonReuse(writer), "octagon-cost" => CostOctagonReuse(writer),
                "joint-diagonal-verify" => VerifyJointDiagonalReuse(writer), _ => CostJointDiagonalReuse(writer) };
            writer.WriteString("status", passed ? "passed" : "failed"); writer.WriteEndObject(); writer.Flush();
            return passed ? 0 : 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            if (output is not null && Directory.Exists(output))
            {
                using var stream = File.Create(Path.Combine(output, "failure.json")); using var writer = new Utf8JsonWriter(stream);
                writer.WriteStartObject(); writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); writer.WriteEndObject();
            }
            return 1;
        }
    }

    private static Fixture Make(string name)
    {
        var inputs = Enumerable.Range(0, Ticks).Select(_ => Array.Empty<BodyImpulse>()).ToArray();
        if (name is "rest-sphere-min" or "rest-box-min")
        {
            var shape = name == "rest-sphere-min" ? RigidGeometry.Sphere(S / 8) : RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            return new(name, [RigidShapeMassProperties.CreateBody(1, S, shape, new(0, S / 8, 0))],
                [new(Floor, PhysicsVector3.UnitY, 0)], [], new(0, -2 * S, 0), inputs, 0);
        }
        if (name == "dense64")
        {
            var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8)); long spacing = S / 4 - RigidContactWorld.SlopRaw / 2;
            var bodies = Enumerable.Range(0, 64).Select(i => RigidShapeMassProperties.CreateBody((uint)i + 1, S, geometry,
                new((i % 8 - 4) * spacing, S / 8, (i / 8 - 4) * spacing))).ToArray();
            inputs[8] = [new(1, new(S / 64, 0, 0), default)];
            return new(name, bodies, [new(Floor, PhysicsVector3.UnitY, 0)], [], new(0, -2 * S, 0), inputs, 0);
        }
        if (name is "ball-pendulum" or "hinge-limit")
        {
            bool hinge = name == "hinge-limit";
            var anchor = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Sphere(S / 8), new(0, 2 * S, 0), isStatic: true);
            var child = RigidShapeMassProperties.CreateBody(2, S, hinge ? RigidGeometry.Box(new(S / 8, S / 2, S / 8)) : RigidGeometry.Capsule(S / 8, S / 4),
                new(0, hinge ? 3 * S / 2 : 13 * S / 8, 0));
            var joint = new JointDefinition(1, hinge ? JointKind.Hinge : JointKind.BallSocket, 1, 2, default,
                new(0, hinge ? S / 2 : 3 * S / 8, 0), hinge ? PhysicsVector3.UnitZ : default, hinge ? PhysicsVector3.UnitZ : default,
                hinge ? PhysicsVector3.UnitX : default, hinge ? PhysicsVector3.UnitX : default,
                LowerAngleRaw: -S / 8, UpperAngleRaw: S / 8, LimitEnabled: hinge);
            if (!hinge) joint = joint with { LowerAngleRaw = 0, UpperAngleRaw = 0 };
            inputs[0] = [new(2, new(S / 8, 0, 0), hinge ? new(0, -S / 2, 0) : default)];
            return new(name, [anchor, child], [new(Floor, PhysicsVector3.UnitY, 0)], [joint], new(0, -2 * S, 0), inputs, 0);
        }
        int count = name == "ragdoll1" ? 1 : name == "ragdoll4" ? 4 : throw new ArgumentException("fixture");
        var ragBodies = new List<ContactBody>(); var ragJoints = new List<JointDefinition>();
        for (int i = 0; i < count; i++) AddRagdoll((uint)(i * 15 + 1), (uint)(i * 14 + 1),
            new(count == 1 ? 0 : (i % 2 * 4 - 2) * S, 27 * S / 20, count == 1 ? 0 : (i / 2 * 4 - 2) * S), ragBodies, ragJoints);
        inputs[8] = Enumerable.Range(0, count).Select(i => new BodyImpulse((uint)(i * 15 + 1), new(S / 64, 0, 0), new(0, S / 8, 0))).ToArray();
        inputs[20] = Enumerable.Range(0, count).Select(i => new BodyImpulse((uint)(i * 15 + 3), new(S / 128, 0, -S / 256), default)).ToArray();
        return new(name, ragBodies.ToArray(), [new(Floor, PhysicsVector3.UnitY, 0)], ragJoints.ToArray(), new(0, -2 * S, 0), inputs, count);
    }

    // Physics metadata port of HumanoidRagdollRecipe.Create, with identity root orientation.
    // No Session/pose binding dependency:15 bodies, mass63kg, Ball10+limitedHinge4,
    // identical local shape/mass/pose/anchor/axis/reference values and adjacent exclusions.
    private static void AddRagdoll(uint firstBody, uint firstJoint, PhysicsVector3 root, List<ContactBody> allBodies, List<JointDefinition> allJoints)
    {
        var leftArm = new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500);
        var rightArm = new PhysicsQuaternion(0, 0, -3_037_000_500, 3_037_000_500);
        var footRotation = new PhysicsQuaternion(3_037_000_500, 0, 0, 3_037_000_500);
        var bodies = new ContactBody[15]; var offsets = new PhysicsVector3[15];
        void Body(int index, long mass, RigidGeometry shape, PhysicsVector3 position, PhysicsVector3 offset, PhysicsQuaternion? rotation = null)
        {
            var q = rotation ?? PhysicsQuaternion.Identity; Require(q.TryNormalize(out q), "ragdoll-rotation");
            bodies[index] = RigidShapeMassProperties.CreateBody(firstBody + (uint)index, mass, shape, root + position, orientation: q.Canonicalize()); offsets[index] = offset;
        }
        Body(0, 10 * S, RigidGeometry.Box(new(S / 5, 3 * S / 20, S / 8)), default, default);
        Body(1, 14 * S, RigidGeometry.Capsule(S / 5, S / 10), new(0, 3 * S / 10, 0), new(0, -3 * S / 20, 0));
        Body(2, 4 * S, RigidGeometry.Sphere(7 * S / 40), new(0, 3 * S / 4, 0), new(0, -7 * S / 40, 0));
        foreach (bool left in new[] { true, false })
        {
            long side = left ? -1 : 1; var rotation = left ? leftArm : rightArm; int arm = left ? 3 : 6, leg = left ? 9 : 12;
            Body(arm, 3 * S, RigidGeometry.Capsule(S / 8, S / 8), new(side * 2 * S / 5, 9 * S / 20, 0), new(0, -S / 5, 0), rotation);
            Body(arm + 1, 2 * S, RigidGeometry.Capsule(S / 8, S / 10), new(side * 17 * S / 20, 9 * S / 20, 0), new(0, -9 * S / 40, 0), rotation);
            Body(arm + 2, S, RigidGeometry.Sphere(S / 8), new(side * 19 * S / 16, 9 * S / 20, 0), new(0, -S / 8, 0), rotation);
            Body(leg, 6 * S, RigidGeometry.Capsule(3 * S / 20, 3 * S / 20), new(side * 3 * S / 16, -3 * S / 8, 0), new(0, 11 * S / 40, 0));
            Body(leg + 1, 4 * S, RigidGeometry.Capsule(S / 8, 3 * S / 20), new(side * 3 * S / 16, -7 * S / 8, 0), new(0, 9 * S / 40, 0));
            Body(leg + 2, 3 * S / 2, RigidGeometry.Capsule(S / 8, S / 8), new(side * 3 * S / 16, -6 * S / 5, S / 8), new(0, -S / 8, -S / 10), footRotation);
        }
        int[] parents = [-1, 0, 1, 1, 3, 4, 1, 6, 7, 0, 9, 10, 0, 12, 13];
        for (int i = 1; i < bodies.Length; i++)
        {
            var a = bodies[parents[i]]; var b = bodies[i]; bool hinge = i is 4 or 7 or 10 or 13;
            var axis = i is 4 or 7 ? PhysicsVector3.UnitZ : PhysicsVector3.UnitX;
            var anchor = b.State.Position + b.State.Orientation.Rotate(offsets[i]);
            allJoints.Add(new(firstJoint + (uint)i - 1, hinge ? JointKind.Hinge : JointKind.BallSocket,
                a.State.Definition.Id, b.State.Definition.Id, a.State.Orientation.Conjugate().Rotate(anchor - a.State.Position), offsets[i],
                hinge ? a.State.Orientation.Conjugate().Rotate(axis) : default, hinge ? b.State.Orientation.Conjugate().Rotate(axis) : default,
                hinge ? a.State.Orientation.Conjugate().Rotate(PhysicsVector3.UnitY) : default, hinge ? b.State.Orientation.Conjugate().Rotate(PhysicsVector3.UnitY) : default,
                LowerAngleRaw: 0, UpperAngleRaw: hinge ? 3 * RigidJointSolver.PiRaw / 4 : 0, LimitEnabled: hinge));
        }
        allBodies.AddRange(bodies);
    }

    private static Quality Inspect(Fixture fixture, ContactBody[] bodies, int bodyCapacity = RigidContactWorld.MaximumBodies)
    {
        var connected = fixture.Joints.Select(j => (Math.Min(j.BodyA, j.BodyB), Math.Max(j.BodyA, j.BodyB))).ToHashSet();
        var contacts = bodyCapacity == RigidContactWorld.MaximumBodies
            ? new RigidContactWorld(bodies, fixture.Planes).Contacts.Where(c => !connected.Contains((Math.Min(c.BodyA, c.BodyB), Math.Max(c.BodyA, c.BodyB)))).ToArray()
            : new RigidContactWorld(bodies, fixture.Planes, default, false, bodyCapacity).ContactsExcluding(connected,
                contactCapacity: BatchedRigidWorld.MaximumContacts, candidateCapacity: BatchedRigidWorld.MaximumPairs);
        long penetration = contacts.Select(c => c.PenetrationRaw).DefaultIfEmpty().Max(), anchor = 0, axis = 0, limit = 0, angle = 0; uint worst = 0;
        var byId = bodies.ToDictionary(b => b.State.Definition.Id);
        foreach (var joint in fixture.Joints)
        {
            var a = byId[joint.BodyA]; var b = byId[joint.BodyB];
            long error = (b.State.Position + b.State.Orientation.Rotate(joint.LocalAnchorB) - a.State.Position - a.State.Orientation.Rotate(joint.LocalAnchorA)).LengthRaw();
            if (error > anchor) { anchor = error; worst = joint.Id; }
            if (joint.Kind == JointKind.Hinge)
            {
                axis = Math.Max(axis, (b.State.Orientation.Rotate(joint.LocalAxisB) - a.State.Orientation.Rotate(joint.LocalAxisA)).LengthRaw());
                var diagnostic = RigidJointSolver.Evaluate(joint, a, b);
                limit = Math.Max(limit, RigidJointSolver.LimitViolationRaw(joint, diagnostic.AngleRaw));
                angle = Math.Max(angle, Math.Abs(diagnostic.AngleRaw));
            }
        }
        return new(penetration, anchor, axis, limit, contacts.Length, worst, angle);
    }
    private static bool Within(Quality quality) => quality.Contact <= ContactCap && quality.Anchor <= JointCap && quality.Axis <= JointCap && quality.Limit <= JointCap;
    private static void WriteQuality(Utf8JsonWriter writer, Quality q)
    {
        writer.WriteNumber("freshContactMaxRaw", q.Contact); writer.WriteNumber("anchorMaxRaw", q.Anchor); writer.WriteNumber("axisVectorMaxRaw", q.Axis);
        writer.WriteNumber("limitViolationMaxRaw", q.Limit); writer.WriteNumber("freshContactCount", q.Contacts); writer.WriteNumber("worstAnchorJoint", q.JointId);
        writer.WriteNumber("maxAbsoluteHingeAngleRaw", q.AbsoluteHingeAngle);
    }
    private static void FixtureFields(Utf8JsonWriter writer, Fixture fixture)
    {
        writer.WriteString("fixture", fixture.Name); writer.WriteNumber("bodyCount", fixture.Bodies.Length); writer.WriteNumber("jointCount", fixture.Joints.Length);
        writer.WriteNumber("planeCount", fixture.Planes.Length); writer.WriteNumber("ragdollCount", fixture.Ragdolls); writer.WriteString("fixtureScope", "Sphere/Box/Capsule; gravity-2, friction0.5, restitution0; no sleep or motors; adjacent Joint pairs excluded, other self/cross-rig pairs enabled; public fixed impulse sequence.");
    }
    private static bool Verify(Utf8JsonWriter writer)
    {
        bool passed = true; writer.WriteStartArray("fixtures");
        foreach (string name in new[] { "ragdoll4", "ragdoll1", "dense64", "ball-pendulum", "hinge-limit", "rest-sphere-min", "rest-box-min" })
        {
            writer.WriteStartObject(); string? failure = null; int completed = 0, checks = 0, maxContacts = 0; Quality maxima = default;
            byte[]? final = null; var qualities = new List<Quality>();
            using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            try
            {
                var fixture = Make(name); FixtureFields(writer, fixture); var world = new World(fixture, true);
                var initial = world.Save(); trace.AppendData(SHA256.HashData(initial)); writer.WriteString("initialSaveSha256", Hash(initial));
                var copiedBodies = world.Batched.Bodies; copiedBodies[0] = default;
                var copiedContacts = world.Batched.Contacts; if (copiedContacts.Length > 0) copiedContacts[0] = default;
                var copiedJoints = world.Batched.Joints; if (copiedJoints.Length > 0) copiedJoints[0] = default;
                Require(initial.AsSpan().SequenceEqual(world.Save()), "copy-getter-owner-held"); checks++;
                Require(initial.AsSpan().SequenceEqual(World.Load(initial).Save()), "initial-codec-exact"); checks++;
                var expected = new byte[Ticks][];
                for (int tick = 0; tick < Ticks; tick++)
                {
                    world.Step(fixture.Inputs[tick]); var q = Inspect(fixture, world.Bodies); qualities.Add(q);
                    maxima = new(Math.Max(maxima.Contact, q.Contact), Math.Max(maxima.Anchor, q.Anchor), Math.Max(maxima.Axis, q.Axis), Math.Max(maxima.Limit, q.Limit), Math.Max(maxima.Contacts, q.Contacts), q.JointId, Math.Max(maxima.AbsoluteHingeAngle, q.AbsoluteHingeAngle));
                    Require(Within(q), name + "-new-quality-tick" + (tick + 1));
                    if (name.StartsWith("rest-", StringComparison.Ordinal)) Require(q.Contact <= S / 1024, "smallest-shape-rest-target-Sover1024");
                    completed++; maxContacts = Math.Max(maxContacts, q.Contacts);
                    expected[tick] = world.Save(); trace.AppendData(SHA256.HashData(expected[tick])); Require(world.Tick == tick + 1, "successful-tick-count"); checks++;
                    var stats = world.Batched.LastStatistics;
                    Require(stats.BodyCount == fixture.Bodies.Length && stats.Substeps == 4 && stats.VelocityIterations == 8, "actual-selected-solver-budget"); checks++;
                    Require(stats.ConstraintCount >= fixture.Joints.Length && stats.RowCount > 0, "actual-constraint-rows-used"); checks++;
                }
                Require(name is "ball-pendulum" or "hinge-limit" || maxContacts > 0, "gravity-floor-contact-observed"); checks++;
                if (name == "hinge-limit") { Require(maxima.AbsoluteHingeAngle >= S / 8 - JointCap, "hinge-reaches-configured-limit-neighbourhood"); checks++; }
                var resumed = World.Load(expected[15]);
                for (int tick = 16; tick < Ticks; tick++) { resumed.Step(fixture.Inputs[tick]); Require(expected[tick].AsSpan().SequenceEqual(resumed.Save()), "mid-load-exact-suffix"); checks++; }
                byte[] held = world.Save(); var fork = world.Fork(); Require(held.AsSpan().SequenceEqual(fork.Save()), "fork-initial-exact"); checks++;
                fork.Step([]); Require(held.AsSpan().SequenceEqual(world.Save()) && fork.Tick == world.Tick + 1, "fork-independent-owner"); checks++;
                final = world.Save(); var statistics = world.Batched.LastStatistics;
                writer.WriteNumber("actualConstraintCount", statistics.ConstraintCount); writer.WriteNumber("actualRowCount", statistics.RowCount);
            }
            catch (Exception error) { passed = false; failure = Error(error); }
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("completedTicks", completed); writer.WriteNumber("passedChecks", checks);
            writer.WriteString("initialAndCompletedTickSaveTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
            if (name.StartsWith("rest-", StringComparison.Ordinal)) writer.WriteNumber("restContactTargetRaw", S / 1024);
            WriteQuality(writer, maxima); if (final is not null) writer.WriteString("finalSaveSha256", Hash(final));
            writer.WriteStartArray("qualityTicks"); for (int i = 0; i < qualities.Count; i++) { writer.WriteStartObject(); writer.WriteNumber("tick", i + 1); WriteQuality(writer, qualities[i]); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("lateFailure");
        try
        {
            var edge = RigidShapeMassProperties.CreateBody(71, S, RigidGeometry.Sphere(S / 8), new(1024 * S - 3 * S / 512, 4 * S, 0), velocity: new(S, 0, 0));
            var support = RigidShapeMassProperties.CreateBody(101, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(0, S / 8 - S / 1024, 0));
            var world = new BatchedRigidWorld([edge, support], [new(Floor, PhysicsVector3.UnitY, 0)], [], default);
            byte[] held = world.Save(); var heldStatistics = world.LastStatistics; string? code = null;
            try { world.Step(); } catch (Exception error) { code = Error(error); }
            Require(code is not null && held.AsSpan().SequenceEqual(world.Save()) && world.Tick == 0 && world.LastStatistics == heldStatistics, "late-bound-failed-save-held");
            var reference = BatchedRigidWorld.Load(held); BodyImpulse[] repair = [new(71, new(-S, 0, 0), default)]; reference.Step(repair); world.Step(repair);
            Require(reference.Save().AsSpan().SequenceEqual(world.Save()), "late-bound-retry-exact");
            writer.WriteString("status", "passed"); writer.WriteString("observedFailure", code); writer.WriteString("retrySaveSha256", Hash(world.Save()));
        }
        catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteStartObject("snapshotBoundaries");
        try { SnapshotBoundaries(writer); writer.WriteString("status", "passed"); }
        catch (Exception error) { passed = false; writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); }
        writer.WriteEndObject(); writer.WriteString("scope", "Serial new backend only, fixed32Tick public fixtures and disturbances; metadata port of existing15-body/14-joint recipe without Session reference. Every Tick fresh final-pose contacts and anchor/axis/limit quality, exact same-backend Load suffix/Fork and failed-Step holding. Smallest Sphere/Box rest target1/1024m is additional and fixed before execution; experimental hardcap1/128m unchanged. No previous full suite, worker, render/ECS,512ragdoll or old-bit-equivalence claims."); return passed;
    }

    private static void SnapshotBoundaries(Utf8JsonWriter writer)
    {
        var empty = new BatchedRigidWorld([], [], [], default); byte[] bytes = empty.Save();
        Require(bytes.AsSpan().SequenceEqual(BatchedRigidWorld.Load(bytes).Save()), "empty-codec-exact");
        var loaded = BatchedRigidWorld.Load(bytes); empty.Step(); loaded.Step();
        Require(empty.Save().AsSpan().SequenceEqual(loaded.Save()), "empty-loaded-step-exact");
        var fixture = Make("rest-sphere-min"); var owner = new World(fixture, true); var initial = owner.Save();
        var detached = World.Load(initial); byte[] detachedBefore = detached.Save(); initial[0] ^= 1;
        Require(detachedBefore.AsSpan().SequenceEqual(detached.Save()), "snapshot-caller-bytes-not-retained");
        string? Reject(byte[] input) { try { BatchedRigidWorld.Load(input); return null; } catch (Exception error) { return Error(error); } }
        byte[] good = owner.Save(), badHash = (byte[])good.Clone(); badHash[^1] ^= 1;
        Require(Reject(badHash) == "BATCHED_SNAPSHOT_HASH", "snapshot-hash-reject");
        byte[] badCount = (byte[])good.Clone(); BinaryPrimitives.WriteInt32LittleEndian(badCount.AsSpan(140, 4), -1); Rehash(badCount);
        Require(Reject(badCount) == "BATCHED_SNAPSHOT_COUNT", "snapshot-negative-count-reject");
        byte[] badFlag = (byte[])good.Clone(); badFlag[296] = 2; Rehash(badFlag);
        Require(Reject(badFlag) == "BATCHED_SNAPSHOT_FLAG", "snapshot-noncanonical-flag-reject");
        byte[] trailing = new byte[good.Length + 1]; good.AsSpan(0, good.Length - 32).CopyTo(trailing); Rehash(trailing);
        Require(Reject(trailing) == "BATCHED_SNAPSHOT_TRAILING", "snapshot-rehashed-trailing-reject");
        var hinge = Make("hinge-limit"); var motor = hinge.Joints[0] with { MotorEnabled = true, MaximumMotorTorqueRaw = S };
        string? unsupported = null;
        try { _ = new BatchedRigidWorld(hinge.Bodies, hinge.Planes, [motor], hinge.Gravity); } catch (Exception error) { unsupported = Error(error); }
        Require(unsupported == "BATCHED_JOINT_UNSUPPORTED", "motor-profile-reject");
        Require(good.AsSpan().SequenceEqual(owner.Save()), "invalid-load-owner-held");
        var manyBodies = new List<ContactBody>(); var manyJoints = new List<JointDefinition>();
        for (int i = 0; i < 8; i++) AddRagdoll((uint)(i * 15 + 1), (uint)(i * 14 + 1), new(i * 4 * S, 27 * S / 20, 0), manyBodies, manyJoints);
        var many = new BatchedRigidWorld(manyBodies, [new(Floor, PhysicsVector3.UnitY, 0)], manyJoints, new(0, -2 * S, 0));
        byte[] manyBytes = many.Save(); var manyLoaded = BatchedRigidWorld.Load(manyBytes);
        Require(many.Bodies.Length == 120 && many.Joints.Length == 112 && manyLoaded.Bodies.Length == 120 && manyLoaded.Joints.Length == 112
            && manyBytes.AsSpan().SequenceEqual(manyLoaded.Save()) && many.Tick == 0 && manyLoaded.Tick == 0, "eight-ragdoll112-joint-capacity-codec-only");
        var changedSettings = new BatchedSolverSettings { Substeps = 2, VelocityIterations = 6, CorrectionFractionRaw = S / 8, SoftnessRaw = S / 512,
            MaximumRecoverySpeedRaw = S, FrictionRaw = S / 4, RestitutionRaw = S / 8 };
        var changed = new BatchedRigidWorld([], [], [], default, changedSettings); byte[] changedBytes = changed.Save();
        Require(BatchedRigidWorld.Load(changedBytes).Settings == changedSettings && changedBytes.AsSpan().SequenceEqual(BatchedRigidWorld.Load(changedBytes).Save())
            && !changedBytes.AsSpan().SequenceEqual(bytes), "changed-settings-codec-and-default-difference");
        writer.WriteNumber("capacityCodecBodies", 120); writer.WriteNumber("capacityCodecJoints", 112); writer.WriteNumber("capacityCodecSteps", 0);
        writer.WriteString("capacityCodecSaveSha256", Hash(manyBytes)); writer.WriteString("changedSettingsSaveSha256", Hash(changedBytes));
        writer.WriteNumber("emptyBytes", bytes.Length); writer.WriteNumber("passedChecks", 11);
    }
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32);

    private static bool Cost(Utf8JsonWriter writer)
    {
        bool newPassed = true, referencePassed = true; writer.WriteNumber("warmTicks", Warm); writer.WriteNumber("measuredTicks", Measured); writer.WriteStartArray("windows");
        foreach (string name in new[] { "ragdoll1", "ragdoll4", "dense64" })
        foreach (bool batched in new[] { false, true })
        {
            writer.WriteStartObject(); writer.WriteString("backend", batched ? "Batched" : "RigidDynamics-default"); string? failure = null;
            string phase = "setup"; int attemptedTick = 0;
            var samples = new List<Sample>(Measured);
            try
            {
                var fixture = Make(name); FixtureFields(writer, fixture); var world = new World(fixture, batched);
                phase = "warmup";
                for (int tick = 0; tick < Warm; tick++) { attemptedTick = tick + 1; world.Step(fixture.Inputs[tick]); }
                long allocation = GC.GetTotalAllocatedBytes(true); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long window = Stopwatch.GetTimestamp();
                phase = "measurement";
                for (int tick = Warm; tick < Ticks; tick++)
                {
                    attemptedTick = tick + 1;
                    long bytes = GC.GetTotalAllocatedBytes(false); int a = GC.CollectionCount(0), b = GC.CollectionCount(1), c = GC.CollectionCount(2); long clock = Stopwatch.GetTimestamp();
                    world.Step(fixture.Inputs[tick]); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                    samples.Add(new(elapsed, GC.GetTotalAllocatedBytes(false) - bytes, GC.CollectionCount(0) - a, GC.CollectionCount(1) - b, GC.CollectionCount(2) - c));
                }
                double duration = Stopwatch.GetElapsedTime(window).TotalMilliseconds; long allocated = GC.GetTotalAllocatedBytes(true) - allocation;
                int[] collections = [GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2];
                phase = "untimed-replay-quality";
                byte[] final = world.Save(); var replay = new World(fixture, batched); Quality maxima = default; int count = 0;
                for (int tick = 0; tick < Ticks; tick++)
                {
                    attemptedTick = tick + 1;
                    replay.Step(fixture.Inputs[tick]); if (tick < Warm) continue;
                    var q = Inspect(fixture, replay.Bodies); Require(Within(q), "cost-measured-tick-quality-in-untimed-exact-replay"); count++;
                    maxima = new(Math.Max(maxima.Contact, q.Contact), Math.Max(maxima.Anchor, q.Anchor), Math.Max(maxima.Axis, q.Axis), Math.Max(maxima.Limit, q.Limit), Math.Max(maxima.Contacts, q.Contacts), q.JointId, Math.Max(maxima.AbsoluteHingeAngle, q.AbsoluteHingeAngle));
                }
                Require(final.AsSpan().SequenceEqual(replay.Save()) && count == Measured, "cost-complete-same-backend-replay");
                var times = samples.Select(s => s.Milliseconds).Order().ToArray(); writer.WriteNumber("windowMilliseconds", duration); writer.WriteNumber("meanMilliseconds", times.Average());
                writer.WriteNumber("medianMilliseconds", times[(Measured - 1) / 2]); writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * Measured) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
                writer.WriteNumber("allThreadAllocatedBytes", allocated); writer.WriteNumber("allocatedBytesPerTick", (double)allocated / Measured);
                writer.WriteStartArray("collections"); foreach (int value in collections) writer.WriteNumberValue(value); writer.WriteEndArray();
                writer.WriteNumber("untimedMeasuredQualityTicks", count); WriteQuality(writer, maxima); writer.WriteString("finalSaveSha256", Hash(final));
                writer.WriteNumber("substeps", 4); writer.WriteNumber("velocityIterations", batched ? 8 : 12); writer.WriteNumber("positionIterationsUpperBound", batched ? 0 : 16);
            }
            catch (Exception error) { if (batched) newPassed = false; else referencePassed = false; failure = Error(error); }
            writer.WriteStartArray("ticks"); for (int i = 0; i < samples.Count; i++) { var sample = samples[i]; writer.WriteStartObject(); writer.WriteNumber("tick", Warm + i + 1); writer.WriteNumber("milliseconds", sample.Milliseconds); writer.WriteNumber("allocatedBytes", sample.Bytes); writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            if (failure is not null) { writer.WriteString("failurePhase", phase); writer.WriteNumber("failureTick", attemptedTick); }
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteBoolean("allNewCostCasesPassed", newPassed); writer.WriteBoolean("allReferenceCostCasesPassed", referencePassed);
        writer.WriteBoolean("comparisonComplete", newPassed && referencePassed);
        writer.WriteString("scope", "Top-level Cost status gates new backend3cells only; reference failures are preserved separately and comparisonComplete requires both sides. One old->new serial window each for1ragdoll/4ragdoll/dense64, warm16/measure16 naturalGC/JIT. RigidDynamics default4x12/position16 vs Batched default4x8/velocity-only: different numerical contracts, no bit comparison across backends. New Step includes its own fresh quality gate during timing; independent public final-pose quality for all16 measuredTicks runs in exact untimed replay. Physics Step plus fixed impulse submission only; clocks/all-threadGC bookkeeping; Save/getters/hash/JSON/oracle outside timing. Failed old cells never supply a speedup ratio.512ragdoll remains unmeasured."); return newPassed;
    }
}
