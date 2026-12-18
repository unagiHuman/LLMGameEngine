using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Engine.Simulation.Fast;

namespace Engine.Js.Ecs.Fast;

/// <summary>A declaration or a state the bridge cannot draw. Code names the rule.</summary>
public sealed class FastRenderBridgeException(string code, string detail) : Exception(code + ": " + detail)
{
    public string Code { get; } = code;
}

/// <summary>Where a row's pose lives: float columns of one table. Position is required; orientation xyzw all four or
/// none (identity); scale xyz all three or none (1).</summary>
public sealed record FastRenderPose(FastColumn<float> PositionX, FastColumn<float> PositionY, FastColumn<float> PositionZ)
{
    public FastColumn<float>? OrientationX { get; init; }
    public FastColumn<float>? OrientationY { get; init; }
    public FastColumn<float>? OrientationZ { get; init; }
    public FastColumn<float>? OrientationW { get; init; }
    public FastColumn<float>? ScaleX { get; init; }
    public FastColumn<float>? ScaleY { get; init; }
    public FastColumn<float>? ScaleZ { get; init; }
    internal FastColumn<float>?[] Slots() => [PositionX, PositionY, PositionZ, OrientationX, OrientationY, OrientationZ, OrientationW, ScaleX, ScaleY, ScaleZ];
}

/// <summary>A kind of look: every row of one table. The page decides what it looks like (ecs.js define).
/// <see cref="Attributes"/> (J16b): per-row values of the table the page reads as instance attributes.</summary>
public sealed record FastRenderKind(int Kind, string Name, FastTable Table, FastRenderPose Pose)
{
    /// <summary>Instance attributes of this kind (at most <see cref="FastRenderBridge.MaxAttributes"/>). Each is
    /// interpolated every frame by <see cref="FastRenderBridge.Write"/>, like the pose.</summary>
    public IReadOnlyList<FastRenderAttribute> Attributes { get; init; } = [];
}

/// <summary>How <see cref="FastRenderBridge.Write"/> takes one attribute component between the previous and the
/// current tick.</summary>
public enum FastInterpolationMode : byte
{
    /// <summary>previous + (current - previous) * alpha.</summary>
    Linear = 0,
    /// <summary>A value on a circle of <see cref="FastInterpolation.Period"/> (a phase, an angle): the shorter way
    /// round, the result in [0, period).</summary>
    Cyclic = 1,
    /// <summary>The current value (an id, a variant: values that do not blend).</summary>
    Current = 2,
}

/// <summary>The interpolation of one attribute component: <see cref="Linear"/>, <see cref="Current"/> or
/// <see cref="Cyclic"/>(period).</summary>
public readonly record struct FastInterpolation(FastInterpolationMode Mode, float Period)
{
    public static FastInterpolation Linear => new(FastInterpolationMode.Linear, 0f);
    public static FastInterpolation Current => new(FastInterpolationMode.Current, 0f);
    /// <summary>A value that wraps at <paramref name="period"/> (positive, finite): 0.9 to 0.1 with period 1 goes
    /// through 1 / 0, not back through 0.5.</summary>
    public static FastInterpolation Cyclic(float period) => new(FastInterpolationMode.Cyclic, period);
}

/// <summary>J16b: 1..4 float columns of the kind's table that the page reads as one instance attribute (vec1..vec4,
/// <c>attribute vec4 name;</c> in the vertex shader), one interpolation per component. ecs.js:
/// <c>ecs.define(kind, {instanced: true, geometry, material, attributes: ['name']})</c>.</summary>
public sealed record FastRenderAttribute(string Name, FastColumn<float>[] Columns, FastInterpolation[] Interpolation);

/// <summary>J16b: a page request with typed values. <see cref="Types"/> has one letter per value, at most
/// <see cref="FastRenderBridge.RequestArgs"/>: <c>i</c> int32, <c>f</c> float32 (carried as its bits). Float values
/// must be finite and inside [<see cref="Min"/>, <see cref="Max"/>]; the page stops others at ecs.request, and
/// <see cref="FastRenderBridge.TakeRequests(long, List{FastRequestValue})"/> rejects them.</summary>
public sealed record FastRequest(string Name, string Types)
{
    public float Min { get; init; } = -float.MaxValue;
    public float Max { get; init; } = float.MaxValue;
}

/// <summary>The values of one request (at most <see cref="FastRenderBridge.RequestArgs"/> slots of 32 bits).</summary>
[System.Runtime.CompilerServices.InlineArray(FastRenderBridge.RequestArgs)]
public struct FastRequestBits
{
    private int element;
}

/// <summary>One request taken at a tick boundary: the tick it enters, the declared request (index and name), and its
/// values as bits. Record these (they are plain values) to replay a run.</summary>
public readonly struct FastRequestValue
{
    private readonly FastRequestBits bits;
    internal FastRequestValue(long tick, int request, string name, string types, in FastRequestBits bits)
    {
        Tick = tick; Request = request; Name = name; Types = types; this.bits = bits;
    }

    /// <summary>A recorded request (for a replay): the same values give the same bits.</summary>
    public static FastRequestValue FromBits(long tick, int request, string name, string types, ReadOnlySpan<int> bits)
    {
        if (bits.Length != types.Length || bits.Length > FastRenderBridge.RequestArgs) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_FORM", $"{name}: {bits.Length} values for types '{types}'");
        var b = new FastRequestBits();
        for (int i = 0; i < bits.Length; i++) b[i] = bits[i];
        return new FastRequestValue(tick, request, name, types, b);
    }

    public long Tick { get; }
    /// <summary>The request's index in the bridge's declaration order.</summary>
    public int Request { get; }
    public string Name { get; }
    /// <summary>One letter per value: i or f.</summary>
    public string Types { get; }
    public int Count => Types.Length;
    /// <summary>The 32 bits of value k (an int, or a float's bits).</summary>
    public int Bits(int k) { Check(k); return bits[k]; }
    public int Int(int k) { Check(k, 'i'); return bits[k]; }
    public float Float(int k) { Check(k, 'f'); return BitConverter.Int32BitsToSingle(bits[k]); }

    private void Check(int k, char type = '\0')
    {
        if ((uint)k >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(k), $"request {Name} has {Count} values");
        if (type != '\0' && Types[k] != type) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_TYPE", $"request {Name} value {k} is '{Types[k]}' (types '{Types}'), read as '{type}'");
    }
}

/// <summary>
/// Reads a <see cref="FastWorld"/> directly: per kind the table's rows are the instance rows (row i of the table is
/// matrix i), the entity table is (slot, generation) per row, and the world's structural log becomes the page's events
/// (create / destroy / move / reset). Each frame <see cref="Write"/> interpolates Previous() and Current() of the pose
/// columns (position linear, orientation nlerp on the shorter arc, scale linear: the formula of EcsRenderBridge) into
/// three.js Matrix4.compose matrices (column-major float). Same shared layout as EcsRenderBridge, so js/engine/ecs.js
/// draws a kind with one InstancedMesh. Nothing here writes the world.
/// </summary>
public sealed class FastRenderBridge : IDisposable
{
    public const int EventInts = 6, EventHeader = 4, RequestHeader = 4, RequestArgs = 8, RequestInts = 2 + RequestArgs;
    public const int EventCreate = 1, EventDestroy = 2, EventMove = 3, EventReset = 4;
    /// <summary>Instance attributes per kind (WebGL2 has 16 vertex attributes; the matrix takes 4, and position, normal,
    /// uv and a few more stay free).</summary>
    public const int MaxAttributes = 8;

    /// <summary>Names three.js gives its own vertex attributes (an instance attribute may not hide them).</summary>
    private static readonly string[] ReservedAttributeNames =
        ["position", "normal", "uv", "uv1", "uv2", "uv3", "color", "tangent", "skinIndex", "skinWeight", "instanceMatrix", "instanceColor", "batchId", "morphTarget0", "morphTarget1", "morphTarget2", "morphTarget3", "morphTarget4", "morphTarget5", "morphTarget6", "morphTarget7", "morphNormal0", "morphNormal1", "morphNormal2", "morphNormal3"];

    private sealed class AttributeState
    {
        public required FastRenderAttribute Declaration;
        public required FastColumn<float>[] Columns;
        public required FastInterpolationMode[] Modes;
        public required double[] Periods;
        public required float[] Data;       // shared: row * Columns.Length
        public int[] Snap = [];             // J17b: snapshot column per component
    }

    private sealed class Table
    {
        public required FastRenderKind Declaration;
        public required FastColumn<float>?[] Pose;
        public required float[] Matrices;   // shared: row * 16
        public required int[] Entities;     // shared: row * 2 = slot, generation
        public required AttributeState[] Attributes;
        public long LogRead;
        public int[] PoseSnap = [];         // J17b: snapshot column per pose slot (-1: none)
    }

    /// <summary>J17b: the pose and attribute columns of one tick (Previous and Current), copied right after Step so that
    /// Write can run while the next Step changes the world (JsGameOptions.Step). Two sets: shown (Write reads it) and
    /// pending (Snapshot fills it on the step thread; Sync swaps it in on the draw thread).</summary>
    private sealed class SnapshotSet
    {
        public required float[][] Prev, Cur;  // per snapshot column (Prev is null when no use needs the previous value)
        public required bool[] Same;          // Previous was Current (column not written this tick, Load, a discarded tick)
        public required int[] Rows;           // per table
        public required long[] Log;           // per table: world.LogWritten when taken
        public long Tick;
        public bool Ready;
    }

    private readonly FastWorld world;
    private readonly Table[] tables;
    private readonly string[] requestNames, requestTypes;
    private readonly int[] requestArgCounts;
    private readonly float[] requestMin, requestMax;
    private readonly bool[] requestHasFloats;
    private int[] events, counts, requests;
    private readonly int eventCapacity;
    private int requestRead;
    private bool built, disposed;
    // J17b snapshot columns (unique over the kinds' pose slots and attribute columns), allocated at the first Snapshot().
    private FastColumn<float>[] snapColumns = [];
    private bool[] snapNeedsPrev = [];
    private SnapshotSet? shown, pending;

    /// <summary>Pinned bytes this bridge owns; 0 after Dispose.</summary>
    public long LedgerBytes { get; private set; }
    public int KindCount => tables.Length;
    public long EventsWritten => (uint)events[0];
    /// <summary>Requests <see cref="TakeRequests(long, List{FastRequestValue})"/> left out because a float was not finite
    /// or outside the declared range (since the bridge was made).</summary>
    public long RejectedRequests { get; private set; }
    /// <summary>J17b: true once <see cref="Snapshot"/> was called: <see cref="Write"/> reads the snapshot, not the world.</summary>
    public bool Snapshots => shown is not null;
    /// <summary>J17b: managed bytes of the two snapshot sets (0 before the first <see cref="Snapshot"/>).</summary>
    public long SnapshotBytes { get; private set; }

    public FastRenderBridge(FastWorld world, IEnumerable<FastRenderKind> kinds, IEnumerable<(string Name, int Args)>? requests = null,
        int eventCapacity = 65536, int requestCapacity = 256)
        : this(world, kinds, IntRequests(requests), eventCapacity, requestCapacity) { }

    /// <summary>J16b: requests with typed values (<see cref="FastRequest"/>: int32 and float32).</summary>
    public FastRenderBridge(FastWorld world, IEnumerable<FastRenderKind> kinds, IEnumerable<FastRequest> requests,
        int eventCapacity = 65536, int requestCapacity = 256)
    {
        ArgumentNullException.ThrowIfNull(world); ArgumentNullException.ThrowIfNull(kinds);
        this.world = world;
        var list = kinds.ToArray();
        if (list.Length is 0 or > 32) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_COUNT", $"{list.Length} kinds (1..32)");
        foreach (var k in list)
        {
            ArgumentNullException.ThrowIfNull(k);
            if (k.Kind < 0 || k.Kind > 0xFFFF) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_NUMBER", $"kind {k.Kind} (0..65535)");
            if (!NameOk(k.Name)) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_NAME", $"kind {k.Kind}: '{k.Name}' (letters, digits, - _ .)");
            var slots = k.Pose.Slots();
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] is not { } c) continue;
                if (c.Table != k.Table.Index) throw new FastRenderBridgeException("ECS_BRIDGE_POSE_TABLE", $"kind {k.Name}: pose column {i} is not in the kind's table");
                try { world.Current(c); }
                catch (FastWorldException e) { throw new FastRenderBridgeException("ECS_BRIDGE_FIELD_UNKNOWN", $"kind {k.Name}: pose column {i}: {e.Message}"); }
            }
            if (Enumerable.Range(3, 4).Count(i => slots[i] is not null) is not (0 or 4)) throw new FastRenderBridgeException("ECS_BRIDGE_POSE_ORIENTATION", $"kind {k.Name}: orientation needs x, y, z and w (or none)");
            if (Enumerable.Range(7, 3).Count(i => slots[i] is not null) is not (0 or 3)) throw new FastRenderBridgeException("ECS_BRIDGE_POSE_SCALE", $"kind {k.Name}: scale needs x, y and z (or none)");
        }
        foreach (var g in list.GroupBy(k => k.Kind)) if (g.Count() > 1) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_DUPLICATE", $"kind number {g.Key}");
        foreach (var g in list.GroupBy(k => k.Name)) if (g.Count() > 1) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_DUPLICATE", $"kind name {g.Key}");
        foreach (var g in list.GroupBy(k => k.Table.Index)) if (g.Count() > 1) throw new FastRenderBridgeException("ECS_BRIDGE_KIND_OVERLAP", $"two kinds draw table {g.Key} (one kind per table)");
        foreach (var k in list) CheckAttributes(world, k);
        tables = list.Select(k =>
        {
            int cap = world.Capacity(k.Table);
            var attributes = k.Attributes.Select(a => new AttributeState
            {
                Declaration = a, Columns = a.Columns.ToArray(), Modes = a.Interpolation.Select(m => m.Mode).ToArray(),
                Periods = a.Interpolation.Select(m => (double)m.Period).ToArray(), Data = Pinned<float>(cap * a.Columns.Length),
            }).ToArray();
            return new Table { Declaration = k, Pose = k.Pose.Slots(), Matrices = Pinned<float>(cap * 16), Entities = Pinned<int>(cap * 2), Attributes = attributes };
        }).ToArray();
        IndexSnapshotColumns();
        writeRows = new int[tables.Length];
        ArgumentNullException.ThrowIfNull(requests);
        var req = requests.ToArray();
        if (req.Length > 64) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_COUNT", $"{req.Length} request names (at most 64)");
        foreach (var r in req)
        {
            ArgumentNullException.ThrowIfNull(r);
            if (!NameOk(r.Name)) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_NAME", $"'{r.Name}'");
            if (r.Types is null || r.Types.Length > RequestArgs || r.Types.Any(ch => ch is not ('i' or 'f')))
                throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_ARGS", $"{r.Name}: types '{r.Types}' (0..{RequestArgs} letters, i = int32, f = float32)");
            if (!float.IsFinite(r.Min) || !float.IsFinite(r.Max) || !(r.Min <= r.Max))
                throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_RANGE", $"{r.Name}: float range [{r.Min}, {r.Max}] (finite, min <= max)");
        }
        foreach (var g in req.GroupBy(r => r.Name)) if (g.Count() > 1) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_DUPLICATE", g.Key);
        requestNames = req.Select(r => r.Name).ToArray(); requestArgCounts = req.Select(r => r.Types.Length).ToArray();
        requestTypes = req.Select(r => r.Types).ToArray(); requestHasFloats = req.Select(r => r.Types.Contains('f')).ToArray();
        requestMin = req.Select(r => r.Min).ToArray(); requestMax = req.Select(r => r.Max).ToArray();
        if (eventCapacity < 16 || requestCapacity < 1) throw new FastRenderBridgeException("ECS_BRIDGE_RING", "event capacity >= 16, request capacity >= 1");
        this.eventCapacity = eventCapacity;
        events = Pinned<int>(EventHeader + eventCapacity * EventInts); events[1] = eventCapacity;
        counts = Pinned<int>(tables.Length);
        this.requests = Pinned<int>(RequestHeader + requestCapacity * RequestInts); this.requests[1] = requestCapacity; this.requests[2] = RequestArgs;
    }

    private static IEnumerable<FastRequest> IntRequests(IEnumerable<(string Name, int Args)>? requests)
    {
        var list = new List<FastRequest>();
        foreach (var r in requests ?? [])
        {
            if (r.Args is < 0 or > RequestArgs) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_ARGS", $"{r.Name}: {r.Args} integers (0..{RequestArgs})");
            list.Add(new FastRequest(r.Name, new string('i', r.Args)));
        }
        return list;
    }

    private static void CheckAttributes(FastWorld world, FastRenderKind k)
    {
        var attributes = k.Attributes ?? throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_SIZE", $"kind {k.Name}: Attributes is null");
        if (attributes.Count > MaxAttributes) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_COUNT", $"kind {k.Name}: {attributes.Count} attributes (at most {MaxAttributes})");
        for (int ai = 0; ai < attributes.Count; ai++)
        {
            var a = attributes[ai] ?? throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_SIZE", $"kind {k.Name}: attribute {ai} is null");
            if (!AttributeNameOk(a.Name)) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_NAME", $"kind {k.Name}: '{a.Name}' (a GLSL name: a letter, then letters, digits or _, at most 64; not gl_ / webgl_ / __)");
            if (Array.IndexOf(ReservedAttributeNames, a.Name) >= 0) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_NAME", $"kind {k.Name}: '{a.Name}' is a three.js attribute ({string.Join(", ", ReservedAttributeNames)})");
            for (int bi = 0; bi < ai; bi++) if (attributes[bi].Name == a.Name) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_NAME", $"kind {k.Name}: '{a.Name}' is declared twice");
            if (a.Columns is null || a.Columns.Length is 0 or > 4) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_SIZE", $"kind {k.Name}: attribute '{a.Name}' has {a.Columns?.Length ?? 0} columns (1..4)");
            if (a.Interpolation is null || a.Interpolation.Length != a.Columns.Length) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_SIZE", $"kind {k.Name}: attribute '{a.Name}' has {a.Columns.Length} columns and {a.Interpolation?.Length ?? 0} interpolations (one per column)");
            for (int i = 0; i < a.Columns.Length; i++)
            {
                var c = a.Columns[i];
                if (c.Table != k.Table.Index) throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_TABLE", $"kind {k.Name}: attribute '{a.Name}' column {i} is not in the kind's table");
                try { world.Current(c); }
                catch (FastWorldException e) { throw new FastRenderBridgeException("ECS_BRIDGE_FIELD_UNKNOWN", $"kind {k.Name}: attribute '{a.Name}' column {i}: {e.Message}"); }
                var m = a.Interpolation[i];
                if (m.Mode is not (FastInterpolationMode.Linear or FastInterpolationMode.Cyclic or FastInterpolationMode.Current))
                    throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_SIZE", $"kind {k.Name}: attribute '{a.Name}' component {i}: interpolation {(int)m.Mode}");
                if (m.Mode == FastInterpolationMode.Cyclic && !(float.IsFinite(m.Period) && m.Period > 0))
                    throw new FastRenderBridgeException("ECS_BRIDGE_ATTRIBUTE_PERIOD", $"kind {k.Name}: attribute '{a.Name}' component {i}: period {m.Period} (positive, finite)");
            }
        }
    }

    private static bool AttributeNameOk(string n) =>
        !string.IsNullOrEmpty(n) && n.Length <= 64 && char.IsAsciiLetter(n[0]) && n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')
        && !n.StartsWith("gl_", StringComparison.Ordinal) && !n.StartsWith("webgl", StringComparison.Ordinal) && !n.Contains("__", StringComparison.Ordinal);

    private static bool NameOk(string n) => !string.IsNullOrEmpty(n) && n.Length <= 64 && n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.');
    private T[] Pinned<T>(int n) where T : unmanaged
    {
        var a = GC.AllocateArray<T>(n, pinned: true);
        LedgerBytes += (long)n * System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
        return a;
    }

    // ---- shared memory for the page (same layout as EcsRenderBridge) ----
    public Memory<float> Matrices(int table) => Live().tables[table].Matrices;
    public Memory<int> Entities(int table) => Live().tables[table].Entities;
    public Memory<int> Counts => Live().counts;
    public Memory<int> Events => Live().events;
    public Memory<int> Requests => Live().requests;
    public int Count(int table) => counts[table];
    /// <summary>Instance attributes of a kind (in declaration order).</summary>
    public int AttributeCount(int table) => Live().tables[table].Attributes.Length;
    public string AttributeName(int table, int attribute) => Live().tables[table].Attributes[attribute].Declaration.Name;
    /// <summary>Shared values of an attribute: row * size + component, written by <see cref="Write"/>.</summary>
    public Memory<float> AttributeValues(int table, int attribute) => Live().tables[table].Attributes[attribute].Data;
    public string Describe()
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("{\"kinds\":[");
        for (int i = 0; i < tables.Length; i++)
        {
            var k = tables[i].Declaration;
            sb.Append(i == 0 ? "" : ",").Append(c, $"{{\"kind\":{k.Kind},\"name\":\"{k.Name}\",\"capacity\":{world.Capacity(k.Table)}");
            var attributes = tables[i].Attributes;
            if (attributes.Length > 0)
            {
                sb.Append(",\"attributes\":[");
                for (int a = 0; a < attributes.Length; a++)
                {
                    var d = attributes[a].Declaration;
                    sb.Append(a == 0 ? "" : ",").Append(c, $"{{\"name\":\"{d.Name}\",\"itemSize\":{d.Columns.Length},\"interpolation\":[");
                    for (int j = 0; j < d.Interpolation.Length; j++)
                    {
                        var m = d.Interpolation[j];
                        sb.Append(j == 0 ? "" : ",").Append(m.Mode switch
                        {
                            FastInterpolationMode.Cyclic => "\"cyclic " + m.Period.ToString("R", c) + "\"",
                            FastInterpolationMode.Current => "\"current\"",
                            _ => "\"linear\"",
                        });
                    }
                    sb.Append("]}");
                }
                sb.Append(']');
            }
            sb.Append('}');
        }
        sb.Append("],\"requests\":[");
        for (int i = 0; i < requestNames.Length; i++)
        {
            sb.Append(i == 0 ? "" : ",").Append(c, $"{{\"name\":\"{requestNames[i]}\",\"args\":{requestArgCounts[i]}");
            if (requestHasFloats[i]) sb.Append(c, $",\"types\":\"{requestTypes[i]}\",\"min\":{requestMin[i].ToString("R", c)},\"max\":{requestMax[i].ToString("R", c)}");
            sb.Append('}');
        }
        return sb.Append("],\"eventInts\":6,\"eventHeader\":4,\"requestHeader\":4,\"requestInts\":10}").ToString();
    }

    // ---- following the world ----

    /// <summary>Every row again: a reset event, then a create event per row (the page drops what it had).</summary>
    public void Rebuild()
    {
        Live();
        Emit(EventReset, -1, -1, 0, 0, 0);
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti]; var table = t.Declaration.Table;
            int n = world.Count(table);
            for (int row = 0; row < n; row++)
            {
                var e = world.EntityAt(table, row);
                t.Entities[row * 2] = e.Slot; t.Entities[row * 2 + 1] = (int)e.Generation;
                Emit(EventCreate, ti, row, e.Slot, (int)e.Generation, 1);
            }
            t.LogRead = world.LogWritten(table);
            counts[ti] = n;
        }
        built = true;
        if (shown is not null) { Take(shown); pending!.Ready = false; }
    }

    /// <summary>Takes the world's structural changes since the last call (create / destroy / row moves) as page events.
    /// Call after Step (and after Create / Destroy / Load between ticks). When the bridge fell further behind than the
    /// world's log holds, or the world was loaded, it rebuilds. No allocation.</summary>
    public void Sync()
    {
        Live();
        if (!built) { Rebuild(); return; }
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti]; var table = t.Declaration.Table;
            long written = world.LogWritten(table);
            if (written < t.LogRead || written - t.LogRead > world.LogCapacity) { Rebuild(); return; }
            for (; t.LogRead < written; t.LogRead++)
            {
                var e = world.LogAt(table, t.LogRead);
                switch (e.Type)
                {
                    case FastLogEntry.Create:
                        t.Entities[e.Row * 2] = e.Slot; t.Entities[e.Row * 2 + 1] = (int)e.Generation;
                        Emit(EventCreate, ti, e.Row, e.Slot, (int)e.Generation, 1);
                        break;
                    case FastLogEntry.Destroy:
                        Emit(EventDestroy, ti, e.Row, e.Slot, (int)e.Generation, 0);
                        break;
                    case FastLogEntry.Move:
                        t.Entities[e.Row * 2] = e.Slot; t.Entities[e.Row * 2 + 1] = (int)e.Generation;
                        Emit(EventMove, ti, e.Row, e.Slot, (int)e.Generation, e.Aux);
                        break;
                }
            }
            counts[ti] = world.Count(table);
        }
        if (shown is not null) Swap();
    }

    // ---- J17b: snapshot (Write while the next Step runs) ----

    /// <summary>J17b: copies the pose and attribute columns (Previous and Current) of the world's last tick into the bridge.
    /// Call it right after <c>world.Step()</c>, on the same thread, before anything else changes the world (with
    /// JsGameOptions.Step: in the Step hook). The next <see cref="Sync"/> makes it the one <see cref="Write"/> reads, and from
    /// the first call on, Write reads only snapshots: it never touches the world, so it can run on the draw thread while the
    /// next Step runs. Same values, same bits as reading the world. Memory: 2 sets of Previous and Current per used column
    /// (<see cref="SnapshotBytes"/>), allocated by the first call; no allocation afterwards.</summary>
    public void Snapshot()
    {
        Live();
        if (world.InStep) throw new FastRenderBridgeException("ECS_BRIDGE_IN_STEP", "Snapshot() inside Step (call it after world.Step() returns, on the same thread)");
        if (shown is null)
        {
            shown = NewSnapshot(); pending = NewSnapshot();
            if (built) Take(shown);
        }
        Take(pending!);
    }

    private void IndexSnapshotColumns()
    {
        var list = new List<FastColumn<float>>(); var prev = new List<bool>();
        int Index(FastColumn<float> c, bool needsPrev)
        {
            int i = list.IndexOf(c);
            if (i < 0) { list.Add(c); prev.Add(needsPrev); return list.Count - 1; }
            prev[i] |= needsPrev;
            return i;
        }
        foreach (var t in tables)
        {
            t.PoseSnap = new int[t.Pose.Length];
            for (int i = 0; i < t.Pose.Length; i++) t.PoseSnap[i] = t.Pose[i] is { } c ? Index(c, true) : -1;
            foreach (var at in t.Attributes)
            {
                at.Snap = new int[at.Columns.Length];
                for (int k = 0; k < at.Columns.Length; k++) at.Snap[k] = Index(at.Columns[k], at.Modes[k] != FastInterpolationMode.Current);
            }
        }
        snapColumns = list.ToArray(); snapNeedsPrev = prev.ToArray();
    }

    private SnapshotSet NewSnapshot()
    {
        var s = new SnapshotSet
        {
            Prev = new float[snapColumns.Length][], Cur = new float[snapColumns.Length][], Same = new bool[snapColumns.Length],
            Rows = new int[tables.Length], Log = new long[tables.Length],
        };
        for (int j = 0; j < snapColumns.Length; j++)
        {
            int cap = world.Capacity(new FastTable(snapColumns[j].Table));
            s.Cur[j] = new float[cap];
            if (snapNeedsPrev[j]) s.Prev[j] = new float[cap];
            SnapshotBytes += (long)cap * 4 * (snapNeedsPrev[j] ? 2 : 1);
        }
        return s;
    }

    private void Take(SnapshotSet s)
    {
        for (int ti = 0; ti < tables.Length; ti++) { var table = tables[ti].Declaration.Table; s.Rows[ti] = world.Count(table); s.Log[ti] = world.LogWritten(table); }
        for (int j = 0; j < snapColumns.Length; j++)
        {
            var cur = world.Current(snapColumns[j]);
            cur.CopyTo(s.Cur[j]);
            if (s.Prev[j] is not { } p) continue;
            var prev = world.Previous(snapColumns[j]);
            s.Same[j] = System.Runtime.CompilerServices.Unsafe.AreSame(ref MemoryMarshal.GetReference(prev), ref MemoryMarshal.GetReference(cur));
            if (!s.Same[j]) prev.CopyTo(p);
        }
        s.Tick = world.Tick;
        s.Ready = true;
    }

    // In Sync: the pending snapshot when it is of the world as Sync saw it; else (the world changed after Snapshot, or no
    // Snapshot since the last Sync and rows changed) a new one of the world now, so Write stays aligned with the rows.
    private void Swap()
    {
        var p = pending!;
        bool same = p.Ready && p.Tick == world.Tick;
        for (int ti = 0; ti < tables.Length && same; ti++) same = p.Log[ti] == tables[ti].LogRead;
        if (same) { pending = shown; shown = p; pending!.Ready = false; return; }
        p.Ready = false;
        bool stale = shown!.Tick != world.Tick;
        for (int ti = 0; ti < tables.Length && !stale; ti++) stale = shown.Log[ti] != tables[ti].LogRead;
        if (stale) Take(shown);
    }

    private void Emit(int type, int table, int row, int index, int generation, int aux)
    {
        uint n = (uint)events[0];
        int b = EventHeader + (int)(n % (uint)eventCapacity) * EventInts;
        events[b] = type; events[b + 1] = table; events[b + 2] = row; events[b + 3] = index; events[b + 4] = generation; events[b + 5] = aux;
        Volatile.Write(ref events[0], (int)(n + 1));
    }

    // ---- per frame ----

    /// <summary>Writes every row: the pose at alpha between the previous (0) and the current (1) tick, three.js
    /// Matrix4.compose, column-major float. ECS_BRIDGE_SYNC when the world changed rows since the last Sync. No allocation.</summary>
    public void Write(double alpha)
    {
        Live();
        if (!built) throw new FastRenderBridgeException("ECS_BRIDGE_REBUILD_REQUIRED", "Rebuild() or Sync() first");
        if (!(alpha >= 0 && alpha <= 1)) throw new FastRenderBridgeException("ECS_BRIDGE_ALPHA", alpha.ToString(CultureInfo.InvariantCulture));
        var snap = shown;
        if (snap is null && world.InStep) throw new FastRenderBridgeException("ECS_BRIDGE_IN_STEP", "Write() while the world is in Step on another thread (call Snapshot() after world.Step(); Write then reads the snapshot)");
        int chunks = 0;
        for (int ti = 0; ti < tables.Length; ti++)
        {
            var t = tables[ti];
            var table = t.Declaration.Table;
            if (snap is null)
            {
                if (world.LogWritten(table) != t.LogRead) throw new FastRenderBridgeException("ECS_BRIDGE_SYNC", $"kind {t.Declaration.Name}: the world changed rows since Sync()");
                writeRows[ti] = world.Count(table);
            }
            else
            {
                if (snap.Log[ti] != t.LogRead) throw new FastRenderBridgeException("ECS_BRIDGE_SYNC", $"kind {t.Declaration.Name}: the snapshot and Sync() saw different rows (Snapshot() right after Step, Sync() after it)");
                writeRows[ti] = snap.Rows[ti];
            }
            chunks += (writeRows[ti] + WriteChunkRows - 1) / WriteChunkRows;
        }
        if (writeJobs is null || chunks <= 1)
        {
            for (int ti = 0; ti < tables.Length; ti++) WriteRows(ti, 0, writeRows[ti], alpha, snap);
            return;
        }
        // J17b: rows in fixed chunks over WriteThreads threads. Each row is written by the same code from the same values,
        // so the bits do not depend on the thread count.
        if (chunkTable.Length < chunks) { chunkTable = new int[chunks * 2]; chunkStart = new int[chunks * 2]; }
        int n = 0;
        for (int ti = 0; ti < tables.Length; ti++)
            for (int r = 0; r < writeRows[ti]; r += WriteChunkRows) { chunkTable[n] = ti; chunkStart[n] = r; n++; }
        writeAlpha = alpha; writeSnap = snap;
        try { writeJobs.Run(this, n); }
        finally { writeSnap = null; }
    }

    /// <summary>J17b: threads that <see cref="Write"/> uses (the calling thread included), 1..64. Default 1 (Write runs on
    /// the calling thread, as before). More threads split the rows in fixed chunks of 4096; the bits do not change. With
    /// JsGameOptions.Step the step's threads run at the same time: count both against the machine's threads.</summary>
    public int WriteThreads
    {
        get => writeJobs?.Threads ?? 1;
        set
        {
            Live();
            if (value is < 1 or > 64) throw new FastRenderBridgeException("ECS_BRIDGE_WRITE_THREADS", $"{value} (1..64)");
            if (value == WriteThreads) return;
            writeJobs?.Dispose();
            writeJobs = value == 1 ? null : new FastWriteJobs(value);
        }
    }

    internal const int WriteChunkRows = 4096;
    private FastWriteJobs? writeJobs;
    private int[] writeRows = [], chunkTable = [], chunkStart = [];
    private double writeAlpha;
    private SnapshotSet? writeSnap;

    internal void WriteChunk(int chunk)
    {
        int ti = chunkTable[chunk], start = chunkStart[chunk];
        WriteRows(ti, start, Math.Min(start + WriteChunkRows, writeRows[ti]), writeAlpha, writeSnap);
    }

    private void WriteRows(int ti, int start, int end, double a, SnapshotSet? snap)
    {
        var t = tables[ti];
        int rows = writeRows[ti];
        var px0 = Pose(t, 0, true, snap, rows); var py0 = Pose(t, 1, true, snap, rows); var pz0 = Pose(t, 2, true, snap, rows);
        var px1 = Pose(t, 0, false, snap, rows); var py1 = Pose(t, 1, false, snap, rows); var pz1 = Pose(t, 2, false, snap, rows);
        var p = t.Pose;
        bool rot = p[3] is not null, scl = p[7] is not null;
        ReadOnlySpan<float> qx0 = rot ? Pose(t, 3, true, snap, rows) : default, qy0 = rot ? Pose(t, 4, true, snap, rows) : default, qz0 = rot ? Pose(t, 5, true, snap, rows) : default, qw0 = rot ? Pose(t, 6, true, snap, rows) : default;
        ReadOnlySpan<float> qx1 = rot ? Pose(t, 3, false, snap, rows) : default, qy1 = rot ? Pose(t, 4, false, snap, rows) : default, qz1 = rot ? Pose(t, 5, false, snap, rows) : default, qw1 = rot ? Pose(t, 6, false, snap, rows) : default;
        ReadOnlySpan<float> sx0 = scl ? Pose(t, 7, true, snap, rows) : default, sy0 = scl ? Pose(t, 8, true, snap, rows) : default, sz0 = scl ? Pose(t, 9, true, snap, rows) : default;
        ReadOnlySpan<float> sx1 = scl ? Pose(t, 7, false, snap, rows) : default, sy1 = scl ? Pose(t, 8, false, snap, rows) : default, sz1 = scl ? Pose(t, 9, false, snap, rows) : default;
        var m = t.Matrices.AsSpan();
        for (int row = start; row < end; row++)
        {
            double px = px0[row] + (px1[row] - (double)px0[row]) * a, py = py0[row] + (py1[row] - (double)py0[row]) * a, pz = pz0[row] + (pz1[row] - (double)pz0[row]) * a;
            double x = 0, y = 0, z = 0, w = 1, sx = 1, sy = 1, sz = 1;
            if (rot)
            {
                double ax = qx0[row], ay = qy0[row], az = qz0[row], aw = qw0[row], bx = qx1[row], by = qy1[row], bz = qz1[row], bw = qw1[row];
                double sign = ax * bx + ay * by + az * bz + aw * bw < 0 ? -1 : 1;
                x = ax + (sign * bx - ax) * a; y = ay + (sign * by - ay) * a; z = az + (sign * bz - az) * a; w = aw + (sign * bw - aw) * a;
                double n = Math.Sqrt(x * x + y * y + z * z + w * w);
                if (n > 0) { x /= n; y /= n; z /= n; w /= n; } else { x = y = z = 0; w = 1; }
            }
            if (scl) { sx = sx0[row] + (sx1[row] - (double)sx0[row]) * a; sy = sy0[row] + (sy1[row] - (double)sy0[row]) * a; sz = sz0[row] + (sz1[row] - (double)sz0[row]) * a; }
            double x2 = x + x, y2 = y + y, z2 = z + z, xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
            var te = m.Slice(row * 16, 16);
            te[0] = (float)((1 - (yy + zz)) * sx); te[1] = (float)((xy + wz) * sx); te[2] = (float)((xz - wy) * sx); te[3] = 0;
            te[4] = (float)((xy - wz) * sy); te[5] = (float)((1 - (xx + zz)) * sy); te[6] = (float)((yz + wx) * sy); te[7] = 0;
            te[8] = (float)((xz + wy) * sz); te[9] = (float)((yz - wx) * sz); te[10] = (float)((1 - (xx + yy)) * sz); te[11] = 0;
            te[12] = (float)px; te[13] = (float)py; te[14] = (float)pz; te[15] = 1;
        }
        foreach (var at in t.Attributes) WriteAttribute(at, start, end, rows, a, snap);
    }

    // A pose column: the world's Previous / Current, or the snapshot's copy of them (the same values).
    private ReadOnlySpan<float> Pose(Table t, int slot, bool previous, SnapshotSet? snap, int rows) =>
        Values(t.Pose[slot]!.Value, t.PoseSnap[slot], previous, snap, rows);

    private ReadOnlySpan<float> Values(FastColumn<float> column, int j, bool previous, SnapshotSet? snap, int rows)
    {
        if (snap is null) return previous ? world.Previous(column) : world.Current(column);
        return (previous && !snap.Same[j] ? snap.Prev[j] : snap.Cur[j]).AsSpan(0, rows);
    }

    /// <summary>One attribute: each component interpolated as declared (double, rounded to float once, like the matrices).</summary>
    private void WriteAttribute(AttributeState at, int start, int end, int rows, double a, SnapshotSet? snap)
    {
        int size = at.Columns.Length;
        var o = at.Data.AsSpan();
        for (int k = 0; k < size; k++)
        {
            var v1 = Values(at.Columns[k], at.Snap[k], false, snap, rows);
            var mode = at.Modes[k];
            if (mode == FastInterpolationMode.Current) { for (int row = start; row < end; row++) o[row * size + k] = v1[row]; continue; }
            var v0 = Values(at.Columns[k], at.Snap[k], true, snap, rows);
            if (mode == FastInterpolationMode.Linear) { for (int row = start; row < end; row++) o[row * size + k] = (float)(v0[row] + (v1[row] - (double)v0[row]) * a); continue; }
            double period = at.Periods[k];
            for (int row = start; row < end; row++)
            {
                double p0 = v0[row], d = v1[row] - p0;
                d -= period * Math.Floor(d / period + 0.5);          // the shorter way round
                double v = p0 + d * a;
                v -= period * Math.Floor(v / period);                 // back into [0, period)
                float f = (float)v;
                o[row * size + k] = f < (float)period ? f : 0f;       // rounding up to the period itself is 0
            }
        }
    }

    // ---- page -> C# (as EcsRenderBridge) ----

    /// <summary>Requests the page wrote since the last call, in order, stamped with the tick they enter (record them as input).
    /// Float values come as their bits; a request with a non-finite or out-of-range float is left out (see the other overload).</summary>
    public void TakeRequests(long tick, List<(long Tick, string Name, int[] Args)> into)
    {
        Live(); ArgumentNullException.ThrowIfNull(into);
        Take(tick, into, null);
    }

    /// <summary>J16b: requests the page wrote since the last call, in order, stamped with the tick they enter. No allocation
    /// once <paramref name="into"/> has room. A request whose float is not finite or outside its declared range is left
    /// out and counted (<see cref="RejectedRequests"/>); after taking every other request this throws
    /// ECS_BRIDGE_REQUEST_NOT_FINITE or ECS_BRIDGE_REQUEST_RANGE naming the first one (the page's ecs.request stops
    /// them first; this catches writers that bypass it).</summary>
    public void TakeRequests(long tick, List<FastRequestValue> into)
    {
        Live(); ArgumentNullException.ThrowIfNull(into);
        Take(tick, null, into);
    }

    private void Take(long tick, List<(long Tick, string Name, int[] Args)>? legacy, List<FastRequestValue>? typed)
    {
        int cap = requests[1];
        int written = Volatile.Read(ref requests[0]);
        if ((uint)(written - requestRead) > (uint)cap) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_OVERRUN", $"{written - requestRead} requests since the last tick (capacity {cap})");
        string? rejectCode = null, rejectDetail = null;
        for (; requestRead != written; requestRead++)
        {
            int b = RequestHeader + (int)((uint)requestRead % (uint)cap) * RequestInts;
            int name = requests[b], argc = requests[b + 1];
            if ((uint)name >= (uint)requestNames.Length || argc != requestArgCounts[name]) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_FORM", $"request {name} with {argc} integers");
            if (requestHasFloats[name] && Reject(name, b) is { } bad)
            {
                RejectedRequests++;
                if (rejectCode is null) { rejectCode = bad.Code; rejectDetail = bad.Detail; }
                continue;
            }
            if (legacy is not null) { legacy.Add((tick, requestNames[name], requests.AsSpan(b + 2, argc).ToArray())); continue; }
            var bits = new FastRequestBits();
            for (int i = 0; i < argc; i++) bits[i] = requests[b + 2 + i];
            typed!.Add(new FastRequestValue(tick, name, requestNames[name], requestTypes[name], bits));
        }
        requests[3] = requestRead;
        if (rejectCode is not null) throw new FastRenderBridgeException(rejectCode, rejectDetail! + " (left out; the other requests were taken)");
    }

    private (string Code, string Detail)? Reject(int name, int b)
    {
        string types = requestTypes[name];
        for (int i = 0; i < types.Length; i++)
        {
            if (types[i] != 'f') continue;
            float v = BitConverter.Int32BitsToSingle(requests[b + 2 + i]);
            if (!float.IsFinite(v)) return ("ECS_BRIDGE_REQUEST_NOT_FINITE", $"request {requestNames[name]} value {i} is {v.ToString(CultureInfo.InvariantCulture)}");
            if (v < requestMin[name] || v > requestMax[name])
                return ("ECS_BRIDGE_REQUEST_RANGE", $"request {requestNames[name]} value {i} is {v.ToString("R", CultureInfo.InvariantCulture)} (declared [{requestMin[name].ToString("R", CultureInfo.InvariantCulture)}, {requestMax[name].ToString("R", CultureInfo.InvariantCulture)}])");
        }
        return null;
    }

    private FastRenderBridge Live() => disposed ? throw new ObjectDisposedException(nameof(FastRenderBridge)) : this;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var t in tables) { t.Matrices = null!; t.Entities = null!; foreach (var a in t.Attributes) a.Data = null!; }
        events = counts = requests = null!;
        shown = pending = null;
        writeJobs?.Dispose(); writeJobs = null;
        LedgerBytes = 0; SnapshotBytes = 0;
    }
}

/// <summary>J17b: the helper threads of <see cref="FastRenderBridge.Write"/> (FastRenderBridge.WriteThreads - 1 of them
/// plus the calling thread take chunk numbers from one counter), as FastJobs: kernel events, no allocation per run.</summary>
internal sealed class FastWriteJobs : IDisposable
{
    private readonly Thread[] workers;
    private readonly AutoResetEvent[] go;
    private readonly AutoResetEvent done = new(false);
    private FastRenderBridge? bridge;
    private int chunkCount, nextChunk, pending;
    private volatile bool stopping;
    private Exception? crash;

    public FastWriteJobs(int threads)
    {
        Threads = threads;
        workers = new Thread[threads - 1];
        go = new AutoResetEvent[threads - 1];
        for (int i = 0; i < workers.Length; i++)
        {
            go[i] = new AutoResetEvent(false);
            int index = i;
            workers[i] = new Thread(() => Loop(index)) { IsBackground = true, Name = "fast-bridge-write-" + (index + 1) };
            workers[i].Start();
        }
    }

    public int Threads { get; }

    public void Run(FastRenderBridge b, int chunks)
    {
        bridge = b; chunkCount = chunks; nextChunk = 0;
        pending = workers.Length;
        for (int i = 0; i < go.Length; i++) go[i].Set();
        try { Work(); }
        finally { done.WaitOne(); bridge = null; }
        var e = Interlocked.Exchange(ref crash, null);
        if (e is not null) throw new InvalidOperationException("fast bridge write worker failed", e);
    }

    private void Work()
    {
        var b = bridge!;
        int n = chunkCount;
        for (int i = Interlocked.Increment(ref nextChunk) - 1; i < n; i = Interlocked.Increment(ref nextChunk) - 1) b.WriteChunk(i);
    }

    private void Loop(int index)
    {
        var signal = go[index];
        while (true)
        {
            signal.WaitOne();
            if (stopping) return;
            try { Work(); }
            catch (Exception e) { Interlocked.CompareExchange(ref crash, e, null); }
            finally { if (Interlocked.Decrement(ref pending) == 0) done.Set(); }
        }
    }

    public void Dispose()
    {
        stopping = true;
        foreach (var g in go) g.Set();
        foreach (var t in workers) t.Join();
        foreach (var g in go) g.Dispose();
        done.Dispose();
    }
}
