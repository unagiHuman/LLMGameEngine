using Engine.Gameplay;
using Engine.Gameplay.Development;
using System.Diagnostics;

namespace Engine.DebugConsole;

internal sealed record DevelopmentStagedAssetTiming(string Action, int Sequence, double IpcMilliseconds,
    int ReplyBytes, DevTiming[] RunnerTimings, DevTiming[] OwnerTimings, DevTiming[] BackgroundTimings);

internal sealed partial class DevelopmentClient
{
    internal DevelopmentStagedAssetTiming? LastStagedAssetTiming { get; private set; }
    internal async Task<DevStagedAssetReply> StagedAssetCommand(string action, DevAssetCandidate? asset = null, string? token = null)
    {
        if (action == "automaticAssetPoll" && Accepted.Capabilities.AutomaticAssetReload != true) throw new GameException("DEV_AUTOMATIC_ASSET_UNSUPPORTED");
        if (Accepted.Capabilities.StagedAssetReload != true) throw new GameException("DEV_STAGED_ASSET_UNSUPPORTED");
        if (disconnected || child.HasExited) throw new GameException("DEV_CONSOLE_DISCONNECTED");
        if(PendingGpuFrames!=0)throw new GameException("DEV_GPU_PENDING_DRAIN_REQUIRED");
        if(AsyncGpuFrames)await FlushGpuReleases();
        if(OutstandingGpuFrames!=0)throw new GameException("DEV_GPU_PENDING_DRAIN_REQUIRED");
        if (Interlocked.CompareExchange(ref inFlight, 1, 0) != 0) throw new GameException("DEV_CONSOLE_BUSY");
        try
        {
            long started = Stopwatch.GetTimestamp();
            var before = CurrentView; int next = checked(++sequence);
            var request = new DevRequest(1, next, RunId, Generation, action, AssetCandidate: asset, GpuToken: token);
            var line = requestWriter.StageJsonLine(request, DevelopmentJson.Default.DevRequest, DevelopmentFormat.MaximumBytes - 1, "DEV_CONSOLE_REQUEST_SIZE");
            try { await child.StandardInput.BaseStream.WriteAsync(line); await child.StandardInput.BaseStream.FlushAsync(); }
            finally { requestWriter.ReleaseStagedJson(); }
            var metadata = await reader.ReadJson().WaitAsync(TimeSpan.FromSeconds(30));
            if (metadata.Length > 65536) throw new GameException("DEV_STAGED_ASSET_METADATA_BOUNDS");
            var reply = DevelopmentFormat.Parse(metadata, DevelopmentJson.Default.DevStagedAssetReply);
            if (reply.SchemaVersion != 1 || reply.Sequence != next || reply.RunId != RunId || reply.RunnerGeneration != Generation
                || reply.ProcessId != ProcessId || reply.BuildHash != buildHash || reply.SourceScopeSha256 != sourceHash
                || reply.BeforeGameStateSha256 != before.GameStateSha256 || reply.View != before
                || reply.Status is not ("ok" or "rejected") || reply.Timings.Length != 1
                || reply.Timings.Any(t => !double.IsFinite(t.Milliseconds) || t.Milliseconds < 0 || t.ActualAdvancedTicks != 0)
                || reply.OwnerPhaseTimings.Length > 12 || reply.OwnerPhaseTimings.Any(t => !double.IsFinite(t.Milliseconds) || t.Milliseconds < 0 || t.ActualAdvancedTicks != 0)
                || reply.Preparation?.OwnerTimings is { } phases && (phases.Length > 12 || phases.Any(t => !double.IsFinite(t.Milliseconds) || t.Milliseconds < 0 || t.ActualAdvancedTicks != 0))
                || reply.Preparation?.BackgroundTimings is { } workers && (workers.Length > 12 || workers.Any(t => !double.IsFinite(t.Milliseconds) || t.Milliseconds < 0 || t.ActualAdvancedTicks != 0))
                || reply.Timings[0].ActualAdvancedTicks != 0 || reply.Timings[0].Operation != action
                || action is not ("assetPrepare" or "automaticAssetPoll") && reply.Token != token
                || reply.Status == "ok" && (reply.Token is null ? action != "automaticAssetPoll" : !Guid.TryParseExact(reply.Token, "D", out _)))
                throw new GameException("DEV_STAGED_ASSET_REPLY_BINDING");
            LastStagedAssetTiming = new(action, next, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                metadata.Length, [..reply.Timings, ..reply.OwnerPhaseTimings], reply.Preparation?.OwnerTimings ?? [], reply.Preparation?.BackgroundTimings ?? []);
            return reply;
        }
        catch { disconnected = true; Kill(); throw; }
        finally { Volatile.Write(ref inFlight, 0); }
    }
}
