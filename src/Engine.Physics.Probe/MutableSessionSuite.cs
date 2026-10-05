using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

internal static partial class Program
{
    private static string MutableTriggerText(IEnumerable<TriggerEvent> events) => string.Join(';', events.Select(e =>
        I(e.Tick) + "," + e.Pair.ColliderA + "," + e.Pair.ColliderB + "," + (uint)e.Kind));

    private static void MutableWorldRecord(string name, RigidDynamicsWorld world, IEnumerable<TriggerEvent>? events = null)
    {
        byte[] bytes = world.Save();
        Payload.Add("mutable-world\t" + name + "\t" + I(world.Tick) + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes))
            + "\t" + Convert.ToBase64String(bytes) + "\t" + MutableTriggerText(events ?? []));
        Check(name + "-complete-self-save", bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()));
    }

    private static void MutableWorldReject(string name, RigidDynamicsWorld world, Action action, string? expected = null)
    {
        byte[] before = world.Save(); string code = "none";
        try { action(); }
        catch (RigidBodyException e) { code = e.Code; }
        catch (InvalidOperationException e) when (e.Message == "mutable-fixture-enumeration") { code = e.Message; }
        Check(name + "-rejected", code != "none" && (expected is null || code == expected));
        Check(name + "-entire-source-world-held", before.AsSpan().SequenceEqual(world.Save()));
        Payload.Add("mutable-world-reject\t" + name + "\t" + code + "\t" + Convert.ToHexStringLower(SHA256.HashData(before)));
    }

    private static IEnumerable<BodyTopologyAddition> MutableThrowingAdditions()
    {
        yield return new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0)));
        throw new InvalidOperationException("mutable-fixture-enumeration");
    }

    private static IEnumerable<uint> MutableThrowingRemovals()
    {
        yield return 1;
        throw new InvalidOperationException("mutable-fixture-enumeration");
    }

    private static void MutableWorldSuite()
    {
        // The populated legacy fixture owns nonzero persistent contact and motor
        // accumulators. A distant new body must not reset either accumulator.
        var source = DynamicsCheckpoint(); _ = source.Step();
        Check("mutable-preservation-warm-setup", source.ContactCache.Length > 0 && source.JointStates.Any(s => s.MotorImpulseRaw != 0));
        byte[] original = source.Save();
        var noChange = source.WithBodyChanges([], []);
        Check("mutable-noop-entire-save-and-events", original.AsSpan().SequenceEqual(noChange.World.Save()) && noChange.TriggerEvents.Length == 0);
        var added = source.WithBodyChanges([new(new ContactBody(GBody(60, RigidShape.Sphere, new(S / 8, 0, 0), new(60 * S, S, 0))))], []);
        Check("mutable-add-preserves-existing-raw-bodies", added.World.Bodies.Where(b => b.State.Definition.Id != 60).SequenceEqual(source.Bodies));
        Check("mutable-add-preserves-warm-and-joint-raw", added.World.ContactCache.SequenceEqual(source.ContactCache)
            && added.World.JointStates.SequenceEqual(source.JointStates) && added.World.Tick == source.Tick);
        Check("mutable-add-source-owner-isolated", original.AsSpan().SequenceEqual(source.Save()));
        MutableWorldRecord("mutable-add-warm-joint", added.World, added.TriggerEvents);
        var removed = added.World.WithBodyChanges([], [1]);
        Check("mutable-remove-contact-body-clears-its-cache", removed.World.ContactCache.All(p => p.BodyA != 1 && p.BodyB != 1)
            && !removed.World.Bodies.Any(b => b.State.Definition.Id == 1));
        Check("mutable-remove-preserves-unrelated-joint", removed.World.Joints.SequenceEqual(source.Joints)
            && removed.World.JointStates.SequenceEqual(source.JointStates) && removed.World.Tick == source.Tick);
        MutableWorldRecord("mutable-remove-warm-body", removed.World, removed.TriggerEvents);

        var addition = new BodyTopologyAddition(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0)));
        var withGeometry = source.WithBodyChanges([addition], []);
        var withoutGeometry = withGeometry.World.WithBodyChanges([], [60]);
        Check("mutable-geometry-profile-roundtrip-old-save-exact", original.AsSpan().SequenceEqual(withoutGeometry.World.Save()));
        MutableWorldReject("mutable-add-existing-id", source, () => source.WithBodyChanges([new(source.Bodies[0])], []));
        MutableWorldReject("mutable-duplicate-additions", source, () => source.WithBodyChanges([addition, addition], []));
        MutableWorldReject("mutable-unknown-removal", source, () => source.WithBodyChanges([], [999]));
        MutableWorldReject("mutable-duplicate-removals", source, () => source.WithBodyChanges([], [1, 1]));
        MutableWorldReject("mutable-attached-joint-removal", source, () => source.WithBodyChanges([], [21]));
        MutableWorldReject("mutable-fixed-plane-removal", source, () => source.WithBodyChanges([], [10]));
        MutableWorldReject("mutable-same-batch-id-reuse", source, () => source.WithBodyChanges([new(source.Bodies[0])], [1]), "TOPOLOGY_ID_REUSE");
        MutableWorldReject("mutable-enumeration-failure", source, () => source.WithBodyChanges(MutableThrowingAdditions(), []), "mutable-fixture-enumeration");
        MutableWorldReject("mutable-removal-enumeration-failure", source, () => source.WithBodyChanges([], MutableThrowingRemovals()), "mutable-fixture-enumeration");
        var bad = ShapeBody(61, RigidGeometry.Sphere(S / 8), new(61 * S, S, 0));
        bad = bad with { State = bad.State with { Definition = bad.State.Definition with { MassRaw = 0 } } };
        MutableWorldReject("mutable-valid-add-then-invalid-body", source, () => source.WithBodyChanges([addition, new(bad)], []));
        MutableWorldReject("mutable-remove-then-invalid-body", source, () => source.WithBodyChanges([new(bad)], [1]));
        MutableWorldReject("mutable-filter-body-id-mismatch", source, () => source.WithBodyChanges([addition with { Filter = new(61, 1, uint.MaxValue) }], []));
        MutableWorldReject("mutable-bounded-enumeration-count", source, () => source.WithBodyChanges(Enumerable.Repeat(addition, int.MaxValue), []), "TOPOLOGY_BATCH_COUNT");
        MutableWorldReject("mutable-created-static-body-ccd-rejected", source, () => source.WithBodyChanges(
            [new(addition.Body with { IsStatic = true }, Continuous: true)], []), "DYNAMICS_CCD_BODY");
        var full = new RigidDynamicsWorld(Enumerable.Range(1, 64).Select(id => ShapeBody((uint)id, RigidGeometry.Sphere(S / 8), new(id * 2 * S, S, 0))));
        MutableWorldReject("mutable-body-capacity-before-publish", full, () => full.WithBodyChanges(
            [new(ShapeBody(65, RigidGeometry.Sphere(S / 8), new(130 * S, S, 0)))], []), "TOPOLOGY_BODY_COUNT");
        var mesh = new RigidDynamicsWorld([ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, S, 0))], meshes: [new(100, MeshFloor(), default)]);
        MutableWorldReject("mutable-fixed-mesh-removal", mesh, () => mesh.WithBodyChanges([], [100]), "TOPOLOGY_FIXED_COLLIDER");
        var last = new RigidDynamicsWorld([ShapeBody(1, RigidGeometry.Sphere(S / 8))]);
        MutableWorldReject("mutable-last-body-preserves-nested-save", last, () => last.WithBodyChanges([], [1]), "TOPOLOGY_EMPTY_BODY");

        MutableTriggerTopologyChecks(); MutableSleepTopologyChecks(); MutableKinematicTopologyChecks(); MutableCcdTopologyChecks();
    }

    private static void MutableTriggerTopologyChecks()
    {
        var actor = ShapeBody(1, RigidGeometry.Sphere(S / 8));
        var trigger = ShapeBody(100, RigidGeometry.Box(new(S / 2, S / 2, S / 2)), isStatic: true);
        var source = new RigidDynamicsWorld([actor, trigger], collision: new([new(100, 1, uint.MaxValue, true)]));
        var initial = source.Step();
        Check("mutable-trigger-overlap-setup", initial.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(1, new(1, 100), TriggerEventKind.Enter) }));
        var removed = source.WithBodyChanges([], [1]);
        Check("mutable-trigger-delete-exit-current-tick", removed.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(1, new(1, 100), TriggerEventKind.Exit) })
            && removed.World.TriggerPairs.Length == 0 && removed.World.Tick == 1);
        MutableWorldRecord("mutable-trigger-delete", removed.World, removed.TriggerEvents);
        var readded = removed.World.WithBodyChanges([new(actor)], []);
        Check("mutable-trigger-same-id-new-batch-enter", readded.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(1, new(1, 100), TriggerEventKind.Enter) })
            && readded.World.TriggerPairs.SequenceEqual(new[] { new TriggerPair(1, 100) }));
        MutableWorldRecord("mutable-trigger-new-incarnation", readded.World, readded.TriggerEvents);
        var next = readded.World.Step();
        Check("mutable-trigger-next-tick-stay-single", next.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(2, new(1, 100), TriggerEventKind.Stay) }));
        var addedTrigger = removed.World.WithBodyChanges([new(actor, Filter: new(1, 1, uint.MaxValue, true))], []);
        Check("mutable-created-trigger-filter-owned", addedTrigger.World.CollisionConfiguration!.Filters.Any(f => f == new ColliderCollisionFilter(1, 1, uint.MaxValue, true)));
        var cleared = addedTrigger.World.WithBodyChanges([], [1]);
        Check("mutable-deleted-filter-and-pairs-removed", cleared.World.CollisionConfiguration!.Filters.All(f => f.Id != 1)
            && cleared.World.CollisionConfiguration.DisabledPairs.All(p => p.ColliderA != 1 && p.ColliderB != 1) && cleared.World.TriggerPairs.Length == 0);
        MutableWorldRecord("mutable-trigger-filter-cleared", cleared.World, cleared.TriggerEvents);
    }

    private static void MutableSleepTopologyChecks()
    {
        var world = ActivityFixture(); for (int i = 0; i < 20; i++) _ = world.Step();
        Check("mutable-sleep-original-setup", world.SleepStates.All(s => s.IsSleeping));
        byte[] original = world.Save();
        var awake = world.WithBodyChanges([new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0)))], []);
        Check("mutable-topology-global-wake-zero-counters", awake.World.SleepStates.All(s => !s.IsSleeping && s.QuietTicks == 0));
        Check("mutable-sleep-surviving-pose-unchanged", awake.World.Bodies.Where(b => b.State.Definition.Id != 60).SequenceEqual(world.Bodies));
        Check("mutable-sleep-source-preserved", original.AsSpan().SequenceEqual(world.Save()));
        MutableWorldRecord("mutable-sleep-wake", awake.World, awake.TriggerEvents);
    }

    private static void MutableKinematicTopologyChecks()
    {
        var world = KinematicResumeFixture(); _ = world.Step(); KinematicQueueResume(world);
        var survivingTarget = world.PendingKinematicTargets.Single(t => t.BodyId == 101); byte[] original = world.Save();
        var removed = world.WithBodyChanges([], [100]);
        Check("mutable-kinematic-pending-survivor-kept", removed.World.PendingKinematicTargets.SequenceEqual(new[] { survivingTarget })
            && removed.World.KinematicBodies.SequenceEqual(new uint[] { 101 }));
        Check("mutable-kinematic-source-full-pending-held", original.AsSpan().SequenceEqual(world.Save()));
        Check("mutable-kinematic-joint-cache-preserved", world.JointStates.SequenceEqual(removed.World.JointStates));
        MutableWorldRecord("mutable-kinematic-removal-pending", removed.World, removed.TriggerEvents);
        _ = removed.World.Step();
        Check("mutable-kinematic-retained-target-executes", removed.World.Bodies.Single(b => b.State.Definition.Id == 101).State.Position == survivingTarget.Position
            && removed.World.PendingKinematicTargets.Length == 0);
    }

    private static void MutableCcdTopologyChecks()
    {
        var wall = ShapeBody(100, RigidGeometry.Box(new(S / 8, S / 2, S / 2)), new(0, S, 0), isStatic: true);
        var source = new RigidDynamicsWorld([wall]); _ = source.Step();
        var capsule = ShapeBody(1, RigidGeometry.Capsule(S / 8, S / 4), new(-S / 2, S, 0), velocity: new(32 * S, 0, 0));
        var created = source.WithBodyChanges([new(capsule, Continuous: true)], []);
        Check("mutable-new-capsule-ccd-registered", created.World.ContinuousBodies.SequenceEqual(new uint[] { 1 }) && created.World.Tick == source.Tick);
        MutableWorldRecord("mutable-new-capsule-ccd", created.World, created.TriggerEvents);
        var impact = created.World.Step();
        Check("mutable-new-capsule-ccd-analytic-wall-limit", impact.ContinuousImpactCount > 0
            && created.World.Bodies.Single(b => b.State.Definition.Id == 1).State.Position.XRaw <= -S / 4 + 4096);
        var removed = created.World.WithBodyChanges([], [1]);
        Check("mutable-delete-ccd-id-and-contact-cache", removed.World.ContinuousBodies.Length == 0
            && removed.World.ContactCache.All(p => p.BodyA != 1 && p.BodyB != 1));
        MutableWorldRecord("mutable-capsule-ccd-removed", removed.World, removed.TriggerEvents);
    }

    private static EntityId MutableEntity(uint ordinal) => EntityId.Parse("73000000-0000-4000-8000-" + ordinal.ToString("x12", System.Globalization.CultureInfo.InvariantCulture));

    private static MutableRigidSession MutableFixture(IEnumerable<EcsSystemDefinition>? systems = null)
    {
        var sphere = RigidGeometry.Sphere(S / 8);
        var world = new RigidDynamicsWorld([ShapeBody(1, sphere, new(0, S / 8, 0)), ShapeBody(2, sphere, new(3 * S, S / 8, 0)),
            ShapeBody(100, RigidGeometry.Box(new(S / 2, S / 2, S / 2)), new(0, S / 4, 0), isStatic: true)],
            [new(200, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true), continuousBodies: [1],
            sleep: new(QuietTicks: 8), collision: new([new(100, 1, uint.MaxValue, true)]));
        return new(world, new uint[] { 1, 2, 100, 200 }.Select(id => new PhysicsEntityBinding(MutableEntity(id), id)), EcsSchemas(), seed: 41, systems: systems);
    }

    private static string MutableSessionCode(Action action)
    {
        try { action(); return "none"; }
        catch (RigidBodyException e) { return e.Code; }
        catch (EcsException e) { return e.Code; }
        catch (InvalidOperationException e) when (e.Message == "mutable-fixture-enumeration") { return e.Message; }
    }

    private static void MutableSessionHold(string name, MutableRigidSession session, Action action, string? expected = null)
    {
        byte[] before = session.Save(); string code = MutableSessionCode(action);
        Check(name + "-rejected", code != "none" && (expected is null || code == expected));
        Check(name + "-all-ecs-physics-rng-pending-held", before.AsSpan().SequenceEqual(session.Save()));
        Payload.Add("mutable-session-reject\t" + name + "\t" + code + "\t" + Convert.ToHexStringLower(SHA256.HashData(before)));
    }

    private static EcsEntityHandle MutableHandle(MutableRigidSession session, uint collider)
    {
        var binding = session.PhysicsBindings.Single(b => b.ColliderId == collider);
        if (!session.TryGetHandle(binding.EntityId, out var handle)) throw new InvalidOperationException("missing mutable fixture binding");
        return handle;
    }

    private static void MutableMirrorChecks(string name, MutableRigidSession session)
    {
        var world = session.World; var physics = session.Physics;
        Check(name + "-one-tick-authority", session.Tick == world.Tick && session.Tick == physics.Tick && world.PendingCount == 0);
        Check(name + "-body-plane-binding-coverage", session.PhysicsBindings.Select(b => b.ColliderId).Order().SequenceEqual(
            physics.Bodies.Select(b => b.State.Definition.Id).Concat(physics.Planes.Select(p => p.Id)).Concat(physics.Meshes.Select(m => m.Id)).Order()));
        foreach (var binding in session.PhysicsBindings)
        {
            var body = physics.Bodies.SingleOrDefault(b => b.State.Definition.Id == binding.ColliderId);
            if (body.State.Definition.Id == 0) continue;
            var pose = session.GetComponent(binding.EntityId, EcsPhysicsSession.PoseComponentId);
            Check(name + "-mirror-" + binding.ColliderId,
                pose.Get(EcsPhysicsSession.PositionXField).Raw == body.State.Position.XRaw
                && pose.Get(EcsPhysicsSession.PositionYField).Raw == body.State.Position.YRaw
                && pose.Get(EcsPhysicsSession.PositionZField).Raw == body.State.Position.ZRaw
                && pose.Get(EcsPhysicsSession.VelocityXField).Raw == body.State.Velocity.XRaw
                && pose.Get(EcsPhysicsSession.VelocityYField).Raw == body.State.Velocity.YRaw
                && pose.Get(EcsPhysicsSession.VelocityZField).Raw == body.State.Velocity.ZRaw
                && pose.Get(EcsPhysicsSession.OrientationXField).Raw == body.State.Orientation.XRaw
                && pose.Get(EcsPhysicsSession.OrientationYField).Raw == body.State.Orientation.YRaw
                && pose.Get(EcsPhysicsSession.OrientationZField).Raw == body.State.Orientation.ZRaw
                && pose.Get(EcsPhysicsSession.OrientationWField).Raw == body.State.Orientation.WRaw);
        }
    }

    private static void MutableSessionSuite(string output)
    {
        MutableWorldSuite(); MutableSessionStructureChecks(); MutableSessionFailureChecks(); MutableSessionResumeChecks(output);
    }

    private static void MutableSessionStructureChecks()
    {
        var session = MutableFixture(); var old = MutableHandle(session, 1); _ = session.Step();
        var previousBody = session.Get(MutableEntity(1)); session.QueueDestroy(old); byte[] pending = session.Save();
        Check("mutable-pending-destroy-self-save", pending.AsSpan().SequenceEqual(MutableRigidSession.Load(pending).Save()));
        var deleted = session.Step();
        Check("mutable-delete-old-root-body-and-entity", !session.TryGetHandle(MutableEntity(1), out _) && !session.Physics.Bodies.Any(b => b.State.Definition.Id == 1));
        Check("mutable-deletion-event-old-uuid-and-generation", deleted.TopologyEvents.Any(e => e.Physics == new TriggerEvent(1, new(1, 100), TriggerEventKind.Exit)
            && e.EntityA == previousBody.Id && e.HandleA == old && e.EntityB == MutableEntity(100)));
        session.QueueCreateBody(new(MutableEntity(1001), "spawned-body", [EcsScore(7)]),
            new(ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, S / 8, 0)), Continuous: true));
        var created = session.Step(); var handle = MutableHandle(session, 1);
        Check("mutable-body-id-reuse-ecs-generation", handle.Index == old.Index && handle.Generation == old.Generation + 1
            && session.Get(MutableEntity(1001)).Components.Any(c => c.Equals(EcsScore(7))));
        Check("mutable-create-event-current-new-uuid", created.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter
            && e.Physics.Pair == new TriggerPair(1, 100) && e.EntityA == MutableEntity(1001) && e.HandleA == handle));
        MutableSessionHold("mutable-old-handle-after-physics-reuse", session, () => session.QueueDestroy(old), "ECS_HANDLE_STALE");
        MutableSessionHold("mutable-pose-mirror-direct-edit", session, () => session.QueueSet(handle, session.GetComponent(MutableEntity(1001), EcsPhysicsSession.PoseComponentId)));
        MutableSessionHold("mutable-binding-remove", session, () => session.QueueRemove(handle, EcsPhysicsSession.BindingComponentId));
        var ownedWorld = session.World; ownedWorld.NextRandomUInt32(); var ownedPhysics = session.Physics; _ = ownedPhysics.Step();
        Check("mutable-public-world-copies-independent", session.World.RngCursor == 0 && session.Tick == 3);
        MutableMirrorChecks("mutable-reused-body", session);
        Check("mutable-full-mutable-save-roundtrip", session.Save().AsSpan().SequenceEqual(MutableRigidSession.Load(session.Save()).Save()));
        var restored = MutableFixture(); restored.Restore(session.Save());
        Check("mutable-restore-changed-body-topology", restored.Save().AsSpan().SequenceEqual(session.Save()));
        var wrongSeedWorld = new MutableRigidSession(MutableFixture().Physics, MutableFixture().PhysicsBindings, EcsSchemas(), seed: 42);
        MutableSessionHold("mutable-restore-other-lineage", session, () => session.Restore(wrongSeedWorld.Save()));
        session.QueueDestroy(handle);
        MutableQueueNewBody(session, 1, 1002, RigidGeometry.Sphere(S / 8), new(0, S / 8, 0), continuous: true);
        var fifo = session.Step(); var newHandle = MutableHandle(session, 1);
        Check("mutable-fifo-delete-create-same-id-new-generation", newHandle.Index == handle.Index && newHandle.Generation == handle.Generation + 1
            && fifo.TopologyEvents.Select(e => e.Physics.Kind).SequenceEqual(new[] { TriggerEventKind.Exit, TriggerEventKind.Enter })
            && fifo.TopologyEvents.All(e => e.Physics.Tick == 3));
        Check("mutable-fifo-delete-create-event-owner-incarnations", fifo.TopologyEvents[0].EntityA == MutableEntity(1001) && fifo.TopologyEvents[0].HandleA == handle
            && fifo.TopologyEvents[1].EntityA == MutableEntity(1002) && fifo.TopologyEvents[1].HandleA == newHandle);
        session.QueueCreate(new(MutableEntity(9000), "reference-owner", [EcsReference(MutableEntity(1002))])); _ = session.Step();
        session.QueueDestroy(newHandle);
        MutableSessionHold("mutable-physics-delete-dangling-ecs-reference", session, () => session.Step(), "ECS_REFERENCE_UNRESOLVED");
        session.ClearPending(); session.TryGetHandle(MutableEntity(9000), out var referenceOwner);
        session.QueueSet(referenceOwner, EcsReference(null)); session.QueueDestroy(newHandle); _ = session.Step();
        Check("mutable-reference-clear-before-body-delete", !session.TryGetHandle(MutableEntity(1002), out _)
            && session.GetComponent(MutableEntity(9000), EcsReferenceId).Get(EcsReferenceField).Reference is null);
        MutableMirrorChecks("mutable-fifo-references", session);
    }

    private static void MutableSessionFailureChecks()
    {
        var session = MutableFixture();
        MutableSessionHold("mutable-pinned-plane-deletion", session, () => session.QueueDestroy(MutableHandle(session, 200)));
        var last = new MutableRigidSession(new RigidDynamicsWorld([ShapeBody(1, RigidGeometry.Sphere(S / 8))]), [new(MutableEntity(1), 1)], EcsSchemas(), seed: 41);
        last.QueueDestroy(MutableHandle(last, 1));
        MutableSessionHold("mutable-session-last-body-pending-held", last, () => last.Step(), "TOPOLOGY_EMPTY_BODY");
        session.QueueCreateBody(new(MutableEntity(60), "first-good"), new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0))));
        session.QueueCreateBody(new(MutableEntity(61), "duplicate-collider"), new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(61 * S, S, 0))));
        MutableSessionHold("mutable-valid-create-then-duplicate-id", session, () => session.Step());
        Check("mutable-failed-batch-pending-retained", session.PendingCount == 2);
        session.ClearPending();
        var legacy = DynamicsCheckpoint();
        var joints = new MutableRigidSession(legacy, legacy.Bodies.Select(b => new PhysicsEntityBinding(MutableEntity(b.State.Definition.Id), b.State.Definition.Id))
            .Concat(legacy.Planes.Select(p => new PhysicsEntityBinding(MutableEntity(p.Id), p.Id))), EcsSchemas(), seed: 41);
        joints.QueueDestroy(MutableHandle(joints, 21));
        MutableSessionHold("mutable-session-joint-endpoint-removal", joints, () => joints.Step(), "TOPOLOGY_JOINT_DEPENDENCY");
        session.QueueCreateBody(new(MutableEntity(60), "candidate-created-before-physics-failure"), new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0))));
        MutableSessionHold("mutable-after-create-physics-input-failure", session, () => session.Step(impulses: [new(2, new(33 * S, 0, 0), default)]));
        session.ClearPending();
        var systems = MutableFixture([new("rng-fail", writes: [EcsScoreId], usesRandom: true)]);
        systems.QueueCreateBody(new(MutableEntity(60), "candidate-before-system-failure", [EcsScore(3)]), new(ShapeBody(60, RigidGeometry.Sphere(S / 8), new(60 * S, S, 0))));
        MutableSessionHold("mutable-after-physics-step-system-failure", systems, () => systems.Step(systems:
            [new("rng-fail", context => { context.NextRandomUInt32(); throw new InvalidOperationException("mutable-fixture-enumeration"); })]), "mutable-fixture-enumeration");
        byte[] bytes = session.Save(); var corrupt = (byte[])bytes.Clone(); corrupt[60] ^= 1;
        MutableSessionHold("mutable-corrupt-save-hash", session, () => session.Restore(corrupt));
        var rehashed = (byte[])bytes.Clone(); rehashed[12] ^= 1; SHA256.HashData(rehashed.AsSpan(0, rehashed.Length - 32)).CopyTo(rehashed.AsSpan(rehashed.Length - 32));
        MutableSessionHold("mutable-rehashed-fingerprint-corruption", session, () => session.Restore(rehashed));
        var lineage = (byte[])bytes.Clone(); lineage[44] ^= 1; SHA256.HashData(lineage.AsSpan(0, lineage.Length - 32)).CopyTo(lineage.AsSpan(lineage.Length - 32));
        MutableSessionHold("mutable-rehashed-actual-lineage-corruption", session, () => session.Restore(lineage), "MUTABLE_RESTORE_PROFILE");
        var version = (byte[])bytes.Clone(); version[8] = 13; SHA256.HashData(version.AsSpan(0, version.Length - 32)).CopyTo(version.AsSpan(version.Length - 32));
        MutableSessionHold("mutable-rehashed-version-corruption", session, () => session.Restore(version), "MUTABLE_SNAPSHOT_FORMAT");
        void InvalidCount(string name, int offset)
        {
            var changed = (byte[])bytes.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(offset), uint.MaxValue);
            SHA256.HashData(changed.AsSpan(0, changed.Length - 32)).CopyTo(changed.AsSpan(changed.Length - 32));
            MutableSessionHold(name, session, () => session.Restore(changed));
        }
        InvalidCount("mutable-rehashed-fixed-binding-count-bound", 76);
        InvalidCount("mutable-rehashed-ecs-byte-bound", 80);
        InvalidCount("mutable-rehashed-physics-byte-bound", 84);
        InvalidCount("mutable-rehashed-pending-count-bound", 88);
        var mirror = session.World; var handle = mirror.Get(MutableEntity(2)).Handle;
        var oldPose = mirror.GetComponent(MutableEntity(2), EcsPhysicsSession.PoseComponentId);
        mirror.Set(handle, new(oldPose.ComponentId, oldPose.Fields.Select(f => f.FieldId == EcsPhysicsSession.PositionXField
            ? f with { Value = EcsValue.FromInt64(f.Value.Raw + 1) } : f)));
        var changedMirror = mirror.Save(); int ecsLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(80));
        int ecsOffset = checked(92 + 40 * BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(76)));
        Check("mutable-forged-mirror-matching-nested-length", changedMirror.Length == ecsLength);
        var forged = (byte[])bytes.Clone(); changedMirror.CopyTo(forged, ecsOffset);
        SHA256.HashData(forged.AsSpan(0, forged.Length - 32)).CopyTo(forged.AsSpan(forged.Length - 32));
        MutableSessionHold("mutable-rehashed-physics-pose-mirror", session, () => session.Restore(forged), "MUTABLE_POSE");
        MutableSessionHold("mutable-truncated-save", session, () => session.Restore(bytes.AsSpan(0, bytes.Length - 1)));
        var utf8 = MutableFixture(); utf8.QueueCreate(new(MutableEntity(60), "utf8")); var utf8Bytes = utf8.Save();
        int pendingOffset = checked(92 + 40 * BinaryPrimitives.ReadInt32LittleEndian(utf8Bytes.AsSpan(76))
            + BinaryPrimitives.ReadInt32LittleEndian(utf8Bytes.AsSpan(80)) + BinaryPrimitives.ReadInt32LittleEndian(utf8Bytes.AsSpan(84)));
        void InvalidText(string name, int offset, byte value, string expected)
        {
            var changed = (byte[])utf8Bytes.Clone(); changed[offset] = value;
            SHA256.HashData(changed.AsSpan(0, changed.Length - 32)).CopyTo(changed.AsSpan(changed.Length - 32));
            MutableSessionHold(name, utf8, () => utf8.Restore(changed), expected);
        }
        InvalidText("mutable-rehashed-pending-name-invalid-utf8", pendingOffset + 44, 0xc0, "MUTABLE_SNAPSHOT_UNICODE");
        InvalidText("mutable-rehashed-pending-uuid-invalid-ascii", pendingOffset + 4, 0xff, "MUTABLE_SNAPSHOT_UUID");
        InvalidText("mutable-rehashed-pending-uuid-wrong-separator", pendingOffset + 12, (byte)'a', "MUTABLE_SNAPSHOT_UUID");
        InvalidText("mutable-rehashed-fixed-binding-uuid-wrong-separator", 100, (byte)'a', "MUTABLE_SNAPSHOT_UUID");
        void ProtectedOwner(MutableRigidSession owner, uint collider, string name)
        {
            var ecs = owner.World; var entity = ecs.Get(MutableHandle(owner, collider)); ecs.Destroy(entity.Handle);
            var replacement = ecs.Create(new(entity.Id, entity.Name, entity.Components));
            Check(name + "-forged-handle-increment-setup", replacement.Index == entity.Handle.Index && replacement.Generation == entity.Handle.Generation + 1);
            var raw = owner.Save(); int nestedOffset = checked(92 + 40 * BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(76)));
            var nested = ecs.Save(); Check(name + "-equal-nested-length", nested.Length == BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(80)));
            nested.CopyTo(raw, nestedOffset); SHA256.HashData(raw.AsSpan(0, raw.Length - 32)).CopyTo(raw.AsSpan(raw.Length - 32));
            MutableSessionHold(name, owner, () => owner.Restore(raw), "MUTABLE_RESTORE_PROTECTED_OWNER");
        }
        ProtectedOwner(session, 200, "mutable-rehashed-protected-plane-generation");
        joints.ClearPending(); ProtectedOwner(joints, 21, "mutable-rehashed-protected-joint-generation");
        var bounded = MutableFixture();
        for (uint i = 0; i < MutableRigidSession.MaximumPendingCommands; i++) bounded.QueueCreate(new(MutableEntity(5000 + i), "bounded"));
        MutableSessionHold("mutable-pending-fifo-capacity", bounded, () => bounded.QueueCreate(new(MutableEntity(5064), "overflow")), "MUTABLE_PENDING_COUNT");
    }

    private static void MutableQueueNewBody(MutableRigidSession session, uint collider, uint entity, RigidGeometry shape, PhysicsVector3 position,
        bool continuous = false, bool trigger = false, bool isStatic = false)
    {
        session.QueueCreateBody(new(MutableEntity(entity), "mutable/" + entity, [EcsScore(9)]),
            new(ShapeBody(collider, shape, position, isStatic: isStatic), continuous, trigger ? new(collider, 1, uint.MaxValue, true) : null));
    }

    private static MutableRigidStepResult MutableResumeAdvance(MutableRigidSession session)
    {
        switch (session.Tick)
        {
            case 33: MutableQueueNewBody(session, 1, 1001, RigidGeometry.Sphere(S / 8), new(0, S / 8, 0), continuous: true); break;
            case 48: session.QueueDestroy(MutableHandle(session, 30)); break;
            case 49: MutableQueueNewBody(session, 30, 1030, RigidGeometry.Capsule(S / 8, S / 8), new(4 * S, S / 4, 0)); break;
            case 64: session.QueueDestroy(MutableHandle(session, 100)); break;
            case 65: MutableQueueNewBody(session, 100, 1100, RigidGeometry.Box(new(S / 2, S / 2, S / 2)), new(0, S / 4, 0), trigger: true, isStatic: true); break;
            case 96: session.QueueDestroy(MutableHandle(session, 1)); break;
            case 97: MutableQueueNewBody(session, 1, 2001, RigidGeometry.Sphere(S / 8), new(0, S / 8, 0), continuous: true); break;
            case 112:
                session.TryGetHandle(MutableEntity(1000), out var pickup); session.QueueDestroy(pickup); break;
            case 113: session.QueueCreate(new(MutableEntity(2000), "replacement-pickup", [EcsScore(8), EcsLabel("再開")])); break;
            case 144: session.QueueDestroy(MutableHandle(session, 30)); break;
        }
        _ = session.NextRandomUInt32();
        return session.Tick % 16 == 0 ? session.Step(impulses: [new(2, new(S / 16, 0, 0), default)]) : session.Step();
    }

    private static string MutableResultText(MutableRigidStepResult result)
    {
        string physical = string.Join(';', result.Dynamics.Events.Select(e => I(e.Substep) + "," + ShapeContacts([e.Contact])
            + "," + I(e.NormalImpulseRaw) + "," + V(e.TangentImpulse) + "," + (e.Continuous ? 1 : 0) + "," + (e.ProximityBand ? 1 : 0)));
        string structural = string.Join(';', result.TopologyEvents.Select(e => I(e.Physics.Tick) + "," + e.Physics.Pair.ColliderA + "," + e.Physics.Pair.ColliderB
            + "," + (uint)e.Physics.Kind + "," + e.EntityA + "," + e.HandleA.Index + "," + e.HandleA.Generation + "," + e.EntityB + "," + e.HandleB.Index + "," + e.HandleB.Generation));
        return I(result.Ecs.Tick) + "\t" + result.Dynamics.WarmContactCount + "," + result.Dynamics.ContinuousImpactCount
            + "," + result.Dynamics.DiscardedJointWarmStartCount + "," + result.Dynamics.DiscardedContactWarmStartCount
            + "\t" + physical + "\t" + MutableTriggerText(result.Dynamics.TriggerEvents) + "\t" + structural;
    }

    private static void MutableSessionRecord(MutableRigidSession session, MutableRigidStepResult result)
    {
        byte[] bytes = session.Save();
        Payload.Add("mutable-session\t" + I(session.Tick) + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes)
            + "\t" + MutableResultText(result));
    }

    // A second, explicit primitive wire checks every public physics/event field
    // independently of the human-readable TSV representation and game Save.
    private static byte[] MutableEventBytes(IEnumerable<MutableRigidStepResult> results)
    {
        var frames = results.ToArray(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("MUTEVT01"u8); writer.Write(1u); writer.Write(frames.Length);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        void Trigger(TriggerEvent value) { writer.Write(value.Tick); writer.Write(value.Pair.ColliderA); writer.Write(value.Pair.ColliderB); writer.Write((uint)value.Kind); }
        void Owner(EntityId id, EcsEntityHandle handle)
        { writer.Write(Encoding.ASCII.GetBytes(id.ToString())); writer.Write(handle.Index); writer.Write(handle.Generation); }
        foreach (var result in frames)
        {
            writer.Write(result.Ecs.Tick); writer.Write(result.Dynamics.WarmContactCount); writer.Write(result.Dynamics.ContinuousImpactCount);
            writer.Write(result.Dynamics.DiscardedJointWarmStartCount); writer.Write(result.Dynamics.DiscardedContactWarmStartCount);
            writer.Write(result.Dynamics.Events.Length);
            foreach (var value in result.Dynamics.Events)
            {
                writer.Write(value.Substep); var contact = value.Contact;
                writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.FeatureId); Vector(contact.Point); Vector(contact.Normal);
                writer.Write(contact.PenetrationRaw); writer.Write(contact.ChildA); writer.Write(contact.ChildB);
                writer.Write(value.NormalImpulseRaw); Vector(value.TangentImpulse); writer.Write(value.Continuous ? (byte)1 : (byte)0); writer.Write(value.ProximityBand ? (byte)1 : (byte)0);
            }
            writer.Write(result.Dynamics.TriggerEvents.Length); foreach (var value in result.Dynamics.TriggerEvents) Trigger(value);
            writer.Write(result.TopologyEvents.Length);
            foreach (var value in result.TopologyEvents) { Trigger(value.Physics); Owner(value.EntityA, value.HandleA); Owner(value.EntityB, value.HandleB); }
        }
        writer.Flush(); return stream.ToArray();
    }

    private static void MutableSessionResumeChecks(string output)
    {
        var session = MutableFixture(); session.QueueCreate(new(MutableEntity(1000), "checkpoint-pickup", [EcsScore(17), EcsLabel("保留") ]));
        for (int i = 0; i < 32; i++) _ = MutableResumeAdvance(session);
        session.QueueDestroy(MutableHandle(session, 1));
        MutableQueueNewBody(session, 30, 30, RigidGeometry.Sphere(S / 8), new(4 * S, S / 8, 0));
        byte[] snapshot = session.Save(); File.WriteAllBytes(Path.Combine(output, "mutable-resume.bin"), snapshot);
        Check("mutable-checkpoint-two-topology-commands-owned", session.PendingCount == 2 && snapshot.AsSpan().SequenceEqual(MutableRigidSession.Load(snapshot).Save()));
        var replay = MutableRigidSession.Load(snapshot); int first = Payload.Count; var events = new List<MutableRigidStepResult>();
        for (int i = 0; i < 128; i++)
        {
            var result = MutableResumeAdvance(session); var other = MutableResumeAdvance(replay);
            byte[] bytes = session.Save();
            Check("mutable-128tick-save-" + i, bytes.AsSpan().SequenceEqual(replay.Save()));
            Check("mutable-128tick-raw-events-" + i, MutableEventBytes([result]).AsSpan().SequenceEqual(MutableEventBytes([other])));
            MutableMirrorChecks("mutable-128tick-" + i, session);
            MutableSessionRecord(session, result); events.Add(result);
        }
        File.WriteAllText(Path.Combine(output, "mutable-resume-expected.tsv"), string.Join('\n', Payload.Skip(first)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "mutable-resume-final.bin"), session.Save());
        File.WriteAllBytes(Path.Combine(output, "mutable-resume-events-expected.bin"), MutableEventBytes(events));
    }

    private static void ResumeMutableSession(string snapshot, string output)
    {
        var session = MutableRigidSession.Load(File.ReadAllBytes(snapshot)); var events = new List<MutableRigidStepResult>();
        for (int i = 0; i < 128; i++)
        {
            var result = MutableResumeAdvance(session); MutableSessionRecord(session, result); events.Add(result);
        }
        File.WriteAllBytes(Path.Combine(output, "final.bin"), session.Save());
        File.WriteAllBytes(Path.Combine(output, "events.bin"), MutableEventBytes(events));
        Check("new-process-mutable-session-128-suffix-completed", true);
    }
}
