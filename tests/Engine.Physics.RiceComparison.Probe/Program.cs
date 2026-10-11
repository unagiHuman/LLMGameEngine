using System.Diagnostics;
using System.Diagnostics.Tracing;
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
    ["harness"] = new { assembly = typeof(Product).Assembly.Location, sha256 = Hash(File.ReadAllBytes(typeof(Product).Assembly.Location)) },
    ["measuredTicksRequested"] = measuredTicks,
    ["budgetMilliseconds"] = 15.625,
    ["measurementScope"] = "Step only, with closed Action<bool> delegate call overhead included. Reflection binding, Load, Save, statistics, phase collection, oracle checks, exact comparisons and self validation are outside each clock/allocation window. Current-thread allocation suits the worker1 serial sphere path. Natural GC; no forced collection or affinity change. Untimed validation work can affect subsequent Step GC/cache state equally but is not included in Step measurements.",
    ["threadCpuScope"] = "Optional Linux x64 CoreCLR clock_gettime(CLOCK_THREAD_CPUTIME_ID=3). This measures CPU consumed by the calling thread, excluding time descheduled and CPU on other threads. CPU reads surround the existing Stopwatch Step window; CPU time includes the small nearby clock-read and Stopwatch overhead. Allocation/GC windows also include these reads. Unsupported platforms return null; native clock errors fail the run. Phase timings and the 15.625 ms budget remain wall time. Thread CPU time cannot establish 64 Hz performance.",
    ["order"] = "baseline first on even relative ticks, candidate first on odd relative ticks; same process, independent AssemblyLoadContexts",
    ["percentiles"] = "Median is midpoint of two middle sorted samples; p95 is nearest-rank ceil(0.95 * count).",
    ["phaseScope"] = "CandidateCoverage, ContactDiscovery and ContactRows are subdivisions of Preparation; phase sums are listed individually and must not be added to Total.",
    ["initialGridReuseScope"] = "Optional private per-trial bool, reflected outside the Step clocks after accepted calls. A cold Load has no retained final grid, so this cache diagnostic is not compared across midpoint Load; full Save, all29 statistics and every public work field still are. Null means the product lacks the diagnostic.",
    ["normalMassFastRowsScope"] = "Optional private actual normal first-preparation count, reflected outside Step clocks after accepted calls. Prepared normal rows survive accepted Ticks but are cold after Load. This cache performance diagnostic is not public work and is not compared across midpoint Load; all Save, statistics and public work comparisons remain unchanged. Null means the product lacks the diagnostic.",
};
int comparedWarmTicks = 0, comparedMeasuredTicks = 0;
try
{
    ThreadCpuClock.Initialize();
    string baselineDir = Path.GetFullPath(Required(arguments, "baseline"));
    string candidateDir = Path.GetFullPath(Required(arguments, "candidate"));
    string inputPath = Path.GetFullPath(Required(arguments, "input"));
    byte[] input = File.ReadAllBytes(inputPath);
    int warm = int.Parse(arguments.GetValueOrDefault("warm", "32"), CultureInfo.InvariantCulture);
    if (warm is not (0 or 16 or 32)) throw new ArgumentException("--warm must be 0, 16 or 32; 0 is for a smoke run.");
    if (measuredTicks is not (1 or 32)) throw new ArgumentException("--ticks must be 1 or 32; 1 is for a smoke run.");
    bool profile = bool.Parse(arguments.GetValueOrDefault("profile", "true"));
    bool traceMarkers = bool.Parse(arguments.GetValueOrDefault("trace-markers", "false"));
    RunStep runStep = Run;
    if (traceMarkers) runStep = RunTraced;
    string comparison = arguments.GetValueOrDefault("comparison", "exact");
    if (comparison is not ("exact" or "quality")) throw new ArgumentException("--comparison must be exact or quality.");
    if (comparison == "exact" && (arguments.ContainsKey("baseline-solver") || arguments.ContainsKey("candidate-solver")))
        throw new ArgumentException("Named solver conversion requires --comparison quality.");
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
    report["traceMarkers"] = traceMarkers;
    report["traceMarkerProvider"] = StepEvents.ProviderName;
    report["traceMarkerScope"] = "Optional diagnostic StepStart(1)/StepStop(2), keyword 0x1, informational level. Product, phase, relativeTick and sequence identify warm, measured, replay and load-suffix calls. Markers surround Run outside its wall/CPU/allocation windows; marker intervals also contain the small Run bookkeeping. Marker and trace collection overhead can affect subsequent execution. Disabled selects the original Run without EventSource calls or additional clocks; traced runs are diagnostics, not untraced performance evidence.";
    report["comparison"] = comparison;
    report["tossAtRelativeTicks"] = tossAt.Order().ToArray();
    if (comparison == "quality")
    {
        RunQuality(baseline, candidate, input, Required(arguments, "baseline-solver"), Required(arguments, "candidate-solver"),
            profile, warm, measuredTicks, tossAt, runStep, report, baselineSamples, candidateSamples, ref comparedWarmTicks, ref comparedMeasuredTicks);
    }
    else
    {
        RunExact(baseline, candidate, input, profile, warm, measuredTicks, tossAt, runStep, report,
            baselineSamples, candidateSamples, ref comparedWarmTicks, ref comparedMeasuredTicks);
    }
    report["status"] = "passed";
}
catch (Exception exception)
{
    report["status"] = "failed";
    report["failure"] = exception.ToString();
    Console.Error.WriteLine(exception.Message);
}
report["host"] = Host();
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
            throw new ArgumentException("Usage: --baseline DIR --candidate DIR --input SPHERE_SNAPSHOT --output NEW_DIR [--warm 16|32] [--profile true|false] [--trace-markers true|false] [--toss-at 0] [--comparison exact|quality] [--baseline-solver NAME --candidate-solver NAME] [--baseline-source LABEL] [--candidate-source LABEL]. Smoke only: --ticks 1 --warm 0.");
        if (!result.TryAdd(args[index][2..], args[index + 1]))
            throw new ArgumentException("Duplicate argument: " + args[index]);
    }
    string[] known = ["baseline", "candidate", "input", "output", "warm", "ticks", "profile", "trace-markers", "toss-at", "baseline-source", "candidate-source", "comparison", "baseline-solver", "candidate-solver"];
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
        threadCpuClockSupported = ThreadCpuClock.IsSupported,
        serverGc = System.Runtime.GCSettings.IsServerGC, latencyMode = System.Runtime.GCSettings.LatencyMode.ToString(), environment = env };
}

static void RunPair(World baseline, World candidate, bool toss, int tick, List<Sample>? baselineSamples,
    List<Sample>? candidateSamples, RunStep runStep, string phase)
{
    if ((tick & 1) == 0)
    {
        runStep(baseline, toss, tick, baselineSamples, phase);
        runStep(candidate, toss, tick, candidateSamples, phase);
    }
    else
    {
        runStep(candidate, toss, tick, candidateSamples, phase);
        runStep(baseline, toss, tick, baselineSamples, phase);
    }
}

static void Run(World world, bool toss, int tick, List<Sample>? samples, string phase)
{
    if (samples is null) { world.Step(toss); return; }
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
    long? cpuStart = ThreadCpuClock.ReadNanoseconds();
    long start = Stopwatch.GetTimestamp();
    world.Step(toss);
    long elapsed = Stopwatch.GetTimestamp() - start;
    long? cpuEnd = ThreadCpuClock.ReadNanoseconds();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    double? cpuMilliseconds = cpuStart.HasValue && cpuEnd.HasValue ? checked(cpuEnd.Value - cpuStart.Value) / 1_000_000.0 : null;
    if (cpuMilliseconds < 0) throw new InvalidOperationException("Thread CPU clock moved backwards.");
    samples.Add(new Sample(tick, elapsed * 1000.0 / Stopwatch.Frequency, allocated,
        GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2)
        { NullableThreadCpuMilliseconds = cpuMilliseconds });
}

static void RunTraced(World world, bool toss, int tick, List<Sample>? samples, string phase)
{
    var events = StepEvents.Log;
    long sequence = events.NextSequence();
    events.StepStart(world.ProductName, phase, tick, sequence);
    bool completed = false;
    try
    {
        Run(world, toss, tick, samples, phase);
        completed = true;
    }
    finally { events.StepStop(world.ProductName, phase, tick, sequence, completed); }
}

static void Compare(Product baseline, Product candidate, World old, World current,
    byte[] baselineSave, byte[] candidateSave, string phase, int tick)
{
    if (!baselineSave.AsSpan().SequenceEqual(candidateSave))
        throw new InvalidOperationException($"{phase} relative tick {tick}: Save bytes differ (baseline {Hash(baselineSave)}, candidate {Hash(candidateSave)}).");
    var baselineStatistics = baseline.Statistics(old);
    var candidateStatistics = candidate.Statistics(current);
    foreach (var pair in baselineStatistics)
        if (!candidateStatistics.TryGetValue(pair.Key, out long value) || pair.Value != value)
            throw new InvalidOperationException($"{phase} relative tick {tick}: statistic {pair.Key} differs (baseline {pair.Value}, candidate {value}).");
}

static void RunExact(Product baseline, Product candidate, byte[] input, bool profile, int warm, int measuredTicks,
    HashSet<int> tossAt, RunStep runStep, Dictionary<string, object?> report, List<Sample> baselineSamples, List<Sample> candidateSamples,
    ref int comparedWarmTicks, ref int comparedMeasuredTicks)
{
    report["statisticPropertiesCompared"] = baseline.StatisticNames;
    if (!baseline.StatisticNames.SequenceEqual(candidate.StatisticNames))
        throw new InvalidOperationException("Product statistics schemas differ.");
    var quality = QualityMetadata(baseline, candidate);
    quality["window"] = "saved-input";
    quality["scope"] = "Same sphere snapshot loaded without solver conversion. Serialized warm state is retained. Dry-run warm primes each implementation, then the original bytes, including their original warm authority, are reloaded for measurement. Cross-product full Save bytes and all integer statistics must match on every warm and measured tick. Each product's own replay and midpoint Load suffix are validated after measurement; work dictionaries are recorded and compared within each product only.";
    report["quality"] = quality;
    Snapshot inputState = Snapshot.Read(input);
    World old = baseline.Load(input, profile), current = candidate.Load(input, profile);
    report["world"] = baseline.Describe(old);
    quality["baselineWorld"] = baseline.Describe(old);
    quality["candidateWorld"] = candidate.Describe(current);
    if (!JsonSerializer.Serialize(baseline.Describe(old)).Equals(JsonSerializer.Serialize(candidate.Describe(current)), StringComparison.Ordinal))
        throw new InvalidOperationException("Loaded world descriptions differ.");
    RequireRoundTrip(baseline, input, profile, "baseline initial input");
    RequireRoundTrip(candidate, input, profile, "candidate initial input");
    quality["baselineInput"] = InputMetadata(input, inputState);
    quality["candidateInput"] = InputMetadata(input, inputState);
    quality["initialBodiesAndClockExact"] = true;
    quality["inputWarmRetained"] = true;
    Geometry baselineGeometry = baseline.Geometry(old), candidateGeometry = candidate.Geometry(current);
    if (baselineGeometry != candidateGeometry)
        throw new InvalidOperationException("Initial sphere/bowl geometry differs.");
    quality["sharedInitialGeometryCentimetres"] = baselineGeometry;
    quality["baselineInputQuality"] = CheckQuality(baseline, old, inputState, "baseline input", -1);
    quality["candidateInputQuality"] = CheckQuality(candidate, current, inputState, "candidate input", -1);
    var oldWarmQuality = new List<QualityReading>();
    var currentWarmQuality = new List<QualityReading>();
    for (int tick = 0; tick < warm; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, null, null, runStep, "warm");
        byte[] oldSave = old.Save(), currentSave = current.Save();
        Compare(baseline, candidate, old, current, oldSave, currentSave, "warm", tick);
        Snapshot oldState = Snapshot.Read(oldSave), currentState = Snapshot.Read(currentSave);
        RequireClock(oldState, inputState.Tick + tick + 1);
        RequireClock(currentState, inputState.Tick + tick + 1);
        RequireSameClock(oldState, currentState);
        oldWarmQuality.Add(CheckQuality(baseline, old, oldState, "baseline warm", tick));
        currentWarmQuality.Add(CheckQuality(candidate, current, currentState, "candidate warm", tick));
        comparedWarmTicks++;
    }
    byte[] oldWarmed = old.Save(), currentWarmed = current.Save();
    RequireRoundTrip(baseline, oldWarmed, profile, "baseline warm boundary");
    RequireRoundTrip(candidate, currentWarmed, profile, "candidate warm boundary");
    quality["warmBoundary"] = new
    {
        startTick = inputState.Tick,
        beforeFinalStepTick = warm > 0 ? inputState.Tick + warm - 1 : (long?)null,
        finalTick = inputState.Tick + warm,
        baseline = QualitySummary(oldWarmQuality), candidate = QualitySummary(currentWarmQuality),
        baselineState = InputMetadata(oldWarmed, Snapshot.Read(oldWarmed)),
        candidateState = InputMetadata(currentWarmed, Snapshot.Read(currentWarmed)),
        baselineLoadExact = true, candidateLoadExact = true,
        restoredMeasurementStartTick = inputState.Tick,
    };
    // JIT warm-up does not replace the serialized input authority or retain private caches.
    old = baseline.Load(input, profile);
    current = candidate.Load(input, profile);
    var oldSaves = new List<byte[]>();
    var currentSaves = new List<byte[]>();
    for (int tick = 0; tick < measuredTicks; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, baselineSamples, candidateSamples, runStep, "measured");
        byte[] oldSave = old.Save(), currentSave = current.Save();
        Compare(baseline, candidate, old, current, oldSave, currentSave, "measured", tick);
        oldSaves.Add(oldSave); currentSaves.Add(currentSave);
        Snapshot oldState = Snapshot.Read(oldSave), currentState = Snapshot.Read(currentSave);
        RequireClock(oldState, inputState.Tick + tick + 1);
        RequireClock(currentState, inputState.Tick + tick + 1);
        RequireSameClock(oldState, currentState);
        Record(baseline, old, oldState, baselineSamples[^1], profile, "baseline", tick);
        Record(candidate, current, currentState, candidateSamples[^1], profile, "candidate", tick);
        comparedMeasuredTicks++;
    }
    quality["baselineMeasuredQuality"] = QualitySummary(baselineSamples.Select(sample => sample.Quality!).ToList());
    quality["candidateMeasuredQuality"] = QualitySummary(candidateSamples.Select(sample => sample.Quality!).ToList());
    quality["baselineSelfValidation"] = SelfValidate(baseline, input, oldSaves, baselineSamples, profile, tossAt, runStep, "baseline");
    quality["candidateSelfValidation"] = SelfValidate(candidate, input, currentSaves, candidateSamples, profile, tossAt, runStep, "candidate");
    report["finalSave"] = new { bytes = oldSaves[^1].Length, baselineSha256 = Hash(oldSaves[^1]), candidateSha256 = Hash(currentSaves[^1]) };
    report["finalStatistics"] = baseline.Statistics(old);
}

static Dictionary<string, object?> QualityMetadata(Product baseline, Product candidate) => new()
{
    ["oracle"] = "Independent double from raw fixed point; every unordered sphere pair, open spherical bowl and floor. No production grid, normals, closest-distance helper or float Vector3/Quaternion.",
    ["oracleLimitMillimetres"] = 0.2501,
    ["baselineStatisticProperties"] = baseline.StatisticNames,
    ["candidateStatisticProperties"] = candidate.StatisticNames,
    ["baselineAdaptiveWorkSupported"] = baseline.HasAdaptiveWork,
    ["candidateAdaptiveWorkSupported"] = candidate.HasAdaptiveWork,
    ["baselineCoverageWorkSupported"] = baseline.HasCoverageWork,
    ["candidateCoverageWorkSupported"] = candidate.HasCoverageWork,
    ["baselineGeometryWorkSupported"] = baseline.HasGeometryWork,
    ["candidateGeometryWorkSupported"] = candidate.HasGeometryWork,
};

static void RunQuality(Product baseline, Product candidate, byte[] input, string baselineSolver, string candidateSolver,
    bool profile, int warm, int measuredTicks, HashSet<int> tossAt, RunStep runStep, Dictionary<string, object?> report,
    List<Sample> baselineSamples, List<Sample> candidateSamples, ref int comparedWarmTicks, ref int comparedMeasuredTicks)
{
    var quality = QualityMetadata(baseline, candidate);
    quality["window"] = "conversion-start";
    quality["scope"] = "Common body/clock input with warm discarded by public conversion through SphereContacts W07. Dry-run warm primes each implementation, then original converted cold authority is reloaded for measurement. Cross-solver Save/statistics equality is not required. Complete measured snapshots are retained for each solver's own untimed replay and midpoint Load suffix after the timing window.";
    report["quality"] = quality;
    Snapshot original = Snapshot.Read(input);
    byte[] common = baseline.Load(input, false, "SphereContacts").Save();
    Snapshot commonState = Snapshot.Read(common);
    RequireSameBodies(original, commonState, "Source to common conversion");
    if (commonState.Header != "RICEW07" || commonState.WarmCount != 0 || commonState.WarmStep != 0)
        throw new InvalidOperationException("Common conversion must produce a cold W07 input. A SphereContacts source retaining warm is unsuitable.");
    World old = baseline.Load(common, profile, baselineSolver), current = candidate.Load(common, profile, candidateSolver);
    byte[] baselineInput = old.Save(), candidateInput = current.Save();
    Snapshot oldInputState = Snapshot.Read(baselineInput), currentInputState = Snapshot.Read(candidateInput);
    RequireSameBodies(commonState, oldInputState, "Baseline cold conversion");
    RequireSameBodies(commonState, currentInputState, "Candidate cold conversion");
    if (oldInputState.WarmCount != 0 || oldInputState.WarmStep != 0 || currentInputState.WarmCount != 0 || currentInputState.WarmStep != 0)
        throw new InvalidOperationException("Both solver conversions must discard warm state.");
    quality["commonInput"] = InputMetadata(common, commonState);
    quality["baselineInput"] = InputMetadata(baselineInput, oldInputState);
    quality["candidateInput"] = InputMetadata(candidateInput, currentInputState);
    quality["initialBodiesAndClockExact"] = true;
    quality["baselineWorld"] = baseline.Describe(old);
    quality["candidateWorld"] = candidate.Describe(current);
    Geometry baselineGeometry = baseline.Geometry(old), candidateGeometry = candidate.Geometry(current);
    if (baselineGeometry != candidateGeometry)
        throw new InvalidOperationException("Initial sphere/bowl geometry differs.");
    quality["sharedInitialGeometryCentimetres"] = baselineGeometry;
    var oldWarmQuality = new List<QualityReading>();
    var currentWarmQuality = new List<QualityReading>();
    for (int tick = 0; tick < warm; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, null, null, runStep, "warm");
        Snapshot oldState = Snapshot.Read(old.Save()), currentState = Snapshot.Read(current.Save());
        RequireClock(oldState, oldInputState.Tick + tick + 1);
        RequireClock(currentState, currentInputState.Tick + tick + 1);
        RequireSameClock(oldState, currentState);
        oldWarmQuality.Add(CheckQuality(baseline, old, oldState, "baseline warm", tick));
        currentWarmQuality.Add(CheckQuality(candidate, current, currentState, "candidate warm", tick));
        comparedWarmTicks++;
    }
    byte[] oldWarmed = old.Save(), currentWarmed = current.Save();
    RequireRoundTrip(baseline, oldWarmed, profile, "baseline warm boundary");
    RequireRoundTrip(candidate, currentWarmed, profile, "candidate warm boundary");
    quality["warmBoundary"] = new
    {
        startTick = commonState.Tick,
        beforeFinalStepTick = warm > 0 ? commonState.Tick + warm - 1 : (long?)null,
        finalTick = commonState.Tick + warm,
        baseline = QualitySummary(oldWarmQuality), candidate = QualitySummary(currentWarmQuality),
        baselineLoadExact = true, candidateLoadExact = true,
        restoredMeasurementStartTick = commonState.Tick,
    };
    old = baseline.Load(baselineInput, profile);
    current = candidate.Load(candidateInput, profile);
    var oldSaves = new List<byte[]>();
    var currentSaves = new List<byte[]>();
    for (int tick = 0; tick < measuredTicks; tick++)
    {
        RunPair(old, current, tossAt.Contains(tick), tick, baselineSamples, candidateSamples, runStep, "measured");
        byte[] oldSave = old.Save(), currentSave = current.Save();
        oldSaves.Add(oldSave); currentSaves.Add(currentSave);
        Snapshot oldState = Snapshot.Read(oldSave), currentState = Snapshot.Read(currentSave);
        RequireClock(oldState, commonState.Tick + tick + 1);
        RequireClock(currentState, commonState.Tick + tick + 1);
        RequireSameClock(oldState, currentState);
        Record(baseline, old, oldState, baselineSamples[^1], profile, "baseline", tick);
        Record(candidate, current, currentState, candidateSamples[^1], profile, "candidate", tick);
        comparedMeasuredTicks++;
    }
    quality["baselineMeasuredQuality"] = QualitySummary(baselineSamples.Select(sample => sample.Quality!).ToList());
    quality["candidateMeasuredQuality"] = QualitySummary(candidateSamples.Select(sample => sample.Quality!).ToList());
    quality["baselineSelfValidation"] = SelfValidate(baseline, baselineInput, oldSaves, baselineSamples, profile, tossAt, runStep, "baseline");
    quality["candidateSelfValidation"] = SelfValidate(candidate, candidateInput, currentSaves, candidateSamples, profile, tossAt, runStep, "candidate");
    report["finalSave"] = new
    {
        baselineBytes = oldSaves[^1].Length, candidateBytes = currentSaves[^1].Length,
        baselineSha256 = Hash(oldSaves[^1]), candidateSha256 = Hash(currentSaves[^1]),
    };
    report["finalStatistics"] = new { baseline = baseline.Statistics(old), candidate = candidate.Statistics(current) };

}

static void Record(Product product, World world, Snapshot state, Sample sample, bool profile, string name, int tick)
{
    sample.Quality = CheckQuality(product, world, state, name + " measured", tick);
    sample.Statistics = product.Statistics(world);
    sample.AdaptiveWork = product.AdaptiveWork(world);
    sample.CoverageWork = product.CoverageWork(world);
    sample.GeometryWork = product.GeometryWork(world);
    sample.InitialGridReused = product.InitialGridReuse(world);
    sample.NormalMassFastRows = product.NormalMassFastRows(world);
    if (profile) sample.Phases = product.Timings(world);
}

static object InputMetadata(byte[] bytes, Snapshot state) => new
{
    bytes = bytes.Length, sha256 = Hash(bytes), format = state.Header, count = state.Count,
    tick = state.Tick, tossStart = state.TossStart, solverValue = state.Solver, shapeValue = state.Shape,
    warmCount = state.WarmCount, warmStepRaw = state.WarmStep, bodySha256 = Hash(state.Bodies),
};

static void RequireSameBodies(Snapshot first, Snapshot second, string phase)
{
    RequireSameClock(first, second);
    if (!first.Bodies.AsSpan().SequenceEqual(second.Bodies))
        throw new InvalidOperationException(phase + ": body raw bytes differ.");
}

static void RequireSameClock(Snapshot first, Snapshot second)
{
    if (first.Count != second.Count || first.Tick != second.Tick || first.TossStart != second.TossStart || first.Shape != second.Shape)
        throw new InvalidOperationException("Body count, Tick, toss clock or shape differs.");
}

static void RequireClock(Snapshot state, long expected)
{
    if (state.Tick != expected) throw new InvalidOperationException($"Clock mismatch: expected {expected}, actual {state.Tick}.");
}

static void RequireRoundTrip(Product product, byte[] bytes, bool profile, string phase)
{
    if (!bytes.AsSpan().SequenceEqual(product.Load(bytes, profile).Save()))
        throw new InvalidOperationException(phase + ": Load/Save bytes differ.");
}

static object SelfValidate(Product product, byte[] input, List<byte[]> expected, List<Sample> samples,
    bool profile, HashSet<int> tossAt, RunStep runStep, string name)
{
    World replay = product.Load(input, profile);
    RequireRoundTrip(product, input, profile, name + " initial input");
    for (int tick = 0; tick < expected.Count; tick++)
    {
        runStep(replay, tossAt.Contains(tick), tick, null, "replay");
        CompareExpected(replay, tick, "replay");
    }
    int checkpoint = expected.Count / 2;
    byte[] checkpointSave = checkpoint == 0 ? input : expected[checkpoint - 1];
    RequireRoundTrip(product, checkpointSave, profile, name + " midpoint");
    World loaded = product.Load(checkpointSave, profile);
    for (int tick = checkpoint; tick < expected.Count; tick++)
    {
        runStep(loaded, tossAt.Contains(tick), tick, null, "load-suffix");
        CompareExpected(loaded, tick, "Load suffix");
    }
    return new { replayTicks = expected.Count, replaySaveAndStatisticsExact = true,
        replayAdaptiveWorkExact = product.HasAdaptiveWork ? true : (bool?)null,
        replayCoverageWorkExact = product.HasCoverageWork ? true : (bool?)null,
        replayGeometryWorkExact = product.HasGeometryWork ? true : (bool?)null,
        replayNormalMassFastRowsExact = product.HasNormalMassFastRows ? true : (bool?)null,
        loadCheckpointRelativeTick = checkpoint, loadCheckpointTick = Snapshot.Read(checkpointSave).Tick,
        loadSuffixTicks = expected.Count - checkpoint, loadSaveAndStatisticsExact = true,
        loadAdaptiveWorkExact = product.HasAdaptiveWork ? true : (bool?)null,
        loadCoverageWorkExact = product.HasCoverageWork ? true : (bool?)null,
        loadGeometryWorkExact = product.HasGeometryWork ? true : (bool?)null };

    void CompareExpected(World world, int tick, string phase)
    {
        if (!expected[tick].AsSpan().SequenceEqual(world.Save()))
            throw new InvalidOperationException($"{name} {phase} relative tick {tick}: full Save bytes differ.");
        if (!product.Statistics(world).SequenceEqual(samples[tick].Statistics!))
            throw new InvalidOperationException($"{name} {phase} relative tick {tick}: statistics differ.");
        CompareWork(product.AdaptiveWork(world), samples[tick].AdaptiveWork, "LastAdaptiveWork");
        CompareWork(product.CoverageWork(world), samples[tick].CoverageWork, "LastAdaptiveCoverageWork");
        CompareWork(product.GeometryWork(world), samples[tick].GeometryWork, "LastAdaptiveGeometryWork");
        // Replay starts with the same cold cache and history as measurement.
        // Midpoint Load intentionally discards Prepared normal rows.
        if (phase == "replay" && product.NormalMassFastRows(world) != samples[tick].NormalMassFastRows)
            throw new InvalidOperationException($"{name} {phase} relative tick {tick}: normal preparation cache diagnostic differs.");

        void CompareWork(SortedDictionary<string, long>? actual, SortedDictionary<string, long>? expectedWork, string property)
        {
            if (actual is null && expectedWork is null) return;
            if (actual is null || expectedWork is null || !actual.SequenceEqual(expectedWork))
                throw new InvalidOperationException($"{name} {phase} relative tick {tick}: {property} differs. Expected={JsonSerializer.Serialize(expectedWork)}, actual={JsonSerializer.Serialize(actual)}.");
        }
    }
}

static QualityReading CheckQuality(Product product, World world, Snapshot snapshot, string phase, int tick)
{
    Geometry geometry = product.Geometry(world);
    if (geometry.Half != 0 || snapshot.Shape != 1) throw new InvalidOperationException("Quality comparison requires spheres.");
    var positions = new DVector[snapshot.Count];
    for (int i = 0; i < positions.Length; i++)
        positions[i] = new(BitConverter.ToInt64(snapshot.Bodies, i * 96) / 65536.0,
            BitConverter.ToInt64(snapshot.Bodies, i * 96 + 8) / 65536.0,
            BitConverter.ToInt64(snapshot.Bodies, i * 96 + 16) / 65536.0);
    double pair = 0, bowl = 0, floor = 0;
    long pairs = 0;
    for (int i = 0; i < positions.Length; i++)
    {
        DVector p = positions[i];
        for (int j = i + 1; j < positions.Length; j++)
        {
            DVector delta = positions[j] - p;
            pair = Math.Max(pair, (2 * geometry.Radius - Math.Sqrt(delta.SquaredLength)) * 10);
            pairs++;
        }
        DVector local = geometry.InverseRotate(p - geometry.BowlPosition);
        if (local.Y <= geometry.BowlDepth)
        {
            double distance = Math.Sqrt((local - new DVector(0, geometry.BowlRadius, 0)).SquaredLength);
            // The prototype's open spherical shell is supported near the bowl;
            // remote escaped grains are reported by statistics, not shell depth.
            if (distance <= geometry.BowlRadius + 3 * geometry.Radius)
                bowl = Math.Max(bowl, (distance - geometry.BowlRadius + geometry.Radius) * 10);
        }
        floor = Math.Max(floor, (-4 - p.Y + geometry.Radius) * 10);
    }
    var reading = new QualityReading(snapshot.Tick, pairs, pair, bowl, floor);
    if (pair > 0.2501 || bowl > 0.2501 || floor > 0.2501)
        throw new InvalidOperationException($"{phase} relative tick {tick}: oracle residual exceeds 0.2501 mm (pair={pair:R}, bowl={bowl:R}, floor={floor:R}).");
    return reading;
}

static object QualitySummary(List<QualityReading> readings) => new
{
    checkedTicks = readings.Count, checkedPairs = readings.Sum(reading => reading.Pairs),
    maximumPairMillimetres = readings.Count == 0 ? 0 : readings.Max(reading => reading.PairMillimetres),
    maximumBowlMillimetres = readings.Count == 0 ? 0 : readings.Max(reading => reading.BowlMillimetres),
    maximumFloorMillimetres = readings.Count == 0 ? 0 : readings.Max(reading => reading.FloorMillimetres),
};

static object Summarize(List<Sample> samples)
{
    if (samples.Count == 0) return new { count = 0 };
    double[] times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
    double[] cpuTimes = samples.Where(sample => sample.NullableThreadCpuMilliseconds.HasValue)
        .Select(sample => sample.NullableThreadCpuMilliseconds!.Value).Order().ToArray();
    var phaseSum = new SortedDictionary<string, long>(StringComparer.Ordinal);
    foreach (Sample sample in samples)
        foreach (var phase in sample.Phases)
            phaseSum[phase.Key] = phaseSum.GetValueOrDefault(phase.Key) + phase.Value;
    return new { count = samples.Count, meanMilliseconds = times.Average(),
        medianMilliseconds = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
        p95Milliseconds = times[(int)Math.Ceiling(times.Length * 0.95) - 1], maximumMilliseconds = times[^1],
        overBudgetCount = times.Count(time => time > 15.625),
        initialGridReuseSampleCount = samples.Count(sample => sample.InitialGridReused.HasValue),
        initialGridReuseCount = samples.Count(sample => sample.InitialGridReused == true),
        normalMassFastRowsSampleCount = samples.Count(sample => sample.NormalMassFastRows.HasValue),
        normalMassFastRowsTotal = samples.Any(sample => sample.NormalMassFastRows.HasValue)
            ? samples.Sum(sample => sample.NormalMassFastRows ?? 0) : (long?)null,
        threadCpuSampleCount = cpuTimes.Length,
        meanThreadCpuMilliseconds = cpuTimes.Length == 0 ? (double?)null : cpuTimes.Average(),
        medianThreadCpuMilliseconds = cpuTimes.Length == 0 ? (double?)null : (cpuTimes[(cpuTimes.Length - 1) / 2] + cpuTimes[cpuTimes.Length / 2]) / 2,
        p95ThreadCpuMilliseconds = cpuTimes.Length == 0 ? (double?)null : cpuTimes[(int)Math.Ceiling(cpuTimes.Length * 0.95) - 1],
        maximumThreadCpuMilliseconds = cpuTimes.Length == 0 ? (double?)null : cpuTimes[^1],
        meanAllocatedBytes = samples.Average(sample => sample.AllocatedBytes), maximumAllocatedBytes = samples.Max(sample => sample.AllocatedBytes),
        gen0Collections = samples.Sum(sample => sample.Gen0), gen1Collections = samples.Sum(sample => sample.Gen1), gen2Collections = samples.Sum(sample => sample.Gen2),
        phaseSumStopwatchTicks = phaseSum, phaseSumMilliseconds = phaseSum.ToDictionary(pair => pair.Key, pair => pair.Value * 1000.0 / Stopwatch.Frequency), samples };
}

static class ThreadCpuClock
{
    public static bool IsSupported { get; private set; }

    public static void Initialize()
    {
        // Linux x64 timespec uses two 64-bit longs. Do not apply this ABI elsewhere.
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        ReadNativeNanoseconds();
        IsSupported = true;
    }

    public static long? ReadNanoseconds()
    {
        if (!IsSupported) return null;
        try { return ReadNativeNanoseconds(); }
        catch { IsSupported = false; throw; }
    }

    private static long ReadNativeNanoseconds()
    {
        if (ClockGetTime(3, out TimeSpec value) != 0)
            throw new InvalidOperationException("clock_gettime(CLOCK_THREAD_CPUTIME_ID) failed; errno=" + Marshal.GetLastPInvokeError());
        if (value.Seconds < 0 || value.Nanoseconds is < 0 or >= 1_000_000_000)
            throw new InvalidOperationException("Thread CPU clock returned an invalid timespec.");
        return checked(value.Seconds * 1_000_000_000 + value.Nanoseconds);
    }

    [DllImport("libc", EntryPoint = "clock_gettime", SetLastError = true)]
    private static extern int ClockGetTime(int clockId, out TimeSpec value);

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public long Seconds;
        public long Nanoseconds;

        public TimeSpec(long seconds, long nanoseconds)
        {
            Seconds = seconds;
            Nanoseconds = nanoseconds;
        }
    }
}

sealed class Product
{
    private readonly string name;
    private readonly Type worldType;
    private readonly MethodInfo load, convert;
    private readonly Type solverType, shapeType;
    private readonly PropertyInfo collectTimings, statistics, timings;
    private readonly PropertyInfo? adaptiveWork, coverageWork, geometryWork;
    private readonly FieldInfo? initialGridReuse, normalMassFastRows;
    private readonly PropertyInfo[] statisticProperties, timingProperties;
    public string[] StatisticNames => statisticProperties.Select(property => property.Name).ToArray();
    public bool HasAdaptiveWork => adaptiveWork is not null;
    public bool HasCoverageWork => coverageWork is not null;
    public bool HasGeometryWork => geometryWork is not null;
    public bool HasNormalMassFastRows => normalMassFastRows is not null;

    public Product(string name, string directory)
    {
        this.name = name;
        var context = new ProductContext(name, directory);
        Assembly assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.dll"));
        worldType = assembly.GetType("Engine.Physics.Grains.RiceGrainWorld", throwOnError: true)!;
        load = worldType.GetMethod("Load", [typeof(byte[])])!;
        solverType = assembly.GetType("Engine.Physics.Grains.RiceSolverMode", throwOnError: true)!;
        shapeType = assembly.GetType("Engine.Physics.Grains.RiceCollisionShape", throwOnError: true)!;
        convert = worldType.GetMethod("Load", [typeof(byte[]), solverType, shapeType])!;
        collectTimings = worldType.GetProperty("CollectTimings")!;
        statistics = worldType.GetProperty("LastStatistics")!;
        timings = worldType.GetProperty("LastTimings")!;
        adaptiveWork = worldType.GetProperty("LastAdaptiveWork");
        coverageWork = worldType.GetProperty("LastAdaptiveCoverageWork");
        geometryWork = worldType.GetProperty("LastAdaptiveGeometryWork");
        initialGridReuse = worldType.GetField("adaptiveInitialGridReusedThisTrial", BindingFlags.Instance | BindingFlags.NonPublic);
        if (initialGridReuse is not null && initialGridReuse.FieldType != typeof(bool))
            throw new InvalidOperationException("Initial grid reuse diagnostic must be a bool.");
        normalMassFastRows = worldType.GetField("adaptiveNormalMassFastRows", BindingFlags.Instance | BindingFlags.NonPublic);
        if (normalMassFastRows is not null && normalMassFastRows.FieldType != typeof(long))
            throw new InvalidOperationException("Normal mass fast rows diagnostic must be an Int64.");
        statisticProperties = statistics.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public).OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        timingProperties = timings.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.Name != "Frequency").OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        if (statisticProperties.Any(property => property.PropertyType != typeof(int) && property.PropertyType != typeof(long)))
            throw new InvalidOperationException("Statistics contain a non-integer property.");
    }

    public World Load(byte[] bytes, bool profile, string? solver = null)
    {
        object instance;
        if (solver is null) instance = load.Invoke(null, [bytes])!;
        else
        {
            if (!Enum.GetNames(solverType).Contains(solver, StringComparer.Ordinal))
                throw new ArgumentException("Unknown named solver: " + solver);
            instance = convert.Invoke(null, [bytes, Enum.Parse(solverType, solver), Enum.Parse(shapeType, "Sphere")])!;
        }
        collectTimings.SetValue(instance, profile);
        var step = worldType.GetMethod("Step", [typeof(bool)])!.CreateDelegate<Action<bool>>(instance);
        var save = worldType.GetMethod("Save", Type.EmptyTypes)!.CreateDelegate<Func<byte[]>>(instance);
        return new World(name, instance, step, save);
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
    public SortedDictionary<string, long>? AdaptiveWork(World world) => OptionalWork(adaptiveWork, world);
    public SortedDictionary<string, long>? CoverageWork(World world) => OptionalWork(coverageWork, world);
    public SortedDictionary<string, long>? GeometryWork(World world) => OptionalWork(geometryWork, world);
    public bool? InitialGridReuse(World world) => (bool?)initialGridReuse?.GetValue(world.Instance);
    public long? NormalMassFastRows(World world) => (long?)normalMassFastRows?.GetValue(world.Instance);
    private static SortedDictionary<string, long>? OptionalWork(PropertyInfo? property, World world)
    {
        if (property is null) return null;
        PropertyInfo[] properties = property.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .OrderBy(member => member.Name, StringComparer.Ordinal).ToArray();
        if (properties.Any(member => member.PropertyType != typeof(int) && member.PropertyType != typeof(long)))
            throw new InvalidOperationException(property.Name + " contains a non-integer property.");
        return ReadIntegerProperties(property.GetValue(world.Instance)!, properties);
    }

    public Geometry Geometry(World world)
    {
        const double scale = 4294967296.0;
        double WorldRaw(string name) => Convert.ToInt64(worldType.GetProperty(name)!.GetValue(world.Instance), CultureInfo.InvariantCulture) / scale;
        object bowl = worldType.GetProperty("Bowl")!.GetValue(world.Instance)!;
        object position = bowl.GetType().GetProperty("Position")!.GetValue(bowl)!;
        object orientation = bowl.GetType().GetProperty("Orientation")!.GetValue(bowl)!;
        double Component(object value, string name) => Convert.ToInt64(value.GetType().GetProperty(name)!.GetValue(value), CultureInfo.InvariantCulture) / scale;
        double x = Component(orientation, "XRaw"), y = Component(orientation, "YRaw"), z = Component(orientation, "ZRaw"), w = Component(orientation, "WRaw");
        double length = Math.Sqrt(x * x + y * y + z * z + w * w);
        if (!double.IsFinite(length) || length == 0) throw new InvalidOperationException("Invalid bowl orientation.");
        return new(WorldRaw("RadiusRaw"), WorldRaw("HalfSegmentRaw"), WorldRaw("BowlRadiusRaw"), WorldRaw("BowlDepthRaw"),
            new(Component(position, "XRaw"), Component(position, "YRaw"), Component(position, "ZRaw")),
            x / length, y / length, z / length, w / length);
    }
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

delegate void RunStep(World world, bool toss, int tick, List<Sample>? samples, string phase);

[EventSource(Name = "LLMGameEngine-RiceComparison")]
sealed class StepEvents : EventSource
{
    public const string ProviderName = "LLMGameEngine-RiceComparison";
    public static readonly StepEvents Log = new();
    private long sequence;

    public static class Keywords
    {
        public const EventKeywords Steps = (EventKeywords)1;
    }

    [NonEvent]
    public long NextSequence() => Interlocked.Increment(ref sequence);

    [Event(1, Level = EventLevel.Informational, Keywords = Keywords.Steps, Opcode = EventOpcode.Info)]
    public void StepStart(string product, string phase, int relativeTick, long sequence) =>
        WriteEvent(1, product, phase, relativeTick, sequence);

    [Event(2, Level = EventLevel.Informational, Keywords = Keywords.Steps, Opcode = EventOpcode.Info)]
    public void StepStop(string product, string phase, int relativeTick, long sequence, bool completed) =>
        WriteEvent(2, product, phase, relativeTick, sequence, completed);
}

sealed record World(string ProductName, object Instance, Action<bool> Step, Func<byte[]> Save);
sealed record Sample(int RelativeTick, double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2)
{
    public double? NullableThreadCpuMilliseconds { get; set; }
    public SortedDictionary<string, long> Phases { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, long>? Statistics { get; set; }
    public SortedDictionary<string, long>? AdaptiveWork { get; set; }
    public SortedDictionary<string, long>? CoverageWork { get; set; }
    public SortedDictionary<string, long>? GeometryWork { get; set; }
    // Cache performance only: the first call after Load is intentionally cold.
    // Save/statistics/public work still undergo the full replay/suffix checks.
    public bool? InitialGridReused { get; set; }
    public long? NormalMassFastRows { get; set; }
    public QualityReading? Quality { get; set; }
}

sealed record Snapshot(string Header, int Count, long Tick, long TossStart, int Solver, int Shape,
    int WarmCount, long WarmStep, byte[] Bodies)
{
    public static Snapshot Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        string header = reader.ReadString();
        if (header is not ("RICEW06" or "RICEW07" or "RICEW08" or "RICEW09"))
            throw new InvalidOperationException("Quality input must use a supported sphere snapshot format.");
        int count = reader.ReadInt32(); long tick = reader.ReadInt64(), start = reader.ReadInt64();
        int solver = reader.ReadInt32(), shape = reader.ReadInt32(), warmCount = reader.ReadInt32();
        long warmStep = reader.ReadInt64();
        if (count is < 1 or > 1000 || shape != 1 || warmCount < 0)
            throw new InvalidOperationException("Invalid sphere snapshot prefix.");
        long expectedLength = checked(stream.Position + count * 96L + warmCount * (solver == 3 ? 180L : 172L));
        if (expectedLength != bytes.Length) throw new InvalidOperationException("Unexpected sphere snapshot body/contact layout.");
        byte[] bodies = reader.ReadBytes(count * 96);
        return new(header, count, tick, start, solver, shape, warmCount, warmStep, bodies);
    }
}

sealed record QualityReading(long Tick, long Pairs, double PairMillimetres, double BowlMillimetres, double FloorMillimetres);
readonly record struct DVector(double X, double Y, double Z)
{
    public double SquaredLength => X * X + Y * Y + Z * Z;
    public static DVector operator -(DVector first, DVector second) => new(first.X - second.X, first.Y - second.Y, first.Z - second.Z);
}
sealed record Geometry(double Radius, double Half, double BowlRadius, double BowlDepth, DVector BowlPosition,
    double X, double Y, double Z, double W)
{
    public DVector InverseRotate(DVector value) => new(
        (1 - 2 * Y * Y - 2 * Z * Z) * value.X + (2 * X * Y + 2 * Z * W) * value.Y + (2 * X * Z - 2 * Y * W) * value.Z,
        (2 * X * Y - 2 * Z * W) * value.X + (1 - 2 * X * X - 2 * Z * Z) * value.Y + (2 * Y * Z + 2 * X * W) * value.Z,
        (2 * X * Z + 2 * Y * W) * value.X + (2 * Y * Z - 2 * X * W) * value.Y + (1 - 2 * X * X - 2 * Y * Y) * value.Z);
}
