using Engine.Simulation.Fast;

namespace Engine.Js.Offload;

/// <summary>The body of a converted method's parallel loops: a chunk covers iterations
/// [start, start + count) of one loop. A chunk writes only its own iterations' elements and its own
/// per-chunk slots (sums are added up afterwards in chunk order).</summary>
public interface IOffloadChunks
{
    void RunChunk(int loop, int start, int count, int chunk);
}

/// <summary>One parallel loop of one converted method on one JS object: a Fast ECS world whose table has a row per
/// iteration and one system, the loop body. Chunks have a fixed size (<see cref="ChunkRows"/>), so the result is the
/// same for every thread count; the world runs on the process's shared <see cref="FastJobPool"/>. The data is not in
/// the table's columns but in the page's typed arrays (the rows are the iteration numbers): spec/js-ts-offload-v1.md.</summary>
public sealed class OffloadLoop : IFastSystem, IDisposable
{
    public const int ChunkRows = 256;
    private readonly int loop;
    private IOffloadChunks? body;
    private FastWorld? world;
    private int count = -1;

    public OffloadLoop(int loop) : this(loop, "loop " + loop) { }
    /// <param name="loop">The loop's number in its method.</param><param name="where">Its TypeScript file:line (the profile).</param>
    public OffloadLoop(int loop, string where)
    {
        this.loop = loop; Where = where;
        if (Profile) lock (All) All.Add(this);
    }

    // ---- --offload-profile on: per loop, the wall time of its runs and the summed time of its chunks (work); work far
    // above the one-thread time means the threads slow each other (shared cache lines, memory, hyper-threads).
    /// <summary>Profiling on (set before the page loads).</summary>
    public static bool Profile;
    /// <summary>Loops made while profiling.</summary>
    public static readonly List<OffloadLoop> All = [];
    public string Where { get; }
    public long Runs, ParallelRuns, Iterations, WallTicks, WorkTicks;

    /// <summary>Iterations of <c>for (i = lo; i &lt; hi; i++)</c> (0 when hi is NaN or not above lo).</summary>
    public static int Trip(int lo, double hi)
    {
        if (!(hi > lo)) return 0;
        double n = Math.Ceiling(hi - lo);
        return n >= int.MaxValue - (double)Math.Max(lo, 0) ? throw new OffloadException("JS_OFFLOAD_RANGE", $"a loop of {n} iterations") : (int)n;
    }

    /// <summary>Iterations of <c>for (i = lo; i &lt;= hi; i++)</c>.</summary>
    public static int TripInclusive(int lo, double hi)
    {
        if (!(hi >= lo)) return 0;
        double n = Math.Floor(hi - lo) + 1;
        return n >= int.MaxValue - (double)Math.Max(lo, 0) ? throw new OffloadException("JS_OFFLOAD_RANGE", $"a loop of {n} iterations") : (int)n;
    }

    /// <summary>A slot per chunk for a sum (resized only when the chunk count changes).</summary>
    public static void Slots(ref double[] slots, int iterations)
    {
        int n = Chunks(iterations);
        if (slots == null || slots.Length != n) slots = new double[n];
        else Array.Clear(slots);
    }

    /// <summary>Whether two typed arrays' memory does not overlap (two names for one buffer would make a parallel
    /// loop's writes meet its reads: it then runs in order on one thread).</summary>
    public static bool Apart(nint a, long aBytes, nint b, long bBytes) => aBytes == 0 || bBytes == 0 || a + aBytes <= b || b + bBytes <= a;

    /// <summary>The number of chunks for <paramref name="iterations"/> (the size of per-chunk sum slots).</summary>
    public static int Chunks(int iterations) => iterations <= 0 ? 0 : (iterations + ChunkRows - 1) / ChunkRows;

    /// <summary>Runs iterations [0, <paramref name="iterations"/>). <paramref name="parallel"/> false: the same chunks in
    /// order on this thread (a write whose index comes from another array was not a permutation this time).</summary>
    public void Run(int iterations, bool parallel, IOffloadChunks chunks)
    {
        if (iterations <= 0) return;
        body = chunks;
        long t0 = Profile ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (!parallel || OffloadRuntime.Pool.Threads == 1 || iterations <= ChunkRows)
        {
            for (int c = 0, s = 0; s < iterations; c++, s += ChunkRows) chunks.RunChunk(loop, s, Math.Min(ChunkRows, iterations - s), c);
            if (Profile) { long w = System.Diagnostics.Stopwatch.GetTimestamp() - t0; WallTicks += w; WorkTicks += w; Runs++; Iterations += iterations; }
            return;
        }
        if (world == null || count != iterations) Build(iterations);
        world!.Step();
        if (Profile) { WallTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; Runs++; ParallelRuns++; Iterations += iterations; }
    }

    private void Build(int iterations)
    {
        world?.Dispose();
        var b = new FastWorldBuilder();
        var t = b.Table("rows", iterations);
        t.Int("unused");
        b.System("loop", t.Handle, this, [], [], ChunkRows);
        world = b.Build(OffloadRuntime.Pool);
        for (int i = 0; i < iterations; i++) world.Create(t.Handle);
        count = iterations;
    }

    void IFastSystem.Run(in FastChunk chunk)
    {
        if (!Profile) { body!.RunChunk(loop, chunk.Start, chunk.Count, chunk.Index); return; }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        body!.RunChunk(loop, chunk.Start, chunk.Count, chunk.Index);
        Interlocked.Add(ref WorkTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
    }

    public void Dispose() { world?.Dispose(); world = null; }

    /// <summary>Whether <paramref name="index"/>[0..n) holds each of 0..n-1 once (then writes at a[index[k]] from
    /// different k never meet, and the loop can run in parallel). O(n), no allocation after the first call.</summary>
    public static unsafe bool IsPermutation(I32 index, int n)
    {
        if (n > index.N) return false;
        var seen = Seen(n);
        bool ok = true;
        for (int k = 0; k < n; k++)
        {
            int v = index.P[k];
            if ((uint)v >= (uint)n || seen[v]) { ok = false; break; }
            seen[v] = true;
        }
        Array.Clear(seen, 0, n);
        return ok;
    }

    [ThreadStatic] private static bool[]? seenBuffer;
    private static bool[] Seen(int n)
    {
        var s = seenBuffer;
        if (s == null || s.Length < n) seenBuffer = s = new bool[Math.Max(n, 1024)];
        return s;
    }
}
