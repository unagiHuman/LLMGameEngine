using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Engine.Physics.G5.Probe;

internal sealed record StepSample(string Lane, uint Seed, long Tick, string Role, long StopwatchTicks,
    double Milliseconds, long AllocatedBytes, int Gen2Before, int Gen2After, bool Warm);
internal sealed record PerformanceSummary(string Lane, uint Seed, string Role, int Samples, int WarmSamples,
    double MeanMilliseconds, double P50Milliseconds, double P95Milliseconds, double P99Milliseconds, double MaximumMilliseconds,
    double MeanAllocatedBytes, long MaximumAllocatedBytes, long Generation2CollectionsInCalls,
    int Generation2CollectionsAcrossWarmWindow, bool Passed, string Scope);

internal sealed class PerformanceLog : IDisposable
{
    private readonly StreamWriter writer;
    private readonly List<StepSample> samples = [];
    internal PerformanceLog(string directory)
        => writer = new(Path.Combine(directory, "step-performance.jsonl"), false, new UTF8Encoding(false));
    internal static T Call<T>(string lane, uint seed, long tick, string role, Func<T> step, PerformanceLog? log)
    {
        if (log is null) return step();
        int g2 = GC.CollectionCount(2); long a = GC.GetAllocatedBytesForCurrentThread(); long start = Stopwatch.GetTimestamp();
        T value;
        try { value = step(); }
        catch
        {
            long endFailed = Stopwatch.GetTimestamp(), afterFailed = GC.GetAllocatedBytesForCurrentThread();
            log.Add(new(lane, seed, tick, role + "-refused", endFailed - start,
                (endFailed - start) * 1000d / Stopwatch.Frequency, afterFailed - a, g2, GC.CollectionCount(2), tick > 128));
            throw;
        }
        long end = Stopwatch.GetTimestamp(), after = GC.GetAllocatedBytesForCurrentThread(); int g2After = GC.CollectionCount(2);
        log.Add(new(lane, seed, tick, role, end - start, (end - start) * 1000d / Stopwatch.Frequency, after - a, g2, g2After, tick > 128));
        return value;
    }
    private void Add(StepSample sample)
    {
        samples.Add(sample);
        writer.WriteLine(JsonSerializer.Serialize(sample, ProbeJson.Default.StepSample)); writer.Flush();
    }
    private static double Percentile(double[] sorted, decimal fraction)
        => sorted.Length == 0 ? 0 : sorted[checked((int)decimal.Ceiling(fraction * sorted.Length)) - 1];
    internal PerformanceSummary[] Summaries() => samples.GroupBy(s => (s.Lane, s.Seed, s.Role)).Select(group => {
        var all = group.ToArray(); var warm = all.Where(s => s.Warm).ToArray();
        double[] ms = warm.Select(s => s.Milliseconds).Order().ToArray();
        double mean = ms.Length == 0 ? 0 : ms.Average(), p99 = Percentile(ms, .99m), maximum = ms.Length == 0 ? 0 : ms[^1];
        double meanAllocation = warm.Length == 0 ? 0 : warm.Average(s => (double)s.AllocatedBytes);
        long maxAllocation = warm.Length == 0 ? 0 : warm.Max(s => s.AllocatedBytes);
        long inCalls = warm.Sum(s => (long)s.Gen2After - s.Gen2Before);
        int across = warm.Length == 0 ? 0 : warm[^1].Gen2After - warm[0].Gen2Before;
        bool passed = warm.Length > 0 && !group.Key.Role.EndsWith("-refused", StringComparison.Ordinal)
            && p99 <= 15.625 && maximum <= 15.625 && meanAllocation <= 65536 && maxAllocation <= 131072 && inCalls == 0 && across == 0;
        return new PerformanceSummary(group.Key.Lane, group.Key.Seed, group.Key.Role, all.Length, warm.Length, mean,
            Percentile(ms, .50m), Percentile(ms, .95m), p99, maximum, meanAllocation, maxAllocation, inCalls, across, passed,
            "public Step only; queue/getters/oracle/Save/hash/raw IO excluded. Gen2 across window includes intervening probe work; it is not a pure solver attribution.");
    }).OrderBy(s => s.Lane, StringComparer.Ordinal).ThenBy(s => s.Seed).ThenBy(s => s.Role, StringComparer.Ordinal).ToArray();
    public void Dispose() => writer.Dispose();
}
