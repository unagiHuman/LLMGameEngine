using System.Diagnostics;

/// <summary>What the parts of one picture took, milliseconds, for --slow; those in [ ] run beside the others. Costs nothing while nobody asks.</summary>
internal static class Lag
{
    private static Dictionary<string, double>? took; private static readonly List<string> names = [];
    internal static IReadOnlyList<string> Names => names;
    internal static void Begin() => took = [];
    internal static Dictionary<string, double> End() { var all = took ?? []; took = null; return all; }
    internal static long Now => took is null ? 0 : Stopwatch.GetTimestamp();
    internal static void Lap(string name, ref long from) { if (took is not { } to) return; long now = Stopwatch.GetTimestamp(); Add(to, name, (now - from) * 1000.0 / Stopwatch.Frequency); from = now; }
    internal static void Add(string name, double ms) { if (took is { } to) Add(to, name, ms); }
    private static void Add(Dictionary<string, double> to, string name, double ms) { lock (names) { if (!names.Contains(name)) names.Add(name); to[name] = to.GetValueOrDefault(name) + ms; } }
}
