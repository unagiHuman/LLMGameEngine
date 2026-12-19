using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Jobs;
using Engine.Simulation.Fast;

namespace Engine.Physics.SoftStep.Fast;

/// <summary>
/// The columns of a fast table that hold SoftStep bodies (spec/physics-softstep-world-v1.md §12). Every row of the table
/// is one body. <see cref="Body"/> is the collider id (set by the session when it makes the row; no system writes it);
/// the pose and velocity columns are written by the session's physics system only; the optional force columns are the
/// game's (a game system writes them, the physics reads them).
/// </summary>
public sealed class SoftFastBodies
{
    private SoftFastBodies(FastTableBuilder t, bool forces)
    {
        Table = t.Handle;
        Body = t.Int("soft.body");
        PositionX = t.Float("soft.px"); PositionY = t.Float("soft.py"); PositionZ = t.Float("soft.pz");
        RotationX = t.Float("soft.qx"); RotationY = t.Float("soft.qy"); RotationZ = t.Float("soft.qz"); RotationW = t.Float("soft.qw", 1f);
        LinearX = t.Float("soft.vx"); LinearY = t.Float("soft.vy"); LinearZ = t.Float("soft.vz");
        AngularX = t.Float("soft.wx"); AngularY = t.Float("soft.wy"); AngularZ = t.Float("soft.wz");
        if (forces) { ForceX = t.Float("soft.fx"); ForceY = t.Float("soft.fy"); ForceZ = t.Float("soft.fz"); }
        written = [PositionX, PositionY, PositionZ, RotationX, RotationY, RotationZ, RotationW, LinearX, LinearY, LinearZ, AngularX, AngularY, AngularZ];
    }

    private readonly FastColumnRef[] written;

    /// <summary>Adds the body columns (names soft.*) to a table. <paramref name="forces"/>: also soft.fx/fy/fz, a force
    /// in newtons applied every tick to the row's dynamic body while it is not zero (a game system writes them).</summary>
    public static SoftFastBodies Declare(FastTableBuilder table, bool forces = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new SoftFastBodies(table, forces);
    }

    public FastTable Table { get; }
    /// <summary>Collider id of the row's body (int bits of the uint).</summary>
    public FastColumn<int> Body { get; }
    public FastColumn<float> PositionX { get; }
    public FastColumn<float> PositionY { get; }
    public FastColumn<float> PositionZ { get; }
    public FastColumn<float> RotationX { get; }
    public FastColumn<float> RotationY { get; }
    public FastColumn<float> RotationZ { get; }
    public FastColumn<float> RotationW { get; }
    public FastColumn<float> LinearX { get; }
    public FastColumn<float> LinearY { get; }
    public FastColumn<float> LinearZ { get; }
    public FastColumn<float> AngularX { get; }
    public FastColumn<float> AngularY { get; }
    public FastColumn<float> AngularZ { get; }
    public FastColumn<float>? ForceX { get; }
    public FastColumn<float>? ForceY { get; }
    public FastColumn<float>? ForceZ { get; }
    public bool HasForces => ForceX is not null;

    internal FastColumnRef[] Written() => written;

    internal FastColumnRef[] Read() => HasForces ? [Body, ForceX!.Value, ForceY!.Value, ForceZ!.Value] : [Body];

    internal bool IsSessionColumn(int table, int index)
    {
        if (table != Table.Index) return false;
        if (index == Body.Index) return true;
        foreach (var c in written) if (c.Index == index) return true;
        return false;
    }
}

/// <summary>Times of the parts of the last accepted tick, Stopwatch ticks (<see cref="Stopwatch.Frequency"/>), not saved:
/// copying the physics world (the private copy of the tick), the queued commands and forces, the physics step, the
/// whole fast step (physics included), the pose columns (the physics system's chunks), the rows made and removed after
/// the tick.</summary>
public readonly record struct SoftFastTimings(long CopyTicks, long CommandsTicks, long PhysicsTicks, long FastStepTicks, long ColumnsTicks, long RowsTicks);

/// <summary>A body queued by <see cref="SoftFastSession.QueueCreateBody"/>: sets the initial values of the game's own
/// columns of its row (columns not set start at their declared initial value).</summary>
public readonly struct SoftFastCreation
{
    private readonly SoftFastSession session;
    private readonly int command;
    internal SoftFastCreation(SoftFastSession session, int command) { this.session = session; this.command = command; }

    public SoftFastCreation Set(FastColumn<int> column, int value) { session.SetCreateValue(command, column.Table, column.Index, value, false, 0f); return this; }
    public SoftFastCreation Set(FastColumn<float> column, float value) { session.SetCreateValue(command, column.Table, column.Index, BitConverter.SingleToInt32Bits(value), true, value); return this; }
}

/// <summary>
/// SoftStep on the ECS fast path (S5, spec/physics-softstep-world-v1.md §12). The game declares its tables, columns and
/// systems on a <see cref="FastWorldBuilder"/>, declares the body columns with <see cref="SoftFastBodies.Declare"/>, and
/// <see cref="Create"/> adds the physics system (after the game's systems) and builds the world.
/// <para>A tick (<see cref="Step"/>): the game's systems run (they read the pose of the last tick and may write the
/// force columns), then the physics system: on one thread it copies the accepted physics world, applies the queued
/// commands in queue order (create, destroy, velocity, impulse; consecutive destroys as one RemoveBodies), the
/// non-zero forces of the rows in row order, and steps the physics (its workers come from <see cref="Scheduler"/>);
/// then in chunks it writes every row's pose and velocity. When the fast step is accepted, the copy becomes the
/// physics world and the queued bodies' rows change in queue order: a destroyed body's row goes, a created body gets
/// a new row with its pose after the tick. A failed tick (a system's exception, a non-finite value, a physics error)
/// keeps the old fast world, the old physics world and the queue.</para>
/// <para>Rows of the body table are made and removed by the session only. No allocation per tick once the buffers
/// have grown (the scheduler's per-graph allocation of S4 remains).</para>
/// </summary>
public sealed class SoftFastSession : IDisposable
{
    /// <summary>Contract of the session save and behaviour (with FastWorld.ContractId and SoftSave.ContractId).</summary>
    public const string ContractId = "softstep-fast-session/v1 s5 physics-system fifo 2026-12-19";
    private static ReadOnlySpan<byte> Magic => "SOFTFST1"u8;
    /// <summary>Largest number of queued commands.</summary>
    public const int MaximumPendingCommands = 1 << 20;

    private enum Kind : byte { CreateBody, Destroy, SetVelocity, Impulse, Wake }

    private struct Command
    {
        public Kind Kind;
        public uint Id;
        public FastEntity Entity;
        public SoftBodyDefinition Definition;
        public SoftBodyState State;
        public SoftVelocity Velocity;
        public SoftVector3 Impulse, Point;
        public bool HasPoint;
        public int ValueStart, ValueCount;
    }

    private readonly FastWorld world;
    private readonly SoftFastBodies bodies;
    private SoftWorld soft;
    private SoftWorld? spare;      // the physics world of the tick being made (S4: overwritten with CopyStateFrom)
    private bool stepped;          // the physics system ran in this Step
    private bool busy, disposed;

    private Command[] pending = new Command[64];
    private int pendingCount;
    // Game column values of queued creations: column index (in the body table) and bits.
    private int[] valueColumn = new int[64], valueBits = new int[64];
    private int valueCount;
    // Ids of queued creations and of the bodies of queued destroys, sorted (binary search; no hash sets: SOFT_NUMERIC_RULE).
    private uint[] createIds = new uint[64], destroyIds = new uint[64];
    private int createIdCount, destroyIdCount;
    private byte[] destroyMark;    // per slot of the body table: queued for destruction
    private uint[] removeBatch = new uint[64];
    private int removeCount;
    private long tCopy, tCommands, tPhysics, tColumns;

    private SoftFastSession(FastWorld world, SoftFastBodies bodies, SoftWorld soft)
    {
        this.world = world; this.bodies = bodies; this.soft = soft;
        destroyMark = new byte[world.Capacity(bodies.Table)];
    }

    /// <summary>
    /// Adds the physics system to <paramref name="builder"/> (named "softstep", on the body table, after the systems
    /// declared so far; it reads soft.body and the force columns, writes the pose and velocity columns) and builds the
    /// world with <paramref name="threads"/> fast-ECS threads. <paramref name="scheduler"/>: the physics workers
    /// (S4; null: the calling thread). The result has the same bits for every thread count and scheduler.
    /// </summary>
    public static SoftFastSession Create(FastWorldBuilder builder, SoftFastBodies bodies, SoftWorldSettings? settings = null,
        IReadOnlyList<SoftPlane>? planes = null, int threads = 1, JobScheduler? scheduler = null, int chunkRows = 512)
    {
        ArgumentNullException.ThrowIfNull(builder); ArgumentNullException.ThrowIfNull(bodies);
        var system = new PhysicsSystem(bodies);
        builder.System("softstep", bodies.Table, system, bodies.Read(), bodies.Written(), chunkRows);
        var world = builder.Build(threads);
        try
        {
            if (world.WriterOf(bodies.Body) is { } w)
                throw new SoftPhysicsException("SOFT_FAST_COLUMN_OWNED", $"system '{w}' writes soft.body; the session sets it when it makes a row.");
            var s = new SoftFastSession(world, bodies, new SoftWorld(settings, planes)) { };
            system.Session = s;
            s.Scheduler = scheduler;
            return s;
        }
        catch { world.Dispose(); throw; }
    }

    // ------------------------------------------------------------------ queries

    /// <summary>The fast world (read it between ticks; rows of the body table change only through the session).</summary>
    public FastWorld World => world;
    public SoftFastBodies Bodies => bodies;
    /// <summary>Accepted ticks (the fast world and the physics tick are equal).</summary>
    public long Tick => soft.Tick;
    /// <summary>Physics worker threads (S4); null: the calling thread.</summary>
    public JobScheduler? Scheduler
    {
        get => soft.Scheduler;
        set { Outside(); soft.Scheduler = value; if (spare is not null) spare.Scheduler = value; }
    }
    /// <summary>The accepted physics world (read only: changing it outside the session breaks the rows).</summary>
    public SoftWorld Physics { get { Outside(); return soft; } }
    public SoftStepStatistics LastPhysicsStatistics => soft.LastStatistics;
    public SoftFastTimings LastTimings { get; private set; }
    public int PendingCount => pendingCount;
    public int BodyCount => soft.BodyCount;
    /// <summary>Bodies that are not asleep (SoftWorld islands and sleep).</summary>
    public int AwakeBodyCount => soft.AwakeBodyCount;

    /// <summary>The collider id of a body row (its soft.body value).</summary>
    public uint GetColliderId(FastEntity entity) { Outside(); return BodyId(entity); }
    /// <summary>The pose of a body row after the last accepted tick (the same values as its pose columns).</summary>
    public SoftPose GetPose(FastEntity entity) { Outside(); return soft.GetPose(BodyId(entity)); }
    /// <summary>The velocity of a body row after the last accepted tick (the same values as its velocity columns).</summary>
    public SoftVelocity GetVelocity(FastEntity entity) { Outside(); return soft.GetVelocity(BodyId(entity)); }
    /// <summary>Whether a body row sleeps, its island (smallest body id) and its quiet ticks.</summary>
    public SoftSleepState GetSleepState(FastEntity entity) { Outside(); return soft.GetSleepState(BodyId(entity)); }

    /// <summary>
    /// The <paramref name="count"/> smallest collider ids not used by a body, a plane or a queued creation, ascending
    /// (the same rule as SoftRigidSession.AllocateColliderIds). Ids of destroyed bodies are reused smallest first.
    /// </summary>
    public uint[] AllocateColliderIds(int count)
    {
        Outside();
        if (count < 0 || count > MaximumPendingCommands) throw new SoftPhysicsException("SOFT_SESSION_COUNT", $"count must be 0..{MaximumPendingCommands}.");
        var planes = soft.Planes;
        var used = new uint[soft.BodyCount + planes.Count + createIdCount];
        int n = soft.CopyBodyIds(used);
        for (int i = 0; i < planes.Count; i++) used[n++] = planes[i].Id;
        Array.Copy(createIds, 0, used, n, createIdCount); n += createIdCount;
        Array.Sort(used, 0, n);
        var result = new uint[count];
        uint next = 1; int u = 0, k = 0;
        while (k < count)
        {
            while (u < n && used[u] < next) u++;
            if (u < n && used[u] == next) { next++; continue; }
            result[k++] = next++;
        }
        return result;
    }

    /// <summary>The entity of a body (default when the id has no row).</summary>
    public FastEntity EntityOf(uint colliderId)
    {
        Outside();
        var ids = world.Current(bodies.Body);
        for (int r = 0; r < ids.Length; r++) if ((uint)ids[r] == colliderId) return world.EntityAt(bodies.Table, r);
        return default;
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Queues a body (checked now: values, id unique among bodies, planes and queued creations; created at the
    /// next Step with a new row). Set the row's game columns on the result.</summary>
    public SoftFastCreation QueueCreateBody(SoftBodyDefinition definition, SoftBodyState state)
    {
        Outside();
        uint id = definition.Id;
        if (Find(createIds, createIdCount, id) >= 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} is already queued.");
        if (soft.Contains(id) && Find(destroyIds, destroyIdCount, id) < 0) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} already exists.");
        foreach (var p in soft.Planes) if (p.Id == id) throw new SoftPhysicsException("SOFT_BODY_DUPLICATE", $"body id {id} is a plane.");
        if (!soft.Contains(id)) soft.CheckBody(definition, state);
        ref var c = ref Add();
        c.Kind = Kind.CreateBody; c.Id = id; c.Definition = definition; c.State = state; c.ValueStart = valueCount; c.ValueCount = 0;
        Insert(ref createIds, ref createIdCount, id);
        return new SoftFastCreation(this, pendingCount - 1);
    }

    internal void SetCreateValue(int command, int table, int index, int bits, bool isFloat, float value)
    {
        Outside();
        if (command != pendingCount - 1 || pending[command].Kind != Kind.CreateBody)
            throw new SoftPhysicsException("SOFT_FAST_CREATE_VALUE", "set the values of a creation right after QueueCreateBody, before the next command.");
        if (table != bodies.Table.Index) throw new SoftPhysicsException("SOFT_FAST_COLUMN_TABLE", $"column {table}/{index} is not of the body table.");
        if (bodies.IsSessionColumn(table, index)) throw new SoftPhysicsException("SOFT_FAST_COLUMN_OWNED", $"column {index} is set by the session.");
        if (isFloat)
        {
            if (!SoftMath.IsFinite(value)) throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"column {index}: {value}");
            var (has, min, max) = world.ColumnRange(new FastColumn<float>(table, index));
            if (has && !(value >= min && value <= max)) throw new SoftPhysicsException("SOFT_FAST_COLUMN_RANGE", $"column {index}: {value} outside [{min}, {max}]");
        }
        else _ = world.Current(new FastColumn<int>(table, index));   // kind and index check (ECS_FAST_COLUMN_*)
        if (valueCount == valueColumn.Length) { Array.Resize(ref valueColumn, valueCount * 2); Array.Resize(ref valueBits, valueCount * 2); }
        valueColumn[valueCount] = isFloat ? -1 - index : index; valueBits[valueCount] = bits; valueCount++;
        pending[command].ValueCount++;
    }

    /// <summary>Queues the removal of a body row and its body (both at the next accepted Step, in queue order).</summary>
    public void QueueDestroy(FastEntity entity)
    {
        Outside();
        uint id = BodyId(entity);
        if (destroyMark[entity.Slot] != 0) throw new SoftPhysicsException("SOFT_SESSION_DESTROY_TWICE", $"entity {entity.Slot}/{entity.Generation} is already queued for destruction.");
        ref var c = ref Add();
        c.Kind = Kind.Destroy; c.Id = id; c.Entity = entity;
        destroyMark[entity.Slot] = 1;
        Insert(ref destroyIds, ref destroyIdCount, id);
    }

    /// <summary>Queues a velocity change of a dynamic body (start of the tick; wakes its island).</summary>
    public void QueueSetVelocity(FastEntity entity, SoftVelocity velocity)
    {
        Outside();
        uint id = DynamicId(entity);
        ref var c = ref Add();
        c.Kind = Kind.SetVelocity; c.Id = id; c.Entity = entity; c.Velocity = velocity;
    }

    /// <summary>Queues an impulse at the centre of mass or at a world point (start of the tick; wakes its island).</summary>
    public void QueueImpulse(FastEntity entity, SoftVector3 impulse, SoftVector3? worldPoint = null)
    {
        Outside();
        uint id = DynamicId(entity);
        ref var c = ref Add();
        c.Kind = Kind.Impulse; c.Id = id; c.Entity = entity; c.Impulse = impulse; c.HasPoint = worldPoint.HasValue; c.Point = worldPoint ?? default;
    }

    /// <summary>Queues waking the island of a dynamic body (start of the tick).</summary>
    public void QueueWake(FastEntity entity)
    {
        Outside();
        uint id = DynamicId(entity);
        ref var c = ref Add();
        c.Kind = Kind.Wake; c.Id = id; c.Entity = entity;
    }

    /// <summary>Drops every queued command.</summary>
    public void ClearPending()
    {
        Outside();
        for (int i = 0; i < pendingCount; i++) if (pending[i].Kind == Kind.Destroy) destroyMark[pending[i].Entity.Slot] = 0;
        pendingCount = 0; valueCount = 0; createIdCount = 0; destroyIdCount = 0;
    }

    private ref Command Add()
    {
        if (pendingCount >= MaximumPendingCommands) throw new SoftPhysicsException("SOFT_SESSION_COUNT", $"more than {MaximumPendingCommands} queued commands.");
        if (pendingCount == pending.Length) Array.Resize(ref pending, pendingCount * 2);
        ref var c = ref pending[pendingCount++];
        c = default;
        return ref c;
    }

    private uint BodyId(FastEntity entity)
    {
        if (entity.Table != bodies.Table.Index || !world.IsLive(entity))
            throw new SoftPhysicsException("SOFT_FAST_ENTITY", $"entity {entity.Table}/{entity.Slot}/{entity.Generation} is not a live row of the body table.");
        return (uint)world.Get(entity, bodies.Body);
    }

    private uint DynamicId(FastEntity entity)
    {
        uint id = BodyId(entity);
        if (destroyMark[entity.Slot] != 0) throw new SoftPhysicsException("SOFT_FAST_ENTITY", $"entity {entity.Slot}/{entity.Generation} is queued for destruction.");
        int i = soft.IndexOf(id);
        if (i < 0) throw new SoftPhysicsException("SOFT_BODY_UNKNOWN", $"body id {id} does not exist.");
        if (soft.IsStaticAt(i)) throw new SoftPhysicsException("SOFT_BODY_STATIC", $"body {id} is static.");
        return id;
    }

    // Sorted id lists (no hash sets under SOFT_NUMERIC_RULE).
    private static int Find(uint[] a, int n, uint id) { int k = a.AsSpan(0, n).BinarySearch(id); return k >= 0 ? k : -1; }

    private static void Insert(ref uint[] a, ref int n, uint id)
    {
        int k = a.AsSpan(0, n).BinarySearch(id);
        if (k >= 0) return;
        k = ~k;
        if (n == a.Length) Array.Resize(ref a, n * 2);
        Array.Copy(a, k, a, k + 1, n - k);
        a[k] = id; n++;
    }

    // ------------------------------------------------------------------ step

    /// <summary>One tick: the fast world's systems with the physics system, then the queued rows. All or nothing.</summary>
    public FastStepStatistics Step()
    {
        Outside();
        int count = world.Count(bodies.Table), creates = 0, destroys = 0;
        for (int i = 0; i < pendingCount; i++) { if (pending[i].Kind == Kind.CreateBody) creates++; else if (pending[i].Kind == Kind.Destroy) destroys++; }
        if (count - destroys + creates > world.Capacity(bodies.Table))
            throw new SoftPhysicsException("SOFT_FAST_TABLE_FULL", $"{count - destroys + creates} body rows for a table of {world.Capacity(bodies.Table)}.");
        if (count != soft.BodyCount)
            throw new SoftPhysicsException("SOFT_FAST_ROWS", $"{count} body rows for {soft.BodyCount} bodies (rows of the body table are made and removed by the session only).");
        busy = true;
        long t0 = Stopwatch.GetTimestamp();
        try
        {
            stepped = false;
            world.Step();
            if (!stepped) throw new SoftPhysicsException("SOFT_FAST_INTERNAL", "the physics system did not run.");
        }
        catch (Exception e) when (e is not SoftPhysicsException)
        {
            busy = false;
            throw Unwrap(e);
        }
        catch { busy = false; throw; }
        long t1 = Stopwatch.GetTimestamp();
        // Accepted: the copy is the physics world.
        (soft, spare) = (spare!, soft);
        try { ApplyRows(); }
        finally { busy = false; }
        long t2 = Stopwatch.GetTimestamp();
        LastTimings = new(tCopy, tCommands, tPhysics, t1 - t0, tColumns, t2 - t1);
        return world.LastStatistics;
    }

    // A physics error inside the physics system arrives wrapped by the fast world (ECS_FAST_SYSTEM_FAILED): give it back.
    private static Exception Unwrap(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException) if (x is SoftPhysicsException p) return p;
        return e;
    }

    // Rows after an accepted tick, in queue order. Nothing here can fail: entities, capacity and values were checked.
    private void ApplyRows()
    {
        var b = bodies;
        for (int i = 0; i < pendingCount; i++)
        {
            ref var c = ref pending[i];
            if (c.Kind == Kind.Destroy) { world.Destroy(c.Entity); destroyMark[c.Entity.Slot] = 0; }
            else if (c.Kind == Kind.CreateBody)
            {
                var e = world.Create(b.Table);
                soft.ReadBody(soft.IndexOf(c.Id), out var pose, out var v);
                world.Set(e, b.Body, (int)c.Id);
                world.Set(e, b.PositionX, pose.Position.X); world.Set(e, b.PositionY, pose.Position.Y); world.Set(e, b.PositionZ, pose.Position.Z);
                world.Set(e, b.RotationX, pose.Rotation.X); world.Set(e, b.RotationY, pose.Rotation.Y); world.Set(e, b.RotationZ, pose.Rotation.Z); world.Set(e, b.RotationW, pose.Rotation.W);
                world.Set(e, b.LinearX, v.Linear.X); world.Set(e, b.LinearY, v.Linear.Y); world.Set(e, b.LinearZ, v.Linear.Z);
                world.Set(e, b.AngularX, v.Angular.X); world.Set(e, b.AngularY, v.Angular.Y); world.Set(e, b.AngularZ, v.Angular.Z);
                for (int k = c.ValueStart; k < c.ValueStart + c.ValueCount; k++)
                {
                    int col = valueColumn[k];
                    if (col < 0) world.Set(e, new FastColumn<float>(b.Table.Index, -1 - col), BitConverter.Int32BitsToSingle(valueBits[k]));
                    else world.Set(e, new FastColumn<int>(b.Table.Index, col), valueBits[k]);
                }
            }
        }
        pendingCount = 0; valueCount = 0; createIdCount = 0; destroyIdCount = 0;
    }

    // The physics system's single-thread part: the copy, the commands, the forces, the step.
    private void RunPhysics(in FastSystemContext context)
    {
        long t = Stopwatch.GetTimestamp();
        SoftWorld p;
        if (spare is null) { p = soft.Fork(); p.Scheduler = soft.Scheduler; }
        else { p = spare; p.CopyStateFrom(soft); }
        spare = p;
        long t1 = Stopwatch.GetTimestamp();
        removeCount = 0;
        for (int i = 0; i < pendingCount; i++)
        {
            ref var c = ref pending[i];
            if (c.Kind != Kind.Destroy) Flush(p);
            switch (c.Kind)
            {
                case Kind.CreateBody: p.AddBody(c.Definition, c.State); break;
                case Kind.Destroy:
                    if (removeCount == removeBatch.Length) Array.Resize(ref removeBatch, removeCount * 2);
                    removeBatch[removeCount++] = c.Id;
                    break;
                case Kind.SetVelocity: p.SetVelocity(c.Id, c.Velocity); break;
                case Kind.Impulse:
                    if (c.HasPoint) p.ApplyImpulseAtPoint(c.Id, c.Impulse, c.Point); else p.ApplyLinearImpulse(c.Id, c.Impulse);
                    break;
                case Kind.Wake: p.WakeBody(c.Id); break;
            }
        }
        Flush(p);
        if (bodies.HasForces)
        {
            var ids = context.Read(bodies.Body);
            ReadOnlySpan<float> fx = context.Read(bodies.ForceX!.Value), fy = context.Read(bodies.ForceY!.Value), fz = context.Read(bodies.ForceZ!.Value);
            for (int r = 0; r < ids.Length; r++)
            {
                if (fx[r] == 0f && fy[r] == 0f && fz[r] == 0f) continue;
                int i = p.IndexOf((uint)ids[r]);
                if (i < 0) continue;   // removed this tick
                p.ApplyForce((uint)ids[r], new SoftVector3(fx[r], fy[r], fz[r]));
            }
        }
        long t2 = Stopwatch.GetTimestamp();
        p.Step();
        long t3 = Stopwatch.GetTimestamp();
        tCopy = t1 - t; tCommands = t2 - t1; tPhysics = t3 - t2; tColumns = 0;
        stepped = true;
    }

    private void Flush(SoftWorld p)
    {
        if (removeCount == 0) return;
        p.RemoveBodies(removeBatch.AsSpan(0, removeCount));
        removeCount = 0;
    }

    // One chunk of the physics system: the rows' pose and velocity after the tick. A row whose body was removed this
    // tick keeps its values (the row goes after the tick).
    private void WriteRows(in FastChunk chunk)
    {
        var p = spare!;
        var b = bodies;
        var ids = chunk.Read(b.Body);
        Span<float> px = chunk.Write(b.PositionX), py = chunk.Write(b.PositionY), pz = chunk.Write(b.PositionZ);
        Span<float> qx = chunk.Write(b.RotationX), qy = chunk.Write(b.RotationY), qz = chunk.Write(b.RotationZ), qw = chunk.Write(b.RotationW);
        Span<float> vx = chunk.Write(b.LinearX), vy = chunk.Write(b.LinearY), vz = chunk.Write(b.LinearZ);
        Span<float> wx = chunk.Write(b.AngularX), wy = chunk.Write(b.AngularY), wz = chunk.Write(b.AngularZ);
        for (int k = 0; k < chunk.Count; k++)
        {
            int r = chunk.Start + k;
            uint id = (uint)ids[r];
            int i = p.IndexOf(id);
            if (i < 0)
            {
                if (Find(destroyIds, destroyIdCount, id) >= 0) continue;
                throw new SoftPhysicsException("SOFT_FAST_ROWS", $"row {r} holds body id {id}, which has no body (soft.body is set by the session only).");
            }
            p.ReadBody(i, out var pose, out var v);
            px[k] = pose.Position.X; py[k] = pose.Position.Y; pz[k] = pose.Position.Z;
            qx[k] = pose.Rotation.X; qy[k] = pose.Rotation.Y; qz[k] = pose.Rotation.Z; qw[k] = pose.Rotation.W;
            vx[k] = v.Linear.X; vy[k] = v.Linear.Y; vz[k] = v.Linear.Z;
            wx[k] = v.Angular.X; wy[k] = v.Angular.Y; wz[k] = v.Angular.Z;
        }
    }

    private sealed class PhysicsSystem(SoftFastBodies bodies) : IFastSystem
    {
        public SoftFastSession? Session;
        public void Prepare(in FastSystemContext context) => (Session ?? throw new SoftPhysicsException("SOFT_FAST_INTERNAL", $"the physics system of '{bodies.Table.Index}' has no session")).RunPhysics(context);
        public void Run(in FastChunk chunk) => Session!.WriteRows(chunk);
    }

    // ------------------------------------------------------------------ save

    /// <summary>The whole state between ticks with no queued commands: magic SOFTFST1, SHA-256 of the contract id, the
    /// fast world's Save (ECSFAST1, with its declaration fingerprint) and the physics Save (PHYSOFT1), each with its
    /// length. Load of these bytes into a session of the same declaration continues with the same bits.</summary>
    public byte[] Save()
    {
        Outside();
        if (pendingCount != 0) throw new SoftPhysicsException("SOFT_SESSION_PENDING", "save between ticks with no queued commands (ClearPending or Step first).");
        byte[] fast = world.Save(), phys = soft.Save();
        var bytes = new byte[8 + 32 + 4 + fast.Length + 4 + phys.Length];
        Magic.CopyTo(bytes);
        SHA256.HashData(Encoding.UTF8.GetBytes(ContractId)).CopyTo(bytes, 8);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), fast.Length);
        fast.CopyTo(bytes, 44);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(44 + fast.Length), phys.Length);
        phys.CopyTo(bytes, 48 + fast.Length);
        return bytes;
    }

    /// <summary>Replaces the state with a <see cref="Save"/> of a session of the same declaration. Every check runs
    /// before anything changes; the queue must be empty.</summary>
    public void Load(ReadOnlySpan<byte> data)
    {
        Outside();
        if (pendingCount != 0) throw new SoftPhysicsException("SOFT_SESSION_PENDING", "load with no queued commands (ClearPending first).");
        if (data.Length < 48 || !data[..8].SequenceEqual(Magic)) throw new SoftPhysicsException("SOFT_SESSION_SAVE_MAGIC", "not a SoftFastSession save (expected SOFTFST1).");
        if (!data.Slice(8, 32).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(ContractId))))
            throw new SoftPhysicsException("SOFT_SAVE_CONTRACT", $"the session save was written under another contract; this build reads '{ContractId}'.");
        int fastLength = BinaryPrimitives.ReadInt32LittleEndian(data[40..]);
        if (fastLength < 0 || 48L + fastLength > data.Length) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", "the fast ECS part does not fit.");
        int physLength = BinaryPrimitives.ReadInt32LittleEndian(data[(44 + fastLength)..]);
        if (physLength < 0 || 48L + fastLength + physLength != data.Length) throw new SoftPhysicsException("SOFT_SAVE_TRUNCATED", "the SoftStep part does not fit.");
        var fast = data.Slice(44, fastLength);
        var loaded = SoftWorld.Load(data.Slice(48 + fastLength, physLength));
        // The fast save's tick (after magic, contract and fingerprint) must be the physics tick.
        int at = 8 + 2 + (fast.Length >= 10 ? BinaryPrimitives.ReadUInt16LittleEndian(fast[8..]) : 0) + 32;
        if (fast.Length < at + 8 || BinaryPrimitives.ReadInt64LittleEndian(fast[at..]) != loaded.Tick)
            throw new SoftPhysicsException("SOFT_SAVE_INVALID", "the fast ECS tick and the physics tick differ.");
        byte[] old = world.Save();
        world.Load(fast);   // checks everything before it changes (ECS_FAST_SAVE_*)
        if (world.Count(bodies.Table) != loaded.BodyCount)
        {
            int rows = world.Count(bodies.Table);
            world.Load(old);
            throw new SoftPhysicsException("SOFT_SAVE_INVALID", $"{rows} body rows for {loaded.BodyCount} bodies.");
        }
        loaded.Scheduler = soft.Scheduler;
        soft = loaded; spare = null;
    }

    private void Outside()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (busy) throw new SoftPhysicsException("SOFT_SESSION_BUSY", "the session is inside Step.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        world.Dispose();
    }
}
