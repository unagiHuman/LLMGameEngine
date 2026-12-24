namespace MeatVolumePrototype;

/// <summary>
/// A few threads that stay awake during one step of the meat. A step hands out over a hundred tiny batches of work;
/// waking pool threads for each of them costs more than the work. Which thread takes a batch never changes the result.
/// </summary>
internal static class Team
{
    private const int Helpers = 3; private static readonly SemaphoreSlim wake = new(0); private static readonly object turn = new(); private static bool started;
    private static volatile bool open; private static volatile Action<int>? job; private static long ticket; private static int done;

    /// <summary>Runs work that calls <see cref="Each"/> many times. Only one caller has the team; another one works alone.</summary>
    public static void During(Action work)
    {
        if (Monitor.IsEntered(turn) || !Monitor.TryEnter(turn)) { work(); return; }
        try
        {
            if (!started) { started = true; for (int n = 0; n < Helpers; n++) new Thread(Help) { IsBackground = true, Name = "meat" }.Start(); }
            open = true; wake.Release(Helpers); work();
        }
        finally { open = false; Monitor.Exit(turn); }
    }

    /// <summary>Calls the work for 0 to count - 1, each once, and returns when all are finished. The work must not throw.</summary>
    public static void Each(int count, Action<int> work)
    {
        if (count < 2 || !open || !Monitor.IsEntered(turn)) { for (int n = 0; n < count; n++) work(n); return; }
        // The number of the round is part of the ticket, so a helper that wakes late cannot take a batch of a round that is over.
        job = work; Volatile.Write(ref done, 0); long round = (Volatile.Read(ref ticket) >> 32) + 1; Volatile.Write(ref ticket, round << 32 | (uint)count);
        while (Take()) { }
        var wait = new SpinWait(); while (Volatile.Read(ref done) < count) wait.SpinOnce(-1);
    }

    private static bool Take()
    {
        while (true)
        {
            long t = Volatile.Read(ref ticket); uint left = (uint)t; if (left == 0) return false; if (Interlocked.CompareExchange(ref ticket, t - 1, t) != t) continue;
            job!((int)left - 1); Interlocked.Increment(ref done); return true;
        }
    }

    private static void Help() { while (true) { wake.Wait(); var idle = new SpinWait(); while (open) if (Take()) idle = new(); else idle.SpinOnce(-1); } }
}
