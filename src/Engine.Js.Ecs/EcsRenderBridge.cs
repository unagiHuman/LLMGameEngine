using System.Globalization;
using System.Text;
using Engine.Contracts;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Js.Ecs;

/// <summary>A declaration or a change that the bridge cannot draw. Code names the rule; Message names the entity or field.</summary>
public sealed class EcsRenderBridgeException(string code, string detail) : Exception(code + ": " + detail)
{
    public string Code { get; } = code;
}

/// <summary>One Int64 field of one component (Q32.32 raw for pose values).</summary>
public readonly record struct EcsRenderField(ComponentId Component, FieldId Field);

/// <summary>Where an entity's pose lives: position (required), orientation xyzw (all four or none: identity) and
/// scale xyz (all three or none: 1). All values are Q32.32 raw Int64 (Fix64.Scale = 2^32).</summary>
public sealed record EcsRenderPose(EcsRenderField PositionX, EcsRenderField PositionY, EcsRenderField PositionZ)
{
    public EcsRenderField? OrientationX { get; init; }
    public EcsRenderField? OrientationY { get; init; }
    public EcsRenderField? OrientationZ { get; init; }
    public EcsRenderField? OrientationW { get; init; }
    public EcsRenderField? ScaleX { get; init; }
    public EcsRenderField? ScaleY { get; init; }
    public EcsRenderField? ScaleZ { get; init; }

    /// <summary>The same field for x, y and z.</summary>
    public EcsRenderPose WithUniformScale(EcsRenderField scale) => this with { ScaleX = scale, ScaleY = scale, ScaleZ = scale };

    /// <summary>The physics pose mirror (EcsPhysicsSession and MutableRigidSession): position and orientation, scale 1.</summary>
    public static EcsRenderPose Physics { get; } = new(
        new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.PositionXField),
        new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.PositionYField),
        new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.PositionZField))
    {
        OrientationX = new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.OrientationXField),
        OrientationY = new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.OrientationYField),
        OrientationZ = new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.OrientationZField),
        OrientationW = new(EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.OrientationWField),
    };

    internal EcsRenderField?[] Slots() => [PositionX, PositionY, PositionZ, OrientationX, OrientationY, OrientationZ, OrientationW, ScaleX, ScaleY, ScaleZ];
}

/// <summary>A kind of look: which entities it draws (a component is present, or an Int64 field has a value) and how many at most.
/// The page decides what the kind looks like (ecs.js define).</summary>
public sealed record EcsRenderKind
{
    public int Kind { get; }
    public string Name { get; }
    public int Capacity { get; }
    public ComponentId? Component { get; }
    public EcsRenderField? Field { get; }
    public long Value { get; }
    private EcsRenderKind(int kind, string name, int capacity, ComponentId? component, EcsRenderField? field, long value)
    { Kind = kind; Name = name; Capacity = capacity; Component = component; Field = field; Value = value; }
    /// <summary>Entities that have the component.</summary>
    public static EcsRenderKind WithComponent(int kind, string name, ComponentId component, int capacity) => new(kind, name, capacity, component, null, 0);
    /// <summary>Entities whose Int64 field equals value.</summary>
    public static EcsRenderKind WhereField(int kind, string name, EcsRenderField field, long value, int capacity) => new(kind, name, capacity, null, field, value);
    internal ComponentId SelectorComponent => Component ?? Field!.Value.Component;
}

/// <summary>A request the page sent (integers only), taken at a tick boundary. The game records it as input.</summary>
public sealed record EcsBridgeRequest(long Tick, string Name, int[] Args);

/// <summary>
/// Reads an EcsWorld (only accepted states and their EcsStepChangesResult) and keeps, per kind, a dense table
/// entity -> row (removal swaps the last row in). Each frame Write(alpha) interpolates the previous and the current
/// tick (position linear, orientation nlerp, scale linear) and writes three.js Matrix4.compose matrices (column-major
/// float) into pinned arrays the page uses as InstancedMesh.instanceMatrix.array. Events (create / destroy / move /
/// reset) go to a pinned ring. Nothing here writes the World, steps it or draws random numbers; the table can be
/// rebuilt from any accepted World (Rebuild).
/// </summary>
public sealed class EcsRenderBridge : IDisposable
{
    public const int EventInts = 6, EventHeader = 4, RequestHeader = 4, RequestArgs = 8, RequestInts = 2 + RequestArgs;
    public const int EventCreate = 1, EventDestroy = 2, EventMove = 3, EventReset = 4;
    private const int P = 10; // pose doubles per slot: position 3, orientation 4, scale 3
    private const double Raw = 4294967296.0;

    private sealed class Table
    {
        public EcsRenderKind Declaration;
        public float[] Matrices;  // shared: row * 16
        public int[] Entities;    // shared: row * 2 = handle index, generation
        public int[] RowSlot;     // row -> handle index
        public int Count;
    }

    private readonly Table[] tables;
    private readonly EcsRenderPose pose;
    private readonly EcsRenderField?[] poseSlots;
    private readonly ComponentId[] poseComponents;
    private readonly string[] requestNames;
    private readonly int[] requestArgCounts;
    private int[] events, counts, requests;
    private int eventCapacity, requestRead;
    // Per handle index: generation, kind (table index, -1 none), row, which selectors match (bit per table), which pose components are present.
    private uint[] slotGeneration = [];
    private int[] slotTable = [], slotRow = [];
    private uint[] slotMatch = [], slotPose = [];
    private bool[] slotLive = [];
    private double[] prev = [], cur = [];
    private bool built, broken, disposed;

    public long Tick { get; private set; } = -1;
    /// <summary>Pinned bytes this bridge owns (matrices, entity tables, counts, events, requests); 0 after Dispose.</summary>
    public long LedgerBytes { get; private set; }
    public int KindCount => tables.Length;
    public long EventsWritten => events is null ? 0 : (uint)events[0];

    public EcsRenderBridge(IEnumerable<EcsComponentSchema> schemas, EcsRenderPose pose, IEnumerable<EcsRenderKind> kinds,
        IEnumerable<(string Name, int Args)> requests = null, int eventCapacity = 65536, int requestCapacity = 256)
    {
        ArgumentNullException.ThrowIfNull(schemas); ArgumentNullException.ThrowIfNull(pose); ArgumentNullException.ThrowIfNull(kinds);
        var byId = new Dictionary<ComponentId, EcsComponentSchema>();
        foreach (var s in schemas) byId[s.Id] = s;
        this.pose = pose; poseSlots = pose.Slots();
        // Pose: fields exist and are Int64; orientation 4 or none; scale 3 or none.
        for (int i = 0; i < P; i++) if (poseSlots[i] is { } f) CheckField(byId, f, "pose." + SlotName(i));
        if (Enumerable.Range(3, 4).Count(i => poseSlots[i] is not null) is not (0 or 4)) throw new EcsRenderBridgeException("ECS_BRIDGE_POSE_ORIENTATION", "orientation needs x, y, z and w (or none for identity)");
        if (Enumerable.Range(7, 3).Count(i => poseSlots[i] is not null) is not (0 or 3)) throw new EcsRenderBridgeException("ECS_BRIDGE_POSE_SCALE", "scale needs x, y and z (or none for 1)");
        poseComponents = poseSlots.Where(f => f is not null).Select(f => f.Value.Component).Distinct().ToArray();
        if (poseComponents.Length > 8) throw new EcsRenderBridgeException("ECS_BRIDGE_POSE_COMPONENTS", "at most 8 components hold the pose");
        var list = kinds.ToArray();
        if (list.Length is 0 or > 32) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_COUNT", $"{list.Length} kinds (1..32)");
        foreach (var k in list)
        {
            ArgumentNullException.ThrowIfNull(k);
            if (k.Kind < 0 || k.Kind > 0xFFFF) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_NUMBER", $"kind {k.Kind} (0..65535)");
            if (!NameOk(k.Name)) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_NAME", $"kind {k.Kind}: '{k.Name}' (letters, digits, - _ .)");
            if (k.Capacity is < 1 or > 1 << 20) throw new EcsRenderBridgeException("ECS_BRIDGE_CAPACITY", $"kind {k.Name} capacity {k.Capacity} (1..1048576)");
            if (k.Component is { } c) { if (!byId.ContainsKey(c)) throw new EcsRenderBridgeException("ECS_BRIDGE_COMPONENT_UNKNOWN", $"kind {k.Name}: component {c}"); }
            else CheckField(byId, k.Field.Value, "kind " + k.Name);
        }
        foreach (var g in list.GroupBy(k => k.Kind)) if (g.Count() > 1) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_DUPLICATE", $"kind number {g.Key} declared {g.Count()} times");
        foreach (var g in list.GroupBy(k => k.Name)) if (g.Count() > 1) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_DUPLICATE", $"kind name {g.Key} declared {g.Count()} times");
        // Two declarations that can hold the same entity: the same selector, two values of one field are fine,
        // a field and a component (or two components) can both match one entity: rejected here, not at run time.
        for (int a = 0; a < list.Length; a++)
            for (int b = a + 1; b < list.Length; b++)
            {
                var x = list[a]; var y = list[b];
                bool disjoint = x.Field is { } fx && y.Field is { } fy && fx == fy && x.Value != y.Value;
                if (!disjoint) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_OVERLAP",
                    $"kinds {x.Name} and {y.Name} can both match one entity (use one Int64 field with different values, or one kind per component)");
            }
        tables = list.Select(k => new Table
        {
            Declaration = k, Matrices = Pinned<float>(k.Capacity * 16), Entities = Pinned<int>(k.Capacity * 2), RowSlot = new int[k.Capacity],
        }).ToArray();
        var req = (requests ?? []).ToArray();
        if (req.Length > 64) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_COUNT", $"{req.Length} request names (at most 64)");
        foreach (var r in req)
        {
            if (!NameOk(r.Name)) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_NAME", $"'{r.Name}' (letters, digits, - _ .)");
            if (r.Args is < 0 or > RequestArgs) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_ARGS", $"{r.Name}: {r.Args} integers (0..{RequestArgs})");
        }
        foreach (var g in req.GroupBy(r => r.Name)) if (g.Count() > 1) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_DUPLICATE", g.Key);
        requestNames = req.Select(r => r.Name).ToArray(); requestArgCounts = req.Select(r => r.Args).ToArray();
        if (eventCapacity < 16 || requestCapacity < 1) throw new EcsRenderBridgeException("ECS_BRIDGE_RING", "event capacity >= 16, request capacity >= 1");
        this.eventCapacity = eventCapacity;
        events = Pinned<int>(EventHeader + eventCapacity * EventInts); events[1] = eventCapacity;
        counts = Pinned<int>(tables.Length);
        this.requests = Pinned<int>(RequestHeader + requestCapacity * RequestInts); this.requests[1] = requestCapacity; this.requests[2] = RequestArgs;
    }

    private static bool NameOk(string n) => !string.IsNullOrEmpty(n) && n.Length <= 64 && n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.');
    private static string SlotName(int i) => i switch { < 3 => "position" + "xyz"[i], < 7 => "orientation" + "xyzw"[i - 3], _ => "scale" + "xyz"[i - 7] };
    private static void CheckField(Dictionary<ComponentId, EcsComponentSchema> byId, EcsRenderField f, string where)
    {
        if (!byId.TryGetValue(f.Component, out var schema)) throw new EcsRenderBridgeException("ECS_BRIDGE_COMPONENT_UNKNOWN", $"{where}: component {f.Component}");
        var field = schema.Fields.FirstOrDefault(x => x.Id == f.Field) ?? throw new EcsRenderBridgeException("ECS_BRIDGE_FIELD_UNKNOWN", $"{where}: field {f.Field} is not in {schema.Name}");
        if (field.Kind != EcsValueKind.Int64) throw new EcsRenderBridgeException("ECS_BRIDGE_FIELD_KIND", $"{where}: {schema.Name}.{field.Name} is {field.Kind}, not Int64");
    }
    private T[] Pinned<T>(int n) where T : unmanaged
    {
        var a = GC.AllocateArray<T>(n, pinned: true);
        LedgerBytes += (long)n * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        return a;
    }

    // ---- shared memory for the page (the host wraps these as external ArrayBuffers) ----
    public Memory<float> Matrices(int table) => Live().tables[table].Matrices;
    public Memory<int> Entities(int table) => Live().tables[table].Entities;
    public Memory<int> Counts => Live().counts;
    public Memory<int> Events => Live().events;
    public Memory<int> Requests => Live().requests;
    public int Count(int table) => tables[table].Count;
    public EcsRenderKind Kind(int table) => tables[table].Declaration;
    /// <summary>The page's description: kinds in table order (number, name, capacity) and request names with their integer counts.</summary>
    public string Describe()
    {
        var sb = new StringBuilder("{\"kinds\":[");
        for (int i = 0; i < tables.Length; i++)
        {
            var k = tables[i].Declaration;
            sb.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"{{\"kind\":{k.Kind},\"name\":\"{k.Name}\",\"capacity\":{k.Capacity}}}");
        }
        sb.Append("],\"requests\":[");
        for (int i = 0; i < requestNames.Length; i++) sb.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"{{\"name\":\"{requestNames[i]}\",\"args\":{requestArgCounts[i]}}}");
        return sb.Append("],\"eventInts\":6,\"eventHeader\":4,\"requestHeader\":4,\"requestInts\":10}").ToString();
    }

    // ---- reading the World ----

    /// <summary>Builds the table from an accepted World (all entities). The page receives a reset event and every row again.</summary>
    public void Rebuild(EcsWorld world)
    {
        Live(); ArgumentNullException.ThrowIfNull(world);
        int capacity = world.EntityCapacity;
        if (slotGeneration.Length != capacity)
        {
            slotGeneration = new uint[capacity]; slotTable = new int[capacity]; slotRow = new int[capacity];
            slotMatch = new uint[capacity]; slotPose = new uint[capacity]; slotLive = new bool[capacity];
            prev = new double[capacity * P]; cur = new double[capacity * P];
        }
        Array.Fill(slotTable, -1); Array.Clear(slotLive); Array.Clear(slotMatch); Array.Clear(slotPose);
        foreach (var t in tables) t.Count = 0;
        broken = false; built = true;
        Emit(EventReset, -1, -1, 0, 0, 0);
        foreach (var e in world.Entities) Born(e);
        Tick = world.Tick;
        PublishCounts();
    }

    /// <summary>The accepted changes of the next tick (EcsWorld.StepChanges, MutableRigidSession.StepChanges().Ecs).
    /// A missed tick, an unknown handle or an entity without pose stops with a code; Rebuild then starts again.</summary>
    public void Apply(EcsStepChangesResult changes)
    {
        Live(); ArgumentNullException.ThrowIfNull(changes);
        if (!built || broken) throw new EcsRenderBridgeException("ECS_BRIDGE_REBUILD_REQUIRED", broken ? "a previous Apply stopped" : "Rebuild(world) first");
        if (changes.Tick != Tick + 1) throw new EcsRenderBridgeException("ECS_BRIDGE_TICK", $"changes of tick {changes.Tick} after tick {Tick}: Rebuild(world)");
        broken = true;
        // Interpolation: the previous tick is this tick's start; unchanged entities stay still.
        Array.Copy(cur, prev, cur.Length);
        foreach (var d in changes.DestroyedEntities)
        {
            int s = Slot(d.Handle, d.EntityId);
            if (slotTable[s] >= 0) RemoveRow(s);
            slotLive[s] = false; slotMatch[s] = 0; slotPose[s] = 0;
        }
        foreach (var e in changes.CreatedEntities) Born(e);
        foreach (var c in changes.ComponentChanges)
        {
            int s = Slot(c.Handle, c.EntityId);
            bool poseChanged = Read(s, c.ComponentId, c.Component);
            Place(s, c.EntityId, newborn: false);
            _ = poseChanged;
        }
        Tick = changes.Tick;
        PublishCounts();
        broken = false;
    }

    private void Born(EcsEntityState e)
    {
        int s = e.Handle.Index;
        if ((uint)s >= (uint)slotLive.Length) throw new EcsRenderBridgeException("ECS_BRIDGE_LIFETIME", $"entity {e.Id} handle {s} outside the World capacity");
        if (slotLive[s]) throw new EcsRenderBridgeException("ECS_BRIDGE_LIFETIME", $"entity {e.Id} created on live handle {s}");
        slotLive[s] = true; slotGeneration[s] = e.Handle.Generation; slotMatch[s] = 0; slotPose[s] = 0; slotTable[s] = -1;
        Defaults(s);
        foreach (var c in e.Components) Read(s, c.ComponentId, c);
        // Born this tick: previous = current (no interpolation from the origin).
        Array.Copy(cur, s * P, prev, s * P, P);
        Place(s, e.Id, newborn: true);
    }
    private void Defaults(int s)
    {
        var p = cur.AsSpan(s * P, P); p.Clear(); p[6] = 1; p[7] = p[8] = p[9] = 1;
    }
    private int Slot(EcsEntityHandle h, EntityId id)
    {
        if ((uint)h.Index >= (uint)slotLive.Length || !slotLive[h.Index] || slotGeneration[h.Index] != h.Generation)
            throw new EcsRenderBridgeException("ECS_BRIDGE_LIFETIME", $"entity {id} handle {h.Index}/{h.Generation} is not live in the bridge");
        return h.Index;
    }
    /// <summary>One component of slot s was set (or removed: null): selector bits, pose fields.</summary>
    private bool Read(int s, ComponentId id, EcsComponent component)
    {
        for (int t = 0; t < tables.Length; t++)
        {
            var k = tables[t].Declaration;
            if (k.SelectorComponent != id) continue;
            bool match = component is not null && (k.Component is not null || component.Get(k.Field.Value.Field).Raw == k.Value);
            if (match) slotMatch[s] |= 1u << t; else slotMatch[s] &= ~(1u << t);
        }
        int pc = Array.IndexOf(poseComponents, id);
        if (pc < 0) return false;
        if (component is null) { slotPose[s] &= ~(1u << pc); return true; }
        slotPose[s] |= 1u << pc;
        var p = cur.AsSpan(s * P, P);
        for (int i = 0; i < P; i++)
            if (poseSlots[i] is { } f && f.Component == id) p[i] = component.Get(f.Field).Raw / Raw;
        return true;
    }
    /// <summary>Moves slot s to the table its selectors name now (or none).</summary>
    private void Place(int s, EntityId id, bool newborn)
    {
        uint m = slotMatch[s];
        int target = m == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(m);
        if (m != 0 && (m & (m - 1)) != 0) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_AMBIGUOUS", $"entity {id} matches more than one kind");
        if (target >= 0 && slotPose[s] != (1u << poseComponents.Length) - 1) throw PoseMissing(s, id, target);
        if (slotTable[s] == target) return;
        if (slotTable[s] >= 0) RemoveRow(s);
        if (target < 0) return;
        var t = tables[target];
        if (t.Count == t.Declaration.Capacity) throw new EcsRenderBridgeException("ECS_BRIDGE_KIND_FULL", $"kind {t.Declaration.Name} holds {t.Count} (capacity {t.Declaration.Capacity}); entity {id}");
        int row = t.Count++;
        t.RowSlot[row] = s; t.Entities[row * 2] = s; t.Entities[row * 2 + 1] = (int)slotGeneration[s];
        slotTable[s] = target; slotRow[s] = row;
        Emit(EventCreate, target, row, s, (int)slotGeneration[s], newborn ? 1 : 0);
    }
    // Kept out of Place: a lambda there would allocate its closure on every call.
    private EcsRenderBridgeException PoseMissing(int s, EntityId id, int target)
    {
        var missing = new List<string>();
        for (int i = 0; i < poseComponents.Length; i++) if ((slotPose[s] & (1u << i)) == 0) missing.Add(poseComponents[i].ToString());
        return new("ECS_BRIDGE_POSE_MISSING", $"entity {id} is kind {tables[target].Declaration.Name} but has no {string.Join("/", missing)}");
    }
    private void RemoveRow(int s)
    {
        var t = tables[slotTable[s]]; int row = slotRow[s], last = t.Count - 1;
        Emit(EventDestroy, slotTable[s], row, s, (int)slotGeneration[s], 0);
        if (row != last)
        {
            int moved = t.RowSlot[last];
            t.RowSlot[row] = moved; slotRow[moved] = row;
            t.Entities[row * 2] = moved; t.Entities[row * 2 + 1] = (int)slotGeneration[moved];
            Emit(EventMove, slotTable[s], row, moved, (int)slotGeneration[moved], last);
        }
        t.Count = last; slotTable[s] = -1;
    }
    private void Emit(int type, int table, int row, int index, int generation, int aux)
    {
        uint n = (uint)events[0];
        int b = EventHeader + (int)(n % (uint)eventCapacity) * EventInts;
        events[b] = type; events[b + 1] = table; events[b + 2] = row; events[b + 3] = index; events[b + 4] = generation; events[b + 5] = aux;
        System.Threading.Volatile.Write(ref events[0], (int)(n + 1));
    }
    private void PublishCounts() { for (int t = 0; t < tables.Length; t++) counts[t] = tables[t].Count; }

    // ---- per frame ----

    /// <summary>Writes every live row: the pose at alpha between the previous (0) and the current (1) tick.
    /// three.js Matrix4.compose(position, quaternion, scale), column-major float. No allocation.</summary>
    public void Write(double alpha)
    {
        Live();
        if (!built || broken) throw new EcsRenderBridgeException("ECS_BRIDGE_REBUILD_REQUIRED", "Rebuild(world) first");
        if (!(alpha >= 0 && alpha <= 1)) throw new EcsRenderBridgeException("ECS_BRIDGE_ALPHA", alpha.ToString(CultureInfo.InvariantCulture));
        foreach (var t in tables)
        {
            var m = t.Matrices.AsSpan();
            for (int row = 0; row < t.Count; row++) Compose(t.RowSlot[row], alpha, m.Slice(row * 16, 16));
        }
    }
    private void Compose(int s, double a, Span<float> te)
    {
        var p0 = prev.AsSpan(s * P, P); var p1 = cur.AsSpan(s * P, P);
        double px = p0[0] + (p1[0] - p0[0]) * a, py = p0[1] + (p1[1] - p0[1]) * a, pz = p0[2] + (p1[2] - p0[2]) * a;
        // nlerp on the shorter arc
        double sign = p0[3] * p1[3] + p0[4] * p1[4] + p0[5] * p1[5] + p0[6] * p1[6] < 0 ? -1 : 1;
        double x = p0[3] + (sign * p1[3] - p0[3]) * a, y = p0[4] + (sign * p1[4] - p0[4]) * a, z = p0[5] + (sign * p1[5] - p0[5]) * a, w = p0[6] + (sign * p1[6] - p0[6]) * a;
        double n = Math.Sqrt(x * x + y * y + z * z + w * w);
        if (n > 0) { x /= n; y /= n; z /= n; w /= n; } else { x = y = z = 0; w = 1; }
        double sx = p0[7] + (p1[7] - p0[7]) * a, sy = p0[8] + (p1[8] - p0[8]) * a, sz = p0[9] + (p1[9] - p0[9]) * a;
        double x2 = x + x, y2 = y + y, z2 = z + z, xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
        te[0] = (float)((1 - (yy + zz)) * sx); te[1] = (float)((xy + wz) * sx); te[2] = (float)((xz - wy) * sx); te[3] = 0;
        te[4] = (float)((xy - wz) * sy); te[5] = (float)((1 - (xx + zz)) * sy); te[6] = (float)((yz + wx) * sy); te[7] = 0;
        te[8] = (float)((xz + wy) * sz); te[9] = (float)((yz - wx) * sz); te[10] = (float)((1 - (xx + yy)) * sz); te[11] = 0;
        te[12] = (float)px; te[13] = (float)py; te[14] = (float)pz; te[15] = 1;
    }

    /// <summary>The pose the bridge holds for a live handle: previous and current tick (position, orientation xyzw, scale), for checks.</summary>
    public (double[] Previous, double[] Current) PoseOf(EcsEntityHandle h)
    {
        int s = Slot(h, default);
        return (prev.AsSpan(s * P, P).ToArray(), cur.AsSpan(s * P, P).ToArray());
    }
    /// <summary>(table, row) of a live handle, or (-1, -1).</summary>
    public (int Table, int Row) RowOf(EcsEntityHandle h)
    {
        int s = Slot(h, default);
        return slotTable[s] < 0 ? (-1, -1) : (slotTable[s], slotRow[s]);
    }

    // ---- page -> C# ----

    /// <summary>Requests the page wrote since the last call, in order, stamped with the tick they enter.
    /// Call at a tick boundary and record them as that tick's input; a replay uses the record (the page is not asked).</summary>
    public void TakeRequests(long tick, List<EcsBridgeRequest> into)
    {
        Live(); ArgumentNullException.ThrowIfNull(into);
        int cap = requests[1];
        int written = System.Threading.Volatile.Read(ref requests[0]);
        if ((uint)(written - requestRead) > (uint)cap) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_OVERRUN", $"{written - requestRead} requests since the last tick (capacity {cap})");
        for (; requestRead != written; requestRead++)
        {
            int b = RequestHeader + (int)((uint)requestRead % (uint)cap) * RequestInts;
            int name = requests[b], argc = requests[b + 1];
            if ((uint)name >= (uint)requestNames.Length || argc != requestArgCounts[name]) throw new EcsRenderBridgeException("ECS_BRIDGE_REQUEST_FORM", $"request {name} with {argc} integers");
            into.Add(new(tick, requestNames[name], requests.AsSpan(b + 2, argc).ToArray()));
        }
        requests[3] = requestRead;
    }

    private EcsRenderBridge Live() => disposed ? throw new ObjectDisposedException(nameof(EcsRenderBridge)) : this;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var t in tables) { t.Matrices = null; t.Entities = null; }
        events = counts = requests = null;
        LedgerBytes = 0;
    }
}
