using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;
using Engine.Development;

var argsMap = new Dictionary<string, string>(StringComparer.Ordinal);
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length || !args[i].StartsWith("--", StringComparison.Ordinal) || !argsMap.TryAdd(args[i][2..], args[i + 1]))
        throw new ArgumentException("Unique --input FILE --output NEW_DIR [--label TEXT] pairs required.");
}
if (argsMap.Keys.Any(k => k is not ("input" or "output" or "label" or "profile" or "mode" or "fixed-hz"))) throw new ArgumentException("Unknown argument");
string output = Path.GetFullPath(argsMap["output"]);
if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("New output directory required.");
Directory.CreateDirectory(output);
string mode = argsMap.GetValueOrDefault("mode", "measure");
if (mode == "seeds") return CreateSeeds(output, int.Parse(argsMap.GetValueOrDefault("fixed-hz", "50")));
if (mode == "loop-fixtures") return CheckLoop(output);
if (mode != "measure") throw new ArgumentException("Unknown mode.");
byte[] input = File.ReadAllBytes(Path.GetFullPath(argsMap["input"]));
int fixedHz = RiceGrainWorld.Load(input).FixedTicksPerSecond;
int tickCount = fixedHz / 2, midpoint = tickCount / 2;
double budget = 1000d / fixedHz;
string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
bool profileEnabled = bool.Parse(argsMap.GetValueOrDefault("profile", "true"));

var blockFields = typeof(RiceGrainWorld).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
    .Where(f => f.FieldType == typeof(long) && f.Name.StartsWith("adaptiveContactBlock", StringComparison.Ordinal))
    .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
RiceGrainWorld Load(byte[] bytes)
{
    var value = RiceGrainWorld.Load(bytes);
    if (value.CollisionShape != RiceCollisionShape.Sphere || value.SolverMode != RiceSolverMode.SphereAdaptive)
        throw new ArgumentException("Sphere Adaptive input required.");
    value.CollectTimings = profileEnabled;
    if (!value.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidOperationException("Input warm roundtrip changed.");
    return value;
}
var auditFields = typeof(RiceGrainWorld).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
    .Where(f => f.FieldType == typeof(long) && f.Name.StartsWith("auditLoad", StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
var warm = new List<Reading>(); var measured = new List<Reading>();
string? failure = null; byte[][] saves = new byte[tickCount][];
var world = Load(input);
try
{
    using (var stream = new BinaryWriter(new GZipStream(File.Create(Path.Combine(output, "warm-saves.bin.gz")), CompressionLevel.Fastest)))
    {
        for (int tick = 0; tick < tickCount; tick++)
        {
            long coldStart = Stopwatch.GetTimestamp(); world.Step(tick == 0); long coldEnd = Stopwatch.GetTimestamp(); byte[] bytes = world.Save();
            warm.Add(Capture(world, tick, Hash(bytes), (coldEnd-coldStart)*1000.0/Stopwatch.Frequency, 0, 0, 0, 0, 0));
            stream.Write(bytes.Length); stream.Write(bytes);
        }
    }
    world = Load(input); // Dry warm does not advance measured input or discard serialized warm.
    using (var stream = new BinaryWriter(new GZipStream(File.Create(Path.Combine(output, "measured-saves.bin.gz")), CompressionLevel.Fastest)))
    {
        for (int tick = 0; tick < tickCount; tick++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), processAllocated = GC.GetTotalAllocatedBytes(precise: true);
            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            long start = Stopwatch.GetTimestamp(); world.Step(tick == 0); long end = Stopwatch.GetTimestamp();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            processAllocated = GC.GetTotalAllocatedBytes(precise: true) - processAllocated;
            gen0 = GC.CollectionCount(0) - gen0; gen1 = GC.CollectionCount(1) - gen1; gen2 = GC.CollectionCount(2) - gen2;
            byte[] bytes = world.Save(); saves[tick] = bytes;
            measured.Add(Capture(world, tick, Hash(bytes), (end - start) * 1000.0 / Stopwatch.Frequency, allocated, processAllocated, gen0, gen1, gen2));
            stream.Write(bytes.Length); stream.Write(bytes);
        }
    }
    var replay = Load(input);
    for (int tick = 0; tick < tickCount; tick++) { replay.Step(tick == 0); Verify(replay, tick); }
    var loaded = Load(saves[midpoint - 1]);
    for (int tick = midpoint; tick < tickCount; tick++) { loaded.Step(false); Verify(loaded, tick); }
    void Verify(RiceGrainWorld current, int tick)
    {
        Reading expected = measured[tick];
        if (!current.Save().AsSpan().SequenceEqual(saves[tick]) || current.LastStatistics != expected.Statistics
            || current.LastAdaptiveWork != expected.AdaptiveWork || current.LastAdaptiveCoverageWork != expected.CoverageWork
            || current.LastAdaptiveGeometryWork != expected.GeometryWork)
            throw new InvalidOperationException("Own Replay/Load full Save/statistics/public work mismatch at " + tick);
    }
    File.WriteAllBytes(Path.Combine(output, "final.rice.bin"), saves[^1]);
}
catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e.Message); }
var host = new Host(RuntimeInformation.FrameworkDescription, RuntimeFeature.IsDynamicCodeSupported, RuntimeFeature.IsDynamicCodeCompiled,
    Avx2.IsSupported, RuntimeInformation.OSDescription, Environment.ProcessorCount, Stopwatch.Frequency,
    File.Exists("/sys/fs/cgroup/cpu.max") ? File.ReadAllText("/sys/fs/cgroup/cpu.max").Trim() : null);
double[] times = measured.Select(s => s.Milliseconds).Order().ToArray();
var summary = new Summary(times.Length, times.Length == 0 ? 0 : times.Average(),
    times.Length == 0 ? 0 : (times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2,
    times.Length == 0 ? 0 : times[(int)Math.Ceiling(times.Length * .95) - 1], times.Length == 0 ? 0 : times[^1],
    times.Count(t => t > budget), measured.Count == 0 ? 0 : measured.Average(s => s.AllocatedBytes),
    measured.Count == 0 ? 0 : measured.Average(s => s.ProcessAllocatedBytes), measured.Sum(s => s.Gen0), measured.Sum(s => s.Gen1), measured.Sum(s => s.Gen2));
var result = new Report(failure is null ? "passed" : "failed", failure, argsMap.GetValueOrDefault("label", "unspecified"), Hash(input), host,
    "Direct typed Step(bool) clock only. Fixed rate from snapshot; warm half-second then original input reload, measured half-second, toss at relative0. Save/compressed traces/statistics/public work/double oracle outside clocks. OwnReplay and midpoint Load compare full Save/statistics/public work. No forced GC, affinity, PGO or quality changes. 50Hz and64Hz have different trajectories; only repeats within a rate/input are equality comparisons.",
    budget, fixedHz, (double)tickCount / fixedHz, failure is null ? tickCount : 0, failure is null ? tickCount - midpoint : 0, warm.ToArray(), measured.ToArray(), summary);
File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(result, RuntimeJson.Default.Report));
Console.WriteLine(result.Status + " " + summary.MeanMilliseconds);
return failure is null ? 0 : 1;

Reading Capture(RiceGrainWorld world, int tick, string hash, double time, long allocated, long processAllocated, int gen0, int gen1, int gen2)
    => new(tick, hash, time, allocated, processAllocated, gen0, gen1, gen2, world.LastStatistics, world.LastAdaptiveWork,
        world.LastAdaptiveCoverageWork, world.LastAdaptiveGeometryWork, world.LastTimings, Oracle(world),
        blockFields.ToDictionary(f => f.Name, f => (long)f.GetValue(world)!, StringComparer.Ordinal),
        auditFields.ToDictionary(f => f.Name, f => (long)f.GetValue(world)!, StringComparer.Ordinal));
static Quality Oracle(RiceGrainWorld world)
{
    var grains = world.Grains; var bowl = world.Bowl; double unit = 4294967296.0;
    double radius = world.RadiusRaw / unit, bowlRadius = world.BowlRadiusRaw / unit, depth = world.BowlDepthRaw / unit;
    double qx = bowl.Orientation.XRaw / unit, qy = bowl.Orientation.YRaw / unit, qz = bowl.Orientation.ZRaw / unit, qw = bowl.Orientation.WRaw / unit;
    double qlength = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
    if (!double.IsFinite(qlength) || qlength <= 0) throw new InvalidOperationException("Invalid bowl quaternion for independent oracle.");
    qx /= qlength; qy /= qlength; qz /= qlength; qw /= qlength;
    double pair = 0, wall = 0, floor = 0;
    for (int i = 0; i < grains.Length; i++)
    {
        double x = grains[i].Position.XRaw / unit, y = grains[i].Position.YRaw / unit, z = grains[i].Position.ZRaw / unit;
        for (int j = i + 1; j < grains.Length; j++)
        {
            double dx = grains[j].Position.XRaw / unit - x, dy = grains[j].Position.YRaw / unit - y, dz = grains[j].Position.ZRaw / unit - z;
            pair = Math.Max(pair, (2 * radius - Math.Sqrt(dx * dx + dy * dy + dz * dz)) * 10);
        }
        double px = x - bowl.Position.XRaw / unit, py = y - bowl.Position.YRaw / unit, pz = z - bowl.Position.ZRaw / unit;
        double lx = (1 - 2 * qy * qy - 2 * qz * qz) * px + (2 * qx * qy + 2 * qz * qw) * py + (2 * qx * qz - 2 * qy * qw) * pz;
        double ly = (2 * qx * qy - 2 * qz * qw) * px + (1 - 2 * qx * qx - 2 * qz * qz) * py + (2 * qy * qz + 2 * qx * qw) * pz;
        double lz = (2 * qx * qz + 2 * qy * qw) * px + (2 * qy * qz - 2 * qx * qw) * py + (1 - 2 * qx * qx - 2 * qy * qy) * pz;
        if (ly <= depth)
        {
            double distance = Math.Sqrt(lx * lx + (ly - bowlRadius) * (ly - bowlRadius) + lz * lz);
            if (distance <= bowlRadius + 3 * radius) wall = Math.Max(wall, (distance - bowlRadius + radius) * 10);
        }
        floor = Math.Max(floor, (-4 - y + radius) * 10);
    }
    if (pair > .2501 || wall > .2501 || floor > .2501 || world.LastStatistics.EscapedGrains != 0)
        throw new InvalidOperationException("Independent sphere oracle/escape failed.");
    return new Quality((long)grains.Length * (grains.Length - 1) / 2, pair, wall, floor);
}
static int CreateSeeds(string output, int hz)
{
    var world = new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, hz);
    var qualities = new List<Quality>();
    string? failure = null;
    try
    {
        for (int i = 0; i < 4 * hz; i++)
        {
            if (world.Tick == 2L * hz) File.WriteAllBytes(Path.Combine(output, "first.rice.bin"), world.Save());
            world.Step(world.Tick == 2L * hz);
            qualities.Add(Oracle(world));
        }
        File.WriteAllBytes(Path.Combine(output, "second.rice.bin"), world.Save());
        if (!RiceGrainWorld.Load(world.Save()).Save().AsSpan().SequenceEqual(world.Save()))
            throw new InvalidOperationException("Seed roundtrip mismatch.");
    }
    catch (Exception e) { failure = e.ToString(); }
    File.WriteAllText(Path.Combine(output, "seed-report.json"), JsonSerializer.Serialize(
        new SeedReport(failure is null ? "passed" : "failed", failure, hz, world.Tick, qualities.ToArray()), RuntimeJson.Default.SeedReport));
    Console.WriteLine("seeds " + hz + "Hz Tick " + world.Tick + " " + (failure ?? "passed"));
    return failure is null ? 0 : 1;
}

static int CheckLoop(string output)
{
    var checks = new Dictionary<string, bool>();
    foreach (int fps in new[] { 30, 60, 144 })
    {
        var loop = new DevelopmentFixedStepLoop(1003, 50, 8); loop.Reset(0); int count = 0;
        for (int frame = 1; frame <= 10 * fps; frame++)
        {
            int due = loop.Advance((long)frame * 1003 / fps).StepCount;
            for (int i = 0; i < due; i++) { loop.ConsumeStep(); count++; }
        }
        checks["ten-seconds-render-" + fps] = count == 500 && loop.PendingStepCount == 0 && loop.TotalDiscardedElapsedSeconds == 0;
    }
    var capped = new DevelopmentFixedStepLoop(1003, 50, 8); capped.Reset(0);
    checks["catch-up-eight"] = capped.Advance(4012).StepCount == 8 && Math.Abs(capped.TotalDiscardedElapsedSeconds - 3.84) < 1e-12;
    capped.ConsumeSteps(8); capped.Pause(4012); capped.Advance(5015); capped.Resume(5015);
    checks["pause-no-credit"] = capped.PendingStepCount == 0 && capped.Advance(5015).StepCount == 0;
    capped.Reset(5015, true); checks["reset-paused"] = capped.IsPaused && capped.PendingStepCount == 0 && capped.TotalDiscardedElapsedSeconds == 0;
    var result = new LoopReport(checks.Values.All(x => x) ? "passed" : "failed", checks);
    File.WriteAllText(Path.Combine(output, "loop-report.json"), JsonSerializer.Serialize(result, RuntimeJson.Default.LoopReport));
    Console.WriteLine(result.Status + " fixed loop " + checks.Count);
    return result.Status == "passed" ? 0 : 1;
}

internal sealed record SeedReport(string Status, string? Failure, int FixedTicksPerSecond, long Tick, Quality[] Quality);
internal sealed record LoopReport(string Status, Dictionary<string, bool> Checks);
internal sealed record Reading(int RelativeTick, string SaveSha256, double Milliseconds, long AllocatedBytes, long ProcessAllocatedBytes,
    int Gen0, int Gen1, int Gen2, RiceGrainStatistics Statistics, RiceAdaptiveCandidateWork AdaptiveWork, RiceAdaptiveCoverageWork CoverageWork,
    RiceAdaptiveGeometryWork GeometryWork, RiceGrainTimings Timings, Quality Quality, Dictionary<string, long> BlockWork, Dictionary<string, long> AuditWork);
internal sealed record Quality(long PairChecks, double PairMillimetres, double BowlMillimetres, double FloorMillimetres);
internal sealed record Host(string Runtime, bool DynamicCodeSupported, bool DynamicCodeCompiled, bool Avx2, string OS, int LogicalProcessors, long StopwatchFrequency, string? CpuMax);
internal sealed record Summary(int Count, double MeanMilliseconds, double MedianMilliseconds, double P95Milliseconds, double MaximumMilliseconds,
    int OverBudgetCount, double MeanAllocatedBytes, double ProcessAllocatedBytes, int Gen0, int Gen1, int Gen2);
internal sealed record Report(string Status, string? Failure, string Label, string InputSha256, Host Host, string Scope, double BudgetMilliseconds, int FixedTicksPerSecond, double NominalMeasuredSeconds,
    int ReplayTicks, int LoadSuffixTicks, Reading[] Warm, Reading[] Measured, Summary Summary);
[JsonSerializable(typeof(Report))]
[JsonSerializable(typeof(SeedReport))]
[JsonSerializable(typeof(LoopReport))]
internal partial class RuntimeJson : JsonSerializerContext { }
