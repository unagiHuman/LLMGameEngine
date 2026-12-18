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

/// <summary>A kind of look: every row of one table. The page decides what it looks like (ecs.js define).</summary>
public sealed record FastRenderKind(int Kind, string Name, FastTable Table, FastRenderPose Pose);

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

    private sealed class Table
    {
        public required FastRenderKind Declaration;
        public required FastColumn<float>?[] Pose;
        public required float[] Matrices;   // shared: row * 16
        public required int[] Entities;     // shared: row * 2 = slot, generation
        public long LogRead;
    }

    private readonly FastWorld world;
    private readonly Table[] tables;
    private readonly string[] requestNames;
    private readonly int[] requestArgCounts;
    private int[] events, counts, requests;
    private readonly int eventCapacity;
    private int requestRead;
    private bool built, disposed;

    /// <summary>Pinned bytes this bridge owns; 0 after Dispose.</summary>
    public long LedgerBytes { get; private set; }
    public int KindCount => tables.Length;
    public long EventsWritten => (uint)events[0];

    public FastRenderBridge(FastWorld world, IEnumerable<FastRenderKind> kinds, IEnumerable<(string Name, int Args)>? requests = null,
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
        tables = list.Select(k =>
        {
            int cap = world.Capacity(k.Table);
            return new Table { Declaration = k, Pose = k.Pose.Slots(), Matrices = Pinned<float>(cap * 16), Entities = Pinned<int>(cap * 2) };
        }).ToArray();
        var req = (requests ?? []).ToArray();
        if (req.Length > 64) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_COUNT", $"{req.Length} request names (at most 64)");
        foreach (var r in req)
        {
            if (!NameOk(r.Name)) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_NAME", $"'{r.Name}'");
            if (r.Args is < 0 or > RequestArgs) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_ARGS", $"{r.Name}: {r.Args} integers (0..{RequestArgs})");
        }
        foreach (var g in req.GroupBy(r => r.Name)) if (g.Count() > 1) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_DUPLICATE", g.Key);
        requestNames = req.Select(r => r.Name).ToArray(); requestArgCounts = req.Select(r => r.Args).ToArray();
        if (eventCapacity < 16 || requestCapacity < 1) throw new FastRenderBridgeException("ECS_BRIDGE_RING", "event capacity >= 16, request capacity >= 1");
        this.eventCapacity = eventCapacity;
        events = Pinned<int>(EventHeader + eventCapacity * EventInts); events[1] = eventCapacity;
        counts = Pinned<int>(tables.Length);
        this.requests = Pinned<int>(RequestHeader + requestCapacity * RequestInts); this.requests[1] = requestCapacity; this.requests[2] = RequestArgs;
    }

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
    public string Describe()
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("{\"kinds\":[");
        for (int i = 0; i < tables.Length; i++)
        {
            var k = tables[i].Declaration;
            sb.Append(i == 0 ? "" : ",").Append(c, $"{{\"kind\":{k.Kind},\"name\":\"{k.Name}\",\"capacity\":{world.Capacity(k.Table)}}}");
        }
        sb.Append("],\"requests\":[");
        for (int i = 0; i < requestNames.Length; i++) sb.Append(i == 0 ? "" : ",").Append(c, $"{{\"name\":\"{requestNames[i]}\",\"args\":{requestArgCounts[i]}}}");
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
        }
    }

    // ---- page -> C# (as EcsRenderBridge) ----

    /// <summary>Requests the page wrote since the last call, in order, stamped with the tick they enter (record them as input).</summary>
    public void TakeRequests(long tick, List<(long Tick, string Name, int[] Args)> into)
    {
        Live(); ArgumentNullException.ThrowIfNull(into);
        int cap = requests[1];
        int written = Volatile.Read(ref requests[0]);
        if ((uint)(written - requestRead) > (uint)cap) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_OVERRUN", $"{written - requestRead} requests since the last tick (capacity {cap})");
        for (; requestRead != written; requestRead++)
        {
            int b = RequestHeader + (int)((uint)requestRead % (uint)cap) * RequestInts;
            int name = requests[b], argc = requests[b + 1];
            if ((uint)name >= (uint)requestNames.Length || argc != requestArgCounts[name]) throw new FastRenderBridgeException("ECS_BRIDGE_REQUEST_FORM", $"request {name} with {argc} integers");
            into.Add((tick, requestNames[name], requests.AsSpan(b + 2, argc).ToArray()));
        }
        requests[3] = requestRead;
    }

    private FastRenderBridge Live() => disposed ? throw new ObjectDisposedException(nameof(FastRenderBridge)) : this;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var t in tables) { t.Matrices = null!; t.Entities = null!; }
        events = counts = requests = null!;
        LedgerBytes = 0;
    }
}
