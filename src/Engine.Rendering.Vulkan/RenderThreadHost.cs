using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned CPU arguments for creating a renderer on its permanent GPU owner.</summary>
public sealed class RenderThreadRendererDescriptor
{
    private readonly ForwardShaderPaths paths;
    public ForwardShaderPaths Paths => paths with { InitialForwardFragmentPayload = paths.InitialForwardFragmentPayload?.ToArray() };
    internal ForwardShaderPaths OwnedPaths => paths;
    public RenderPipelineSettings? Settings { get; }
    public RenderPipelineShaderPaths? PipelinePaths { get; }
    public bool GpuPresentation { get; }
    public bool ProfileInitialization { get; }
    public string? PipelineCacheDirectory { get; }
    public int GpuFramesInFlight { get; }
    public string? GpuFrameTimingDirectory { get; }
    internal GpuFrameStatistics? GpuStatistics { get; init; }
    internal (int Width, int Height)? WindowExtent { get; init; }
    internal ForwardFrameRecorder? FrameRecorder { get; init; }
    public RenderThreadRendererDescriptor(ForwardShaderPaths paths, RenderPipelineSettings? settings = null,
        RenderPipelineShaderPaths? pipelinePaths = null, bool gpuPresentation = false,
        bool profileInitialization = false, string? pipelineCacheDirectory = null, int gpuFramesInFlight = 1)
        : this(paths,settings,pipelinePaths,gpuPresentation,profileInitialization,pipelineCacheDirectory,gpuFramesInFlight,null) { }
    internal RenderThreadRendererDescriptor(ForwardShaderPaths paths, RenderPipelineSettings? settings,
        RenderPipelineShaderPaths? pipelinePaths, bool gpuPresentation, bool profileInitialization,
        string? pipelineCacheDirectory, int gpuFramesInFlight, string? gpuFrameTimingDirectory)
    {
        ArgumentNullException.ThrowIfNull(paths);
        this.paths = paths with { InitialForwardFragmentPayload = paths.InitialForwardFragmentPayload?.ToArray() };
        Settings = settings; PipelinePaths = pipelinePaths; GpuPresentation = gpuPresentation;
        ProfileInitialization = profileInitialization; PipelineCacheDirectory = pipelineCacheDirectory;
        if(gpuFramesInFlight is <1 or >2)throw new RenderContractException("GPU_FRAMES_CAPACITY");
        GpuFramesInFlight=gpuFramesInFlight;
        GpuFrameTimingDirectory=gpuFrameTimingDirectory;
    }
}

public sealed record RenderShaderParameterUpdate(string PassId, RenderShaderDefinition Values);
public sealed record RenderShaderUniformUpdate(string PassId, IReadOnlyDictionary<string,float[]> Values);

/// <summary>Compatibility input frozen on the caller, without a retained authoring callback.</summary>
public sealed class RenderForwardFramePacket
{
    private readonly ForwardFrameInput input;
    private readonly RenderShaderUniformUpdate[] uniformUpdates;
    public long Sequence { get; }
    internal ForwardFrameInput OwnedInput => input;
    internal IReadOnlyList<RenderShaderUniformUpdate> OwnedUniformUpdates => uniformUpdates;
    public RenderShaderUniformUpdate[] UniformUpdates => CopyUniforms(uniformUpdates);
    public RenderForwardFramePacket(ForwardFrameInput input, long sequence,
        IEnumerable<RenderShaderUniformUpdate>? uniformUpdates=null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (sequence <= 0) throw new RenderContractException("RENDER_THREAD_FRAME_IDENTITY");
        this.input = CopyFrame(input);
        ForwardFrameValidation.Validate(this.input); Sequence = sequence;
        this.uniformUpdates=CopyUniforms((uniformUpdates??[]).Take(129).ToArray());
    }
    private static RenderShaderUniformUpdate[] CopyUniforms(RenderShaderUniformUpdate[] values)
    {
        if(values.Length>128||values.Any(v=>v is null||v.Values is null||string.IsNullOrWhiteSpace(v.PassId)||v.PassId.Length>128))
            throw new RenderContractException("RENDER_THREAD_PARAMETERS");
        if(values.Any(v=>v.Values.Count>1024||v.Values.Any(p=>string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>128||p.Value is null))
            ||values.Sum(v=>v.Values.Sum(p=>(long)p.Value.Length))>64*1024*1024/4)
            throw new RenderContractException("RENDER_THREAD_PARAMETERS");
        return values.Select(v=>new RenderShaderUniformUpdate(v.PassId,v.Values.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal))).ToArray();
    }
    private static ForwardFrameInput CopyFrame(ForwardFrameInput frame)
        => StaticDiffuseProbeBakeJob.CopySource(frame) with
        {
            Ui = frame.Ui.ToArray(),
            ColorUniforms = frame.ColorUniforms?.ToDictionary(p => p.Key,
                p => p.Value is null ? null! : (IReadOnlyDictionary<string,float[]>)p.Value.ToDictionary(v => v.Key,
                    v => v.Value is null ? null! : v.Value.ToArray(), StringComparer.Ordinal), StringComparer.Ordinal)
        };
    public ForwardFrameInput Export() => CopyFrame(input);
}

/// <summary>An immutable owned scene and eagerly evaluated updates. No game callback or mutable FrameInput is retained.</summary>
public sealed class RenderFramePacket
{
    private readonly RenderShaderParameterUpdate[] updates;
    private readonly IReadOnlyList<RenderShaderParameterUpdate> ownedUpdates;
    public RenderSceneFrame Scene { get; }
    public string SceneId { get; }
    public long Sequence { get; }
    public RenderShaderParameterUpdate[] ParameterUpdates => updates.ToArray();
    internal IReadOnlyList<RenderShaderParameterUpdate> OwnedParameterUpdates => ownedUpdates;
    public RenderFramePacket(RenderSceneFrame scene, string sceneId, long sequence,
        IEnumerable<RenderShaderParameterUpdate>? parameterUpdates = null)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentException.ThrowIfNullOrWhiteSpace(sceneId);
        if (sceneId.Length > 128 || sequence <= 0) throw new RenderContractException("RENDER_THREAD_FRAME_IDENTITY");
        Scene = scene; SceneId = sceneId; Sequence = sequence;
        updates = (parameterUpdates ?? []).Take(129).ToArray();
        ownedUpdates = Array.AsReadOnly(updates);
        if (updates.Length > 128 || updates.Any(u => u is null || u.Values is null || string.IsNullOrWhiteSpace(u.PassId) || u.PassId.Length > 128))
            throw new RenderContractException("RENDER_THREAD_PARAMETERS");
    }
}

/// <summary>GPU Fence completion; neither consumer Present nor physical scanout completion.</summary>
public sealed record RenderFrameCompletion(long RendererId, SharedGpuFrame Frame, ForwardReadbackObservation? Readback,
    long EnqueuedTicks, long StartedTicks, long CompletedTicks, int ParameterUpdateCount)
{
    public RenderGpuTemporalObservation? Temporal {get;init;}
    public RenderFrameExecutionObservation? Execution {get;init;}
    public RenderFramePublicationObservation? Publication {get;init;}
}
public sealed record RenderThreadRendererRetirement(ForwardNativeResources Resources,
    SharedGpuProducerObservation Sharing, ForwardReloadObservation Development)
{public RenderGpuTemporalObservation? Temporal {get;init;} public RenderOwnedMeshCopyObservation? OwnedMeshCopies{get;init;} public RenderGpuUploadObservation? GpuUploads{get;init;} public RenderUniformPreparationObservation? UniformPreparation{get;init;} public RenderMaterialHashObservation? MaterialHashes{get;init;}}
public sealed record RenderThreadHostObservation(int OwnerThreadId, int QueuedFrames, int ActiveFrames,
    int QueuedControls, int ActiveControls, bool Closing, bool Closed, string? TerminalFailure)
{
    public int PendingIdleCandidates {get;init;}
    public ForwardNativeResources[] CandidateTeardowns {get;init;}=[];
}

/// <summary>One fixed GPU owner. Normal frames are bounded independently of reliable control commands.</summary>
public sealed class RenderThreadHost : IDisposable, IAsyncDisposable
{
    private sealed class OwnedRenderer(ForwardRenderer renderer, RenderThreadRenderer handle)
    {
        internal readonly ForwardRenderer Renderer = renderer;
        internal readonly RenderThreadRenderer Handle = handle;
    }
    private sealed class State
    {
        internal RenderCpuJobService? CpuJobs;
        internal RenderCpuJobObservation? ClosedJobs;
        internal readonly Dictionary<long, OwnedRenderer> Renderers = new();
        internal readonly object TransferGate=new();
        internal readonly HashSet<ForwardRenderer.IdleTransfer> PendingTransfers=[];
        internal readonly HashSet<ForwardRenderer> PreservedCandidates=[];
        internal readonly List<ForwardNativeResources> CandidateTeardowns=[];
        internal long NextId;
        internal ForwardRenderer Require(long id) => Renderers.TryGetValue(id, out var entry) ? entry.Renderer
            : throw new RenderContractException("RENDER_THREAD_RENDERER_RETIRED");
        internal bool HasPoisonedRenderer => Renderers.Values.Any(e => e.Renderer.Resources().Poisoned)
            || PreservedCandidates.Any(r => r.Resources().Poisoned);
        internal bool HasPending => Renderers.Values.Any(e=>e.Renderer.HasPendingGpuFrames);
        internal void Poll() {foreach(var entry in Renderers.Values)entry.Renderer.PollGpuFrames();}
        internal void DisposeCandidate(ForwardRenderer renderer)
        {
            lock(TransferGate)
            {
                try { DisposeReclaimed(renderer); PreservedCandidates.Remove(renderer); }
                catch { PreservedCandidates.Add(renderer); throw; }
                finally { CandidateTeardowns.Add(renderer.Resources()); }
            }
        }
        private static void DisposeReclaimed(ForwardRenderer renderer)
        {
            renderer.Dispose();
            // An unsafe native teardown sets the renderer's disposed flag while
            // retaining its allocations. A later no-op Dispose is not recovery.
            var resources = renderer.Resources();
            if (resources.Live != 0 || resources.AllocationBytes != 0)
                throw new RenderContractException("RESTART_REQUIRED_RESOURCES_RETAINED_UNTIL_PROCESS_EXIT");
        }
        internal RenderThreadRendererRetirement Retire(long id, Guid? retiredConsumerConnection)
        {
            var entry = Renderers.TryGetValue(id, out var found) ? found : throw new RenderContractException("RENDER_THREAD_RENDERER_RETIRED");
            entry.Renderer.DrainGpuFrames();entry.Renderer.RequireRetirement(retiredConsumerConnection);
            var temporal=entry.Renderer.CaptureGpuTemporalState();
            DisposeReclaimed(entry.Renderer);
            var receipt = new RenderThreadRendererRetirement(entry.Renderer.Resources(), entry.Renderer.SharedGpuProducerObservation(), entry.Renderer.DevelopmentObservation()){Temporal=temporal,OwnedMeshCopies=entry.Renderer.InspectOwnedMeshCopies(),GpuUploads=entry.Renderer.InspectGpuUploads(),UniformPreparation=entry.Renderer.InspectUniformPreparation(),MaterialHashes=entry.Renderer.InspectMaterialHashes()};
            entry.Handle.AcceptRetirement(receipt); Renderers.Remove(id); return receipt;
        }
        internal void Close()
        {
            Exception? failure = null;
            lock(TransferGate)
            {
                foreach(var renderer in PreservedCandidates.ToArray())
                {
                    try { DisposeCandidate(renderer); }
                    catch(Exception error) { failure??=error; }
                }
                foreach(var transfer in PendingTransfers.ToArray())
                {
                    try{transfer.Renderer.AdoptIdle(transfer);PendingTransfers.Remove(transfer);DisposeCandidate(transfer.Renderer);}
                    catch(Exception error){failure??=error;}
                }
            }
            foreach (long id in Renderers.Keys.ToArray())
            {
                try { Retire(id, null); }
                catch (Exception error)
                {
                    failure ??= error;
                    if (Renderers.TryGetValue(id, out var preserved))
                        preserved.Handle.AcceptPreserved(new(preserved.Renderer.Resources(),
                            preserved.Renderer.SharedGpuProducerObservation(), preserved.Renderer.DevelopmentObservation()){Temporal=preserved.Renderer.CaptureGpuTemporalState()});
                }
            }
            // Imported images lacking retirement proof remain referenced by this host. Never claim recovery.
            try{CpuJobs?.Dispose();Volatile.Write(ref ClosedJobs,CpuJobs?.Inspect());}
            catch(Exception error){failure??=error;}
            if (failure is not null) throw failure;
        }
    }
    private readonly State state = new();
    private readonly RenderThreadLane<State> lane;
    private readonly object submissionGate=new();
    private readonly int acceptedCapacity;
    private int outstandingFrames;
    private readonly bool legacyFrameRelay=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_FRAME_RELAY")=="1";
    private readonly bool observeFramePublication=Environment.GetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS")=="1";
    private readonly Action frameSettled;
    public string FrameCompletionMode=>legacyFrameRelay?"threadpool-relay":"owner-publication";
    public RenderThreadHost(int frameCapacity = 2, int controlCapacity = 32,RenderCpuJobOptions? cpuJobs=null)
    {
        acceptedCapacity=frameCapacity;
        frameSettled=()=>Interlocked.Decrement(ref outstandingFrames);
        lane = new(() => {state.CpuJobs=new(cpuJobs);return state;}, s => s.Close(),
            error => state.HasPoisonedRenderer || error.Message.Contains("RESTART_REQUIRED", StringComparison.Ordinal),
            frameCapacity, controlCapacity,poll:s=>s.Poll(),pending:s=>s.HasPending);
    }
    public Task Completion => lane.Completion;
    public RenderCpuJobObservation? TerminalCpuJobs=>Volatile.Read(ref state.ClosedJobs);
    public Task<RenderCpuJobObservation> InspectCpuJobsAsync()=>lane.EnqueueControl(s=>s.CpuJobs!.Inspect());
    public RenderThreadHostObservation Inspect()
    {
        var value = lane.Inspect();
        lock(state.TransferGate)return new(value.OwnerThreadId, value.QueuedFrames, value.ActiveFrames, value.QueuedControls,
            value.ActiveControls, value.Closing, value.Closed, value.TerminalFailure)
            {PendingIdleCandidates=state.PendingTransfers.Count,CandidateTeardowns=state.CandidateTeardowns.ToArray()};
    }
    public Task<RenderThreadRenderer> CreateRendererAsync(RenderThreadRendererDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return lane.EnqueueControl(s =>
        {
            if (s.Renderers.Count >= 8) throw new RenderContractException("RENDER_THREAD_RENDERER_CAPACITY");
            var renderer = new ForwardRenderer(descriptor.OwnedPaths, descriptor.Settings, descriptor.PipelinePaths, model:null,
                gpuPresentation: descriptor.GpuPresentation, profileInitialization: descriptor.ProfileInitialization,
                pipelineCacheDirectory: descriptor.PipelineCacheDirectory, gpuFrameTimingDirectory: descriptor.GpuFrameTimingDirectory,
                presentationExtent: descriptor.WindowExtent, frameRecorder: descriptor.FrameRecorder)
            { ProductGpuStatistics = descriptor.GpuStatistics };
            return RegisterRenderer(s, renderer, descriptor.GpuFramesInFlight);
        });
    }
    private RenderThreadRenderer RegisterRenderer(State state, ForwardRenderer renderer, int framesInFlight)
    {
        try
        {
            renderer.ConfigureGpuFramesInFlight(framesInFlight);
            renderer.ConfigureCpuJobs(state.CpuJobs!);
            long id = checked(++state.NextId);
            var handle = new RenderThreadRenderer(this, id, renderer.Capabilities, renderer.IsGpuProfilingEnabled,
                renderer.DeferredFrameSubmissionMode);
            state.Renderers.Add(id, new(renderer, handle));
            return handle;
        }
        catch { state.DisposeCandidate(renderer); throw; }
    }

    internal Task<RenderThreadRenderer> CreateWindowResizeCandidateAsync(long accepted, int width, int height)
        => lane.EnqueueControl(state =>
        {
            if (state.Renderers.Count >= 8) throw new RenderContractException("RENDER_THREAD_RENDERER_CAPACITY");
            var previous = state.Require(accepted);
            previous.DrainGpuFrames();
            return RegisterRenderer(state, previous.CreateWindowResizeCandidate(width, height), 2);
        });

    internal Task PrepareWindowResizeAssetsAsync(long accepted, long candidate)
        => lane.EnqueueControl(state => { state.Require(candidate).PrepareDevelopmentAssetTransfer(state.Require(accepted)); return true; });

    internal Task AdoptWindowResizeAssetsAsync(long accepted, long candidate)
        => lane.EnqueueControl(state => { state.Require(candidate).AdoptDevelopmentAssets(state.Require(accepted)); return true; });

    public Task<RenderThreadRenderer> CreateRendererAsync(DevelopmentPipelinePackage package,
        bool gpuPresentation = true, string? pipelineCacheDirectory = null,int gpuFramesInFlight=1)
        => CreateRendererWithTimingAsync(package,gpuPresentation,pipelineCacheDirectory,gpuFramesInFlight,null);
    internal Task<RenderThreadRenderer> CreateRendererWithTimingAsync(DevelopmentPipelinePackage package,
        bool gpuPresentation,string? pipelineCacheDirectory,int gpuFramesInFlight,string? gpuFrameTimingDirectory,
        UiOverlayShaderPaths? overlayShaders=null,GpuFrameStatistics? gpuStatistics=null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var paths = package.OwnedRuntimePaths();
        var settings = gpuPresentation ? package.Settings with { RenderWidth = 1920, RenderHeight = 1080, OutputWidth = 1920, OutputHeight = 1080 } : package.Settings;
        return CreateRendererAsync(new(paths.Forward with{OverlayShaders=overlayShaders}, settings, paths.Effects, gpuPresentation, true, pipelineCacheDirectory,gpuFramesInFlight,gpuFrameTimingDirectory)
        { GpuStatistics = gpuStatistics });
    }
    internal Task<RenderThreadRenderer> AdoptIdleAsync(ForwardRenderer.IdleTransfer transfer,int gpuFramesInFlight=1)
    {
        lock(state.TransferGate)
        {
            state.PendingTransfers.Add(transfer);
            try{return lane.EnqueueControl(s =>
            {
                var renderer = transfer.Renderer; renderer.AdoptIdle(transfer);
                lock(s.TransferGate)s.PendingTransfers.Remove(transfer);
                try
                {
                    if (s.Renderers.Count >= 8) throw new RenderContractException("RENDER_THREAD_RENDERER_CAPACITY");
                    renderer.ConfigureGpuFramesInFlight(gpuFramesInFlight);
                    renderer.ConfigureCpuJobs(s.CpuJobs!);
                    long id = checked(++s.NextId);
                    var handle = new RenderThreadRenderer(this, id, renderer.Capabilities, renderer.IsGpuProfilingEnabled, renderer.DeferredFrameSubmissionMode);
                    s.Renderers.Add(id, new(renderer, handle)); return handle;
                }
                catch {s.DisposeCandidate(renderer);throw;}
            });}
            catch{state.PendingTransfers.Remove(transfer);throw;}
        }
    }
    internal Task<T> Control<T>(long id, Func<ForwardRenderer, T> operation,bool drain=true)
        => lane.EnqueueControl(s => {var renderer=s.Require(id);if(drain)renderer.DrainGpuFrames();return operation(renderer);});
    internal Task<RenderThreadRendererRetirement> Retire(long id, Guid? retiredConsumerConnection)
        => lane.EnqueueControl(s => s.Retire(id, retiredConsumerConnection));
    private static void Parameters(ForwardRenderer renderer, IReadOnlyList<RenderShaderParameterUpdate> updates)
    { foreach (var update in updates) renderer.SetShaderParameters(update.PassId, update.Values); }
    internal bool TrySubmit(long id, RenderFramePacket packet, out Task<RenderFrameCompletion>? result)
    {
        ArgumentNullException.ThrowIfNull(packet); long enqueued = Stopwatch.GetTimestamp();
        if(!legacyFrameRelay)return AcceptDirectFrame((s,target)=>
        {
            long started=Stopwatch.GetTimestamp();var renderer=s.Require(id);
            if(renderer.InspectGpuInFlight().Capacity>1){renderer.SubmitGpuFrame(packet,id,enqueued,target);return;}
            Parameters(renderer,packet.OwnedParameterUpdates);
            var frame=renderer.DrawSharedGpuFrame(packet.Scene,packet.SceneId,packet.Sequence);
            target.TrySetResult(new(id,frame,renderer.LastReadbackObservation(),enqueued,started,
                Stopwatch.GetTimestamp(),packet.OwnedParameterUpdates.Count));
        },out result);
        return AcceptFrame(s =>
        {
            long started = Stopwatch.GetTimestamp(); var renderer = s.Require(id);
            if(renderer.InspectGpuInFlight().Capacity>1)return renderer.SubmitGpuFrame(packet,id,enqueued);
            Parameters(renderer, packet.OwnedParameterUpdates);
            var frame = renderer.DrawSharedGpuFrame(packet.Scene, packet.SceneId, packet.Sequence);
            return Task.FromResult(new RenderFrameCompletion(id, frame, renderer.LastReadbackObservation(), enqueued, started,
                Stopwatch.GetTimestamp(), packet.OwnedParameterUpdates.Count));
        }, out result);
    }
    internal bool TrySubmit(long id, RenderForwardFramePacket packet, out Task<RenderFrameCompletion>? result)
    {
        ArgumentNullException.ThrowIfNull(packet); long enqueued = Stopwatch.GetTimestamp();
        if(!legacyFrameRelay)return AcceptDirectFrame((s,target)=>
        {
            long started=Stopwatch.GetTimestamp();var renderer=s.Require(id);
            if(renderer.InspectGpuInFlight().Capacity>1){renderer.SubmitGpuFrame(packet,id,enqueued,target);return;}
            foreach(var update in packet.OwnedUniformUpdates)renderer.SetColorUniforms(update.PassId,update.Values);
            var frame=renderer.DrawSharedGpuFrame(packet.OwnedInput,packet.Sequence);
            target.TrySetResult(new(id,frame,renderer.LastReadbackObservation(),enqueued,started,
                Stopwatch.GetTimestamp(),packet.OwnedUniformUpdates.Count));
        },out result);
        return AcceptFrame(s =>
        {
            long started = Stopwatch.GetTimestamp(); var renderer = s.Require(id);
            if(renderer.InspectGpuInFlight().Capacity>1)return renderer.SubmitGpuFrame(packet,id,enqueued);
            foreach(var update in packet.OwnedUniformUpdates)renderer.SetColorUniforms(update.PassId,update.Values);
            var frame = renderer.DrawSharedGpuFrame(packet.OwnedInput, packet.Sequence);
            return Task.FromResult(new RenderFrameCompletion(id, frame, renderer.LastReadbackObservation(), enqueued, started,
                Stopwatch.GetTimestamp(), packet.OwnedUniformUpdates.Count));
        }, out result);
    }
    private bool AcceptFrame(Func<State,Task<RenderFrameCompletion>> operation,out Task<RenderFrameCompletion>? result)
    {
        lock(submissionGate)
        {
            if(Volatile.Read(ref outstandingFrames)>=acceptedCapacity){result=null;return false;}
            Interlocked.Increment(ref outstandingFrames);
            try
            {
                if(lane.TryEnqueueFrame(operation,out var admitted)){result=AwaitFrame(admitted!);return true;}
                Interlocked.Decrement(ref outstandingFrames);result=null;return false;
            }
            catch{Interlocked.Decrement(ref outstandingFrames);throw;}
        }
    }
    private bool AcceptDirectFrame(Action<State,RenderThreadDeferredCompletion<RenderFrameCompletion>> operation,
        out Task<RenderFrameCompletion>? result)
    {
        lock(submissionGate)
        {
            if(Volatile.Read(ref outstandingFrames)>=acceptedCapacity){result=null;return false;}
            Interlocked.Increment(ref outstandingFrames);
            try
            {
                var target=new RenderThreadDeferredCompletion<RenderFrameCompletion>(frameSettled,
                    observeFramePublication?static(frame,timing)=>frame with{Publication=timing}:null);
                if(lane.TryEnqueueDeferredFrame(operation,target)){result=target.Task;return true;}
                Interlocked.Decrement(ref outstandingFrames);result=null;return false;
            }
            catch{Interlocked.Decrement(ref outstandingFrames);throw;}
        }
    }
    private async Task<RenderFrameCompletion> AwaitFrame(Task<Task<RenderFrameCompletion>> admitted)
    {
        bool released=false;
        try
        {
            var frame=await (await admitted.ConfigureAwait(false)).ConfigureAwait(false);
            long notification=observeFramePublication?Stopwatch.GetTimestamp():0;
            Interlocked.Decrement(ref outstandingFrames);released=true;
            long admission=observeFramePublication?Stopwatch.GetTimestamp():0;
            return observeFramePublication?frame with{Publication=new(notification,admission,Stopwatch.GetTimestamp(),Stopwatch.Frequency)}:frame;
        }
        finally{if(!released)Interlocked.Decrement(ref outstandingFrames);}
    }
    internal Task<PipelineFrameCapture> Draw(long id, RenderFramePacket packet, bool capture)
        => Control(id, renderer =>
        {
            Parameters(renderer, packet.OwnedParameterUpdates);
            return capture ? renderer.CaptureComposition(packet.Scene, packet.SceneId)
                : renderer.DrawComposition(packet.Scene, packet.SceneId);
        });
    public Task BarrierAsync() => lane.EnqueueControl(s=>{foreach(var entry in s.Renderers.Values)entry.Renderer.DrainGpuFrames();return true;});
    public Task CloseAsync() => lane.CloseAsync();
    public void Dispose() => lane.Dispose();
    public async ValueTask DisposeAsync()
    {
        try { await CloseAsync().ConfigureAwait(false); }
        finally { lane.Dispose(); }
    }
}

/// <summary>An opaque renderer identity. All GPU operations are ordered on its host's permanent thread.</summary>
public sealed class RenderThreadRenderer : IDisposable
{
    private readonly RenderThreadHost host;
    private readonly object retirementGate = new();
    private Task<RenderThreadRendererRetirement>? retirementTask;
    private RenderThreadRendererRetirement? retirement;
    private RenderThreadRendererRetirement? preserved;
    public long Id { get; }
    public RenderDeviceCapabilities Capabilities { get; }
    public bool IsGpuProfilingEnabled { get; }
    public string DeferredFrameSubmissionMode { get; }
    public bool IsRetired => Volatile.Read(ref retirement) is not null;
    /// <summary>Host ended without sufficient shared-consumer retirement proof. These resources are still live.</summary>
    public bool ResourcesPreserved => Volatile.Read(ref preserved) is not null;
    public RenderGpuTemporalObservation? TerminalTemporalState => (Volatile.Read(ref retirement)??Volatile.Read(ref preserved))?.Temporal;
    internal RenderThreadRenderer(RenderThreadHost host, long id, RenderDeviceCapabilities capabilities, bool profiling, string submissionMode)
    { this.host = host; Id = id; Capabilities = capabilities; IsGpuProfilingEnabled = profiling; DeferredFrameSubmissionMode = submissionMode; }
    internal void AcceptRetirement(RenderThreadRendererRetirement receipt) => Volatile.Write(ref retirement, receipt);
    internal void AcceptPreserved(RenderThreadRendererRetirement observation) => Volatile.Write(ref preserved, observation);
    /// <summary>False means unaccepted: no slot, closed host, or a retiring/retired handle. No frame is silently dropped.</summary>
    public bool TrySubmit(RenderFramePacket packet, out Task<RenderFrameCompletion>? completion)
    {
        ArgumentNullException.ThrowIfNull(packet);
        lock (retirementGate)
        {
            if (IsRetired || retirementTask is { IsCompletedSuccessfully: true } || retirementTask is { IsCompleted: false })
            { completion = null; return false; }
            return host.TrySubmit(Id, packet, out completion);
        }
    }
    public Task<RenderFrameCompletion> SubmitAsync(RenderFramePacket packet)
        => TrySubmit(packet, out var result) ? result! : Task.FromException<RenderFrameCompletion>(new RenderContractException("RENDER_THREAD_FRAME_CAPACITY"));
    public bool TrySubmit(RenderForwardFramePacket packet, out Task<RenderFrameCompletion>? completion)
    {
        ArgumentNullException.ThrowIfNull(packet);
        lock (retirementGate)
        {
            if (IsRetired || retirementTask is { IsCompletedSuccessfully: true } || retirementTask is { IsCompleted: false })
            { completion = null; return false; }
            return host.TrySubmit(Id, packet, out completion);
        }
    }
    public Task<bool> HasColorHistoryAsync() => host.Control(Id, r => r.HasColorHistory);
#if SHADER_DEVELOPMENT_WORKER
    public Task<int> ShaderDevelopmentSubmissionCountAsync() => host.Control(Id, r => r.ShaderDevelopmentSubmissionCount(), drain:false);
#endif
    public Task<RenderOwnedMeshCopyObservation?> InspectOwnedMeshCopiesAsync()=>host.Control(Id,r=>r.InspectOwnedMeshCopies(),drain:false);
    public Task<RenderRuntimeBudgetInspection> InspectResourceBudgetAsync()=>host.Control(Id,r=>r.InspectResourceBudget(),drain:false);
    public Task<RenderGpuUploadObservation> InspectGpuUploadsAsync()=>host.Control(Id,r=>r.InspectGpuUploads(),drain:false);
    public Task<RenderUniformPreparationObservation> InspectUniformPreparationAsync()=>host.Control(Id,r=>r.InspectUniformPreparation(),drain:false);
    public Task<RenderMaterialHashObservation> InspectMaterialHashesAsync()=>host.Control(Id,r=>r.InspectMaterialHashes(),drain:false);
    public Task<RenderMotionObservation?> InspectRenderMotionAsync() => host.Control(Id, r => r.InspectRenderMotion());
    public Task<RenderAppearanceResetObservation?> InspectAppearanceResetAsync() => host.Control(Id, r => r.InspectAppearanceReset());
    public Task ResetTemporalHistoryAsync(string reason) => host.Control(Id, r => { r.ResetTemporalHistory(reason); return true; });
    public Task ResetViewHistoryAsync(string reason) => host.Control(Id,r=>{r.ResetViewHistory(reason);return true;});
    public Task ResetColorHistoryAsync(string reason) => host.Control(Id, r => { r.ResetColorHistory(reason); return true; });
    public Task SetColorUniformsAsync(string passId, IReadOnlyDictionary<string, float[]> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var owned = values.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
        return host.Control(Id, r => { r.SetColorUniforms(passId, owned); return true; });
    }
    public Task<PipelineFrameCapture> DrawCompositionAsync(RenderSceneFrame scene, string sceneId,
        IEnumerable<RenderShaderParameterUpdate>? updates = null) => host.Draw(Id, new(scene, sceneId, 1, updates), false);
    public Task<PipelineFrameCapture> CaptureCompositionAsync(RenderSceneFrame scene, string sceneId,
        IEnumerable<RenderShaderParameterUpdate>? updates = null) => host.Draw(Id, new(scene, sceneId, 1, updates), true);
    public Task SetShaderParametersAsync(string passId, RenderShaderDefinition values)
        => host.Control(Id, r => { r.SetShaderParameters(passId, values); return true; });
    internal Task SetDeferredLightingAsync(RenderGBufferLightingDefinition values)
        => host.Control(Id, r => { r.SetDeferredLighting(values); return true; });
    /// <summary>Runs on the permanent GPU owner after queued frames complete. The request
    /// carries engine-owned immutable declarations, never a game module or authoring callback.</summary>
    public Task<ColorShaderReplacementResult> TryReplaceColorShaderAsync(ColorPipelinePlan candidate,string finiteValidationShaderPath)
    {
        ArgumentNullException.ThrowIfNull(candidate);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        string path=Path.GetFullPath(finiteValidationShaderPath);
        return host.Control(Id,r=>r.TryReplaceColorShader(candidate,path));
    }
    /// <summary>Require the exact pass and product selected by a prepared candidate on the owner thread.</summary>
    public Task<ColorShaderReplacementResult> TryReplaceColorShaderAsync(ColorPipelinePlan candidate,string finiteValidationShaderPath,string expectedPassId,string expectedShaderKey)
    {
        ArgumentNullException.ThrowIfNull(candidate);ArgumentException.ThrowIfNullOrWhiteSpace(finiteValidationShaderPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedPassId);ArgumentException.ThrowIfNullOrWhiteSpace(expectedShaderKey);
        string path=Path.GetFullPath(finiteValidationShaderPath);
        return host.Control(Id,r=>r.TryReplaceColorShader(candidate,path,expectedPassId,expectedShaderKey));
    }
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Start isolated pipeline creation while this renderer continues accepting frames.</summary>
    public Task<BackgroundColorShaderCandidate> BeginBackgroundColorShaderAsync(ColorPipelinePlan candidate,string finiteValidationShaderPath,string expectedPassId,string expectedShaderKey)
        => host.Control(Id,r=>r.BeginBackgroundColorShader(candidate,finiteValidationShaderPath,expectedPassId,expectedShaderKey),false);
    /// <summary>Finish the private validation and replace at the owner frame boundary.</summary>
    public Task<ColorShaderReplacementResult> FinishBackgroundColorShaderAsync(BackgroundColorShaderCandidate candidate)
        => host.Control(Id,r=>r.FinishBackgroundColorShader(candidate));
    /// <summary>Retire a completed, unused candidate on its owning renderer.</summary>
    public Task DiscardBackgroundColorShaderAsync(BackgroundColorShaderCandidate candidate)
        => host.Control(Id,r=>{r.DiscardBackgroundColorShader(candidate);return true;},false);
#endif
    public Task ValidatePipelineFiniteOutputsAsync(string? shaderPath = null)
        => host.Control(Id, r => { if (shaderPath is null) r.ValidatePipelineFiniteOutputs(); else r.ValidatePipelineFiniteOutputs(shaderPath); return true; });
    public Task<SharedGpuConnection> ConfigureGpuSharingAsync(int consumerProcessId, uint width = 1920, uint height = 1080)
        => host.Control(Id, r => r.ConfigureGpuSharing(consumerProcessId, width, height));
    internal Task<SharedGpuConnection> ConfigureLocalGpuSharingAsync()
        => host.Control(Id, r => r.ConfigureLocalGpuSharing());
    public Task ConnectionImportedAsync(Guid connectionId)
        => host.Control(Id, r => { r.ConnectionImported(connectionId); return true; });
    public Task AcknowledgeSharedGpuReleaseAsync(SharedGpuRelease release)
        => AcknowledgeSharedGpuReleaseCompletionAsync(release);
    /// <summary>Exact release accepted on the owner; timestamp is after its slot state is updated.</summary>
    public Task<long> AcknowledgeSharedGpuReleaseCompletionAsync(SharedGpuRelease release)
        => host.Control(Id, r => { r.AcknowledgeSharedGpuRelease(release); return Stopwatch.GetTimestamp(); },false);
    public Task<RenderGpuInFlightObservation> InspectGpuInFlightAsync()=>host.Control(Id,r=>r.InspectGpuInFlight(),false);
    public Task<string?> InspectGpuFrameTimingFailureAsync()=>host.Control(Id,r=>r.InspectGpuFrameTimingFailure(),false);
    public Task<RenderGpuTemporalObservation> InspectGpuTemporalAsync()=>host.Control(Id,r=>r.InspectGpuTemporal(),false);
    public Task<RenderComputeReuseObservation[]> InspectComputeReuseAsync()=>host.Control(Id,r=>r.InspectComputeReuse());
    public Task<ColorPassInspection[]> InspectColorPipelineAsync() => host.Control(Id, r => r.InspectColorPipeline());
    /// <summary>Explicit allocating diagnostic on the owner lane after queued frames complete. Retained resources only.</summary>
    public Task<float[]> ReadPipelineTensorAsync(string resourceId) => host.Control(Id, r => r.ReadPipelineTensor(resourceId));
    public Task<ColorHistoryState[]> InspectColorHistoryAsync() => host.Control(Id, r => r.InspectColorHistory());
    public Task<float[]> ReadColorHistoryAsync(string id) => host.Control(Id, r => r.ReadColorHistory(id));
    public Task<ColorPipelinePlan> ExportColorPipelineAsync() => host.Control(Id, r => r.ExportColorPipeline());
    public Task<ForwardReadbackObservation?> LastReadbackObservationAsync() => host.Control(Id, r => r.LastReadbackObservation());
    public Task<ForwardReadbackObservation?> LastPipelineTensorReadbackObservationAsync() => host.Control(Id, r => r.LastPipelineTensorReadbackObservation());
    public Task<RendererInitializationTiming[]> InitializationTimingsAsync() => host.Control(Id, r => r.InitializationTimings());
    public Task<DriverPipelineCacheObservation> DriverPipelineCacheObservationAsync() => host.Control(Id, r => r.DriverPipelineCacheObservation());
    public Task<ForwardNativeResources> ResourcesAsync() => (Volatile.Read(ref retirement) ?? Volatile.Read(ref preserved)) is { } done
        ? Task.FromResult(done.Resources) : host.Control(Id, r => r.Resources());
    public Task<ForwardReloadObservation> DevelopmentObservationAsync() => (Volatile.Read(ref retirement) ?? Volatile.Read(ref preserved)) is { } done
        ? Task.FromResult(done.Development) : host.Control(Id, r => r.DevelopmentObservation());
    public Task<SharedGpuProducerObservation> SharedGpuProducerObservationAsync() => (Volatile.Read(ref retirement) ?? Volatile.Read(ref preserved)) is { } done
        ? Task.FromResult(done.Sharing) : host.Control(Id, r => r.SharedGpuProducerObservation());
    public Task<RenderThreadRendererRetirement> DisposeAsync(Guid? retiredConsumerConnection = null)
    {
        lock (retirementGate)
        {
            if (Volatile.Read(ref retirement) is { } done) return Task.FromResult(done);
            if (retirementTask is { IsFaulted: true } || retirementTask is { IsCanceled: true }) retirementTask = null;
            return retirementTask ??= host.Retire(Id, retiredConsumerConnection);
        }
    }
    public void Dispose() => DisposeAsync().GetAwaiter().GetResult();
}
