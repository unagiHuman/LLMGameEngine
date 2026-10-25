using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

var argsMap = new Dictionary<string, string>(StringComparer.Ordinal);
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length || !args[i].StartsWith("--", StringComparison.Ordinal) || !argsMap.TryAdd(args[i][2..], args[i + 1]))
        throw new ArgumentException("Unique --input FILE --output NEW_DIR [--label TEXT] pairs required.");
}
if (argsMap.Keys.Any(k => k is not ("input" or "output" or "label" or "contact-block"))) throw new ArgumentException("Unknown argument");
string inputFile = Path.GetFullPath(argsMap["input"]), output = Path.GetFullPath(argsMap["output"]);
if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("New output directory required.");
Directory.CreateDirectory(output);
byte[] input = File.ReadAllBytes(inputFile);
string Hash(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
bool blockEnabled = bool.Parse(argsMap.GetValueOrDefault("contact-block", "false"));
var blockFields = typeof(RiceGrainWorld).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
    .Where(f => f.FieldType == typeof(long) && f.Name.StartsWith("adaptiveContactBlock", StringComparison.Ordinal))
    .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
RiceGrainWorld Load(byte[] bytes)
{
    var value = RiceGrainWorld.Load(bytes);
    if (value.CollisionShape != RiceCollisionShape.Sphere || value.SolverMode != RiceSolverMode.SphereAdaptive)
        throw new ArgumentException("Original sphere Adaptive W09 input required.");
    if (blockEnabled)
        typeof(RiceGrainWorld).GetField("adaptiveContactBlockEnabled", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(value, true);
    value.CollectTimings = true;
    if (!value.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidOperationException("Input warm roundtrip changed.");
    return value;
}
var auditFields = typeof(RiceGrainWorld).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
    .Where(f => f.FieldType == typeof(long) && f.Name.StartsWith("auditLoad", StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
var warm = new List<Reading>(); var measured = new List<Reading>();
var cpuSteps = new List<CpuStep>();
_ = LinuxCpu.Read();
string? failure = null; byte[][] saves = new byte[32][];
var world = Load(input);
try
{
    using (var stream = new BinaryWriter(new GZipStream(File.Create(Path.Combine(output, "warm-saves.bin.gz")), CompressionLevel.Fastest)))
    {
        for (int tick = 0; tick < 32; tick++)
        {
            RiceHotspotMarkers.Log.Begin("warm", tick); world.Step(tick == 0); RiceHotspotMarkers.Log.End("warm", tick); byte[] bytes = world.Save();
            warm.Add(Capture(world, tick, Hash(bytes), 0, 0, 0, 0, 0, 0));
            stream.Write(bytes.Length); stream.Write(bytes);
        }
    }
    world = Load(input); // Dry warm does not advance measured input or discard serialized warm.
    using (var stream = new BinaryWriter(new GZipStream(File.Create(Path.Combine(output, "measured-saves.bin.gz")), CompressionLevel.Fastest)))
    {
        for (int tick = 0; tick < 32; tick++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(), processAllocated = GC.GetTotalAllocatedBytes(precise: true);
            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            var cpuBefore = LinuxCpu.Read(); RiceHotspotMarkers.Log.Begin("measured", tick);
            long start = Stopwatch.GetTimestamp(); world.Step(tick == 0); long end = Stopwatch.GetTimestamp();
            RiceHotspotMarkers.Log.End("measured", tick); var cpuAfter = LinuxCpu.Read();
            cpuSteps.Add(new CpuStep(tick, (end-start)*1000.0/Stopwatch.Frequency, (cpuAfter.Thread-cpuBefore.Thread)/1e6, (cpuAfter.Process-cpuBefore.Process)/1e6, cpuAfter.Voluntary-cpuBefore.Voluntary, cpuAfter.Involuntary-cpuBefore.Involuntary));
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            processAllocated = GC.GetTotalAllocatedBytes(precise: true) - processAllocated;
            gen0 = GC.CollectionCount(0) - gen0; gen1 = GC.CollectionCount(1) - gen1; gen2 = GC.CollectionCount(2) - gen2;
            byte[] bytes = world.Save(); saves[tick] = bytes;
            measured.Add(Capture(world, tick, Hash(bytes), (end - start) * 1000.0 / Stopwatch.Frequency, allocated, processAllocated, gen0, gen1, gen2));
            stream.Write(bytes.Length); stream.Write(bytes);
        }
    }
    var replay = Load(input);
    for (int tick = 0; tick < 32; tick++) { RiceHotspotMarkers.Log.Begin("replay", tick); replay.Step(tick == 0); RiceHotspotMarkers.Log.End("replay", tick); Verify(replay, tick); }
    var loaded = Load(saves[15]);
    for (int tick = 16; tick < 32; tick++) { RiceHotspotMarkers.Log.Begin("load", tick); loaded.Step(false); RiceHotspotMarkers.Log.End("load", tick); Verify(loaded, tick); }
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
    times.Count(t => t > 15.625), measured.Count == 0 ? 0 : measured.Average(s => s.AllocatedBytes),
    measured.Count == 0 ? 0 : measured.Average(s => s.ProcessAllocatedBytes), measured.Sum(s => s.Gen0), measured.Sum(s => s.Gen1), measured.Sum(s => s.Gen2));
var result = new Report(failure is null ? "passed" : "failed", failure, argsMap.GetValueOrDefault("label", "unspecified"), Hash(input), host,
    "Direct typed Step(bool) clock only. Independent processes; warm32 then original W09 bytes reload, measured32, profile=true, toss at relative0. Save/compressed traces/statistics/all-public-work/double oracle outside clocks. Compression and validation may affect following cache/GC; no forced GC. Runtime comparisons use predefined process ABBA, not same-process ALC. Byte traces are compared directly externally. OwnReplay32/Load16 checks full Save29/public42-17-7; clock frequencies and timings are not equality invariants. Private audit counters and nested timers change execution cost, are diagnostic attribution only, and do not establish optimization speed. Private block counters are captured outside clocks and are excluded from own Load equality; public work retains its existing logical row meanings.",
    15.625, failure is null ? 32 : 0, failure is null ? 16 : 0, warm.ToArray(), measured.ToArray(), summary);
File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(result, RuntimeJson.Default.Report));
File.WriteAllText(Path.Combine(output, "cpu-steps.json"), JsonSerializer.Serialize(cpuSteps.ToArray(), RuntimeJson.Default.CpuStepArray));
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
internal sealed record Reading(int RelativeTick, string SaveSha256, double Milliseconds, long AllocatedBytes, long ProcessAllocatedBytes,
    int Gen0, int Gen1, int Gen2, RiceGrainStatistics Statistics, RiceAdaptiveCandidateWork AdaptiveWork, RiceAdaptiveCoverageWork CoverageWork,
    RiceAdaptiveGeometryWork GeometryWork, RiceGrainTimings Timings, Quality Quality, Dictionary<string, long> BlockWork, Dictionary<string, long> AuditWork);
internal sealed record Quality(long PairChecks, double PairMillimetres, double BowlMillimetres, double FloorMillimetres);
internal sealed record Host(string Runtime, bool DynamicCodeSupported, bool DynamicCodeCompiled, bool Avx2, string OS, int LogicalProcessors, long StopwatchFrequency, string? CpuMax);
internal sealed record Summary(int Count, double MeanMilliseconds, double MedianMilliseconds, double P95Milliseconds, double MaximumMilliseconds,
    int OverBudgetCount, double MeanAllocatedBytes, double ProcessAllocatedBytes, int Gen0, int Gen1, int Gen2);
internal sealed record Report(string Status, string? Failure, string Label, string InputSha256, Host Host, string Scope, double BudgetMilliseconds,
    int ReplayTicks, int LoadSuffixTicks, Reading[] Warm, Reading[] Measured, Summary Summary);
[JsonSerializable(typeof(Report))]
[JsonSerializable(typeof(CpuStep[]))]
internal partial class RuntimeJson : JsonSerializerContext { }

internal sealed record CpuStep(int RelativeTick, double WallMilliseconds, double ThreadCpuMilliseconds,
    double ProcessCpuMilliseconds, long VoluntarySwitches, long InvoluntarySwitches);
[EventSource(Name = "EnginePhysicsRiceHotspots")]
internal sealed class RiceHotspotMarkers : EventSource
{
    public static readonly RiceHotspotMarkers Log = new();
    [Event(1)] public void Begin(string phase, int tick) { if(IsEnabled()) WriteEvent(1,phase,tick); }
    [Event(2)] public void End(string phase, int tick) { if(IsEnabled()) WriteEvent(2,phase,tick); }
}
internal static class LinuxCpu
{
    [StructLayout(LayoutKind.Sequential)] private struct Timespec { public long Seconds, Nanoseconds; }
    [StructLayout(LayoutKind.Sequential)] private struct RUsage
    { public long USeconds, UUsec, SSeconds, SUsec, MaxRss, IXRss, IDRss, ISRss, MinorFaults, MajorFaults,
        Swaps, InBlocks, OutBlocks, MessagesSent, MessagesReceived, Signals, Voluntary, Involuntary; }
    [DllImport("libc", EntryPoint="clock_gettime", SetLastError=true)] private static extern int Clock(int id, out Timespec value);
    [DllImport("libc", EntryPoint="getrusage", SetLastError=true)] private static extern int Usage(int who, out RUsage value);
    public static (long Thread,long Process,long Voluntary,long Involuntary) Read()
    {
        if(Clock(3,out var thread)!=0 || Clock(2,out var process)!=0 || Usage(1,out var use)!=0)
            throw new InvalidOperationException("Linux CPU observation failed");
        return (thread.Seconds*1000000000+thread.Nanoseconds,process.Seconds*1000000000+process.Nanoseconds,use.Voluntary,use.Involuntary);
    }
}
