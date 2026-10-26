using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

var arguments = ParseArguments(args);
string output = Path.GetFullPath(Required(arguments, "output"));
if (Directory.Exists(output) || File.Exists(output))
    throw new ArgumentException("--output must name a new directory.");
Directory.CreateDirectory(output);

const int warmPairs = 32, measuredPairs = 128;
var scalarSamples = new List<Sample>();
var simdSamples = new List<Sample>();
var report = new Dictionary<string, object?>
{
    ["status"] = "running",
    ["startedUtc"] = DateTimeOffset.UtcNow,
    ["harness"] = new { assembly = typeof(Product).Assembly.Location, sha256 = Hash(File.ReadAllBytes(typeof(Product).Assembly.Location)) },
    ["warmPairsRequested"] = warmPairs,
    ["measuredPairsRequested"] = measuredPairs,
    ["scope"] = "Same product and same World, fixed real sweeps obtained after Load(W09) and one Step(true). Both paths are the supplied instrumented collector; scalar(false) also increments ScalarTests, so this is not a direct comparison against the original 23dbc2b scalar implementation. Closed Scan delegate overhead, SIMD SoA copy, bounds enumeration, membership checks, pair append and collector work counters are inside each collector clock/allocation window. Input physics, one canonical minX/Body sort, pairCount/membership resets, reflection, result snapshots, Save, statistics and exact comparisons are outside. This is a local collector comparison including its management costs, not a whole Step, quality or 64 Hz performance certificate. Untimed validation allocates and can affect later collector GC/cache state. Natural GC; no forced collection, affinity, tiering or PGO changes.",
    ["order"] = "scalar first on even relative iterations, SIMD first on odd iterations; 32 warm calls and 128 measured calls per path, same World and process",
    ["percentiles"] = "Median is midpoint of two middle sorted samples; p95 is nearest-rank ceil(0.95 * count).",
    ["threadCpuScope"] = "Optional Linux x64 CoreCLR clock_gettime(CLOCK_THREAD_CPUTIME_ID=3). Calling-thread CPU excludes descheduled time and CPU on other threads. CPU reads surround the Stopwatch collector window and include small nearby clock-read/Stopwatch overhead. Allocation/GC windows also include these reads. Unsupported platforms return null; native clock errors fail the run. CPU time cannot establish 64 Hz performance.",
};
int comparedWarmPairs = 0, comparedMeasuredPairs = 0;
try
{
    ThreadCpuClock.Initialize();
    string directory = Path.GetFullPath(Required(arguments, "product"));
    string inputPath = Path.GetFullPath(Required(arguments, "input"));
    byte[] input = File.ReadAllBytes(inputPath);
    report["input"] = ReadInput(inputPath, input);
    report["product"] = ProductMetadata(directory);
    var product = new Product(directory, input);
    report["world"] = product.Describe();
    report["simdAvailable"] = product.SimdAvailable;
    report["sweepCount"] = product.Count;
    report["sweepBoundsSha256"] = product.SweepHash();
    report["sortedBodyOrder"] = product.Order.ToArray();
    report["simdSoaCopyBytesPerCall"] = product.SimdAvailable ? checked(5 * product.Count * sizeof(long)) : 0;
    byte[] authority = product.Save();
    var authorityStatistics = product.Statistics();
    if (authorityStatistics.Count != 29)
        throw new InvalidOperationException("This probe requires all 29 integer LastStatistics properties.");
    report["statisticPropertiesCompared"] = authorityStatistics.Keys.ToArray();
    report["authorityStatistics"] = authorityStatistics;
    report["authoritySave"] = new { bytes = authority.Length, sha256 = Hash(authority) };
    string sweepHash = product.SweepHash();
    int[] order = product.Order.ToArray();
    Result? reference = null;
    for (int iteration = 0; iteration < warmPairs; iteration++)
    {
        RunPair(iteration, false);
        comparedWarmPairs++;
    }
    for (int iteration = 0; iteration < measuredPairs; iteration++)
    {
        RunPair(iteration, true);
        comparedMeasuredPairs++;
    }
    if (!product.Order.AsSpan().SequenceEqual(order) || product.SweepHash() != sweepHash)
        throw new InvalidOperationException("Fixed sweep geometry/order changed.");
    CheckAuthority();
    report["collectorOutput"] = reference!.Metadata();
    report["saveAndAll29StatisticsUnchanged"] = true;
    report["sweepGeometryAndOrderUnchanged"] = true;
    report["finalSaveSha256"] = Hash(product.Save());
    report["status"] = "passed";

    void RunPair(int iteration, bool measured)
    {
        Result scalar, simd;
        if ((iteration & 1) == 0)
        {
            scalar = Run(false, iteration, measured ? scalarSamples : null);
            simd = Run(true, iteration, measured ? simdSamples : null);
        }
        else
        {
            simd = Run(true, iteration, measured ? simdSamples : null);
            scalar = Run(false, iteration, measured ? scalarSamples : null);
        }
        Compare(scalar, simd, $"{(measured ? "measured" : "warm")} iteration {iteration}");
        if (reference is null) reference = scalar;
        else Compare(reference, scalar, $"fixed output iteration {iteration}");
    }

    Result Run(bool useSimd, int iteration, List<Sample>? samples)
    {
        product.Reset();
        var beforeWork = product.Work();
        bool added = false, needsReplay = false, complete;
        double wall = 0; double? cpu = null; long allocated = 0;
        int gen0 = 0, gen1 = 0, gen2 = 0;
        if (samples is null)
            complete = product.Scan(useSimd, ref added, ref needsReplay);
        else
        {
            allocated = GC.GetAllocatedBytesForCurrentThread();
            gen0 = GC.CollectionCount(0); gen1 = GC.CollectionCount(1); gen2 = GC.CollectionCount(2);
            long? cpuStart = ThreadCpuClock.ReadNanoseconds();
            long start = Stopwatch.GetTimestamp();
            complete = product.Scan(useSimd, ref added, ref needsReplay);
            long elapsed = Stopwatch.GetTimestamp() - start;
            long? cpuEnd = ThreadCpuClock.ReadNanoseconds();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            gen0 = GC.CollectionCount(0) - gen0; gen1 = GC.CollectionCount(1) - gen1; gen2 = GC.CollectionCount(2) - gen2;
            wall = elapsed * 1000.0 / Stopwatch.Frequency;
            cpu = cpuStart.HasValue && cpuEnd.HasValue ? checked(cpuEnd.Value - cpuStart.Value) / 1_000_000.0 : null;
            if (cpu < 0) throw new InvalidOperationException("Thread CPU clock moved backwards.");
        }
        Result result = product.Capture(complete, added, needsReplay);
        var work = product.Work();
        foreach (string key in work.Keys.ToArray()) work[key] = checked(work[key] - beforeWork[key]);
        if (!complete) throw new InvalidOperationException("Real sweep enumeration refused capacity.");
        CheckAuthority();
        if (samples is not null)
            samples.Add(new Sample(iteration, wall, cpu, allocated, gen0, gen1, gen2,
                complete, added, needsReplay, result.Pairs.Length,
                Hash(MemoryMarshal.AsBytes(result.Pairs.AsSpan())), Hash(MemoryMarshal.AsBytes(result.Members.AsSpan())), work));
        return result;
    }

    void CheckAuthority()
    {
        if (!authority.AsSpan().SequenceEqual(product.Save()))
            throw new InvalidOperationException("Collector changed complete public Save authority.");
        if (!authorityStatistics.SequenceEqual(product.Statistics()))
            throw new InvalidOperationException("Collector changed LastStatistics.");
    }
}
catch (Exception exception)
{
    report["status"] = "failed";
    report["failure"] = exception.ToString();
    Console.Error.WriteLine(exception.Message);
}
report["host"] = Host();
report["comparedWarmPairs"] = comparedWarmPairs;
report["comparedMeasuredPairs"] = comparedMeasuredPairs;
report["scalar"] = Summarize(scalarSamples);
report["simd"] = Summarize(simdSamples);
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
            throw new ArgumentException("Usage: --product DIR --input W09 --output NEW_DIR");
        if (!result.TryAdd(args[index][2..], args[index + 1])) throw new ArgumentException("Duplicate argument.");
    }
    if (result.Keys.Any(key => key is not ("product" or "input" or "output"))) throw new ArgumentException("Unknown argument.");
    return result;
}

static string Required(Dictionary<string, string> arguments, string name) =>
    arguments.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Missing --" + name);

static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

static object ReadInput(string path, byte[] bytes)
{
    using var stream = new MemoryStream(bytes, writable: false);
    using var reader = new BinaryReader(stream);
    string header = reader.ReadString();
    int count = reader.ReadInt32(); long tick = reader.ReadInt64(), tossStart = reader.ReadInt64();
    int solver = reader.ReadInt32(), shape = reader.ReadInt32(), warmCount = reader.ReadInt32();
    long warmStep = reader.ReadInt64();
    if (header != "RICEW09" || solver != 6 || shape != 1 || count is < 1 or > 1000 || warmCount < 0
        || checked(stream.Position + count * 96L + warmCount * 172L) != bytes.Length)
        throw new ArgumentException("Input must be a valid SphereAdaptive W09 snapshot.");
    return new { path, bytes = bytes.Length, sha256 = Hash(bytes), header, count, tick, tossStart, solver, shape, warmCount, warmStepRaw = warmStep };
}

static object ProductMetadata(string directory)
{
    var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (string path in Directory.EnumerateFiles(directory, "Engine.*.dll").Order(StringComparer.Ordinal))
        hashes.Add(Path.GetFileName(path), Hash(File.ReadAllBytes(path)));
    return new { directory, assemblySha256 = hashes };
}

static void Compare(Result scalar, Result simd, string phase)
{
    if (scalar.Complete != simd.Complete || scalar.Added != simd.Added || scalar.NeedsReplay != simd.NeedsReplay
        || !scalar.Pairs.AsSpan().SequenceEqual(simd.Pairs) || !scalar.Members.AsSpan().SequenceEqual(simd.Members))
        throw new InvalidOperationException(phase + ": collector pair count/prefix, membership or ref outputs differ.");
}

static object Summarize(List<Sample> samples)
{
    if (samples.Count == 0) return new { count = 0 };
    double[] times = samples.Select(sample => sample.Milliseconds).Order().ToArray();
    double[] cpu = samples.Where(sample => sample.NullableThreadCpuMilliseconds.HasValue)
        .Select(sample => sample.NullableThreadCpuMilliseconds!.Value).Order().ToArray();
    return new { count = samples.Count, meanMilliseconds = times.Average(),
        medianMilliseconds = (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
        p95Milliseconds = times[(int)Math.Ceiling(times.Length * 0.95) - 1], maximumMilliseconds = times[^1],
        threadCpuSampleCount = cpu.Length,
        meanThreadCpuMilliseconds = cpu.Length == 0 ? (double?)null : cpu.Average(),
        medianThreadCpuMilliseconds = cpu.Length == 0 ? (double?)null : (cpu[(cpu.Length - 1) / 2] + cpu[cpu.Length / 2]) / 2,
        p95ThreadCpuMilliseconds = cpu.Length == 0 ? (double?)null : cpu[(int)Math.Ceiling(cpu.Length * 0.95) - 1],
        maximumThreadCpuMilliseconds = cpu.Length == 0 ? (double?)null : cpu[^1],
        meanAllocatedBytes = samples.Average(sample => sample.AllocatedBytes), maximumAllocatedBytes = samples.Max(sample => sample.AllocatedBytes),
        gen0Collections = samples.Sum(sample => sample.Gen0), gen1Collections = samples.Sum(sample => sample.Gen1), gen2Collections = samples.Sum(sample => sample.Gen2), samples };
}

static object Host()
{
    var cpu = new SortedDictionary<string, string>(StringComparer.Ordinal);
    if (File.Exists("/proc/cpuinfo"))
        foreach (string line in File.ReadLines("/proc/cpuinfo"))
        {
            string[] parts = line.Split(':', 2);
            if (parts.Length == 2 && new[] { "vendor_id", "model name", "cpu family", "model", "stepping", "microcode" }.Contains(parts[0].Trim()))
                cpu.TryAdd(parts[0].Trim(), parts[1].Trim());
        }
    var env = new SortedDictionary<string, string?>(StringComparer.Ordinal);
    foreach (string key in new[] { "DOTNET_TieredCompilation", "DOTNET_TieredPGO", "DOTNET_ReadyToRun", "COMPlus_TieredCompilation", "COMPlus_TieredPGO", "COMPlus_ReadyToRun", "DOTNET_gcServer" })
        env[key] = Environment.GetEnvironmentVariable(key);
    string? allowedCpuList = File.Exists("/proc/self/status") ? File.ReadLines("/proc/self/status").FirstOrDefault(line => line.StartsWith("Cpus_allowed_list:", StringComparison.Ordinal)) : null;
    return new { processId = Environment.ProcessId, machineName = Environment.MachineName, os = RuntimeInformation.OSDescription,
        architecture = RuntimeInformation.ProcessArchitecture.ToString(), runtime = RuntimeInformation.FrameworkDescription,
        logicalProcessors = Environment.ProcessorCount, stopwatchFrequency = Stopwatch.Frequency, cpu, allowedCpuList,
        threadCpuClockSupported = ThreadCpuClock.IsSupported,
        features = new { avx = Avx.IsSupported, avx2 = Avx2.IsSupported, sse2 = Sse2.IsSupported },
        serverGc = System.Runtime.GCSettings.IsServerGC, latencyMode = System.Runtime.GCSettings.LatencyMode.ToString(), environment = env };
}

delegate bool Scan(bool useSimd, ref bool added, ref bool needsReplay);

sealed class Product
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Type worldType;
    private readonly object world;
    private readonly FieldInfo pairCount;
    private readonly PropertyInfo statistics;
    private readonly PropertyInfo[] statisticProperties;
    private readonly (int A, int B)[] pairs;
    private readonly ulong[] members;
    private readonly Array sweeps;
    private readonly FieldInfo[] workFields;
    public int Count { get; }
    public int[] Order { get; }
    public bool SimdAvailable { get; }
    public Scan Scan { get; }
    public Func<byte[]> Save { get; }

    public Product(string directory, byte[] input)
    {
        var context = new ProductContext("product", directory);
        Assembly assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Engine.Physics.dll"));
        worldType = assembly.GetType("Engine.Physics.Grains.RiceGrainWorld", throwOnError: true)!;
        world = worldType.GetMethod("Load", [typeof(byte[])])!.Invoke(null, [input])!;
        var step = worldType.GetMethod("Step", [typeof(bool)])!.CreateDelegate<Action<bool>>(world);
        Save = worldType.GetMethod("Save", Type.EmptyTypes)!.CreateDelegate<Func<byte[]>>(world);
        step(true); // Actual initial sweep preparation and all physics are outside collector timing.
        Count = (int)worldType.GetProperty("Count")!.GetValue(world)!;
        pairCount = Field("pairCount");
        pairs = ((int A, int B)[])Field("pairs").GetValue(world)!;
        members = (ulong[])Field("sphereSweepMembers").GetValue(world)!;
        sweeps = (Array)Field("sphereSweeps").GetValue(world)!;
        Order = (int[])Field("sphereSweepOrder").GetValue(world)!;
        if (sweeps.Length != Count || Order.Length != Count || members.Length != Count * ((Count + 63) / 64))
            throw new InvalidOperationException("Step did not prepare expected real sphere sweep storage.");
        for (int body = 0; body < Count; body++) Order[body] = body;
        var comparer = (IComparer<int>?)Field("sphereSweepComparer").GetValue(world)
            ?? throw new InvalidOperationException("Missing production sweep comparer.");
        Array.Sort(Order, comparer); // Existing inclusive minX, then Body comparer; outside all clocks.
        SimdAvailable = (bool)worldType.GetProperty("SphereBoundsSimdAvailable", Private)!.GetValue(world)!;
        Scan = worldType.GetMethod("EnumerateSphereSweepBounds", Private)!.CreateDelegate<Scan>(world);
        statistics = worldType.GetProperty("LastStatistics")!;
        statisticProperties = statistics.PropertyType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        if (statisticProperties.Any(property => property.PropertyType != typeof(int) && property.PropertyType != typeof(long)))
            throw new InvalidOperationException("Statistics contain a non-integer property.");
        workFields = new[] { "sphereBoundsSimdBuilds", "sphereBoundsCopiedBodies", "sphereBoundsSimdBatches", "sphereBoundsScalarTests" }
            .Select(Field).ToArray();
    }

    private FieldInfo Field(string name) => worldType.GetField(name, Private) ?? throw new MissingFieldException(worldType.FullName, name);
    public void Reset() { pairCount.SetValue(world, 0); Array.Clear(members); }
    public Result Capture(bool complete, bool added, bool needsReplay)
    {
        int count = (int)pairCount.GetValue(world)!;
        if (count < 0 || count > pairs.Length) throw new InvalidOperationException("Invalid collector pair count.");
        return new(complete, added, needsReplay, pairs.AsSpan(0, count).ToArray(), members.ToArray());
    }
    public SortedDictionary<string, long> Statistics()
    {
        object value = statistics.GetValue(world)!;
        var result = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (PropertyInfo property in statisticProperties)
            result[property.Name] = Convert.ToInt64(property.GetValue(value), CultureInfo.InvariantCulture);
        return result;
    }
    public SortedDictionary<string, long> Work()
    {
        var result = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (FieldInfo field in workFields) result[field.Name] = (long)field.GetValue(world)!;
        return result;
    }
    public object Describe() => new
    {
        count = Count, tick = worldType.GetProperty("Tick")!.GetValue(world),
        solver = worldType.GetProperty("SolverMode")!.GetValue(world)!.ToString(),
        shape = worldType.GetProperty("CollisionShape")!.GetValue(world)!.ToString(),
        contract = worldType.GetProperty("SimulationContract")!.GetValue(world),
    };
    public string SweepHash()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        Type boxType = sweeps.GetType().GetElementType()!;
        var minimum = boxType.GetField("Minimum", Private)!;
        var maximum = boxType.GetField("Maximum", Private)!;
        foreach (object box in sweeps)
            foreach (object vector in new[] { minimum.GetValue(box)!, maximum.GetValue(box)! })
                foreach (string component in new[] { "XRaw", "YRaw", "ZRaw" })
                    writer.Write((long)vector.GetType().GetProperty(component)!.GetValue(vector)!);
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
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

sealed record Result(bool Complete, bool Added, bool NeedsReplay, (int A, int B)[] Pairs, ulong[] Members)
{
    public object Metadata() => new { Complete, Added, NeedsReplay, pairCount = Pairs.Length,
        pairPrefixSha256 = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(Pairs.AsSpan()))).ToLowerInvariant(),
        membershipSha256 = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(Members.AsSpan()))).ToLowerInvariant() };
}

sealed record Sample(int RelativeIteration, double Milliseconds, double? NullableThreadCpuMilliseconds,
    long AllocatedBytes, int Gen0, int Gen1, int Gen2, bool Complete, bool Added, bool NeedsReplay, int PairCount,
    string PairPrefixSha256, string MembershipSha256, SortedDictionary<string, long> WorkDelta);

static class ThreadCpuClock
{
    public static bool IsSupported { get; private set; }
    public static void Initialize()
    {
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
        public TimeSpec(long seconds, long nanoseconds) { Seconds = seconds; Nanoseconds = nanoseconds; }
    }
}
