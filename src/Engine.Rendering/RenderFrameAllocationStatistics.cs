namespace Engine.Rendering;

/// <summary>One window-thread sample, from the last warmup submission through the
/// last measured submission. Only these boundaries read process-wide counters.</summary>
public sealed class RenderFrameAllocationStatistics
{
    private readonly Action<RenderCpuPreparationPhase, long, long?> observe;
    private readonly int gen0, gen1, gen2;
    private readonly TimeSpan pause;
    private readonly long allocated;
    private long mark, scene, apply, submit, callback, drawPlan, values, builder, packing;
    private long phaseSamples;
    private readonly long windowStart;

    public RenderFrameAllocationStatistics()
    {
        observe = OnPhase;
        gen0 = GC.CollectionCount(0);
        gen1 = GC.CollectionCount(1);
        gen2 = GC.CollectionCount(2);
        pause = GC.GetTotalPauseDuration();
        allocated = GC.GetTotalAllocatedBytes(precise: true);
        windowStart = GC.GetAllocatedBytesForCurrentThread();
    }

    /// <summary>Observe one frame from scene construction through submission.
    /// Dispose the scope on the same thread before starting another frame.</summary>
    public RenderCpuPreparationDiagnostics.ObservationScope BeginPreparation()
    {
        mark = GC.GetAllocatedBytesForCurrentThread();
        return RenderCpuPreparationDiagnostics.Observe(observe);
    }

    private long Advance()
    {
        long previous = mark;
        mark = GC.GetAllocatedBytesForCurrentThread();
        return mark - previous;
    }

    public void EndScene() => scene += Advance();
    public void EndApply() => apply += Advance();
    public void EndPreparation()
    {
        submit += Advance();
        mark = -1;
    }

    private void OnPhase(RenderCpuPreparationPhase phase, long ticks, long? bytes)
    {
        if (mark < 0) return; // Ignore work between submission and scope disposal.
        phaseSamples++;
        // Phase details are inclusive. Only the animation callback is
        // subtracted from scene construction, including draws it invokes.
        switch (phase)
        {
            case RenderCpuPreparationPhase.ThreeAnimationCallback: callback += bytes.GetValueOrDefault(); break;
            case RenderCpuPreparationPhase.ThreeDrawPlan: drawPlan += bytes.GetValueOrDefault(); break;
            case RenderCpuPreparationPhase.ThreeFrameValues: values += bytes.GetValueOrDefault(); break;
            case RenderCpuPreparationPhase.BuilderFrame: builder += bytes.GetValueOrDefault(); break;
            case RenderCpuPreparationPhase.ForwardInstancePacking: packing += bytes.GetValueOrDefault(); break;
        }
    }

    public readonly record struct Result(int Gen0, int Gen1, int Gen2, double PauseMs, long AllocatedBytes,
        double BytesPerFrame, long CallbackBytes, long PreparationBytes, long OtherBytes,
        long SceneBytes, long ApplyBytes, long SubmitBytes, long DrawPlanBytes, long FrameValuesBytes,
        long BuilderBytes, long PackingBytes, long PhaseSamples, double MaxMs, int OverTwiceMean)
    {
        /// <summary>Measured window-thread allocations outside the Three animation callback.
        /// Background work belongs only to the process-wide counters.</summary>
        public double EngineBytesPerFrame { get; init; }
    }

    public Result Finish(List<double> intervals, double mean)
    {
        long engine = GC.GetAllocatedBytesForCurrentThread() - windowStart - callback;
        long total = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        double pauseMs = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
        int g0 = GC.CollectionCount(0) - gen0, g1 = GC.CollectionCount(1) - gen1, g2 = GC.CollectionCount(2) - gen2;
        double max = 0;
        int slow = 0;
        foreach (double interval in intervals)
        {
            max = Math.Max(max, interval);
            if (interval > 2 * mean) slow++;
        }
        long preparation = scene - callback + apply + submit;
        return new(g0, g1, g2, pauseMs, total, (double)total / intervals.Count, callback, preparation,
            total - callback - preparation, scene - callback, apply, submit, drawPlan, values, builder, packing, phaseSamples, max, slow)
            { EngineBytesPerFrame = (double)engine / intervals.Count };
    }
}
