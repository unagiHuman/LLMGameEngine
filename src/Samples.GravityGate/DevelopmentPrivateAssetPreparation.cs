using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

public sealed partial class DevelopmentPresentation : IDevBackgroundStagedAssetProvider
{
    private sealed record PrivateVisualAssets(DevVisualContract Visual, ForwardMesh[] Meshes,
        ForwardMaterial[] Materials, DevelopmentPipelinePackage Package, StaticProbePipelineAsset? ProbeArchive,
        AtmospherePipelineAsset? Atmosphere = null);
    private sealed record PrivateStagedResult(DevAssetCandidate Candidate, DevVisualContract BeforeVisual,
        PrivateVisualAssets Assets, DevTiming[] BackgroundTimings);
    private sealed class PrivateStagedPreparation { internal PrivateStagedResult? Result; }
    private PrivateStagedPreparation? _stagedPrivatePreparation;

    /// <summary>This Sample explicitly permits CPU preparation from a private serialized snapshot.
    /// Worker code never reads or writes the accepted visual cache, Session, or GI scheduler.</summary>
    public string BeginBackgroundAssetPreparation(DevCaptureContext context, DevSnapshot before, DevAssetCandidate candidate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_stagedRenderers is not null && !_stagedRenderers.Completion.IsCompleted)
            throw new GameException("DEV_STAGED_ASSET_BUSY");
        if (_renderer is null) throw new GameException("DEV_ASSET_FRAME_NOT_READY");
        if (candidate is null || candidate.Kind != "render-pipeline")
            throw new GameException("DEV_STAGED_ASSET_TARGET_UNSUPPORTED");
        _stagedOwnerTimings.Clear();
        _stagedPreparedBackgroundTimings = [];
        _stagedPublicationOwnerTimings = _giProof is null ? [] : _giPublicationOwnerTimings.ToArray();
        _stagedPublicationBackgroundTimings = _atmosphereProof is not null ? _atmospherePublicationTimings.ToArray()
            : _giProof is null ? [] : _giPublicationBackgroundTimings.ToArray();
        long phase = Stopwatch.GetTimestamp();
        // Strings and scalar candidate fields are immutable. Freeze all mutable snapshot arrays
        // before returning; JSON parsing and full asset validation happen on the private lane.
        var frozenCandidate = candidate with { };
        byte[] snapshotBytes = JsonSerializer.SerializeToUtf8Bytes(before, DevelopmentJson.Default.DevSnapshot);
        if (snapshotBytes.Length > DevelopmentFormat.MaximumBytes) throw new GameException("DEV_PRESENTATION_HASH");
        var initialVisual = CopyVisual(InitialVisual);
        bool includesGpu = _gpuRenderer is not null, gpuDisplayCamera = _gpuDisplayCamera;
        var state = new PrivateStagedPreparation();
        RecordStagedOwnerTiming("stagedFreezeSnapshot", phase);
        try
        {
            phase = Stopwatch.GetTimestamp();
            var set = new PreparedRendererSet(includesGpu ? 2 : 1, cancellation =>
                PreparePrivateStagedRequests(context, snapshotBytes, frozenCandidate, initialVisual,
                    includesGpu, gpuDisplayCamera, state, cancellation),
                new(Path.Combine(_evidenceDirectory, "driver-cache"), 1));
            RecordStagedOwnerTiming("stagedBeginSet", phase);
            _stagedRenderers = set; _stagedToken = Guid.NewGuid().ToString("D"); _stagedCandidate = frozenCandidate;
            _stagedEpoch = before.State.RenderEpoch; _stagedManifest = before.State.Visual.ManifestSha256;
            _stagedCodeEpoch = before.State.CodeEpoch; _stagedSimEpoch = before.State.SimEpoch; _stagedBranch = before.State.BranchId;
            _stagedGpuPending = false; _stagedIncludesGpu = includesGpu; _stagedPrivatePreparation = state;
            _backgroundRetirements.Add((_stagedToken, set)); CollectBackgroundRetirements();
            return _stagedToken;
        }
        catch (RenderContractException error) { throw new GameException(error.Code); }
    }

    public DevVisualContract PreparedAssetVisual(string token)
    {
        var set = RequirePreparedAsset(token);
        var prepared = ReadPrivateStagedResult();
        if (!set.Ready || prepared is null) throw new GameException("DEV_STAGED_ASSET_NOT_READY");
        return CopyVisual(prepared.Assets.Visual);
    }

    private PreparedRendererRequest[] PreparePrivateStagedRequests(DevCaptureContext context,
        byte[] snapshotBytes, DevAssetCandidate candidate, DevVisualContract initialVisual,
        bool includesGpu, bool gpuDisplayCamera, PrivateStagedPreparation state, CancellationToken cancellation)
    {
        try
        {
            var timings = new List<DevTiming>();
            void Record(string operation, long started) => timings.Add(new(operation,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Private staged CPU preparation on renderer background lane", 0));
            cancellation.ThrowIfCancellationRequested(); long phase = Stopwatch.GetTimestamp();
            var before = DevelopmentFormat.Parse(snapshotBytes, DevelopmentJson.Default.DevSnapshot);
            Record("stagedPrivateSnapshotParse", phase);
            cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp();
            var visual = PrepareCore(candidate, before, initialVisual);
            Record("stagedPrivatePrepare", phase);
            cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp();
            // This predicts only the private warming frame. No Session state is published here.
            // The actual latest full state is prepared and validated by the owner at Commit.
            string gameHash = GameFormat.Hash(GameFormat.Canonical(before.State.Game.State));
            var next = before.State with
            {
                Visual = visual, RenderEpoch = checked(before.State.RenderEpoch + 1),
                CommandJournal = [..before.State.CommandJournal,
                    new(before.State.CommandJournal.Length + 1L, "asset", "accepted-visual-update",
                        before.State.Game.State.Tick, gameHash, gameHash, "{}")]
            };
            var snapshot = DevelopmentFormat.Seal(next);
            ValidateStagedAssetSnapshots(before, snapshot, visual, before.State.Visual, visual, initialVisual);
            Record("stagedPrivateValidateSnapshots", phase);
            cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp();
            var assets = DecodePrivateVisual(visual);
            Record("stagedPrivateDecodeVisual", phase);
            cancellation.ThrowIfCancellationRequested(); phase = Stopwatch.GetTimestamp();
            var input = ExtractPrivate(context, snapshot, assets, gpuDisplayCamera);
            Record("stagedPrivateExtract", phase);
            var result = new PrivateStagedResult(candidate, CopyVisual(before.State.Visual), assets, timings.ToArray());
            cancellation.ThrowIfCancellationRequested();
            Volatile.Write(ref state.Result, result);
            return includesGpu
                ? [new(assets.Package, input), new(assets.Package, input, true)]
                : [new(assets.Package, input)];
        }
        catch (GameException error) { throw new RenderContractException(error.Code); }
        catch (Exception error) when (error is FormatException or InvalidOperationException or ArgumentException or NullReferenceException)
        { throw new RenderContractException("DEV_ASSET_SCHEMA"); }
    }

    private PrivateVisualAssets DecodePrivateVisual(DevVisualContract visual)
    {
        var meshes = new[] { "game-sphere", "game-cube", "game-ground" }.Select(id =>
        {
            var asset = visual.Assets.Single(a => a.Kind == "mesh" && a.StableId == id);
            return ForwardReloadPayload.DecodeMesh(id, Convert.FromBase64String(asset.PayloadBase64), asset.SourceSha256);
        }).ToArray();
        var materials = _baseMaterials.Select(material =>
        {
            var asset = visual.Assets.Single(a => a.Kind == "texture" && a.StableId == material.Id);
            return ForwardTexturePayload.Apply(material, Convert.FromBase64String(asset.PayloadBase64), asset.EncodingVersion, asset.CookedSha256);
        }).ToArray();
        var pipeline = visual.Assets.SingleOrDefault(a => a.Kind == "render-pipeline")
            ?? throw new GameException("DEV_STAGED_PIPELINE_REQUIRED");
        byte[] bytes = Convert.FromBase64String(pipeline.PayloadBase64);
        var archive = pipeline.EncodingVersion is 2 or 3 or 6 ? ReadProbePipeline(pipeline.EncodingVersion, bytes) : null;
        var atmosphere = pipeline.EncodingVersion == 4 ? AtmospherePipelineAsset.Load(bytes) : null;
        var package = atmosphere?.Package ?? archive?.Package ?? ReadPipeline(pipeline.EncodingVersion, bytes);
        RequireWaterVisual(visual,package);return new(CopyVisual(visual), meshes, materials, package, archive, atmosphere);
    }

    private ForwardFrameInput ExtractPrivate(DevCaptureContext context, DevSnapshot snapshot,
        PrivateVisualAssets assets, bool gpuDisplayCamera)
    {
        if (context is null || context.Build is null || context.Source is null || context.ProcessId != Environment.ProcessId
            || context.Build.ProcessId != Environment.ProcessId || context.RunnerGeneration <= 0 || context.RequestSequence < 0
            || context.FrameSequence <= 0 || !GameFormat.IsHash(context.Build.BuildHash))
            throw new GameException("DEV_CAPTURE_CONTEXT");
        var game = snapshot.State.Game.State;
        var binding = new ForwardBinding(context.RunId, context.Build.BuildHash, DevelopmentFormat.Canonical(snapshot.State),
            snapshot.StateSha256, snapshot.State.Visual.ManifestSha256, checked((int)game.Tick),
            checked((uint)snapshot.State.SimEpoch), checked((uint)snapshot.State.RenderEpoch));
        if(_waterConfiguration is not null)return WaterInput(game,binding,assets.Meshes,assets.Materials);
        var input = Input(game, snapshot.State.RuntimeScene, snapshot.State.Goal.GoalThresholdRaw, binding,
            assets.Meshes, assets.Materials, gpuDisplayCamera);
        return assets.Atmosphere?.ApplySun(input) ?? input;
    }

    private PrivateStagedResult? ReadPrivateStagedResult()
    {
        var state = _stagedPrivatePreparation;
        return state is null ? null : Volatile.Read(ref state.Result);
    }
    private void ReleasePrivateStagedPreparation()
    {
        if (ReadPrivateStagedResult() is { } prepared) _stagedPreparedBackgroundTimings = prepared.BackgroundTimings.ToArray();
        _stagedPrivatePreparation = null;
    }
    private void AcceptPrivateVisual(PrivateVisualAssets assets, long renderEpoch)
    {
        _cachedMeshes = assets.Meshes; _cachedMaterials = assets.Materials; _pipelinePackage = assets.Package;
        _probePipelineAsset = assets.ProbeArchive; _atmospherePipeline = assets.Atmosphere;
        _cachedVisualHash = assets.Visual.ManifestSha256; _cachedRenderEpoch = renderEpoch;
    }
    private static DevVisualContract CopyVisual(DevVisualContract visual) => visual with { Assets = visual.Assets.ToArray() };
    private static bool SameVisual(DevVisualContract first, DevVisualContract second)
        => first.SchemaVersion == second.SchemaVersion && first.ManifestSha256 == second.ManifestSha256
            && first.Assets.SequenceEqual(second.Assets);
}
