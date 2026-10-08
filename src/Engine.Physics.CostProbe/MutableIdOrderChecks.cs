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

// This exact source compiles against1b726d9 and the candidate. The order oracle
// uses the old public D strings and StringComparer.Ordinal, never Guid order.
public static class MutableIdOrderChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int WarmComparisons = 2048, TimedComparisons = 65536;
    private const string Zero = "00000000-0000-0000-0000-000000000000";
    private static readonly string[] Edges =
    [
        "00000000-0000-0000-0000-000000000001", "00000000-0000-0000-0000-000000000009",
        "00000000-0000-0000-0000-00000000000a", "ffffffff-ffff-ffff-ffff-ffffffffffff",
        "00000000-0000-0000-0000-0000000000ff", "00000000-0000-0000-0000-000000000100",
        "00000000-0000-0000-7fff-000000000000", "00000000-0000-0000-8000-000000000000",
        "00000000-0000-7fff-0000-000000000000", "00000000-0000-8000-0000-000000000000",
        "00000000-7fff-0000-0000-000000000000", "00000000-8000-0000-0000-000000000000",
        "7fffffff-0000-0000-0000-000000000000", "80000000-0000-0000-0000-000000000000",
        "9fffffff-ffff-ffff-ffff-ffffffffffff", "afffffff-ffff-ffff-ffff-ffffffffffff"
    ];
    private static readonly ComponentId A = ComponentId.Parse("80000000-0000-0000-0000-000000000001");
    private static readonly ComponentId B = ComponentId.Parse("7fffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly ComponentId C = ComponentId.Parse("00000000-0000-0000-8000-000000000000");
    private static readonly FieldId[] FieldIds =
    [
        FieldId.Parse("00000000-0000-0000-0000-000000000001"), FieldId.Parse("80000000-0000-0000-0000-000000000000"),
        FieldId.Parse("00000000-0000-ffff-0000-000000000000"), FieldId.Parse("00000000-0000-8000-0000-000000000000"),
        FieldId.Parse("ffffffff-0000-0000-0000-000000000000"), FieldId.Parse("7fffffff-0000-0000-0000-000000000000")
    ];
    private static readonly EntityId[] EntityIds = new[] { 13, 12, 15, 0, 7, 14 }.Select(i => EntityId.Parse(Edges[i])).ToArray();
    private static bool OrdinalHelperAvailable => typeof(EntityId).Assembly.GetType("Engine.Contracts.StableUuid")?.GetMethod("CompareOrdinal", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) is not null;

    private static string[] Inputs()
    {
        var strings = new List<string> { Zero }; strings.AddRange(Edges); ulong state = 0x51d0_2026_a145_0128;
        byte[] bytes = new byte[16];
        for (int i = 0; i < 128; i++)
        {
            for (int j = 0; j < bytes.Length; j++) { state ^= state << 13; state ^= state >> 7; state ^= state << 17; bytes[j] = (byte)state; }
            strings.Add(new Guid(bytes).ToString("D"));
        }
        Require(strings.Count == 145 && strings.Distinct(StringComparer.Ordinal).Count() == strings.Count, "fixed-id-input-count-and-uniqueness"); return strings.ToArray();
    }
    private static T[] Ids<T>(string[] strings, Func<string, T> parse) where T : struct
        => strings.Select(text => text == Zero ? default : parse(text)).ToArray();
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashStrings(IEnumerable<string> values)
    { using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); var rows = values.ToArray(); w.Write(rows.Length); foreach (string value in rows) w.Write(value); w.Flush(); return Hash(stream.ToArray()); }
    private static void Require(bool value, string name) { if (!value) throw new InvalidOperationException(name); }
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream)) { action(w); w.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static void CheckType<T>(string name, T[] ids, string[] strings, List<string> checks, SortedDictionary<string, string> hashes) where T : struct, IComparable<T>
    {
        byte[] signs = new byte[ids.Length * ids.Length];
        for (int i = 0; i < ids.Length; i++) for (int j = 0; j < ids.Length; j++)
        {
            int actual = Math.Sign(ids[i].CompareTo(ids[j])), expected = Math.Sign(StringComparer.Ordinal.Compare(strings[i], strings[j]));
            Require(actual == expected && (actual == 0) == (strings[i] == strings[j]), name + "-ordinal-sign-zero"); signs[i * ids.Length + j] = (byte)(actual + 1);
        }
        checks.Add(name + "-all21025-ordinal-sign-zero"); hashes.Add(name + "-pair-signs", Hash(signs));
        var sorted = ids.Reverse().ToArray(); Array.Sort(sorted); string[] actualStrings = sorted.Select(id => id.ToString()!).ToArray();
        Require(actualStrings.SequenceEqual(strings.Order(StringComparer.Ordinal)), name + "-sorted-array-old-ordinal-order"); checks.Add(name + "-sorted-array-old-ordinal-order"); hashes.Add(name + "-sorted", HashStrings(actualStrings));
    }
    private static long CompareLoop<T>(T[] ids, int[] left, int[] right, int count) where T : struct, IComparable<T>
    { long checksum = 17; for (int i = 0; i < count; i++) checksum = unchecked(checksum * 31 + Math.Sign(ids[left[i]].CompareTo(ids[right[i]]))); return checksum; }
    private sealed record ComparisonWindow(string Type, long Checksum, double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);
    private static ComparisonWindow MeasureType<T>(string name, T[] ids, int[] left, int[] right, long expected) where T : struct, IComparable<T>
    {
        _ = CompareLoop(ids, left, right, WarmComparisons); _ = Stopwatch.GetTimestamp(); _ = GC.GetAllocatedBytesForCurrentThread();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long startAllocation = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        long checksum = CompareLoop(ids, left, right, TimedComparisons);
        long end = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread() - startAllocation;
        Require(checksum == expected, name + "-timed-sign-checksum");
        return new(name, checksum, (end - start) * 1000.0 / Stopwatch.Frequency, allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
    }
    public static string MeasureComparisons()
    {
        string[] strings = Inputs(); var entities = Ids(strings, EntityId.Parse); var components = Ids(strings, ComponentId.Parse); var fields = Ids(strings, FieldId.Parse);
        int[] left = new int[TimedComparisons], right = new int[TimedComparisons]; long expected = 17;
        for (int i = 0; i < TimedComparisons; i++) { left[i] = (i * 73 + 19) % strings.Length; right[i] = (i * 91 + 7) % strings.Length; expected = unchecked(expected * 31 + Math.Sign(StringComparer.Ordinal.Compare(strings[left[i]], strings[right[i]]))); }
        ComparisonWindow[] rows = [MeasureType("EntityId", entities, left, right, expected), MeasureType("ComponentId", components, left, right, expected), MeasureType("FieldId", fields, left, right, expected)];
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteNumber("inputCount", strings.Length); w.WriteNumber("warmComparisonsPerType", WarmComparisons); w.WriteNumber("timedComparisonsPerType", TimedComparisons); w.WriteBoolean("ordinalHelperAvailable", OrdinalHelperAvailable);
            w.WriteStartArray("windows"); foreach (var row in rows) { w.WriteStartObject(); w.WriteString("type", row.Type); w.WriteNumber("signChecksum", row.Checksum); w.WriteNumber("milliseconds", row.Milliseconds); w.WriteNumber("coordinatorAllocatedBytes", row.AllocatedBytes); w.WriteNumber("gen0Collections", row.Gen0); w.WriteNumber("gen1Collections", row.Gen1); w.WriteNumber("gen2Collections", row.Gen2); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "One bounded65536-call window per ID type after2048-call generic/JIT warm. Typed ID arrays, D strings, pair index arrays and old-ordinal expected checksum are prepared outside timing/allocation. The constrained generic inner loop only reads prepared IDs, calls CompareTo and accumulates sign. Stopwatch/GC counter setup and result records are outside allocation; natural GC and elapsed time are reported without asserting improvement. No Guid-order or new helper is used as an oracle."); w.WriteEndObject();
        });
    }
    private static int FieldOffset(ComponentId id) => id == A ? 0 : id == B ? 2 : 4;
    private static EcsComponentSchema Schema(ComponentId id, string name)
    {
        int offset = FieldOffset(id);
        return new(id, name, 1, new[] { new EcsFieldSchema(FieldIds[offset], "first", EcsValueKind.Int64, EcsValue.FromInt64(0)), new EcsFieldSchema(FieldIds[offset + 1], "second", EcsValueKind.Int64, EcsValue.FromInt64(0)) }.OrderByDescending(f => f.Id.ToString(), StringComparer.Ordinal));
    }
    private static EcsComponentSchema[] Schemas() => [Schema(A, "a"), Schema(B, "b"), Schema(C, "c")];
    private static EcsComponent Value(ComponentId id, long value)
    { int offset = FieldOffset(id); return new(id, new[] { new EcsFieldValue(FieldIds[offset], EcsValue.FromInt64(value)), new EcsFieldValue(FieldIds[offset + 1], EcsValue.FromInt64(value + 1)) }.OrderByDescending(f => f.FieldId.ToString(), StringComparer.Ordinal)); }
    private static EcsEntityDefinition Definition(EntityId id, string name, long value = 0) => new(id, name, [Value(A, value), Value(B, value + 10), Value(C, value + 20)]);
    private static EcsSystemDefinition[] Systems() => [new("write-a", writes: [A]), new("write-b", writes: [B]), new("combine", reads: [B, A], writes: [C]), new("rng", usesRandom: true)];
    private static EcsSystemInvocation[] Calls() =>
    [
        new("rng", c => _ = c.NextRandomUInt32()), new("combine", c => c.Set(EntityIds[1], Value(C, c.Get(EntityIds[1], A).Get(FieldIds[0]).Raw + c.Get(EntityIds[1], B).Get(FieldIds[2]).Raw))),
        new("write-b", c => c.Set(EntityIds[1], Value(B, 22))), new("write-a", c => c.Set(EntityIds[1], Value(A, 11)))
    ];
    private static EcsEntityHandle Handle(EcsWorld world, EntityId id) { Require(world.TryGetHandle(id, out var handle), "id-order-ecs-handle"); return handle; }
    private static EcsEntityHandle Handle(MutableRigidSession session, EntityId id) { Require(session.TryGetHandle(id, out var handle), "id-order-session-handle"); return handle; }
    private static EcsWorld EcsFixture(string[] strings)
    {
        var world = new EcsWorld(Schemas(), Systems(), 0x1d0ade);
        foreach (var id in EntityIds.OrderByDescending(e => e.ToString(), StringComparer.Ordinal)) world.Create(Definition(id, "id/" + id));
        world.QueueSet(Handle(world, EntityIds[1]), Value(A, 17)); world.QueueCreate(Definition(EntityId.Parse(strings[17]), "pending-note", 31)); return world;
    }
    private static bool Ordered(IEnumerable<string> source) { string[] rows = source.ToArray(); return rows.SequenceEqual(rows.Order(StringComparer.Ordinal)); }
    private static bool OrderedState(EcsComponentSchema[] schemas, EcsEntityState[] entities)
        => Ordered(schemas.Select(s => s.Id.ToString())) && schemas.All(s => Ordered(s.Fields.Select(f => f.Id.ToString())))
            && Ordered(entities.Select(e => e.Id.ToString())) && entities.All(e => Ordered(e.Components.Select(c => c.ComponentId.ToString())) && e.Components.All(c => Ordered(c.Fields.Select(f => f.FieldId.ToString()))));
    private static string StateOrder(EcsComponentSchema[] schemas, EcsEntityState[] entities)
        => HashStrings(schemas.SelectMany(s => new[] { s.Id.ToString() }.Concat(s.Fields.Select(f => f.Id.ToString()))).Concat(entities.SelectMany(e => new[] { e.Id.ToString() }.Concat(e.Components.SelectMany(c => new[] { c.ComponentId.ToString() }.Concat(c.Fields.Select(f => f.FieldId.ToString())))))));
    private static ContactBody Body(uint id, PhysicsVector3 position, bool isStatic = false, long radius = S / 8)
        => new(new(new(id, RigidShape.Sphere, S, new(radius, 0, 0)), position, id == 10 ? new(S / 16, 0, 0) : default, PhysicsQuaternion.Identity, default), isStatic);
    private static MutableRigidSession SessionFixture(string[] strings)
    {
        var world = new RigidDynamicsWorld([Body(10, new(0, 4 * S, 0)), Body(20, new(0, 4 * S, 0), true, S / 4), Body(30, new(4 * S, 4 * S, 0))],
            [new(Floor, PhysicsVector3.UnitY, 0)], collision: new RigidCollisionConfiguration([new(30, 1, 2, false), new(20, 2, 1, true), new(10, 1, 2, false)], scaleProfile: RigidWorldScaleProfile.Test1024), scaleProfile: RigidWorldScaleProfile.Test1024);
        var session = new MutableRigidSession(world, [new(EntityIds[0], 10), new(EntityIds[1], 20), new(EntityIds[2], 30), new(EntityIds[3], Floor)], Schemas(), 0x1d0ade, Systems());
        foreach (var id in EntityIds.Take(4)) foreach (var component in new[] { Value(A, 0), Value(B, 10), Value(C, 20) }) session.QueueAdd(Handle(session, id), component);
        // Structural Trigger events are deliberately absent at Tick0. A public
        // successful Step installs the extra components and the initial pair;
        // the pending addition below then exercises a Tick1 UUID Enter event.
        session.Step(systems: Calls());
        session.QueueCreate(Definition(EntityId.Parse(strings[17]), "pending-note", 31));
        session.QueueCreateBody(Definition(EntityId.Parse(strings[18]), "pending-body", 41), new(Body(50, new(0, 4 * S, S / 4)), Filter: new(50, 1, 2, false))); return session;
    }
    private static string Events(MutableRigidStepResult result)
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true); byte[] dynamics = ComparisonRunner.Events(result.Dynamics); w.Write(dynamics.Length); w.Write(dynamics); w.Write(result.TopologyEvents.Length);
        foreach (var e in result.TopologyEvents) { w.Write(e.Physics.Tick); w.Write(e.Physics.Pair.ColliderA); w.Write(e.Physics.Pair.ColliderB); w.Write((uint)e.Physics.Kind); w.Write(e.EntityA.ToString()); w.Write(e.HandleA.Index); w.Write(e.HandleA.Generation); w.Write(e.EntityB.ToString()); w.Write(e.HandleB.Index); w.Write(e.HandleB.Generation); } w.Flush(); return Hash(stream.ToArray());
    }
    public static string Checks()
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>();
        void Check(bool value, string name) { Require(value, name); checks.Add(name); }
        void Same(byte[] a, byte[] b, string name) => Check(a.AsSpan().SequenceEqual(b), name);
        string[] strings = Inputs(); hashes.Add("id-inputs", HashStrings(strings));
        Check(!default(EntityId).IsValid && default(EntityId).ToString() == Zero, "entity-default-invalid-and-zero-d-string");
        Check(!default(ComponentId).IsValid && default(ComponentId).ToString() == Zero, "component-default-invalid-and-zero-d-string");
        Check(!default(FieldId).IsValid && default(FieldId).ToString() == Zero, "field-default-invalid-and-zero-d-string");
        CheckType("EntityId", Ids(strings, EntityId.Parse), strings, checks, hashes); CheckType("ComponentId", Ids(strings, ComponentId.Parse), strings, checks, hashes); CheckType("FieldId", Ids(strings, FieldId.Parse), strings, checks, hashes);

        var source = EcsFixture(strings); byte[] initial = source.Save(); Same(initial, EcsWorld.Load(initial).Save(), "small-ecs-pending-canonical");
        Check(OrderedState(source.Schemas, source.Entities) && Ordered(source.Query(C, B, A).Select(e => e.Id.ToString())), "small-ecs-schema-field-component-entity-query-old-order");
        hashes.Add("ecs-registry-fingerprint", source.RegistryFingerprint); hashes.Add("ecs-initial-order", StateOrder(source.Schemas, source.Entities)); hashes.Add("ecs-initial-pending", Hash(initial));
        var left = source.Fork(); var right = source.Fork(); source.Set(Handle(source, EntityIds[0]), Value(A, 7)); Same(initial, left.Save(), "ecs-parent-edit-fork-held"); Same(initial, right.Save(), "ecs-parent-edit-sibling-held");
        byte[] parentEdited = source.Save(); left.Set(Handle(left, EntityIds[0]), Value(B, 19)); Same(parentEdited, source.Save(), "ecs-child-edit-parent-held"); Same(initial, right.Save(), "ecs-child-edit-sibling-held"); hashes.Add("ecs-parent-edited", Hash(source.Save())); hashes.Add("ecs-left-edited", Hash(left.Save()));
        var serial = EcsWorld.Load(initial); var ecsTrace = new List<(string Save, string Order)>();
        for (int tick = 1; tick <= 2; tick++) { var result = serial.Step(Calls()); Check(OrderedState(serial.Schemas, result.Entities), "ecs-serial-output-old-order-tick" + tick); ecsTrace.Add((Hash(serial.Save()), StateOrder(serial.Schemas, result.Entities))); }
        Check(serial.RngCursor == 2 && serial.PendingCount == 0 && serial.GetComponent(EntityIds[1], C).Get(FieldIds[4]).Raw == 33, "ecs-ordered-dependent-wave-rng-and-fifo");
        hashes.Add("ecs-serial-trace", HashStrings(ecsTrace.SelectMany(row => new[] { row.Save, row.Order })));
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var jobs = new JobScheduler(workers); var world = EcsWorld.Load(initial);
            for (int tick = 1; tick <= 2; tick++) { var result = world.StepJobs(jobs, Calls()); Check(Hash(world.Save()) == ecsTrace[tick - 1].Save && StateOrder(world.Schemas, result.Entities) == ecsTrace[tick - 1].Order, "ecs-jobs" + workers + "-fullsave-order-tick" + tick); }
        }

        var sessionSource = SessionFixture(strings); byte[] sessionInitial = sessionSource.Save(); Same(sessionInitial, MutableRigidSession.Load(sessionInitial).Save(), "small-session-pending-canonical");
        var ecsChild = sessionSource.World; ecsChild.Create(new(EntityId.Parse(strings[19]), "fork-note")); ecsChild.NextRandomUInt32(); Same(sessionInitial, sessionSource.Save(), "session-public-ecs-fork-edit-parent-held");
        var physicsChild = sessionSource.Physics; physicsChild.Step(impulses: [new(10, new(S / 8, 0, 0), default)]); Same(sessionInitial, sessionSource.Save(), "session-public-physics-fork-step-parent-held");
        hashes.Add("session-public-ecs-child", Hash(ecsChild.Save())); hashes.Add("session-public-physics-child", Hash(physicsChild.Save())); hashes.Add("session-initial-pending", Hash(sessionInitial)); hashes.Add("session-registry-fingerprint", sessionSource.World.RegistryFingerprint);
        var sessionSerial = MutableRigidSession.Load(sessionInitial); var sessionTrace = new List<(string Save, string Events, string Order)>();
        for (int tick = 1; tick <= 2; tick++)
        {
            var result = sessionSerial.Step(systems: Calls()); Check(OrderedState(sessionSerial.Schemas, result.Ecs.Entities), "session-serial-output-old-order-tick" + tick);
            Check(tick == 1 ? result.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter) : result.Dynamics.TriggerEvents.Any(e => e.Kind == TriggerEventKind.Stay), "session-trigger-uuid-and-pair-event-order-tick" + tick);
            sessionTrace.Add((Hash(sessionSerial.Save()), Events(result), StateOrder(sessionSerial.Schemas, result.Ecs.Entities)));
        }
        Check(sessionSerial.World.RngCursor == 3 && sessionSerial.PendingCount == 0, "session-ordered-rng-fifo-complete"); Same(sessionInitial, sessionSource.Save(), "session-load-branch-steps-parent-held"); hashes.Add("session-serial-trace", HashStrings(sessionTrace.SelectMany(row => new[] { row.Save, row.Events, row.Order })));
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var jobs = new JobScheduler(workers); var world = MutableRigidSession.Load(sessionInitial);
            for (int tick = 1; tick <= 2; tick++) { var result = world.StepJobs(jobs, systems: Calls()); var expected = sessionTrace[tick - 1]; Check(Hash(world.Save()) == expected.Save && Events(result) == expected.Events && StateOrder(world.Schemas, result.Ecs.Entities) == expected.Order, "session-jobs" + workers + "-fullsave-events-order-tick" + tick); }
        }
        return Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteBoolean("ordinalHelperAvailable", OrdinalHelperAvailable); w.WriteNumber("inputCountPerType", strings.Length); w.WriteNumber("pairChecksPerType", strings.Length * strings.Length); w.WriteNumber("pairChecksTotal", 3 * strings.Length * strings.Length);
            w.WriteStartObject("semanticHashes"); foreach (var row in hashes) w.WriteString(row.Key, row.Value); w.WriteEndObject(); w.WriteStartArray("checks"); foreach (string name in checks) w.WriteStringValue(name); w.WriteEndArray();
            w.WriteString("scope", "Default plus16 exact UUID boundaries and fixed-xorshift128 inputs;145 squared signs/zero per EntityId,ComponentId,FieldId aggregate without per-pair labels. Reverse input sorting uses old ordinal D-string order, with default validity distinct. Small reverse Schema/Field/Entity authoring, dependent ECS waves, public bidirectional ECS Fork, public Session ECS/Physics fork children and canonical Load branches, worker1/2/4 complete Save/RNG/FIFO/order and Trigger UUID/event traces. Registry fingerprints and authority hashes are unchanged by comparator observation. No prior126/70 checks or capacity/header/burst suite is repeated."); w.WriteEndObject();
        });
    }
    private sealed class ProductContext(string directory) : AssemblyLoadContext(isCollectible: false)
    { protected override Assembly? Load(AssemblyName name) { string path = Path.Combine(directory, name.Name + ".dll"); return File.Exists(path) ? LoadFromAssemblyPath(path) : null; } }
    private sealed record Product(string Name, Type ChecksType, Type MeasureType, JsonElement Checks, JsonElement Comparisons);
    private static JsonElement Call(Type type, string method, params object[] args)
    { using var json = JsonDocument.Parse((string)type.GetMethod(method)!.Invoke(null, args)!); return json.RootElement.Clone(); }
    public static int Run(string beforeDirectory, string afterDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Use DOTNET_TieredCompilation=0.");
        if (!Path.IsPathFullyQualified(beforeDirectory) || !Path.IsPathFullyQualified(afterDirectory) || !Path.IsPathFullyQualified(outputDirectory) || Path.Exists(outputDirectory)) throw new ArgumentException("Use absolute products and a new output directory.");
        Product Load(string name, string directory)
        { var context = new ProductContext(directory); var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.CostProbe.dll")); var checks = assembly.GetType(typeof(MutableIdOrderChecks).FullName!, true)!; return new(name, checks, assembly.GetType(typeof(MutableSleepChecks).FullName!, true)!, Call(checks, "Checks"), Call(checks, "MeasureComparisons")); }
        var before = Load("before", beforeDirectory); var after = Load("after", afterDirectory);
        Require(before.Checks.GetProperty("semanticHashes").GetRawText() == after.Checks.GetProperty("semanticHashes").GetRawText(), "id-order-complete-authority-hashes-exact");
        Require(!before.Checks.GetProperty("ordinalHelperAvailable").GetBoolean() && after.Checks.GetProperty("ordinalHelperAvailable").GetBoolean(), "id-order-helper-only-after");
        var oldWindows = before.Comparisons.GetProperty("windows").EnumerateArray().ToArray(); var newWindows = after.Comparisons.GetProperty("windows").EnumerateArray().ToArray();
        Require(oldWindows.Length == 3 && newWindows.Length == 3, "id-order-three-comparison-windows");
        for (int i = 0; i < newWindows.Length; i++) { Require(oldWindows[i].GetProperty("type").GetString() == newWindows[i].GetProperty("type").GetString() && oldWindows[i].GetProperty("signChecksum").GetInt64() == newWindows[i].GetProperty("signChecksum").GetInt64(), "id-order-timed-sign-checksum-exact"); Require(newWindows[i].GetProperty("coordinatorAllocatedBytes").GetInt64() == 0, "id-order-current-constrained-compare-allocation-zero"); }
        var blocks = new List<(string Product, JsonElement Result)>();
        foreach (int active in new[] { 0, 128 })
        {
            JsonElement? expected = null;
            foreach (var product in new[] { before, after })
            {
                var result = Call(product.MeasureType, "Measure", 4000, active, "mutable-session"); if (expected is null) expected = result;
                foreach (string property in new[] { "physicsSha256", "sessionSha256", "eventsSha256", "physicsSnapshotBytes", "sessionSnapshotBytes" }) Require(result.GetProperty(property).GetRawText() == expected.Value.GetProperty(property).GetRawText(), "id-order-large-exact-" + active + "-" + property); blocks.Add((product.Name, result));
            }
        }
        Directory.CreateDirectory(outputDirectory); File.WriteAllText(Path.Combine(outputDirectory, "report.json"), Json(w =>
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("mode", "mutable-id-order"); w.WriteString("baseline", "1b726d9"); w.WritePropertyName("beforeChecks"); before.Checks.WriteTo(w); w.WritePropertyName("afterChecks"); after.Checks.WriteTo(w); w.WritePropertyName("beforeComparisons"); before.Comparisons.WriteTo(w); w.WritePropertyName("afterComparisons"); after.Comparisons.WriteTo(w);
            w.WriteStartArray("blocks"); foreach (var row in blocks) { w.WriteStartObject(); w.WriteString("product", row.Product); w.WritePropertyName("result"); row.Result.WriteTo(w); w.WriteEndObject(); } w.WriteEndArray();
            w.WriteString("scope", "Stage5.2 two4000 Session cells active0/128, each product one existing MutableSleepChecks.Measure window: alreadySleeping canonical seed, all-idle warm2/measured4 and partial warm1/measured2. Complete end Physics/Session Save,event,length compare exactly. Micro CompareTo time and actual coordinator allocation are separate from Session Step costs; only the uninstrumented current comparison loop zero allocation is asserted. No prior focused suites/cold4000/floor benchmark or new numeric/scheduler/input policies."); w.WriteEndObject();
        }), new UTF8Encoding(false)); return 0;
    }
}

public static partial class MutableScaleRunner
{
    public static int RunIdOrder(string beforeDirectory, string afterDirectory, string outputDirectory) => MutableIdOrderChecks.Run(beforeDirectory, afterDirectory, outputDirectory);
}
