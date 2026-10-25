using System.Diagnostics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

// The module and authoring compiler stay on the caller. This facade exposes engine
// values only; the dedicated lane never receives an ALC-owned module or delegate.
internal sealed class LiveRenderOwner : IDisposable
{
    private readonly ForwardRenderer? inline;
    private readonly RenderThreadRenderer? threaded;
    private Guid? connectionId;
    internal LiveDeclarationSnapshot? Declaration { get; set; }
    internal bool RebindModuleValues { get; set; }
    internal RenderOwnedMeshCopyObservation? RetiredOwnedMeshCopies { get; private set; }
    internal RenderGpuUploadObservation? RetiredGpuUploads { get; private set; }
    internal RenderUniformPreparationObservation? RetiredUniformPreparation { get; private set; }
    internal RenderMaterialHashObservation? RetiredMaterialHashes { get; private set; }

    private LiveRenderOwner(ForwardRenderer renderer) => inline = renderer;
    private LiveRenderOwner(RenderThreadRenderer renderer) => threaded = renderer;

    internal static LiveRenderOwner AdoptPrepared(RenderThreadHost host, PreparedRendererSet prepared)
        => new(prepared.TakeRenderThreadCandidateAsync(0, host,
            Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT") == "2" ? 2 : 1).GetAwaiter().GetResult());

    internal static LiveRenderOwner Create(RenderThreadHost? host, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        bool gpuPresentation = false, string? pipelineCacheDirectory = null, bool profileInitialization = false)
        => host is null
            ? new(new ForwardRenderer(paths, settings, effects, gpuPresentation: gpuPresentation,
                pipelineCacheDirectory: pipelineCacheDirectory, profileInitialization: profileInitialization))
            : new(host.CreateRendererAsync(new(paths, settings, effects, gpuPresentation,
                pipelineCacheDirectory: pipelineCacheDirectory, profileInitialization: profileInitialization,
                gpuFramesInFlight: gpuPresentation&&Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT")=="2"?2:1)).GetAwaiter().GetResult());

    internal RenderDeviceCapabilities Capabilities => threaded?.Capabilities ?? inline!.Capabilities;
    internal bool IsGpuProfilingEnabled => threaded?.IsGpuProfilingEnabled ?? inline!.IsGpuProfilingEnabled;
    internal string DeferredFrameSubmissionMode => threaded?.DeferredFrameSubmissionMode ?? inline!.DeferredFrameSubmissionMode;

    internal Task<RenderFrameCompletion> Submit(RenderSceneFrame scene, string sceneId, long sequence,
        RenderShaderParameterUpdate[] updates, bool legacy)
    {
        if (RebindModuleValues) updates = LiveDeclarationDelta.RebindUpdates(Declaration!, updates);
        if (threaded is not null)
        {
            if (legacy) throw new RenderContractException("LIVE_RENDER_THREAD_IMMUTABLE_INPUT_REQUIRED");
            var packet = new RenderFramePacket(scene, sceneId, sequence, updates);
            if (!threaded.TrySubmit(packet, out var completion))
                throw new RenderContractException("LIVE_RENDER_THREAD_FRAME_CAPACITY");
            return completion!;
        }
        long started = Stopwatch.GetTimestamp();
        foreach (var update in updates) inline!.SetShaderParameters(update.PassId, update.Values);
        var frame = legacy ? inline!.DrawSharedGpuFrame(scene.ToForwardFrameInput(), sequence)
            : inline!.DrawSharedGpuFrame(scene, sceneId, sequence);
        long completed = Stopwatch.GetTimestamp();
        return Task.FromResult(new RenderFrameCompletion(0, frame, inline!.LastReadbackObservation(),
            started, started, completed, updates.Length));
    }

    internal void DrawComposition(RenderSceneFrame scene, string sceneId)
    { if (threaded is null) inline!.DrawComposition(scene, sceneId); else threaded.DrawCompositionAsync(scene, sceneId).GetAwaiter().GetResult(); }
    internal void SetShaderParameters(string passId, RenderShaderDefinition values)
    { if (threaded is null) inline!.SetShaderParameters(passId, values); else threaded.SetShaderParametersAsync(passId, values).GetAwaiter().GetResult(); }
    internal void ResetTemporalHistory(string reason)
    {
        try { if (threaded is null) inline!.ResetTemporalHistory(reason); else threaded.ResetTemporalHistoryAsync(reason).GetAwaiter().GetResult(); }
        catch (RenderContractException error) when (error.Code == "TEMPORAL_NOT_CONFIGURED") { }
    }
    internal void ValidatePipelineFiniteOutputs(string? shaderPath = null)
    {
        if (threaded is not null) threaded.ValidatePipelineFiniteOutputsAsync(shaderPath).GetAwaiter().GetResult();
        else if (shaderPath is null) inline!.ValidatePipelineFiniteOutputs();
        else inline!.ValidatePipelineFiniteOutputs(shaderPath);
    }
    internal ColorShaderReplacementResult TryReplaceColorShader(ColorPipelinePlan candidate, string finiteValidationShaderPath)
        => threaded is null ? inline!.TryReplaceColorShader(candidate, finiteValidationShaderPath)
            : threaded.TryReplaceColorShaderAsync(candidate, finiteValidationShaderPath).GetAwaiter().GetResult();
    internal SharedGpuConnection ConfigureGpuSharing(int consumerProcessId)
    {
        var connection = threaded is null ? inline!.ConfigureGpuSharing(consumerProcessId)
            : threaded.ConfigureGpuSharingAsync(consumerProcessId).GetAwaiter().GetResult();
        connectionId = connection.Id;
        return connection;
    }
    internal void ConnectionImported(Guid connectionId)
    { if (threaded is null) inline!.ConnectionImported(connectionId); else threaded.ConnectionImportedAsync(connectionId).GetAwaiter().GetResult(); }
    internal Task<long> AcknowledgeSharedGpuRelease(SharedGpuRelease release)
    {
        if (threaded is not null) return threaded.AcknowledgeSharedGpuReleaseCompletionAsync(release);
        inline!.AcknowledgeSharedGpuRelease(release);
        return Task.FromResult(Stopwatch.GetTimestamp());
    }
    internal ForwardReadbackObservation? LastPipelineTensorReadbackObservation()
        => threaded is null ? inline!.LastPipelineTensorReadbackObservation()
            : threaded.LastPipelineTensorReadbackObservationAsync().GetAwaiter().GetResult();
    internal ColorPassInspection[] InspectColorPipeline()
        => threaded is null ? inline!.InspectColorPipeline() : threaded.InspectColorPipelineAsync().GetAwaiter().GetResult();
    internal float[] ReadPipelineTensor(string resourceId)
        => threaded is null ? inline!.ReadPipelineTensor(resourceId)
            : threaded.ReadPipelineTensorAsync(resourceId).GetAwaiter().GetResult();
    internal ColorHistoryState[] InspectColorHistory()
        => threaded is null ? inline!.InspectColorHistory() : threaded.InspectColorHistoryAsync().GetAwaiter().GetResult();
    internal ColorPipelinePlan ExportColorPipeline()
        => threaded is null ? inline!.ExportColorPipeline() : threaded.ExportColorPipelineAsync().GetAwaiter().GetResult();
    internal ForwardNativeResources Resources()
        => threaded is null ? inline!.Resources() : threaded.ResourcesAsync().GetAwaiter().GetResult();
    internal RendererInitializationTiming[] InitializationTimings()
        => threaded is null ? inline!.InitializationTimings() : threaded.InitializationTimingsAsync().GetAwaiter().GetResult();
    internal DriverPipelineCacheObservation DriverPipelineCacheObservation()
        => threaded is null ? inline!.DriverPipelineCacheObservation() : threaded.DriverPipelineCacheObservationAsync().GetAwaiter().GetResult();
    internal RenderGpuInFlightObservation? InspectGpuInFlight()
        => threaded?.InspectGpuInFlightAsync().GetAwaiter().GetResult();
    internal RenderGpuTemporalObservation? InspectGpuTemporal()
        => threaded?.InspectGpuTemporalAsync().GetAwaiter().GetResult();
    internal RenderOwnedMeshCopyObservation? InspectOwnedMeshCopies()
        => threaded?.InspectOwnedMeshCopiesAsync().GetAwaiter().GetResult();
    internal RenderGpuUploadObservation InspectGpuUploads()
        => threaded is null ? inline!.InspectGpuUploads() : threaded.InspectGpuUploadsAsync().GetAwaiter().GetResult();
    internal RenderUniformPreparationObservation InspectUniformPreparation()
        => threaded is null ? inline!.InspectUniformPreparation() : threaded.InspectUniformPreparationAsync().GetAwaiter().GetResult();
    internal RenderMaterialHashObservation InspectMaterialHashes()
        => threaded is null ? inline!.InspectMaterialHashes() : threaded.InspectMaterialHashesAsync().GetAwaiter().GetResult();
    internal SharedGpuProducerObservation SharedGpuProducerObservation()
        => threaded is null ? inline!.SharedGpuProducerObservation() : threaded.SharedGpuProducerObservationAsync().GetAwaiter().GetResult();
    internal void Dispose(bool consumerRetired)
    {
        if (threaded is null) inline!.Dispose();
        else
        {
            var receipt=threaded.DisposeAsync(consumerRetired ? connectionId : null).GetAwaiter().GetResult();
            RetiredOwnedMeshCopies=receipt.OwnedMeshCopies;RetiredGpuUploads=receipt.GpuUploads;RetiredUniformPreparation=receipt.UniformPreparation;RetiredMaterialHashes=receipt.MaterialHashes;
        }
    }
    public void Dispose() => Dispose(false);
}
