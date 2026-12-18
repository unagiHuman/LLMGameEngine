using System.Runtime.InteropServices;
using Engine.Physics.SoftStep;

namespace Engine.Simulation.Fast;

/// <summary>
/// One chunk of a system's table: rows [<see cref="Start"/>, Start + <see cref="Count"/>). Reads cover every row of a
/// table (the state before this system); writes cover this chunk's rows only (index 0 is row Start).
/// Structural changes (Destroy, Create) are applied at the end of the tick.
/// </summary>
public readonly ref struct FastChunk
{
    private readonly FastWorld world;
    private readonly FastWorld.SystemState system;
    private readonly FastCommands commands;

    internal FastChunk(FastWorld world, FastWorld.SystemState system, FastCommands commands, int index, int start, int count)
    {
        this.world = world; this.system = system; this.commands = commands; Index = index; Start = start; Count = count;
    }

    /// <summary>Chunk number (chunks are numbered in row order; chunk i starts at i * chunkRows).</summary>
    public int Index { get; }
    /// <summary>First row of the chunk.</summary>
    public int Start { get; }
    /// <summary>Rows in the chunk.</summary>
    public int Count { get; }
    /// <summary>The last committed tick (this Step makes Tick + 1).</summary>
    public long Tick => world.Tick;

    public ReadOnlySpan<float> Read(FastColumn<float> column) => MemoryMarshal.Cast<int, float>(world.ReadBits(system, column.Table, column.Index, FastValueKind.Float32));
    public ReadOnlySpan<int> Read(FastColumn<int> column) => world.ReadBits(system, column.Table, column.Index, FastValueKind.Int32);
    /// <summary>This chunk's rows of a column the system writes. Rows it leaves alone keep their value.</summary>
    public Span<float> Write(FastColumn<float> column) => MemoryMarshal.Cast<int, float>(world.WriteBits(system, column.Table, column.Index, FastValueKind.Float32, Start, Count));
    public Span<int> Write(FastColumn<int> column) => world.WriteBits(system, column.Table, column.Index, FastValueKind.Int32, Start, Count);

    /// <summary>Rows of any table (before this tick's structural changes).</summary>
    public int RowCount(FastTable table) => world.Table(table.Index).Count;
    /// <summary>The entity in a row of any table.</summary>
    public FastEntity Entity(FastTable table, int row) => world.EntityAt(table, row);

    /// <summary>Destroys the entity at the end of the tick (a dead or twice-destroyed entity is ignored and counted).</summary>
    public void Destroy(FastEntity entity) => commands.AddDestroy(entity);

    /// <summary>A new entity of a table at the end of the tick, with the columns' initial values unless set. When the
    /// table is full at that point it is dropped and counted (<see cref="FastStepStatistics.CreatesDropped"/>).</summary>
    public FastNew Create(FastTable table)
    {
        var t = world.Table(table.Index);
        return new FastNew(t, table.Index, commands, commands.AddCreate(table.Index, t.DefaultBits));
    }
}

/// <summary>Values of an entity a chunk asked to create.</summary>
public readonly ref struct FastNew
{
    private readonly FastWorld.TableState table;
    private readonly int tableIndex, offset;
    private readonly FastCommands commands;

    internal FastNew(FastWorld.TableState table, int tableIndex, FastCommands commands, int offset)
    {
        this.table = table; this.tableIndex = tableIndex; this.commands = commands; this.offset = offset;
    }

    /// <summary>A non-finite value discards the tick (ECS_FAST_INTERNAL_NONFINITE); a value outside the column's range is clamped and counted.</summary>
    public void Set(FastColumn<float> column, float value)
    {
        var c = Check(column.Table, column.Index, FastValueKind.Float32);
        if (!SoftMath.IsFinite(value)) { if (commands.NonFiniteColumn < 0) commands.NonFiniteColumn = column.Index; return; }
        if (c.HasRange)
        {
            if (value < c.Min) { value = c.Min; commands.Clamped++; }
            else if (value > c.Max) { value = c.Max; commands.Clamped++; }
        }
        commands.Values[offset + column.Index] = BitConverter.SingleToInt32Bits(value);
    }

    public void Set(FastColumn<int> column, int value)
    {
        Check(column.Table, column.Index, FastValueKind.Int32);
        commands.Values[offset + column.Index] = value;
    }

    private ColumnDecl Check(int t, int index, FastValueKind kind)
    {
        if (t != tableIndex) throw new FastWorldException("ECS_FAST_COLUMN_TABLE", $"a new '{table.Decl.Name}' entity has no column of table {t}");
        if ((uint)index >= (uint)table.Columns.Length) throw new FastWorldException("ECS_FAST_COLUMN_UNKNOWN", $"table '{table.Decl.Name}' column {index}");
        var c = table.Columns[index].Decl;
        if (c.Kind != kind) throw new FastWorldException("ECS_FAST_COLUMN_KIND", $"'{table.Decl.Name}.{c.Name}' is {c.Kind}, used as {kind}");
        return c;
    }
}

/// <summary>A system's single-thread phases (Prepare, Finish): reads like a chunk, no writes.</summary>
public readonly ref struct FastSystemContext
{
    private readonly FastWorld world;
    private readonly FastWorld.SystemState system;

    internal FastSystemContext(FastWorld world, FastWorld.SystemState system, int chunks)
    {
        this.world = world; this.system = system; ChunkCount = chunks;
    }

    /// <summary>Chunks of this tick (per-chunk slots of a system are indexed 0..ChunkCount-1).</summary>
    public int ChunkCount { get; }
    public int ChunkRows => system.Decl.ChunkRows;
    public long Tick => world.Tick;
    public FastTable Table => new(system.Decl.Table);
    public ReadOnlySpan<float> Read(FastColumn<float> column) => MemoryMarshal.Cast<int, float>(world.ReadBits(system, column.Table, column.Index, FastValueKind.Float32));
    public ReadOnlySpan<int> Read(FastColumn<int> column) => world.ReadBits(system, column.Table, column.Index, FastValueKind.Int32);
    public int RowCount(FastTable table) => world.Table(table.Index).Count;
}
