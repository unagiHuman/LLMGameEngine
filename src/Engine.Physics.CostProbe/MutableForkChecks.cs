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

// Trusted owner copies are compared with the unchanged public full codec.
// Reflection only reads ownership/counters; it never authors an acceptance proof.
public static class MutableForkChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 10000;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly ComponentId ScoreId = ComponentId.Parse("7c010000-0000-4000-8000-000000000001");
    private static readonly FieldId ScoreField = FieldId.Parse("7c020000-0000-4000-8000-000000000001");
    private static EntityId Entity(uint id) => EntityId.Parse($"7c030000-0000-4000-8000-{id:x12}");
    private static EcsComponent Score(long value) => new(ScoreId, [new(ScoreField, EcsValue.FromInt64(value))]);
    private static EcsComponentSchema ScoreSchema => new(ScoreId, "fork-score", 1, [new(ScoreField, "value", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static ContactBody Body(uint id, PhysicsVector3? position = null)
        => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), position ?? new((id - 1) * 2 * S, 4 * S, 0), default, PhysicsQuaternion.Identity, default));
    private static JointDefinition Joint => new(10, JointKind.BallSocket, 1, 2, new(S, 0, 0), new(-S, 0, 0), default, default, default, default);
    private static MutableRigidSession Fixture(int count = 3, RigidWorldScaleProfile? profile = null, bool joint = false, bool authoring = false, bool initialJoint = false, bool sleep = false)
    {
        var bodies = Enumerable.Range(1, count).Select(i => Body((uint)i, new((i - 1) % 64 * 2 * S, 4 * S, (i - 1) / 64 * 2 * S))).ToArray();
        var world = new RigidDynamicsWorld(bodies, [new(Floor, PhysicsVector3.UnitY, 0)], new(default, WarmStart: false),
            joints: initialJoint ? [Joint] : null, sleep: sleep ? new(QuietTicks: 1) : null, scaleProfile: profile);
        return new(world, bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(Floor), Floor)),
            extraSchemas: [ScoreSchema], seed: 0xF071, systems: [new("rng", usesRandom: true), new("drain")], jointTopology: joint, authoringTopology: authoring);
    }
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32()), new("drain", _ => { })];
    private static object Field(MutableRigidSession owner, string name) => typeof(MutableRigidSession).GetField(name, Private)!.GetValue(owner)!;
    private static RigidDynamicsWorld Owned(MutableRigidSession owner) => (RigidDynamicsWorld)Field(owner, "_physics");
    private static bool? Observation(RigidDynamicsWorld world, string name) => typeof(RigidDynamicsWorld).GetProperty(name)?.GetValue(world) as bool?;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static string Failure(Action action)
    {
        try { action(); return ""; }
        catch (Exception error)
        {
            while ((error is TargetInvocationException or JobExecutionException) && error.InnerException is not null) error = error.InnerException;
            return error is EcsException ecs ? ecs.Code : error is RigidBodyException rigid ? rigid.Code : error.GetType().Name + ":" + error.Message;
        }
    }
    private static void Handle(BinaryWriter writer, EcsEntityHandle handle) { writer.Write(handle.Index); writer.Write(handle.Generation); }
    private static void Component(BinaryWriter writer, EcsComponent component)
    {
        writer.Write(component.ComponentId.ToString()); var fields = component.Fields; writer.Write(fields.Length);
        foreach (var field in fields)
        {
            writer.Write(field.FieldId.ToString()); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw);
            writer.Write(field.Value.Text is not null); if (field.Value.Text is { } text) writer.Write(text);
            writer.Write(field.Value.Reference is not null); if (field.Value.Reference is { } reference) writer.Write(reference.ToString());
        }
    }
    private static string Result(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        byte[] dynamics = ComparisonRunner.Events(result.Dynamics); writer.Write(dynamics.Length); writer.Write(dynamics); writer.Write(result.Ecs.Tick);
        writer.Write(result.Ecs.CreatedEntities.Length); foreach (var entity in result.Ecs.CreatedEntities)
        { writer.Write(entity.Id.ToString()); writer.Write(entity.Name); Handle(writer, entity.Handle); writer.Write(entity.Components.Length); foreach (var component in entity.Components) Component(writer, component); }
        writer.Write(result.Ecs.DestroyedEntities.Length); foreach (var entity in result.Ecs.DestroyedEntities) { writer.Write(entity.EntityId.ToString()); Handle(writer, entity.Handle); }
        writer.Write(result.Ecs.ComponentChanges.Length); foreach (var change in result.Ecs.ComponentChanges)
        { writer.Write(change.EntityId.ToString()); Handle(writer, change.Handle); writer.Write(change.ComponentId.ToString()); writer.Write(change.Component is not null); if (change.Component is { } component) Component(writer, component); }
        writer.Write(result.TopologyEvents.Length); foreach (var value in result.TopologyEvents)
        { writer.Write(value.Physics.Tick); writer.Write(value.Physics.Pair.ColliderA); writer.Write(value.Physics.Pair.ColliderB); writer.Write((uint)value.Physics.Kind); writer.Write(value.EntityA.ToString()); Handle(writer, value.HandleA); writer.Write(value.EntityB.ToString()); Handle(writer, value.HandleB); }
        writer.Flush(); return Hash(stream.ToArray());
    }
    private static bool IndependentContainers(MutableRigidSession source, MutableRigidSession fork)
    {
        foreach (string name in new[] { "_ecs", "_physics", "_fixedBindings", "_lineage", "_jointLifetimes", "_pending" })
            if (ReferenceEquals(Field(source, name), Field(fork, name))) return false;
        var left = (Array)Field(source, "_pending"); var right = (Array)Field(fork, "_pending");
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++)
        {
            object a = left.GetValue(i)!, b = right.GetValue(i)!; if (ReferenceEquals(a, b)) return false;
            var type = a.GetType(); var ca = (EcsCommand)type.GetProperty("Ecs")!.GetValue(a)!; var cb = (EcsCommand)type.GetProperty("Ecs")!.GetValue(b)!;
            if (ReferenceEquals(ca, cb) || ca.Entity is not null && (cb.Entity is null || ReferenceEquals(ca.Entity, cb.Entity))) return false;
            var ba = (byte[]?)type.GetProperty("Body")!.GetValue(a); var bb = (byte[]?)type.GetProperty("Body")!.GetValue(b);
            if (ba is not null && (bb is null || ReferenceEquals(ba, bb) || !ba.AsSpan().SequenceEqual(bb))) return false;
        }
        return true;
    }
    public static string Checks()
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>();
        var large = new List<(int Bodies, int Entities, int Bytes, string Save)>();
        var observations = new List<(bool? ForkIdle, bool? LoadIdle, bool? ForkLength, bool? LoadLength)>();
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Error(Action action, string expected, string name)
        { string actual = Failure(action); Check(actual == expected, name + ";expected=" + expected + ";actual=" + (actual.Length == 0 ? "<no exception>" : actual)); errors.Add(name, actual); }
        void Same(MutableRigidSession actual, MutableRigidSession reference, MutableRigidStepChangesResult a, MutableRigidStepChangesResult b, string name)
        { Check(actual.Save().AsSpan().SequenceEqual(reference.Save()) && Result(a) == Result(b), name); hashes.Add(name + "-save", Hash(actual.Save())); hashes.Add(name + "-full-result", Result(a)); }

        foreach (var variant in new[] { ("plain", (RigidWorldScaleProfile?)null, false, false, "RIGSES12", 1), ("joint", (RigidWorldScaleProfile?)null, true, false, "RIGSES13", 2),
            ("authoring", (RigidWorldScaleProfile?)null, false, true, "RIGSES14", 4), ("large1024", (RigidWorldScaleProfile?)RigidWorldScaleProfile.Test1024, false, false, "RIGSES37", 4), ("large4096", (RigidWorldScaleProfile?)RigidWorldScaleProfile.Test4096, false, false, "RIGSES37", 4) })
        {
            var source = Fixture(profile: variant.Item2, joint: variant.Item3, authoring: variant.Item4);
            var components = new[] { Score(11) }; var entity = new EcsEntityDefinition(Entity(4), "fork/body4", components);
            var caller = new[] { new MutableRigidBodyCreation(entity, new(Body(4))) };
            source.QueueCreateBodies(caller); source.QueueAdd(source.Get(Entity(1)).Handle, Score(7)); source.QueueSet(source.Get(Entity(1)).Handle, Score(9)); source.QueueCreate(new(Entity(20), "fork/note", [Score(12)]));
            if (variant.Item4)
            {
                source.QueueCreatePlane(new(Entity(200), "fork/plane"), new(new(200, PhysicsVector3.UnitY, -2 * S)));
                source.QueueEditBody(source.Get(Entity(2)).Handle, new(RigidGeometryKind.Sphere, new(S / 8, 0, 0), S), new(RigidGeometryKind.Sphere, new(S / 6, 0, 0), S));
            }
            byte[] saved = source.Save(); var fork = source.Fork(); var loaded = MutableRigidSession.Load(saved);
            Check(Encoding.ASCII.GetString(saved, 0, 8) == variant.Item5 && saved.AsSpan().SequenceEqual(fork.Save()) && saved.AsSpan().SequenceEqual(loaded.Save())
                && source.ScaleProfile == fork.ScaleProfile && source.EntityCapacity == fork.EntityCapacity && source.PendingCapacity == fork.PendingCapacity
                && source.PendingPayloadByteCapacity == fork.PendingPayloadByteCapacity && source.SnapshotByteCapacity == fork.SnapshotByteCapacity
                && source.JointTopologyEnabled == fork.JointTopologyEnabled && source.AuthoringTopologyEnabled == fork.AuthoringTopologyEnabled && source.EditableControllerEnabled == fork.EditableControllerEnabled
                && source.Get(Entity(1)).Handle == fork.Get(Entity(1)).Handle, variant.Item1 + "-fork-complete-pending-save-load-profile-flags-fullhandle");
            Check(IndependentContainers(source, fork), variant.Item1 + "-accepted-owners-lineage-lifetimes-and-pending-containers-bodybytes-independent");
            caller[0] = new(new(Entity(99), "caller/replaced"), new(Body(99))); components[0] = Score(999); var exposed = entity.Components; exposed[0] = Score(888);
            Check(saved.AsSpan().SequenceEqual(source.Save()) && saved.AsSpan().SequenceEqual(fork.Save()), variant.Item1 + "-caller-array-and-definition-array-mutation-held");
            var expected = loaded.StepChanges(systems: Good()); var actual = source.StepChanges(systems: Good()); using var jobs = new JobScheduler(variant.Item6); var parallel = fork.StepChangesJobs(jobs, systems: Good());
            Same(source, loaded, actual, expected, variant.Item1 + "-pending-fifo-full-load-stepchanges"); Same(fork, loaded, parallel, expected, variant.Item1 + "-fork-workers" + variant.Item6 + "-fullsave-compact-results-events-rng");
            Check(source.PendingCount == 0 && fork.PendingCount == 0 && source.GetComponent(Entity(1), ScoreId).Get(ScoreField).Raw == 9
                && source.GetComponent(Entity(4), ScoreId).Get(ScoreField).Raw == 11 && source.GetComponent(Entity(20), ScoreId).Get(ScoreField).Raw == 12,
                variant.Item1 + "-fifo-add-set-and-owned-creation-values");
        }

        var parent = Fixture(); parent.QueueCreate(new(Entity(20), "fork/pending-note", [Score(12)])); parent.QueueCreateBody(new(Entity(4), "fork/pending-body"), new(Body(4)));
        byte[] common = parent.Save(); var child = parent.Fork(); var parentReference = MutableRigidSession.Load(common); var childReference = MutableRigidSession.Load(common);
        var oldHandle = child.Get(Entity(2)).Handle;
        void ChildChanges(MutableRigidSession owner)
        { owner.QueueDestroy(oldHandle); owner.QueueCreateBody(new(Entity(2), "fork/recreated", [Score(22)]), new(Body(2, new(2 * S, 4 * S, 2 * S)))); owner.QueueAdd(owner.Get(Entity(1)).Handle, Score(202)); }
        ChildChanges(child); ChildChanges(childReference); uint childRandom1 = child.NextRandomUInt32(), childRandom2 = child.NextRandomUInt32();
        Check(childRandom1 == childReference.NextRandomUInt32() && childRandom2 == childReference.NextRandomUInt32() && common.AsSpan().SequenceEqual(parent.Save()), "fork-child-queue-and-two-rng-advances-parent-held");
        byte[] childPending = child.Save(); parent.QueueAdd(parent.Get(Entity(1)).Handle, Score(101)); parentReference.QueueAdd(parentReference.Get(Entity(1)).Handle, Score(101));
        Check(parent.NextRandomUInt32() == parentReference.NextRandomUInt32() && childPending.AsSpan().SequenceEqual(child.Save()), "fork-parent-different-queue-and-rng-child-held");
        byte[] parentPending = parent.Save(); var array = parent.Entities; array[0].Components[0] = Score(555); array[0] = new(Entity(999), "caller/entity", default, []);
        var bindings = parent.PhysicsBindings; bindings[0] = new(Entity(999), 999); var worldCopy = parent.World; worldCopy.NextRandomUInt32(); worldCopy.Create(new(Entity(777), "getter/copy"));
        var physicsCopy = parent.Physics; physicsCopy.Step(impulses: [new(1, new(S / 16, 0, 0), default)]); var bodyArray = parent.Physics.Bodies; bodyArray[0] = Body(999);
        Check(parentPending.AsSpan().SequenceEqual(parent.Save()) && childPending.AsSpan().SequenceEqual(child.Save()), "fork-public-entities-bindings-body-arrays-and-world-physics-getters-independent");
        using (var jobs = new JobScheduler(4))
        {
            var expected = childReference.StepChanges(systems: Good()); var actual = child.StepChangesJobs(jobs, systems: Good()); Same(child, childReference, actual, expected, "fork-child-destroy-recreate-fullhandle-reference");
            var current = child.Get(Entity(2)).Handle;
            Check(current != oldHandle && current.Generation > oldHandle.Generation && actual.Ecs.DestroyedEntities.Any(e => e.EntityId == Entity(2) && e.Handle == oldHandle)
                && actual.Ecs.CreatedEntities.Any(e => e.Id == Entity(2) && e.Handle == current) && parent.Get(Entity(2)).Handle == oldHandle && parentPending.AsSpan().SequenceEqual(parent.Save()), "fork-child-compact-old-destroy-new-create-generation-parent-held");
            Error(() => child.Get(oldHandle), "ECS_HANDLE_STALE", "fork-old-body-handle-rejected");
        }
        Same(parent, parentReference, parent.StepChanges(systems: Good()), parentReference.StepChanges(systems: Good()), "fork-parent-independent-reference-after-child-step");
        Check(parent.GetComponent(Entity(1), ScoreId).Get(ScoreField).Raw == 101 && child.GetComponent(Entity(1), ScoreId).Get(ScoreField).Raw == 202, "fork-bidirectional-component-pages-independent");

        var jointParent = Fixture(joint: true, initialJoint: true); var oldJoint = jointParent.GetJointHandle(10); jointParent.QueueDestroyJoint(oldJoint); byte[] jointPending = jointParent.Save();
        var jointChild = jointParent.Fork(); var jointReference = MutableRigidSession.Load(jointPending);
        foreach (var owner in new[] { jointChild, jointReference }) owner.QueueCreateJoint(Joint, owner.Get(Entity(1)).Handle, owner.Get(Entity(2)).Handle);
        Same(jointChild, jointReference, jointChild.StepChanges(systems: Good()), jointReference.StepChanges(systems: Good()), "fork-joint-pending-destroy-recreate-full-load-reference");
        Check(jointChild.GetJointHandle(10).Generation > oldJoint.Generation && jointParent.GetJointHandle(10) == oldJoint && jointPending.AsSpan().SequenceEqual(jointParent.Save()), "fork-joint-lifetime-next-generation-and-parent-pending-held");
        Error(() => jointChild.QueueDestroyJoint(oldJoint), "MUTABLE_JOINT_STALE_HANDLE", "fork-old-joint-generation-rejected"); jointParent.StepChanges(systems: Good());
        Error(() => jointParent.GetJointHandle(10), "MUTABLE_JOINT_UNKNOWN", "fork-parent-joint-removal-child-lifetime-held");

        var failing = Fixture(profile: RigidWorldScaleProfile.Test1024); failing.QueueCreate(new(Entity(20), "fork/late-note")); failing.QueueCreateBody(new(Entity(4), "fork/late-body"), new(Body(4)));
        byte[] held = failing.Save(); ulong cursor = failing.World.RngCursor; int drains = 0;
        using (var jobs = new JobScheduler(4))
        {
            string error = Failure(() => failing.StepChangesJobs(jobs, systems: [new("rng", c => { c.NextRandomUInt32(); throw new InvalidOperationException("fork-late-ecs"); }), new("drain", _ => Interlocked.Increment(ref drains))]));
            Check(error == "InvalidOperationException:fork-late-ecs" && Volatile.Read(ref drains) == 1 && held.AsSpan().SequenceEqual(failing.Save()) && failing.PendingCount == 2 && failing.World.RngCursor == cursor, "fork-late-ecs-fullsave-pending-rng-and-worker-drain-held"); errors.Add("fork-late-ecs", error);
            Error(() => failing.StepChanges(systems: [new("rng", c => { c.NextRandomUInt32(); _ = failing.Fork(); }), new("drain", _ => { })]), "MUTABLE_REENTRANT", "fork-reentrant-system-callback-refusal");
            Check(held.AsSpan().SequenceEqual(failing.Save()) && failing.PendingCount == 2 && failing.World.RngCursor == cursor, "fork-reentrant-fullsave-fifo-rng-held");
            var retryFork = failing.Fork(); var retryLoad = MutableRigidSession.Load(held); Check(held.AsSpan().SequenceEqual(retryFork.Save()) && held.AsSpan().SequenceEqual(retryLoad.Save()), "fork-after-failed-step-complete-pending-copy-load-equality");
            var retryActual = retryFork.StepChangesJobs(jobs, systems: Good()); var retryExpected = retryLoad.StepChanges(systems: Good());
            Same(retryFork, retryLoad, retryActual, retryExpected, "fork-after-failure-retry-workers4-fullsave-results-rng-fifo");
            Check(held.AsSpan().SequenceEqual(failing.Save()), "fork-after-failure-child-retry-parent-held");
            Same(failing, retryLoad, failing.StepChanges(systems: Good()), retryExpected, "fork-parent-retry-matches-successful-child-and-full-load");
        }

        var asleep = Fixture(profile: RigidWorldScaleProfile.Test1024, sleep: true); asleep.StepChanges(systems: Good());
        Check(Owned(asleep).SleepStates.All(state => state.IsSleeping), "fork-sleep-proof-established-by-normal-public-step"); byte[] asleepBefore = asleep.Save(); var asleepFork = asleep.Fork(); var asleepLoad = MutableRigidSession.Load(asleepBefore);
        var asleepActual = asleepFork.StepChanges(systems: Good()); var asleepExpected = asleepLoad.StepChanges(systems: Good()); Same(asleepFork, asleepLoad, asleepActual, asleepExpected, "fork-inherited-sleep-proof-full-load-numeric-and-complete-result");
        bool? forkIdle = Observation(Owned(asleepFork), "LastIdleTickSkipped"), loadIdle = Observation(Owned(asleepLoad), "LastIdleTickSkipped");
        bool? forkLength = Observation(Owned(asleepFork), "LastSnapshotLengthReused"), loadLength = Observation(Owned(asleepLoad), "LastSnapshotLengthReused");
        Check(forkIdle == true && loadIdle == false && forkLength == true && loadLength == false && asleepBefore.AsSpan().SequenceEqual(asleep.Save()), "fork-normal-sleep-proof-and-measured-length-inherited-external-load-reset-parent-held"); observations.Add((forkIdle, loadIdle, forkLength, loadLength));

        foreach (int count in new[] { 1000, 4000 })
        {
            var source = Fixture(count, count == 1000 ? RigidWorldScaleProfile.Test1024 : RigidWorldScaleProfile.Test4096); byte[] saved = source.Save();
            var fork = source.Fork(); var loaded = MutableRigidSession.Load(saved);
            Check(saved.AsSpan().SequenceEqual(fork.Save()) && saved.AsSpan().SequenceEqual(loaded.Save()) && fork.Entities.Length == count + 1
                && fork.Physics.Bodies.Length == count && fork.PhysicsBindings.AsSpan().SequenceEqual(source.PhysicsBindings), "large" + count + "-one-fork-full-load-complete-save-bindings-capacity");
            hashes.Add("large" + count + "-fork-load", Hash(saved)); large.Add((count, count + 1, saved.Length, Hash(saved)));
        }
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteStartObject("semanticHashes"); foreach (var row in hashes) writer.WriteString(row.Key, row.Value); writer.WriteEndObject(); writer.WriteStartObject("rejections"); foreach (var row in errors) writer.WriteString(row.Key, row.Value); writer.WriteEndObject();
            writer.WriteStartArray("largeScenes"); foreach (var row in large) { writer.WriteStartObject(); writer.WriteNumber("bodies", row.Bodies); writer.WriteNumber("entities", row.Entities); writer.WriteNumber("snapshotBytes", row.Bytes); writer.WriteString("saveSha256", row.Save); writer.WriteNumber("forkChecks", 1); writer.WriteNumber("fullLoads", 1); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("sleepObservations"); foreach (var row in observations) { writer.WriteStartObject(); writer.WriteBoolean("forkIdleSkipped", row.ForkIdle!.Value); writer.WriteBoolean("loadIdleSkipped", row.LoadIdle!.Value); writer.WriteBoolean("forkLengthReused", row.ForkLength!.Value); writer.WriteBoolean("loadLengthReused", row.LoadLength!.Value); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteString("scope", "Single current product; trusted MutableRigidSession.Fork compared with unchanged public full Load/Save for small plain12/joint13/authoring14/Large37 profiles2/3. Owned pending containers/body bytes, caller/getter arrays, bidirectional queue/RNG/components, full handles and Joint lifetimes, compact final changes/events and workers1/2/4, late ECS failure drain and reentrant rejection/held state. One normal public Sleep step establishes proof; Fork inherits and external Load resets derived proof observations outside authority hashes.1000/4000 only one Fork and full Load each at Tick0. No comparative timing, large Step/performance, old pipelines/header suite/128Ticks/Game/GPU."); writer.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    {
        protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; }
    }
    public static int Run(string productDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0" || !Path.IsPathFullyQualified(productDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use fixed JIT, an absolute current product and new output directory.");
        var context = new ProductContext(productDirectory); var type = context.LoadFromAssemblyPath(Path.Combine(productDirectory, "Engine.Physics.CostProbe.dll")).GetType(typeof(MutableForkChecks).FullName!, true)!;
        using var checks = JsonDocument.Parse((string)type.GetMethod("Checks")!.Invoke(null, null)!);
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("mode", "mutable-fork"); writer.WriteString("checkpoint", "47ca501"); writer.WriteString("verification", "single-current-product"); writer.WritePropertyName("checks"); checks.RootElement.WriteTo(writer);
            writer.WriteString("scope", "One current six-project product build and single independent ALC, trusted owner copying versus full external codec and own canonical authority; no baseline mirror or performance claim."); writer.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunMutableFork(string productDirectory, string outputDirectory) => MutableForkChecks.Run(productDirectory, outputDirectory);
}
