namespace Engine.Gameplay.Development;

public sealed record DevGpuConnect(int ConsumerProcessId,int Width=1920,int Height=1080);
public sealed record DevGpuFrameKey(string RunId,int RunnerGeneration,int ProcessId,int RequestSequence,
    long FrameSequence,long Tick,string PreviewStateSha256,string GameStateSha256,string BuildHash,
    string VisualManifestSha256,long CodeEpoch,long SimEpoch,long RenderEpoch);
public sealed record DevGpuFrame(DevGpuFrameKey Key,string SharedFrameJson,long ImageReadbackBytes,long CpuImageTransferBytes);
public sealed record DevGpuReply(int SchemaVersion,int Sequence,string RunId,int RunnerGeneration,int ProcessId,
    string Status,string? Code,string BuildHash,string SourceScopeSha256,string BeforeGameStateSha256,
    DevPreviewState View,string? ConnectionJson,DevGpuFrame? Frame,DevTiming[] Timings,bool ReleaseConsumed=false);
public interface IDevGpuPresentationProvider
{
    string ConnectGpu(DevGpuConnect connect,DevSnapshot snapshot);
    void ConfirmGpuImport(string connectionId);
    void ReleaseGpuFrame(string releaseJson);
    DevGpuFrame CaptureGpu(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene);
    void DisconnectGpu();
}
/// <summary>Private sharing preparation; adoption retains the old producer until exact consumer-import retirement acknowledgment.</summary>
public interface IDevGpuConnectionReplacementProvider : IDevGpuPresentationProvider
{
    string PrepareGpuReplacement(DevGpuConnect connect, DevSnapshot snapshot);
    void CommitGpuReplacement(string connectionId, string retiredConnectionId, DevSnapshot snapshot);
    void RetireGpuReplacement(string retiredConnectionId);
    void CancelGpuReplacement(string connectionId);
}
