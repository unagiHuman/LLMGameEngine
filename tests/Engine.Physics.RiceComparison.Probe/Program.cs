using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

var arguments = ParseArguments(args);
int measuredTicks = int.Parse(arguments.GetValueOrDefault("ticks", "32"), CultureInfo.InvariantCulture);
string output = Path.GetFullPath(Required(arguments, "output"));
if (Directory.Exists(output) || File.Exists(output))
    throw new ArgumentException("--output must name a new directory.");
Directory.CreateDirectory(output);

var baselineSamples = new List<Sample>();
var candidateSamples = new List<Sample>();
var report = new Dictionary<string, object?>
{
    ["status"] = "running",
    ["startedUtc"] = DateTimeOffset.UtcNow,
    ["host"] = Host(),
    ["measuredTicksRequested"] = measuredTicks,
    ["budgetMilliseconds"] = 15.625,
    ["measurementScope"] = "Step only, with closed Action<bool> delegate call overhead included. Reflection binding, Load, Save, statistics, phase collection, and exact comparisons are outside each clock/allocation window. Current-thread allocation suits the worker1 serial CCD path. Natural GC; no forced collection or affinity change. Save/comparison work can affect subsequent Step GC/cache state equally but is not included in Step measurements.",
    ["order"] = "baseline first on even relative ticks, candidate first on odd relative ticks; same process, independent AssemblyLoadContexts",
    ["percentiles"] = "Median is midpoint of two middle sorted samples; p95 is nearest-rank ceil(0.95 * count).",
    ["phaseScope"] = "CandidateCoverage, ContactDiscovery and ContactRows are subdivisions of Preparation; phase sums are listed individually and must not be added to Total.",
};
int comparedWarmTicks = 0, comparedMeasuredTicks = 0;
try
{
    string baselineDir = Path.GetFullPath(Required(arguments, "baseline"));
    string candidateDir = Path.GetFullPath(Required(arguments, "candidate"));
    string inputPath = Path.GetFullPath(Required(arguments, "input"));
    byte[] input = File.ReadAllBytes(inputPath);
    int warm = int.Parse(arguments.GetValueOrDefault("warm", "32"), CultureInfo.InvariantCulture);
    if (warm is not (0 or 16 or 32)) throw new ArgumentException("--warm must be 0, 16 or 32; 0 is for a smoke run.");
    if (measuredTicks is not (1 or 32)) throw new ArgumentException("--ticks must be 1 or 32; 1 is for a smoke run.");
    bool profile = bool.Parse(arguments.GetValueOrDefault("profile", "true"));
    var tossAt = arguments.GetValueOrDefault("toss-at", "").Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToHashSet();
    if (tossAt.Any(tick => tick < 0 || tick >= measuredTicks))
        throw new ArgumentException("--toss-at values must fall within the measured relative tick range.");
    var baseline = new Product("baseline", baselineDir);
    var candidate = new Product("candidate", candidateDir);
    report["baselineProduct"] = ProductMetadata(baselineDir, arguments.GetValueOrDefault("baseline-source"));
    report["candidateProduct"] = ProductMetadata(candidateDir, arguments.GetValueOrDefault("candidate-source"));
    report["input"] = new { path = inputPath, bytes = input.Length, sha256 = Hash(input) };
    report["warmTicks"] = warm;
    report["collectTimings"] = profile;
    report["tossAtRelativeTicks"] = tossAt.Order().ToArray();
    report["statisticPropertiesCompared"] = baseline.StatisticNames;
    if (!baseline.StatisticNames.SequenceEqual(candidate.StatisticNames))
        throw new InvalidOperationException("Product statistics schemas differ.");

    World old = baseline.Load(input, profile), current = candidate.Load(input, profile);
    report["world"] = baseline.Describe(old);
    if (!JsonSerializer.Serialize(baseline.Describe(old)).Equals(JsonSerializer.Serialize(candidate.Describe(current)), StringComparison.Ordinal))
        throw new InvalidOperationException("Loaded world descriptions differ.");
    for (int tick = 0; tick < warm; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, null, null);
        Compare(baseline, candidate, old, current, "warm", tick);
        comparedWarmTicks++;
    }
    // Warm the same input/trajectory, then restore public authority by loading the
    // original bytes again. Private caches are not carried from the warm trajectory.
    old = baseline.Load(input, profile);
    current = candidate.Load(input, profile);
    for (int tick = 0; tick < measuredTicks; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, baselineSamples, candidateSamples);
        Compare(baseline, candidate, old, current, "measured", tick);
        comparedMeasuredTicks++;
        if (profile)
        {
            baselineSamples[^1].Phases = baseline.Timings(old);
            candidateSamples[^1].Phases = candidate.Timings(current);
        }
    }
    byte[] baselineFinal = old.Save(), candidateFinal = current.Save();
    report["finalSave"] = new { bytes = baselineFinal.Length, baselineSha256 = Hash(baselineFinal), candidateSha256 = Hash(candidateFinal) };
    report["finalStatistics"] = baseline.Statistics(old);
    report["status"] = "passed";
}
catch (Exception exception)
{
    report["status"] = "failed";
    report["failure"] = exception.ToString();
    Console.Error.WriteLine(exception.Message);
}
report["comparedWarmTicks"] = comparedWarmTicks;
report["comparedMeasuredTicks"] = comparedMeasuredTicks;
report["baseline"] = Summarize(baselineSamples);
report["candidate"] = Summarize(candidateSamples);
report["finishedUtc"] = DateTimeOffset.UtcNow;
string reportPath = Path.Combine(output, "report.json");
File.WriteAllText(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(reportPath);
return Equals(report["status"], "passed") ? 0 : 1;

static Dictionary<string, string> ParseArguments(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.Ordinal);
    for (int index = 0; index < args.Length; index += 2)
    {
        if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 == args.Length)
            throw new ArgumentException("Usage: --baseline DIR --candidate DIR --input W08 --output NEW_DIR [--warm 16|32] [--profile true|false] [--toss-at 0] [--baseline-source LABEL] [--candidate-source LABEL]. Smoke only: --ticks 1 --warm 0.");
        if (!result.TryAdd(args[index][2..], args[index + 1]))
            throw new ArgumentException("Duplicate argument: " + args[index]);
    }
    string[] known = ["baseline", "candidate", "input", "output", "warm", "ticks", "profile", "toss-at", "baseline-source", "candidate-source"];
    if (result.Keys.Any(key => !known.Contains(key))) throw new ArgumentException("Unknown argument.");
    return result;
}

static string Required(Dictionary<string, string> arguments, string name) =>
    arguments.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Missing --" + name);

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

static object ProductMetadata(string directory, string? source)
{
    var products = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (string path in Directory.EnumerateFiles(directory, "Engine.*.dll").Order(StringComparer.Ordinal))
        products.Add(Path.GetFileName(path), Hash(File.ReadAllBytes(path)));
    return new { directory, sourceLabel = source, assemblySha256 = products };
}

static object Host()
{
    var cpu = new SortedDictionary<string, string>(StringComparer.Ordinal);
    if (File.Exists("/proc/cpuinfo"))
    {
        foreach (string line in File.ReadLines("/proc/cpuinfo"))
        {
            string[] parts = line.Split(':', 2);
            if (parts.Length == 2 && new[] { "vendor_id", "model name", "cpu family", "model", "stepping", "microcode" }.Contains(parts[0].Trim()))
                cpu.TryAdd(parts[0].Trim(), parts[1].Trim());
        }
    }
    var env = new SortedDictionary<string, string?>(StringComparer.Ordinal);
    foreach (string key in new[] { "DOTNET_TieredCompilation", "DOTNET_TieredPGO", "DOTNET_ReadyToRun", "COMPlus_TieredCompilation", "COMPlus_TieredPGO", "COMPlus_ReadyToRun", "DOTNET_gcServer" })
        env[key] = Environment.GetEnvironmentVariable(key);
    string? allowedCpuList = File.Exists("/proc/self/status") ? File.ReadLines("/proc/self/status").FirstOrDefault(line => line.StartsWith("Cpus_allowed_list:", StringComparison.Ordinal)) : null;
    return new { processId = Environment.ProcessId, machineName = Environment.MachineName, os = RuntimeInformation.OSDescription,
        architecture = RuntimeInformation.ProcessArchitecture.ToString(), runtime = RuntimeInformation.FrameworkDescription,
        logicalProcessors = Environment.ProcessorCount, stopwatchFrequency = Stopwatch.Frequency, cpu, allowedCpuList,
        serverGc = System.Runtime.GCSettings.IsServerGC, latencyMode = System.Runtime.GCSettings.LatencyMode.ToString(), environment = env };
}

static void RunPair(World baseline, World candidate, bool toss, int tick, List<Sample>? baselineSamples, List<Sample>? candidateSamples)
{
    if ((tick & 1) == 0)
    {
        Run(baseline, toss, tick, baselineSamples);
        Run(candidate, toss, tick, candidateSamples);
    }
    else
    {
        Run(candidate, toss, tick, candidateSamples);
        Run(baseline, toss, tick, baselineSamples);
    }
}

static void Run(World world, bool toss, int tick, List<Sample>? samples)
{
    if (samples is null) { world.Step(toss); return; }
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
    long start = Stopwatch.GetTimestamp();
    world.Step(toss);
    long elapsed = Stopwatch.GetTimestamp() - start;
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    samples.Add(new Sample(tick, elapsed * 1000.0 / Stopwatch.Frequency, allocated,
        GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2));
}

static void Compare(Product baseline, Product candidate, World old, World current, string phase, int tick)
{
    byte[] baselineSave = old.Save(), candidateSave = current.Save();
    if (!baselineSave.AsSpan().SequenceEqual(candidateSave))
        throw new InvalidOperationException($"{phase} relative tick {tick}: Save bytes differ (baseline {Hash(baselineSave)}, candidate {Hash(candidateSave)}).");
    var baselineStatistics = baseline.Statistics(old);
    var candidateStatistics = candidate.Statistics(current);
    foreach (var pair in baselineStatistics)
        if (!candidateStatistics.TryGetValue(pair.Key, out long value) || pair.Value != value)
            throw new InvalidOperationException($"{phase} relative tick {tick}: statistic {pair.Key} differs (baseline {pair.Value}, candidate {value}).");
}

static object Summarize(List<Sample> samples)
{
    if (samples.Count == 0) return new { count = 0 };
    double[] times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
    var phaseSum = new SortedDictionary<string, long>(StringComparer.Ordinal);
    foreach (Sample sample in samples)
        foreach (var phase in sample.Phases)
            phaseSum[phase.Key] = phaseSum.GetValueOrDefault(phase.Key) + phase.Value;
    return new { count = samples.Count, meanMilliseconds = times.Average(),
        medianMilliseconds = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
        p95Milliseconds = times[(int)Math.Ceiling(times.Length * 0.95) - 1], maximumMilliseconds = times[^1],
        overBudgetCount = times.Count(time => time > 15.625),
        meanAllocatedBytes = samples.Average(sample => sample.AllocatedBytes), maximumAllocatedBytes = samples.Max(sample => sample.AllocatedBytes),
        gen0Collections = samples.Sum(sample => sample.Gen0), gen1Collections = samples.Sum(sample => sample.Gen1), gen2Collections = samples.Sum(sample => sample.Gen2),
        phaseSumStopwatchTicks = phaseSum, phaseSumMilliseconds = phaseSum.ToDictionary(pair => pair.Key, pair => pair.Value * 1000.0 / Stopwatch.Frequency), samples };
}

sealed class Product
{
    private readonly Type worldType;
    private readonly MethodInfo load;
    private readonly PropertyInfo collectTimings, statistics, timings;
    private readonly PropertyInfo[] statisticProperties, timingProperties;
    public string[] StatisticNames => statisticProperties.Select(property => property.Name).ToArray();

    public Product(string name, string directory)
    {
        var context = new ProductContext(name, directory);
        Assembly assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.dll"));
        worldType = assembly.GetType("Engine.Physics.Grains.RiceGrainWorld", throwOnError: true)!;
        load = worldType.GetMethod("Load", [typeof(byte[])])!;
        collectTimings = worldType.GetProperty("CollectTimings")!;
        statistics = worldType.GetProperty("LastStatistics")!;
        timings = worldType.GetProperty("LastTimings")!;
        statisticProperties = statistics.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public).OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        timingProperties = timings.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.Name != "Frequency").OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        if (statisticProperties.Any(property => property.PropertyType != typeof(int) && property.PropertyType != typeof(long)))
            throw new InvalidOperationException("Statistics contain a non-integer property.");
    }

    public World Load(byte[] bytes, bool profile)
    {
        object instance = load.Invoke(null, [bytes])!;
        collectTimings.SetValue(instance, profile);
        var step = worldType.GetMethod("Step", [typeof(bool)])!.CreateDelegate<Action<bool>>(instance);
        var save = worldType.GetMethod("Save", Type.EmptyTypes)!.CreateDelegate<Func<byte[]>>(instance);
        return new World(instance, step, save);
    }

    public object Describe(World world) => new
    {
        count = worldType.GetProperty("Count")!.GetValue(world.Instance),
        startTick = worldType.GetProperty("Tick")!.GetValue(world.Instance),
        solver = worldType.GetProperty("SolverMode")!.GetValue(world.Instance)!.ToString(),
        shape = worldType.GetProperty("CollisionShape")!.GetValue(world.Instance)!.ToString(),
        contract = worldType.GetProperty("SimulationContract")!.GetValue(world.Instance),
    };

    public SortedDictionary<string, long> Statistics(World world) => ReadIntegerProperties(statistics.GetValue(world.Instance)!, statisticProperties);
    public SortedDictionary<string, long> Timings(World world)
    {
        object value = timings.GetValue(world.Instance)!;
        if (Convert.ToInt64(timings.PropertyType.GetProperty("Frequency")!.GetValue(value), CultureInfo.InvariantCulture) != Stopwatch.Frequency)
            throw new InvalidOperationException("Timings frequency differs from Stopwatch frequency.");
        return ReadIntegerProperties(value, timingProperties);
    }

    private static SortedDictionary<string, long> ReadIntegerProperties(object value, PropertyInfo[] properties)
    {
        var result = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (PropertyInfo property in properties)
            result[property.Name] = Convert.ToInt64(property.GetValue(value), CultureInfo.InvariantCulture);
        return result;
    }
}

sealed class ProductContext(string name, string directory) : AssemblyLoadContext(name, isCollectible: false)
{
    protected override Assembly? Load(AssemblyName name)
    {
        string path = Path.Combine(directory, name.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }
}

sealed record World(object Instance, Action<bool> Step, Func<byte[]> Save);
sealed record Sample(int RelativeTick, double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2)
{
    public SortedDictionary<string, long> Phases { get; set; } = new(StringComparer.Ordinal);
}
