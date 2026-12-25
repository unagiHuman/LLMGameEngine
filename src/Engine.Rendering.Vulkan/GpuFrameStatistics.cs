namespace Engine.Rendering.Vulkan;

/// <summary>Producer GPU timestamps collected when a frame's existing fence has completed.</summary>
public sealed class GpuFrameStatistics
{
    private readonly List<(long Observed, double Duration, double? Interval)> samples = new(8192);
    private (Guid Connection, long Sequence, ulong End)? previous;

    internal void Add(Guid connection, long sequence, long observed, ulong start, ulong end, uint bits, float period)
    {
        double? interval = previous is { } last && last.Connection == connection && last.Sequence == sequence - 1
            ? Milliseconds(last.End, end, bits, period) : null;
        samples.Add((observed, Milliseconds(start, end, bits, period), interval));
        previous = (connection, sequence, end);
    }

    internal static double Milliseconds(ulong start, ulong end, uint bits, float period)
    {
        ulong mask = bits == 64 ? ulong.MaxValue : (1UL << (int)bits) - 1;
        return ((end - start) & mask) * (double)period / 1_000_000;
    }

    /// <summary>Summarize a Stopwatch timestamp range after the presenter drains its submitted frames.</summary>
    public (double? IntervalMean, double? IntervalP95, double? GpuMean, double? GpuP95) Summarize(long start, long end)
    {
        List<double> intervals = [], durations = [];
        foreach (var sample in samples)
        {
            if (sample.Observed < start || sample.Observed > end) continue;
            if (durations.Count != 0 && sample.Interval is { } interval) intervals.Add(interval);
            durations.Add(sample.Duration);
        }
        var intervalSummary = Summary(intervals);
        var gpuSummary = Summary(durations);
        return (intervalSummary.Mean, intervalSummary.P95, gpuSummary.Mean, gpuSummary.P95);
    }

    /// <summary>GPU milliseconds of each frame whose completion was observed from <paramref name="start"/> on (a Stopwatch
    /// timestamp), in order. Read after the presenter drained its submitted frames.</summary>
    public List<double> Durations(long start) => [.. samples.Where(s => s.Observed >= start).Select(s => s.Duration)];

    private static (double? Mean, double? P95) Summary(List<double> values)
    {
        if (values.Count == 0) return (null, null);
        values.Sort();
        return (values.Average(), values[(int)Math.Ceiling(values.Count * .95) - 1]);
    }
}
