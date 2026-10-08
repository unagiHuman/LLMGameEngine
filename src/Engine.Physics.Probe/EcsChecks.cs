using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Core.Jobs;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

internal static partial class Program
{
    private static readonly ComponentId EcsScoreId = ComponentId.Parse("70000000-0000-4000-8000-000000000001");
    private static readonly ComponentId EcsLabelId = ComponentId.Parse("70000000-0000-4000-8000-000000000002");
    private static readonly ComponentId EcsReferenceId = ComponentId.Parse("70000000-0000-4000-8000-000000000003");
    private static readonly FieldId EcsScoreField = FieldId.Parse("71000000-0000-4000-8000-000000000001");
    private static readonly FieldId EcsLabelField = FieldId.Parse("71000000-0000-4000-8000-000000000002");
    private static readonly FieldId EcsReferenceField = FieldId.Parse("71000000-0000-4000-8000-000000000003");
    private static readonly EcsComponentSchema EcsScoreSchema = new(EcsScoreId, "score", 1, [new(EcsScoreField, "value", EcsValueKind.Int64, EcsValue.FromInt64(0), -1000, 1000)]);
    private static readonly EcsComponentSchema EcsLabelSchema = new(EcsLabelId, "label", 1, [new(EcsLabelField, "text", EcsValueKind.String, EcsValue.FromString(""), MaximumLength: 32)]);
    private static readonly EcsComponentSchema EcsReferenceSchema = new(EcsReferenceId, "reference", 1, [new(EcsReferenceField, "target", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
    private static EcsComponentSchema[] EcsSchemas() => [EcsScoreSchema, EcsLabelSchema, EcsReferenceSchema];
    private static EntityId EcsEntity(int ordinal) => EntityId.Parse("72000000-0000-4000-8000-" + ordinal.ToString("x12", CultureInfo.InvariantCulture));
    private static EcsComponent EcsScore(long value) => new(EcsScoreId, [new(EcsScoreField, EcsValue.FromInt64(value))]);
    private static EcsComponent EcsLabel(string value) => new(EcsLabelId, [new(EcsLabelField, EcsValue.FromString(value))]);
    private static EcsComponent EcsReference(EntityId? target) => new(EcsReferenceId, [new(EcsReferenceField, EcsValue.FromEntity(target))]);
    private static string EcsCode(Action action)
    {
        try { action(); return "none"; }
        catch (EcsException e) { return e.Code; }
        catch (RigidBodyException e) { return e.Code; }
        catch (InvalidOperationException e) when (e.Message == "ecs-fixture-enumeration") { return e.Message; }
    }
    private static void EcsHold(string name, Func<byte[]> save, Action action, string? expected = null)
    {
        var before = save(); string code = EcsCode(action);
        Check(name + "-rejected", code != "none" && (expected is null || code == expected));
        Check(name + "-all-state-pending-held", before.AsSpan().SequenceEqual(save()));
        Payload.Add("ecs-reject\t" + name + "\t" + code);
    }
    private static byte[] EcsRehash(byte[] bytes)
    { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static IEnumerable<EcsSystemInvocation> EcsThrowingInvocations()
    { yield return new("unused", _ => { }); throw new InvalidOperationException("ecs-fixture-enumeration"); }

    private static void EcsSuite(string output)
    {
        EcsStructureChecks(); EcsSystemChecks(); EcsSnapshotChecks(); EcsAcceptedSnapshotChecks(); EcsLateFailureRetryChecks(); EcsPhysicsChecks(); EcsResumeChecks(output);
    }
    private static void EcsStructureChecks()
    {
        var world = new EcsWorld(EcsSchemas()); var a = EcsEntity(2); var b = EcsEntity(1);
        var ha = world.Create(new(a, "A", [EcsScore(3), EcsLabel("日本語")])) ; var hb = world.Create(new(b, "B", [EcsScore(4)]));
        Check("ecs-query-uuid-order-and-intersection", world.Query(EcsScoreId).Select(e => e.Id).SequenceEqual(new[] { b, a }) && world.Query(EcsScoreId, EcsLabelId).Single().Id == a);
        var fields = world.GetComponent(a, EcsScoreId).Fields; fields[0] = new(EcsScoreField, EcsValue.FromInt64(999));
        var entities = world.Entities; entities[0].Components[0] = EcsScore(999);
        var schemas = world.Schemas; schemas[0].Fields[0] = new(EcsLabelField, "changed", EcsValueKind.Int64, EcsValue.FromInt64(0));
        Check("ecs-public-array-data-and-schema-isolation", world.GetComponent(a, EcsScoreId).Get(EcsScoreField).Raw == 3 && world.GetComponent(b, EcsScoreId).Get(EcsScoreField).Raw == 4 && world.Schemas.All(s => s.Equals(EcsSchemas().Single(t => t.Id == s.Id))));
        EcsHold("ecs-add-existing", world.Save, () => world.Add(ha, EcsScore(5)), "ECS_COMPONENT_PRESENCE");
        EcsHold("ecs-set-absent", world.Save, () => world.Set(hb, EcsLabel("missing")), "ECS_COMPONENT_PRESENCE");
        EcsHold("ecs-value-range", world.Save, () => world.Set(ha, EcsScore(1001)), "ECS_VALUE_RANGE");
        EcsHold("ecs-lossy-unicode", world.Save, () => world.Set(ha, EcsLabel("\ud800")), "ECS_UNICODE");
        world.Add(ha, EcsReference(b));
        EcsHold("ecs-destroy-live-reference", world.Save, () => world.Destroy(hb), "ECS_REFERENCE_UNRESOLVED");
        world.QueueSet(ha, EcsReference(null)); world.QueueDestroy(hb); world.Step();
        var reused = world.Create(new(EcsEntity(3), "C"));
        Check("ecs-min-free-generation-reuse", reused.Index == hb.Index && reused.Generation == hb.Generation + 1 && world.Get(reused).Id == EcsEntity(3));
        EcsHold("ecs-old-handle-after-reuse", world.Save, () => world.Get(hb), "ECS_HANDLE_STALE");
        world.QueueCreate(new(EcsEntity(4), "forward-reference", [EcsReference(EcsEntity(5))])); world.QueueCreate(new(EcsEntity(5), "later-target")); world.Step();
        Check("ecs-final-batch-reference-resolution", world.GetComponent(EcsEntity(4), EcsReferenceId).Get(EcsReferenceField).Reference == EcsEntity(5));
        world.QueueCreate(new(EcsEntity(6), "first-valid")); world.QueueDestroy(ha); world.QueueDestroy(ha);
        EcsHold("ecs-fifo-late-structural-failure", world.Save, () => world.Step(), "ECS_HANDLE_STALE");
        Check("ecs-failed-pending-self-load", world.Save().AsSpan().SequenceEqual(EcsWorld.Load(world.Save()).Save()) && world.PendingCount == 3);
        world.ClearPending(); world.Remove(ha, EcsLabelId);
        Check("ecs-remove-component-intersection", world.Query(EcsLabelId).Length == 0);
        var capacity = new EcsWorld([EcsScoreSchema]);
        for (int i = 1; i <= EcsWorld.MaximumEntities; i++) capacity.Create(new(EcsEntity(i), "entity"));
        EcsHold("ecs-entity-capacity", capacity.Save, () => capacity.Create(new(EcsEntity(257), "overflow")), "ECS_ENTITY_COUNT");
        Check("ecs-capacity-full-allocator-roundtrip", capacity.Count == 256 && EcsWorld.Load(capacity.Save()).Save().AsSpan().SequenceEqual(capacity.Save()));
    }
    private static void EcsSystemChecks()
    {
        var id = EcsEntity(10); var world = new EcsWorld(EcsSchemas(), [new("double", writes: [EcsScoreId]), new("add", writes: [EcsScoreId], usesRandom: true)], seed: 7);
        world.Create(new(id, "system-target", [EcsScore(3), EcsLabel("kept")])); EcsSystemContext? retained = null;
        world.Step([new("add", c => { retained = c; c.Set(id, EcsScore(c.Get(id, EcsScoreId).Get(EcsScoreField).Raw + 1)); c.NextRandomUInt32(); }),
            new("double", c => c.Set(id, EcsScore(2 * c.Get(id, EcsScoreId).Get(EcsScoreField).Raw)))]);
        Check("ecs-fixed-system-order-independent-invocation-enumeration", world.GetComponent(id, EcsScoreId).Get(EcsScoreField).Raw == 7 && world.Tick == 1 && world.RngCursor == 1);
        Check("ecs-context-lease-expires", EcsCode(() => retained!.Get(id, EcsScoreId)) == "ECS_SYSTEM_CONTEXT_EXPIRED");
        EcsHold("ecs-system-undeclared-write", world.Save, () => world.Step([new("double", c => c.Set(id, EcsLabel("bad"))), new("add", _ => { })]), "ECS_SYSTEM_WRITE");
        EcsHold("ecs-system-undeclared-query", world.Save, () => world.Step([new("double", c => c.Query(EcsLabelId)), new("add", _ => { })]), "ECS_SYSTEM_READ");
        EcsHold("ecs-system-undeclared-rng", world.Save, () => world.Step([new("double", c => c.NextRandomUInt32()), new("add", _ => { })]), "ECS_SYSTEM_RNG");
        EcsHold("ecs-system-owner-reentry", world.Save, () => world.Step([new("double", _ => world.NextRandomUInt32()), new("add", _ => { })]), "ECS_REENTRANT_MUTATION");
        EcsHold("ecs-system-owner-read-bypasses-declaration", world.Save, () => world.Step([new("double", _ => world.GetComponent(id, EcsLabelId)), new("add", _ => { })]), "ECS_REENTRANT_MUTATION");
        EcsHold("ecs-system-enumeration-failure", world.Save, () => world.Step(EcsThrowingInvocations()), "ecs-fixture-enumeration");
        var failed = new EcsWorld([EcsScoreSchema], [new("rng", usesRandom: true)]);
        var h = failed.Create(new(EcsEntity(11), "queued")); failed.QueueDestroy(h); failed.QueueDestroy(h);
        EcsHold("ecs-rng-rolled-back-on-late-flush", failed.Save, () => failed.Step([new("rng", c => c.NextRandomUInt32())]), "ECS_HANDLE_STALE");
        var random = new EcsWorld([EcsScoreSchema], seed: ulong.MaxValue); BigInteger expected = ulong.MaxValue, mask = (BigInteger.One << 64) - 1;
        for (int i = 0; i < 129; i++)
        {
            expected = (expected * BigInteger.Parse("6364136223846793005", CultureInfo.InvariantCulture) + BigInteger.Parse("1442695040888963407", CultureInfo.InvariantCulture)) & mask;
            uint actual = random.NextRandomUInt32();
            Check("ecs-independent-integer-rng-" + i, actual == (uint)(expected >> 32) && random.RngState == (ulong)expected && random.RngCursor == (ulong)i + 1);
            if ((i & 15) == 0) random = EcsWorld.Load(random.Save());
        }
        Payload.Add("ecs-rng\t" + random.RngState + "\t" + random.RngCursor);
        var structural = new EcsWorld([EcsScoreSchema], [new("spawn", writes: [EcsScoreId], allowsStructure: true)]);
        structural.Step([new("spawn", c => c.Queue(new(EcsCommandKind.Create, Entity: new(EcsEntity(12), "system-spawn", [EcsScore(2)]))))]);
        Check("ecs-system-deferred-structure", structural.Get(EcsEntity(12)).Components.Single().Get(EcsScoreField).Raw == 2);
        var destroyScope = new EcsWorld([EcsScoreSchema, EcsLabelSchema], [new("destroy", writes: [EcsScoreId], allowsStructure: true)]);
        var destroyHandle = destroyScope.Create(new(EcsEntity(13), "later-added-component", [EcsScore(1)])); destroyScope.QueueAdd(destroyHandle, EcsLabel("pending"));
        EcsHold("ecs-system-destroy-pending-add-access", destroyScope.Save,
            () => destroyScope.Step([new("destroy", c => c.Queue(new(EcsCommandKind.Destroy, destroyHandle)))]), "ECS_SYSTEM_WRITE");
    }
    private static void EcsSnapshotChecks()
    {
        var world = new EcsWorld(EcsSchemas(), seed: 19); world.Create(new(EcsEntity(20), "snapshot", [EcsScore(8), EcsLabel("原本")])); world.NextRandomUInt32();
        var bytes = world.Save();
        Check("ecs-full-snapshot-roundtrip", bytes.AsSpan().SequenceEqual(EcsWorld.Load(bytes).Save()));
        void Reject(string name, Action<byte[]> mutate, bool rehash = true)
        { var bad = (byte[])bytes.Clone(); mutate(bad); if (rehash) EcsRehash(bad); EcsHold(name, world.Save, () => world.Restore(bad)); }
        Reject("ecs-snapshot-old-hash", b => b[64] ^= 1, false);
        Reject("ecs-snapshot-negative-tick", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(48), -1));
        Reject("ecs-snapshot-rng-cursor-incoherent", b => b[64] ^= 1);
        Reject("ecs-snapshot-slot-bound-before-allocation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(80), uint.MaxValue));
        Reject("ecs-snapshot-command-bound-before-allocation", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(84), uint.MaxValue));
        Reject("ecs-snapshot-registry-length-bound", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(44), uint.MaxValue));
        Reject("ecs-snapshot-registry-fingerprint", b => b[12] ^= 1);
        Reject("ecs-snapshot-strict-alive-flag", b => b[88 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(44)) + 4] = 2);
        Reject("ecs-snapshot-generation-zero", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(88 + BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(44))), 0));
        var different = new EcsWorld([new(EcsScoreId, "score", 2, [new(EcsScoreField, "value", EcsValueKind.Int64, EcsValue.FromInt64(0))]), EcsLabelSchema, EcsReferenceSchema], seed: 19);
        EcsHold("ecs-restore-schema-change", world.Save, () => world.Restore(different.Save()), "ECS_RESTORE_SCHEMA");
        Payload.Add("ecs-snapshot\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes));
    }
    private static void EcsAcceptedSnapshotChecks()
    {
        var actor = EcsEntity(60); var removed = EcsEntity(61); var replacement = EcsEntity(62);
        var world = new EcsWorld(EcsSchemas(), seed: 67);
        var handle = world.Create(new(actor, "snapshot-owner", [EcsScore(7), EcsLabel("source")]));
        var released = world.Create(new(removed, "released")); world.Destroy(released);
        world.QueueSet(handle, EcsScore(18)); world.NextRandomUInt32();
        byte[] accepted = world.Save(); var fork = world.Fork(); var reference = EcsWorld.Load(accepted);
        byte[] exposed = world.Save(); exposed[0] ^= 1;
        Check("ecs-accepted-snapshot-caller-bytes-and-fork-owned", accepted.AsSpan().SequenceEqual(world.Save())
            && accepted.AsSpan().SequenceEqual(fork.Save()));

        world.Set(handle, EcsScore(5)); var changed = EcsWorld.Load(world.Save());
        Check("ecs-accepted-save-reflects-set-with-pending-rng-and-allocator", changed.GetComponent(actor, EcsScoreId).Get(EcsScoreField).Raw == 5
            && changed.PendingCount == 1 && changed.RngCursor == 1 && changed.Tick == 0);
        byte[] owner = world.Save(); fork.ClearPending(); fork.NextRandomUInt32();
        fork.SetComponents([new(handle, EcsScore(21)), new(handle, EcsLabel("forked"))]);
        var forkState = EcsWorld.Load(fork.Save());
        Check("ecs-accepted-fork-save-reflects-batch-clear-and-rng", forkState.GetComponent(actor, EcsScoreId).Get(EcsScoreField).Raw == 21
            && forkState.GetComponent(actor, EcsLabelId).Get(EcsLabelField).Text == "forked" && forkState.PendingCount == 0 && forkState.RngCursor == 2);
        fork.Remove(handle, EcsLabelId);
        Check("ecs-accepted-save-reflects-remove", !EcsWorld.Load(fork.Save()).HasComponent(actor, EcsLabelId));
        fork.Add(handle, EcsLabel("returned"));
        Check("ecs-accepted-save-reflects-add", EcsWorld.Load(fork.Save()).GetComponent(actor, EcsLabelId).Get(EcsLabelField).Text == "returned");
        Check("ecs-accepted-fork-edits-retain-other-complete-owner", owner.AsSpan().SequenceEqual(world.Save()));

        byte[] restore = (byte[])accepted.Clone(); world.Restore(restore); restore[0] ^= 1;
        Check("ecs-accepted-restore-replaces-state-with-owned-bytes", accepted.AsSpan().SequenceEqual(world.Save()));
        world.Step(); reference.Step(); var stepped = EcsWorld.Load(world.Save());
        Check("ecs-accepted-save-reflects-step-and-fifo", stepped.Tick == 1 && stepped.PendingCount == 0
            && stepped.GetComponent(actor, EcsScoreId).Get(EcsScoreField).Raw == 18 && stepped.RngCursor == 1
            && reference.Save().AsSpan().SequenceEqual(world.Save()));
        world.Destroy(handle); reference.Destroy(handle);
        var created = world.Create(new(replacement, "replacement", [EcsScore(9)])); reference.Create(new(replacement, "replacement", [EcsScore(9)]));
        Check("ecs-accepted-save-reflects-destroy-create-generation", created.Index == handle.Index && created.Generation == handle.Generation + 1
            && EcsWorld.Load(world.Save()).Get(replacement).Handle == created && reference.Save().AsSpan().SequenceEqual(world.Save()));
    }
    private static void EcsLateFailureRetryChecks()
    {
        foreach (int workers in new[] { 0, 2 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers);
            var actor = EcsEntity(70); var released = EcsEntity(71); var pending = EcsEntity(72); var reused = EcsEntity(73);
            var world = new EcsWorld([EcsScoreSchema], [new("rng-write", writes: [EcsScoreId], usesRandom: true)], seed: 71);
            var actorHandle = world.Create(new(actor, "late-failure", [EcsScore(3)]));
            var freeHandle = world.Create(new(released, "free-slot")); world.Destroy(freeHandle);
            world.QueueCreate(new(pending, "pending-create", [EcsScore(10)])); world.QueueDestroy(actorHandle); world.QueueDestroy(actorHandle);
            byte[] before = world.Save(); var reference = EcsWorld.Load(before);
            EcsSystemInvocation[] Calls() => [new("rng-write", context => { context.Set(actor, EcsScore(4)); context.NextRandomUInt32(); })];
            void Step(EcsWorld selected) { if (scheduler is null) selected.Step(Calls()); else selected.StepJobs(scheduler, Calls()); }
            EcsHold($"ecs-workers-{workers}-late-allocator-rng-fifo-failure", world.Save, () => Step(world), "ECS_HANDLE_STALE");
            world.ClearPending(); reference.ClearPending();
            foreach (var selected in new[] { world, reference })
            { selected.QueueCreate(new(pending, "pending-create", [EcsScore(10)])); selected.QueueDestroy(actorHandle); }
            Step(world); reference.Step(Calls());
            Check($"ecs-workers-{workers}-late-failure-retry-fresh-load-complete-save", reference.Save().AsSpan().SequenceEqual(world.Save())
                && world.Tick == 1 && world.PendingCount == 0 && world.RngCursor == 1
                && world.Get(pending).Handle == new EcsEntityHandle(freeHandle.Index, freeHandle.Generation + 1));
            var created = world.Create(new(reused, "after-retry")); reference.Create(new(reused, "after-retry"));
            Check($"ecs-workers-{workers}-failed-allocator-reuse-retained", created == new EcsEntityHandle(actorHandle.Index, actorHandle.Generation + 1)
                && reference.Save().AsSpan().SequenceEqual(world.Save()));
        }
    }
    private static void EcsPhysicsChecks()
    {
        var physics = SessionFixture(); var adapter = new EcsPhysicsSession(physics, EcsSchemas(), seed: 23); var actor = physics.ControllerEntity;
        Check("ecs-physics-root-count-and-plane-no-pose", adapter.Entities.Length == physics.Bindings.Length && !adapter.World.HasComponent(SessionEntity(200), EcsPhysicsSession.PoseComponentId));
        adapter.TryGetHandle(actor, out var actorHandle);
        EcsHold("ecs-physics-root-destroy", adapter.Save, () => adapter.QueueDestroy(actorHandle), "ECS_PHYSICS_PINNED_ROOT");
        EcsHold("ecs-physics-pose-write", adapter.Save, () => adapter.QueueSet(actorHandle, adapter.GetComponent(actor, EcsPhysicsSession.PoseComponentId)), "ECS_PHYSICS_PROTECTED_COMPONENT");
        EcsHold("ecs-physics-binding-remove", adapter.Save, () => adapter.QueueRemove(actorHandle, EcsPhysicsSession.BindingComponentId), "ECS_PHYSICS_PROTECTED_COMPONENT");
        EcsHold("ecs-physics-forged-new-pose", adapter.Save, () => adapter.QueueCreate(new(EcsEntity(30), "forged", [EcsPhysicsSession.PoseSchema.DefaultComponent()])), "ECS_PHYSICS_PROTECTED_COMPONENT");
        adapter.QueueCreate(new(EcsEntity(31), "pickup", [EcsScore(3), EcsLabel("owned")]));
        SessionQueue(physics); adapter.SynchronizePending(physics);
        Check("ecs-physics-pending-single-authority", adapter.Physics.Save().AsSpan().SequenceEqual(physics.Save()) && adapter.World.PendingCount == 1);
        var independent = adapter.World; independent.ClearPending(); independent.NextRandomUInt32();
        Check("ecs-physics-public-world-clone", adapter.World.PendingCount == 1 && adapter.World.RngCursor == 0);
        var result = physics.Step(); adapter.AdvanceTo(physics);
        Check("ecs-physics-external-driver-commit-and-mirror", adapter.Tick == 1 && adapter.World.Tick == 1 && adapter.Get(EcsEntity(31)).Components.Length == 2
            && adapter.GetComponent(actor, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == result.Poses.Single(p => p.EntityId == actor).Position.XRaw
            && adapter.Physics.Save().AsSpan().SequenceEqual(physics.Save()));
        EcsHold("ecs-physics-advance-same-tick", adapter.Save, () => adapter.AdvanceTo(physics), "ECS_PHYSICS_TICK");
        EcsHold("ecs-physics-pending-wrong-tick", adapter.Save, () => adapter.SynchronizePending(SessionFixture()), "ECS_PHYSICS_PENDING_STATE");
        adapter.TryGetHandle(EcsEntity(31), out var pickup); adapter.QueueDestroy(pickup); SessionQueue(physics); adapter.UpdatePending(physics); physics.Step(); adapter.Publish(physics);
        adapter.QueueCreate(new(EcsEntity(32), "replacement")); SessionQueue(physics); adapter.SynchronizePending(physics); physics.Step(); adapter.AdvanceTo(physics);
        adapter.TryGetHandle(EcsEntity(32), out var replacement);
        Check("ecs-physics-nonphysical-allocator-reuse", replacement.Index == pickup.Index && replacement.Generation == pickup.Generation + 1);
        var before = adapter.Save(); var world = adapter.World; world.TryGetHandle(actor, out var rootHandle);
        var old = world.GetComponent(actor, EcsPhysicsSession.PoseComponentId);
        world.Set(rootHandle, new(old.ComponentId, old.Fields.Select(f => f.FieldId == EcsPhysicsSession.PositionXField ? f with { Value = EcsValue.FromInt64(f.Value.Raw + 1) } : f)));
        var changed = world.Save(); int ecsLength = BinaryPrimitives.ReadInt32LittleEndian(before.AsSpan(44));
        Check("ecs-physics-mirror-corruption-equal-wire-length", changed.Length == ecsLength);
        changed.CopyTo(before, 52); EcsRehash(before);
        EcsHold("ecs-physics-rehashed-mirror-corruption", adapter.Save, () => adapter.Restore(before), "ECS_PHYSICS_MIRROR");
        Check("ecs-physics-full-self-roundtrip", adapter.Save().AsSpan().SequenceEqual(EcsPhysicsSession.Load(adapter.Save()).Save()));
    }
    private static void EcsResumeInput(EcsPhysicsSession adapter)
    {
        var physics = adapter.Physics; SessionQueue(physics); adapter.SynchronizePending(physics);
        adapter.NextRandomUInt32(); physics.Step(); adapter.AdvanceTo(physics);
    }
    private static void EcsResumeRecord(EcsPhysicsSession adapter)
    {
        var bytes = adapter.Save(); Payload.Add("ecs-physics\t" + adapter.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes));
    }
    private static void EcsResumeChecks(string output)
    {
        var adapter = new EcsPhysicsSession(SessionFixture(), EcsSchemas(), seed: 31);
        adapter.QueueCreate(new(EcsEntity(40), "checkpoint-pickup", [EcsScore(17), EcsLabel("checkpoint")]));
        for (int i = 0; i < 32; i++) EcsResumeInput(adapter);
        var pending = adapter.Physics; SessionQueue(pending); adapter.SynchronizePending(pending);
        adapter.QueueCreate(new(EcsEntity(41), "pending-create", [EcsReference(EcsEntity(40))]));
        var snapshot = adapter.Save(); File.WriteAllBytes(Path.Combine(output, "ecs-resume.bin"), snapshot);
        var replay = EcsPhysicsSession.Load(snapshot); int row = Payload.Count;
        for (int i = 0; i < 128; i++)
        {
            EcsResumeInput(adapter); EcsResumeInput(replay);
            Check("ecs-physics-128-full-state-resume-" + i, adapter.Save().AsSpan().SequenceEqual(replay.Save()));
            EcsResumeRecord(adapter);
        }
        File.WriteAllText(Path.Combine(output, "ecs-resume-expected.tsv"), string.Join('\n', Payload.Skip(row)) + "\n", new System.Text.UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "ecs-resume-final.bin"), adapter.Save());
    }
    private static void ResumeEcs(string path, string output)
    {
        var adapter = EcsPhysicsSession.Load(File.ReadAllBytes(path));
        for (int i = 0; i < 128; i++) { EcsResumeInput(adapter); EcsResumeRecord(adapter); }
        File.WriteAllBytes(Path.Combine(output, "final.bin"), adapter.Save()); Check("new-process-ecs-physics-128-suffix-completed", true);
    }
}
