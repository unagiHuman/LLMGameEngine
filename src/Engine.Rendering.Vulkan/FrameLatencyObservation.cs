using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record FrameLatencyObservation(long StartedTimestamp, long EndedTimestamp, double TotalMilliseconds,
    double QueueSubmitMilliseconds, double FenceWaitMilliseconds, long Submissions)
{
    public double OtherHostMilliseconds => TotalMilliseconds - QueueSubmitMilliseconds - FenceWaitMilliseconds;
}

public sealed unsafe partial class ForwardRenderer
{
    private long _latencyStart, _latencySubmitted;
    private double _latencySubmitMs, _latencyFenceMs;
    private bool _latencyActive;
    public void BeginFrameLatencyObservation()
    {
        Own(); if (_latencyActive) throw new RenderContractException("RENDER_LATENCY_ALREADY_ACTIVE");
        _latencySubmitted = _submitted; _latencySubmitMs = _latencyFenceMs = 0; _latencyStart = Stopwatch.GetTimestamp(); _latencyActive = true;
    }
    public FrameLatencyObservation EndFrameLatencyObservation()
    {
        Own(); if (!_latencyActive) throw new RenderContractException("RENDER_LATENCY_NOT_ACTIVE");
        long end = Stopwatch.GetTimestamp(); _latencyActive = false;
        return new(_latencyStart, end, Stopwatch.GetElapsedTime(_latencyStart, end).TotalMilliseconds, _latencySubmitMs, _latencyFenceMs, _submitted - _latencySubmitted);
    }
    private long LatencySubmitStart() => _latencyActive ? Stopwatch.GetTimestamp() : 0;
    private void LatencySubmitEnd(long start) { if (start != 0) _latencySubmitMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
    private long LatencyFenceStart() => _latencyActive ? Stopwatch.GetTimestamp() : 0;
    private void LatencyFenceEnd(long start) { if (start != 0) _latencyFenceMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
}

public sealed partial class PipelineDevelopmentSession
{
    public void BeginFrameLatencyObservation() { Own(); current.BeginFrameLatencyObservation(); }
    public FrameLatencyObservation EndFrameLatencyObservation() { Own(); return current.EndFrameLatencyObservation(); }
}
