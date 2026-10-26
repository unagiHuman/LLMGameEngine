using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.CostProbe;

public static class MutableBurstChecks
{
    private const long S = Fix64.Scale;
    private static readonly ComponentId ReferenceId = ComponentId.Parse("7b820000-0000-4000-8000-000000000001");
    private static readonly ComponentId CounterId = ComponentId.Parse("7b820000-0000-4000-8000-000000000002");
    private static readonly FieldId ReferenceField = FieldId.Parse("7b830000-0000-4000-8000-000000000001");
    private static readonly FieldId CounterField = FieldId.Parse("7b830000-0000-4000-8000-000000000002");
    private static EcsComponentSchema ReferenceSchema => new(ReferenceId, "burst-reference", 1, [new(ReferenceField, "target", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
    private static EcsComponentSchema CounterSchema => new(CounterId, "burst-counter", 1, [new(CounterField, "value", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static EcsComponent Reference(uint id) => new(ReferenceId, [new(ReferenceField, EcsValue.FromEntity(Entity(id)))]);
    private static EcsComponent Counter(long value) => new(CounterId, [new(CounterField, EcsValue.FromInt64(value))]);
    private static EntityId Entity(uint id) => EntityId.Parse($"7b810000-0000-4000-8000-{id:x12}");
    private static ContactBody Body(uint id) => new(new(new(id, RigidShape.Sphere, S, new(S / 8, 0, 0)), new((id - 1) * 2 * S, 4 * S, 0), new(S / 64, 0, 0), PhysicsQuaternion.Identity, default));
    private static MutableRigidSession Fixture()
    {
        var world = new RigidDynamicsWorld(Enumerable.Range(1, 4).Select(i => Body((uint)i)), [new(900000, PhysicsVector3.UnitY, 0)], scaleProfile: RigidWorldScaleProfile.Test256);
        var session = new MutableRigidSession(world, world.Bodies.Select(b => new PhysicsEntityBinding(Entity(b.State.Definition.Id), b.State.Definition.Id)).Append(new(Entity(900000), 900000)),
            [ReferenceSchema, CounterSchema], 801, [new("rng", usesRandom: true)]);
        session.StepChanges(systems: Good()); return session;
    }
    private static EcsSystemInvocation[] Good() => [new("rng", c => _ = c.NextRandomUInt32())];
    private static EcsEntityHandle Handle(MutableRigidSession session, uint id)
    { Require(session.TryGetHandle(Entity(id), out var handle), "burst-handle"); return handle; }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Events(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); byte[] dynamics = ComparisonRunner.Events(result.Dynamics);
        w.Write(dynamics.Length); w.Write(dynamics); w.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents)
        { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); }
        w.Flush(); return Hash(stream.ToArray());
    }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception e) { while (e is TargetInvocationException && e.InnerException is not null) e = e.InnerException; return e.GetType().Name + ":" + e.Message; } }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static EcsWorld EcsFixture()
    {
        var world = new EcsWorld([ReferenceSchema, CounterSchema], seed: 801);
        // Target B exists before owner A enters. Destruction must retain this
        // per-command reference rule even if the whole batch removes both.
        world.CreateEntities([new(Entity(2), "target/B", [Counter(2)]), new(Entity(1), "owner/A", [Reference(2), Counter(1)]), new(Entity(3), "C", [Counter(3)]), new(Entity(4), "D", [Counter(4)])]);
        return world;
    }
    private static IEnumerable<EcsEntityHandle> ThrowAfter(EcsEntityHandle handle)
    { yield return handle; throw new InvalidOperationException("burst-destroy-enumeration"); }

    public static string Run()
    {
        var checks = new List<string>(); var newChecks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var rejections = new List<(string Name, string Error)>();
        void Check(bool passed, string name) { Require(passed, name); checks.Add(name); }
        void NewCheck(bool passed, string name) { Require(passed, name); newChecks.Add(name); }
        void Rejected(MutableRigidSession session, string name, string code)
        {
            byte[] before = session.Save(); ulong cursor = session.World.RngCursor; int pending = session.PendingCount;
            string error = Failure(() => session.StepChanges(systems: Good()));
            Check(error.EndsWith(":" + code, StringComparison.Ordinal), name + "-first-diagnostic");
            Check(before.AsSpan().SequenceEqual(session.Save()) && session.PendingCount == pending && session.World.RngCursor == cursor, name + "-fullsave-fifo-rng-held");
            hashes.Add(name, Hash(before)); rejections.Add((name, error));
        }
        var future = Fixture(); future.QueueCreateBodies([new(new(Entity(10), "future-owner", [Reference(11)]), new(Body(10))), new(new(Entity(11), "future-target"), new(Body(11)))]);
        Rejected(future, "tick-positive-future-reference-prefix", "ECS_REFERENCE_UNRESOLVED");
        var duplicate = Fixture(); var h2 = Handle(duplicate, 2); duplicate.QueueDestroyBodies([h2, Handle(duplicate, 3), h2]);
        Rejected(duplicate, "tick-positive-duplicate-destroy", "ECS_HANDLE_STALE");
        var referenceDelete = Fixture(); referenceDelete.QueueAdd(Handle(referenceDelete, 1), Reference(2)); referenceDelete.StepChanges(systems: Good());
        referenceDelete.QueueDestroyBodies([Handle(referenceDelete, 2), Handle(referenceDelete, 1)]);
        Rejected(referenceDelete, "tick-positive-destroy-referenced-target-prefix", "ECS_REFERENCE_UNRESOLVED");
        var first = Fixture(); first.QueueCreateBodies([new(new(Entity(1), "first-ecs-duplicate"), new(Body(10))), new(new(Entity(11), "later-body-conflict"), new(Body(1)))]);
        Rejected(first, "tick-positive-first-ecs-before-later-body-conflict", "ECS_ENTITY_DUPLICATE");
        var bodyFirst = Fixture(); bodyFirst.QueueCreateBodies([new(new(Entity(1), "first-body-conflict"), new(Body(1))), new(new(Entity(11), "later-good"), new(Body(11)))]);
        Rejected(bodyFirst, "tick-positive-body-conflict-before-same-ecs-duplicate", "TOPOLOGY_ID_CONFLICT");

        var batch = Fixture(); var singles = MutableRigidSession.Load(batch.Save()); var physicsFork = batch.Physics; var ecsFork = batch.World;
        byte[] forkPhysics = physicsFork.Save(), forkEcs = ecsFork.Save(); EcsEntityHandle old2 = Handle(batch, 2), old3 = Handle(batch, 3);
        MutableRigidBodyCreation[] create = [new(new(Entity(2), "reused/2"), new(Body(2))), new(new(Entity(3), "reused/3"), new(Body(3))), new(new(Entity(10), "new/10"), new(Body(10)))];
        batch.QueueDestroyBodies([old2, old3]); batch.QueueCreateBodies(create); batch.QueueAdd(Handle(batch, 1), Counter(7)); batch.QueueCreate(new(Entity(20), "fifo/note"));
        singles.QueueDestroy(Handle(singles, 2)); singles.QueueDestroy(Handle(singles, 3)); foreach (var item in create) singles.QueueCreateBody(item.Entity, item.Addition);
        singles.QueueAdd(Handle(singles, 1), Counter(7)); singles.QueueCreate(new(Entity(20), "fifo/note"));
        byte[] pending = batch.Save(); create[0] = new(new(Entity(99), "caller-mutated"), new(Body(99)));
        Check(batch.Save().AsSpan().SequenceEqual(pending) && pending.AsSpan().SequenceEqual(singles.Save()), "mixed-fifo-pending-and-caller-array-owned"); hashes.Add("mixed-fifo-pending", Hash(pending));
        var replay = MutableRigidSession.Load(pending); var a = batch.StepChanges(systems: Good()); var b = singles.StepChanges(systems: Good()); var c = replay.StepChanges(systems: Good());
        Check(batch.Save().AsSpan().SequenceEqual(singles.Save()) && batch.Save().AsSpan().SequenceEqual(replay.Save()) && Events(a) == Events(b) && Events(a) == Events(c), "mixed-fifo-batch-single-resume-fullsave-events");
        Check(Handle(batch, 2).Index == old2.Index && Handle(batch, 2).Generation > old2.Generation && Handle(batch, 3).Index == old3.Index && Handle(batch, 3).Generation > old3.Generation, "mixed-fifo-same-uuid-new-full-generations");
        Check(a.Ecs.CreatedEntities.Count(e => e.Id == Entity(2) || e.Id == Entity(3)) == 2 && a.Ecs.DestroyedEntities.Any(e => e.EntityId == Entity(2) && e.Handle == old2) && a.Ecs.DestroyedEntities.Any(e => e.EntityId == Entity(3) && e.Handle == old3), "mixed-fifo-compact-created-destroyed-old-new-lifetimes");
        Check(batch.PendingCount == 0 && batch.World.RngCursor == 2 && batch.GetComponent(Entity(1), CounterId).Get(CounterField).Raw == 7, "mixed-fifo-final-counter-rng-pending");
        Check(physicsFork.Save().AsSpan().SequenceEqual(forkPhysics) && ecsFork.Save().AsSpan().SequenceEqual(forkEcs) && ecsFork.Get(old2).Id == Entity(2), "accepted-public-forks-held-through-bulk-edit");
        string stale = Failure(() => _ = batch.Get(old2)); Check(stale.EndsWith(":ECS_HANDLE_STALE", StringComparison.Ordinal), "mixed-fifo-old-full-handle-refused");
        byte[] accepted = batch.Save(); physicsFork.Step(); ecsFork.NextRandomUInt32(); Check(accepted.AsSpan().SequenceEqual(batch.Save()), "fork-write-after-bulk-cannot-change-parent");
        hashes.Add("mixed-fifo-accepted", Hash(accepted)); hashes.Add("mixed-fifo-events", Events(a)); hashes.Add("mixed-fifo-prior-physics-fork", Hash(forkPhysics)); hashes.Add("mixed-fifo-prior-ecs-fork", Hash(forkEcs));

        var destroyMany = typeof(EcsWorld).GetMethod("DestroyEntities");
        if (destroyMany is not null)
        {
            var ecs = EcsFixture(); var scalar = EcsWorld.Load(ecs.Save()); var fork = ecs.Fork(); byte[] forkBefore = fork.Save();
            var owner = ecs.Get(Entity(1)).Handle; var target = ecs.Get(Entity(2)).Handle; destroyMany.Invoke(ecs, [new[] { owner, target }]); scalar.Destroy(owner); scalar.Destroy(target);
            NewCheck(ecs.Save().AsSpan().SequenceEqual(scalar.Save()) && fork.Save().AsSpan().SequenceEqual(forkBefore), "ecs-bulk-destroy-equals-prefix-scalars-and-fork-held");
            byte[] empty = ecs.Save(); destroyMany.Invoke(ecs, [Array.Empty<EcsEntityHandle>()]); NewCheck(ecs.Save().AsSpan().SequenceEqual(empty), "ecs-empty-destroy-noop");
            void RejectEcs(EcsWorld subject, object input, string name, string code)
            {
                byte[] bytes = subject.Save(); string error = Failure(() => destroyMany.Invoke(subject, [input]));
                NewCheck(error.EndsWith(":" + code, StringComparison.Ordinal) && subject.Save().AsSpan().SequenceEqual(bytes), name);
            }
            var refs = EcsFixture(); RejectEcs(refs, new[] { refs.Get(Entity(2)).Handle, refs.Get(Entity(1)).Handle }, "ecs-bulk-target-first-prefix-refused-held", "ECS_REFERENCE_UNRESOLVED");
            var repeat = EcsFixture(); var repeatHandle = repeat.Get(Entity(3)).Handle; RejectEcs(repeat, new[] { repeatHandle, repeatHandle }, "ecs-bulk-duplicate-full-handle-prefix-refused-held", "ECS_HANDLE_STALE");
            RejectEcs(repeat, ThrowAfter(repeatHandle), "ecs-bulk-throwing-enumeration-refused-held", "burst-destroy-enumeration");
            byte[] parent = repeat.Save(); destroyMany.Invoke(repeat.Fork(), [new[] { repeatHandle }]); NewCheck(repeat.Save().AsSpan().SequenceEqual(parent), "ecs-child-bulk-destroy-parent-held");
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("ecsDestroyEntitiesAvailable", destroyMany is not null);
            w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject();
            w.WriteStartArray("checks"); foreach (var name in checks) w.WriteStringValue(name); w.WriteEndArray(); w.WriteStartArray("newApiChecks"); foreach (var name in newChecks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteStartArray("rejections"); foreach (var row in rejections) { w.WriteStartObject(); w.WriteString("name", row.Name); w.WriteString("error", row.Error); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Small Tick>0 primitive FIFO prefix semantics: unresolved future references, duplicate removal, referenced-target-first removal, first ECS/Body diagnostic, mixed destroy/recreate generations and non-Body commands, pending resume, RNG and accepted Fork independence. Common complete hashes/rejections must equal080d3b6. New ECS DestroyEntities is optional reflection on baseline and has separate API-only ownership/prefix tests."); w.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(JsonElement Large, JsonElement Focused);
    private static JsonElement Call(Type type, string method)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, null)!); return json.RootElement.Clone(); }
    public static int RunBurst(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Set DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string directory)
        {
            var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll"));
            var large = assembly.GetType(typeof(LargeScaleChecks).FullName!, true)!; var focused = assembly.GetType(typeof(MutableBurstChecks).FullName!, true)!;
            return new(Call(large, "RunBurst"), Call(focused, "Run"));
        }
        var before = Load(beforeDirectory); var after = Load(afterDirectory);
        Require(before.Large.GetProperty("largeProfilesAvailable").GetBoolean() && after.Large.GetProperty("largeProfilesAvailable").GetBoolean(), "stage4.1-large-profiles-present-in-both-products");
        foreach (string property in new[] { "commonHashes", "largeHashes", "snapshotBytes" }) Require(before.Large.GetProperty(property).GetRawText() == after.Large.GetProperty(property).GetRawText(), "stage4.1-large-exact-" + property);
        foreach (string property in new[] { "semanticHashes", "rejections" }) Require(before.Focused.GetProperty(property).GetRawText() == after.Focused.GetProperty(property).GetRawText(), "stage4.1-focused-exact-" + property);
        Require(!before.Focused.GetProperty("ecsDestroyEntitiesAvailable").GetBoolean() && after.Focused.GetProperty("ecsDestroyEntitiesAvailable").GetBoolean(), "stage4.1-new-ecs-destroy-api-present");
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-burst"); w.WriteString("baseline", "080d3b6");
            w.WritePropertyName("beforeBurst"); before.Large.WriteTo(w); w.WritePropertyName("afterBurst"); after.Large.WriteTo(w);
            w.WritePropertyName("beforeFocused"); before.Focused.WriteTo(w); w.WritePropertyName("afterFocused"); after.Focused.WriteTo(w); w.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunBurst(string beforeDirectory, string afterDirectory, string outputDirectory) => MutableBurstChecks.RunBurst(beforeDirectory, afterDirectory, outputDirectory);
}
