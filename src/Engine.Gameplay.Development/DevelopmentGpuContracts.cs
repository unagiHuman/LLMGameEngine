using System.Text.Json.Serialization;

namespace Engine.Gameplay.Development;

public sealed record DevGpuConnect(int ConsumerProcessId,int Width=1920,int Height=1080);
public sealed record DevGpuFrameKey(string RunId,int RunnerGeneration,int ProcessId,int RequestSequence,
    long FrameSequence,long Tick,string PreviewStateSha256,string GameStateSha256,string BuildHash,
    string VisualManifestSha256,long CodeEpoch,long SimEpoch,long RenderEpoch);
public sealed record DevGpuFrame(DevGpuFrameKey Key,string SharedFrameJson,long ImageReadbackBytes,long CpuImageTransferBytes)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DevGpuExecutionTiming? Execution{get;init;}
}
public sealed record DevGpuExecutionTiming(long EnqueuedTicks,long StartedTicks,long CompletedTicks,long Frequency,int ParameterUpdates);
public sealed record DevGpuReply(int SchemaVersion,int Sequence,string RunId,int RunnerGeneration,int ProcessId,
    string Status,string? Code,string BuildHash,string SourceScopeSha256,string BeforeGameStateSha256,
    DevPreviewState View,string? ConnectionJson,DevGpuFrame? Frame,DevTiming[] Timings,bool ReleaseConsumed=false)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DevGpuSubmission? Submission{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DevGpuCompletion? Completion{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? PendingFrames{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? OutstandingFrames{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? ConsumedReleaseJson{get;init;}
}
public sealed record DevGpuSubmission(long TicketId,int SubmitSequence,long FrameSequence,int AdvancedTicks,
    long SubmittedAtTicks,long Frequency);
public sealed record DevGpuCompletion(DevGpuSubmission Submission,DevPreviewState View,DevGpuFrame Frame,long CompletedAtTicks);
/// <summary>Held on the Runner owner. Completion never calls authoring on the GPU thread.</summary>
public interface IDevGpuFrameTicket
{
    bool IsCompleted{get;}
    DevGpuFrame Complete();
}
public interface IDevAsyncGpuPresentationProvider:IDevGpuPresentationProvider
{
    int GpuFrameCapacity{get;}
    bool TrySubmitGpu(DevPreviewCaptureContext context,DevPreviewState view,GameScene scene,out IDevGpuFrameTicket? ticket);
}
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
