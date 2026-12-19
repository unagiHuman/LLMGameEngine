using System.Runtime.CompilerServices;

namespace Engine.Core.Jobs;

/// <summary>
/// Reusable pool of dedicated workers, running one dependency graph at a time. Workers only
/// execute callbacks; callers control deterministic publication after <see cref="JobCompletion.Complete"/>.
/// </summary>
public sealed class JobScheduler : IDisposable
{
    public const int MaximumWorkers = 32;
    [ThreadStatic] private static JobScheduler? s_workerScheduler;
    private readonly object _gate = new();
    private readonly Thread[] _workers;
    private readonly bool _inline;
    private Run? _active;
    private bool _disposing;

    public int WorkerCount { get; }

    /// <summary>Runs the same dependency graph on the calling thread, without creating workers.</summary>
    public static JobScheduler CreateInline() => new();

    private JobScheduler()
    {
        _inline = true;
        _workers = [];
        // One execution lane on the caller; consumers use this count to partition work.
        // No worker Thread is allocated by this constructor.
        WorkerCount = 1;
    }

    public JobScheduler(int workerCount)
    {
        if (workerCount is < 1 or > MaximumWorkers)
            throw new ArgumentOutOfRangeException(nameof(workerCount), $"Worker count must be between 1 and {MaximumWorkers}.");
        WorkerCount = workerCount;
        _workers = new Thread[workerCount];
        var started = 0;
        try
        {
            for (var i = 0; i < workerCount; i++)
            {
                var worker = new Thread(WorkerLoop) { IsBackground = true, Name = $"Engine.JobWorker.{i}" };
                _workers[i] = worker;
                worker.Start();
                started++;
            }
        }
        catch
        {
            lock (_gate) { _disposing = true; Monitor.PulseAll(_gate); }
            for (var i = 0; i < started; i++) _workers[i].Join();
            throw;
        }
    }

    public JobCompletion Schedule(JobGraph graph)
    {
        RejectWorkerCall();
        ArgumentNullException.ThrowIfNull(graph);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (_active is not null)
                throw new InvalidOperationException("The scheduler already has an active graph. Complete it before submitting another.");
            var run = new Run(graph.Snapshot());
            var completion = new JobCompletion(this, run);
            Start(run);
            return completion;
        }
    }

    /// <summary>
    /// Runs <paramref name="graph"/> and waits for it: the same as <c>Schedule(graph).Complete()</c> (the same checks,
    /// order, failure report and exceptions), without allocating when the same graph object runs again unchanged. The
    /// graph keeps its copy of the declarations and the run state between calls (only until its next Add); the
    /// scheduler keeps nothing after it returns.
    /// </summary>
    public void ScheduleAndComplete(JobGraph graph)
    {
        RejectWorkerCall();
        ArgumentNullException.ThrowIfNull(graph);
        Run run;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (_active is not null)
                throw new InvalidOperationException("The scheduler already has an active graph. Complete it before submitting another.");
            run = graph.TakeRun();
            Start(run);
        }
        try { Complete(run); }
        finally { graph.KeepRun(run); }
    }

    // Under _gate, with no active run.
    private void Start(Run run)
    {
        if (run.Remaining == 0) run.Done = true;
        else if (_inline)
        {
            _active = run;
            s_workerScheduler = this;
            try
            {
                while (run.Ready.TryDequeue(out int index, out _))
                {
                    run.Status[index] = JobStatus.Running;
                    run.Finish(index, ExecuteJob(run, index));
                }
            }
            finally
            {
                run.ReleaseCallbacks();
                run.Done = true;
                _active = null;
                s_workerScheduler = null;
            }
        }
        else { _active = run; Monitor.PulseAll(_gate); }
    }

    internal void Complete(Run run)
    {
        RejectWorkerCall();
        Exception? failure;
        int failureIndex;
        lock (_gate)
        {
            while (!run.Done) Monitor.Wait(_gate);
            failure = run.Failure;
            failureIndex = run.FailureIndex;
        }
        if (failure is not null) throw new JobExecutionException(failureIndex, failure);
    }

    public void Dispose()
    {
        RejectWorkerCall();
        lock (_gate)
        {
            _disposing = true;
            while (_active is not null) Monitor.Wait(_gate);
            if (!_inline) Monitor.PulseAll(_gate);
        }
        // Multiple caller threads may dispose concurrently; each returns only after all workers exit.
        foreach (var worker in _workers) worker.Join();
    }

    private static void RejectWorkerCall()
    {
        if (s_workerScheduler is not null)
            throw new InvalidOperationException("Job workers cannot schedule, complete, or dispose a scheduler. Declare dependencies in the graph.");
    }

    private void WorkerLoop()
    {
        s_workerScheduler = this;
        try { while (ExecuteNextJob()) { } }
        finally { s_workerScheduler = null; }
    }

    // A completed iteration leaves its frame before the next idle wait, releasing run and exception locals.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool ExecuteNextJob()
    {
        Run run;
        int index;
        lock (_gate)
        {
            while (true)
            {
                if (_active is not null && _active.Ready.TryDequeue(out index, out _))
                {
                    run = _active;
                    run.Status[index] = JobStatus.Running;
                    break;
                }
                if (_disposing && _active is null) return false;
                Monitor.Wait(_gate);
            }
        }
        // Keep callback locals in a separate stack frame, so idle workers retain no delegate.
        var failure = ExecuteJob(run, index);
        lock (_gate)
        {
            run.Finish(index, failure);
            if (run.Remaining == 0)
            {
                run.ReleaseCallbacks();
                run.Done = true;
                _active = null;
            }
            Monitor.PulseAll(_gate);
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Exception? ExecuteJob(Run run, int index)
    {
        try { run.Callbacks[index]!(); return null; }
        catch (Exception exception) { return exception; }
    }

    internal enum JobStatus : byte { Pending, Running, Succeeded, Failed, Skipped }

    internal sealed class Run
    {
        private readonly JobGraph.JobDeclaration[] _declarations;
        internal int Version;   // JobGraph version of the declarations (ScheduleAndComplete reuse)
        internal readonly Action?[] Callbacks;
        internal readonly JobStatus[] Status;
        internal readonly PriorityQueue<int, int> Ready = new();
        private readonly int[] _pendingDependencies;
        private readonly bool[] _failedDependency;
        private readonly List<int>[] _dependents;
        private readonly Queue<int> _finished = new();
        internal int Remaining;
        internal bool Done;
        internal int FailureIndex = int.MaxValue;
        internal Exception? Failure;

        internal Run(JobGraph.JobDeclaration[] declarations)
        {
            _declarations = declarations;
            var count = declarations.Length;
            Callbacks = new Action?[count];
            Status = new JobStatus[count];
            _pendingDependencies = new int[count];
            _failedDependency = new bool[count];
            _dependents = new List<int>[count];
            Remaining = count;
            for (var i = 0; i < count; i++) _dependents[i] = [];
            for (var i = 0; i < count; i++)
            {
                Callbacks[i] = declarations[i].Execute;
                _pendingDependencies[i] = declarations[i].Dependencies.Length;
                foreach (var dependency in declarations[i].Dependencies) _dependents[dependency].Add(i);
                if (_pendingDependencies[i] == 0) Ready.Enqueue(i, i);
            }
        }

        /// <summary>The state of a new run of the same declarations (as the constructor leaves it; no allocation once
        /// the queues have grown).</summary>
        internal void Reset()
        {
            var count = _declarations.Length;
            Ready.Clear();
            _finished.Clear();
            for (var i = 0; i < count; i++)
            {
                Callbacks[i] = _declarations[i].Execute;
                Status[i] = JobStatus.Pending;
                _failedDependency[i] = false;
                _pendingDependencies[i] = _declarations[i].Dependencies.Length;
                if (_pendingDependencies[i] == 0) Ready.Enqueue(i, i);
            }
            Remaining = count;
            Done = false;
            FailureIndex = int.MaxValue;
            Failure = null;
        }

        internal void Finish(int index, Exception? failure)
        {
            Status[index] = failure is null ? JobStatus.Succeeded : JobStatus.Failed;
            if (failure is not null && index < FailureIndex) { FailureIndex = index; Failure = failure; }
            _finished.Enqueue(index);
            while (_finished.TryDequeue(out var finished))
            {
                Remaining--;
                foreach (var dependent in _dependents[finished])
                {
                    _failedDependency[dependent] |= Status[finished] is JobStatus.Failed or JobStatus.Skipped;
                    if (--_pendingDependencies[dependent] != 0) continue;
                    if (_failedDependency[dependent])
                    {
                        Status[dependent] = JobStatus.Skipped;
                        _finished.Enqueue(dependent);
                    }
                    else Ready.Enqueue(dependent, dependent);
                }
            }
        }

        internal void ReleaseCallbacks() => Array.Clear(Callbacks);
    }
}
