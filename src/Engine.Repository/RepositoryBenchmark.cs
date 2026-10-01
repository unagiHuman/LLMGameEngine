using System.Diagnostics;
using System.Text.Json;

namespace Engine.Repository;

/// <summary>Host timing of a reused query API with full freshness verification; never Simulation input or canonical payload.</summary>
public static class RepositoryBenchmark
{
    public static RepositoryBenchmarkReport Measure(string root, string indexDirectory, string needle)
    {
        const int warmup = 5, iterations = 40; var query = RepositoryQuery.OpenVerified(root, indexDirectory); byte[] packet = [];
        for (int i = 0; i < warmup; i++) packet = RepositoryQuery.Serialize(query.Search(needle, 32));
        var samples = new double[iterations];
        for (int i = 0; i < iterations; i++) { long start = Stopwatch.GetTimestamp(); packet = RepositoryQuery.Serialize(query.Search(needle, 32)); samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
        double[] sorted = samples.Order().ToArray(); byte[] bytes = RepositoryFiles.Read(indexDirectory, "index.json", RepositoryLimits.MaximumIndexBytes);
        var index = JsonSerializer.Deserialize(bytes, RepositoryJsonContext.Default.RepositoryIndex)!; var source = index.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal)).ToArray();
        int lines = source.Sum(f => f.Text.Count(c => c == '\n') + (f.Text.Length > 0 && f.Text[^1] != '\n' ? 1 : 0));
        double p50 = sorted[19], p95 = sorted[37];
        return new("engine.repository.benchmark", "passed", p95 <= 1000 ? "met" : "not-met", query.IndexRevision, query.ScopeHash, needle, warmup, iterations, source.Length, lines, source.Sum(f => (long)f.ByteLength), p50, p95, samples, RepositoryFiles.Hash(packet), "Stopwatch wall-clock host observation; 100k LOC condition is reported, not extrapolated; no timing in deterministic query packets");
    }
}
