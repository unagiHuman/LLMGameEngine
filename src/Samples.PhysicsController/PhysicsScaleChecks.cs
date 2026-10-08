using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class PhysicsScaleChecks
{
    private const long S = Fix64.Scale;
    private const uint High = 0xf0000000;
    private static readonly List<string> checks = [];
    private static void Check(bool valid, string name)
    { if (!valid) throw new InvalidOperationException(name); checks.Add(name); }
    private static bool Refused(Action action, string? code = null)
    {
        try { action(); return false; }
        catch (RigidBodyException e) { return code is null || e.Code == code; }
        catch (EcsException e) { return code is null || e.Code == code; }
    }
    private static ContactBody Sphere(uint id, PhysicsVector3 position, bool fixedBody = false, PhysicsVector3 velocity = default)
        => RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Sphere(S / 8), position, velocity, isStatic: fixedBody);
    private static ContactBody[] Grid(int count, bool fixedBodies = false)
        => Enumerable.Range(0, count).Select(i => Sphere(High + (uint)i + 1,
            new((i % 16) * 2 * S, 8 * S, (i / 16) * 2 * S), fixedBodies)).ToArray();
    private static PhysicsEntityBinding[] Bindings(RigidDynamicsWorld world) => ControllerScene.Bindings(world);
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));

    public static int Run(string[] args)
    {
        checks.Clear(); string output = args.SkipWhile(a => a != "--output").Skip(1).First();
        if (Path.Exists(output)) throw new ArgumentException("new output required"); Directory.CreateDirectory(output); string? failure = null;
        try
        {
            if (args.Contains("--resume-physics-scale", StringComparer.Ordinal))
            {
                string input = args.SkipWhile(a => a != "--resume-physics-scale").Skip(1).First();
                var owner = MutableRigidSession.Load(File.ReadAllBytes(input));
                Check(owner.ScaleProfile == RigidWorldScaleProfile.Test256 && owner.PendingCount == 1, "scale-restart-profile-and-owned-pending");
                for (int i = 0; i < 8; i++) owner.Step();
                File.WriteAllBytes(Path.Combine(output, "resumed.state"), owner.Save());
                Check(owner.PendingCount == 0 && owner.Get(ControllerScene.Entity(High + 99)).Id.IsValid, "scale-restart-applies-owned-create");
            }
            else
            {
                checks.AddRange(PhysicsPreparationChecks.Run()); Capacity(); FullState(output); SessionBoundary();
            }
        }
        catch (Exception e) { failure = e.ToString(); }
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteNumber("processId", Environment.ProcessId);
            writer.WriteNumber("checks", checks.Count); writer.WriteStartArray("results"); foreach (var name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteString("scope", "Test256 opt-in, flat complete state, old64 bytes/limits, current Entity256 owner, pending/restart, atomic rejection; focused Windows CoreCLR.");
            writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine($"Physics scale: {checks.Count} checks; {failure ?? "passed"}");
        return failure is null ? 0 : 1;
    }

    private static void Capacity()
    {
        var sixtyFour = Grid(64); var old = new RigidDynamicsWorld(sixtyFour); var original = old.Save();
        Check(!old.ScaleProfileEnabled && original.AsSpan(0, 8).SequenceEqual("PHYSHAP2"u8)
            && RigidDynamicsWorld.Load(original).Save().AsSpan().SequenceEqual(original)
            && Refused(() => new RigidDynamicsWorld(Grid(65)), "CONTACT_COUNT"), "scale-old64-format-and-65body-rejection-retained");
        var bodies = Grid(256); var world = new RigidDynamicsWorld(bodies, scaleProfile: RigidWorldScaleProfile.Test256);
        var bytes = world.Save(); var restored = RigidDynamicsWorld.Load(bytes);
        Check(restored.BodyCapacity == 256 && restored.ColliderCapacity == 288 && restored.Bodies.Length == 256
            && bytes.AsSpan(0, 8).SequenceEqual("PHYSCL31"u8) && restored.Save().AsSpan().SequenceEqual(bytes), "scale-256-high-ids-flat-canonical");
        var hits = world.Queries.OverlapAll(RigidQueryShape.Sphere(bodies[255].State.Position, Fix64.FromRaw(S / 8)));
        Check(hits.Length == 1 && hits[0].TargetId == High + 256, "scale-query-high-id-after-index64");
        world.Step(bodies.Select(b => new BodyWrench(b.State.Definition.Id, default, default)));
        Check(world.Tick == 1 && world.Bodies.SequenceEqual(bodies), "scale-256-force-inputs-one-exact-free-tick");
        var before = world.Save();
        Check(Refused(() => world.Step(Enumerable.Range(0, 257).Select(i => new BodyWrench((uint)i + 1, default, default))), "DYNAMICS_INPUT_COUNT")
            && before.AsSpan().SequenceEqual(world.Save()) && Refused(() => new RigidDynamicsWorld(Grid(257), scaleProfile: RigidWorldScaleProfile.Test256), "CONTACT_COUNT"),
            "scale-257-body-input-rejection-preserves-all-state");
        Check(Refused(() => world.WithBodyChanges([new(Sphere(High + 300, new(-2 * S, 8 * S, 0)))], []), "TOPOLOGY_BODY_COUNT")
            && before.AsSpan().SequenceEqual(world.Save()), "scale-overlimit-topology-is-atomic");
        var continuous = new RigidDynamicsWorld(bodies, continuousBodies: bodies.Select(b => b.State.Definition.Id), scaleProfile: RigidWorldScaleProfile.Test256);
        Check(RigidDynamicsWorld.Load(continuous.Save()).ContinuousBodies.Length == 256, "scale-256-continuous-body-list-roundtrip");
        var kineticBodies = Grid(256, true).Select(b => RigidShapeMassProperties.CreateKinematicBody(b.State.Definition.Id, S, b.Geometry!, b.State.Position)).ToArray();
        var kinetic = new RigidDynamicsWorld(kineticBodies, kinematicBodies: kineticBodies.Select(b => b.State.Definition.Id), scaleProfile: RigidWorldScaleProfile.Test256);
        kinetic.SetKinematicTargets(kineticBodies.Select(b => new KinematicTarget(b.State.Definition.Id, b.State.Position + new PhysicsVector3(S / 64, 0, 0), b.State.Orientation)));
        var kineticResume = RigidDynamicsWorld.Load(kinetic.Save()); kinetic.Step(); kineticResume.Step();
        Check(kinetic.PendingKinematicTargets.Length == 0 && kinetic.Bodies[255].State.Position.XRaw == kineticBodies[255].State.Position.XRaw + S / 64
            && kinetic.Save().AsSpan().SequenceEqual(kineticResume.Save()), "scale-256-kinematic-targets-consumed-once-exact");

        var legacyConfig = new RigidCollisionConfiguration();
        var sparse = new RigidDynamicsWorld([bodies[0]], collision: legacyConfig, scaleProfile: RigidWorldScaleProfile.Test256);
        var sparseBytes = sparse.Save(); var sparseResume = RigidDynamicsWorld.Load(sparseBytes);
        Check(sparseResume.CollisionConfiguration!.ScaleProfile is null && sparseResume.CollisionConfiguration.ColliderCapacity == 96
            && sparseBytes.AsSpan().SequenceEqual(sparseResume.Save()), "scale-preserves-null-collision-authoring-capacity");
        var expanded = new RigidDynamicsWorld([bodies[0]], collision: new(scaleProfile: RigidWorldScaleProfile.Test256), scaleProfile: RigidWorldScaleProfile.Test256);
        Check(Refused(() => sparse.Restore(expanded.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY") && sparseBytes.AsSpan().SequenceEqual(sparse.Save()), "scale-restore-refuses-changed-collision-capacity");
        var triggerBodies = Enumerable.Range(0, 100).Select(i => Sphere(High + (uint)i + 1, new(0, 4 * S, 0), true)).ToArray();
        var filters = triggerBodies.Select(b => new ColliderCollisionFilter(b.State.Definition.Id, 1, uint.MaxValue, true)).ToArray();
        var grip = new PhysicsMaterial(S / 2, S / 4);
        var triggered = new RigidDynamicsWorld(triggerBodies, collision: new(filters, scaleProfile: RigidWorldScaleProfile.Test256),
            materials: triggerBodies.Select(b => new ColliderMaterialBinding(b.State.Definition.Id, grip)), scaleProfile: RigidWorldScaleProfile.Test256);
        triggered.Step(); var triggerResume = RigidDynamicsWorld.Load(triggered.Save());
        Check(triggerResume.MaterialBindings.Length == 100 && triggerResume.CollisionConfiguration!.Filters.Length == 100
            && triggerResume.TriggerPairs.Length == 4950 && triggered.Save().AsSpan().SequenceEqual(triggerResume.Save()), "scale-filter-material100-trigger4950-full-roundtrip");
        var corrupt = (byte[])bytes.Clone(); corrupt[60] ^= 1;
        Check(Refused(() => world.Restore(corrupt), "WORLD_SCALE_SNAPSHOT_HASH") && before.AsSpan().SequenceEqual(world.Save()), "scale-hash-rejection-keeps-all-state");
        var badProfile = (byte[])bytes.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(badProfile.AsSpan(44), 99); Rehash(badProfile);
        var badCount = (byte[])bytes.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(badCount.AsSpan(101), 257); Rehash(badCount);
        Check(Refused(() => RigidDynamicsWorld.Load(badProfile), "WORLD_SCALE_PROFILE")
            && Refused(() => RigidDynamicsWorld.Load(badCount), "DYNAMICS_SNAPSHOT_COUNT") && before.AsSpan().SequenceEqual(world.Save()), "scale-authenticated-invalid-profile-and-overlimit-count-refused");

        var actor = RigidShapeMassProperties.CreateKinematicBody(1, S, RigidGeometry.Capsule(S / 8, S / 4), new(0, S, 0));
        var controllerWorld = new RigidDynamicsWorld([actor], kinematicBodies: [1], contactManifoldCcd: true, scaleProfile: RigidWorldScaleProfile.Test256);
        Check(Refused(() => new CapsuleControllerWorld(controllerWorld, new(1)), "CONTROLLER_WORLD_SCALE_UNSUPPORTED")
            && Refused(() => new DynamicCapsuleControllerWorld(controllerWorld, new(1)), "CONTROLLER_WORLD_SCALE_UNSUPPORTED")
            && Refused(() => new JointCapsuleControllerWorld(controllerWorld, new(1)), "CONTROLLER_WORLD_SCALE_UNSUPPORTED")
            && Refused(() => CoupledCapsuleControllers.ValidateProfile(controllerWorld, [new(1)]), "CONTROLLER_WORLD_SCALE_UNSUPPORTED"), "scale-old-controller-wrappers-explicitly-refused");
        var stabilized = new RigidDynamicsWorld([Sphere(1, new(0, S, 0))], contactManifoldCcd: true, scaleProfile: RigidWorldScaleProfile.Test256).WithStabilizationV19();
        Check(RigidDynamicsWorld.Load(stabilized.Save()).StabilizationV19Enabled, "scale-stabilization-opt-in-retained");
    }

    private static void FullState(string output)
    {
        var grip = new PhysicsMaterial(S / 2, S / 4);
        var spring = new JointDefinition(100, JointKind.Spring, High + 2, High + 3, default, default, default, default, default, default)
            { Advanced = JointAdvancedSettings.Spring(S, 8 * S, S, 16 * S) };
        var kin = RigidShapeMassProperties.CreateKinematicBody(High + 4, S, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(10 * S, 4 * S, 0));
        var bodies = new[] { Sphere(High + 1, new(0, S / 8, 0), velocity: new(2 * S, 0, 0)),
            Sphere(High + 2, new(4 * S, 4 * S, 0), true), Sphere(High + 3, new(6 * S, 4 * S, 0)), kin,
            Sphere(High + 5, new(12 * S, 4 * S, 0), true), Sphere(High + 6, new(12 * S, 4 * S, 0), true),
            Sphere(High + 7, new(14 * S, S / 8, 0)) };
        uint planeId = High + 1000, meshId = High + 1001;
        var mesh = RigidStaticMesh.Cook([new(1, new(20 * S, 0, 0), new(20 * S, 0, 2 * S), new(22 * S, 0, 0))]);
        var world = new RigidDynamicsWorld(bodies, [new(planeId, PhysicsVector3.UnitY, 0)], new(new(0, -2 * S, 0), 0, S / 2, true),
            joints: [spring], continuousBodies: [High + 1], sleep: new(), meshes: [new(meshId, mesh, default)],
            collision: new([new(High + 5, 1, uint.MaxValue, true), new(High + 6, 1, uint.MaxValue, true)], [new(High + 2, High + 7)], RigidWorldScaleProfile.Test256),
            kinematicBodies: [High + 4], contactManifoldCcd: true, materials: [new(High + 1, grip), new(planeId, grip)], jointTypes: true,
            scaleProfile: RigidWorldScaleProfile.Test256);
        var owner = new MutableRigidSession(world, Bindings(world), authoringTopology: true);
        for (int i = 0; i < 4; i++) owner.Step();
        world = owner.Physics;
        Check(world.ContactCache.Any(c => c.NormalImpulseRaw > 0) && world.JointStates[0].Advanced.DriveLinearImpulse != default
            && world.TriggerPairs.Length == 1 && world.SleepStates.Single(s => s.BodyId == High + 7).QuietTicks > 0, "scale-fullstate-nonempty-contact-joint-trigger-activity");
        owner.SetKinematicTargets([new(High + 4, world.Bodies.Single(b => b.State.Definition.Id == High + 4).State.Position + new PhysicsVector3(S / 64, 0, 0), PhysicsQuaternion.Identity)]);
        world = owner.Physics; var bytes = world.Save(); var restored = RigidDynamicsWorld.Load(bytes);
        Check(bytes.AsSpan().SequenceEqual(restored.Save()) && restored.MaterialProfileEnabled && restored.JointTypesProfileEnabled
            && restored.ContactManifoldCcdProfile && restored.Meshes.Length == 1 && restored.CollisionConfiguration!.DisabledPairs.Length == 1
            && restored.PendingKinematicTargets.Length == 1, "scale-flat-all-persistent-facets-and-pending-target");
        var untouched = world.Save(); var definitionBody = world.Bodies.Single(b => b.State.Definition.Id == High + 1);
        var definition = new RigidPrimitiveDefinition((RigidGeometryKind)definitionBody.State.Definition.Shape,
            definitionBody.State.Definition.Dimensions, definitionBody.State.Definition.MassRaw);
        Check(world.WithBodyDefinitionChanges([new(High + 1, definition, definition)]).World.Save().AsSpan().SequenceEqual(untouched)
            && world.WithMaterialChanges([new(High + 1, grip, grip)]).Save().AsSpan().SequenceEqual(untouched)
            && world.WithJointDefinitionChanges([new(spring.Id, spring, spring)]).Save().AsSpan().SequenceEqual(untouched), "scale-noop-body-material-joint-cas-retains-full-warm-state");
        var changed = world.WithBodyDefinitionChanges([new(High + 1, definition, definition with { MassRaw = 2 * S })]).World;
        Check(changed.ScaleProfile == RigidWorldScaleProfile.Test256 && changed.ContactCache.All(c => c.BodyA != High + 1 && c.BodyB != High + 1)
            && changed.JointStates.SequenceEqual(world.JointStates) && changed.PendingKinematicTargets.SequenceEqual(world.PendingKinematicTargets)
            && untouched.AsSpan().SequenceEqual(world.Save()), "scale-real-body-cas-keeps-profile-and-unrelated-warm-state");
        owner.QueueCreateBody(new(ControllerScene.Entity(High + 99), "scale-owned", []), new(Sphere(High + 99, new(-8 * S, 6 * S, 0))));
        var checkpoint = owner.Save(); var resumed = MutableRigidSession.Load(checkpoint);
        Check(checkpoint.AsSpan(0, 8).SequenceEqual("RIGSES31"u8) && resumed.PendingCount == 1
            && resumed.Save().AsSpan().SequenceEqual(checkpoint) && resumed.JointBindings[0].Handle == owner.JointBindings[0].Handle, "scale-session-fullstate-owned-pending-canonical");
        File.WriteAllBytes(Path.Combine(output, "scale-warm.state"), checkpoint);
        for (int i = 0; i < 8; i++) { owner.Step(); resumed.Step(); }
        Check(owner.Save().AsSpan().SequenceEqual(resumed.Save()) && owner.Physics.Bodies.Length == bodies.Length + 1
            && owner.ScaleProfile == RigidWorldScaleProfile.Test256, "scale-eight-tick-owned-create-warm-resume-exact");
        File.WriteAllBytes(Path.Combine(output, "scale-final.state"), owner.Save());
        resumed.Restore(checkpoint);
        Check(resumed.PendingCount == 1 && resumed.Save().AsSpan().SequenceEqual(checkpoint), "scale-session-restore-full-pending-and-lineage");
    }

    private static void SessionBoundary()
    {
        var bodies = Grid(255, true); uint planeId = High + 1000;
        var world = new RigidDynamicsWorld(bodies, [new(planeId, PhysicsVector3.UnitY, 0)], scaleProfile: RigidWorldScaleProfile.Test256);
        var owner = new MutableRigidSession(world, Bindings(world), authoringTopology: true);
        Check(owner.Entities.Length == 256 && owner.ScaleProfile == RigidWorldScaleProfile.Test256, "scale-session-255body-plus-plane-current-entity256");
        var view = owner.PhysicsQueries; var highOwner = view.Owner(ControllerScene.Entity(High + 255));
        var hit = view.OverlapAll(RigidQueryShape.Sphere(bodies[254].State.Position, Fix64.FromRaw(S / 8)));
        Check(hit.Length == 1 && hit[0].Owner == highOwner && hit[0].TargetId == High + 255, "scale-entity-query-high-collider-full-handle");
        owner.QueueCreateBody(new(ControllerScene.Entity(High + 300), "entity-overlimit", []), new(Sphere(High + 300, new(-2 * S, 8 * S, 0), true)));
        var failedBefore = owner.Save();
        Check(Refused(() => owner.Step(), "ECS_ENTITY_COUNT") && failedBefore.AsSpan().SequenceEqual(owner.Save()) && owner.PendingCount == 1,
            "scale-entity257-step-rejection-keeps-pending-and-authority");
        owner.ClearPending();
        var handle = owner.Get(ControllerScene.Entity(High + 255)).Handle; owner.QueueDestroy(handle);
        owner.QueueCreateBody(new(ControllerScene.Entity(High + 300), "entity-replacement", []), new(Sphere(High + 300, new(-2 * S, 8 * S, 0), true)));
        var pending = owner.Save(); var resumed = MutableRigidSession.Load(pending); owner.Step(); resumed.Step();
        Check(owner.Entities.Length == 256 && owner.Physics.Bodies.Length == 255 && owner.Get(ControllerScene.Entity(High + 300)).Handle != handle
            && owner.Save().AsSpan().SequenceEqual(resumed.Save()), "scale-fifo-destroy-create-generation-profile-retained");
        var all = new RigidDynamicsWorld(Grid(256, true), [new(planeId, PhysicsVector3.UnitY, 0)], scaleProfile: RigidWorldScaleProfile.Test256);
        Check(Refused(() => new MutableRigidSession(all, Bindings(all)), "MUTABLE_SCALE_ENTITY_COUNT"), "scale-session-constructor-rejects-257-collider-owners");
    }
}
