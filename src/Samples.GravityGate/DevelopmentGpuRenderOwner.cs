using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

// The game and its reloadable authoring stay on the Runner caller. Only owned engine
// inputs cross the typed render-thread boundary; this facade never queues a game delegate.
internal sealed class DevelopmentGpuRenderOwner
{
    private readonly ForwardRenderer? inline;
    private readonly RenderThreadRenderer? threaded;
    private ForwardReadbackObservation? lastReadback;
    private readonly bool hasColorHistory;
    internal bool IsThreaded => threaded is not null;
    internal ForwardRenderer Inline => inline ?? throw new RenderContractException("DEV_GPU_INLINE_OWNER_REQUIRED");
    private DevelopmentGpuRenderOwner(ForwardRenderer renderer) {inline = renderer;hasColorHistory=renderer.HasColorHistory;}
    private DevelopmentGpuRenderOwner(RenderThreadRenderer renderer) {threaded = renderer;hasColorHistory=renderer.HasColorHistoryAsync().GetAwaiter().GetResult();}

    internal static DevelopmentGpuRenderOwner Create(RenderThreadHost? host, DevelopmentPipelinePackage? package,
        ForwardShaderPaths paths, string? pipelineCacheDirectory,int gpuFramesInFlight=1)
        => host is null
            ? new(package?.CreateGpuPresentationRenderer() ?? new ForwardRenderer(paths, null, null, null, true))
            : new(package is null
                ? host.CreateRendererAsync(new RenderThreadRendererDescriptor(paths, gpuPresentation: true,
                    pipelineCacheDirectory: pipelineCacheDirectory,gpuFramesInFlight:gpuFramesInFlight)).GetAwaiter().GetResult()
                : host.CreateRendererAsync(package, gpuPresentation: true,
                    pipelineCacheDirectory: pipelineCacheDirectory,gpuFramesInFlight:gpuFramesInFlight).GetAwaiter().GetResult());
    internal static DevelopmentGpuRenderOwner TakeCandidate(PreparedRendererSet set, int index, RenderThreadHost? host,int gpuFramesInFlight=1)
        => host is null ? new(set.TakeCandidate(index))
            : new(set.TakeRenderThreadCandidateAsync(index, host,gpuFramesInFlight).GetAwaiter().GetResult());

    internal bool HasColorHistory => hasColorHistory; // Immutable owner configuration; querying every Submit would drain GPU2.
    internal string DeferredFrameSubmissionMode => threaded?.DeferredFrameSubmissionMode ?? inline!.DeferredFrameSubmissionMode;
    internal RenderMotionObservation? InspectRenderMotion() => threaded is null ? inline!.InspectRenderMotion()
        : threaded.InspectRenderMotionAsync().GetAwaiter().GetResult();
    internal void ResetTemporalHistory(string reason)
    { if (threaded is null) inline!.ResetTemporalHistory(reason); else threaded.ResetTemporalHistoryAsync(reason).GetAwaiter().GetResult(); }
    internal void ResetColorHistory(string reason)
    { if (threaded is null) inline!.ResetColorHistory(reason); else threaded.ResetColorHistoryAsync(reason).GetAwaiter().GetResult(); }
    internal void SetColorUniforms(string passId, IReadOnlyDictionary<string, float[]> uniforms)
    { if (threaded is null) inline!.SetColorUniforms(passId, uniforms); else threaded.SetColorUniformsAsync(passId, uniforms).GetAwaiter().GetResult(); }
    internal ColorPassInspection[] InspectColorPipeline() => threaded is null ? inline!.InspectColorPipeline()
        : threaded.InspectColorPipelineAsync().GetAwaiter().GetResult();
    internal SharedGpuConnection ConfigureGpuSharing(int consumerPid, uint width, uint height)
        => threaded is null ? inline!.ConfigureGpuSharing(consumerPid, width, height)
            : threaded.ConfigureGpuSharingAsync(consumerPid, width, height).GetAwaiter().GetResult();
    internal void ConnectionImported(Guid connectionId)
    { if (threaded is null) inline!.ConnectionImported(connectionId); else threaded.ConnectionImportedAsync(connectionId).GetAwaiter().GetResult(); }
    internal void AcknowledgeSharedGpuRelease(SharedGpuRelease release)
    { if (threaded is null) inline!.AcknowledgeSharedGpuRelease(release); else threaded.AcknowledgeSharedGpuReleaseAsync(release).GetAwaiter().GetResult(); }
    internal SharedGpuFrame DrawSharedGpuFrame(ForwardFrameInput input, long sequence)
    {
        if (threaded is null) return inline!.DrawSharedGpuFrame(input, sequence);
        // Freeze mutable legacy authoring inputs at the caller, retaining the existing
        // full-validation route and Motion identities without inventing a Composition.
        var packet = new RenderForwardFramePacket(input, sequence);
        if (!threaded.TrySubmit(packet, out var completion))
            throw new RenderContractException("DEV_GPU_RENDER_THREAD_FRAME_CAPACITY");
        var completed = completion!.GetAwaiter().GetResult();
        lastReadback = completed.Readback;
        return completed.Frame;
    }
    internal bool TrySubmit(ForwardFrameInput input,long sequence,IReadOnlyList<RenderShaderUniformUpdate> updates,out Task<RenderFrameCompletion>? completion)
    {
        if(threaded is null)throw new RenderContractException("DEV_GPU_ASYNC_OWNER_REQUIRED");
        return threaded.TrySubmit(new RenderForwardFramePacket(input,sequence,updates),out completion);
    }
    internal ForwardReadbackObservation? LastReadbackObservation() => threaded is null ? inline!.LastReadbackObservation() : lastReadback;
    internal RenderGpuInFlightObservation? InspectGpuInFlight()=>threaded?.InspectGpuInFlightAsync().GetAwaiter().GetResult();
    internal RenderGpuTemporalObservation? InspectGpuTemporal()=>threaded?.InspectGpuTemporalAsync().GetAwaiter().GetResult();
    internal ForwardNativeResources Resources() => threaded is null ? inline!.Resources()
        : threaded.ResourcesAsync().GetAwaiter().GetResult();
    internal ForwardReloadObservation DevelopmentObservation() => threaded is null ? inline!.DevelopmentObservation()
        : threaded.DevelopmentObservationAsync().GetAwaiter().GetResult();
    internal SharedGpuProducerObservation SharedGpuProducerObservation() => threaded is null ? inline!.SharedGpuProducerObservation()
        : threaded.SharedGpuProducerObservationAsync().GetAwaiter().GetResult();
    internal void Dispose(Guid? retiredConnection = null)
    { if (threaded is null) inline!.Dispose(); else threaded.DisposeAsync(retiredConnection).GetAwaiter().GetResult(); }
}
