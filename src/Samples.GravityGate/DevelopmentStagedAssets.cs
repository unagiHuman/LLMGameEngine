using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

internal sealed record DevelopmentBackgroundRetirement(string Token, string Stage, string? Code,
    double SetupAndValidationMilliseconds, double TeardownMilliseconds, ForwardNativeResources[] Teardowns,
    PreparedRendererRetirement[] Retirements, PreparedRendererSetup[] Setups);

public sealed partial class DevelopmentPresentation : IDevStagedAssetProvider
{
    private PreparedRendererSet? _stagedRenderers;
    private string? _stagedToken, _stagedManifest;
    private long _stagedEpoch;
    private long _stagedCodeEpoch, _stagedSimEpoch;
    private string? _stagedBranch;
    private DevAssetCandidate? _stagedCandidate;
    private bool _stagedGpuPending;
    private bool _stagedIncludesGpu;
    private DevelopmentGpuRenderOwner? _retiredGpuRenderer;
    private Guid? _retiredGpuConnection;
    private long _retiredGpuEpoch;
    private readonly List<(string Token, PreparedRendererSet Set)> _backgroundRetirements = [];
    private readonly Queue<DevelopmentBackgroundRetirement> _completedBackgroundRetirements = [];
    private long _backgroundRetirementCompleted, _backgroundRetirementDropped;
    private readonly List<DevTiming> _stagedOwnerTimings = [];
    private DevTiming[] _stagedPublicationOwnerTimings = [];
    private DevTiming[] _stagedPublicationBackgroundTimings = [];
    private DevTiming[] _stagedPreparedBackgroundTimings = [];

    public string BeginAssetPreparation(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, DevAssetCandidate candidate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stagedRenderers is not null && !_stagedRenderers.Completion.IsCompleted) throw new GameException("DEV_STAGED_ASSET_BUSY");
        _stagedOwnerTimings.Clear();
        _stagedPrivatePreparation = null;
        _stagedPreparedBackgroundTimings = [];
        _stagedPublicationOwnerTimings = _giProof is null ? [] : _giPublicationOwnerTimings.ToArray();
        _stagedPublicationBackgroundTimings = _atmosphereProof is not null ? _atmospherePublicationTimings.ToArray()
            : _giProof is null ? [] : _giPublicationBackgroundTimings.ToArray();
        long phase = Stopwatch.GetTimestamp();
        candidate = CopyCandidate(candidate);
        RecordStagedOwnerTiming("stagedCopyCandidate", phase);
        if (candidate.Kind != "render-pipeline") throw new GameException("DEV_STAGED_ASSET_TARGET_UNSUPPORTED");
        phase = Stopwatch.GetTimestamp(); var visual = Prepare(candidate, before);
        RecordStagedOwnerTiming("stagedPrepare", phase);
        phase = Stopwatch.GetTimestamp(); ValidateStagedAssetSnapshots(before, prepared, visual);
        RecordStagedOwnerTiming("stagedValidateSnapshots", phase);
        if (_renderer is null) throw new GameException("DEV_ASSET_FRAME_NOT_READY");
        try
        {
            phase = Stopwatch.GetTimestamp(); var input = Extract(context, prepared); var package = _pipelinePackage ?? throw new GameException("DEV_STAGED_PIPELINE_REQUIRED");
            RecordStagedOwnerTiming("stagedExtract", phase);
            bool includesGpu = _gpuRenderer is not null;
            var requests = includesGpu
                ? new[] { new PreparedRendererRequest(package, input), new PreparedRendererRequest(package, input, true) }
                : new[] { new PreparedRendererRequest(package, input) };
            phase = Stopwatch.GetTimestamp(); var set = new PreparedRendererSet(requests, new(Path.Combine(_evidenceDirectory, "driver-cache"), 1));
            RecordStagedOwnerTiming("stagedBeginSet", phase);
            _stagedRenderers = set; _stagedToken = Guid.NewGuid().ToString("D"); _stagedCandidate = candidate;
            _stagedEpoch = before.State.RenderEpoch; _stagedManifest = before.State.Visual.ManifestSha256;
            _stagedCodeEpoch = before.State.CodeEpoch; _stagedSimEpoch = before.State.SimEpoch; _stagedBranch = before.State.BranchId;
            _stagedGpuPending = false; _stagedIncludesGpu = includesGpu; _backgroundRetirements.Add((_stagedToken, set));
            CollectBackgroundRetirements(); return _stagedToken;
        }
        catch (RenderContractException error) { throw new GameException(error.Code); }
        finally
        {
            phase = Stopwatch.GetTimestamp(); CacheVisual(before.State.Visual, before.State.RenderEpoch);
            RecordStagedOwnerTiming("stagedRestoreCache", phase);
        }
    }
    private void RecordStagedOwnerTiming(string operation, long started)
    {
        if (_stagedOwnerTimings.Count < 9)
            _stagedOwnerTimings.Add(new(operation, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                "Runner owner synchronous staged preparation", 0));
    }
    private PreparedRendererSet RequirePreparedAsset(string token)
    {
        if (token != _stagedToken || _stagedRenderers is null) throw new GameException("DEV_STAGED_ASSET_TOKEN");
        return _stagedRenderers;
    }
    private void ValidateStagedAssetSnapshots(DevSnapshot before, DevSnapshot prepared, DevVisualContract visual,
        DevVisualContract? knownBeforeVisual = null, DevVisualContract? knownPreparedVisual = null,
        DevVisualContract? frozenInitialVisual = null)
    {
        ValidateSnapshot(before, knownBeforeVisual, frozenInitialVisual); ValidateSnapshot(prepared, knownPreparedVisual, frozenInitialVisual);
        if (prepared.State.Visual.ManifestSha256 != visual.ManifestSha256 || prepared.State.RenderEpoch != before.State.RenderEpoch + 1
            || JsonSerializer.Serialize(before.State.Game, GameJson.Default.GameSave) != JsonSerializer.Serialize(prepared.State.Game, GameJson.Default.GameSave)
            || prepared.State.CodeEpoch != before.State.CodeEpoch || prepared.State.SimEpoch != before.State.SimEpoch || prepared.State.Goal != before.State.Goal)
            throw new GameException("DEV_ASSET_PREPARED_STATE");
    }
    public DevAssetPreparation InspectAssetPreparation(string token)
    {
        var set = RequirePreparedAsset(token); CollectBackgroundRetirements(); var inspection = set.Inspect();
        return new(inspection.Stage.ToString(), set.Ready, inspection.Finished, inspection.Code,
            inspection.SetupAndValidationMilliseconds, inspection.TeardownMilliseconds)
        {
            OwnerTimings = _stagedPublicationOwnerTimings.Concat(_stagedOwnerTimings).Take(12).ToArray(),
            BackgroundTimings = _stagedPublicationBackgroundTimings.Concat(ReadPrivateStagedResult()?.BackgroundTimings ?? _stagedPreparedBackgroundTimings).Take(12).ToArray()
        };
    }
    public void CancelAssetPreparation(string token)
    {
        var set = RequirePreparedAsset(token);
        if (_stagedGpuPending) throw new GameException("DEV_STAGED_ASSET_ALREADY_COMMITTED");
        set.Dispose(); ReleasePrivateStagedPreparation(); CollectBackgroundRetirements();
    }
    public DevAssetApply CommitAssetPreparation(DevCaptureContext context, DevSnapshot before, DevSnapshot prepared, string token)
    {
        var set = RequirePreparedAsset(token); var candidate = _stagedCandidate!;
        if (before.State.RenderEpoch != _stagedEpoch || before.State.Visual.ManifestSha256 != _stagedManifest)
            throw new GameException("DEV_RENDER_EPOCH_STALE");
        if (before.State.CodeEpoch != _stagedCodeEpoch || before.State.SimEpoch != _stagedSimEpoch || before.State.BranchId != _stagedBranch)
        {
            set.Dispose(); ReleasePrivateStagedPreparation(); CollectBackgroundRetirements();
            throw new GameException("DEV_STAGED_ASSET_GENERATION_CHANGED");
        }
        if (!set.Ready) throw new GameException("DEV_STAGED_ASSET_NOT_READY");
        ForwardRenderer? next = null; DevFrameBundle bundle; DevAssetResult result;
        try
        {
            var privatePreparation = ReadPrivateStagedResult();
            if (privatePreparation is not null && (privatePreparation.Candidate != candidate
                || !SameVisual(before.State.Visual, privatePreparation.BeforeVisual)
                || !SameVisual(prepared.State.Visual, privatePreparation.Assets.Visual)))
                throw new GameException("DEV_STAGED_ASSET_PREPARED_VISUAL_STALE");
            var visual = privatePreparation?.Assets.Visual ?? Prepare(candidate, before);
            ValidateStagedAssetSnapshots(before, prepared, visual, privatePreparation?.BeforeVisual, privatePreparation?.Assets.Visual);
            var input = privatePreparation is null ? Extract(context, prepared)
                : ExtractPrivate(context, prepared, privatePreparation.Assets, _gpuDisplayCamera);
            next = set.TakeCandidate(0);
            if (next.HasColorHistory || next.InspectRenderMotion() is not null) next.ResetTemporalHistory("pipeline-candidate");
            UpdateWaterTime(next,input);var capture = next.CapturePipelineDevelopment(input); var observation = next.DevelopmentObservation();
            bundle = Bundle(context, prepared, capture, PipelineObservation(observation, capture, next));
            DevelopmentServer.ValidateFrame(bundle, context, prepared);
            result = new(true, null, candidate.TxId, prepared.State.Visual, prepared.State.RenderEpoch,
                JsonSerializer.Serialize(observation with { ShadowDepthFloat32LittleEndianBase64 = null }, ForwardReloadJson.Default.ForwardReloadObservation));
            ValidateReplyBudget(context, prepared, bundle, result);
            RequireAutomaticGiPublication();
        }
        catch (Exception error) when (error is GameException or RenderContractException or InvalidDataException or IOException or InvalidOperationException)
        {
            if (next is not null) set.RejectCandidate(0);
            set.Dispose(); ReleasePrivateStagedPreparation(); CacheVisual(before.State.Visual, before.State.RenderEpoch);
            string code = error is GameException game ? game.Code : error is RenderContractException contract ? contract.Code : error.GetType().Name;
            return new(new(false, code, candidate.TxId, before.State.Visual, before.State.RenderEpoch, "{}"), CopyFrame(_lastFrame!));
        }
        set.CommitRetire(0, _renderer!);
        if (ReadPrivateStagedResult() is { } acceptedPrivate)
        { AcceptPrivateVisual(acceptedPrivate.Assets, prepared.State.RenderEpoch); ReleasePrivateStagedPreparation(); }
        _renderer = next; _historyBranch = prepared.State.BranchId; _preparedPreview = null; _lastFrame = bundle;
        _stagedGpuPending = _stagedIncludesGpu;
        RecordReadback("pipeline-full", prepared.State.Game.State.Tick, prepared.State.RenderEpoch, Convert.FromBase64String(bundle.ColorRgbaBase64));
        CollectBackgroundRetirements(); return new(result, CopyFrame(bundle));
    }
    private void CollectBackgroundRetirements()
    {
        bool changed = false;
        for (int i = 0; i < _backgroundRetirements.Count;)
        {
            var entry = _backgroundRetirements[i];
            if (!entry.Set.Completion.IsCompleted) { i++; continue; }
            var value = entry.Set.Inspect();
            var receipt = new DevelopmentBackgroundRetirement(entry.Token, value.Stage.ToString(), value.Code,
                value.SetupAndValidationMilliseconds, value.TeardownMilliseconds, value.Teardowns, value.Retirements, value.Setups);
            _backgroundRetirements.RemoveAt(i);
            if (_completedBackgroundRetirements.Count == 16) { _completedBackgroundRetirements.Dequeue(); _backgroundRetirementDropped++; }
            _completedBackgroundRetirements.Enqueue(receipt); _backgroundRetirementCompleted++; changed = true;
        }
        if (!changed) return;
        Directory.CreateDirectory(_evidenceDirectory);
        File.WriteAllText(Path.Combine(_evidenceDirectory, "background-renderer-retirements.json"),
            JsonSerializer.Serialize(_completedBackgroundRetirements.ToArray(), DevelopmentStagedPresentationJson.Default.DevelopmentBackgroundRetirementArray), DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(_evidenceDirectory, "background-retirement-summary.json"),
            JsonSerializer.Serialize(new DevelopmentBackgroundRetirementSummary(_backgroundRetirementCompleted, _backgroundRetirementDropped,
                _completedBackgroundRetirements.Count, 16), DevelopmentStagedPresentationJson.Default.DevelopmentBackgroundRetirementSummary), DevelopmentFormat.Utf8);
    }
    private void DisposeStagedAssets()
    {
        _stagedRenderers?.Dispose();
        if (_retiredGpuRenderer is { } old)
        { var connection=_retiredGpuConnection; _retiredGpuRenderer = null; _retiredGpuConnection = null; Retire(old, _retiredGpuEpoch, "gpu-disconnected-before-background-adoption",connection); }
        foreach (var entry in _backgroundRetirements) entry.Set.Completion.GetAwaiter().GetResult();
        CollectBackgroundRetirements(); ReleasePrivateStagedPreparation();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(DevelopmentBackgroundRetirement[]))]
[JsonSerializable(typeof(DevelopmentBackgroundRetirementSummary))]
internal partial class DevelopmentStagedPresentationJson : JsonSerializerContext;
internal sealed record DevelopmentBackgroundRetirementSummary(long Completed, long Dropped, int Retained, int Capacity);
