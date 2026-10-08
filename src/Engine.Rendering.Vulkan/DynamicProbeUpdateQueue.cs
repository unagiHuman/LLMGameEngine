using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record DynamicProbeSchedulingPolicy(int Priority = 0, long MinimumIntervalTicks = 0);
public sealed record DynamicProbeQueueEntry(long Ticket, string ProbeId, int Priority, long EarliestTick,
    DynamicProbeUpdateStage Stage, long ReservedStagingPayloadBytes);
public sealed record DynamicProbeQueueObservation(long? Ticket, DynamicProbeUpdateObservation? Update,
    int QueuedJobs, long ReservedStagingPayloadBytes);

/// <summary>Author-thread scheduler. Owns accepted jobs until TakeCompleted/Remove/Dispose. One selected job consumes one whole frame budget.</summary>
public sealed class DynamicProbeUpdateQueue : IDisposable
{
    public const int MaximumProbeIdentities = 4096;
    private sealed record Entry(long Ticket, DynamicProbeUpdateJob Job, DynamicProbeSchedulingPolicy Policy, long EarliestTick)
    { public bool Started { get; set; } }
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly int maximumJobs;
    private readonly long maximumPayloadBytes;
    private readonly List<Entry> entries = [];
    private readonly Dictionary<string, long> lastStarts = new(StringComparer.Ordinal);
    private long nextTicket, reserved, lastTick = -1;
    private bool disposed;

    public DynamicProbeUpdateQueue(int maximumJobs = 4, long maximumStagingPayloadBytes = DynamicProbeUpdateJob.MaximumStagingPayloadBytes)
    {
        if (maximumJobs is < 1 or > 64 || maximumStagingPayloadBytes is < 0 or > DynamicProbeUpdateJob.MaximumStagingPayloadBytes)
            throw new RenderContractException("DYNAMIC_PROBE_QUEUE_BUDGET");
        this.maximumJobs = maximumJobs; maximumPayloadBytes = maximumStagingPayloadBytes;
    }
    public long Schedule(DynamicProbeUpdateJob job, int priority, long earliestTick)
        => Schedule(job, new DynamicProbeSchedulingPolicy(priority), earliestTick);
    public long Schedule(DynamicProbeUpdateJob job, DynamicProbeSchedulingPolicy policy, long earliestTick)
    {
        Own(); ArgumentNullException.ThrowIfNull(job); ArgumentNullException.ThrowIfNull(policy);
        if (earliestTick < 0 || policy.MinimumIntervalTicks < 0) throw new RenderContractException("DYNAMIC_PROBE_SCHEDULE");
        if (job.Inspect().Stage != DynamicProbeUpdateStage.Setup) throw new RenderContractException("DYNAMIC_PROBE_QUEUE_JOB_STARTED");
        if (entries.Any(e => e.Job.Id == job.Id)) throw new RenderContractException("DYNAMIC_PROBE_QUEUE_DUPLICATE");
        if (!lastStarts.ContainsKey(job.Id) && lastStarts.Count + entries.Count(e => !lastStarts.ContainsKey(e.Job.Id)) >= MaximumProbeIdentities)
            throw new RenderContractException("DYNAMIC_PROBE_QUEUE_ID_CAPACITY");
        if (entries.Count >= maximumJobs || job.ReservedStagingPayloadBytes > maximumPayloadBytes - reserved)
            throw new RenderContractException("DYNAMIC_PROBE_QUEUE_BUDGET");
        long ticket = checked(nextTicket + 1); var entry = new Entry(ticket, job, policy with { }, earliestTick); job.ClaimQueue(this);
        try { entries.Add(entry); } catch { job.ReleaseQueue(this); throw; }
        nextTicket = ticket; reserved += job.ReservedStagingPayloadBytes; return ticket;
    }
    public DynamicProbeQueueEntry[] Inspect()
    { Own(); return entries.Select(e => new DynamicProbeQueueEntry(e.Ticket, e.Job.Id, e.Policy.Priority, e.EarliestTick, e.Job.Stage, e.Job.ReservedStagingPayloadBytes)).ToArray(); }
    public DynamicProbeQueueObservation Advance(long tick, DynamicProbeFrameBudget budget, CancellationToken cancellation = default)
    {
        Own(); ArgumentNullException.ThrowIfNull(budget); budget.Validate();
        if (tick < 0 || tick < lastTick) throw new RenderContractException("DYNAMIC_PROBE_QUEUE_TICK");
        cancellation.ThrowIfCancellationRequested(); lastTick = tick;
        var entry = entries.Where(e => e.EarliestTick <= tick && e.Job.Stage is not (DynamicProbeUpdateStage.Ready or DynamicProbeUpdateStage.Canceled or DynamicProbeUpdateStage.Failed or DynamicProbeUpdateStage.Disposed)
            && (e.Started || !lastStarts.TryGetValue(e.Job.Id, out long started) || tick - started >= e.Policy.MinimumIntervalTicks))
            .OrderByDescending(e => e.Policy.Priority).ThenBy(e => e.Ticket).FirstOrDefault();
        if (entry is null) return new(null, null, entries.Count, reserved);
        var update = entry.Job.AdvanceQueued(budget, cancellation, this);
        if (!entry.Started && update.Stage != DynamicProbeUpdateStage.Setup)
        { entry.Started = true; lastStarts[entry.Job.Id] = tick; }
        return new(entry.Ticket, update, entries.Count, reserved);
    }
    public DynamicProbeUpdateResult TakeCompleted(long ticket)
    {
        Own(); var entry = Find(ticket); var result = entry.Job.CompleteQueued(this); Remove(ticket); return result;
    }
    public void Remove(long ticket)
    { Own(); var entry = Find(ticket); try { entry.Job.DisposeQueued(this); } finally { entries.Remove(entry); reserved -= entry.Job.ReservedStagingPayloadBytes; } }
    private Entry Find(long ticket) => entries.SingleOrDefault(e => e.Ticket == ticket) ?? throw new RenderContractException("DYNAMIC_PROBE_QUEUE_TICKET");
    public void Dispose()
    {
        CheckThread(); if (disposed) return;
        List<Exception>? errors = null;
        try { foreach (var entry in entries) try { entry.Job.DisposeQueued(this); } catch (Exception error) { (errors ??= []).Add(error); } }
        finally { entries.Clear(); lastStarts.Clear(); reserved = 0; disposed = true; }
        if (errors is not null) throw new AggregateException("DYNAMIC_PROBE_QUEUE_DISPOSE", errors);
    }
    private void CheckThread() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
    private void Own() { CheckThread(); ObjectDisposedException.ThrowIf(disposed, this); }
}
