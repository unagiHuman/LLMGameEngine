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
    public RenderThreadRendererDescriptor(ForwardShaderPaths paths, RenderPipelineSettings? settings = null,
        RenderPipelineShaderPaths? pipelinePaths = null, bool gpuPresentation = false,
        bool profileInitialization = false, string? pipelineCacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        this.paths = paths with { InitialForwardFragmentPayload = paths.InitialForwardFragmentPayload?.ToArray() };
        Settings = settings; PipelinePaths = pipelinePaths; GpuPresentation = gpuPresentation;
        ProfileInitialization = profileInitialization; PipelineCacheDirectory = pipelineCacheDirectory;
    }
}

public sealed record RenderShaderParameterUpdate(string PassId, RenderShaderDefinition Values);

/// <summary>An immutable owned scene and eagerly evaluated updates. No game callback or mutable FrameInput is retained.</summary>
public sealed class RenderFramePacket
{
    private readonly RenderShaderParameterUpdate[] updates;
    public RenderSceneFrame Scene { get; }
    public string SceneId { get; }
    public long Sequence { get; }
    public RenderShaderParameterUpdate[] ParameterUpdates => updates.ToArray();
    internal IReadOnlyList<RenderShaderParameterUpdate> OwnedParameterUpdates => Array.AsReadOnly(updates);
    public RenderFramePacket(RenderSceneFrame scene, string sceneId, long sequence,
        IEnumerable<RenderShaderParameterUpdate>? parameterUpdates = null)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentException.ThrowIfNullOrWhiteSpace(sceneId);
        if (sceneId.Length > 128 || sequence <= 0) throw new RenderContractException("RENDER_THREAD_FRAME_IDENTITY");
        Scene = scene; SceneId = sceneId; Sequence = sequence;
        updates = (parameterUpdates ?? []).Take(129).ToArray();
        if (updates.Length > 128 || updates.Any(u => u is null || u.Values is null || string.IsNullOrWhiteSpace(u.PassId) || u.PassId.Length > 128))
            throw new RenderContractException("RENDER_THREAD_PARAMETERS");
    }
}

/// <summary>GPU Fence completion; neither consumer Present nor physical scanout completion.</summary>
public sealed record RenderFrameCompletion(long RendererId, SharedGpuFrame Frame, ForwardReadbackObservation? Readback,
    long EnqueuedTicks, long StartedTicks, long CompletedTicks, int ParameterUpdateCount);
public sealed record RenderThreadRendererRetirement(ForwardNativeResources Resources,
    SharedGpuProducerObservation Sharing, ForwardReloadObservation Development);
public sealed record RenderThreadHostObservation(int OwnerThreadId, int QueuedFrames, int ActiveFrames,
    int QueuedControls, int ActiveControls, bool Closing, bool Closed, string? TerminalFailure);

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
        internal readonly Dictionary<long, OwnedRenderer> Renderers = new();
        internal long NextId;
        internal ForwardRenderer Require(long id) => Renderers.TryGetValue(id, out var entry) ? entry.Renderer
            : throw new RenderContractException("RENDER_THREAD_RENDERER_RETIRED");
        internal bool HasPoisonedRenderer => Renderers.Values.Any(e => e.Renderer.Resources().Poisoned);
        internal RenderThreadRendererRetirement Retire(long id, Guid? retiredConsumerConnection)
        {
            var entry = Renderers.TryGetValue(id, out var found) ? found : throw new RenderContractException("RENDER_THREAD_RENDERER_RETIRED");
            entry.Renderer.RequireRetirement(retiredConsumerConnection);
            entry.Renderer.Dispose();
            var receipt = new RenderThreadRendererRetirement(entry.Renderer.Resources(), entry.Renderer.SharedGpuProducerObservation(), entry.Renderer.DevelopmentObservation());
            entry.Handle.AcceptRetirement(receipt); Renderers.Remove(id); return receipt;
        }
        internal void Close()
        {
            Exception? failure = null;
            foreach (long id in Renderers.Keys.ToArray())
            {
                try { Retire(id, null); }
                catch (Exception error)
                {
                    failure ??= error;
                    if (Renderers.TryGetValue(id, out var preserved))
                        preserved.Handle.AcceptPreserved(new(preserved.Renderer.Resources(),
                            preserved.Renderer.SharedGpuProducerObservation(), preserved.Renderer.DevelopmentObservation()));
                }
            }
            // Imported images lacking retirement proof remain referenced by this host. Never claim recovery.
            if (failure is not null) throw failure;
        }
    }
    private readonly State state = new();
    private readonly RenderThreadLane<State> lane;
    public RenderThreadHost(int frameCapacity = 2, int controlCapacity = 32)
    {
        lane = new(() => state, s => s.Close(),
            error => state.HasPoisonedRenderer || error.Message.Contains("RESTART_REQUIRED", StringComparison.Ordinal),
            frameCapacity, controlCapacity);
    }
    public Task Completion => lane.Completion;
    public RenderThreadHostObservation Inspect()
    {
        var value = lane.Inspect();
        return new(value.OwnerThreadId, value.QueuedFrames, value.ActiveFrames, value.QueuedControls,
            value.ActiveControls, value.Closing, value.Closed, value.TerminalFailure);
    }
    public Task<RenderThreadRenderer> CreateRendererAsync(RenderThreadRendererDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return lane.EnqueueControl(s =>
        {
            if (s.Renderers.Count >= 8) throw new RenderContractException("RENDER_THREAD_RENDERER_CAPACITY");
            var renderer = new ForwardRenderer(descriptor.OwnedPaths, descriptor.Settings, descriptor.PipelinePaths,
                gpuPresentation: descriptor.GpuPresentation, profileInitialization: descriptor.ProfileInitialization,
                pipelineCacheDirectory: descriptor.PipelineCacheDirectory);
            try
            {
                long id = checked(++s.NextId);
                var handle = new RenderThreadRenderer(this, id, renderer.Capabilities, renderer.IsGpuProfilingEnabled,
                    renderer.DeferredFrameSubmissionMode);
                s.Renderers.Add(id, new(renderer, handle)); return handle;
            }
            catch { renderer.Dispose(); throw; }
        });
    }
    internal Task<T> Control<T>(long id, Func<ForwardRenderer, T> operation)
        => lane.EnqueueControl(s => operation(s.Require(id)));
    internal Task<RenderThreadRendererRetirement> Retire(long id, Guid? retiredConsumerConnection)
        => lane.EnqueueControl(s => s.Retire(id, retiredConsumerConnection));
    private static void Parameters(ForwardRenderer renderer, IReadOnlyList<RenderShaderParameterUpdate> updates)
    { foreach (var update in updates) renderer.SetShaderParameters(update.PassId, update.Values); }
    internal bool TrySubmit(long id, RenderFramePacket packet, out Task<RenderFrameCompletion>? result)
    {
        ArgumentNullException.ThrowIfNull(packet); long enqueued = Stopwatch.GetTimestamp();
        return lane.TryEnqueueFrame(s =>
        {
            long started = Stopwatch.GetTimestamp(); var renderer = s.Require(id);
            Parameters(renderer, packet.OwnedParameterUpdates);
            var frame = renderer.DrawSharedGpuFrame(packet.Scene, packet.SceneId, packet.Sequence);
            return new RenderFrameCompletion(id, frame, renderer.LastReadbackObservation(), enqueued, started,
                Stopwatch.GetTimestamp(), packet.OwnedParameterUpdates.Count);
        }, out result);
    }
    internal Task<PipelineFrameCapture> Draw(long id, RenderFramePacket packet, bool capture)
        => Control(id, renderer =>
        {
            Parameters(renderer, packet.OwnedParameterUpdates);
            return capture ? renderer.CaptureComposition(packet.Scene, packet.SceneId)
                : renderer.DrawComposition(packet.Scene, packet.SceneId);
        });
    public Task BarrierAsync() => lane.BarrierAsync();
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
    public Task<PipelineFrameCapture> DrawCompositionAsync(RenderSceneFrame scene, string sceneId,
        IEnumerable<RenderShaderParameterUpdate>? updates = null) => host.Draw(Id, new(scene, sceneId, 1, updates), false);
    public Task<PipelineFrameCapture> CaptureCompositionAsync(RenderSceneFrame scene, string sceneId,
        IEnumerable<RenderShaderParameterUpdate>? updates = null) => host.Draw(Id, new(scene, sceneId, 1, updates), true);
    public Task SetShaderParametersAsync(string passId, RenderShaderDefinition values)
        => host.Control(Id, r => { r.SetShaderParameters(passId, values); return true; });
    public Task ValidatePipelineFiniteOutputsAsync(string? shaderPath = null)
        => host.Control(Id, r => { if (shaderPath is null) r.ValidatePipelineFiniteOutputs(); else r.ValidatePipelineFiniteOutputs(shaderPath); return true; });
    public Task<SharedGpuConnection> ConfigureGpuSharingAsync(int consumerProcessId, uint width = 1920, uint height = 1080)
        => host.Control(Id, r => r.ConfigureGpuSharing(consumerProcessId, width, height));
    public Task ConnectionImportedAsync(Guid connectionId)
        => host.Control(Id, r => { r.ConnectionImported(connectionId); return true; });
    public Task AcknowledgeSharedGpuReleaseAsync(SharedGpuRelease release)
        => AcknowledgeSharedGpuReleaseCompletionAsync(release);
    /// <summary>Exact release accepted on the owner; timestamp is after its slot state is updated.</summary>
    public Task<long> AcknowledgeSharedGpuReleaseCompletionAsync(SharedGpuRelease release)
        => host.Control(Id, r => { r.AcknowledgeSharedGpuRelease(release); return Stopwatch.GetTimestamp(); });
    public Task<ColorPassInspection[]> InspectColorPipelineAsync() => host.Control(Id, r => r.InspectColorPipeline());
    public Task<ColorHistoryState[]> InspectColorHistoryAsync() => host.Control(Id, r => r.InspectColorHistory());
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
