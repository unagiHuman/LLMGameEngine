using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed partial class DevelopmentGameViewHost
{
    private string? automaticAssetToken;
    private DevelopmentClient? automaticAssetClient;
    private long automaticAssetNextPoll;
    private bool automaticAssetPolling = true;
    internal DevAutomaticAssetObservation? AutomaticObservation { get; private set; }
    internal bool AutomaticGiPending => automaticAssetToken is not null;
    internal void SetAutomaticGiPollingForProbe(bool enabled) => automaticAssetPolling = enabled;
    private void PollAutomaticAssets()
    {
        if (!automaticAssetPolling || disposed || pending is not null || ProbeAuthoringBackgroundPending
            || Controller.Client.Exited || Controller.Client.Accepted.Capabilities.AutomaticAssetReload != true
            || Environment.TickCount64 < automaticAssetNextPoll) return;
        var client = Controller.Client;
        if (!ReferenceEquals(automaticAssetClient, client))
        { automaticAssetClient = client; automaticAssetToken = null; AutomaticObservation = null; }
        string? token = automaticAssetToken; DevStagedAssetReply? metadata = null; bool committed = false;
        Begin(async () =>
        {
            metadata = await client.StagedAssetCommand(token is null ? "automaticAssetPoll" : "assetPoll", token: token);
            if (metadata.Status != "ok") return; // Owner canceled a stale automatic candidate; accepted display continues.
            if (metadata.Preparation is { Finished: true, Ready: false } && metadata.Token is { } failed)
            { await client.StagedAssetCommand("assetCancel", token: failed); return; }
            if (metadata.Preparation is { Ready: true } && metadata.Token is { } ready)
            {
                var reply = await client.Request("assetCommit", token: ready);
                committed = reply.Status == "ok";
                if (!committed) await client.StagedAssetCommand("assetCancel", token: ready);
            }
        }, automatic: true, completed: () =>
        {
            if (metadata?.Automatic is { } observation) AutomaticObservation = observation;
            automaticAssetToken = metadata?.Status == "ok" && metadata.Preparation is { Finished: false } && !committed ? metadata.Token : null;
            automaticAssetNextPoll = Environment.TickCount64 + 25;
            UpdateInspector();
        });
    }
}
