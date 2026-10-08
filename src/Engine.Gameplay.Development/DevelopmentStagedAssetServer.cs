using System.Diagnostics;

namespace Engine.Gameplay.Development;

public sealed partial class DevelopmentServer
{
    private string? stagedAssetToken;
    private DevAssetCandidate? stagedAssetCandidate;
    private string? stagedAssetManifest;
    private long stagedAssetEpoch;
    private long stagedAssetCodeEpoch, stagedAssetSimEpoch;
    private string? stagedAssetBranch;
    private bool stagedAutomaticAsset;
    private bool stagedBackgroundAsset;
    private readonly List<DevTiming> stagedCommitTimings = [];

    public DevStagedAssetReply ExecuteStagedAsset(DevRequest request)
    {
        Owner(); var before = session.PreviewState(); var clock = Stopwatch.StartNew();
        DevAutomaticAssetObservation? automatic = null;
        var phases = new List<DevTiming>(8);
        T Measure<T>(string phase, Func<T> work)
        {
            long started = Stopwatch.GetTimestamp();
            try { return work(); }
            finally { phases.Add(new(phase, Stopwatch.GetElapsedTime(started).TotalMilliseconds, "Runner owner synchronous preparation", 0)); }
        }
        string status = "ok"; string? code = null, token = request.GpuToken; DevAssetPreparation? preparation = null;
        try
        {
            ValidateRequest(request);
            if (assets is not IDevStagedAssetProvider provider) throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
            if (request.Action is "assetPrepare" or "automaticAssetPoll")
            {
                DevAssetCandidate? candidate = request.AssetCandidate;
                if (request.Action == "automaticAssetPoll")
                {
                    if (provider is not IDevAutomaticAssetProvider { AutomaticAssetUpdatesEnabled: true } live)
                        throw new GameException("DEV_AUTOMATIC_ASSET_UNSUPPORTED");
                    if (stagedAssetToken is not null) throw new GameException("DEV_STAGED_ASSET_BUSY");
                    var update = Measure("automatic-source-and-publication", () => live.PollAutomaticAsset(Context(request.Sequence), before, session.AcceptedScene()));
                    automatic = update.Observation; candidate = update.Candidate;
                }
                if (candidate is not null)
                {
                    if (stagedAssetToken is not null) throw new GameException("DEV_STAGED_ASSET_BUSY");
                    stagedAutomaticAsset = request.Action == "automaticAssetPoll";
                    if (stagedAutomaticAsset) Measure("automatic-freshness", () => { ValidateAutomaticAsset(request.Sequence); return true; });
                    var snapshot = Measure("snapshot", session.Snapshot);
                    stagedBackgroundAsset = provider is IDevBackgroundStagedAssetProvider;
                    if (provider is IDevBackgroundStagedAssetProvider background)
                        token = Measure("provider-background-begin", () => background.BeginBackgroundAssetPreparation(Context(request.Sequence), snapshot, candidate));
                    else
                    {
                        var visual = Measure("asset-prepare", () => assets.Prepare(candidate, snapshot));
                        var next = Measure("prepare-visual", () => session.PrepareVisual(visual, snapshot.State.RenderEpoch + 1));
                        token = Measure("provider-begin", () => provider.BeginAssetPreparation(Context(request.Sequence), snapshot, next.Snapshot, candidate));
                    }
                    stagedAssetToken = token; stagedAssetCandidate = candidate with { };
                    stagedAssetEpoch = snapshot.State.RenderEpoch; stagedAssetManifest = snapshot.State.Visual.ManifestSha256;
                    stagedAssetCodeEpoch = snapshot.State.CodeEpoch; stagedAssetSimEpoch = snapshot.State.SimEpoch; stagedAssetBranch = snapshot.State.BranchId;
                    preparation = provider.InspectAssetPreparation(token);
                }
            }
            else
            {
                RequireStagedAssetToken(token);
                if (stagedAutomaticAsset && request.Action != "assetCancel") ValidateAutomaticAsset(request.Sequence);
                preparation = provider.InspectAssetPreparation(token!);
                if (request.Action == "assetCancel")
                { provider.CancelAssetPreparation(token!); FinishAutomaticAsset(false, "DEV_ASSET_CANCELED"); ClearStagedAsset(); preparation = provider.InspectAssetPreparation(token!); }
                else if (request.Action != "assetPoll") throw new GameException("DEV_IPC_ACTION");
            }
        }
        catch (GameException error)
        {
            status = "rejected"; code = error.Code;
            if (stagedAutomaticAsset)
            {
                if (stagedAssetToken is { } failed) ((IDevStagedAssetProvider)assets!).CancelAssetPreparation(failed);
                FinishAutomaticAsset(false, error.Code); ClearStagedAsset();
            }
        }
        clock.Stop();
        return new(1, request.Sequence, runId, generation, Environment.ProcessId, status, code, build.BuildHash,
            source.SourceScopeSha256, before.GameStateSha256, session.PreviewState(), token, preparation,
            [new(request.Action, clock.Elapsed.TotalMilliseconds, "private asset preparation metadata; accepted state and image remain unchanged", 0)])
            { Automatic = automatic, OwnerPhaseTimings = phases.ToArray() };
    }
    private void ValidateAutomaticAsset(int sequence)
    {
        try { ((IDevAutomaticAssetProvider)assets!).ValidateAutomaticAsset(Context(sequence), session.PreviewState(), session.AcceptedScene()); }
        catch (GameException error)
        {
            if (stagedAssetToken is { } token) ((IDevStagedAssetProvider)assets!).CancelAssetPreparation(token);
            FinishAutomaticAsset(false, error.Code); ClearStagedAsset(); throw;
        }
    }
    private void FinishAutomaticAsset(bool applied, string? code)
    {
        if (!stagedAutomaticAsset) return;
        ((IDevAutomaticAssetProvider)assets!).CompleteAutomaticAsset(applied, code); stagedAutomaticAsset = false;
    }
    private void RequireStagedAssetToken(string? token)
    {
        if (token is null || token != stagedAssetToken || !Guid.TryParseExact(token, "D", out _)) throw new GameException("DEV_STAGED_ASSET_TOKEN");
    }
    private void ClearStagedAsset()
    {
        stagedAssetToken = null; stagedAssetCandidate = null; stagedAssetManifest = null; stagedAssetEpoch = 0;
        stagedAssetCodeEpoch = 0; stagedAssetSimEpoch = 0; stagedAssetBranch = null;
        stagedBackgroundAsset = false;
    }
    private void RequireStagedAssetGeneration(DevSnapshot before)
    {
        if (before.State.CodeEpoch != stagedAssetCodeEpoch || before.State.SimEpoch != stagedAssetSimEpoch || before.State.BranchId != stagedAssetBranch)
        {
            ((IDevStagedAssetProvider)assets!).CancelAssetPreparation(stagedAssetToken!); FinishAutomaticAsset(false, "DEV_STAGED_ASSET_GENERATION_CHANGED"); ClearStagedAsset();
            throw new GameException("DEV_STAGED_ASSET_GENERATION_CHANGED");
        }
    }
    private void ValidateStagedAssetCommit(DevRequest request, DevSnapshot before)
    {
        if (assets is not IDevStagedAssetProvider provider) throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
        RequireStagedAssetToken(request.GpuToken);
        if (before.State.RenderEpoch != stagedAssetEpoch || before.State.Visual.ManifestSha256 != stagedAssetManifest)
            throw new GameException("DEV_RENDER_EPOCH_STALE");
        RequireStagedAssetGeneration(before);
        if (stagedAutomaticAsset) ValidateAutomaticAsset(request.Sequence);
        var status = provider.InspectAssetPreparation(request.GpuToken!);
        if (!status.Ready) throw new GameException(status.Code ?? "DEV_STAGED_ASSET_NOT_READY");
    }
    private (DevAssetApply Apply, DevPreparedState Prepared) CommitStagedAsset(DevRequest request, DevSnapshot before)
    {
        stagedCommitTimings.Clear();
        T MeasureCommit<T>(string phase, Func<T> work)
        {
            long started = Stopwatch.GetTimestamp();
            try { return work(); }
            finally { stagedCommitTimings.Add(new(phase, Stopwatch.GetElapsedTime(started).TotalMilliseconds, "latest full-State asset adoption")); }
        }
        if (assets is not IDevStagedAssetProvider provider) throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
        RequireStagedAssetToken(request.GpuToken);
        if (before.State.RenderEpoch != stagedAssetEpoch || before.State.Visual.ManifestSha256 != stagedAssetManifest)
            throw new GameException("DEV_RENDER_EPOCH_STALE");
        RequireStagedAssetGeneration(before);
        var candidate = stagedAssetCandidate!;
        var visual = MeasureCommit("commit-visual", () => stagedBackgroundAsset
            ? ((IDevBackgroundStagedAssetProvider)provider).PreparedAssetVisual(request.GpuToken!)
            : assets.Prepare(candidate, before));
        var prepared = MeasureCommit("commit-state", () => session.PrepareVisual(visual, before.State.RenderEpoch + 1));
        var application = MeasureCommit("commit-gpu-and-frame", () => provider.CommitAssetPreparation(Context(request.Sequence), before, prepared.Snapshot, request.GpuToken!));
        if (application.Result.Applied) ClearStagedAsset();
        else FinishAutomaticAsset(false, application.Result.Code);
        return (application, prepared);
    }
}
