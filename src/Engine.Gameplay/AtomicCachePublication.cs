using System.Diagnostics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Gameplay.Probe")]

namespace Engine.Gameplay;

internal sealed record CachePublishAttempt(int Attempt, int HResult, long Started, long Completed, long Frequency, string Status);

/// <summary>Publish the completed directory atomically. A transient Windows sharing refusal never exposes partial bytes.</summary>
internal static class AtomicCachePublication
{
    internal const int MaximumAttempts = 6;

    internal static void Publish(string temporary, string destination, List<CachePublishAttempt> attempts)
    {
        for (int attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                Directory.Move(temporary, destination);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                int win32 = error.HResult & 0xffff;
                bool transient = OperatingSystem.IsWindows() &&
                    (error.HResult & unchecked((int)0xffff0000)) == unchecked((int)0x80070000) &&
                    win32 is 5 or 32 or 33;
                string status = transient ? (attempt == MaximumAttempts ? "exhausted" : "retry") : "rejected";
                var observation = new CachePublishAttempt(attempt, error.HResult, started, Stopwatch.GetTimestamp(), Stopwatch.Frequency, status);
                lock (attempts) attempts.Add(observation);
                Trace(observation);
                if (!transient) throw;
                if (attempt == MaximumAttempts) throw new GameException("CACHE_PUBLISH_FAILED");
                // Requested retry sleeps total 775 ms; actual clocks also include OS scheduling and Move.
                // Reuse the same completed bytes and never cook again.
                Thread.Sleep(25 << (attempt - 1));
                continue;
            }
            var published = new CachePublishAttempt(attempt, 0, started, Stopwatch.GetTimestamp(), Stopwatch.Frequency, "published");
            lock (attempts) attempts.Add(published);
            if (attempt > 1) Trace(published);
            return;
        }
        throw new GameException("CACHE_PUBLISH_FAILED");
    }

    private static void Trace(CachePublishAttempt attempt) => Console.Error.WriteLine(
        $"CACHE_PUBLISH attempt={attempt.Attempt} hresult=0x{attempt.HResult:x8} started={attempt.Started} completed={attempt.Completed} frequency={attempt.Frequency} status={attempt.Status}");
}
