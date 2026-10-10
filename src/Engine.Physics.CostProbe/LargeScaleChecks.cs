using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.CostProbe;

/// <summary>Large profiles are optional on the baseline; this source also compiles at3ac0842.</summary>
public static class LargeScaleChecks
{
    private const long S = Fix64.Scale;
    private const ulong Seed = 0x5363616c65;
    private const uint FloorId = 1_000_000;
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type? EcsProfileType = typeof(EcsWorld).Assembly.GetType("Engine.Simulation.EcsScaleProfile");
    private static readonly ComponentId CounterId = ComponentId.Parse("7b720000-0000-4000-8000-000000000001");
    private static readonly FieldId NumberId = FieldId.Parse("7b730000-0000-4000-8000-000000000001");
    private static EcsComponentSchema CounterSchema => new(CounterId, "large-counter", 1, [new(NumberId, "number", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static EcsComponent Counter(long value) => new(CounterId, [new(NumberId, EcsValue.FromInt64(value))]);
    private static EntityId Entity(uint id) => EntityId.Parse($"7b710000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id) => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)),
        new((id - 1) % 64 * 2 * S, 4 * S, (id - 1) / 64 * 2 * S), new((id % 3 + 1) * S / 128, 0, 0), PhysicsQuaternion.Identity, default));
    private static RigidDynamicsWorld Physics(int count, RigidWorldScaleProfile profile) => new(Enumerable.Range(1, count).Select(i => Body((uint)i)), [new(FloorId, PhysicsVector3.UnitY, 0)], scaleProfile: profile);
    private static MutableRigidSession Session(RigidDynamicsWorld world, bool systems = false) => new(world,
        world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(FloorId), FloorId)),
        extraSchemas: [CounterSchema], seed: Seed, systems: systems ? [new("rng", reads: [EcsPhysicsSession.PoseComponentId], usesRandom: true), new("drain")] : null);
    private static MutableRigidBodyCreation[] Creations(uint first, int count) => Enumerable.Range(0, count).Select(i =>
    { uint id = first + (uint)i; return new MutableRigidBodyCreation(new(Entity(id), "large/body/" + id), new(Body(id))); }).ToArray();
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static EcsEntityHandle Handle(MutableRigidSession session, uint id)
    { Require(session.TryGetHandle(Entity(id), out var handle), "large-handle-" + id); return handle; }
    private static RigidDynamicsWorld OwnedPhysics(MutableRigidSession session) => (RigidDynamicsWorld)typeof(MutableRigidSession).GetField("_physics", Members)!.GetValue(session)!;
    private static EcsWorld OwnedEcs(MutableRigidSession session) => (EcsWorld)typeof(MutableRigidSession).GetField("_ecs", Members)!.GetValue(session)!;
    private static object Read(object owner, string name) => owner.GetType().GetProperty(name, Members)?.GetValue(owner)
        ?? owner.GetType().GetField(name, Members)?.GetValue(owner) ?? throw new InvalidOperationException("large-member:" + name);
    private static int Limit(object owner, string name) => Convert.ToInt32(Read(owner, name));
    private static object Limits(Type type, RigidWorldScaleProfile? profile) => type.GetMethod("GetScaleLimits", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [profile])!;
    private static EcsWorld Ecs(int profile)
    {
        var type = EcsProfileType ?? throw new InvalidOperationException("large-ecs-profile-missing"); var constructor = typeof(EcsWorld).GetConstructors().Single(c => c.GetParameters().Length == 4);
        return (EcsWorld)constructor.Invoke([new[] { CounterSchema }, null, Seed, Enum.ToObject(type, profile)]);
    }
    private static bool Available => Enum.IsDefined(typeof(RigidWorldScaleProfile), (RigidWorldScaleProfile)2)
        && Enum.IsDefined(typeof(RigidWorldScaleProfile), (RigidWorldScaleProfile)3) && EcsProfileType is not null && typeof(MutableRigidSession).GetMethod("GetScaleLimits") is not null;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> strings)
    { var values = strings.ToArray(); using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); w.Write(values.Length); foreach (var value in values) w.Write(value); w.Flush(); return Hash(stream.ToArray()); }
    private static string Events(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        byte[] dynamics = ComparisonRunner.Events(result.Dynamics); w.Write(dynamics.Length); w.Write(dynamics); w.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents)
        { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); }
        w.Flush(); return Hash(stream.ToArray());
    }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception error) { while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException; return error.GetType().Name + ":" + error.Message; } }
    private static byte[] Edit(byte[] source, int offset, int value)
    { var bytes = (byte[])source.Clone(); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, 4), value); SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static byte[] Flip(byte[] source, int offset)
    { var bytes = (byte[])source.Clone(); bytes[offset] ^= 1; SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private sealed record Measurement(string Name, double Milliseconds, long CoordinatorAllocatedBytes, int Gen0, int Gen1, int Gen2);
    private static T Time<T>(string name, Func<T> action, List<Measurement> rows)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2); long start = Stopwatch.GetTimestamp(); T result = action();
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        rows.Add(new(name, ms, bytes, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2)); return result;
    }
    private static void Time(string name, Action action, List<Measurement> rows) => _ = Time(name, () => { action(); return true; }, rows);

    public static string Run() => RunCore(false);
    public static string RunBurst() => RunCore(true);
    private static string RunCore(bool burstOnly)
    {
        var checks = new List<string>(); var rejections = new List<(string Name, string Error)>(); var common = new SortedDictionary<string, string>(); var hashes = new SortedDictionary<string, string>();
        var metrics = new List<Measurement>(); var lengths = new SortedDictionary<string, int>(); var profileRows = new List<(int Profile, int Bodies, int Ecs, int Pending, int Payload, int Snapshot)>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void Reject(Action action, string name, string code)
        { string error = Failure(action); Check(error.EndsWith(":" + code, StringComparison.Ordinal), name); rejections.Add((name, error)); }
        void Held(MutableRigidSession session, Action action, string name, string code)
        { byte[] before = session.Save(); Reject(action, name, code); Check(before.AsSpan().SequenceEqual(session.Save()), name + "-fullsave-held"); }
        byte[] Save(MutableRigidSession session, string name, bool measured = false)
        { var bytes = measured ? Time(name + "-save", session.Save, metrics) : session.Save(); hashes[name] = Hash(bytes); lengths[name] = bytes.Length; return bytes; }

        var oldWorld = Physics(256, RigidWorldScaleProfile.Test256); var oldWorldBytes = oldWorld.Save();
        Check(oldWorld.BodyCapacity == 256 && EcsWorld.MaximumEntities == 256 && MutableRigidSession.MaximumPendingCommands == 64, "old-declared-body-ecs-fifo-limits-retained");
        Reject(() => _ = Physics(257, RigidWorldScaleProfile.Test256), "old-test256-body257-refused", "CONTACT_COUNT");
        var oldEcs = new EcsWorld([CounterSchema], seed: Seed); byte[] oldEcsBytes = oldEcs.Save();
        Reject(() => oldEcs.CreateEntities(Enumerable.Range(1, 257).Select(i => new EcsEntityDefinition(Entity((uint)i), "old/" + i))), "old-default-ecs257-refused", "ECS_ENTITY_COUNT");
        Check(oldEcs.Save().AsSpan().SequenceEqual(oldEcsBytes), "old-default-ecs-overflow-fullsave-held");
        var oldSession = Session(Physics(1, RigidWorldScaleProfile.Test256));
        Held(oldSession, () => oldSession.QueueCreateBodies(Creations(2, 65)), "old-test256-fifo65-refused", "MUTABLE_PENDING_COUNT");
        common.Add("old-test256-world", Hash(oldWorldBytes)); common.Add("old-default-ecs", Hash(oldEcsBytes)); common.Add("old-test256-session", Hash(oldSession.Save()));

        if (Available)
        {
            if (!burstOnly)
            {
            foreach (int profile in new[] { 2, 3 })
            {
                var physics = Physics(1, (RigidWorldScaleProfile)profile); var session = Session(physics); var ecs = OwnedEcs(session);
                var worldLimits = Limits(typeof(RigidDynamicsWorld), (RigidWorldScaleProfile)profile); var sessionLimits = Limits(typeof(MutableRigidSession), (RigidWorldScaleProfile)profile);
                int capacity = profile == 2 ? 1024 : 4096, entity = profile == 2 ? 2048 : 8192, pending = profile == 2 ? 1024 : 4096, payload = (profile == 2 ? 4 : 8) * 1024 * 1024, snapshot = (profile == 2 ? 32 : 48) * 1024 * 1024;
                Check(Limit(worldLimits, "Bodies") == capacity && Limit(worldLimits, "Colliders") == capacity + 32 && Limit(worldLimits, "Candidates") == 262144
                    && Limit(worldLimits, "Contacts") == 65536 && Limit(worldLimits, "PersistentContacts") == 65536 && Limit(worldLimits, "Triggers") == 65536
                    && Limit(worldLimits, "DisabledPairs") == 262144 && Limit(worldLimits, "SnapshotBytes") == 16 * 1024 * 1024, "large-world-limits-profile" + profile);
                Check(Limit(sessionLimits, "EntityCapacity") == entity && Limit(sessionLimits, "PendingCapacity") == pending && Limit(sessionLimits, "PendingPayloadByteCapacity") == payload && Limit(sessionLimits, "SnapshotByteCapacity") == snapshot,
                    "large-session-declared-limits-profile" + profile);
                Check(Limit(session, "EntityCapacity") == entity && Limit(session, "PendingCapacity") == pending && Limit(session, "PendingPayloadByteCapacity") == payload && Limit(session, "SnapshotByteCapacity") == snapshot,
                    "large-session-instance-limits-profile" + profile);
                Check(Limit(ecs, "EntityCapacity") == entity && Limit(ecs, "PendingCapacity") == entity && Limit(ecs, "SnapshotByteCapacity") == (profile == 2 ? 8 : 16) * 1024 * 1024 && Convert.ToUInt32(Read(ecs, "ScaleProfile")) == profile - 1,
                    "large-session-ecs-profile-map" + profile);
                profileRows.Add((profile, capacity, entity, pending, payload, snapshot));
                byte[] wb = physics.Save(), eb = ecs.Save(), sb = session.Save();
                Check(wb.AsSpan(0, 8).SequenceEqual("PHYSCL37"u8) && eb.AsSpan(0, 8).SequenceEqual("ECSWRL02"u8) && sb.AsSpan(0, 8).SequenceEqual("RIGSES37"u8), "large-explicit-codecs-profile" + profile);
                Check(wb.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(wb).Save()) && eb.AsSpan().SequenceEqual(EcsWorld.Load(eb).Save()) && sb.AsSpan().SequenceEqual(MutableRigidSession.Load(sb).Save()), "large-small-canonical-profile" + profile);
                Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, 44, 999)), "world-profile-invalid-" + profile, "WORLD_SCALE_PROFILE");
                Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, 8, 38)), "world-version-invalid-" + profile, "WORLD_SCALE_SNAPSHOT_FORMAT");
                Reject(() => _ = RigidDynamicsWorld.Load(Flip(wb, 12)), "world-fingerprint-invalid-" + profile, "WORLD_SCALE_SNAPSHOT_FORMAT");
                for (int offset = 48; offset <= 76; offset += 4)
                { int at = offset; Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, at, BinaryPrimitives.ReadInt32LittleEndian(wb.AsSpan(at, 4)) + 1)), "world-limit-invalid-" + profile + "-" + at, "WORLD_SCALE_SNAPSHOT_LIMITS"); }
                Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, 133, capacity + 1)), "world-bodycount-allocation-guard-" + profile, "DYNAMICS_SNAPSHOT_COUNT");
                Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, 149, 65537)), "world-contactcount-allocation-guard-" + profile, "DYNAMICS_SNAPSHOT_COUNT");
                Reject(() => _ = RigidDynamicsWorld.Load(Edit(wb, wb.Length - 40, 65537)), "world-triggercount-allocation-guard-" + profile, "DYNAMICS_SNAPSHOT_COUNT");
                Reject(() => _ = EcsWorld.Load(Edit(eb, 44, 999)), "ecs-profile-invalid-" + profile, "ECS_SCALE_PROFILE");
                Reject(() => _ = EcsWorld.Load(Edit(eb, 8, 3)), "ecs-version-invalid-" + profile, "ECS_SNAPSHOT_FORMAT");
                Reject(() => _ = EcsWorld.Load(Flip(eb, 60)), "ecs-profile-fingerprint-invalid-" + profile, "ECS_SCALE_FINGERPRINT");
                for (int offset = 48; offset <= 56; offset += 4)
                { int at = offset; Reject(() => _ = EcsWorld.Load(Edit(eb, at, BinaryPrimitives.ReadInt32LittleEndian(eb.AsSpan(at, 4)) + 1)), "ecs-limit-invalid-" + profile + "-" + at, "ECS_SCALE_LIMITS"); }
                Reject(() => _ = EcsWorld.Load(Edit(eb, 128, entity + 1)), "ecs-slots-allocation-guard-" + profile, "ECS_SNAPSHOT_COUNT");
                Reject(() => _ = EcsWorld.Load(Edit(eb, 132, entity + 1)), "ecs-pending-allocation-guard-" + profile, "ECS_SNAPSHOT_COUNT");
                Reject(() => _ = MutableRigidSession.Load(Edit(sb, 76, 999)), "session-profile-invalid-" + profile, "MUTABLE_SCALE_PROFILE");
                Reject(() => _ = MutableRigidSession.Load(Edit(sb, 8, 38)), "session-version-invalid-" + profile, "MUTABLE_SNAPSHOT_FORMAT");
                Reject(() => _ = MutableRigidSession.Load(Flip(sb, 12)), "session-profile-fingerprint-invalid-" + profile, "MUTABLE_SCALE_FINGERPRINT");
                for (int offset = 80; offset <= 92; offset += 4)
                { int at = offset; Reject(() => _ = MutableRigidSession.Load(Edit(sb, at, BinaryPrimitives.ReadInt32LittleEndian(sb.AsSpan(at, 4)) + 1)), "session-limit-invalid-" + profile + "-" + at, "MUTABLE_SCALE_LIMITS"); }
                Reject(() => _ = MutableRigidSession.Load(Edit(sb, 113, pending + 1)), "session-pending-allocation-guard-" + profile, "MUTABLE_SNAPSHOT_COUNT");
            }
            var restorePhysics = Physics(1, (RigidWorldScaleProfile)2); byte[] restoreWorld = restorePhysics.Save();
            Reject(() => restorePhysics.Restore(Physics(1, (RigidWorldScaleProfile)3).Save()), "world-restore-other-profile-refused", "DYNAMICS_SNAPSHOT_TOPOLOGY");
            Check(restoreWorld.AsSpan().SequenceEqual(restorePhysics.Save()), "world-restore-profile-fullsave-held");
            var restoreEcs = Ecs(1); byte[] restoreEcsBytes = restoreEcs.Save(); Reject(() => restoreEcs.Restore(Ecs(2).Save()), "ecs-restore-other-profile-refused", "ECS_RESTORE_SCHEMA");
            Check(restoreEcs.Save().AsSpan().SequenceEqual(restoreEcsBytes), "ecs-restore-profile-fullsave-held");
            var restoreSession = Session(Physics(1, (RigidWorldScaleProfile)2)); Held(restoreSession, () => restoreSession.Restore(Session(Physics(1, (RigidWorldScaleProfile)3)).Save()), "session-restore-other-profile-refused", "MUTABLE_RESTORE_PROFILE");
            Reject(() => _ = Physics(1025, (RigidWorldScaleProfile)2), "world-test1024-body1025-refused", "CONTACT_COUNT");
            var ecsBoundary = Ecs(1); ecsBoundary.CreateEntities(Enumerable.Range(1, 2048).Select(i => new EcsEntityDefinition(Entity((uint)i), "capacity/" + i))); byte[] ecsBoundaryBytes = ecsBoundary.Save();
            Check(ecsBoundary.Get(Entity(2048)).Handle.Index == 2047, "ecs2048-full-handle-last-slot"); Reject(() => ecsBoundary.Create(new(Entity(2049), "overflow")), "ecs2048-entity2049-refused", "ECS_ENTITY_COUNT");
            Check(ecsBoundaryBytes.AsSpan().SequenceEqual(ecsBoundary.Save()), "ecs2048-overflow-fullsave-held");
            var fifo = Session(Physics(1, (RigidWorldScaleProfile)2));
            for (uint i = 20000; i < 21024; i++) fifo.QueueCreate(new(Entity(i), "pending/" + i));
            Check(fifo.PendingCount == 1024, "large-fifo1024-accepted"); Held(fifo, () => fifo.QueueCreate(new(Entity(21024), "overflow")), "large-fifo1025-refused", "MUTABLE_PENDING_COUNT");
            Check(fifo.Save().AsSpan().SequenceEqual(MutableRigidSession.Load(fifo.Save()).Save()), "large-full-pending-canonical");

            // Test the exact enumeration guard using a small diagnostic capacity;
            // never send a4096-dense world through narrowphase or the solver.
            var dense = new RigidContactWorld(Enumerable.Range(1, 6).Select(i => Body((uint)i) with { State = Body((uint)i).State with { Position = default } })); var fullPairs = dense.CandidatePairs;
            object index = typeof(RigidContactWorld).GetField("_bodySpatialIndex", Members)!.GetValue(dense)!; var bounded = index.GetType().GetMethod("PairsBounded", Members)!;
            Reject(() => _ = bounded.Invoke(index, [null, false, 3]), "candidate-enumeration-cap3-before-full-output", "WORLD_SCALE_CANDIDATE_COUNT");
            Check(((CollisionPair[])bounded.Invoke(index, [null, false, 15])!).SequenceEqual(fullPairs) && fullPairs.Length == 15, "candidate-exact-cap15-and-retry");
            }

            var thousand = Session(Physics(1, (RigidWorldScaleProfile)2), true); var input999 = Creations(2, 999);
            Time("1000-queue-create999", () => thousand.QueueCreateBodies(input999), metrics); byte[] queued = Save(thousand, "1000-pending-create999"); var queuedReplay = MutableRigidSession.Load(queued);
            var created = Time("1000-flush-create999-stepchanges", () => thousand.StepChanges(systems: Good()), metrics); var createdReplay = queuedReplay.StepChanges(systems: Good());
            Check(created.Ecs.CreatedEntities.Length == 999 && OwnedPhysics(thousand).Bodies.Length == 1000 && OwnedEcs(thousand).Entities.Length == 1001, "1000-batch-created-complete-counts");
            byte[] createdBytes = Save(thousand, "1000-created", true); var createdLoad = Time("1000-created-load", () => MutableRigidSession.Load(createdBytes), metrics);
            Check(createdBytes.AsSpan().SequenceEqual(createdLoad.Save()) && createdBytes.AsSpan().SequenceEqual(queuedReplay.Save()) && Events(created) == Events(createdReplay), "1000-pending-resume-and-canonical");
            hashes.Add("1000-created-events", Events(created));
            var priorHandles = Enumerable.Range(2, 999).Select(i => Handle(thousand, (uint)i)).ToArray();
            Time("1000-queue-destroy999", () => thousand.QueueDestroyBodies(priorHandles), metrics);
            var destroyed = Time("1000-flush-destroy999-stepchanges", () => thousand.StepChanges(systems: Good()), metrics);
            Check(destroyed.Ecs.DestroyedEntities.Length == 999 && OwnedPhysics(thousand).Bodies.Length == 1 && OwnedEcs(thousand).Entities.Length == 2, "1000-destroy999-sentinel-and-plane-held");
            Save(thousand, "1000-after-destroy999"); Time("1000-queue-recreate999", () => thousand.QueueCreateBodies(input999), metrics);
            hashes.Add("1000-destroyed-events", Events(destroyed));
            var recreated = Time("1000-flush-recreate999-stepchanges", () => thousand.StepChanges(systems: Good()), metrics);
            var newHandles = Enumerable.Range(2, 999).Select(i => Handle(thousand, (uint)i)).ToArray();
            Check(recreated.Ecs.CreatedEntities.Length == 999 && newHandles.Zip(priorHandles).All(p => p.First.Index == p.Second.Index && p.First.Generation != p.Second.Generation), "1000-same-uuid-reuses-slot-with-new-generation");
            Held(thousand, () => _ = thousand.Get(priorHandles[0]), "1000-old-full-handle-refused", "ECS_HANDLE_STALE"); Save(thousand, "1000-after-recreate999");
            hashes.Add("1000-recreated-events", Events(recreated));

            // Late ECS refusal happens after the large physical candidate, Mirror,
            // FIFO command and RNG execution, with all worker callbacks drained.
            thousand.QueueCreate(new(Entity(50000), "late/note")); byte[] failureBefore = Save(thousand, "1000-late-pending"); ulong cursor = OwnedEcs(thousand).RngCursor; int drains = 0; bool reached = false;
            using (var jobs = new JobScheduler(4))
            {
                string error = Failure(() => thousand.StepChangesJobs(jobs, systems: [new("rng", c => { reached = c.Tick == 4; c.NextRandomUInt32(); throw new InvalidOperationException("large-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
                Check(error.Length != 0 && reached && Volatile.Read(ref drains) == 1, "1000-late-ecs-failure-after-candidate-drains");
                Check(failureBefore.AsSpan().SequenceEqual(thousand.Save()) && thousand.PendingCount == 1 && OwnedEcs(thousand).RngCursor == cursor, "1000-late-failure-fullsave-pending-rng-held");
                var retry = MutableRigidSession.Load(failureBefore); var a = retry.StepChanges(systems: Good()); var b = thousand.StepChangesJobs(jobs, systems: Good());
                Check(thousand.Save().AsSpan().SequenceEqual(retry.Save()) && Events(a) == Events(b), "1000-late-retry-serial-jobs4-save-events");
                hashes.Add("1000-late-retry-events", Events(b));
            }
            Save(thousand, "1000-late-retry");

            var shortStep = MutableRigidSession.Load(createdBytes);
            for (int i = 0; i < 2; i++) shortStep.StepChanges(systems: Good());
            for (int i = 0; i < 4; i++) _ = Time("1000-steady-stepchanges-tick" + (shortStep.Tick + 1), () => shortStep.StepChanges(systems: Good()), metrics);
            Save(shortStep, "1000-steady-short-final");

            if (!burstOnly)
            {
            var continuous = Session(Physics(1000, (RigidWorldScaleProfile)2), true); Save(continuous, "1000-trace-tick0"); MutableRigidSession? resumed = null; var eventTrace = new List<string>(); var suffixTrace = new List<string>();
            void Input(MutableRigidSession owner, int tick)
            {
                if (tick == 32) owner.QueueAdd(Handle(owner, 1), Counter(1));
                if (tick == 96) { owner.QueueRemove(Handle(owner, 1), CounterId); owner.QueueDestroy(Handle(owner, 50001)); }
            }
            for (int tick = 1; tick <= 128; tick++)
            {
                Input(continuous, tick); if (resumed is not null) Input(resumed, tick);
                var impulses = tick is 32 or 96 ? new[] { new BodyImpulse(2, new(S / 64, 0, 0), default) } : null;
                var a = continuous.StepChanges(impulses: impulses, systems: Good()); eventTrace.Add(Events(a));
                if (resumed is not null) { var b = resumed.StepChanges(impulses: impulses, systems: Good()); Check(Events(a) == Events(b), "1000-resume-suffix-events-tick" + tick); suffixTrace.Add(Events(b)); }
                if (tick == 64)
                {
                    continuous.QueueSet(Handle(continuous, 1), Counter(2)); continuous.QueueCreate(new(Entity(50001), "trace/note"));
                    byte[] checkpoint = Save(continuous, "1000-trace-tick64-pending"); Check(continuous.PendingCount == 2 && OwnedEcs(continuous).RngCursor == 64, "1000-midpoint-checkpoint-pending-rng"); resumed = MutableRigidSession.Load(checkpoint);
                    Check(checkpoint.AsSpan().SequenceEqual(resumed.Save()), "1000-midpoint-pending-canonical");
                }
                if (tick is 32 or 96 or 128)
                {
                    byte[] state = Save(continuous, "1000-trace-tick" + tick);
                    if (resumed is not null) Check(state.AsSpan().SequenceEqual(resumed.Save()), "1000-resume-suffix-complete-save-tick" + tick);
                }
            }
            Check(continuous.Tick == 128 && continuous.PendingCount == 0 && OwnedEcs(continuous).RngCursor == 128, "1000-trace128-tick-rng-fifo");
            hashes.Add("1000-trace128-events", HashStrings(eventTrace)); hashes.Add("1000-resume64-suffix-events", HashStrings(suffixTrace));

            var bodies4000 = Enumerable.Range(1, 4000).Select(i => Body((uint)i)).ToArray();
            var four = Time("4000-construct-world-and-full-session", () => Session(new RigidDynamicsWorld(bodies4000, [new(FloorId, PhysicsVector3.UnitY, 0)], scaleProfile: (RigidWorldScaleProfile)3)), metrics);
            Check(OwnedPhysics(four).Bodies.Length == 4000 && OwnedEcs(four).Entities.Length == 4001, "4000-initial-full-session-counts");
            byte[] fourBytes = Save(four, "4000-initial", true); var fourLoad = Time("4000-initial-load", () => MutableRigidSession.Load(fourBytes), metrics);
            Check(fourBytes.AsSpan().SequenceEqual(fourLoad.Save()), "4000-initial-canonical"); var input64 = Creations(4001, 64);
            Time("4000-queue-create64", () => four.QueueCreateBodies(input64), metrics); var fourCreated = Time("4000-flush-create64-stepchanges", () => four.StepChanges(), metrics);
            Check(fourCreated.Ecs.CreatedEntities.Length == 64 && OwnedPhysics(four).Bodies.Length == 4064, "4000-small-create64-counts");
            var handles64 = Enumerable.Range(4001, 64).Select(i => Handle(four, (uint)i)).ToArray(); Time("4000-queue-destroy64", () => four.QueueDestroyBodies(handles64), metrics);
            var fourDestroyed = Time("4000-flush-destroy64-stepchanges", () => four.StepChanges(), metrics);
            Check(fourDestroyed.Ecs.DestroyedEntities.Length == 64 && OwnedPhysics(four).Bodies.Length == 4000 && OwnedEcs(four).Entities.Length == 4001, "4000-small-destroy64-counts");
            Save(four, "4000-after-small-burst");
            }
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("largeProfilesAvailable", Available); w.WriteStartObject("commonHashes"); foreach (var row in common) w.WriteString(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartObject("largeHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartObject("snapshotBytes"); foreach (var row in lengths) w.WriteNumber(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (string check in checks) w.WriteStringValue(check); w.WriteEndArray();
            w.WriteStartArray("rejections"); foreach (var row in rejections) { w.WriteStartObject(); w.WriteString("name", row.Name); w.WriteString("error", row.Error); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteStartArray("profiles"); foreach (var row in profileRows) { w.WriteStartObject(); w.WriteNumber("profile", row.Profile); w.WriteNumber("bodyCapacity", row.Bodies); w.WriteNumber("entityCapacity", row.Ecs); w.WriteNumber("pendingCapacity", row.Pending); w.WriteNumber("pendingPayloadByteCapacity", row.Payload); w.WriteNumber("snapshotByteCapacity", row.Snapshot); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteStartArray("measurements"); foreach (var row in metrics) { w.WriteStartObject(); w.WriteString("name", row.Name); w.WriteNumber("wallMilliseconds", row.Milliseconds); w.WriteNumber("coordinatorAllocatedBytes", row.CoordinatorAllocatedBytes); w.WriteNumber("gen0", row.Gen0); w.WriteNumber("gen1", row.Gen1); w.WriteNumber("gen2", row.Gen2); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", burstOnly
                ? "Stage4.1: same1000 sparse primitive Sphere plus Plane burst once per product: Tick0 create999, Tick>0 destroy/recreate999, full generations, pending canonical, late ECS failure/Jobs4 retry. Required boundary Saves/events/RNG/FIFO hashes are compared exactly across products. One warm2/measured4 compact Step window. Earlier128-Tick/4000/header checks and legacy timing cells are not repeated. Queue/flush/Save/Load intervals are separate; preparation and observers lie outside. Coordinator allocation excludes workers and retained peak; single bursts do not certify tails/64Hz or general edits."
                : "New-profile functional acceptance, not an old-performance comparison.1000 sparse primitive Sphere plus Plane: Tick0 batch999, compact Step, destroy/recreate999 with full generations, late ECS failure/Jobs4 retry, fixed-seed128 Ticks with Tick64 pending FIFO/RNG checkpoint and complete suffix Saves at96/128. Full snapshots only at required boundaries, per-Tick event hashes stay small.4000 constructor/Load plus64 create/destroy only; no full4000 deletion or dense narrowphase. Header limits/checksums are tested separately for World/ECS/Session; small candidate-cap3 verifies early bounded enumeration against exact15. Burst acceptance/flush/Save/Load and one warm2/measured4 compact Step window are separate. Stopwatch includes coordinator allocations only, no retained peak or worker allocation. No30-second tails,64Hz,SDK/Game/Console or all-shape certification."); w.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(Type Runner, JsonElement Manifest, JsonElement Checks);
    private static JsonElement Call(Type type, string method)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, null)!); return json.RootElement.Clone(); }
    public static int RunLarge(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Set DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        var closes = new List<Type>();
        try
        {
            Product Load(string directory)
            {
                var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var runner = assembly.GetType(typeof(MutableScaleRunner).FullName!, true)!; var large = assembly.GetType(typeof(LargeScaleChecks).FullName!, true)!; closes.Add(runner);
                return new(runner, Call(runner, "Initialize"), Call(large, "Run"));
            }
            var before = Load(beforeDirectory); var after = Load(afterDirectory);
            Require(before.Manifest.GetRawText() == after.Manifest.GetRawText(), "stage4-old-six-fixture-manifest-identical");
            Require(before.Checks.GetProperty("commonHashes").GetRawText() == after.Checks.GetProperty("commonHashes").GetRawText(), "stage4-old-capacity-codecs-retained");
            Require(!before.Checks.GetProperty("largeProfilesAvailable").GetBoolean() && after.Checks.GetProperty("largeProfilesAvailable").GetBoolean(), "stage4-new-large-profiles-required-only-after");
            Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
            { w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-large"); w.WriteString("baseline", "3ac0842"); w.WritePropertyName("beforeManifest"); before.Manifest.WriteTo(w); w.WritePropertyName("beforeLargeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterLargeChecks"); after.Checks.WriteTo(w); w.WriteEndObject(); }), new UTF8Encoding(false)); return 0;
        }
        finally { foreach (var type in closes) type.GetMethod("Close")!.Invoke(null, null); }
    }
}

public static partial class MutableScaleRunner
{
    public static int RunLarge(string beforeDirectory, string afterDirectory, string outputDirectory) => LargeScaleChecks.RunLarge(beforeDirectory, afterDirectory, outputDirectory);
}
