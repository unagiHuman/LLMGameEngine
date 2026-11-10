using System.Diagnostics;

namespace Engine.Rendering.Vulkan;

/// <summary>Engine notification, admission release and public Task publication start; not a caller wake or GPU clock.</summary>
public readonly record struct RenderFramePublicationObservation(long NotificationStartedTicks,
    long AdmissionReleasedTicks, long PublicationStartedTicks, long Frequency);

/// <summary>Opt-in host clock receipts. Fence observation includes polling/scheduling delay, never GPU timestamp time.</summary>
public readonly record struct RenderFrameExecutionObservation(long OwnerStartedTicks,long AssetsReadyTicks,long PreparedTicks,
    long SubmittedTicks,long FenceObservedTicks,long CompletedTicks,long Frequency);

/// <summary>Consumer host phases of one successful source copy/Present. Retirement is not physical scanout.</summary>
public readonly record struct SharedGpuFrameTiming(long Sequence,long StartedTicks,long ContextReadyTicks,
    long AcquiredTicks,long RecordedTicks,long SubmittedTicks,long QueuePresentReturnedTicks,
    long CopyFenceObservedTicks,long PresentRetirementCheckedTicks,long CompletedTicks,long Frequency);

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _frameTimingEnabled=Environment.GetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS")=="1";
    private long FrameTimingClock()=>_frameTimingEnabled||_gpuFrameTimingDirectory is not null?Stopwatch.GetTimestamp():0;
}

public sealed unsafe partial class SharedGpuPresenter
{
    private readonly bool _frameTimingEnabled=Environment.GetEnvironmentVariable("ENGINE_RENDER_FRAME_TIMINGS")=="1";
    private SharedGpuFrameTiming? _lastFrameTiming;
    public SharedGpuFrameTiming? LastFrameTiming{get{Own();return _lastFrameTiming;}}
    private long FrameTimingClock()=>_frameTimingEnabled?Stopwatch.GetTimestamp():0;
}
