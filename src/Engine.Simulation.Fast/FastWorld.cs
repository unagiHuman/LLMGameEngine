using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Engine.Simulation.Fast;

/// <summary>What the last <see cref="FastWorld.Step"/> did. Times are Stopwatch ticks (<see cref="Stopwatch.Frequency"/>).
/// Not saved and not part of the result.</summary>
public readonly record struct FastStepStatistics(
    long Tick, int Threads, int Chunks, long Clamped, long CreatesDropped, long DestroysIgnored,
    long PrepareTicks, long RunTicks, long FinishTicks, long CommitTicks, long TotalTicks);

/// <summary>One structural change of a table, in the order the world made it. Create: the entity got row
/// <see cref="Row"/> (the last row). Destroy: the entity at <see cref="Row"/> left. Move: the entity in row
/// <see cref="Aux"/> (the last row) moved to <see cref="Row"/>.</summary>
public readonly record struct FastLogEntry(int Type, int Row, int Slot, uint Generation, int Aux)
{
    public const int Create = 1, Destroy = 2, Move = 3;
}

/// <summary>
/// The ECS fast path (spec/ecs-fast-path-v1.md): tables of entities with float32 / int32 columns (one contiguous array
/// per column, two buffers), systems that run in fixed chunks on 1..N threads, structural changes as id lists,
/// its own Save. Deterministic across machines (x64 / ARM64), runtimes (CoreCLR / NativeAOT), thread counts and
/// Save→Load: float32 with the SoftStep rules, fixed chunk sizes and fixed orders.
/// A tick is all or nothing: a non-finite value or an exception in a system discards it and keeps the old state.
/// </summary>
public sealed partial class FastWorld : IDisposable
{
    /// <summary>The determinism contract. It changes when a change gives other bits for the same input and Save.</summary>
    public const string ContractId = "engine.simulation.fast/v1 float32 2026-12-18";

    internal sealed class ColumnState(ColumnDecl decl, int capacity)
    {
        public readonly ColumnDecl Decl = decl;
        public readonly int[] A = new int[capacity], B = new int[capacity];
        public bool CurIsA = true;
        public int Writer = -1;          // the system that writes it, or -1
        public long PreviousTick = -1;   // Previous() is the other buffer while this equals the world's tick
        public int[] Cur => CurIsA ? A : B;
        public int[] Next => CurIsA ? B : A;
    }

    internal sealed class TableState
    {
        public required TableDecl Decl;
        public required ColumnState[] Columns;
        public required int[] SlotRow, RowSlot, Free;
        public required uint[] Generation;
        public required int[] Log;     // logCapacity * 5 ints: type, row, slot, generation, aux
        public int Count, SlotHigh, FreeTop;
        public long LogWritten;
        public int[] DefaultBits = [];
    }

    internal sealed class SystemState
    {
        public required SystemDecl Decl;
        public required int Index;
        public required byte[][] Access;   // per table, per column: 0 none, 1 read current, 2 read the working buffer, 3 write
        public required int[] WriteColumns;
        public required int[] WriteFloatColumns;
        public FastCommands[] Commands = [];
        public long[] Clamped = [];
        public int Chunks;
    }

    internal const byte AccessNone = 0, AccessRead = 1, AccessReadNext = 2, AccessWrite = 3;

    internal readonly TableState[] tables;
    internal readonly SystemState[] systems;
    private readonly FastJobs jobs;
    private readonly bool ownsJobs;   // J18: false for a world on a shared FastJobPool
    private readonly int logCapacity;
    private readonly byte[] fingerprint;
    private bool inStep, disposed;

    // The first failure of the running tick (lowest chunk of the failing system).
    private readonly object failLock = new();
    private int failSystem = -1, failChunk = int.MaxValue, failRow = -1, failColumn = -1;
    private Exception? failException;

    public long Tick { get; private set; }
    public int Threads => jobs.Threads;
    public int LogCapacity => logCapacity;
    public FastStepStatistics LastStatistics { get; private set; }
    /// <summary>J17b: true while <see cref="Step"/> runs (on any thread). A host that runs Step on another thread than the
    /// one that draws (JsGameOptions.Step) reads the world only when this is false; FastRenderBridge.Write checks it.</summary>
    public bool InStep => Volatile.Read(ref inStep);
    /// <summary>J17b: managed bytes the world's worker threads allocated while running chunks, since the world was made
    /// (the thread that calls Step is not counted: its caller measures it). For --stats; 0 in the steady state.</summary>
    public long WorkerAllocatedBytes => jobs.AllocatedBytes;

    internal FastWorld(FastWorldBuilder b, FastJobs jobs, bool ownsJobs, int logCapacity)
    {
        this.ownsJobs = ownsJobs;
        this.logCapacity = logCapacity;
        tables = new TableState[b.Tables.Count];
        for (int t = 0; t < tables.Length; t++)
        {
            var d = b.Tables[t];
            var cols = new ColumnState[d.Columns.Count];
            for (int c = 0; c < cols.Length; c++) cols[c] = new ColumnState(d.Columns[c], d.Capacity);
            tables[t] = new TableState
            {
                Decl = d, Columns = cols, SlotRow = new int[d.Capacity], RowSlot = new int[d.Capacity], Free = new int[d.Capacity],
                Generation = new uint[d.Capacity], Log = new int[logCapacity * 5],
                DefaultBits = d.Columns.Select(c => c.InitialBits).ToArray(),
            };
        }
        systems = new SystemState[b.Systems.Count];
        for (int k = 0; k < systems.Length; k++)
        {
            var d = b.Systems[k];
            foreach (var w in d.Writes) tables[w.Table].Columns[w.Index].Writer = k;
            systems[k] = new SystemState
            {
                Decl = d, Index = k, Access = tables.Select(t => new byte[t.Columns.Length]).ToArray(),
                WriteColumns = d.Writes.Select(w => w.Index).ToArray(),
                WriteFloatColumns = d.Writes.Where(w => tables[w.Table].Columns[w.Index].Decl.Kind == FastValueKind.Float32).Select(w => w.Index).ToArray(),
            };
        }
        // Access after every writer is known: a column an earlier system writes is read from the working buffer.
        for (int k = 0; k < systems.Length; k++)
        {
            var s = systems[k];
            foreach (var r in s.Decl.Reads)
            {
                int writer = tables[r.Table].Columns[r.Index].Writer;
                s.Access[r.Table][r.Index] = writer >= 0 && writer < k ? AccessReadNext : AccessRead;
            }
            foreach (var w in s.Decl.Writes) s.Access[w.Table][w.Index] = AccessWrite;
        }
        fingerprint = Fingerprint(b);
        this.jobs = jobs;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The tick

    /// <summary>Runs every system once in declaration order and commits the tick (all or nothing). Structural changes
    /// the systems asked for are applied at the end: destroys, then creates, each in system order, then chunk order,
    /// then the order the chunk asked. A non-finite value in a written column (ECS_FAST_INTERNAL_NONFINITE) or an
    /// exception in a system (ECS_FAST_SYSTEM_FAILED, or the code of an ECS_FAST_* error the system caused) discards
    /// the tick: Tick, columns and entities stay as they were. No allocation in the steady state.</summary>
    public void Step()
    {
        Enter();
        long t0 = Stopwatch.GetTimestamp(), prep = 0, run = 0, fin = 0;
        failSystem = -1; failChunk = int.MaxValue; failRow = -1; failColumn = -1; failException = null;
        int chunksTotal = 0;
        try
        {
            for (int k = 0; k < systems.Length && failSystem < 0; k++)
            {
                var s = systems[k];
                int count = tables[s.Decl.Table].Count;
                int chunks = (int)(((long)count + s.Decl.ChunkRows - 1) / s.Decl.ChunkRows);
                EnsureChunks(s, chunks);
                s.Chunks = chunks; chunksTotal += chunks;
                var ctx = new FastSystemContext(this, s, chunks);
                long a = Stopwatch.GetTimestamp();
                try { s.Decl.Impl.Prepare(in ctx); }
                catch (Exception e) { Fail(k, -1, -1, -1, e); break; }
                long b = Stopwatch.GetTimestamp();
                jobs.Run(this, k, chunks);
                long c = Stopwatch.GetTimestamp();
                prep += b - a; run += c - b;
                if (failSystem >= 0) break;
                try { s.Decl.Impl.Finish(in ctx); }
                catch (Exception e) { Fail(k, -1, -1, -1, e); break; }
                fin += Stopwatch.GetTimestamp() - c;
            }
            if (failSystem >= 0) { Discard(); throw Failure(); }
            long c0 = Stopwatch.GetTimestamp();
            var (clamped, dropped, ignored) = Commit();
            long c1 = Stopwatch.GetTimestamp();
            LastStatistics = new FastStepStatistics(Tick, jobs.Threads, chunksTotal, clamped, dropped, ignored, prep, run, fin, c1 - c0, c1 - t0);
        }
        finally { inStep = false; }
    }

    private static void EnsureChunks(SystemState s, int chunks)
    {
        if (s.Commands.Length >= chunks) return;
        int n = s.Commands.Length;
        int size = n == 0 ? 16 : n;
        while (size < chunks) size *= 2;
        var c = new FastCommands[size];
        Array.Copy(s.Commands, c, n);
        for (int i = n; i < size; i++) c[i] = new FastCommands();
        s.Commands = c;
        var cl = new long[size];
        s.Clamped = cl;
    }

    /// <summary>One chunk of system k (called on any thread). Copies the written columns' rows into the working
    /// buffer, runs the system, then checks its rows: non-finite stops the tick, out-of-range values are clamped.</summary>
    internal void RunChunk(int k, int chunk)
    {
        var s = systems[k];
        var t = tables[s.Decl.Table];
        int start = chunk * s.Decl.ChunkRows, count = t.Count - start;
        if (count > s.Decl.ChunkRows) count = s.Decl.ChunkRows;
        foreach (int w in s.WriteColumns) { var col = t.Columns[w]; Array.Copy(col.Cur, start, col.Next, start, count); }
        var cmd = s.Commands[chunk];
        cmd.Clear();
        try { s.Decl.Impl.Run(new FastChunk(this, s, cmd, chunk, start, count)); }
        catch (Exception e) { Fail(k, chunk, -1, -1, e); return; }
        long clamped = cmd.Clamped;
        if (cmd.NonFiniteColumn >= 0) { Fail(k, chunk, -1, cmd.NonFiniteColumn, null); return; }
        foreach (int w in s.WriteFloatColumns)
        {
            var col = t.Columns[w];
            var bits = col.Next.AsSpan(start, count);
            for (int i = 0; i < bits.Length; i++)
                if ((bits[i] & 0x7F800000) == 0x7F800000) { Fail(k, chunk, start + i, w, null); return; }
            if (!col.Decl.HasRange) continue;
            var v = MemoryMarshal.Cast<int, float>(bits);
            float lo = col.Decl.Min, hi = col.Decl.Max;
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] < lo) { v[i] = lo; clamped++; }
                else if (v[i] > hi) { v[i] = hi; clamped++; }
            }
        }
        s.Clamped[chunk] = clamped;
    }

    private void Fail(int system, int chunk, int row, int column, Exception? e)
    {
        lock (failLock)
        {
            if (failSystem >= 0 && (failSystem < system || (failSystem == system && failChunk <= chunk))) return;
            failSystem = system; failChunk = chunk; failRow = row; failColumn = column; failException = e;
        }
    }

    private FastWorldException Failure()
    {
        var s = systems[failSystem];
        string where = $"tick {Tick + 1}, system '{s.Decl.Name}'" + (failChunk >= 0 && failChunk != int.MaxValue ? $", chunk {failChunk}" : "");
        if (failException is FastWorldException f) return new FastWorldException(f.Code, where + ": " + f.Message + " (the tick was discarded; the world keeps tick " + Tick + ")", f);
        if (failException is not null) return new FastWorldException("ECS_FAST_SYSTEM_FAILED", where + ": " + failException.GetType().Name + ": " + failException.Message + " (the tick was discarded; the world keeps tick " + Tick + ")", failException);
        var t = tables[s.Decl.Table];
        string col = failColumn >= 0 ? t.Decl.Name + "." + t.Columns[failColumn].Decl.Name : "?";
        string row = failRow >= 0 ? $" row {failRow} (entity slot {t.RowSlot[failRow]})" : " a created entity";
        return new FastWorldException("ECS_FAST_INTERNAL_NONFINITE", where + ": " + col + row + " is not finite (the tick was discarded; the world keeps tick " + Tick + ")");
    }

    /// <summary>The working buffers hold a half-made tick: the state stays. Previous() falls back to the current state
    /// (the buffer it used is overwritten), so the next frame draws without interpolation once.</summary>
    private void Discard()
    {
        foreach (var t in tables) foreach (var c in t.Columns) if (c.Writer >= 0) c.PreviousTick = -1;
    }

    private (long Clamped, long Dropped, long Ignored) Commit()
    {
        long newTick = Tick + 1, clamped = 0, dropped = 0, ignored = 0;
        foreach (var t in tables)
            foreach (var c in t.Columns)
                if (c.Writer >= 0) { c.CurIsA = !c.CurIsA; c.PreviousTick = newTick; }
        Tick = newTick;
        foreach (var s in systems)
            for (int i = 0; i < s.Chunks; i++)
            {
                clamped += s.Clamped[i];
                var cmd = s.Commands[i];
                for (int d = 0; d < cmd.DestroyCount; d++)
                {
                    var e = cmd.Destroys[d];
                    if (IsLive(e)) DestroyNow(e); else ignored++;
                }
            }
        foreach (var s in systems)
            for (int i = 0; i < s.Chunks; i++)
            {
                var cmd = s.Commands[i];
                for (int n = 0; n < cmd.CreateCount; n++)
                {
                    var t = tables[cmd.CreateTable[n]];
                    if (t.Count == t.Decl.Capacity) { dropped++; continue; }
                    CreateNow(t, cmd.Values.AsSpan(cmd.CreateOffset[n], t.Columns.Length));
                }
            }
        return (clamped, dropped, ignored);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Rows and entities

    private FastEntity CreateNow(TableState t, ReadOnlySpan<int> bits)
    {
        int slot = t.FreeTop > 0 ? t.Free[--t.FreeTop] : t.SlotHigh++;
        if (t.Generation[slot] == 0) t.Generation[slot] = 1;
        int row = t.Count++;
        t.RowSlot[row] = slot; t.SlotRow[slot] = row + 1; // SlotRow stores row + 1 (0: not live)
        for (int c = 0; c < t.Columns.Length; c++) { t.Columns[c].A[row] = bits[c]; t.Columns[c].B[row] = bits[c]; }
        AddLog(t, FastLogEntry.Create, row, slot, t.Generation[slot], -1);
        return new FastEntity(Array.IndexOf(tables, t), slot, t.Generation[slot]);
    }

    private void DestroyNow(FastEntity e)
    {
        var t = tables[e.Table];
        int row = t.SlotRow[e.Slot] - 1, last = t.Count - 1;
        AddLog(t, FastLogEntry.Destroy, row, e.Slot, e.Generation, -1);
        if (row != last)
        {
            int moved = t.RowSlot[last];
            foreach (var c in t.Columns) { c.A[row] = c.A[last]; c.B[row] = c.B[last]; }
            t.RowSlot[row] = moved; t.SlotRow[moved] = row + 1;
            AddLog(t, FastLogEntry.Move, row, moved, t.Generation[moved], last);
        }
        t.Count = last;
        t.SlotRow[e.Slot] = 0;
        uint g = t.Generation[e.Slot] + 1;
        t.Generation[e.Slot] = g == 0 ? 1 : g;
        t.Free[t.FreeTop++] = e.Slot;
    }

    private static void AddLog(TableState t, int type, int row, int slot, uint generation, int aux)
    {
        int cap = t.Log.Length / 5;
        int b = (int)(t.LogWritten % cap) * 5;
        t.Log[b] = type; t.Log[b + 1] = row; t.Log[b + 2] = slot; t.Log[b + 3] = (int)generation; t.Log[b + 4] = aux;
        t.LogWritten++;
    }

    /// <summary>A new entity with every column at its initial value (between ticks). ECS_FAST_TABLE_FULL at capacity.</summary>
    public FastEntity Create(FastTable table)
    {
        Enter();
        try
        {
            var t = Table(table.Index);
            if (t.Count == t.Decl.Capacity) throw new FastWorldException("ECS_FAST_TABLE_FULL", $"table '{t.Decl.Name}' holds {t.Count} (capacity {t.Decl.Capacity})");
            return CreateNow(t, t.DefaultBits);
        }
        finally { inStep = false; }
    }

    /// <summary>Removes a live entity (between ticks). The last row moves into its row. ECS_FAST_ENTITY if not live.</summary>
    public void Destroy(FastEntity entity)
    {
        Enter();
        try { Live(entity); DestroyNow(entity); }
        finally { inStep = false; }
    }

    public bool IsLive(FastEntity e) =>
        (uint)e.Table < (uint)tables.Length && (uint)e.Slot < (uint)tables[e.Table].Decl.Capacity && e.Generation != 0
        && tables[e.Table].SlotRow[e.Slot] != 0 && tables[e.Table].Generation[e.Slot] == e.Generation;

    /// <summary>The row of a live entity, or -1.</summary>
    public int RowOf(FastEntity e) => IsLive(e) ? tables[e.Table].SlotRow[e.Slot] - 1 : -1;

    public FastEntity EntityAt(FastTable table, int row)
    {
        var t = Table(table.Index);
        if ((uint)row >= (uint)t.Count) throw new FastWorldException("ECS_FAST_ROW", $"table '{t.Decl.Name}' row {row} (count {t.Count})");
        int slot = t.RowSlot[row];
        return new FastEntity(table.Index, slot, t.Generation[slot]);
    }

    public int Count(FastTable table) => Table(table.Index).Count;

    /// <summary>S5: the range of a float column (HasRange false: any finite value), to check a value before a later Set.</summary>
    public (bool HasRange, float Min, float Max) ColumnRange(FastColumn<float> column)
    {
        var c = Column(column.Table, column.Index, FastValueKind.Float32);
        return (c.Decl.HasRange, c.Decl.Min, c.Decl.Max);
    }

    /// <summary>S5: the name of the system that writes a column, or null when no system writes it.</summary>
    public string? WriterOf(FastColumnRef column)
    {
        if ((uint)column.Table >= (uint)tables.Length || (uint)column.Index >= (uint)tables[column.Table].Columns.Length)
            throw new FastWorldException("ECS_FAST_COLUMN_UNKNOWN", $"column {column.Table}/{column.Index}");
        int w = tables[column.Table].Columns[column.Index].Writer;
        return w < 0 ? null : systems[w].Decl.Name;
    }
    public int Capacity(FastTable table) => Table(table.Index).Decl.Capacity;

    /// <summary>Replaces a value between ticks (a teleport: Previous() gets the same value, no interpolation).
    /// Non-finite: ECS_FAST_INPUT_NOT_FINITE; outside the column's range: ECS_FAST_INPUT_RANGE.</summary>
    public void Set(FastEntity entity, FastColumn<float> column, float value)
    {
        Enter();
        try
        {
            var c = Column(column.Table, column.Index, FastValueKind.Float32);
            Live(entity);
            if (entity.Table != column.Table) throw new FastWorldException("ECS_FAST_COLUMN_TABLE", $"entity of table '{tables[entity.Table].Decl.Name}', column of '{tables[column.Table].Decl.Name}'");
            if (!SoftMath.IsFinite(value)) throw new FastWorldException("ECS_FAST_INPUT_NOT_FINITE", $"{tables[column.Table].Decl.Name}.{c.Decl.Name} = {value}");
            if (c.Decl.HasRange && !(value >= c.Decl.Min && value <= c.Decl.Max))
                throw new FastWorldException("ECS_FAST_INPUT_RANGE", $"{tables[column.Table].Decl.Name}.{c.Decl.Name} = {value} outside [{c.Decl.Min}, {c.Decl.Max}]");
            int row = tables[entity.Table].SlotRow[entity.Slot] - 1, bits = BitConverter.SingleToInt32Bits(value);
            c.A[row] = bits; c.B[row] = bits;
        }
        finally { inStep = false; }
    }

    /// <summary>Replaces an int value between ticks.</summary>
    public void Set(FastEntity entity, FastColumn<int> column, int value)
    {
        Enter();
        try
        {
            var c = Column(column.Table, column.Index, FastValueKind.Int32);
            Live(entity);
            if (entity.Table != column.Table) throw new FastWorldException("ECS_FAST_COLUMN_TABLE", $"entity of table '{tables[entity.Table].Decl.Name}', column of '{tables[column.Table].Decl.Name}'");
            int row = tables[entity.Table].SlotRow[entity.Slot] - 1;
            c.A[row] = value; c.B[row] = value;
        }
        finally { inStep = false; }
    }

    public float Get(FastEntity entity, FastColumn<float> column)
    {
        var c = Column(column.Table, column.Index, FastValueKind.Float32);
        Live(entity);
        return BitConverter.Int32BitsToSingle(c.Cur[tables[entity.Table].SlotRow[entity.Slot] - 1]);
    }

    public int Get(FastEntity entity, FastColumn<int> column)
    {
        var c = Column(column.Table, column.Index, FastValueKind.Int32);
        Live(entity);
        return c.Cur[tables[entity.Table].SlotRow[entity.Slot] - 1];
    }

    /// <summary>The committed values of every row (row order), valid until the next Step, Create, Destroy, Set or Load.</summary>
    public ReadOnlySpan<float> Current(FastColumn<float> column) => MemoryMarshal.Cast<int, float>(CurrentBits(column.Table, column.Index, FastValueKind.Float32));
    public ReadOnlySpan<int> Current(FastColumn<int> column) => CurrentBits(column.Table, column.Index, FastValueKind.Int32);

    /// <summary>The values before the last tick, row-aligned with <see cref="Current(FastColumn{float})"/> (rows that moved
    /// or were created since moved with them; a created row's previous value is its current value). Equal to Current for
    /// columns no system wrote in the last tick, after Load and after a discarded tick. For interpolation.</summary>
    public ReadOnlySpan<float> Previous(FastColumn<float> column) => MemoryMarshal.Cast<int, float>(PreviousBits(column.Table, column.Index, FastValueKind.Float32));
    public ReadOnlySpan<int> Previous(FastColumn<int> column) => PreviousBits(column.Table, column.Index, FastValueKind.Int32);

    private ReadOnlySpan<int> CurrentBits(int table, int index, FastValueKind kind)
    {
        var c = Column(table, index, kind);
        return c.Cur.AsSpan(0, tables[table].Count);
    }

    private ReadOnlySpan<int> PreviousBits(int table, int index, FastValueKind kind)
    {
        var c = Column(table, index, kind);
        return (c.Writer >= 0 && c.PreviousTick == Tick ? c.Next : c.Cur).AsSpan(0, tables[table].Count);
    }

    /// <summary>How many structural changes the table has made since the world was built (or loaded).</summary>
    public long LogWritten(FastTable table) => Table(table.Index).LogWritten;

    /// <summary>The structural change with this sequence number (0-based). ECS_FAST_LOG_OVERRUN when it is older than the
    /// last <see cref="LogCapacity"/> changes (the reader rebuilds from the current rows).</summary>
    public FastLogEntry LogAt(FastTable table, long sequence)
    {
        var t = Table(table.Index);
        if (sequence < 0 || sequence >= t.LogWritten) throw new FastWorldException("ECS_FAST_LOG", $"table '{t.Decl.Name}': change {sequence} of {t.LogWritten}");
        if (t.LogWritten - sequence > logCapacity) throw new FastWorldException("ECS_FAST_LOG_OVERRUN", $"table '{t.Decl.Name}': change {sequence} was overwritten ({t.LogWritten} written, ring of {logCapacity})");
        int b = (int)(sequence % logCapacity) * 5;
        return new FastLogEntry(t.Log[b], t.Log[b + 1], t.Log[b + 2], (uint)t.Log[b + 3], t.Log[b + 4]);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Access from systems

    internal Span<int> ReadBits(SystemState s, int table, int index, FastValueKind kind)
    {
        var c = Column(table, index, kind);
        byte a = s.Access[table][index];
        if (a == AccessNone)
            throw new FastWorldException("ECS_FAST_UNDECLARED_READ", $"system '{s.Decl.Name}' reads '{tables[table].Decl.Name}.{c.Decl.Name}' without declaring it");
        return (a == AccessReadNext ? c.Next : c.Cur).AsSpan(0, tables[table].Count);
    }

    internal Span<int> WriteBits(SystemState s, int table, int index, FastValueKind kind, int start, int count)
    {
        var c = Column(table, index, kind);
        if (s.Access[table][index] != AccessWrite)
            throw new FastWorldException("ECS_FAST_UNDECLARED_WRITE", $"system '{s.Decl.Name}' writes '{tables[table].Decl.Name}.{c.Decl.Name}' without declaring it");
        return c.Next.AsSpan(start, count);
    }

    internal TableState Table(int index)
    {
        if ((uint)index >= (uint)tables.Length) throw new FastWorldException("ECS_FAST_TABLE_UNKNOWN", $"table {index}");
        return tables[index];
    }

    internal ColumnState Column(int table, int index, FastValueKind kind)
    {
        var t = Table(table);
        if ((uint)index >= (uint)t.Columns.Length) throw new FastWorldException("ECS_FAST_COLUMN_UNKNOWN", $"table '{t.Decl.Name}' column {index}");
        var c = t.Columns[index];
        if (c.Decl.Kind != kind) throw new FastWorldException("ECS_FAST_COLUMN_KIND", $"'{t.Decl.Name}.{c.Decl.Name}' is {c.Decl.Kind}, used as {kind}");
        return c;
    }

    private void Live(FastEntity e)
    {
        if (!IsLive(e)) throw new FastWorldException("ECS_FAST_ENTITY", $"entity table {e.Table} slot {e.Slot} generation {e.Generation} is not live");
    }

    private void Enter()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (inStep) throw new FastWorldException("ECS_FAST_IN_STEP", "the world is inside Step (a system may not call world methods; use the chunk. With JsGameOptions.Step, other threads wait for AfterStep)");
        Volatile.Write(ref inStep, true);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ownsJobs) jobs.Dispose();
    }
}

/// <summary>Structural changes one chunk asked for, applied at the commit. Grows only when a chunk asks for more than any
/// chunk before it (no allocation in the steady state).</summary>
internal sealed class FastCommands
{
    public FastEntity[] Destroys = new FastEntity[16];
    public int DestroyCount;
    public int[] CreateTable = new int[16], CreateOffset = new int[16];
    public int CreateCount;
    public int[] Values = new int[256];
    public int ValueCount;
    public long Clamped;
    public int NonFiniteColumn = -1;

    public void Clear() { DestroyCount = 0; CreateCount = 0; ValueCount = 0; Clamped = 0; NonFiniteColumn = -1; }

    public void AddDestroy(FastEntity e)
    {
        if (DestroyCount == Destroys.Length) Array.Resize(ref Destroys, Destroys.Length * 2);
        Destroys[DestroyCount++] = e;
    }

    public int AddCreate(int table, int[] defaults)
    {
        if (CreateCount == CreateTable.Length) { Array.Resize(ref CreateTable, CreateTable.Length * 2); Array.Resize(ref CreateOffset, CreateOffset.Length * 2); }
        while (ValueCount + defaults.Length > Values.Length) Array.Resize(ref Values, Values.Length * 2);
        int offset = ValueCount;
        defaults.CopyTo(Values, offset);
        ValueCount += defaults.Length;
        CreateTable[CreateCount] = table; CreateOffset[CreateCount] = offset; CreateCount++;
        return offset;
    }
}
