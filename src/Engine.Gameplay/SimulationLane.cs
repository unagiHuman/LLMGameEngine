using System.Runtime.ExceptionServices;

namespace Engine.Gameplay;

/// <summary>One simulation owner and one background solver. Submit transfers the input to the
/// solver until the owner takes its result. A completed but unread step still occupies the lane.
/// The solver and its cleanup always run on the same thread, including on NativeAOT.</summary>
public sealed class SimulationLane<TInput, TResult> : IDisposable
{
    private enum Phase { Idle, Queued, Running, Ready }
    private readonly object gate = new();
    private readonly Func<TInput, TResult> step;
    private readonly Action? cleanup;
    private readonly Thread worker;
    private Phase phase;
    private bool stopping;
    private ExceptionDispatchInfo? failure;
    private TInput input = default!;
    private TResult result = default!;

    public SimulationLane(Func<TInput, TResult> step, Action? cleanup = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        this.step = step;
        this.cleanup = cleanup;
        worker = new Thread(Run) { Name = "Simulation", IsBackground = true };
        worker.Start();
    }

    /// <summary>False leaves ownership with the caller. Never replaces an older step.</summary>
    public bool TrySubmit(TInput value)
    {
        lock (gate)
        {
            Check();
            if (phase != Phase.Idle) return false;
            input = value;
            phase = Phase.Queued;
            Monitor.PulseAll(gate);
            return true;
        }
    }

    /// <summary>Poll once at the frame boundary. False means keep the last snapshot.</summary>
    public bool TryTake(out TResult value)
    {
        lock (gate)
        {
            Check();
            if (phase != Phase.Ready) { value = default!; return false; }
            value = result;
            result = default!;
            phase = Phase.Idle;
            return true;
        }
    }

    /// <summary>Barrier for a solver that updates shared state in place. Consumes any outstanding result.</summary>
    public void Wait()
    {
        lock (gate)
        {
            while (!stopping && phase is Phase.Queued or Phase.Running) Monitor.Wait(gate);
            Check();
            result = default!;
            phase = Phase.Idle;
        }
    }

    private void Check()
    {
        failure?.Throw();
        ObjectDisposedException.ThrowIf(stopping, this);
    }

    private void Run()
    {
        try
        {
            while (true)
            {
                TInput work;
                lock (gate)
                {
                    while (!stopping && phase != Phase.Queued) Monitor.Wait(gate);
                    if (stopping && phase != Phase.Queued) return;
                    work = input;
                    input = default!;
                    phase = Phase.Running;
                }
                var finished = step(work);
                lock (gate)
                {
                    if (stopping) return;
                    result = finished;
                    phase = Phase.Ready;
                    Monitor.PulseAll(gate);
                }
            }
        }
        catch (Exception error) { Fail(error); }
        finally
        {
            try { cleanup?.Invoke(); }
            catch (Exception error) { Fail(error); }
        }
    }

    private void Fail(Exception error)
    {
        lock (gate)
        {
            failure ??= ExceptionDispatchInfo.Capture(error);
            stopping = true;
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Retire a snapshot-only solver without blocking the page. Accepted work finishes privately.</summary>
    public void Stop()
    {
        lock (gate)
        {
            stopping = true;
            result = default!;
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Join before releasing any shared state. The caller must first release any draw barrier.</summary>
    public void Dispose()
    {
        Stop();
        if (Thread.CurrentThread != worker) worker.Join();
        failure?.Throw();
    }
}
