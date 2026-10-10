using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned runtime declarations and a typed validation frame, independent of saved DPV capacity.
/// Numeric updates are eagerly owned by Frame. Shader product paths must stay fixed until preparation finishes.
/// The explicit finite validator uses a 16-byte diagnostic; the optional full reference is development-only.</summary>
public sealed record PreparedRendererDeclarationRequest(RenderThreadRendererDescriptor Descriptor,
    RenderFramePacket Frame, string FiniteValidationShaderPath, bool ValidateFiniteReference = false);

public sealed partial class PreparedRendererSet
{
    private sealed record OwnedRequest(PreparedRendererRequest? Legacy, PreparedRendererDeclarationRequest? Declaration);

    public PreparedRendererSet(PreparedRendererDeclarationRequest[] requests, RenderBackgroundOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Length is < 1 or > 2) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        options ??= new(); options.Validate();
        var frozen = FreezeDeclarations(requests, requests.Length, CancellationToken.None);
        entries = frozen.Select(_ => new Entry()).ToArray();
        Start(new() { Frozen = frozen }, options);
    }

    /// <summary>The factory runs on the private GPU preparation lane, never on the destination render owner.
    /// It must not use a cooker or authoring object owned by another thread. Live callers with a resident
    /// CPU worker should supply already prepared declaration requests through the array overload.</summary>
    public PreparedRendererSet(int candidateCount,
        Func<CancellationToken, PreparedRendererDeclarationRequest[]> requestFactory,
        RenderBackgroundOptions? options = null)
    {
        if (candidateCount is < 1 or > 2) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        ArgumentNullException.ThrowIfNull(requestFactory); options ??= new(); options.Validate();
        entries = Enumerable.Range(0, candidateCount).Select(_ => new Entry()).ToArray();
        Start(new() { DeclarationFactory = requestFactory }, options);
    }

    private static OwnedRequest[] FreezeDeclarations(PreparedRendererDeclarationRequest[] requests,
        int count, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Length != count) throw new RenderContractException("RENDER_BACKGROUND_CANDIDATE_COUNT");
        var owned = new OwnedRequest[count];
        for (int i = 0; i < count; i++)
        {
            cancellation.ThrowIfCancellationRequested(); var request = requests[i];
            ArgumentNullException.ThrowIfNull(request); ArgumentNullException.ThrowIfNull(request.Descriptor);
            ArgumentNullException.ThrowIfNull(request.Frame); ArgumentException.ThrowIfNullOrWhiteSpace(request.FiniteValidationShaderPath);
            if (request.Descriptor.Settings is null || request.Descriptor.PipelinePaths?.ColorPipeline is null)
                throw new RenderContractException("RENDER_BACKGROUND_DECLARATION_PIPELINE_REQUIRED");
            // Descriptor and packet already isolate their mutable public constructor inputs.
            owned[i] = new(null, request with { FiniteValidationShaderPath = Path.GetFullPath(request.FiniteValidationShaderPath) });
        }
        return owned;
    }

    private static ForwardRenderer CreatePreparedRenderer(OwnedRequest request, RenderBackgroundOptions options)
    {
        if (request.Declaration is not { } declaration)
        {
            var legacy = request.Legacy!; return options.Create(legacy.Package, legacy.GpuPresentation);
        }
        var descriptor = declaration.Descriptor;
        // Warm and finite validation are synchronous on this private device. Destination adoption
        // explicitly selects its GPU capacity after the completed unshared idle ticket transfers.
        return new(descriptor.OwnedPaths, descriptor.Settings, descriptor.PipelinePaths,
            gpuPresentation: descriptor.GpuPresentation, profileInitialization: descriptor.ProfileInitialization,
            pipelineCacheDirectory: descriptor.PipelineCacheDirectory ?? options.PipelineCacheDirectory);
    }

    private static PreparedRendererSetup ValidateDeclaration(ForwardRenderer renderer,
        PreparedRendererDeclarationRequest request, PreparedRendererSetup setup,
        CancellationToken cancellation, RenderBackgroundOptions options, out RenderContractException? finiteFailure)
    {
        options.Yield(cancellation); cancellation.ThrowIfCancellationRequested();
        var clock = Stopwatch.StartNew();
        foreach (var update in request.Frame.OwnedParameterUpdates)
        {
            cancellation.ThrowIfCancellationRequested(); renderer.SetShaderParameters(update.PassId, update.Values);
        }
        renderer.DrawComposition(request.Frame.Scene, request.Frame.SceneId);
        cancellation.ThrowIfCancellationRequested(); finiteFailure = null;
        try { renderer.ValidatePipelineFiniteOutputs(request.FiniteValidationShaderPath); }
        catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal))
        { finiteFailure = error; }
        long bytes = renderer.LastPipelineTensorReadbackObservation() is { } readback
            ? checked((long)readback.HostMappedBytes) : -1;
        if (bytes != 16) throw new RenderContractException("RENDER_BACKGROUND_FINITE_READBACK_BYTES");
        double validationMilliseconds = clock.Elapsed.TotalMilliseconds, referenceMilliseconds = 0;
        if (request.ValidateFiniteReference)
        {
            cancellation.ThrowIfCancellationRequested(); clock.Restart(); RenderContractException? referenceFailure = null;
            try { renderer.ValidatePipelineFiniteOutputs(); }
            catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal))
            { referenceFailure = error; }
            referenceMilliseconds = clock.Elapsed.TotalMilliseconds;
            if (finiteFailure?.Message != referenceFailure?.Message)
                throw new RenderContractException("RENDER_BACKGROUND_FINITE_VALIDATOR_MISMATCH");
        }
        cancellation.ThrowIfCancellationRequested();
        return setup with { ValidationMilliseconds = validationMilliseconds, FiniteReferenceMilliseconds = referenceMilliseconds,
            FiniteReadbackBytes = bytes, FiniteReferenceMatched = request.ValidateFiniteReference,
            PassIds = renderer.InspectColorPipeline().Select(p => p.Id).ToArray(), History = renderer.InspectColorHistory() };
    }
}
