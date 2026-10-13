using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Physics;
using Engine.Physics.Grains;

internal sealed record CodecHeader(string Magic, int Grains, long Tick, long TossStart,
    int Solver, int Shape, int SavedWarmContacts, long SavedWarmStepRaw, int BodyDataOffset);
internal sealed record FrameDiagnosticTick(int RelativeTick, long Tick, bool Toss,
    Dictionary<string, long> PrivateCounters, RiceGrainStatistics Statistics,
    RiceAdaptiveCandidateWork AdaptiveWork, RiceAdaptiveCoverageWork CoverageWork,
    RiceAdaptiveGeometryWork GeometryWork, string FullSaveSha256, int SaveBytes, CodecHeader Header);
internal sealed record FrameDiagnosticReport(string Scope, string Input, string InputSha256, int InputBytes,
    bool InputRoundtripExact, bool SetupPreservedAuthority, bool FixedFrameEnabled, bool CollectTimings,
    string PhysicsAssemblySha256, string CoreAssemblySha256, CodecHeader InputHeader,
    int RequestedTicks, int CompletedTicks, string? Failure, bool ReceiptClearedAtExit,
    Dictionary<string, long> SumPrivateCounters, FrameDiagnosticTick[] Ticks);

internal static class Program
{
    private const int TickCount = 32;
    private const BindingFlags PrivateFlags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] CounterNames =
    [
        "adaptiveLocalCoverageReceiptCalls", "adaptiveLocalCoverageLocalCalls", "adaptiveLocalCoverageRangeFallbackCalls",
        "adaptiveLocalCoverageVelocityBodies", "adaptiveLocalCoverageBoxBodies", "adaptiveLocalCoverageSkippedBodies"
    ];

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static CodecHeader Header(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        string magic = reader.ReadString();
        if (magic != "RICEW09") throw new InvalidDataException("Expected an unchanged W09 snapshot.");
        var result = new CodecHeader(magic, reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt64(),
            reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt64(), checked((int)stream.Position));
        if (result.Solver != (int)RiceSolverMode.SphereAdaptive || result.Shape != (int)RiceCollisionShape.Sphere
            || result.Grains is < 1 or > 1000 || result.BodyDataOffset != 48)
            throw new InvalidDataException("Unexpected W09 codec header.");
        return result;
    }

    private static int Main(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || args[i] is not ("--input" or "--output") || args[i + 1].StartsWith("--", StringComparison.Ordinal)
                || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Required: --input FILE --output NEW_DIRECTORY.");
        }
        if (options.Count != 2) throw new ArgumentException("Required: --input FILE --output NEW_DIRECTORY.");
        string input = Path.GetFullPath(options["--input"]), output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Output must be a new directory.");
        byte[] bytes = File.ReadAllBytes(input); CodecHeader inputHeader = Header(bytes);
        var world = RiceGrainWorld.Load(bytes);
        bool roundtrip = world.Save().AsSpan().SequenceEqual(bytes);
        if (!roundtrip || world.Tick != inputHeader.Tick || world.Count != inputHeader.Grains)
            throw new InvalidDataException("Input W09 Load/Save roundtrip changed authority.");
        Type type = typeof(RiceGrainWorld);
        FieldInfo Field(string name)
        {
            return type.GetField(name, PrivateFlags) ?? throw new MissingFieldException(type.FullName, name);
        }
        var enabled = Field("adaptiveFixedCoverageFrameEnabled");
        var valid = Field("adaptiveLocalCoverageValid");
        if (enabled.FieldType != typeof(bool) || valid.FieldType != typeof(bool))
            throw new InvalidDataException("Unexpected private controller field type.");
        var fields = CounterNames.Select(Field).ToArray();
        if (fields.Any(field => field.FieldType != typeof(long)))
            throw new InvalidDataException("Unexpected private physical-work counter type.");
        var prepare = type.GetMethod("PrepareAdaptiveFixedCoverageFrame", PrivateFlags, null, Type.EmptyTypes, null)
            ?? throw new MissingMethodException(type.FullName, "PrepareAdaptiveFixedCoverageFrame");
        var beforeStats = world.LastStatistics; var beforeAdaptive = world.LastAdaptiveWork;
        var beforeCoverage = world.LastAdaptiveCoverageWork; var beforeGeometry = world.LastAdaptiveGeometryWork;
        enabled.SetValue(world, true); prepare.Invoke(world, null);
        world.CollectTimings = false;
        bool setupPreserved = world.Save().AsSpan().SequenceEqual(bytes) && world.LastStatistics == beforeStats
            && world.LastAdaptiveWork == beforeAdaptive && world.LastAdaptiveCoverageWork == beforeCoverage
            && world.LastAdaptiveGeometryWork == beforeGeometry;
        if (!setupPreserved) throw new InvalidDataException("Private setup changed snapshot or public work.");
        var samples = new List<FrameDiagnosticTick>(TickCount);
        var sums = CounterNames.ToDictionary(name => name, _ => 0L, StringComparer.Ordinal);
        string? failure = null;
        for (int tick = 0; tick < TickCount; tick++)
        {
            try { world.Step(tick == 0); }
            catch (RigidBodyException error) { failure = $"relativeTick={tick}, {error.Code}"; break; }
            catch (OverflowException) { failure = $"relativeTick={tick}, OverflowException"; break; }
            var counters = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int i = 0; i < fields.Length; i++)
            {
                long value = (long)fields[i].GetValue(world)!;
                counters.Add(CounterNames[i], value); sums[CounterNames[i]] = checked(sums[CounterNames[i]] + value);
            }
            byte[] saved = world.Save(); CodecHeader header = Header(saved);
            if (header.Tick != inputHeader.Tick + tick + 1 || header.Grains != inputHeader.Grains)
                throw new InvalidDataException("Accepted output changed codec identity or Tick progression.");
            samples.Add(new(tick, world.Tick, tick == 0, counters, world.LastStatistics,
                world.LastAdaptiveWork, world.LastAdaptiveCoverageWork, world.LastAdaptiveGeometryWork,
                Hash(saved), saved.Length, header));
        }
        string physicsPath = typeof(RiceGrainWorld).Assembly.Location;
        string corePath = Path.Combine(Path.GetDirectoryName(physicsPath)!, "Engine.Core.dll");
        bool receiptCleared = !(bool)valid.GetValue(world)!;
        var report = new FrameDiagnosticReport(
            "Private physical-work observation only; fresh W09 Load, fixed-frame flag enabled, first Tick toss, 32 requested Ticks. No warmup, clocks, timing, cross-runtime speed or general quality claim. Public work and complete Save hashes are recorded separately.",
            input, Hash(bytes), bytes.Length, roundtrip, setupPreserved, (bool)enabled.GetValue(world)!, world.CollectTimings,
            Hash(File.ReadAllBytes(physicsPath)), Hash(File.ReadAllBytes(corePath)), inputHeader,
            TickCount, samples.Count, failure, receiptCleared, sums, samples.ToArray());
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "frame-diagnostics.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        if (failure is null) File.WriteAllBytes(Path.Combine(output, "final.rice.bin"), world.Save());
        Console.WriteLine(JsonSerializer.Serialize(new { report.CompletedTicks, report.Failure, report.ReceiptClearedAtExit, report.SumPrivateCounters }));
        return failure is null && samples.Count == TickCount && receiptCleared ? 0 : 1;
    }
}
