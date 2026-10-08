using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

/// <summary>Explicit development author request. A SourceRequestFile is reread only by asset polling/validation;
/// replacing it is a new author request, rather than a weather simulation or a Draw/Tick-triggered update.</summary>
public sealed record DevelopmentAtmosphereConfiguration(string EngineRoot, AtmosphereParameters Parameters,
    AtmosphereIntegrationSettings? Settings = null, AtmosphereRuntimeOptions? Options = null,
    long Revision = 1, string? SourceRequestFile = null);
public sealed record DevelopmentAtmosphereSourceRequest(long Revision, AtmosphereParameters Parameters,
    AtmosphereIntegrationSettings? Settings = null);

public sealed partial class DevelopmentPresentation
{
    private AtmosphereRuntimeController? _atmosphereController;
    private AtmosphereUpdateSource? _atmosphereSource;
    private AtmosphereUpdateGeneration? _atmosphereProof;
    private AtmospherePipelineAsset? _atmospherePipeline;
    private string? _atmosphereEngineRoot, _atmosphereRequestFile, _atmosphereScope, _atmospherePublicationScope;
    private string? _atmospherePublicationVisual, _atmosphereCode;
    private long _atmospherePublicationEpoch;
    private readonly Stopwatch _atmosphereClock = Stopwatch.StartNew();
    private Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor>? _atmosphereCompose;
    private Task<AtmosphereCpuPublication>? _atmospherePublication;
    private CancellationTokenSource? _atmosphereCancellation;
    private Task _atmosphereCleanup = Task.CompletedTask;
    private DevAssetCandidate? _atmosphereCandidate;
    private DevTiming[] _atmospherePublicationTimings = [];
    private sealed record AtmosphereCpuPublication(DevAssetCandidate Candidate, DevTiming[] Timings);
    private string? _developmentEffectsPath;

    /// <summary>One strict-current author lane. Compose runs on a private worker and must capture immutable inputs
    /// and use only its supplied composer/bundle. It must consume that bundle's Sky, IBL, transport and sun dependencies.
    /// Geometry shadows/clouds are not automatically injected. GI and this lane cannot be enabled together.</summary>
    public void EnableAtmosphere(string engineRoot, AtmosphereUpdateSource source,
        AtmosphereRuntimeOptions? options = null,
        Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor>? compose = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_giAuthor is not null || _atmosphereController is not null) throw new GameException("DEV_AUTOMATIC_ASSET_LANE_CONFLICT");
        _atmosphereEngineRoot = Path.GetFullPath(engineRoot);
        _atmosphereController = new(options ?? new());
        _atmosphereCompose = compose ?? ComposeDevelopmentAtmosphere;
        ObserveAtmosphereSource(source);
    }

    public void EnableAtmosphere(string configurationPath)
    {
        string path = Path.GetFullPath(configurationPath);
        var config = JsonSerializer.Deserialize(ReadAtmosphereRequest(path), DevelopmentAtmosphereJson.Default.DevelopmentAtmosphereConfiguration)
            ?? throw new GameException("DEV_ATMOSPHERE_CONFIG");
        EnableAtmosphere(Path.GetFullPath(config.EngineRoot, Path.GetDirectoryName(path)!),
            new(config.Revision, config.Parameters, config.Settings), config.Options);
        _atmosphereRequestFile = config.SourceRequestFile is null ? null : Path.GetFullPath(config.SourceRequestFile, Path.GetDirectoryName(path)!);
    }

    /// <summary>Explicit same-owner notification. Identical input is not dirty; revisions do not relabel old receipts.</summary>
    public bool ObserveAtmosphereSource(AtmosphereUpdateSource source)
    {
        if (_atmosphereController is null) throw new GameException("DEV_ATMOSPHERE_NOT_CONFIGURED");
        try { bool dirty = _atmosphereController.ObserveSource(source); _atmosphereSource = source; return dirty; }
        catch (RenderContractException error) { throw new GameException(error.Code); }
    }

    /// <summary>CPU/controller/publication retirement. Existing staged renderer Completion separately includes
    /// diagnostic/shared candidates and exact old-producer retirement; cancellation never joins them here.</summary>
    public Task AtmosphereCompletion => Task.WhenAll(_atmosphereController?.Completion ?? Task.CompletedTask, _atmosphereCleanup,
        _stagedRenderers?.Completion ?? Task.CompletedTask);

    private void RefreshAtmosphereRequest()
    {
        if (_atmosphereRequestFile is null) return;
        try
        {
            var request = JsonSerializer.Deserialize(ReadAtmosphereRequest(_atmosphereRequestFile), DevelopmentAtmosphereJson.Default.DevelopmentAtmosphereSourceRequest)
                ?? throw new GameException("DEV_ATMOSPHERE_CONFIG");
            ObserveAtmosphereSource(new(request.Revision, request.Parameters, request.Settings));
        }
        catch (RenderContractException error) { throw new GameException(error.Code); }
        catch (Exception error) when (error is JsonException or IOException or ArgumentException)
        { throw new GameException("DEV_ATMOSPHERE_CONFIG"); }
    }
    private static byte[] ReadAtmosphereRequest(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > 16384) throw new GameException("DEV_ATMOSPHERE_CONFIG_SIZE");
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length is <= 0 or > 16384) throw new GameException("DEV_ATMOSPHERE_CONFIG_SIZE");
        return bytes;
    }
    private static string AtmosphereScope(DevCaptureContext context, DevPreviewState accepted)
        => context.RunId + "/" + context.RunnerGeneration + "/" + context.Build.BuildHash + "/" + context.Source.SourceScopeSha256
            + "/" + accepted.CodeEpoch + "/" + accepted.SimEpoch + "/" + accepted.BranchId;

    private DevAutomaticAssetUpdate PollAtmosphereAsset(DevCaptureContext context, DevPreviewState accepted)
    {
        try
        {
            if (_stagedRenderers is { Completion.IsCompleted: false }) return new(AtmosphereObservation("Retiring"), null);
            if (!_atmosphereCleanup.IsCompleted) return new(AtmosphereObservation("CancelingPublication"), null);
            RefreshAtmosphereRequest();
            if (_pipelinePackage is null || _renderer is null) throw new GameException("DEV_ATMOSPHERE_PIPELINE_REQUIRED");
            string scope = AtmosphereScope(context, accepted);
            if (_atmosphereScope is not null && _atmosphereScope != scope)
            {
                RejectAtmospherePublication("DEV_STAGED_ASSET_GENERATION_CHANGED");
                _atmosphereController!.Retry();
                _atmosphereScope = scope;
            }
            _atmosphereScope ??= scope;
            var controller = _atmosphereController!; controller.Advance(_atmosphereClock.ElapsedMilliseconds);
            if (_atmosphereProof is null && controller.ReadyGeneration is { } generation)
            {
                generation.RequireCurrent(); _atmosphereProof = generation;
                _atmospherePublicationScope = scope; _atmospherePublicationVisual = accepted.VisualManifestSha256;
                _atmospherePublicationEpoch = accepted.RenderEpoch;
                _atmosphereCancellation = new(); var cancellation = _atmosphereCancellation.Token;
                var bundle = generation.Bundle; var settings = _pipelinePackage.Settings; var capabilities = _renderer.Capabilities;
                var compose = _atmosphereCompose!; string engineRoot = _atmosphereEngineRoot!;
                string output = Path.Combine(_evidenceDirectory, "atmosphere-cook-" + Guid.NewGuid().ToString("N"));
                string cache = Path.Combine(_evidenceDirectory, "atmosphere-cook-cache");
                var paths = _paths; string effectsPath = _developmentEffectsPath!;
                long epoch = accepted.RenderEpoch;
                _atmospherePublication = Task.Run(() => PrepareAtmospherePublication(bundle, compose, engineRoot,
                    output, cache, paths, effectsPath, settings, capabilities, epoch, cancellation), CancellationToken.None);
            }
            if (_atmospherePublication is { } publication)
            {
                RequireAtmospherePublication(context, accepted);
                if (!publication.IsCompleted) return new(AtmosphereObservation("Publishing"), null);
                var value = publication.GetAwaiter().GetResult();
                _atmosphereCandidate = value.Candidate; _atmospherePublicationTimings = value.Timings;
                _atmospherePublication = null; _atmosphereCancellation?.Dispose(); _atmosphereCancellation = null;
            }
            return new(AtmosphereObservation(), _atmosphereCandidate);
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            string code = error is RenderContractException render ? render.Code : error is GameException game ? game.Code
                : error is OperationCanceledException ? "DEV_ASSET_CANCELED" : "DEV_ATMOSPHERE_PUBLICATION_FAILED";
            RejectAtmospherePublication(code); return new(AtmosphereObservation(), null);
        }
    }

    private void RequireAtmospherePublication(DevCaptureContext? context = null, DevPreviewState? accepted = null)
    {
        if (_atmosphereProof is null) return;
        RefreshAtmosphereRequest();
        try { _atmosphereProof.RequireCurrent(); }
        catch (RenderContractException error) { throw new GameException(error.Code); }
        if (context is not null && accepted is not null && (AtmosphereScope(context, accepted) != _atmospherePublicationScope
            || accepted.VisualManifestSha256 != _atmospherePublicationVisual || accepted.RenderEpoch != _atmospherePublicationEpoch))
            throw new GameException("DEV_RENDER_EPOCH_STALE");
    }
    private void CompleteAtmosphereAsset(bool applied, string? code)
    {
        if (_atmosphereProof is null) return;
        if (applied)
        {
            // No source file I/O after publication: freshness was checked after the final diagnostic Capture,
            // immediately before the owner swaps the renderer. Ack is the same uninterrupted owner transaction.
            _atmosphereProof.RequireCurrent(); _atmosphereController!.Acknowledge(_atmosphereProof, true);
            _atmosphereCode = null; ClearAtmospherePublication();
        }
        else RejectAtmospherePublication(code ?? "DEV_ASSET_REJECTED");
    }
    private void RejectAtmospherePublication(string code)
    {
        _atmosphereCode = code;
        if (_atmosphereProof is { } proof)
        {
            try { proof.RequireCurrent(); _atmosphereController!.Acknowledge(proof, false, code); }
            catch (RenderContractException error) when (error.Code is "ATMOSPHERE_RUNTIME_REQUEST_IDENTITY" or "ATMOSPHERE_RUNTIME_SOURCE_STALE" or "ATMOSPHERE_RUNTIME_CANCELED") { }
        }
        ClearAtmospherePublication();
    }
    private void ClearAtmospherePublication()
    {
        var publication = _atmospherePublication; _atmospherePublication = null;
        var signal = _atmosphereCancellation; _atmosphereCancellation = null; signal?.Cancel();
        if (publication is not null) _atmosphereCleanup = publication.ContinueWith(finished => { _ = finished.Exception; signal?.Dispose(); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else signal?.Dispose();
        _atmosphereProof = null; _atmosphereCandidate = null; _atmospherePublicationTimings = [];
        _atmospherePublicationScope = _atmospherePublicationVisual = null;
    }
    private DevAutomaticAssetObservation AtmosphereObservation(string? stage = null)
    {
        var value = _atmosphereController?.Inspect();
        return new(stage ?? value?.Stage.ToString() ?? "Idle", _atmosphereCode ?? value?.Code,
            value?.LatestSourceRevision ?? 0, value?.AcceptedRequests ?? 0,
            _atmosphereController?.Accepted?.Source.InputSha256, _atmosphereSource?.InputSha256, 0, false);
    }
    private void DisposeAtmosphere()
    {
        if (_atmosphereController is null) return;
        ClearAtmospherePublication(); _atmosphereController.Dispose(); AtmosphereCompletion.GetAwaiter().GetResult();
    }

    private static AtmosphereCpuPublication PrepareAtmospherePublication(AtmospherePreparedBundle bundle,
        Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor> compose, string engineRoot, string output, string cache,
        ForwardShaderPaths paths, string effectsPath, RenderPipelineSettings settings, RenderDeviceCapabilities capabilities,
        long renderEpoch, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested(); long started = Stopwatch.GetTimestamp();
        using var cooker = new ShaderDevelopmentCooker(engineRoot, output, cache); var job = new RenderAuthoringJob(cooker);
        var material = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), cancellation: cancellation, screenData: true).Package;
        var build = job.Build(composer => compose(composer, bundle), RenderTargetProfile.WindowsLight, capabilities,
            cancellation: cancellation, defaultSurface: material.Fragment);
        cancellation.ThrowIfCancellationRequested();
        byte[] dpv = DevelopmentPipelinePackage.Create(material, null, settings, paths, effectsPath, build.RequirePlan(), build.MaterialPrograms);
        // This initial sample explicitly authors no legacy geometry sun shadow. The choice is saved in DPA,
        // rather than silently dropping a previously enabled shadow during ApplySun or exact Restart.
        var asset = AtmospherePipelineAsset.Create(bundle, dpv, disableLegacyGeometryShadow: true); byte[] bytes = asset.Save();
        cancellation.ThrowIfCancellationRequested();
        var candidate = new DevAssetCandidate(Guid.NewGuid().ToString("D"), "render-pipeline", "render-pipeline", 4,
            asset.ContentSha256, asset.ContentSha256, bytes.Length, "Complete atmosphere Source/Sun/Sky/IBL owned candidate",
            Convert.ToBase64String(bytes), renderEpoch, "Explicit atmosphere source; strict current complete generation");
        return new(candidate, [new("atmospherePublicationCookSave", Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            "Private complete atmosphere CPU publication; Cook=" + cooker.CookCount + ";cache=" + cooker.CacheHits, 0)]);
    }

    private static RenderColor ComposeDevelopmentAtmosphere(RenderAuthoringComposer composer, AtmospherePreparedBundle bundle)
    {
        var source = composer.Forward("scene", "world", "view");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph;
        var diffuse = graph.SampleCube(shader.Cube("atmosphereEnvironment", bundle.Environment.DiffuseCube),
            graph.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), graph.Constant(0f));
        var input = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var environment = composer.Color("atmosphere-environment", source.Color,
            shader.Build("atmosphereEnvironmentCompose", graph.Compose(graph.Add(graph.Rgb(input), graph.Rgb(diffuse)), graph.Constant(1f))));
        return AtmosphereLowResolutionAuthoring.Build(composer, source, environment, bundle.Model, "atmosphere-air",
            new() { Steps = 8, MaxDistanceWorldUnits = 64f, ReferenceWorldPosition = ForwardCamera.Game.Eye,
                Lookup = new() { Width = 16, Height = 16, RaySteps = 16 } },
            new() { DownsampleLevel = 2, UseComputePair = true }, 32, 16, preparedTransport: bundle.Transport).Output;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, IncludeFields = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentAtmosphereConfiguration))]
[JsonSerializable(typeof(DevelopmentAtmosphereSourceRequest))]
internal partial class DevelopmentAtmosphereJson : JsonSerializerContext;
