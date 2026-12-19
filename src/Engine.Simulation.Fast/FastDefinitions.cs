
namespace Engine.Simulation.Fast;

/// <summary>An author error stopped at the entry, or a tick that was discarded. <see cref="Code"/> names the rule
/// (ECS_FAST_*, spec/ecs-fast-path-v1.md section 6); the message names the table, column, system or entity.</summary>
public sealed class FastWorldException : Exception
{
    public FastWorldException(string code, string detail) : base(code + ": " + detail) { Code = code; }
    public FastWorldException(string code, string detail, Exception inner) : base(code + ": " + detail, inner) { Code = code; }
    public string Code { get; }
}

/// <summary>The value type of a column: 4 bytes per row, kept and saved as bits.</summary>
public enum FastValueKind : byte { Float32 = 1, Int32 = 2 }

/// <summary>A table: rows of entities that all have every column of the table.</summary>
public readonly record struct FastTable(int Index);

/// <summary>A column of a table (float or int). Made by <see cref="FastTableBuilder"/>.</summary>
public readonly record struct FastColumn<T>(int Table, int Index) where T : unmanaged
{
    public static implicit operator FastColumnRef(FastColumn<T> c) => new(c.Table, c.Index);
}

/// <summary>A column of any kind (for the read and write lists of a system).</summary>
public readonly record struct FastColumnRef(int Table, int Index);

/// <summary>An entity: its table, its slot (stable while it lives) and the slot's generation (0 is never live).
/// Rows move when other entities are destroyed; the slot does not.</summary>
public readonly record struct FastEntity(int Table, int Slot, uint Generation);

/// <summary>
/// A system. The world calls <see cref="Prepare"/> once (one thread), then <see cref="Run"/> once per chunk of the
/// system's table (fixed size, chunk i holds rows [i * chunkRows, ...), possibly on several threads at once), then
/// <see cref="Finish"/> once (one thread). Reads see the state before the system (the tick start, plus the columns
/// earlier systems of this tick wrote); a chunk writes only its own rows. Anything that changes the next tick's
/// result belongs in columns (Save holds columns only): fields of the system object are scratch rebuilt each tick.
/// </summary>
public interface IFastSystem
{
    /// <summary>One thread, before the chunks (for example a grid of all rows).</summary>
    void Prepare(in FastSystemContext context) { }
    /// <summary>One chunk. Must not touch other chunks' rows or fields shared between chunks except per-chunk slots.</summary>
    void Run(in FastChunk chunk);
    /// <summary>One thread, after every chunk (for example sums of per-chunk values in chunk order).</summary>
    void Finish(in FastSystemContext context) { }
}

internal sealed class ColumnDecl
{
    public required string Name;
    public required FastValueKind Kind;
    public required int InitialBits;
    public bool HasRange;
    public float Min, Max;
}

internal sealed class TableDecl
{
    public required string Name;
    public required int Capacity;
    public readonly List<ColumnDecl> Columns = [];
}

internal sealed class SystemDecl
{
    public required string Name;
    public required int Table;
    public required IFastSystem Impl;
    public required FastColumnRef[] Reads;
    public required FastColumnRef[] Writes;
    public required int ChunkRows;
}

/// <summary>
/// Declares a fast world: tables with their columns, then systems in run order. Every author error stops here
/// with an ECS_FAST_* code. <see cref="Build(int, int)"/> allocates every array once (no allocation per tick afterwards).
/// </summary>
public sealed class FastWorldBuilder
{
    internal readonly List<TableDecl> Tables = [];
    internal readonly List<SystemDecl> Systems = [];
    private bool built;

    /// <summary>A table that holds at most <paramref name="capacity"/> entities. The limit is the author's (memory is
    /// checked at Build against what the process can use); the engine adds no fixed small limit.</summary>
    public FastTableBuilder Table(string name, int capacity)
    {
        Open();
        FastNames.Check(name, "table");
        foreach (var t in Tables) if (t.Name == name) throw new FastWorldException("ECS_FAST_NAME", $"table '{name}' is declared twice");
        if (capacity < 1 || capacity > FastLimits.MaxRows) throw new FastWorldException("ECS_FAST_CAPACITY", $"table '{name}': capacity {capacity} (1..{FastLimits.MaxRows})");
        var d = new TableDecl { Name = name, Capacity = capacity };
        Tables.Add(d);
        return new FastTableBuilder(this, new FastTable(Tables.Count - 1), d);
    }

    /// <summary>A system on <paramref name="table"/>. It may read the listed columns (any table) and writes the
    /// listed columns (its own table only). One column has at most one writing system. Chunks of
    /// <paramref name="chunkRows"/> rows (fixed: independent of the thread count) are the unit of parallel work.</summary>
    public void System(string name, FastTable table, IFastSystem system, ReadOnlySpan<FastColumnRef> reads, ReadOnlySpan<FastColumnRef> writes, int chunkRows = 1024)
    {
        Open();
        FastNames.Check(name, "system");
        foreach (var s in Systems) if (s.Name == name) throw new FastWorldException("ECS_FAST_NAME", $"system '{name}' is declared twice");
        if (system is null) throw new FastWorldException("ECS_FAST_SYSTEM_NULL", $"system '{name}' has no implementation");
        if ((uint)table.Index >= (uint)Tables.Count) throw new FastWorldException("ECS_FAST_TABLE_UNKNOWN", $"system '{name}': table {table.Index}");
        if (chunkRows < 1 || chunkRows > FastLimits.MaxRows) throw new FastWorldException("ECS_FAST_CHUNK_ROWS", $"system '{name}': chunkRows {chunkRows} (1..{FastLimits.MaxRows})");
        foreach (var c in reads) CheckColumn(name, c, "reads");
        foreach (var c in writes)
        {
            CheckColumn(name, c, "writes");
            if (c.Table != table.Index)
                throw new FastWorldException("ECS_FAST_WRITE_TABLE", $"system '{name}' runs on table '{Tables[table.Index].Name}' but writes '{Tables[c.Table].Name}.{Tables[c.Table].Columns[c.Index].Name}' (a system writes its own table only)");
            foreach (var s in Systems)
                foreach (var w in s.Writes)
                    if (w == c) throw new FastWorldException("ECS_FAST_WRITE_CONFLICT", $"'{Tables[c.Table].Name}.{Tables[c.Table].Columns[c.Index].Name}' is written by '{s.Name}' and '{name}' (one writer per column)");
        }
        for (int i = 0; i < writes.Length; i++)
            for (int j = i + 1; j < writes.Length; j++)
                if (writes[i] == writes[j]) throw new FastWorldException("ECS_FAST_WRITE_CONFLICT", $"system '{name}' lists '{Tables[writes[i].Table].Columns[writes[i].Index].Name}' twice");
        Systems.Add(new SystemDecl { Name = name, Table = table.Index, Impl = system, Reads = reads.ToArray(), Writes = writes.ToArray(), ChunkRows = chunkRows });
    }

    /// <summary>The world. <paramref name="threads"/> (1..256) only changes speed: chunk sizes and every order are fixed,
    /// so 1 and N threads give the same bits. <paramref name="logCapacity"/>: structural changes (create, destroy, row
    /// moves) a reader such as the render bridge can be behind by before it has to rebuild.</summary>
    public FastWorld Build(int threads = 1, int logCapacity = 65536)
    {
        CheckBuild(logCapacity, threads);
        built = true;
        return new FastWorld(this, new FastJobs(threads), ownsJobs: true, logCapacity);
    }

    /// <summary>J18: the world on a shared <see cref="FastJobPool"/> (the world does not dispose the pool).</summary>
    public FastWorld Build(FastJobPool pool, int logCapacity = 65536)
    {
        ArgumentNullException.ThrowIfNull(pool);
        CheckBuild(logCapacity, pool.Threads);
        built = true;
        return new FastWorld(this, pool.Jobs, ownsJobs: false, logCapacity);
    }

    private void CheckBuild(int logCapacity, int threads)
    {
        Open();
        if (Tables.Count == 0) throw new FastWorldException("ECS_FAST_TABLE_UNKNOWN", "no table declared");
        if (threads < 1 || threads > 256) throw new FastWorldException("ECS_FAST_THREADS", $"{threads} threads (1..256)");
        if (logCapacity < 16 || logCapacity > FastLimits.MaxRows) throw new FastWorldException("ECS_FAST_LOG", $"log capacity {logCapacity} (16..{FastLimits.MaxRows})");
        long bytes = 0;
        foreach (var t in Tables)
        {
            if (t.Columns.Count == 0) throw new FastWorldException("ECS_FAST_COLUMN_UNKNOWN", $"table '{t.Name}' has no column");
            // Two buffers per column, slot/row maps, generations, free list.
            bytes += (long)t.Capacity * (t.Columns.Count * 8L + 16L);
        }
        long available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (available > 0 && bytes > available / 2)
            throw new FastWorldException("ECS_FAST_CAPACITY_MEMORY", $"the tables need {bytes} bytes; the process can use {available} (at most half for one world)");
    }

    private void CheckColumn(string system, FastColumnRef c, string list)
    {
        if ((uint)c.Table >= (uint)Tables.Count || (uint)c.Index >= (uint)Tables[c.Table].Columns.Count)
            throw new FastWorldException("ECS_FAST_COLUMN_UNKNOWN", $"system '{system}' {list} column {c.Table}/{c.Index}, which is not declared");
    }

    internal void Open()
    {
        if (built) throw new FastWorldException("ECS_FAST_BUILT", "the builder already made a world; declare a new builder");
    }
}

/// <summary>Adds columns to one table.</summary>
public sealed class FastTableBuilder
{
    private readonly FastWorldBuilder owner;
    private readonly TableDecl table;
    internal FastTableBuilder(FastWorldBuilder owner, FastTable handle, TableDecl table) { this.owner = owner; Handle = handle; this.table = table; }

    public FastTable Handle { get; }

    /// <summary>A float column; new rows start at <paramref name="initial"/>.</summary>
    public FastColumn<float> Float(string name, float initial = 0f) => AddFloat(name, initial, false, 0f, 0f);

    /// <summary>A float column whose values stay in [min, max]: a system's value outside is clamped at the end of
    /// its chunk and counted (<see cref="FastStepStatistics.Clamped"/>); a value set from outside the tick stops with
    /// ECS_FAST_INPUT_RANGE.</summary>
    public FastColumn<float> Float(string name, float min, float max, float initial)
    {
        if (!SoftMath.IsFinite(min) || !SoftMath.IsFinite(max) || !(min <= max))
            throw new FastWorldException("ECS_FAST_INPUT_RANGE", $"column '{table.Name}.{name}': range [{min}, {max}]");
        if (!(initial >= min && initial <= max)) throw new FastWorldException("ECS_FAST_INPUT_RANGE", $"column '{table.Name}.{name}': initial {initial} outside [{min}, {max}]");
        return AddFloat(name, initial, true, min, max);
    }

    /// <summary>An int column; new rows start at <paramref name="initial"/>.</summary>
    public FastColumn<int> Int(string name, int initial = 0)
    {
        Add(name, FastValueKind.Int32, initial, false, 0f, 0f);
        return new FastColumn<int>(Handle.Index, table.Columns.Count - 1);
    }

    private FastColumn<float> AddFloat(string name, float initial, bool range, float min, float max)
    {
        if (!SoftMath.IsFinite(initial)) throw new FastWorldException("ECS_FAST_INPUT_NOT_FINITE", $"column '{table.Name}.{name}': initial {initial}");
        Add(name, FastValueKind.Float32, BitConverter.SingleToInt32Bits(initial), range, min, max);
        return new FastColumn<float>(Handle.Index, table.Columns.Count - 1);
    }

    private void Add(string name, FastValueKind kind, int bits, bool range, float min, float max)
    {
        owner.Open();
        FastNames.Check(name, "column");
        foreach (var c in table.Columns) if (c.Name == name) throw new FastWorldException("ECS_FAST_NAME", $"column '{table.Name}.{name}' is declared twice");
        if (table.Columns.Count >= FastLimits.MaxColumns) throw new FastWorldException("ECS_FAST_COLUMN_COUNT", $"table '{table.Name}': more than {FastLimits.MaxColumns} columns");
        table.Columns.Add(new ColumnDecl { Name = name, Kind = kind, InitialBits = bits, HasRange = range, Min = min, Max = max });
    }
}

internal static class FastLimits
{
    /// <summary>Rows of one table: the largest .NET array of 4-byte values the runtime allows, so nothing below it is an
    /// engine-chosen limit (memory is checked at Build).</summary>
    public static readonly int MaxRows = Array.MaxLength / 4;
    /// <summary>Columns of one table (64: a system's access list is a bit mask per table).</summary>
    public const int MaxColumns = 64;
}

internal static class FastNames
{
    public static void Check(string name, string what)
    {
        bool ok = !string.IsNullOrEmpty(name) && name.Length <= 64;
        if (ok) foreach (char ch in name) if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')) { ok = false; break; }
        if (!ok) throw new FastWorldException("ECS_FAST_NAME", $"{what} name '{name}' (1..64 letters, digits, - _ .)");
    }
}
