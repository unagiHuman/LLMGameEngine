using System.Diagnostics;

namespace Engine.Rendering.Vulkan;

/// <summary>CPU wall time for initialization; nested pipeline timings are not added to their parent stage.</summary>
public sealed record RendererInitializationTiming(string Stage, double Milliseconds, string? ShaderSha256 = null);

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _profileInitialization;
    private bool _initializing = true;
    private readonly List<RendererInitializationTiming> _initializationTimings = [];
    private long InitializationStart() => _profileInitialization && _initializing ? Stopwatch.GetTimestamp() : 0;
    private void InitializationEnd(string stage, long start, string? shader = null)
    {
        if (start != 0) _initializationTimings.Add(new(stage, Stopwatch.GetElapsedTime(start).TotalMilliseconds, shader));
    }
    private void InitializationStage(string stage, ref long start)
    { InitializationEnd(stage, start); start = InitializationStart(); }
    /// <summary>Independent observations; enabling this constructor option does not change rendering or add readback.</summary>
    public RendererInitializationTiming[] InitializationTimings() { Own(); return _initializationTimings.ToArray(); }
}
