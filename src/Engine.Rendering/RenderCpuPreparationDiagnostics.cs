using System.Diagnostics;

namespace Engine.Rendering;

/// <summary>Tool-only observations of CPU frame preparation; values are nested inclusive.</summary>
public enum RenderCpuPreparationPhase
{
    BuilderFrame,
    MeshValidation,
    SceneAssetsValidation,
    SceneInstancesValidation,
    MeshCopy,
    MeshVertexGeneration,
    MeshStrandGeneration,
    MeshTriangleNormals,
    MeshNormalNormalization,
    MeshContentHash,
    TerrainHeightSampling,
    ForwardInstancePacking,
    SceneDeclaration,
    ThreeAnimationCallback,
    ThreeDrawPlan,
    ThreeFrameValues
}

/// <summary>Thread-scoped diagnostic hooks. Default scopes have no clock, GC or allocation work.
/// Observer failures never change authoring validation or publication.</summary>
public static class RenderCpuPreparationDiagnostics
{
    [ThreadStatic] private static Action<RenderCpuPreparationPhase, long, long?>? observer;
    private static int observingThreads;

    public static ObservationScope Observe(Action<RenderCpuPreparationPhase, long, long?>? next)
    {
        if (next is null && Volatile.Read(ref observingThreads) == 0) return default;
        var previous = observer;
        if (previous is null && next is null) return default;
        SetObserver(previous, next);
        return new(previous);
    }

    private static void SetObserver(Action<RenderCpuPreparationPhase, long, long?>? previous,
        Action<RenderCpuPreparationPhase, long, long?>? next)
    {
        observer = next;
        if (previous is null && next is not null) Interlocked.Increment(ref observingThreads);
        else if (previous is not null && next is null) Interlocked.Decrement(ref observingThreads);
    }

    public readonly struct ObservationScope : IDisposable
    {
        private readonly Action<RenderCpuPreparationPhase, long, long?>? previous;
        private readonly bool entered;

        internal ObservationScope(Action<RenderCpuPreparationPhase, long, long?>? previous)
        { this.previous = previous; entered = true; }

        public void Dispose()
        {
            if (entered) SetObserver(observer, previous);
        }
    }

    public static PhaseScope Measure(RenderCpuPreparationPhase phase)
    {
        // With no diagnostics active, normal rendering skips even ThreadStatic access.
        // An observer on another thread never becomes this one's owner.
        if (Volatile.Read(ref observingThreads) == 0) return default;
        var current = observer;
        if (current is null) return default;
        long ticks;
        try { ticks = Stopwatch.GetTimestamp(); }
        catch { return default; }
        long? allocated;
        try { allocated = GC.GetAllocatedBytesForCurrentThread(); }
        catch { allocated = null; }
        return new(current, phase, ticks, allocated);
    }

    public readonly struct PhaseScope : IDisposable
    {
        private readonly Action<RenderCpuPreparationPhase, long, long?>? callback;
        private readonly RenderCpuPreparationPhase phase;
        private readonly long started;
        private readonly long? allocated;

        internal PhaseScope(Action<RenderCpuPreparationPhase, long, long?> callback,
            RenderCpuPreparationPhase phase, long started, long? allocated)
        {
            this.callback = callback;
            this.phase = phase;
            this.started = started;
            this.allocated = allocated;
        }

        public void Dispose()
        {
            if (callback is null) return;
            try
            {
                long elapsed = Math.Max(0, Stopwatch.GetTimestamp() - started);
                long? bytes = null;
                if (allocated is { } first)
                {
                    try { bytes = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - first); }
                    catch { }
                }
                callback(phase, elapsed, bytes);
            }
            catch { /* Diagnostics must not alter a rendering contract. */ }
        }
    }
}
