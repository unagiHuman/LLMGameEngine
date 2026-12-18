using System.Globalization;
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
    }

    private sealed class Table
    {
        public required FastRenderKind Declaration;
        public required FastColumn<float>?[] Pose;
        public required float[] Matrices;   // shared: row * 16
        public required int[] Entities;     // shared: row * 2 = slot, generation
        public required AttributeState[] Attributes;
        public long LogRead;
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

    /// <summary>Pinned bytes this bridge owns; 0 after Dispose.</summary>
    public long LedgerBytes { get; private set; }
    public int KindCount => tables.Length;
    public long EventsWritten => (uint)events[0];
    /// <summary>Requests <see cref="TakeRequests(long, List{FastRequestValue})"/> left out because a float was not finite
    /// or outside the declared range (since the bridge was made).</summary>
    public long RejectedRequests { get; private set; }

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
        foreach (var t in tables)
        {
            var table = t.Declaration.Table;
            if (world.LogWritten(table) != t.LogRead) throw new FastRenderBridgeException("ECS_BRIDGE_SYNC", $"kind {t.Declaration.Name}: the world changed rows since Sync()");
            var p = t.Pose;
            var px0 = world.Previous(p[0]!.Value); var py0 = world.Previous(p[1]!.Value); var pz0 = world.Previous(p[2]!.Value);
            var px1 = world.Current(p[0]!.Value); var py1 = world.Current(p[1]!.Value); var pz1 = world.Current(p[2]!.Value);
            bool rot = p[3] is not null, scl = p[7] is not null;
            ReadOnlySpan<float> qx0 = rot ? world.Previous(p[3]!.Value) : default, qy0 = rot ? world.Previous(p[4]!.Value) : default, qz0 = rot ? world.Previous(p[5]!.Value) : default, qw0 = rot ? world.Previous(p[6]!.Value) : default;
            ReadOnlySpan<float> qx1 = rot ? world.Current(p[3]!.Value) : default, qy1 = rot ? world.Current(p[4]!.Value) : default, qz1 = rot ? world.Current(p[5]!.Value) : default, qw1 = rot ? world.Current(p[6]!.Value) : default;
            ReadOnlySpan<float> sx0 = scl ? world.Previous(p[7]!.Value) : default, sy0 = scl ? world.Previous(p[8]!.Value) : default, sz0 = scl ? world.Previous(p[9]!.Value) : default;
            ReadOnlySpan<float> sx1 = scl ? world.Current(p[7]!.Value) : default, sy1 = scl ? world.Current(p[8]!.Value) : default, sz1 = scl ? world.Current(p[9]!.Value) : default;
            var m = t.Matrices.AsSpan();
            double a = alpha;
            for (int row = 0; row < px1.Length; row++)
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
            foreach (var at in t.Attributes) WriteAttribute(at, px1.Length, a);
        }
    }

    /// <summary>One attribute: each component interpolated as declared (double, rounded to float once, like the matrices).</summary>
    private void WriteAttribute(AttributeState at, int rows, double a)
    {
        int size = at.Columns.Length;
        var o = at.Data.AsSpan();
        for (int k = 0; k < size; k++)
        {
            var v1 = world.Current(at.Columns[k]);
            var mode = at.Modes[k];
            if (mode == FastInterpolationMode.Current) { for (int row = 0; row < rows; row++) o[row * size + k] = v1[row]; continue; }
            var v0 = world.Previous(at.Columns[k]);
            if (mode == FastInterpolationMode.Linear) { for (int row = 0; row < rows; row++) o[row * size + k] = (float)(v0[row] + (v1[row] - (double)v0[row]) * a); continue; }
            double period = at.Periods[k];
            for (int row = 0; row < rows; row++)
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
        LedgerBytes = 0;
    }
}
