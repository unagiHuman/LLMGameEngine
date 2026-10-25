using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record PreparedRendererRequest(DevelopmentPipelinePackage Package, ForwardFrameInput Frame, bool GpuPresentation = false);
public enum PreparedRendererSetStage { Preparing, Ready, Completed, Canceled, Failed }
public sealed record PreparedRendererRetirement(ForwardNativeResources Resources, ForwardReloadObservation Observation, SharedGpuProducerObservation Sharing);
public sealed record PreparedRendererSetup(int Index, RendererInitializationTiming[] Timings, DriverPipelineCacheObservation Cache)
{
    public double CreationMilliseconds { get; init; }
    public double ValidationMilliseconds { get; init; }
    public double FiniteReferenceMilliseconds { get; init; }
    public long FiniteReadbackBytes { get; init; }
    public bool FiniteReferenceMatched { get; init; }
    public string[] PassIds { get; init; } = [];
    public ColorHistoryState[] History { get; init; } = [];
}
public sealed record PreparedRendererSetObservation(PreparedRendererSetStage Stage, string? Code, bool Finished,
    double SetupAndValidationMilliseconds, double TeardownMilliseconds, ForwardNativeResources[] Teardowns)
{
    public string? FailureDetail { get; init; }
    public PreparedRendererRetirement[] Retirements { get; init; } = [];
    public PreparedRendererSetup[] Setups { get; init; } = [];
}

/// <summary>Up to two private GPU candidates on one background lane. Take does not retire the old owner; callers validate their final frame before CommitRetire.</summary>
public sealed partial class PreparedRendererSet : IDisposable
{
    private sealed class Entry { internal ForwardRenderer.IdleTransfer? Candidate; internal ForwardRenderer? Taken, Adopted; internal bool Resolved, Accepted; }
    private sealed class Preparation
    {
        internal OwnedRequest[]? Frozen;
        internal Func<CancellationToken, PreparedRendererRequest[]>? Factory;
        internal Func<CancellationToken, PreparedRendererDeclarationRequest[]>? DeclarationFactory;
        internal OwnedRequest[] Produce(int count, CancellationToken cancellation)
        {
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (Frozen is { } frozen) return frozen;
                OwnedRequest[] owned;
                if (Factory is { } factory)
                {
                    var requests = factory(cancellation); cancellation.ThrowIfCancellationRequested();
                    owned = FreezeRequests(requests, count, cancellation).Select(r => new OwnedRequest(r, null)).ToArray();
                }
                else
                {
                    var requests = DeclarationFactory!(cancellation); cancellation.ThrowIfCancellationRequested();
                    owned = FreezeDeclarations(requests, count, cancellation);
                }
                cancellation.ThrowIfCancellationRequested(); return owned;
            }
            finally { Clear(); }
        }
        internal void Clear() { Frozen = null; Factory = null; DeclarationFactory = null; }
    }
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly object gate = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly AutoResetEvent decision = new(false);
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Entry[] entries;
    private readonly List<ForwardRenderer.IdleTransfer> retiring = [];
    private readonly List<PreparedRendererRetirement> emergencyRetirements = [];
    private readonly List<ForwardRenderer> failedOwners = [];
    private PreparedRendererSetObservation observation = new(PreparedRendererSetStage.Preparing, null, false, 0, 0, []);
    private bool disposed, terminal, closing;
    private string? creatorFailure;
    public Task Completion => completion.Task;
    public bool Ready => Inspect().Stage == PreparedRendererSetStage.Ready;
    public PreparedRendererSetObservation Inspect() => Volatile.Read(ref observation);
    public PreparedRendererSet(PreparedRendererRequest[] requests, RenderBackgroundOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(requests); if (requests.Length is < 1 or > 2) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        options ??= new(); options.Validate();
        var frozen = FreezeRequests(requests, requests.Length, CancellationToken.None);
        entries = frozen.Select(_ => new Entry()).ToArray();
        Start(new() { Frozen = frozen.Select(r => new OwnedRequest(r, null)).ToArray() }, options);
    }
    /// <summary>Runs the request factory and private frame freezing on the existing single background lane.
    /// The invoking thread remains the Take/Accept/Retire owner. The factory must use private immutable inputs,
    /// return exactly candidateCount requests, and honor cancellation while performing its own CPU work.</summary>
    public PreparedRendererSet(int candidateCount, Func<CancellationToken, PreparedRendererRequest[]> requestFactory,
        RenderBackgroundOptions? options = null)
    {
        if (candidateCount is < 1 or > 2) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        ArgumentNullException.ThrowIfNull(requestFactory); options ??= new(); options.Validate();
        entries = Enumerable.Range(0, candidateCount).Select(_ => new Entry()).ToArray();
        Start(new() { Factory = requestFactory }, options);
    }
    private static PreparedRendererRequest[] FreezeRequests(PreparedRendererRequest[] requests, int count, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Length != count) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        var frozen = new PreparedRendererRequest[count];
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested(); var request = requests[i];
            ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Package); ArgumentNullException.ThrowIfNull(request.Frame);
            frozen[i] = request with { Frame = StaticDiffuseProbeBakeJob.CopySource(request.Frame) with { Ui = request.Frame.Ui.ToArray() } };
        }
        cancellation.ThrowIfCancellationRequested(); return frozen;
    }
    private void Start(Preparation preparation, RenderBackgroundOptions options)
    {
        RenderBackgroundLane? lane = null;
        try
        {
            var acquired = RenderBackgroundLane.Acquire(); lane = acquired;
            if (ExecutionContext.IsFlowSuppressed()) options.Start(() => Run(preparation, options, acquired), "Engine Renderer Candidates");
            else { using (ExecutionContext.SuppressFlow()) options.Start(() => Run(preparation, options, acquired), "Engine Renderer Candidates"); }
        }
        catch { preparation.Clear(); lane?.Dispose(); cancellation.Dispose(); decision.Dispose(); throw; }
    }
    public ForwardRenderer TakeCandidate(int index)
    {
        Own(); lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this); var entry = EntryAt(index);
            if (closing || terminal || cancellation.IsCancellationRequested || creatorFailure is not null) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_CLOSED");
            if (!Ready || entry.Candidate is null || entry.Taken is not null || entry.Resolved) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_PENDING_OR_CONSUMED");
            var renderer = entry.Candidate.Renderer; renderer.AdoptIdle(entry.Candidate); entry.Candidate = null; entry.Taken = renderer; return renderer;
        }
    }
    /// <summary>Move a ready unshared idle candidate directly to a permanent render owner.
    /// Successful admission transfers cleanup responsibility to the host, including adoption failures.</summary>
    public Task<RenderThreadRenderer> TakeRenderThreadCandidateAsync(int index, RenderThreadHost host,int gpuFramesInFlight=1)
    {
        Own(); ArgumentNullException.ThrowIfNull(host);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this); var entry = EntryAt(index);
            if (closing || terminal || cancellation.IsCancellationRequested || creatorFailure is not null)
                throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_CLOSED");
            if (!Ready || entry.Candidate is null || entry.Taken is not null || entry.Resolved)
                throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_PENDING_OR_CONSUMED");
            var admitted = host.AdoptIdleAsync(entry.Candidate,gpuFramesInFlight);
            entry.Candidate = null; entry.Resolved = entry.Accepted = true; decision.Set(); return admitted;
        }
    }
    /// <summary>Transfers the taken candidate permanently to its creator. The previous owner remains
    /// creator-owned until CommitRetire receives its consumer retirement acknowledgment. Dispose cannot reclaim the active candidate.</summary>
    public void AcceptCandidate(int index)
    {
        Own(); lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this); var entry=EntryAt(index);
            if(closing||terminal||cancellation.IsCancellationRequested||creatorFailure is not null)
                throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_CLOSED");
            if(entry.Taken is null||entry.Resolved)throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_PENDING_OR_CONSUMED");
            entry.Adopted=entry.Taken;entry.Taken=null;entry.Accepted=true;
        }
    }
    public void CommitRetire(int index, ForwardRenderer previous, Guid? retiredConsumerConnection = null)
    {
        Own(); ArgumentNullException.ThrowIfNull(previous); lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this); var entry = EntryAt(index);
            if (closing || terminal || cancellation.IsCancellationRequested || creatorFailure is not null) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_CLOSED");
            if ((entry.Taken is null && entry.Adopted is null) || entry.Resolved || ReferenceEquals(previous, entry.Taken) || ReferenceEquals(previous,entry.Adopted)) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_PENDING_OR_CONSUMED");
            var transfer = previous.DetachForRetirement(retiredConsumerConnection);
            retiring.Add(transfer); entry.Taken = null; entry.Adopted=null; entry.Resolved = entry.Accepted = true; decision.Set();
        }
    }
    public void RejectCandidate(int index, Guid? retiredConsumerConnection = null)
    {
        Own(); lock (gate)
        {
            var entry = EntryAt(index); if (entry.Resolved) return;
            if(entry.Adopted is not null){entry.Adopted=null;entry.Resolved=true;if(!terminal)decision.Set();return;}
            // Only a failed worker can close while the author owns a taken candidate.
            // Its owner must recover it locally; never detach into an already closed worker queue.
            if (closing || terminal)
            {
                if (entry.Taken is { } abandoned)
                {
                    abandoned.RequireRetirement(retiredConsumerConnection);
                    entry.Taken = null;
                    try { abandoned.Dispose(); }
                    catch { failedOwners.Add(abandoned); throw; }
                    finally
                    {
                        var receipt = new PreparedRendererRetirement(abandoned.Resources(), abandoned.DevelopmentObservation(), abandoned.SharedGpuProducerObservation());
                        emergencyRetirements.Add(receipt);
                        if (terminal) Volatile.Write(ref observation, observation with { Retirements = observation.Retirements.Append(receipt).ToArray(), Teardowns = observation.Teardowns.Append(receipt.Resources).ToArray() });
                    }
                }
                entry.Resolved = true; return;
            }
            if (entry.Taken is { } taken) { retiring.Add(taken.DetachForRetirement(retiredConsumerConnection)); entry.Taken = null; }
            else if (entry.Candidate is { } unused) { retiring.Add(unused); entry.Candidate = null; }
            entry.Resolved = true; if (!terminal) decision.Set();
        }
    }
    private Entry EntryAt(int index) => index >= 0 && index < entries.Length ? entries[index] : throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_INDEX");
    private void Run(Preparation preparation, RenderBackgroundOptions options, RenderBackgroundLane lane)
    {
        long start = Stopwatch.GetTimestamp(); double preparedMs = 0, teardownMs = 0;
        var receipts = new List<PreparedRendererRetirement>(); var setups = new List<PreparedRendererSetup>();
        ForwardRenderer? constructing = null; var stage = PreparedRendererSetStage.Failed; string? code = null; string? failureDetail = null;
        OwnedRequest[]? requests = null;
        bool cleanupFailed = false;
        void Retire(ForwardRenderer renderer)
        {
            long began = Stopwatch.GetTimestamp();
            try { renderer.Dispose(); }
            catch (Exception error) { cleanupFailed = true; code = "RENDER_BACKGROUND_TEARDOWN: " + error.GetType().Name; lock (gate) failedOwners.Add(renderer); }
            finally { teardownMs += Stopwatch.GetElapsedTime(began).TotalMilliseconds; receipts.Add(new(renderer.Resources(), renderer.DevelopmentObservation(), renderer.SharedGpuProducerObservation())); }
        }
        void RetireTransfer(ForwardRenderer.IdleTransfer item)
        {
            try { item.Renderer.AdoptIdle(item); Retire(item.Renderer); }
            catch (Exception error) { cleanupFailed = true; code = "RENDER_BACKGROUND_OWNER: " + error.GetType().Name; lock (gate) failedOwners.Add(item.Renderer); }
        }
        try
        {
            requests = preparation.Produce(entries.Length, cancellation.Token);
            for (int i = 0; i < requests.Length; i++)
            {
                cancellation.Token.ThrowIfCancellationRequested(); var request = requests[i];
                long creationStarted = Stopwatch.GetTimestamp();
                constructing = CreatePreparedRenderer(request, options);
                double creationMilliseconds = Stopwatch.GetElapsedTime(creationStarted).TotalMilliseconds;
                setups.Add(new(i, constructing.InitializationTimings(), constructing.DriverPipelineCacheObservation())
                    { CreationMilliseconds = creationMilliseconds });
                if (request.Declaration is { } declaration)
                {
                    setups[i] = ValidateDeclaration(constructing, declaration, setups[i], cancellation.Token, options, out var finiteFailure);
                    if (finiteFailure is not null) throw finiteFailure;
                }
                else
                {
                    var legacy = request.Legacy!;
                    PipelineCandidateValidation.Validate(constructing, legacy.Package.OwnedRuntimePaths().Effects,
                        legacy.Frame, out _, out _, cancellation.Token, options, captureColor: false);
                }
                var transfer = constructing.DetachUnsharedIdle(); constructing = null;
                lock (gate) { entries[i].Candidate = transfer; cancellation.Token.ThrowIfCancellationRequested(); }
                options.Yield(cancellation.Token);
            }
            Array.Clear(requests); requests = null;
            lock (gate)
            {
                cancellation.Token.ThrowIfCancellationRequested(); preparedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Volatile.Write(ref observation, new(PreparedRendererSetStage.Ready, null, false, preparedMs, 0, []) { Setups = setups.ToArray() });
            }
            while (true)
            {
                ForwardRenderer.IdleTransfer[] batch; bool allResolved;
                lock (gate) { batch = retiring.ToArray(); retiring.Clear(); allResolved = entries.All(e => e.Resolved); }
                foreach (var item in batch) RetireTransfer(item);
                if (cleanupFailed) throw new RenderContractException("RENDER_BACKGROUND_TEARDOWN_FAILED");
                if (allResolved) { stage = cancellation.IsCancellationRequested || entries.Any(e => !e.Accepted) ? PreparedRendererSetStage.Canceled : PreparedRendererSetStage.Completed; break; }
                cancellation.Token.ThrowIfCancellationRequested(); decision.WaitOne();
            }
        }
        catch (Exception error) { stage = error is OperationCanceledException ? PreparedRendererSetStage.Canceled : PreparedRendererSetStage.Failed; code = error is RenderContractException contract ? contract.Code : error.GetType().Name; failureDetail=error.Message; }
        finally
        {
            preparation.Clear(); if (requests is not null) Array.Clear(requests); requests = null;
            lock (gate)
            {
                closing = true;
                if (creatorFailure is not null) { stage = PreparedRendererSetStage.Failed; code = creatorFailure; }
                Volatile.Write(ref observation, observation with { Stage = stage, Code = code, FailureDetail=failureDetail });
            }
            try
            {
                if (constructing is not null) Retire(constructing);
                ForwardRenderer.IdleTransfer[] remaining;
                lock (gate)
                {
                    remaining = retiring.Concat(entries.Where(e => e.Candidate is not null).Select(e => e.Candidate!)).ToArray(); retiring.Clear();
                    foreach (var entry in entries) entry.Candidate = null;
                }
                foreach (var item in remaining) RetireTransfer(item);
            }
            catch (Exception error) { stage = PreparedRendererSetStage.Failed; code = "RENDER_BACKGROUND_TEARDOWN: " + error.GetType().Name; }
            if (cleanupFailed) stage = PreparedRendererSetStage.Failed;
            if (preparedMs == 0) preparedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds - teardownMs;
            lock (gate)
            {
                terminal = true; cancellation.Dispose(); decision.Dispose();
                if (creatorFailure is not null) { stage = PreparedRendererSetStage.Failed; code = creatorFailure; }
                var all = receipts.Concat(emergencyRetirements).ToArray();
                Volatile.Write(ref observation, new(stage, code, true, preparedMs, teardownMs, all.Select(r => r.Resources).ToArray())
                { Retirements = all, Setups = setups.ToArray(), FailureDetail=failureDetail });
            }
            lane.Dispose(); completion.SetResult();
        }
    }
    public void Dispose()
    {
        Own(); if (disposed) return;
        lock (gate)
        {
            Exception? failure = null;
            for (int i = 0; i < entries.Length; i++)
            {
                try { RejectCandidate(i); }
                catch (Exception error) { failure ??= error; }
            }
            if (!closing && !terminal) { cancellation.Cancel(); decision.Set(); }
            if (failure is not null)
            {
                creatorFailure ??= failure is RenderContractException contractFailure ? contractFailure.Code : failure.GetType().Name;
                Volatile.Write(ref observation, observation with { Stage = PreparedRendererSetStage.Failed,
                    Code = creatorFailure });
                throw failure;
            }
            disposed = true;
        }
    }
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}
