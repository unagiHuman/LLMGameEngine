namespace Engine.Core.Jobs;

/// <summary>A submitted run. Completion can be observed repeatedly without rerunning its jobs.</summary>
public sealed class JobCompletion
{
    private readonly JobScheduler _scheduler;
    private readonly JobScheduler.Run _run;

    internal JobCompletion(JobScheduler scheduler, JobScheduler.Run run)
    {
        _scheduler = scheduler;
        _run = run;
    }

    /// <summary>
    /// Waits for every executing or independent job, then reports the lowest failed job index.
    /// Failed dependencies skip their descendants. Callbacks are released before this returns.
    /// </summary>
    public void Complete() => _scheduler.Complete(_run);
}

public sealed class JobExecutionException : Exception
{
    public int JobIndex { get; }

    internal JobExecutionException(int jobIndex, Exception innerException)
        : base($"Job {jobIndex} failed; all independent work has been drained.", innerException)
        => JobIndex = jobIndex;
}
