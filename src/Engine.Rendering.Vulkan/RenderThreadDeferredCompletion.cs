namespace Engine.Rendering.Vulkan;

// Engine-only publication sink. The owner can settle admission and publish the public task
// without a ThreadPool relay; user continuations still cannot run inline on that owner.
internal sealed class RenderThreadDeferredCompletion<TResult>(Action settled,
    Func<TResult, RenderFramePublicationObservation, TResult>? receipt = null)
{
    private readonly TaskCompletionSource<TResult> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action? settled = settled;
    private Func<TResult, RenderFramePublicationObservation, TResult>? receipt = receipt;
    private readonly object gate = new();
    private bool dispatching, requested, published;
    private TResult pendingResult = default!;
    private Exception? pendingError;
    internal Task<TResult> Task => source.Task;
    internal bool TrySetResult(TResult result)
    {
        lock (gate)
        {
            if (requested) return false;
            requested = true;
            if (dispatching) { pendingResult = result; return true; }
            published = true;
        }
        Publish(result, null); return true;
    }
    internal bool TrySetException(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        lock (gate)
        {
            if (requested) return false;
            requested = true;
            if (dispatching) { pendingError = error; return true; }
            published = true;
        }
        Publish(default!, error); return true;
    }
    internal void BeginDispatch()
    {
        lock (gate)
        {
            if (requested || dispatching) throw new InvalidOperationException("RENDER_THREAD_COMPLETION_DISPATCH");
            dispatching = true;
        }
    }
    // The lane releases activeFrames before this call. Even an immediately available GPU1
    // result therefore cannot wake the caller while its capacity-one dispatch is still active.
    internal void EndDispatch()
    {
        TResult result; Exception? error;
        lock (gate)
        {
            dispatching = false;
            if (!requested || published) return;
            published = true; result = pendingResult; error = pendingError;
            pendingResult = default!; pendingError = null;
        }
        Publish(result, error);
    }
    internal void FailDispatch(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        lock (gate)
        {
            if (published) return;
            // An exception after a synchronous success request overrides that unpublished result.
            dispatching = false; requested = published = true;
            pendingResult = default!; pendingError = null;
        }
        Publish(default!, error);
    }
    private void Publish(TResult result, Exception? error)
    {
        var release = Interlocked.Exchange(ref settled, null);
        var prepare = Interlocked.Exchange(ref receipt, null);
        try
        {
            long notification = prepare is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            release!();
            long admission = prepare is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            if (error is null) source.TrySetResult(prepare is null ? result : prepare(result,
                new(notification, admission, System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.Frequency)));
            else source.TrySetException(error);
        }
        catch (Exception settlementError) { source.TrySetException(settlementError); }
    }
}
