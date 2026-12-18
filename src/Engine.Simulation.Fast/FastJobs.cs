namespace Engine.Simulation.Fast;

/// <summary>
/// The worker threads of one world: threads - 1 dedicated threads plus the calling thread take chunk numbers from one
/// counter. Which thread runs a chunk does not matter: a chunk writes only its own rows and its own per-chunk slots, and
/// everything that combines chunks (commands, clamp counts, a system's Finish) does so in chunk order afterwards. So the
/// result has the same bits for every thread count and every schedule (spec/ecs-fast-path-v1.md section 4).
/// No allocation per run.
/// </summary>
internal sealed class FastJobs : IDisposable
{
    // Kernel events, not ManualResetEventSlim: the slim event's managed lock, when contended under NativeAOT, creates its
    // wait object lazily on the first contention that blocks (56 B, seen once in about 1000 ticks). A kernel event's
    // Set/WaitOne allocate nothing. One Set per run on each side, so auto-reset events keep the count exact.
    private readonly Thread[] workers;
    private readonly AutoResetEvent[] go;
    private readonly AutoResetEvent done = new(false);
    private FastWorld? world;
    private int system, chunkCount, nextChunk, pending;
    private volatile bool stopping;
    private Exception? crash;
    // Managed bytes each worker allocated while it ran chunks (its own slot: no shared counter on the hot path). Read by
    // FastWorld.WorkerAllocatedBytes for --stats; GetAllocatedBytesForCurrentThread is exact and allocates nothing.
    private readonly long[] allocated;

    public FastJobs(int threads)
    {
        Threads = threads;
        workers = new Thread[threads - 1];
        go = new AutoResetEvent[threads - 1];
        allocated = new long[(threads - 1) * 8];   // one cache line (8 longs) per worker
        for (int i = 0; i < workers.Length; i++)
        {
            go[i] = new AutoResetEvent(false);
            int index = i;
            workers[i] = new Thread(() => Loop(index)) { IsBackground = true, Name = "fast-ecs-" + (index + 1) };
            workers[i].Start();
        }
    }

    public int Threads { get; }

    /// <summary>Managed bytes the worker threads (not the calling thread) allocated while running chunks.</summary>
    public long AllocatedBytes
    {
        get { long n = 0; for (int i = 0; i < workers.Length; i++) n += Volatile.Read(ref allocated[i * 8]); return n; }
    }

    public void Run(FastWorld w, int sys, int chunks)
    {
        if (workers.Length == 0 || chunks <= 1)
        {
            for (int i = 0; i < chunks; i++) w.RunChunk(sys, i);
            return;
        }
        world = w; system = sys; chunkCount = chunks; nextChunk = 0;
        pending = workers.Length;
        for (int i = 0; i < go.Length; i++) go[i].Set();
        try { Work(); }
        finally { done.WaitOne(); world = null; }
        var e = Interlocked.Exchange(ref crash, null);
        if (e is not null) throw new InvalidOperationException("fast ECS worker failed outside a system", e);
    }

    private void Work()
    {
        var w = world!;
        int sys = system, n = chunkCount;
        for (int i = Interlocked.Increment(ref nextChunk) - 1; i < n; i = Interlocked.Increment(ref nextChunk) - 1) w.RunChunk(sys, i);
    }

    private void Loop(int index)
    {
        var signal = go[index];
        while (true)
        {
            signal.WaitOne();
            if (stopping) return;
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            try { Work(); }
            catch (Exception e) { Interlocked.CompareExchange(ref crash, e, null); }
            finally
            {
                Volatile.Write(ref allocated[index * 8], allocated[index * 8] + GC.GetAllocatedBytesForCurrentThread() - a0);
                if (Interlocked.Decrement(ref pending) == 0) done.Set();
            }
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
