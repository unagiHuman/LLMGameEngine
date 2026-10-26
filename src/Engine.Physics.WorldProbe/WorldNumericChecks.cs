#if WORLD_SESSION_CHECKS
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.WorldProbe;

internal static class WorldNumericChecks
{
    private static readonly ComponentId Numbers = ComponentId.Parse("71400000-0000-4000-8000-000000000001");
    private static readonly ComponentId Other = ComponentId.Parse("71400000-0000-4000-8000-000000000002");
    private static readonly ComponentId Mixed = ComponentId.Parse("71400000-0000-4000-8000-000000000003");
    private static FieldId Field(int n) => FieldId.Parse($"71410000-0000-4000-8000-{n:x12}");
    private static EntityId Entity(int n) => EntityId.Parse($"71420000-0000-4000-8000-{n:x12}");
    private static readonly FieldId X = Field(1), Y = Field(2), Flag = Field(3), Counter = Field(4), Text = Field(5), Reference = Field(6), MixedX = Field(7);
    private static readonly EcsComponentSchema NumberSchema = new(Numbers, "stage14-numbers", 1,
        [new(X, "x", EcsValueKind.Int64, EcsValue.FromInt64(0), -10_000, 10_000),
         new(Y, "y", EcsValueKind.Int64, EcsValue.FromInt64(0)),
         new(Flag, "flag", EcsValueKind.Boolean, EcsValue.FromBoolean(false))]);
    private static readonly EcsComponentSchema OtherSchema = new(Other, "stage14-other", 1,
        [new(Counter, "counter", EcsValueKind.Int64, EcsValue.FromInt64(0))]);
    private static readonly EcsComponentSchema MixedSchema = new(Mixed, "stage14-mixed", 1,
        [new(MixedX, "x", EcsValueKind.Int64, EcsValue.FromInt64(0)),
         new(Text, "text", EcsValueKind.String, EcsValue.FromString("")),
         new(Reference, "reference", EcsValueKind.EntityReference, EcsValue.FromEntity(null))]);
    private static EcsComponent Numeric(long x, long y, bool flag) => new(Numbers,
        [new(X, EcsValue.FromInt64(x)), new(Y, EcsValue.FromInt64(y)), new(Flag, EcsValue.FromBoolean(flag))]);
    private static EcsComponent Extra(long counter) => new(Other, [new(Counter, EcsValue.FromInt64(counter))]);
    private static EcsWorld World(EcsSystemDefinition[]? systems = null)
    {
        var world = new EcsWorld([NumberSchema, OtherSchema, MixedSchema], systems, seed: 0x714c0);
        world.CreateEntities(Enumerable.Range(0, 65).Select(i => new EcsEntityDefinition(Entity(i + 1), "row-" + i,
            [Numeric(i, -i, (i & 1) != 0), Extra(i), new(Mixed,
                [new(MixedX, EcsValue.FromInt64(i)), new(Text, EcsValue.FromString("mixed-" + i)), new(Reference, EcsValue.FromEntity(Entity(1)))])])));
        return world;
    }
    private static void Apply(EcsWorld world, EcsEntityHandle[] handles, long[] values)
    {
#if WORLD_NUMERIC_COLUMNS
        world.SetNumericRows(Numbers, handles, values);
#else
        LegacyApply(world, handles, values);
#endif
    }
    private static void LegacyApply(EcsWorld world, EcsEntityHandle[] handles, long[] values)
        => world.SetComponents(handles.Select((handle, i) => new EcsComponentUpdate(handle, Numeric(values[3 * i], values[3 * i + 1], values[3 * i + 2] != 0))));
    private static void ContextApply(EcsSystemContext context, long delta)
    {
        var ids = context.Query(Numbers);
#if WORLD_NUMERIC_COLUMNS
        foreach (var chunk in context.NumericChunks(Numbers))
        {
            long[] values = new long[chunk.Count * 3]; var xs = chunk.Column(X); var ys = chunk.Column(Y); var flags = chunk.Column(Flag);
            for (int i = 0; i < chunk.Count; i++) { values[3 * i] = xs[i] + delta; values[3 * i + 1] = ys[i]; values[3 * i + 2] = flags[i]; }
            context.SetNumericRows(Numbers, chunk.Handles, values);
        }
#else
        foreach (var id in ids)
        { var old = context.Get(id, Numbers); context.Set(id, Numeric(old.Get(X).Raw + delta, old.Get(Y).Raw, old.Get(Flag).Raw != 0)); }
#endif
        Program.Require(ids.Length == 65, "numeric-context-query65");
    }
    internal static void Verify(Utf8JsonWriter writer)
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Check(bool value, string name) { Program.Require(value, name); checks.Add(name); }
        void Hash(string name, byte[] value) => hashes[name] = Program.Hash(value);
        void Reject(Action action, string expected, Func<byte[]> save, string name)
        {
            byte[] before = save(); string? failure = null;
            try { action(); } catch (EcsException error) { failure = error.Code; }
            Check(failure == expected && before.AsSpan().SequenceEqual(save()), name);
        }
        var world = World(); byte[] initial = world.Save(); Hash("ecs/initial", initial);
        var handles = world.Entities.Select(e => e.Handle).ToArray(); var values = Enumerable.Range(0, 65).SelectMany(i => new long[] { 100 + i, -100 - i, (i + 1) & 1 }).ToArray();
#if WORLD_NUMERIC_COLUMNS
        var heldChunks = world.NumericChunks(Numbers);
        Check(heldChunks.Length == 3 && heldChunks.Sum(c => c.Count) == 65
            && heldChunks[0].Count == 32 && heldChunks[1].Count == 32 && heldChunks[2].Count == 1,
            "numeric65-three-owned32slot-chunk-snapshots");
        Check(heldChunks.SelectMany(c => c.EntityIds.ToArray()).SequenceEqual(world.Entities.Select(e => e.Id))
            && heldChunks.All(c => c.FieldIds.SequenceEqual(new[] { X, Y, Flag })), "numeric-chunk-identities-and-sorted-field-order");
#endif
        var reference = EcsWorld.Load(initial); LegacyApply(reference, handles, values); Apply(world, handles, values);
        Check(reference.Save().AsSpan().SequenceEqual(world.Save()), "bulk65-matches-ordinary-component-update-full-save");
        Hash("ecs/bulk65", world.Save());
#if WORLD_NUMERIC_COLUMNS
        Check(heldChunks[0].Column(X)[0] == 0 && heldChunks[1].Column(X)[0] == 32 && heldChunks[2].Column(X)[0] == 64,
            "owned-chunk-snapshot-held-after-world-write");
        Span<long> row = stackalloc long[3]; world.CopyNumericRow(handles[32], Numbers, row);
        Check(row.SequenceEqual(values.AsSpan(32 * 3, 3)), "copy-numeric-row-fullhandle-crosspage");
        Reject(() => world.SetNumericRows(Numbers, [handles[0], handles[0]], [1, 2, 0, 3, 4, 1]), "ECS_UPDATE_DUPLICATE", world.Save, "numeric-duplicate-held");
        Reject(() => world.SetNumericRows(Numbers, [handles[0], handles[64]], [1, 2, 0, 10001, 4, 1]), "ECS_VALUE_RANGE", world.Save, "numeric-late-row-range-held-prefix-unmodified");
        Reject(() => world.SetNumericRows(Numbers, [handles[0]], [1, 2, 2]), "ECS_VALUE_BOOLEAN", world.Save, "numeric-boolean-exact-held");
        Reject(() => world.SetNumericRows(Numbers, [handles[0]], [1, 2]), "ECS_COMPONENT_FIELDS", world.Save, "numeric-row-shape-held");
        Reject(() => _ = world.NumericChunks(Mixed), "ECS_NUMERIC_SCHEMA", world.Save, "mixed-schema-remains-component-fallback");
#endif
        var fork = world.Fork(); byte[] parent = world.Save(); var parentRef = EcsWorld.Load(parent);
        Apply(fork, [handles[0], handles[32], handles[64]], [701, 702, 1, 801, 802, 0, 901, 902, 1]);
        Check(parent.AsSpan().SequenceEqual(world.Save()), "cow-fork-write-three-pages-parent-held"); Hash("ecs/fork-child", fork.Save());
        byte[] child = fork.Save(); Apply(world, [handles[1], handles[33]], [711, 712, 0, 811, 812, 1]);
        LegacyApply(parentRef, [handles[1], handles[33]], [711, 712, 0, 811, 812, 1]);
        Check(child.AsSpan().SequenceEqual(fork.Save()) && parentRef.Save().AsSpan().SequenceEqual(world.Save()), "cow-parent-write-child-held-full-save");
        Hash("ecs/cow-parent", world.Save());
        var owner = world.Fork(); byte[] ownerPrior = world.Save(); owner.Destroy(handles[32]);
        var replacement = owner.Create(new(Entity(500), "reused-slot", [Numeric(5, 6, true), Extra(7)]));
        Check(replacement.Index == handles[32].Index && replacement.Generation == handles[32].Generation + 1
            && ownerPrior.AsSpan().SequenceEqual(world.Save()), "numeric-delete-reuse-generation-cow");
        Reject(() => owner.Set(handles[32], Numeric(1, 2, false)), "ECS_HANDLE_STALE", owner.Save, "stale-ordinary-handle-held");
#if WORLD_NUMERIC_COLUMNS
        Reject(() => owner.SetNumericRows(Numbers, [handles[32]], [1, 2, 0]), "ECS_HANDLE_STALE", owner.Save, "stale-numeric-fullhandle-held");
#endif
        Hash("ecs/reused-generation", owner.Save());
        Check(owner.Save().AsSpan().SequenceEqual(EcsWorld.Load(owner.Save()).Save()), "numeric-mixed-complete-load-save-exact");
        var exposed = owner.GetComponent(Entity(1), Numbers).Fields; exposed[0] = new(X, EcsValue.FromInt64(999));
        Check(owner.GetComponent(Entity(1), Numbers).Get(X).Raw != 999, "public-component-fields-defensive");
        byte[] exposedSave = owner.Save(); exposedSave[0] ^= 1;
        Check(owner.Save().AsSpan().SequenceEqual(EcsWorld.Load(owner.Save()).Save()), "public-save-buffer-defensive");
        var definitions = new[] { new EcsSystemDefinition("numbers", writes: [Numbers]), new EcsSystemDefinition("other", writes: [Other]), new EcsSystemDefinition("rng", usesRandom: true) };
        var jobsSeed = World(definitions); byte[] jobsInitial = jobsSeed.Save();
        EcsSystemInvocation[] Good() => [new("numbers", context => ContextApply(context, 7)), new("other", context =>
            { foreach (var id in context.Query(Other)) context.Set(id, Extra(context.Get(id, Other).Get(Counter).Raw + 11)); }), new("rng", context => _ = context.NextRandomUInt32())];
        var jobsSerial = EcsWorld.Load(jobsInitial); var expected = jobsSerial.StepChanges(Good()); Hash("ecs/jobs-save", jobsSerial.Save()); Hash("ecs/jobs-delta", Delta(expected));
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var jobsOwner = EcsWorld.Load(jobsInitial); int drained = 0; string? failure = null;
            try
            {
                jobsOwner.StepChangesJobs(scheduler, [new("numbers", context => { ContextApply(context, 7); throw new InvalidOperationException("stage14-late-numeric"); }),
                    new("other", _ => Interlocked.Increment(ref drained)), new("rng", context => _ = context.NextRandomUInt32())]);
            }
            catch (InvalidOperationException error) { failure = error.Message; }
            Check(failure == "stage14-late-numeric" && drained == 1 && jobsInitial.AsSpan().SequenceEqual(jobsOwner.Save()), "numeric-jobs-fault-drain-rng-full-save-held-worker" + workers);
            var actual = jobsOwner.StepChangesJobs(scheduler, Good());
            Check(jobsSerial.Save().AsSpan().SequenceEqual(jobsOwner.Save()) && Delta(expected).AsSpan().SequenceEqual(Delta(actual)), "numeric-jobs-disjoint-column-merge-retry-worker" + workers);
        }
#if WORLD_NUMERIC_COLUMNS
        ContextGuards(Check, Reject);
#endif
        SessionChecks(Check, hashes);
        writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); foreach (var pair in hashes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Stage14 only: generic65-entity32slot boundaries, Int64/Boolean column schema, mixed String/reference fallback, ordinary Component reference versus candidate bulk full Save, caller-owned snapshots, Fork writes both sides, delete/reuse/full generation, stale/duplicate/late range/boolean/shape rejection, defensive Save/component output, Jobs1/2/4 disjoint writes/late failure/drain/RNG/retry and exact compact changes. Actual Mutable65 moving-body Session pose mirror, late ECS failure/FIFO/physics/RNG rollback, retry and midpoint suffix. Same diagnostic source uses classic public Component updates on baseline and new span APIs on candidate; candidate-only API guards excluded from common authority hashes. Five-engine closure on CoreCLR/NativeAOT, no old143, GPU/SDK/Game/host, private reflection or long trace.");
    }
#if WORLD_NUMERIC_COLUMNS
    private static void ContextGuards(Action<bool, string> check, Action<Action, string, Func<byte[]>, string> reject)
    {
        EcsSystemContext? held = null; EcsNumericChunk? snapshot = null;
        var world = World([new("guard", writes: [Numbers])]); string? thread = null;
        using var jobs = new JobScheduler(2);
        world.StepJobs(jobs, [new("guard", context =>
        {
            held = context;
            var task = Task.Run(() => { try { _ = context.NumericChunks(Numbers); } catch (EcsException error) { return error.Code; } return null; });
            thread = task.GetAwaiter().GetResult();
            var chunks = context.NumericChunks(Numbers); snapshot = chunks[0];
            string? caught = null;
            try { context.SetNumericRows(Numbers, [chunks[0].Handles[0], chunks[2].Handles[0]], [101, 102, 1, 10001, 202, 0]); }
            catch (EcsException error) { caught = error.Code; }
            var after = context.NumericChunks(Numbers);
            check(caught == "ECS_VALUE_RANGE" && after[0].Column(X)[0] == chunks[0].Column(X)[0]
                && after[2].Column(X)[0] == chunks[2].Column(X)[0], "context-caught-late-row-has-no-prefix");
        })]);
        reject(() => _ = held!.NumericChunks(Numbers), "ECS_SYSTEM_CONTEXT_EXPIRED", world.Save, "numeric-context-expired-access-held");
        check(snapshot!.Column(X)[0] == 0, "owned-chunk-survives-expired-context");
        var denied = World([new("guard")]);
        reject(() => denied.Step([new("guard", context => _ = context.NumericChunks(Numbers))]), "ECS_SYSTEM_READ", denied.Save, "numeric-context-read-policy-held");
        var readOnly = World([new("guard", reads: [Numbers])]);
        reject(() => readOnly.Step([new("guard", context => context.SetNumericRows(Numbers, [], []))]), "ECS_SYSTEM_WRITE", readOnly.Save, "numeric-context-write-policy-held");
        check(thread == "ECS_SYSTEM_CONTEXT_THREAD", "numeric-context-thread-policy");
    }
#endif
    internal static MutableRigidSession SessionFixture(bool withSystems = false)
    {
        long s = WorldResidualChecks.S;
        var bodies = Enumerable.Range(0, 65).Select(i => new ContactBody(new(new((uint)i + 1, RigidShape.Sphere, s, new(s / 8, 0, 0)),
            new(i % 13 * 2 * s, 4 * s, i / 13 * 2 * s), new(s / 64 + i * (s / 4096), 0, (i & 1) * (s / 128)),
            PhysicsQuaternion.Identity, new((i % 3) * (s / 4096), s / 8192, 0)))).ToArray();
        var physics = new RigidDynamicsWorld(bodies, settings: new(default), scaleProfile: RigidWorldScaleProfile.Test1024);
        return new(physics, bodies.Select(b => new PhysicsEntityBinding(Entity((int)b.State.Definition.Id), b.State.Definition.Id)), seed: 0x7145e,
            systems: withSystems ? [new("rng", usesRandom: true), new("peer")] : []);
    }
    internal static string SessionResultHash(MutableRigidStepChangesResult result) => WorldSessionChecks.ResultHash(result);
    private static void SessionChecks(Action<bool, string> check, SortedDictionary<string, string> hashes)
    {
        var session = SessionFixture(true); session.QueueCreate(new(Entity(200000), "stage14-pending")); byte[] initial = session.Save();
        hashes["session/pending"] = Program.Hash(initial);
        EcsSystemInvocation[] Good() => [new("rng", context => _ = context.NextRandomUInt32()), new("peer", _ => { })];
        var serial = MutableRigidSession.Load(initial); var first = serial.StepChanges(systems: Good()); byte[] midpoint = serial.Save(); var second = serial.StepChanges(systems: Good());
        hashes["session/first-save"] = Program.Hash(midpoint); hashes["session/first-result"] = SessionResultHash(first);
        hashes["session/second-save"] = Program.Hash(serial.Save()); hashes["session/second-result"] = SessionResultHash(second);
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var actual = MutableRigidSession.Load(initial); int drained = 0; string? failure = null;
            try { actual.StepChangesJobs(scheduler, systems: [new("rng", context => { _ = context.NextRandomUInt32(); throw new InvalidOperationException("stage14-late-pose"); }), new("peer", _ => Interlocked.Increment(ref drained))]); }
            catch (InvalidOperationException error) { failure = error.Message; }
            check(failure == "stage14-late-pose" && drained == 1 && initial.AsSpan().SequenceEqual(actual.Save()), "session65-pose-late-ecs-physics-fifo-rng-held-worker" + workers);
            var retry = actual.StepChangesJobs(scheduler, systems: Good());
            check(midpoint.AsSpan().SequenceEqual(actual.Save()) && SessionResultHash(first) == SessionResultHash(retry), "session65-pose-bulk-retry-fullsave-delta-worker" + workers);
            bool allPoses = true;
            foreach (var body in actual.Physics.Bodies)
            {
                var pose = actual.GetComponent(Entity((int)body.State.Definition.Id), EcsPhysicsSession.PoseComponentId); var state = body.State;
                allPoses &= pose.Get(EcsPhysicsSession.PositionXField).Raw == state.Position.XRaw
                    && pose.Get(EcsPhysicsSession.PositionYField).Raw == state.Position.YRaw && pose.Get(EcsPhysicsSession.PositionZField).Raw == state.Position.ZRaw
                    && pose.Get(EcsPhysicsSession.OrientationXField).Raw == state.Orientation.XRaw && pose.Get(EcsPhysicsSession.OrientationYField).Raw == state.Orientation.YRaw
                    && pose.Get(EcsPhysicsSession.OrientationZField).Raw == state.Orientation.ZRaw && pose.Get(EcsPhysicsSession.OrientationWField).Raw == state.Orientation.WRaw
                    && pose.Get(EcsPhysicsSession.VelocityXField).Raw == state.Velocity.XRaw && pose.Get(EcsPhysicsSession.VelocityYField).Raw == state.Velocity.YRaw
                    && pose.Get(EcsPhysicsSession.VelocityZField).Raw == state.Velocity.ZRaw;
            }
            check(allPoses, "session65-all-ten-pose-columns-match-world-worker" + workers);
            actual = MutableRigidSession.Load(actual.Save()); var suffix = actual.StepChangesJobs(scheduler, systems: Good());
            check(serial.Save().AsSpan().SequenceEqual(actual.Save()) && SessionResultHash(second) == SessionResultHash(suffix), "session65-midpoint-load-suffix-worker" + workers);
        }
    }
    private static byte[] Delta(EcsStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(result.Tick); writer.Write(result.CreatedEntities.Length); writer.Write(result.DestroyedEntities.Length); writer.Write(result.ComponentChanges.Length);
        foreach (var change in result.ComponentChanges)
        {
            writer.Write(change.EntityId.ToString()); writer.Write(change.Handle.Index); writer.Write(change.Handle.Generation); writer.Write(change.ComponentId.ToString());
            writer.Write(change.Component is not null); if (change.Component is { } component) foreach (var field in component.Fields)
            { writer.Write(field.FieldId.ToString()); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw); writer.Write(field.Value.Text ?? ""); writer.Write(field.Value.Reference?.ToString() ?? ""); }
        }
        writer.Flush(); return stream.ToArray();
    }
}
#endif
