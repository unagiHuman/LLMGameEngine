using System.Diagnostics;

namespace Engine.Rendering.PipelineProbe;

internal enum LiveCompletionReady { RequiredReady, RenderReady }

/// <summary>
/// A Main-owned, bounded synchronous wait over a required reply and at most the
/// current render FIFO head. It does not submit work, settle a Task, or release a
/// GPU slot. The caller pumps its existing queue when RenderReady is returned.
/// </summary>
internal sealed class LiveCompletionWait(bool legacy = false)
{
    private readonly bool _legacy = legacy;
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
    private readonly Task[] _tasks = new Task[2];
    private long _calls, _blockingWaits, _requiredReady, _renderReady, _timeouts;

    internal string Mode { get; } = legacy ? "blocking-reply-wait" : "pump-render-while-reply-wait";

    // One deadline covers every pump performed during one required-reply wait.
    // Do not issue a new deadline whenever a render becomes ready.
    internal static long Deadline(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        long ticks = checked((long)Math.Ceiling(timeout.TotalSeconds * Stopwatch.Frequency));
        return checked(Stopwatch.GetTimestamp() + ticks);
    }

    internal LiveCompletionReady WaitForEither(Task required, Task? renderHead, long absoluteDeadlineTicks)
    {
        AssertOwner(); ArgumentNullException.ThrowIfNull(required); _calls++;
        try
        {
            // Faulted and cancelled Tasks are ready too. Actual outcome retrieval
            // remains with GetAwaiter().GetResult(), preserving the original type.
            if (required.IsCompleted) return Required();
            if (!_legacy && renderHead is { IsCompleted: true })
            {
                _ = RemainingMilliseconds(absoluteDeadlineTicks);
                return Render();
            }

            int remaining = RemainingMilliseconds(absoluteDeadlineTicks);
            _blockingWaits++;
            if (_legacy)
            {
                // Comparison policy retains the previous timeout Task path and
                // deliberately ignores render readiness while waiting for a reply.
                try { required.WaitAsync(TimeSpan.FromMilliseconds(remaining)).GetAwaiter().GetResult(); }
                catch (Exception) when (required.IsCompleted) { }
            }
            else if (renderHead is null || ReferenceEquals(required, renderHead))
            {
                try { _ = required.Wait(remaining); }
                catch (AggregateException) when (required.IsCompleted) { }
            }
            else
            {
                // Task.WaitAny's synchronous completion action can wake this
                // waiter without running arbitrary public continuations inline.
                // BCL wait bookkeeping may allocate; this is not a zero-allocation
                // claim. No per-frame WaitHandle, timer Task or polling loop is owned here.
                _tasks[0] = required; _tasks[1] = renderHead;
                _ = Task.WaitAny(_tasks, remaining);
            }

            // Required has priority when both become ready, so the caller can
            // consume exact Release and Pause/Close flags before a further pump.
            if (required.IsCompleted) return Required();
            if (!_legacy && renderHead is { IsCompleted: true })
            {
                _ = RemainingMilliseconds(absoluteDeadlineTicks);
                return Render();
            }
            throw new TimeoutException("LIVE_COMPLETION_WAIT_TIMEOUT");
        }
        catch (TimeoutException) { _timeouts++; throw; }
        finally
        {
            // The helper keeps no completed/faulted frame, module, or ALC reference.
            // BCL-internal wait registrations have their own completion/timeout cleanup.
            Array.Clear(_tasks);
        }
    }

    internal T WaitResult<T>(Task<T> task, long absoluteDeadlineTicks)
    {
        _ = WaitForEither(task, null, absoluteDeadlineTicks);
        return task.GetAwaiter().GetResult();
    }

    internal void WaitResult(Task task, long absoluteDeadlineTicks)
    {
        _ = WaitForEither(task, null, absoluteDeadlineTicks);
        task.GetAwaiter().GetResult();
    }

    internal LiveCompletionWaitObservation Inspect()
    {
        AssertOwner(); int retained = 0;
        foreach (var task in _tasks) if (task is not null) retained++;
        return new(_ownerThreadId, Mode, _calls, _blockingWaits, _requiredReady, _renderReady, _timeouts, retained);
    }

    private LiveCompletionReady Required() { _requiredReady++; return LiveCompletionReady.RequiredReady; }
    private LiveCompletionReady Render() { _renderReady++; return LiveCompletionReady.RenderReady; }
    private static int RemainingMilliseconds(long deadline)
    {
        long now = Stopwatch.GetTimestamp();
        if (deadline <= now) throw new TimeoutException("LIVE_COMPLETION_WAIT_TIMEOUT");
        long ticks = deadline - now;
        return (int)Math.Min(int.MaxValue, Math.Max(1, Math.Ceiling(ticks * 1000.0 / Stopwatch.Frequency)));
    }
    private void AssertOwner()
    {
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("LIVE_COMPLETION_WAIT_MAIN_AFFINITY");
    }
}

internal sealed record LiveCompletionWaitObservation(int OwnerThreadId, string Mode, long Calls,
    long BlockingWaits, long RequiredReady, long RenderReady, long Timeouts, int RetainedTasks);
