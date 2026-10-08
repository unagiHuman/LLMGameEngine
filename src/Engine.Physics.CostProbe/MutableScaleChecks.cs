using System.Reflection;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.CostProbe;

public static partial class MutableScaleRunner
{
    private static readonly MethodInfo? CreateBatchMethod = typeof(MutableRigidSession).GetMethod("QueueCreateBodies");
    private static readonly MethodInfo? DestroyBatchMethod = typeof(MutableRigidSession).GetMethod("QueueDestroyBodies");
    private static readonly Type? CreationType = typeof(MutableRigidSession).Assembly.GetType("Engine.Physics.Session.MutableRigidBodyCreation");
    private static EcsEntityHandle Handle(MutableRigidSession session, uint id)
    { Require(session.TryGetHandle(Entity(id), out var handle), "fixture-handle"); return handle; }
    private static Array Creations(uint first, int count)
    {
        var type = CreationType ?? throw new InvalidOperationException("batch-type-unavailable");
        var array = Array.CreateInstance(type, count);
        for (int i = 0; i < count; i++) array.SetValue(Creation(first + (uint)i), i);
        return array;
    }
    private static object Creation(uint id, EcsEntityDefinition? entity = null, BodyTopologyAddition? addition = null)
        => Activator.CreateInstance(CreationType!, [entity ?? new(Entity(id), "generated/" + id), addition ?? new BodyTopologyAddition(Body(id))])!;
    private static void QueueCreations(MutableRigidSession session, uint first, int count, bool batch)
    {
        if (batch) CreateBatchMethod!.Invoke(session, [Creations(first, count)]);
        else for (int i = 0; i < count; i++) { uint id = first + (uint)i; session.QueueCreateBody(new(Entity(id), "generated/" + id), new(Body(id))); }
    }
    private static void QueueDestructions(MutableRigidSession session, EcsEntityHandle[] handles, bool batch)
    {
        if (batch) DestroyBatchMethod!.Invoke(session, [handles]); else foreach (var handle in handles) session.QueueDestroy(handle);
    }

    public static string MeasureBurst(bool batch)
    {
        if (batch && (CreateBatchMethod is null || DestroyBatchMethod is null || CreationType is null))
            return Json(w => { w.WriteStartObject(); w.WriteString("status", "unavailable"); w.WriteEndObject(); });
        // One complete untimed burst warms this separate public operation path.
        var warm = Fixture("sparseSphere", 1); QueueCreations(warm, 1000, 64, batch); warm.Step();
        QueueDestructions(warm, Enumerable.Range(1000, 64).Select(i => Handle(warm, (uint)i)).ToArray(), batch); warm.Step();
        var session = Fixture("sparseSphere", 1);
        var createItems = Enumerable.Range(1000, 64).Select(i => (Entity: new EcsEntityDefinition(Entity((uint)i), "generated/" + i), Addition: new BodyTopologyAddition(Body((uint)i)))).ToArray();
        var batchInput = batch ? Creations(1000, 64) : null;
        Action enqueue = () => { if (batch) CreateBatchMethod!.Invoke(session, [batchInput]); else foreach (var item in createItems) session.QueueCreateBody(item.Entity, item.Addition); };
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long createAllocated = GC.GetAllocatedBytesForCurrentThread(); double createMs = Timed(enqueue); createAllocated = GC.GetAllocatedBytesForCurrentThread() - createAllocated;
        byte[] queuedCreate = session.Save(); var createReplay = MutableRigidSession.Load(queuedCreate);
        MutableRigidStepResult? created = null; double createStep = Timed(() => created = session.Step());
        byte[] afterCreate = session.Save(); var expectedCreated = createReplay.Step();
        Require(Hash(afterCreate) == Hash(createReplay.Save()) && EventHash(created!) == EventHash(expectedCreated), "burst-create-pending-resume");
        var handles = Enumerable.Range(1000, 64).Select(i => Handle(session, (uint)i)).ToArray();
        long destroyAllocated = GC.GetAllocatedBytesForCurrentThread(); double destroyMs = Timed(() => QueueDestructions(session, handles, batch)); destroyAllocated = GC.GetAllocatedBytesForCurrentThread() - destroyAllocated;
        byte[] queuedDestroy = session.Save(); var destroyReplay = MutableRigidSession.Load(queuedDestroy);
        MutableRigidStepResult? destroyed = null; double destroyStep = Timed(() => destroyed = session.Step());
        byte[] afterDestroy = session.Save(); var expectedDestroyed = destroyReplay.Step();
        Require(Hash(afterDestroy) == Hash(destroyReplay.Save()) && EventHash(destroyed!) == EventHash(expectedDestroyed), "burst-destroy-pending-resume");
        double save = Timed(() => _ = session.Save()), load = Timed(() => _ = MutableRigidSession.Load(afterDestroy));
        Require(session.PendingCount == 0 && OwnedPhysics(session).Bodies.Length == 1 && session.Entities.Length == 2, "burst-final-complete-counts");
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("queueMode", batch ? "batch" : "single"); w.WriteNumber("burstCount", 64);
            w.WriteNumber("queueCreateMilliseconds", createMs); w.WriteNumber("queueCreateCoordinatorAllocatedBytes", createAllocated); w.WriteNumber("createFlushStepMilliseconds", createStep);
            w.WriteNumber("queueDestroyMilliseconds", destroyMs); w.WriteNumber("queueDestroyCoordinatorAllocatedBytes", destroyAllocated); w.WriteNumber("destroyFlushStepMilliseconds", destroyStep);
            w.WriteNumber("explicitSaveMilliseconds", save); w.WriteNumber("explicitLoadMilliseconds", load);
            w.WriteString("queuedCreateSha256", Hash(queuedCreate)); w.WriteString("afterCreateSha256", Hash(afterCreate)); w.WriteString("createEventSha256", EventHash(created!));
            w.WriteString("queuedDestroySha256", Hash(queuedDestroy)); w.WriteString("afterDestroySha256", Hash(afterDestroy)); w.WriteString("destroyEventSha256", EventHash(destroyed!));
            w.WriteString("scope", "Single64-command burst with initial1 Body plus Plane. Creation payloads are prepared outside timing; batch invocation includes reflection overhead. Queue and flush-Step measured separately; snapshots/events and pending resume checked outside stopwatch boundaries. Flush-Step includes ordinary physics/ECS work and cannot be treated as topology-only cost. One extra warm burst; no1000-object spawning claim."); w.WriteEndObject();
        });
    }

    public static string Checks()
    {
        var names = new List<string>(); var rejections = new List<(string Name, string Failure)>();
        void Check(bool passed, string name) { Require(passed, name); names.Add(name); }
        void Same(byte[] expected, byte[] actual, string name) => Check(expected.AsSpan().SequenceEqual(actual), name);
        void RejectHeld(MutableRigidSession owner, Action action, string name, string? expectedCode = null)
        {
            byte[] before = owner.Save(); string error = Failure(action);
            Check(error.Length != 0 && (expectedCode is null || error.EndsWith(":" + expectedCode, StringComparison.Ordinal)), name + "-rejected");
            Same(before, owner.Save(), name + "-fullsave-held"); rejections.Add((name, error));
        }
        // Failure occurs after physical integration, mirror and RNG access.
        var late = Fixture("sparseSphere", 4, [new("late", reads: [EcsPhysicsSession.BindingComponentId, EcsPhysicsSession.PoseComponentId], usesRandom: true), new("drain")]);
        late.QueueCreateBody(new(Entity(1000), "late-body"), new(Body(1000))); late.QueueCreate(new(Entity(2000), "late-note"));
        byte[] latePending = late.Save(); bool reached = false; int drains = 0;
        EcsSystemInvocation[] Good() => [new("late", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
        EcsSystemInvocation[] Bad() => [new("late", c =>
        {
            reached = c.Tick == 1 && c.Get(Entity(1000), EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw == 1000
                && c.Get(Entity(1), EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw != 0;
            c.NextRandomUInt32(); throw new InvalidOperationException("mutable-scale-late-system");
        }), new("drain", _ => Interlocked.Increment(ref drains))];
        using (var scheduler = new JobScheduler(4))
        {
            RejectHeld(late, () => late.StepJobs(scheduler, systems: Bad()), "late-system-jobs");
            Check(reached && Volatile.Read(ref drains) == 1 && late.Tick == 0 && late.PendingCount == 2 && late.World.RngCursor == 0, "late-system-reached-mirror-drained-rng-fifo-held");
            var expected = MutableRigidSession.Load(latePending); var a = expected.Step(systems: Good()); var b = late.StepJobs(scheduler, systems: Good());
            Same(expected.Save(), late.Save(), "late-system-retry-serial-jobs-fullsave"); Check(EventHash(a) == EventHash(b), "late-system-retry-events");
        }
        // The intermediate creation reaches257 ECS entities, even though the
        // following removal would return the final count to256.
        var middle = Fixture("sparseSphere", 255); middle.QueueCreateBody(new(Entity(256), "intermediate-overflow"), new(Body(256))); middle.QueueDestroy(Handle(middle, 1));
        RejectHeld(middle, () => middle.Step(), "fifo-intermediate-entity-cap", "ECS_ENTITY_COUNT");

        // A later explicit Geometry must not make an earlier forbidden dynamic
        // Box/legacy sphere-CCD boundary legal in an aggregated final World.
        var ccdPhysics = new RigidDynamicsWorld([Body(1)], continuousBodies: [1], scaleProfile: RigidWorldScaleProfile.Test256);
        var ccdPrefix = new MutableRigidSession(ccdPhysics, [new(Entity(1), 1)], seed: Seed);
        ccdPrefix.QueueCreateBody(new(Entity(2), "earlier-forbidden-box"), new(Body(2, RigidShape.Box)));
        ccdPrefix.QueueCreateBody(new(Entity(3), "later-explicit-geometry"), new(Body(3) with { Geometry = RigidGeometry.Sphere(S / 4) }));
        RejectHeld(ccdPrefix, () => ccdPrefix.Step(), "fifo-ccd-shape-prefix-rejection", "DYNAMICS_CCD_DYNAMIC_BOX");

        var referenceId = ComponentId.Parse("7a520000-0000-4000-8000-000000000001");
        var referenceField = FieldId.Parse("7a530000-0000-4000-8000-000000000001");
        var referenceSchema = new EcsComponentSchema(referenceId, "future-reference", 1, [new(referenceField, "target", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
        var referenceWorld = new RigidDynamicsWorld([Body(1)], scaleProfile: RigidWorldScaleProfile.Test256);
        var referencePrefix = new MutableRigidSession(referenceWorld, [new(Entity(1), 1)], [referenceSchema], Seed);
        referencePrefix.QueueCreateBody(new(Entity(2), "earlier-reference", [new(referenceId, [new(referenceField, EcsValue.FromEntity(Entity(3)))])]), new(Body(2)));
        referencePrefix.QueueCreateBody(new(Entity(3), "later-target"), new(Body(3)));
        RejectHeld(referencePrefix, () => referencePrefix.Step(), "fifo-unresolved-reference-prefix-rejection", "ECS_REFERENCE_UNRESOLVED");

        var precedence = Fixture("sparseSphere", 1);
        precedence.QueueCreateBody(new(Entity(1), "earlier-duplicate-entity"), new(Body(2)));
        precedence.QueueCreateBody(new(Entity(3), "later-conflicting-body"), new(Body(1)));
        RejectHeld(precedence, () => precedence.Step(), "fifo-first-failure-ecs-before-later-body-conflict", "ECS_ENTITY_DUPLICATE");

        var trigger = TriggerFixture(); trigger.Step(); trigger.Step();
        Check(OwnedPhysics(trigger).SleepStates.Where(s => s.BodyId is 2 or 3).All(s => s.IsSleeping), "trigger-fixture-two-dynamic-bodies-really-sleep");
        var old = Handle(trigger, 2); trigger.QueueDestroy(old); trigger.QueueCreateBody(new(Entity(2), "reused-trigger-body"), new(Body(2, position: new(S / 2, 0, 0))));
        var replay = MutableRigidSession.Load(trigger.Save()); var expectedEvents = replay.Step(); var result = trigger.Step();
        Same(replay.Save(), trigger.Save(), "trigger-generation-fifo-pending-resume-fullsave"); Check(EventHash(expectedEvents) == EventHash(result), "trigger-generation-fifo-pending-resume-events");
        var current = Handle(trigger, 2);
        Check(current.Index == old.Index && current.Generation > old.Generation, "fifo-reuses-low-slot-with-new-generation");
        Check(result.TopologyEvents.Length == 2 && result.TopologyEvents[0].Physics.Kind == TriggerEventKind.Exit && result.TopologyEvents[1].Physics.Kind == TriggerEventKind.Enter
            && result.TopologyEvents[0].HandleB == old && result.TopologyEvents[1].HandleB == current, "fifo-intermediate-trigger-exit-enter-old-new-owner");
        Check(!OwnedPhysics(trigger).SleepStates.Single(s => s.BodyId == 3).IsSleeping && OwnedPhysics(trigger).SleepStates.Single(s => s.BodyId == 3).QuietTicks == 1, "topology-wakes-unrelated-dynamic-and-resets-quiet");
        RejectHeld(trigger, () => trigger.QueueDestroy(old), "old-generation-queue-destroy", "ECS_HANDLE_STALE");
        RejectHeld(trigger, () => _ = trigger.Get(old), "old-generation-get", "ECS_HANDLE_STALE");
        var immutable = trigger.Save(); var exposed = trigger.Physics; exposed.Step(); var exposedEcs = trigger.World; exposedEcs.NextRandomUInt32();
        Same(immutable, trigger.Save(), "public-world-getters-independent-of-owner");
        byte[] publicBytes = trigger.Save(); publicBytes[0] ^= 1; Same(immutable, trigger.Save(), "public-save-array-cannot-corrupt-accepted-cache");

        bool hasBatch = CreateBatchMethod is not null && DestroyBatchMethod is not null && CreationType is not null;
        if (hasBatch)
        {
            var batch = Fixture("sparseSphere", 1); var singles = MutableRigidSession.Load(batch.Save());
            batch.QueueCreate(new(Entity(2000), "existing-fifo")); singles.QueueCreate(new(Entity(2000), "existing-fifo"));
            var ownedInput = Creations(1000, 3); CreateBatchMethod!.Invoke(batch, [ownedInput]); QueueCreations(singles, 1000, 3, false);
            byte[] ownedPending = batch.Save(); ownedInput.SetValue(Creation(2100), 0);
            Same(ownedPending, batch.Save(), "batch-create-does-not-retain-caller-array"); Same(singles.Save(), batch.Save(), "batch-create-equals-single-fifo-pending-bytes");
            var a = singles.Step(); var b = batch.Step(); Same(singles.Save(), batch.Save(), "batch-create-equals-single-fullsave"); Check(EventHash(a) == EventHash(b), "batch-create-equals-single-events");
            var handles = new[] { Handle(batch, 1000), Handle(batch, 1001), Handle(batch, 1002) };
            QueueDestructions(batch, handles, true); QueueDestructions(singles, new[] { Handle(singles, 1000), Handle(singles, 1001), Handle(singles, 1002) }, false);
            byte[] destroyPending = batch.Save(); handles[0] = default;
            Same(destroyPending, batch.Save(), "batch-destroy-does-not-retain-caller-array"); Same(singles.Save(), batch.Save(), "batch-destroy-equals-single-fifo-pending-bytes");
            a = singles.Step(); b = batch.Step(); Same(singles.Save(), batch.Save(), "batch-destroy-equals-single-fullsave"); Check(EventHash(a) == EventHash(b), "batch-destroy-equals-single-events");
            byte[] emptyBefore = batch.Save(); CreateBatchMethod!.Invoke(batch, [Creations(1000, 0)]); DestroyBatchMethod!.Invoke(batch, [Array.Empty<EcsEntityHandle>()]); Same(emptyBefore, batch.Save(), "empty-batches-no-op");

            var bad = Fixture("sparseSphere", 1); bad.QueueCreate(new(Entity(2000), "keep-existing-pending"));
            RejectHeld(bad, () => CreateBatchMethod!.Invoke(bad, [null]), "batch-null-create-enumerable");
            RejectHeld(bad, () => DestroyBatchMethod!.Invoke(bad, [null]), "batch-null-destroy-enumerable");
            var input = Creations(1000, 3); input.SetValue(Creation(1001, addition: default(BodyTopologyAddition)), 1);
            RejectHeld(bad, () => CreateBatchMethod!.Invoke(bad, [input]), "batch-invalid-middle");
            RejectHeld(bad, () => CreateBatchMethod!.Invoke(bad, [Creations(1000, 65)]), "batch-over64", "MUTABLE_PENDING_COUNT");
            RejectHeld(bad, () => DestroyBatchMethod!.Invoke(bad, [new[] { Handle(bad, 1), new EcsEntityHandle(1, uint.MaxValue) }]), "batch-destroy-invalid-middle", "ECS_HANDLE_STALE");
            var cap = Fixture("sparseSphere", 1); QueueCreations(cap, 1000, 64, true); Check(cap.PendingCount == 64, "batch-exact64-accepted");
            RejectHeld(cap, () => QueueCreations(cap, 1100, 1, true), "batch-existing64-plus1", "MUTABLE_PENDING_COUNT");
            var iterator = typeof(MutableScaleRunner).GetMethod(nameof(ThrowAfter), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(CreationType!).Invoke(null, [Creation(1000)])!;
            RejectHeld(bad, () => CreateBatchMethod!.Invoke(bad, [iterator]), "batch-throwing-enumeration-atomic");

            var tb = TriggerFixture(); tb.Step(); tb.Step(); var ts = MutableRigidSession.Load(tb.Save());
            QueueDestructions(tb, [Handle(tb, 2)], true); QueueDestructions(ts, [Handle(ts, 2)], false);
            var one = Creations(2, 1); one.SetValue(Creation(2, new(Entity(2), "reused-trigger-body"), new(Body(2, position: new(S / 2, 0, 0)))), 0);
            CreateBatchMethod!.Invoke(tb, [one]); ts.QueueCreateBody(new(Entity(2), "reused-trigger-body"), new(Body(2, position: new(S / 2, 0, 0))));
            Same(ts.Save(), tb.Save(), "batch-trigger-reuse-pending-equals-single"); a = ts.Step(); b = tb.Step();
            Same(ts.Save(), tb.Save(), "batch-trigger-reuse-fullsave-equals-single"); Check(EventHash(a) == EventHash(b) && b.TopologyEvents.Length == 2, "batch-trigger-reuse-events-equals-single");
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("batchApiAvailable", hasBatch);
            w.WriteStartArray("passed"); foreach (var name in names) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("rejections"); foreach (var r in rejections) { w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("failure", r.Failure); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Small public legal fixtures exercise complete FIFO/physics/ECS/RNG rollback, late four-worker system failure, intermediate entity overflow, handle generation, Trigger Exit/Enter ownership, topology wake and optional batch reflection. No production timing hooks or candidate baseline rewrites."); w.WriteEndObject();
        });
    }

    private static MutableRigidSession TriggerFixture()
    {
        ContactBody[] bodies = [Body(1, position: default(PhysicsVector3), isStatic: true) with { State = Body(1, position: default(PhysicsVector3), isStatic: true).State with { Definition = new(1, RigidShape.Sphere, S, new(S, 0, 0)) } },
            Body(2, position: new(S / 2, 0, 0)), Body(3, position: new(8 * S, 0, 0))];
        var physics = new RigidDynamicsWorld(bodies, sleep: new(QuietTicks: 2), collision: new([new(1, 1, uint.MaxValue, true)]), scaleProfile: RigidWorldScaleProfile.Test256);
        return new(physics, bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)), seed: Seed);
    }
    private static IEnumerable<T> ThrowAfter<T>(T item) { yield return item; throw new InvalidOperationException("mutable-scale-enumeration"); }
    private static string Failure(Action action)
    {
        try { action(); return ""; }
        catch (Exception error)
        {
            while (error is TargetInvocationException { InnerException: { } inner }) error = inner;
            return error switch { EcsException ecs => "EcsException:" + ecs.Code, RigidBodyException rigid => "RigidBodyException:" + rigid.Code, _ => error.GetType().Name };
        }
    }
}
