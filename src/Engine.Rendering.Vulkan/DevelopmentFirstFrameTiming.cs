#if SHADER_DEVELOPMENT_WORKER
using System.Diagnostics;

namespace Engine.Rendering.Vulkan;

/// <summary>CPU wall time and invocation count observed during a private candidate frame.</summary>
public readonly record struct DevelopmentFirstFrameStage(double Milliseconds, int Count);

/// <summary>A renderer-owner scope. Upload and allocation intervals include any nested submit and wait intervals.</summary>
public sealed class DevelopmentFirstFrameTiming : IDisposable
{
    internal enum Stage
    {
        Connection, MeshUpload, TextureUpload, GraphicsPipeline, ComputePipeline,
        TargetAllocation, History, InputValidation, OutputValidation, QueueSubmit, FenceWait
    }

    private readonly long[] elapsed = new long[Enum.GetValues<Stage>().Length];
    private readonly int[] counts = new int[Enum.GetValues<Stage>().Length];
    private readonly Action close;

    internal DevelopmentFirstFrameTiming(Action close) => this.close = close;

    internal readonly struct Interval(DevelopmentFirstFrameTiming timing, Stage stage) : IDisposable
    {
        private readonly long start = Stopwatch.GetTimestamp();
        public void Dispose()
        {
            timing.elapsed[(int)stage] += Stopwatch.GetTimestamp() - start;
            timing.counts[(int)stage]++;
        }
    }

    public IReadOnlyDictionary<string, DevelopmentFirstFrameStage> Snapshot()
    {
        var result = new Dictionary<string, DevelopmentFirstFrameStage>();
        foreach (var stage in Enum.GetValues<Stage>())
        {
            var name = stage.ToString();
            result.Add(char.ToLowerInvariant(name[0]) + name[1..],
                new(Stopwatch.GetElapsedTime(0, elapsed[(int)stage]).TotalMilliseconds, counts[(int)stage]));
        }
        return result;
    }

    public void Dispose() => close();
}

public sealed unsafe partial class ForwardRenderer
{
    private DevelopmentFirstFrameTiming? _developmentFirstFrameTiming;

    /// <summary>Observe Vulkan preparation, submission and completion on the current renderer owner.</summary>
    public DevelopmentFirstFrameTiming ObserveDevelopmentFirstFrame()
    {
        Own();
        if (_developmentFirstFrameTiming is not null)
            throw new InvalidOperationException("SHADER_DEV_FIRST_FRAME_TIMING_BUSY");
        var timing = new DevelopmentFirstFrameTiming(() => _developmentFirstFrameTiming = null);
        return _developmentFirstFrameTiming = timing;
    }

    internal DevelopmentFirstFrameTiming.Interval? FirstFrameStage(DevelopmentFirstFrameTiming.Stage stage)
        => _developmentFirstFrameTiming is { } timing ? new(timing, stage) : null;
}
#endif
