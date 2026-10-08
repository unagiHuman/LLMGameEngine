using System.Collections;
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

// Public semantics run on both products. New ownership/compact observations are
// optional reflection, so this exact diagnostic source also compiles at7e09532.
public static class MutablePageChecks
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const long S = Fix64.Scale;
    private static readonly ComponentId A = ComponentId.Parse("7b510000-0000-4000-8000-000000000001");
    private static readonly ComponentId B = ComponentId.Parse("7b510000-0000-4000-8000-000000000002");
    private static readonly ComponentId C = ComponentId.Parse("7b510000-0000-4000-8000-000000000003");
    private static readonly ComponentId Text = ComponentId.Parse("7b510000-0000-4000-8000-000000000004");
    private static readonly FieldId Number = FieldId.Parse("7b520000-0000-4000-8000-000000000001");
    private static readonly FieldId NumberB = FieldId.Parse("7b520000-0000-4000-8000-000000000002");
    private static readonly FieldId NumberC = FieldId.Parse("7b520000-0000-4000-8000-000000000003");
    private static readonly FieldId Label = FieldId.Parse("7b520000-0000-4000-8000-000000000004");
    private static EntityId Entity(int id) => EntityId.Parse($"7b530000-0000-4000-8000-{id:x12}");
    private static FieldId FieldFor(ComponentId id) => id == A ? Number : id == B ? NumberB : NumberC;
    private static EcsComponent Value(ComponentId id, long number) => new(id, [new(FieldFor(id), EcsValue.FromInt64(number))]);
    private static EcsComponent TextValue(string text) => new(Text, [new(Label, EcsValue.FromString(text))]);
    private static EcsComponentSchema NumericSchema(ComponentId id, string name) => new(id, name, 1, [new(FieldFor(id), "number", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static EcsWorld EcsFixture(IEnumerable<EcsSystemDefinition>? systems = null)
    {
        var world = new EcsWorld([NumericSchema(A, "a"), NumericSchema(B, "b"), NumericSchema(C, "c"),
            new(Text, "label", 1, [new(Label, "text", EcsValueKind.String, EcsValue.FromString(""), MaximumLength: 64)])], systems, 719);
        for (int i = 1; i <= 65; i++) world.Create(new(Entity(i), "entity/" + i, [Value(A, 0), Value(B, 0), Value(C, 0), TextValue("初")]));
        return world;
    }

    public static string Run()
    {
        var checks = new List<string>(); var semantic = new List<(string Name, string Hash)>();
        var ownership = new List<(string Name, int Shared, int Changed)>();
        void Check(bool passed, string name) { Require(passed, name); checks.Add(name); }
        void Same(byte[] expected, byte[] actual, string name) => Check(expected.AsSpan().SequenceEqual(actual), name);
        void Record(string name, byte[] bytes) => semantic.Add((name, Hash(bytes)));
        bool paging = typeof(EcsWorld).Assembly.GetType("Engine.Simulation.EcsPagedComponentSet") is not null;
        bool bodyPages = typeof(RigidDynamicsWorld).GetProperty("LastBodyPageStatistics") is not null;
        var compact = typeof(EcsWorld).GetMethod("StepChanges");
        var compactJobs = typeof(EcsWorld).GetMethod("StepChangesJobs");
        var sessionCompact = typeof(MutableRigidSession).GetMethod("StepChanges");

        var parent = EcsFixture(); byte[] parentBytes = parent.Save(); var left = parent.Fork(); var right = parent.Fork();
        var initialPages = Pages(parent, A); var leftPages = Pages(left, A); var rightPages = Pages(right, A);
        if (paging)
        {
            Check(initialPages.Count == 3 && SamePageCount(initialPages, leftPages) == 3 && SamePageCount(initialPages, rightPages) == 3, "ecs-fork-shares-three-frozen-component-pages");
            Check(FrozenForSet(parent, A) && FrozenForSet(left, A) && FrozenForSet(right, A), "ecs-fork-rotates-both-writer-tokens-before-either-owner-writes");
        }
        var untouchedB = Pages(left, B); left.Set(Handle(left, 33), Value(A, 17));
        Same(parentBytes, parent.Save(), "ecs-child-write-does-not-mutate-parent"); Same(parentBytes, right.Save(), "ecs-child-write-does-not-mutate-sibling");
        if (paging)
        {
            var changedPages = Pages(left, A); Check(SamePageCount(initialPages, changedPages) == 2 && !ReferenceEquals(initialPages[1], changedPages[1]), "ecs-one-boundary-slot-detaches-only-its-page");
            Check(SamePageCount(untouchedB, Pages(left, B)) == 3, "ecs-other-component-pages-remain-shared"); ownership.Add(("ecs-one-component-write", 2, 1));
        }
        byte[] leftBeforeParentWrite = left.Save(); parent.Set(Handle(parent, 32), Value(A, 23));
        Same(leftBeforeParentWrite, left.Save(), "ecs-parent-first-write-after-fork-does-not-mutate-child"); Same(parentBytes, right.Save(), "ecs-parent-first-write-after-fork-does-not-mutate-sibling");
        var beforeSame = Pages(left, A); byte[] leftBeforeSame = left.Save(); left.Set(Handle(left, 33), Value(A, 17));
        Same(leftBeforeSame, left.Save(), "ecs-same-value-set-preserves-canonical-state");
        if (paging) Check(SamePageCount(beforeSame, Pages(left, A)) == 3, "ecs-same-value-set-detaches-no-pages");
        right.Set(Handle(right, 65), TextValue("長いlabelé")); right.NextRandomUInt32(); right.QueueCreate(new(Entity(100), "pending-note"));
        byte[] dirty = right.Save(); Check(!dirty.AsSpan().SequenceEqual(parentBytes), "ecs-dirty-fork-cannot-reuse-old-receipt-bytes");
        Same(dirty, EcsWorld.Load(dirty).Save(), "ecs-dirty-fork-current-length-rng-fifo-canonical");
        Check((int)typeof(EcsWorld).GetField("_acceptedSnapshotLength", Members)!.GetValue(right)! == dirty.Length, "ecs-dirty-receipt-length-equals-current-writer");
        byte[] publicSave = right.Save(); publicSave[0] ^= 1; Same(dirty, right.Save(), "ecs-cached-save-remains-caller-owned");
        byte[] failureBefore = right.Save(); string badUpdate = Failure(() => right.SetComponents([new(Handle(right, 33), Value(A, 99)), new(new(999, 1), Value(B, 9))]));
        Check(badUpdate == "EcsException:ECS_HANDLE_STALE", "ecs-page-write-then-stale-update-rejected"); Same(failureBefore, right.Save(), "ecs-page-write-then-failure-retains-old-receipt-rng-fifo");
        Record("ecs-parent", parent.Save()); Record("ecs-left", left.Save()); Record("ecs-right-pending", right.Save());
        var sole = EcsFixture(); var soleSibling = sole.Fork(); byte[] soleBefore = sole.Save(); var soleHandle = Handle(sole, 65);
        sole.Remove(soleHandle, B); Same(soleBefore, soleSibling.Save(), "ecs-sole-page-value-remove-does-not-mutate-shared-sibling");
        if (paging) Check(Pages(sole, B).Count == 2 && Pages(soleSibling, B).Count == 3, "ecs-sole-value-removal-drops-only-private-page-table-entry");
        sole.Destroy(soleHandle); var reused = sole.Create(new(Entity(165), "reused-page-slot", [Value(A, 1), Value(B, 2), Value(C, 3), TextValue("再")]));
        Check(reused.Index == soleHandle.Index && reused.Generation > soleHandle.Generation, "ecs-page-destroy-recreate-retains-slot-generation-contract");
        Same(soleBefore, soleSibling.Save(), "ecs-page-destroy-recreate-does-not-write-old-sibling-pages"); Record("ecs-sole-page-reuse", sole.Save());

        EcsSystemDefinition[] definitions = [new("write-a", writes: [A]), new("write-b", writes: [B]), new("combine", reads: [A, B], writes: [C]), new("rng-a", usesRandom: true), new("rng-b", usesRandom: true)];
        EcsSystemInvocation[] Calls() => [new("write-a", c => c.Set(Entity(33), Value(A, 11))), new("write-b", c => c.Set(Entity(33), Value(B, 22))),
            new("combine", c => c.Set(Entity(33), Value(C, c.Get(Entity(33), A).Get(Number).Raw + c.Get(Entity(33), B).Get(NumberB).Raw))),
            new("rng-a", c => _ = c.NextRandomUInt32()), new("rng-b", c => _ = c.NextRandomUInt32())];
        var jobsSource = EcsFixture(definitions); var serial = jobsSource.Fork(); serial.Step(Calls()); byte[] serialBytes = serial.Save();
        Check(serial.GetComponent(Entity(33), C).Get(NumberC).Raw == 33 && serial.RngCursor == 2, "ecs-wave-dependent-read-and-constructor-ordered-rng");
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var jobs = jobsSource.Fork(); jobs.StepJobs(scheduler, Calls());
            Same(serialBytes, jobs.Save(), "ecs-wave-stable-merge-fullsave-worker" + workers);
        }
        var plan = jobsSource.DescribeJobs(); Check(plan[0].Wave == plan[1].Wave && plan[2].Dependencies.SequenceEqual(new[] { 0, 1 }) && plan[4].Dependencies.Contains(3), "ecs-wave-plan-independence-merge-and-rng-barriers");
        var failing = EcsFixture([new("fail", writes: [A]), new("drain", writes: [B])]); var sibling = failing.Fork(); byte[] failBytes = failing.Save(); int drained = 0;
        using (var scheduler = new JobScheduler(4))
        {
            string failure = Failure(() => failing.StepJobs(scheduler, [new("fail", c => { c.Set(Entity(33), Value(A, 99)); throw new InvalidOperationException("page-wave-failure"); }),
                new("drain", c => { c.Set(Entity(33), Value(B, 77)); Interlocked.Increment(ref drained); })]));
            Check(failure == "InvalidOperationException" && Volatile.Read(ref drained) == 1, "ecs-failed-wave-drains-other-private-page-writer");
        }
        Same(failBytes, failing.Save(), "ecs-failed-wave-does-not-publish-pages-or-stale-receipt"); Same(failBytes, sibling.Save(), "ecs-failed-wave-cannot-write-sibling-pages"); Record("ecs-jobs", serialBytes);

        var sleep = PhysicsFixture(65, true); sleep.Step(); sleep.Step(); byte[] sleepBytes = sleep.Save(); var bodyLeft = sleep.Fork(); var bodyRight = sleep.Fork();
        if (bodyPages) Check(ReferenceEquals(Field(sleep, "_bodyPages"), Field(bodyLeft, "_bodyPages")) && ReferenceEquals(Field(sleep, "_bodyPages"), Field(bodyRight, "_bodyPages")), "body-fork-shares-accepted-frozen-page-owner");
        bodyLeft.Step(impulses: [new(33, new(S / 8, 0, 0), default)]);
        Same(sleepBytes, sleep.Save(), "body-fork-child-impulse-step-does-not-mutate-parent"); Same(sleepBytes, bodyRight.Save(), "body-fork-child-impulse-step-does-not-mutate-sibling");
        if (bodyPages)
        {
            var stats = PageStatistics(bodyLeft); Check(stats == (3, 1, 2), "body-one-active-body-retains-two-of-three-pages"); ownership.Add(("body-one-active-write", stats.Shared, stats.Changed));
        }
        byte[] childBytes = bodyLeft.Save(); sleep.Step(impulses: [new(32, new(0, 0, S / 8), default)]);
        Same(childBytes, bodyLeft.Save(), "body-parent-step-does-not-mutate-prior-child-pages"); Same(sleepBytes, bodyRight.Save(), "body-parent-step-does-not-mutate-sibling-pages");
        bodyRight.Step(); if (bodyPages) { var stats = PageStatistics(bodyRight); Check(stats == (3, 0, 3), "body-all-sleep-step-reuses-all-accepted-pages"); }
        var publicBodies = bodyLeft.Bodies; publicBodies[0] = default; Same(childBytes, bodyLeft.Save(), "body-public-body-array-is-caller-owned");
        Record("body-parent", sleep.Save()); Record("body-child", childBytes); Record("body-sibling-sleep", bodyRight.Save());
        var editSource = PhysicsFixture(65, false); byte[] editBefore = editSource.Save(); var oldBody = editSource.Bodies[32];
        var edit = editSource.WithBodyStateChanges([new(33, oldBody.State, oldBody.State with { Position = oldBody.State.Position + new PhysicsVector3(S / 16, 0, 0) })]).World;
        Same(editBefore, editSource.Save(), "body-state-edit-keeps-frozen-source-pages");
        if (bodyPages) Check(PageStatistics(edit) == (3, 1, 2), "body-state-edit-detaches-only-one-page");
        Same(edit.Save(), RigidDynamicsWorld.Load(edit.Save()).Save(), "body-state-edit-complete-canonical-save"); Record("body-edited", edit.Save());

        var spring = new JointDefinition(1, JointKind.Spring, 1, 2, default, default, default, default, default, default)
            { Advanced = JointAdvancedSettings.Spring(S, S, S / 2, S) };
        var joint = new RigidDynamicsWorld([Body(1, new(0, 4 * S, 0), true), Body(2, new(2 * S, 4 * S, 0))], joints: [spring], jointTypes: true);
        var originalDefinitions = joint.Joints; var originalStates = joint.JointStates; byte[] jointInitial = joint.Save();
        Check(joint.Joints.SequenceEqual(originalDefinitions) && joint.JointStates.SequenceEqual(originalStates), "jointtypes-first-save-surrogate-cannot-mutate-definitions-or-warm");
        var jointChild = joint.Fork(); jointChild.Step(); var childDefinitions = jointChild.Joints; var childStates = jointChild.JointStates; byte[] jointChildSave = jointChild.Save();
        Check(childStates.Any(s => s.Advanced != default), "jointtypes-stepped-surrogate-fixture-has-real-advanced-warm-state");
        Check(jointChild.Joints.SequenceEqual(childDefinitions) && jointChild.JointStates.SequenceEqual(childStates), "jointtypes-stepped-save-surrogate-cannot-mutate-own-definitions-or-warm");
        Same(jointInitial, joint.Save(), "jointtypes-child-step-save-cannot-mutate-parent-joint-arrays");
        Same(jointChildSave, RigidDynamicsWorld.Load(jointChildSave).Save(), "jointtypes-surrogate-full-canonical-roundtrip");
        Check(!ReferenceEquals(Field(joint, "_joints"), Field(jointChild, "_joints")) && !ReferenceEquals(Field(joint, "_jointStates"), Field(jointChild, "_jointStates")), "joint-and-warm-arrays-stay-detached-across-fork");
        Record("jointtypes-parent", jointInitial); Record("jointtypes-child", jointChildSave);

        var sleepSession = SessionFixture(); sleepSession.Step(); sleepSession.Step(); byte[] sessionAsleep = sleepSession.Save();
        var beforePosePages = Pages(OwnedEcs(sleepSession), EcsPhysicsSession.PoseComponentId); var fullSleep = MutableRigidSession.Load(sessionAsleep); var compactSleep = MutableRigidSession.Load(sessionAsleep);
        var fullResult = fullSleep.Step();
        if (sessionCompact is not null)
        {
            var result = sessionCompact.Invoke(compactSleep, [null, null, null])!;
            Same(fullSleep.Save(), compactSleep.Save(), "session-compact-sleep-fullsave-equals-complete-step");
            Check(Hash(ComparisonRunner.Events((DynamicsStepResult)Property(result, "Dynamics")!)) == Hash(ComparisonRunner.Events(fullResult.Dynamics)), "session-compact-sleep-events-equal-complete-step");
            var ecsResult = Property(result, "Ecs")!; Check(ArrayProperty(ecsResult, "CreatedEntities").Length == 0 && ArrayProperty(ecsResult, "DestroyedEntities").Length == 0 && ArrayProperty(ecsResult, "ComponentChanges").Length == 0, "session-compact-all-sleep-returns-empty-final-entity-difference");
        }
        // Observe the already owned Session rather than clones constructed by
        // Load: same-value mirror writes must retain all original Pose pages.
        sleepSession.Step(); Same(fullSleep.Save(), sleepSession.Save(), "session-sleep-original-owner-equals-complete-companion");
        if (paging) Check(SamePageCount(beforePosePages, Pages(OwnedEcs(sleepSession), EcsPhysicsSession.PoseComponentId)) == 3, "session-sleep-same-value-pose-mirror-copies-no-pages");
        Record("session-sleep", fullSleep.Save());

        if (compact is not null && compactJobs is not null) CompactEcsChecks(compact, compactJobs, Check, Same);
        if (sessionCompact is not null) CompactSessionChecks(sessionCompact, Check, Same);
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("ecsPagingAvailable", paging); w.WriteBoolean("bodyPagesAvailable", bodyPages); w.WriteBoolean("ecsCompactAvailable", compact is not null); w.WriteBoolean("sessionCompactAvailable", sessionCompact is not null);
            w.WriteStartArray("passed"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("semanticHashes"); foreach (var value in semantic) { w.WriteStartObject(); w.WriteString("name", value.Name); w.WriteString("sha256", value.Hash); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteStartArray("ownership"); foreach (var row in ownership) { w.WriteStartObject(); w.WriteString("name", row.Name); w.WriteNumber("sharedPages", row.Shared); w.WriteNumber("changedPages", row.Changed); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Public Fork/Save/Get and canonical roundtrips on both products; private read-only page/receipt observations only when available.65-slot fixtures cross32-slot page boundaries, with worker1/2/4 stable waves and failed-wave drain. Body dense solver scratch remains outside frozen-page ownership statistics. Compact APIs are explicit final accepted differences with complete companion equivalence; these checks do not certify1000/4000 capacity or general performance."); w.WriteEndObject();
        });
    }

    private static void CompactEcsChecks(MethodInfo compact, MethodInfo compactJobs, Action<bool, string> check, Action<byte[], byte[], string> same)
    {
        var source = EcsFixture(); source.Remove(Handle(source, 5), C); byte[] initial = source.Save(); var complete = EcsWorld.Load(initial); var small = source.Fork();
        void Queue(EcsWorld w)
        {
            w.QueueDestroy(Handle(w, 2)); w.QueueCreate(new(Entity(2), "entity/2", [Value(A, 0), Value(B, 0), Value(C, 0), TextValue("初")]));
            w.QueueSet(Handle(w, 1), Value(A, 11)); w.QueueSet(Handle(w, 1), Value(A, 0)); w.QueueRemove(Handle(w, 3), B); w.QueueSet(Handle(w, 4), Value(C, 22));
            w.QueueAdd(Handle(w, 5), Value(C, 11)); w.QueueRemove(Handle(w, 5), C);
            w.QueueCreate(new(Entity(100), "created-note", [Value(A, 7)]));
        }
        var old = Handle(source, 2); Queue(complete); Queue(small); var fullResult = complete.Step(); var result = compact.Invoke(small, [null])!;
        same(complete.Save(), small.Save(), "ecs-compact-lifetime-component-diff-fullsave-equals-step");
        var created = (EcsEntityState[])Property(result, "CreatedEntities")!; var destroyed = ArrayProperty(result, "DestroyedEntities"); var changes = ArrayProperty(result, "ComponentChanges");
        check((long)Property(result, "Tick")! == fullResult.Tick && created.Length == 2 && destroyed.Length == 1 && changes.Length == 2, "ecs-compact-final-difference-counts-and-tick");
        var recreated = created.Single(e => e.Id == Entity(2));
        check(recreated.Handle.Index == old.Index && recreated.Handle.Generation > old.Generation && (EntityId)Property(destroyed.GetValue(0)!, "EntityId")! == Entity(2)
            && (EcsEntityHandle)Property(destroyed.GetValue(0)!, "Handle")! == old, "ecs-compact-destroy-recreate-keeps-both-full-generations");
        check(changes.Cast<object>().Any(c => (EntityId)Property(c, "EntityId")! == Entity(3) && (ComponentId)Property(c, "ComponentId")! == B && Property(c, "Component") is null)
            && changes.Cast<object>().All(c => (EntityId)Property(c, "EntityId")! != Entity(1) && (EntityId)Property(c, "EntityId")! != Entity(5)), "ecs-compact-null-removal-and-cancelled-set-add-remove-final-semantics");
        ReplayChanges(source, result); same(complete.Save(), source.Save(), "ecs-compact-change-replay-reconstructs-complete-accepted-state");
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var jobs = EcsWorld.Load(initial); Queue(jobs); var jobResult = compactJobs.Invoke(jobs, [scheduler, null])!;
            same(complete.Save(), jobs.Save(), "ecs-compact-jobs-fullsave-worker" + workers);
            check(ChangesHash(result) == ChangesHash(jobResult), "ecs-compact-jobs-final-difference-worker" + workers);
        }
        byte[] accepted = small.Save(); created[0] = new(Entity(200), "caller-replaced-result", default, []);
        same(accepted, small.Save(), "ecs-compact-created-result-array-cannot-mutate-accepted-pages");
    }

    private static void CompactSessionChecks(MethodInfo compact, Action<bool, string> check, Action<byte[], byte[], string> same)
    {
        var full = SessionFixture(); full.Step(); full.Step(); var small = MutableRigidSession.Load(full.Save()); var old = Handle(OwnedEcs(full), 2);
        void Queue(MutableRigidSession s) { s.QueueDestroy(old); s.QueueCreateBody(new(Entity(2), "recreated-same-pose"), new(Body(2))); }
        Queue(full); Queue(small); var fullResult = full.Step(); var result = compact.Invoke(small, [null, null, null])!;
        same(full.Save(), small.Save(), "session-compact-recreate-fullsave-equals-complete-step");
        check(Hash(ComparisonRunner.Events((DynamicsStepResult)Property(result, "Dynamics")!)) == Hash(ComparisonRunner.Events(fullResult.Dynamics)), "session-compact-recreate-physics-events-equal-complete-step");
        var ecs = Property(result, "Ecs")!; var created = (EcsEntityState[])Property(ecs, "CreatedEntities")!; var destroyed = ArrayProperty(ecs, "DestroyedEntities");
        check(created.Any(e => e.Id == Entity(2) && e.Handle.Index == old.Index && e.Handle.Generation > old.Generation)
            && destroyed.Cast<object>().Any(e => (EntityId)Property(e, "EntityId")! == Entity(2) && (EcsEntityHandle)Property(e, "Handle")! == old), "session-compact-same-pose-new-generation-is-created-and-destroyed");
        var stepJobs = typeof(MutableRigidSession).GetMethod("StepChangesJobs")!;
        using var scheduler = new JobScheduler(4); var jobs = SessionFixture(); jobs.Step(); jobs.Step(); Queue(jobs); var jobsResult = stepJobs.Invoke(jobs, [scheduler, null, null, null])!;
        same(full.Save(), jobs.Save(), "session-compact-jobs-recreate-fullsave"); check(ChangesHash(ecs) == ChangesHash(Property(jobsResult, "Ecs")!), "session-compact-jobs-recreate-entity-difference");
    }

    private static void ReplayChanges(EcsWorld target, object result)
    {
        foreach (var destroyed in ArrayProperty(result, "DestroyedEntities")) target.Destroy((EcsEntityHandle)Property(destroyed!, "Handle")!);
        foreach (var created in (EcsEntityState[])Property(result, "CreatedEntities")!) target.Create(new(created.Id, created.Name, created.Components));
        foreach (var change in ArrayProperty(result, "ComponentChanges"))
        {
            var handle = (EcsEntityHandle)Property(change!, "Handle")!; var id = (ComponentId)Property(change!, "ComponentId")!;
            if (Property(change!, "Component") is EcsComponent component)
            { if (target.HasComponent((EntityId)Property(change!, "EntityId")!, id)) target.Set(handle, component); else target.Add(handle, component); }
            else target.Remove(handle, id);
        }
        target.Step();
    }
    private static string ChangesHash(object result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write((long)Property(result, "Tick")!);
        foreach (var e in (EcsEntityState[])Property(result, "CreatedEntities")!) { writer.Write(e.Id.ToString()); writer.Write(e.Handle.Index); writer.Write(e.Handle.Generation); writer.Write(e.Name); foreach (var c in e.Components) WriteComponent(writer, c); }
        foreach (var e in ArrayProperty(result, "DestroyedEntities")) { writer.Write(Property(e!, "EntityId")!.ToString()!); var h = (EcsEntityHandle)Property(e!, "Handle")!; writer.Write(h.Index); writer.Write(h.Generation); }
        foreach (var e in ArrayProperty(result, "ComponentChanges")) { writer.Write(Property(e!, "EntityId")!.ToString()!); var h = (EcsEntityHandle)Property(e!, "Handle")!; writer.Write(h.Index); writer.Write(h.Generation); writer.Write(Property(e!, "ComponentId")!.ToString()!); var component = Property(e!, "Component") as EcsComponent; writer.Write(component is not null); if (component is not null) WriteComponent(writer, component); }
        return Hash(stream.ToArray());
    }
    private static void WriteComponent(BinaryWriter writer, EcsComponent component)
    { writer.Write(component.ComponentId.ToString()); foreach (var f in component.Fields) { writer.Write(f.FieldId.ToString()); writer.Write((uint)f.Value.Kind); writer.Write(f.Value.Raw); writer.Write(f.Value.Text ?? ""); writer.Write(f.Value.Reference?.ToString() ?? ""); } }

    private static ContactBody Body(uint id, PhysicsVector3? position = null, bool isStatic = false)
        => new(new(new(id, RigidShape.Sphere, S, new(S / 4, 0, 0)), position ?? new((id - 1) % 16 * 2 * S, 4 * S, (id - 1) / 16 * 2 * S), default, PhysicsQuaternion.Identity, default), isStatic);
    private static RigidDynamicsWorld PhysicsFixture(int count, bool sleep)
        => new(Enumerable.Range(1, count).Select(i => Body((uint)i)), sleep: sleep ? new(QuietTicks: 2) : null, scaleProfile: RigidWorldScaleProfile.Test256);
    private static MutableRigidSession SessionFixture()
    { var physics = PhysicsFixture(65, true); return new(physics, physics.Bodies.Select(b => new PhysicsEntityBinding(Entity((int)b.State.Definition.Id), b.State.Definition.Id)), seed: 719); }
    private static EcsEntityHandle Handle(EcsWorld world, int id) { Require(world.TryGetHandle(Entity(id), out var handle), "page-fixture-handle"); return handle; }
    private static object? Field(object owner, string name) => owner.GetType().GetField(name, Members)?.GetValue(owner);
    private static object? Property(object owner, string name) => owner.GetType().GetProperty(name, Members)!.GetValue(owner);
    private static Array ArrayProperty(object owner, string name) => (Array)Property(owner, name)!;
    private static EcsWorld OwnedEcs(MutableRigidSession session) => (EcsWorld)Field(session, "_ecs")!;
    private static Dictionary<int, object> Pages(EcsWorld world, ComponentId component)
    {
        var components = (IDictionary)Field(Field(world, "_state")!, "Components")!;
        if (!components.Contains(component) || Field(components[component]!, "_pages") is not IDictionary pages) return [];
        var values = new Dictionary<int, object>(); foreach (DictionaryEntry entry in pages) values.Add((int)entry.Key, Field(entry.Value!, "Values")!); return values;
    }
    private static int SamePageCount(Dictionary<int, object> before, Dictionary<int, object> after)
        => before.Count(p => after.TryGetValue(p.Key, out var value) && ReferenceEquals(p.Value, value));
    private static bool FrozenForSet(EcsWorld world, ComponentId component)
    {
        var components = (IDictionary)Field(Field(world, "_state")!, "Components")!; var set = components[component]!; var owner = Field(set, "_writeOwner");
        var pages = (IDictionary)Field(set, "_pages")!; return pages.Values.Cast<object>().All(page => !ReferenceEquals(owner, Field(page, "Owner")));
    }
    private static (int Pages, int Changed, int Shared) PageStatistics(RigidDynamicsWorld world)
    { var stats = Property(world, "LastBodyPageStatistics")!; return ((int)Property(stats, "PageCount")!, (int)Property(stats, "ChangedPages")!, (int)Property(stats, "SharedPages")!); }
    private static string Failure(Action action)
    {
        try { action(); return ""; }
        catch (Exception error) { while (error is TargetInvocationException { InnerException: { } inner }) error = inner; return error switch { EcsException ecs => "EcsException:" + ecs.Code, RigidBodyException rigid => "RigidBodyException:" + rigid.Code, _ => error.GetType().Name }; }
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Require(bool passed, string name) { if (!passed) throw new InvalidOperationException(name); }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }

    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type Runner, Type Pages, JsonElement Manifest);
    private static JsonElement Invoke(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }

    public static int RunPages(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Set DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute product paths and a new output directory.");
        var closes = new List<Type>();
        try
        {
            Product Load(string name, string directory)
            {
                var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
                var runner = assembly.GetType(typeof(MutableScaleRunner).FullName!, true)!; var pages = assembly.GetType(typeof(MutablePageChecks).FullName!, true)!;
                closes.Add(runner); return new(name, runner, pages, Invoke(runner, "Initialize"));
            }
            var before = Load("before7e09532", beforeDirectory); var after = Load("after-pages", afterDirectory);
            Require(before.Manifest.GetRawText() == after.Manifest.GetRawText(), "stage2-complete-six-fixture-manifest-equals-stage1");
            var beforePages = Invoke(before.Pages, "Run"); var afterPages = Invoke(after.Pages, "Run");
            Require(beforePages.GetProperty("semanticHashes").GetRawText() == afterPages.GetProperty("semanticHashes").GetRawText(), "stage2-focused-public-semantics-equal-stage1");
            Require(afterPages.GetProperty("ecsPagingAvailable").GetBoolean() && afterPages.GetProperty("bodyPagesAvailable").GetBoolean()
                && afterPages.GetProperty("ecsCompactAvailable").GetBoolean() && afterPages.GetProperty("sessionCompactAvailable").GetBoolean(), "stage2-all-requested-owner-and-result-apis-present");
            var blocks = new List<(string Product, int Pair, int Order, JsonElement Result)>();
            foreach (var product in new[] { before, after }) foreach (string scene in new[] { "sparseSphere", "sleepSphere", "independentBoxPlane" })
                _ = Invoke(product.Runner, "Measure", scene, 255, "mutable-session", 0);
            foreach (string scene in new[] { "sparseSphere", "sleepSphere", "independentBoxPlane" })
            for (int pair = 0; pair < 2; pair++)
            {
                Product[] order = pair == 0 ? [before, after] : [after, before];
                for (int i = 0; i < order.Length; i++) blocks.Add((order[i].Name, pair, i, Invoke(order[i].Runner, "Measure", scene, 255, "mutable-session", 0)));
            }
            Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
            {
                w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-pages"); w.WriteString("baseline", "7e09532");
                w.WritePropertyName("beforeManifest"); before.Manifest.WriteTo(w); w.WritePropertyName("beforePageChecks"); beforePages.WriteTo(w); w.WritePropertyName("afterPageChecks"); afterPages.WriteTo(w);
                w.WriteStartArray("blocks"); foreach (var block in blocks) { w.WriteStartObject(); w.WriteString("product", block.Product); w.WriteNumber("pair", block.Pair); w.WriteNumber("order", block.Order); w.WritePropertyName("result"); block.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
                w.WriteString("scope", "Three255-Body full Mutable Session serial cells only, AB/BA two pairs, each warm2/measured4. Unchanged stage1 diagnostic Measure observes complete Save/events outside intervals. Existing six-fixture Initialize retains Raw/Session, Jobs4 and midpoint resume equivalence without repeating13 timed cells. Compact final differences are checked against full companions, not timed here. Coordinator allocation excludes worker allocation, explicit observers and retained-memory peak; dense solver materialization remains. No1000/4000 or tail-latency certification."); w.WriteEndObject();
            }), new UTF8Encoding(false)); return 0;
        }
        finally { foreach (var close in closes) close.GetMethod("Close")!.Invoke(null, null); }
    }
}

public static partial class MutableScaleRunner
{
    public static int RunPages(string beforeDirectory, string afterDirectory, string outputDirectory)
        => MutablePageChecks.RunPages(beforeDirectory, afterDirectory, outputDirectory);
}
