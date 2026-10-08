using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

public sealed record DevelopmentAutomaticGiConfiguration(string CapturePackage, uint[] ObjectIds,
    Dictionary<string, string> MaterialRoles, long MinimumIntervalMilliseconds = 100,
    long MaximumSourceAgeMilliseconds = 0, long MaximumStagingBytes = 8 * 1024 * 1024, string[]? MeshDependencies = null, bool ReuseCaptureDevice = true);

public sealed partial class DevelopmentPresentation : IDevAutomaticAssetProvider
{
    private DynamicGiSceneCapture? _giAuthor;
    private StaticProbePairBakeBudget? _giBudget;
    private DynamicGiUpdatePolicy? _giPolicy;
    private long _giMaximumStaging, _giRevision, _giValidatedClock;
    private DynamicGiCaptureScheduler? _giScheduler;
    private DynamicGiCaptureGeneration? _giProof;
    private DevAssetCandidate? _giCandidate;
    private DevTiming[] _giPublicationOwnerTimings = [];
    private sealed record GiCpuPublication(DevAssetCandidate Candidate, DevTiming[] BackgroundTimings);
    private Task<GiCpuPublication>? _giPublicationTask;
    private CancellationTokenSource? _giPublicationCancellation;
    private Task _giPublicationCleanup = Task.CompletedTask;
    private DevTiming[] _giPublicationBackgroundTimings = [];
    private string? _giPublicationScope, _giPublicationVisual;
    private long _giPublicationEpoch;
    private ForwardNativeResources? _giLastTeardown;
    private DynamicProbeBackgroundObservation? _giRecordedCapture;
    private readonly Queue<ForwardNativeResources> _giCaptureTeardowns = new();
    private readonly Queue<DynamicProbeCaptureLifetime> _giCaptureLifetimes = new();
    private readonly Dictionary<Guid,DynamicProbeCaptureContextObservation> _giCaptureContexts = new();
    private bool _giReuseCapture;
    private string? _giKey, _giScopeKey, _giCode, _giDisplaySceneId;
    private StaticSpecularProbeCaptureOptions? _giRecipe;
    private readonly Stopwatch _giClock = Stopwatch.StartNew();
    public bool AutomaticAssetUpdatesEnabled => _giAuthor is not null || _atmosphereController is not null;
    /// <summary>Game-side opt-in. Capture selection and its direct/emission products are explicit author declarations.</summary>
    public void EnableAutomaticGi(DynamicGiSceneCapture author, StaticProbePairBakeBudget? budget = null,
        DynamicGiUpdatePolicy? policy = null, long maximumStagingBytes = 8 * 1024 * 1024, bool reuseCaptureDevice = true)
    {
        if (_atmosphereController is not null) throw new GameException("DEV_AUTOMATIC_ASSET_LANE_CONFLICT");
        if (_giAuthor is not null) throw new GameException("DEV_AUTOMATIC_GI_ALREADY_CONFIGURED");
        _giAuthor = author ?? throw new ArgumentNullException(nameof(author)); _giBudget = budget;
        _giPolicy = policy ?? new(); _giPolicy.Validate(); _giMaximumStaging = maximumStagingBytes; _giReuseCapture=reuseCaptureDevice;
    }
    public void EnableAutomaticGi(string configurationPath)
    {
        var bytes = File.ReadAllBytes(configurationPath);
        if (bytes.Length is <= 0 or > 16384) throw new GameException("DEV_AUTOMATIC_GI_CONFIG_SIZE");
        var config = JsonSerializer.Deserialize(bytes, DevelopmentAutomaticGiJson.Default.DevelopmentAutomaticGiConfiguration)
            ?? throw new GameException("DEV_AUTOMATIC_GI_CONFIG");
        string path = Path.GetFullPath(config.CapturePackage, Path.GetDirectoryName(Path.GetFullPath(configurationPath))!);
        var capture = DevelopmentPipelinePackage.Load(File.ReadAllBytes(path));
        EnableAutomaticGi(new(capture, config.ObjectIds, config.MaterialRoles, captureCamera: ForwardCamera.Game with { Ambient = 0, Exposure = 1, JitterPixels = System.Numerics.Vector2.Zero }, meshDependencies: config.MeshDependencies), policy: new(config.MinimumIntervalMilliseconds,
            config.MaximumSourceAgeMilliseconds == 0 ? DynamicGiFreshness.RequireCurrentSource : DynamicGiFreshness.AllowSnapshotLag,
            config.MaximumSourceAgeMilliseconds), maximumStagingBytes: config.MaximumStagingBytes,reuseCaptureDevice:config.ReuseCaptureDevice);
    }
    private void ObserveAcceptedGi(DevCaptureContext context, DevPreviewState view, GameScene scene)
    {
        if (_giAuthor is null) throw new GameException("DEV_AUTOMATIC_ASSET_UNSUPPORTED");
        if (_probePipelineAsset is null) throw new GameException("DEV_AUTOMATIC_GI_PROBE_PIPELINE_REQUIRED");
        var archive = _probePipelineAsset;
        if (archive.Probes.Count != 1 || archive.Visibilities.Count != 1 || archive.Probes[0].SpecularOptions is not { } recipe)
            throw new GameException("DEV_AUTOMATIC_GI_SINGLE_PAIR_REQUIRED");
        var binding = new ForwardBinding(context.RunId, context.Build.BuildHash, DevelopmentFormat.PreviewBindingCanonical(view),
            DevelopmentFormat.PreviewHash(view), view.VisualManifestSha256, checked((int)view.Game.Tick), checked((uint)view.SimEpoch), checked((uint)view.RenderEpoch));
        var input = Input(view.Game, scene, view.GoalThresholdRaw, binding);
        string scopeKey = context.RunId + "/" + context.RunnerGeneration + "/" + context.Build.BuildHash + "/" + view.CodeEpoch + "/" + view.SimEpoch + "/" + view.BranchId + "/" + _giAuthor.AcceptedDependencyKey(input);
        string displayId = archive.Package.ColorPipeline!.Composition!.SceneId;
        if (_giScheduler is not null && (_giScopeKey != scopeKey || _giRecipe != recipe || _giDisplaySceneId != displayId))
        {
            _giScheduler.Cancel(); _giKey = null;
            if (_giProof is not null) throw new GameException("DYNAMIC_GI_SCOPE_CHANGED");
            if (!_giScheduler.Completion.IsCompleted) return;
            _giScheduler.Dispose(); CollectGiCaptures(); _giScheduler = null;
        }
        if (_giScheduler is null)
        {
            var estimate = StaticProbePairBakePlanning.Estimate(recipe);
            var budget = _giBudget ?? new(new(estimate.Probe.CaptureRadianceTensorBytes, estimate.Probe.ConvolutionIterations, estimate.Probe.SavedAssetBytes),
                new(estimate.Visibility.DepthReadbackBytes, estimate.Visibility.SavedAssetBytes), estimate.CombinedSavedBytes);
            _giScheduler = new(recipe, budget, _giMaximumStaging, new(1, 32, 32, 2), _giPolicy,
                new(Path.Combine(_evidenceDirectory, "driver-cache"), 1),
                _giReuseCapture?new DynamicProbeCaptureContext(new(Path.Combine(_evidenceDirectory,"driver-cache"),1)):null); _giScopeKey = scopeKey; _giRecipe = recipe; _giDisplaySceneId = displayId;
        }
        string key = _giAuthor.AcceptedChangeKey(input);
        if (key == _giKey) return;
        try
        {
            var scope = new DynamicGiScope(_giAuthor.CaptureSceneId, archive.Package.ColorPipeline!.Composition!.SceneId,
                checked((uint)view.CodeEpoch), view.BranchId);
            var source = _giAuthor.CreateSource(input, recipe, ++_giRevision, scope);
            _giScheduler.ObserveSource(source); _giKey = key; _giCode = null;
        }
        catch (RenderContractException error) { throw new GameException(error.Code); }
    }
    public DevAutomaticAssetUpdate PollAutomaticAsset(DevCaptureContext context, DevPreviewState accepted, GameScene scene)
    {
        if (_atmosphereController is not null) return PollAtmosphereAsset(context, accepted);
        try
        {
            if (_stagedRenderers is { Completion.IsCompleted: false }) return new(GiObservation("Retiring"), null);
            if (!_giPublicationCleanup.IsCompleted) return new(GiObservation("CancelingPublication"), null);
            ObserveAcceptedGi(context, accepted, scene);
            var scheduler = _giScheduler!;
            if (scheduler.Inspect().Stage == DynamicGiCaptureStage.Canceled) return new(GiObservation("Canceling"), null);
            scheduler.Advance(_giClock.ElapsedMilliseconds); CollectGiCaptures();
            if (_giProof is null && scheduler.TryGetReady(out var ready))
            {
                _giProof = ready; var proof = ready!; _giLastTeardown = proof.Result.CaptureLifetime is { Retained:true }?null:proof.Result.CaptureTeardown; proof.RequireCurrent(_giClock.ElapsedMilliseconds);
                long phase = Stopwatch.GetTimestamp();
                var archive = _probePipelineAsset!; var probe = proof.Result.Probe; var visibility = proof.Result.Visibility;
                _giPublicationScope = _giScopeKey; _giPublicationVisual = accepted.VisualManifestSha256; _giPublicationEpoch = accepted.RenderEpoch;
                _giPublicationBackgroundTimings = [];
                _giPublicationCancellation = new(); var cancellation = _giPublicationCancellation.Token;
                long renderEpoch = accepted.RenderEpoch;
                _giPublicationTask = Task.Run(() => PrepareGiCpuPublication(archive, probe, visibility, renderEpoch, cancellation), cancellation);
                _giPublicationOwnerTimings = [new("giPublicationBegin", Stopwatch.GetElapsedTime(phase).TotalMilliseconds,
                    "Runner owner starts one private immutable complete-pair CPU publication", 0)];
            }
            if (_giPublicationTask is { } publication)
            {
                // RequireCurrent belongs to the Runner/scheduler owner, never the CPU task.
                _giProof!.RequireCurrent(_giClock.ElapsedMilliseconds);
                if (!publication.IsCompleted) return new(GiObservation("Publishing"), null);
                var prepared = publication.GetAwaiter().GetResult();
                if (_giPublicationScope != _giScopeKey || _giPublicationVisual != accepted.VisualManifestSha256
                    || _giPublicationEpoch != accepted.RenderEpoch)
                    throw new GameException("DEV_RENDER_EPOCH_STALE");
                _giCandidate = prepared.Candidate; _giPublicationBackgroundTimings = prepared.BackgroundTimings;
                _giPublicationTask = null; _giPublicationCancellation?.Dispose(); _giPublicationCancellation = null;
            }
            return new(GiObservation(), _giCandidate);
        }
        catch (RenderContractException error)
        { _giCode = error.Code; CompleteAutomaticAsset(false, error.Code); return new(GiObservation(), null); }
        catch (GameException error)
        { _giCode = error.Code; CompleteAutomaticAsset(false, error.Code); return new(GiObservation(), null); }
        catch (OperationCanceledException)
        { _giCode = "DEV_ASSET_CANCELED"; CompleteAutomaticAsset(false, _giCode); return new(GiObservation(), null); }
    }
    public void ValidateAutomaticAsset(DevCaptureContext context, DevPreviewState accepted, GameScene scene)
    {
        if (_atmosphereController is not null)
        {
            if (_atmosphereProof is null) throw new GameException("ATMOSPHERE_RUNTIME_REQUEST_IDENTITY");
            RequireAtmospherePublication(context, accepted); return;
        }
        try { if (_giProof is null) throw new GameException("DYNAMIC_GI_CAPTURE_GENERATION_STALE"); ObserveAcceptedGi(context, accepted, scene); RequireAutomaticGiPublication(); }
        catch (RenderContractException error) { throw new GameException(error.Code); }
    }
    private void RequireAutomaticGiPublication()
    {
        RequireAtmospherePublication();
        if (_giProof is null) return;
        _giValidatedClock = _giClock.ElapsedMilliseconds;
        try { _giProof.RequireCurrent(_giValidatedClock); }
        catch (RenderContractException error) { throw new GameException(error.Code); }
    }
    public void CompleteAutomaticAsset(bool applied, string? code)
    {
        if (_atmosphereController is not null) { CompleteAtmosphereAsset(applied, code); return; }
        if (_giProof is null) return;
        CancelGiCpuPublication();
        if (applied) _giScheduler!.AcceptReady(_giValidatedClock);
        else { _giCode = code; if (_giScheduler!.Inspect().Stage == DynamicGiCaptureStage.Ready) _giScheduler.RejectReady(code ?? "DEV_ASSET_REJECTED"); }
        _giCandidate = null; _giProof = null;
        WriteGiObservation();
    }
    private DevAutomaticAssetObservation GiObservation(string? stage = null)
    {
        var value = _giScheduler?.Inspect(); var receipt = value?.LastPublication;
        return new(stage ?? value?.Stage.ToString() ?? "Idle", _giCode ?? value?.Code, value?.CurrentSourceRevision ?? 0,
            value?.PublishedGenerations ?? 0, receipt?.CapturedSourceSha256, _giScheduler?.CurrentSource?.SourceInputSha256,
            receipt?.SourceAgeTicks ?? 0, receipt?.SnapshotLagAllowed ?? false);
    }
    private void CollectGiCaptures()
    {
        var inspection=_giScheduler?.Inspect();
        if(inspection?.CaptureContext is{} context)
        {
            if(!_giCaptureContexts.ContainsKey(context.ContextId)&&_giCaptureContexts.Count==16)_giCaptureContexts.Remove(_giCaptureContexts.Keys.First());
            _giCaptureContexts[context.ContextId]=context;
        }
        var capture = inspection?.LastCapture;
        if (capture is not { Finished: true, Update.CaptureResources: { } resources } || ReferenceEquals(capture, _giRecordedCapture)) return;
        _giRecordedCapture = capture;
        if(capture.Update?.CaptureLifetime is{} lifetime)
        {
            if(_giCaptureLifetimes.Count==16)_giCaptureLifetimes.Dequeue();
            _giCaptureLifetimes.Enqueue(lifetime);
            // Context-owned resources are reported by its unique retirement ledger, including failed generations.
            return;
        }
        if (_giCaptureTeardowns.Count == 16) _giCaptureTeardowns.Dequeue();
        _giCaptureTeardowns.Enqueue(resources);
    }
    private void WriteGiObservation()
    {
        CollectGiCaptures(); Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory, "automatic-gi-capture-teardowns.json"), JsonSerializer.Serialize(_giCaptureTeardowns.ToArray(), DevelopmentAutomaticGiJson.Default.ForwardNativeResourcesArray), DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"automatic-gi-capture-contexts.json"),JsonSerializer.Serialize(_giCaptureContexts.Values.ToArray(),DevelopmentAutomaticGiJson.Default.DynamicProbeCaptureContextObservationArray),DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(_evidenceDirectory,"automatic-gi-capture-lifetimes.json"),JsonSerializer.Serialize(_giCaptureLifetimes.ToArray(),DevelopmentAutomaticGiJson.Default.DynamicProbeCaptureLifetimeArray),DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(_evidenceDirectory, "automatic-gi.json"), JsonSerializer.Serialize(GiObservation(),
            DevelopmentJson.Default.DevAutomaticAssetObservation), DevelopmentFormat.Utf8);
        if (_giLastTeardown is { } teardown)
            File.WriteAllText(Path.Combine(_evidenceDirectory, "automatic-gi-capture-teardown.json"),
                JsonSerializer.Serialize(teardown, DevelopmentAutomaticGiJson.Default.ForwardNativeResources), DevelopmentFormat.Utf8);
    }
    private void DisposeAutomaticGi()
    { CancelGiCpuPublication(); _giScheduler?.Dispose(); _giScheduler?.Completion.GetAwaiter().GetResult(); _giPublicationCleanup.GetAwaiter().GetResult(); WriteGiObservation(); _giProof = null; _giCandidate = null; }

    private static GiCpuPublication PrepareGiCpuPublication(StaticProbePipelineAsset archive, StaticProbeAsset probe,
        StaticProbeVisibilityAsset visibility, long renderEpoch, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested(); long phase = Stopwatch.GetTimestamp();
        var next = archive.WithProbe(probe, visibility);
        double withProbeMilliseconds = Stopwatch.GetElapsedTime(phase).TotalMilliseconds;
        cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp(); byte[] bytes = next.Save();
        double saveMilliseconds = Stopwatch.GetElapsedTime(phase).TotalMilliseconds;
        cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp(); string hash = GameFormat.Hash(bytes);
        var candidate = new DevAssetCandidate(Guid.NewGuid().ToString("D"), "render-pipeline", "render-pipeline", next.Inspect().Version + 1,
            hash, hash, bytes.Length, "Accepted Scene dynamic GI complete pair", Convert.ToBase64String(bytes), renderEpoch,
            "Automatic GI publication; actual Capture source proof retained in Runner");
        cancellation.ThrowIfCancellationRequested();
        return new(candidate, [
            new("giPublicationWithProbe", withProbeMilliseconds, "Private immutable complete-pair CPU publication", 0),
            new("giPublicationSave", saveMilliseconds, "Private immutable complete-pair CPU publication", 0),
            new("giPublicationCandidate", Stopwatch.GetElapsedTime(phase).TotalMilliseconds, "Private immutable candidate metadata and payload encoding", 0)]);
    }
    private void CancelGiCpuPublication()
    {
        var publication = _giPublicationTask;
        _giPublicationTask = null; _giPublicationCancellation?.Cancel(); _giPublicationCancellation?.Dispose(); _giPublicationCancellation = null;
        if (publication is not null)
            _giPublicationCleanup = publication.ContinueWith(finished => { _ = finished.Exception; },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _giPublicationScope = _giPublicationVisual = null;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentAutomaticGiConfiguration))]
[JsonSerializable(typeof(ForwardNativeResources))]
[JsonSerializable(typeof(ForwardNativeResources[]))]
[JsonSerializable(typeof(DynamicProbeCaptureContextObservation[]))]
[JsonSerializable(typeof(DynamicProbeCaptureLifetime[]))]
internal partial class DevelopmentAutomaticGiJson : JsonSerializerContext;
