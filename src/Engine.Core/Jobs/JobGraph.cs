namespace Engine.Core.Jobs;

/// <summary>
/// Bounded dependency graph. Submission copies its declarations; callbacks must write private
/// outputs and leave publication in a fixed order to the caller after completion.
/// </summary>
public sealed class JobGraph
{
    public const int MaximumJobs = 1024;
    private readonly object _gate = new();
    private readonly List<JobDeclaration> _jobs = [];
    // Bumped by every Add / AddParallelFor: a kept run of an older version is not reused.
    private int _version;
    // The run state of the last ScheduleAndComplete of this graph, reused while the graph is unchanged (no allocation).
    private JobScheduler.Run? _keptRun;

    public int Count { get { lock (_gate) return _jobs.Count; } }

    public JobHandle Add(Action execute, params JobHandle[] dependencies)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(dependencies);
        lock (_gate)
        {
            EnsureCapacity(1);
            var indices = ValidateDependencies(dependencies);
            var index = _jobs.Count;
            _jobs.Add(new JobDeclaration(execute, indices));
            _version++;
            return new JobHandle(this, index);
        }
    }

    /// <summary>
    /// Adds fixed contiguous ranges, invoking <paramref name="execute"/> with (start, count).
    /// Returns a join dependency, including for an empty range. Batch size is explicit and does
    /// not change with worker count. No node is added when validation fails.
    /// </summary>
    public JobHandle AddParallelFor(int length, int batchSize, Action<int, int> execute, params JobHandle[] dependencies)
    {
        ArgumentNullException.ThrowIfNull(execute);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);
        var batchCount = length == 0 ? 0 : (length - 1) / batchSize + 1;
        lock (_gate)
        {
            // Use a long before adding the join so int.MaxValue inputs cannot overflow.
            if ((long)_jobs.Count + batchCount + 1 > MaximumJobs)
                throw new InvalidOperationException($"A job graph supports at most {MaximumJobs} nodes, including joins.");
            var indices = ValidateDependencies(dependencies);
            var batches = new int[batchCount];
            for (var batch = 0; batch < batchCount; batch++)
            {
                var start = batch * batchSize;
                var count = Math.Min(batchSize, length - start);
                batches[batch] = _jobs.Count;
                _jobs.Add(new JobDeclaration(() => execute(start, count), indices));
            }
            var join = _jobs.Count;
            _jobs.Add(new JobDeclaration(static () => { }, batchCount == 0 ? indices : batches));
            _version++;
            return new JobHandle(this, join);
        }
    }

    private void EnsureCapacity(int count)
    {
        if (_jobs.Count + count > MaximumJobs)
            throw new InvalidOperationException($"A job graph supports at most {MaximumJobs} nodes, including joins.");
    }

    private int[] ValidateDependencies(JobHandle[] dependencies)
    {
        if (dependencies.Length > MaximumJobs)
            throw new ArgumentException("Too many job dependencies.", nameof(dependencies));
        var indices = new int[dependencies.Length];
        for (var i = 0; i < dependencies.Length; i++)
        {
            var dependency = dependencies[i];
            if (!dependency.BelongsTo(this) || dependency.JobIndex < 0 || dependency.JobIndex >= _jobs.Count)
                throw new ArgumentException("Dependencies must be existing handles from this graph.", nameof(dependencies));
            indices[i] = dependency.JobIndex;
        }
        Array.Sort(indices);
        for (var i = 1; i < indices.Length; i++)
            if (indices[i - 1] == indices[i])
                throw new ArgumentException("A job dependency cannot occur twice.", nameof(dependencies));
        return indices;
    }

    internal JobDeclaration[] Snapshot()
    {
        lock (_gate)
            return _jobs.Select(job => new JobDeclaration(job.Execute, (int[])job.Dependencies.Clone())).ToArray();
    }

    /// <summary>The kept run of the current version, reset for a new submission, or a new run from a snapshot. The
    /// kept run is taken out (a second submission meanwhile, on any scheduler, makes its own).</summary>
    internal JobScheduler.Run TakeRun()
    {
        var kept = Interlocked.Exchange(ref _keptRun, null);
        lock (_gate)
        {
            if (kept is not null && kept.Version == _version) { kept.Reset(); return kept; }
            var run = new JobScheduler.Run(_jobs.Select(job => new JobDeclaration(job.Execute, (int[])job.Dependencies.Clone())).ToArray())
                { Version = _version };
            return run;
        }
    }

    /// <summary>Keeps a finished run for the next submission of this graph.</summary>
    internal void KeepRun(JobScheduler.Run run) => Volatile.Write(ref _keptRun, run);

    internal sealed record JobDeclaration(Action Execute, int[] Dependencies);
}
