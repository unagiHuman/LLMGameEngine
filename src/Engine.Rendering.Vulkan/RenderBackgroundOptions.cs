using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record BackgroundWorkInterval(string Stage, long StartedTimestamp, long EndedTimestamp);
public sealed record BackgroundRendererSetup(RendererInitializationTiming[] Timings, DriverPipelineCacheObservation Cache);

public sealed record RenderBackgroundOptions(string? PipelineCacheDirectory = null, int MinimumYieldMilliseconds = 1)
{
    public bool LowerThreadPriority { get; init; } = true;
    internal void Validate()
    {
        if (MinimumYieldMilliseconds is < 0 or > 100) throw new RenderContractException("RENDER_BACKGROUND_YIELD");
        if (PipelineCacheDirectory is not null && string.IsNullOrWhiteSpace(PipelineCacheDirectory)) throw new RenderContractException("DRIVER_CACHE_DIRECTORY");
    }
    internal Thread Start(ThreadStart run, string name)
    {
        var thread = new Thread(run) { IsBackground = true, Name = name,
            Priority = LowerThreadPriority ? ThreadPriority.BelowNormal : ThreadPriority.Normal };
        thread.Start(); return thread;
    }
    internal void Yield(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (MinimumYieldMilliseconds > 0 && cancellation.WaitHandle.WaitOne(MinimumYieldMilliseconds)) cancellation.ThrowIfCancellationRequested();
    }
    internal ForwardRenderer Create(DevelopmentPipelinePackage package, bool gpuPresentation = false)
    {
        var paths = package.OwnedRuntimePaths();
        var settings = gpuPresentation ? package.Settings with { RenderWidth = 1920, RenderHeight = 1080, OutputWidth = 1920, OutputHeight = 1080 } : package.Settings;
        return new(paths.Forward, settings, paths.Effects, gpuPresentation: gpuPresentation,
            profileInitialization: true, pipelineCacheDirectory: PipelineCacheDirectory);
    }
}
