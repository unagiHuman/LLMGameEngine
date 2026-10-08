using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

internal sealed record RenderThreadLaneObservation(int OwnerThreadId, int QueuedFrames, int ActiveFrames,
    int QueuedControls, int ActiveControls, bool Closing, bool Closed, string? TerminalFailure);

/// <summary>One permanent owner, bounded accepted work, and one FIFO for frames and controls.</summary>
internal sealed class RenderThreadLane<TResource> : IDisposable
{
    private abstract class Work(bool frame)
    {
        internal bool Frame { get; } = frame;
        internal abstract void Run(TResource resource);
        internal abstract void Complete();
        internal abstract void Fail(Exception error);
    }
    private sealed class Work<TResult>(bool frame, Func<TResource, TResult> action) : Work(frame)
    {
        private Func<TResource, TResult>? action = action;
        private TResult result = default!;
        internal readonly TaskCompletionSource<TResult> Source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal override void Run(TResource resource)
        {
            var execute = action!; action = null;
            result = execute(resource);
        }
        internal override void Complete() { Source.TrySetResult(result); result = default!; }
        internal override void Fail(Exception error) { action = null; result = default!; Source.TrySetException(error); }
    }
    private sealed class DeferredWork<TResult>(Action<TResource, RenderThreadDeferredCompletion<TResult>> action,
        RenderThreadDeferredCompletion<TResult> target) : Work(true)
    {
        private Action<TResource, RenderThreadDeferredCompletion<TResult>>? action = action;
        private RenderThreadDeferredCompletion<TResult>? target = target;
        internal override void Run(TResource resource)
        {
            var execute = action!; action = null; target!.BeginDispatch(); execute(resource, target);
        }
        internal override void Complete() { target!.EndDispatch(); target = null; }
        internal override void Fail(Exception error) { action = null; target!.FailDispatch(error); target = null; }
    }
    private readonly object gate = new();
    private readonly Queue<Work> queue = new();
    private readonly AutoResetEvent available = new(false);
    private readonly Func<TResource> factory;
    private readonly Action<TResource>? release;
    private readonly Func<Exception, bool>? terminalFailure;
    private readonly Action<TResource>? poll;
    private readonly Func<TResource,bool>? pending;
    private readonly int frameCapacity, controlCapacity;
    private readonly Thread thread;
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int ownerThreadId, queuedFrames, activeFrames, queuedControls, activeControls;
    private bool closing, closed, disposed;
    private Exception? failure;

    internal RenderThreadLane(Func<TResource> factory, Action<TResource>? dispose = null,
        Func<Exception, bool>? terminalFailure = null, int frameCapacity = 2, int controlCapacity = 32,
        string name = "Engine Render Thread", Action<TResource>? poll = null, Func<TResource,bool>? pending = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (frameCapacity is < 1 or > 3 || controlCapacity is < 1 or > 256)
            throw new RenderContractException("RENDER_THREAD_CAPACITY");
        this.factory = factory; release = dispose; this.terminalFailure = terminalFailure;
        this.poll=poll;this.pending=pending;
        this.frameCapacity = frameCapacity; this.controlCapacity = controlCapacity;
        thread = new Thread(Run) { IsBackground = true, Name = name };
        if (ExecutionContext.IsFlowSuppressed()) thread.Start();
        else using (ExecutionContext.SuppressFlow()) thread.Start();
    }
    internal int OwnerThreadId => Volatile.Read(ref ownerThreadId);
    internal Task Completion => completion.Task;
    internal RenderThreadLaneObservation Inspect()
    {
        lock (gate) return new(ownerThreadId, queuedFrames, activeFrames, queuedControls, activeControls,
            closing, closed, failure?.Message);
    }
    private void RequireCaller()
    {
        if (Environment.CurrentManagedThreadId == OwnerThreadId)
            throw new RenderContractException("RENDER_THREAD_REENTRANT");
    }
    private void RequireOpen()
    {
        if (failure is not null) throw new RenderContractException("RENDER_THREAD_TERMINAL: " + failure.Message);
        if (closing || closed) throw new RenderContractException("RENDER_THREAD_CLOSED");
    }
    internal bool TryEnqueueFrame<TResult>(Func<TResource, TResult> work, out Task<TResult>? result)
    {
        RequireCaller(); ArgumentNullException.ThrowIfNull(work);
        lock (gate)
        {
            if (failure is not null || closing || closed) { result = null; return false; }
            if (queuedFrames + activeFrames >= frameCapacity) { result = null; return false; }
            var accepted = new Work<TResult>(true, work); queue.Enqueue(accepted); queuedFrames++;
            result = accepted.Source.Task; available.Set(); return true;
        }
    }
    internal Task<TResult> EnqueueControl<TResult>(Func<TResource, TResult> work)
    {
        RequireCaller(); ArgumentNullException.ThrowIfNull(work);
        lock (gate)
        {
            RequireOpen();
            if (queuedControls + activeControls >= controlCapacity)
                throw new RenderContractException("RENDER_THREAD_CONTROL_CAPACITY");
            var accepted = new Work<TResult>(false, work); queue.Enqueue(accepted); queuedControls++;
            available.Set(); return accepted.Source.Task;
        }
    }
    internal bool TryEnqueueDeferredFrame<TResult>(Action<TResource, RenderThreadDeferredCompletion<TResult>> work,
        RenderThreadDeferredCompletion<TResult> target)
    {
        RequireCaller(); ArgumentNullException.ThrowIfNull(work); ArgumentNullException.ThrowIfNull(target);
        lock (gate)
        {
            if (failure is not null || closing || closed || queuedFrames + activeFrames >= frameCapacity) return false;
            queue.Enqueue(new DeferredWork<TResult>(work, target)); queuedFrames++;
            available.Set(); return true;
        }
    }
    internal Task BarrierAsync() => EnqueueControl(_ => true);
    /// <summary>Close has its own admission slot; all accepted commands execute before resource release.</summary>
    internal Task CloseAsync()
    {
        RequireCaller();
        lock (gate) { if (!closing) { closing = true; available.Set(); } return completion.Task; }
    }
    private void FailPending(Exception error)
    {
        lock (gate)
        {
            failure ??= error; closing = true;
            while (queue.TryDequeue(out var waiting)) waiting.Fail(error);
            queuedFrames = queuedControls = 0;
        }
    }
    private void Run()
    {
        Volatile.Write(ref ownerThreadId, Environment.CurrentManagedThreadId);
        TResource resource = default!; bool created = false; Exception? terminal = null;
        try
        {
            resource = factory(); created = true;
            for (;;)
            {
                Work? work;
                lock (gate)
                {
                    if (!queue.TryDequeue(out work)) { if (closing) break; }
                    else if (work.Frame) { queuedFrames--; activeFrames++; }
                    else { queuedControls--; activeControls++; }
                }
                if (work is null) { poll?.Invoke(resource);available.WaitOne(pending?.Invoke(resource)==true?1:Timeout.Infinite);continue; }
                Exception? commandFailure = null;
                try { work.Run(resource); }
                catch (Exception error)
                {
                    commandFailure = error;
                    if (terminalFailure?.Invoke(error) == true) { terminal = error; FailPending(error); }
                }
                finally
                {
                    lock (gate) { if (work.Frame) activeFrames--; else activeControls--; }
                    // A completed ticket also releases its admission slot. RunContinuationsAsynchronously
                    // prevents the caller's continuation from executing inline on this owner.
                    if (commandFailure is null) work.Complete(); else work.Fail(commandFailure);
                }
                if (terminal is not null) break;
            }
        }
        catch (Exception error) { terminal = error; FailPending(error); }
        finally
        {
            if (created)
            {
                try { release?.Invoke(resource); }
                catch (Exception error) { terminal ??= error; FailPending(error); }
            }
            lock (gate) { closed = closing = true; failure ??= terminal; }
            if (terminal is null) completion.TrySetResult(); else completion.TrySetException(terminal);
        }
    }
    public void Dispose()
    {
        RequireCaller();
        lock (gate) { if (disposed) return; disposed = true; }
        try { CloseAsync().GetAwaiter().GetResult(); }
        finally
        {
            if (!thread.Join(TimeSpan.FromSeconds(30))) throw new TimeoutException("RENDER_THREAD_JOIN_TIMEOUT");
            available.Dispose();
        }
    }
}
