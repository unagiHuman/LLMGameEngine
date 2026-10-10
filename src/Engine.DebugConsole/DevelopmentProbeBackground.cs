#if ENABLE_PROBE_AUTHORING
using System.Diagnostics;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed partial class DevelopmentGameViewHost
{
    private Task<DevelopmentPreparedProbeAuthoring>? probeBackgroundTask;
    private DevelopmentPreparedProbeAuthoring? probeBackgroundResult;
    private DevelopmentClient? probeBackgroundClient;
    private StaticProbePipelineAsset? probeBackgroundArchive;
    private Stopwatch? probeBackgroundClock;
    private string? probeBackgroundToken;
    private long probeNextPoll;
    private long probeBackgroundCodeEpoch, probeBackgroundSimEpoch;
    private string? probeBackgroundBranch;
    private bool probePrepareSent;
    private bool ProbeAuthoringBackgroundPending => probeBackgroundTask is not null || probeBackgroundResult is not null;

    private void StartProbeAuthoringBackground(bool bake)
    {
        if (ProbeAuthoringBackgroundPending) throw new GameException("DEV_PROBE_AUTHORING_BUSY");
        if (bake && Controller.Client.Accepted.Capabilities.StagedAssetReload != true) throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
        var clock = Stopwatch.StartNew(); var prior = DevelopmentProbePipelineAssets.Archive(Controller.Client.Accepted);
        StaticProbeAuthoringRequest request;
        try { request = ProbeAuthoringRequest(); }
        catch (GameException error)
        {
            LastError = error.Code;
            RecordProbeAuthoring(new(bake ? "bake" : "inspect", "rejected", error.Code, ReadText(probeAuthorFields["id"]),
                prior.ContentSha256, null, null, Controller.Client.CurrentView.RenderEpoch, 0, clock.Elapsed.TotalMilliseconds, []));
            UpdateInspector(); return;
        }
        LastError = null; probeBackgroundClock = clock; probeBackgroundArchive = prior; probeBackgroundClient = Controller.Client;
        probeBackgroundToken = null; probePrepareSent = false; probeNextPoll = 0;
        int ordinal = ++probeAuthorOrdinal; var view = Controller.Client.CurrentView; long epoch = view.RenderEpoch;
        probeBackgroundCodeEpoch = view.CodeEpoch; probeBackgroundSimEpoch = view.SimEpoch; probeBackgroundBranch = view.BranchId;
        probeBackgroundTask = Task.Run(() => PrepareProbeAuthoring(prior, request, bake, ordinal, epoch));
        probeAuthorStatus = "\r\nProbe authoring: preparing private Capture and lighting while Play continues.";
        nint target = window;
        _ = probeBackgroundTask.ContinueWith(_ => NativeWindow.Post(target, NativeWindow.WorkCompleted, 0, 0), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        UpdateInspector();
    }
    private void PollProbeAuthoringBackground()
    {
        if (disposed || Controller.Client.Exited) return;
        if (probeBackgroundTask is { IsCompleted: true } task)
        {
            probeBackgroundTask = null;
            try { probeBackgroundResult = task.GetAwaiter().GetResult(); }
            catch (Exception error)
            {
                LastError = error.GetType().Name + ":" + error.Message; ClearProbeAuthoringBackground(); UpdateInspector(); return;
            }
            if (probeBackgroundResult.Candidate is null) { FinishProbeAuthoringBackground(probeBackgroundResult.Attempt); return; }
        }
        var prepared = probeBackgroundResult;
        if (prepared is null || pending is not null) return;
        var client = probeBackgroundClient!; var prior = probeBackgroundArchive!;
        bool sourceGenerationChanged = client.CurrentView.CodeEpoch != probeBackgroundCodeEpoch
            || client.CurrentView.SimEpoch != probeBackgroundSimEpoch || client.CurrentView.BranchId != probeBackgroundBranch;
        if (!ReferenceEquals(client, Controller.Client) || client.CurrentView.RenderEpoch != prepared.Attempt.RenderEpoch
            || DevelopmentProbePipelineAssets.Archive(client.Accepted).ContentSha256 != prior.ContentSha256 || sourceGenerationChanged)
        {
            string code = sourceGenerationChanged ? "DEV_PROBE_SOURCE_GENERATION_CHANGED" : "DEV_PROBE_PIPELINE_CHANGED";
            if (probeBackgroundToken is { } staleToken && !client.Exited)
            {
                Begin(async () => { await client.StagedAssetCommand("assetCancel", token: staleToken); }, automatic: true,
                    completed: () => FinishProbeAuthoringBackground(prepared.Attempt with { Status = "rejected", Code = code }));
            }
            else FinishProbeAuthoringBackground(prepared.Attempt with { Status = "rejected", Code = code });
            return;
        }
        if (prepared.Attempt.CandidateArchiveSha256 == prior.ContentSha256)
        { FinishProbeAuthoringBackground(prepared.Attempt with { Status = "unchanged" }); return; }
        if (!probePrepareSent)
        {
            probePrepareSent = true;
            DevStagedAssetReply? stagedReply = null;
            Begin(async () =>
            {
                stagedReply = await client.StagedAssetCommand("assetPrepare", DevelopmentProbePipelineAssets.Candidate(prepared.Candidate!, prepared.Attempt.RenderEpoch));
            }, automatic: true, completed: () =>
            {
                var reply = stagedReply!;
                probeBackgroundToken = reply.Token;
                if (reply.Status != "ok") FinishProbeAuthoringBackground(prepared.Attempt with { Status = "rejected", Code = reply.Code });
                else probeNextPoll = Environment.TickCount64 + 25;
            });
            return;
        }
        if (probeBackgroundToken is null || Environment.TickCount64 < probeNextPoll) return;
        var token = probeBackgroundToken;
        DevStagedAssetReply? pollReply = null;
        Begin(async () =>
        {
            var reply = pollReply = await client.StagedAssetCommand("assetPoll", token: token);
            if (reply.Status != "ok" || reply.Preparation is { Finished: true, Ready: false })
                await client.StagedAssetCommand("assetCancel", token: token);
        }, automatic: true, completed: () =>
        {
            var reply = pollReply!;
            if (reply.Status != "ok" || reply.Preparation is { Finished: true, Ready: false })
            {
                FinishProbeAuthoringBackground(prepared.Attempt with { Status = "rejected", Code = reply.Code ?? reply.Preparation?.Code ?? "DEV_PROBE_AUTHORING_PREPARE" });
                return;
            }
            probeNextPoll = reply.Preparation is { Ready: true } ? -1 : Environment.TickCount64 + 25;
            if (probeNextPoll != -1 || probeBackgroundResult is null) return;
            DevReply? commitReply = null;
            Begin(async () =>
            {
                var committed = commitReply = await client.Request("assetCommit", token: token);
                bool applied = committed.Status == "ok" && committed.AssetUpdate is { Applied: true };
                if (!applied) await client.StagedAssetCommand("assetCancel", token: token);
            }, completed: () =>
            {
                var committed = commitReply!;
                bool applied = committed.Status == "ok" && committed.AssetUpdate is { Applied: true };
                FinishProbeAuthoringBackground(prepared.Attempt with { Status = applied ? "applied" : "rejected",
                    Code = applied ? null : committed.Code ?? "DEV_PROBE_AUTHORING_APPLY", RenderEpoch = committed.Snapshot.State.RenderEpoch });
            });
        });
    }
    private void FinishProbeAuthoringBackground(DevelopmentProbeAuthoringAttempt attempt)
    {
        attempt = attempt with { TotalMilliseconds = probeBackgroundClock?.Elapsed.TotalMilliseconds ?? attempt.TotalMilliseconds };
        RecordProbeAuthoring(attempt); if (attempt.Status == "rejected") LastError = attempt.Code ?? "DEV_PROBE_AUTHORING_REJECTED";
        ClearProbeAuthoringBackground(); UpdateInspector();
    }
    private void ClearProbeAuthoringBackground()
    {
        probeBackgroundTask = null; probeBackgroundResult = null; probeBackgroundClient = null;
        probeBackgroundArchive = null; probeBackgroundClock = null; probeBackgroundToken = null; probePrepareSent = false; probeNextPoll = 0;
        probeBackgroundCodeEpoch = 0; probeBackgroundSimEpoch = 0; probeBackgroundBranch = null;
    }
    private void DisposeProbeAuthoringBackground()
    {
        try { probeBackgroundTask?.GetAwaiter().GetResult(); }
        finally
        {
            if (probeBackgroundToken is { } token && probeBackgroundClient is { Exited: false } client)
                client.StagedAssetCommand("assetCancel", token: token).GetAwaiter().GetResult();
            ClearProbeAuthoringBackground();
        }
    }
}
#else
namespace Engine.DebugConsole;
internal sealed partial class DevelopmentGameViewHost
{
    private bool ProbeAuthoringBackgroundPending => false;
    private void StartProbeAuthoringBackground(bool bake) => throw new Engine.Gameplay.GameException("DEV_PROBE_AUTHORING_CORECLR_CONSOLE_REQUIRED");
    private void PollProbeAuthoringBackground() { }
    private void DisposeProbeAuthoringBackground() { }
}
#endif
