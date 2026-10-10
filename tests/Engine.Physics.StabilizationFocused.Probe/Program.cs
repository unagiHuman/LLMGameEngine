using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Engine.Physics;
using Engine.Simulation;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class Program
{
    internal const string Contract = "physics-stabilization-v19-public-focused-codec-slide-sleep-rolling-dj32-pending64-resume128-v1";
    internal static readonly uint[] Seeds = [1, 0x13579BDF, 0x2468ACE1, 0xC0FFEE01];
    internal static readonly List<CheckResult> Checks = [];
    internal static readonly List<Failure> Failures = [];
    internal static readonly List<Rejection> Rejections = [];
    internal static readonly List<string> Gaps = [];
    internal static string Output = "";
    internal static string? OldParent;
    internal static string Runtime => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    internal static string Execution => RigidDynamicsWorld.StabilizationV19ContractId + "|"
        + RigidDynamicsWorld.StabilizationV19SolverContractId + "|" + RigidDynamicsWorld.StabilizationV19ProofContractId;

    private static int Main(string[] args)
    {
        string? selected = null, resume = null;
        try
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i += 2)
            {
                string key = args[i];
                if (i + 1 >= args.Length || !seen.Add(key)) throw new ArgumentException("Missing or duplicate option.");
                string value = args[i + 1];
                switch (key)
                {
                    case "--output": Output = Absolute(value); break;
                    case "--case": selected = value; break;
                    case "--resume": resume = Absolute(value); break;
                    case "--old-g5-parent": OldParent = Absolute(value); break;
                    default: throw new ArgumentException("Unknown option: " + key);
                }
            }
            if (Output.Length == 0 || selected is not null && resume is not null
                || resume is not null && OldParent is not null) throw new ArgumentException("Invalid option combination.");
            if (selected is not null && selected is not ("codec" or "sliding" or "sleep" or "rolling" or "matrix" or "resume"))
                throw new ArgumentException("Unknown case.");
            // Refuse any existing path before creating or writing a single output file.
            if (File.Exists(Output) || Directory.Exists(Output)) throw new IOException("Output path already exists.");
            if (resume is not null && !File.Exists(resume)) throw new FileNotFoundException("Resume input.", resume);
            Directory.CreateDirectory(Output);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }

        string mode = resume is null ? "producer" : "consumer";
        if (resume is not null) Run("resume-consumer", () => Continuation.Consume(resume));
        else
        {
            var cases = new (string Name, Action Body)[] {
                ("codec", CodecChecks.Run), ("sliding", PhysicsCases.Sliding), ("sleep", PhysicsCases.Sleep),
                ("rolling", PhysicsCases.Rolling), ("matrix", PhysicsCases.Matrix), ("resume", Continuation.Produce)
            };
            foreach (var item in cases) if (selected is null || selected == item.Name) Run(item.Name, item.Body);
        }
        var report = new Report(1, Failures.Count == 0 ? "passed" : "failed", mode, selected,
            Environment.ProcessId, Runtime, RuntimeInformation.ProcessArchitecture.ToString(), Contract, Execution,
            resume is null ? null : Hash(File.ReadAllBytes(resume)), Checks.ToArray(), Failures.ToArray(), Rejections.ToArray(),
            Gaps.ToArray(), selected is null && resume is null && Failures.Count == 0 && Gaps.Count == 0,
            false, false, false, false,
            "Focused public API diagnostics only. No full G5, performance, full legacy, other Target, or clean-clone certification.");
        WriteJson(Path.Combine(Output, "report.json"), report, ProbeJson.Default.Report);
        Console.WriteLine($"{report.Status}: {Checks.Count} checks; PID {Environment.ProcessId}; {Runtime}; formalAcceptance=false");
        return Failures.Count == 0 ? 0 : 1;
    }
    internal static string Absolute(string value)
    {
        if (!Path.IsPathFullyQualified(value)) throw new ArgumentException("Absolute path required.");
        return Path.GetFullPath(value);
    }
    internal static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
    internal static string I<T>(T value) where T : IFormattable => value.ToString(null, CultureInfo.InvariantCulture);
    internal static string V(PhysicsVector3 value) => $"{I(value.XRaw)},{I(value.YRaw)},{I(value.ZRaw)}";
    internal static void Check(string name, bool passed)
    {
        if (Checks.Any(c => c.Name == name)) throw new InvalidDataException("Duplicate check name: " + name);
        Checks.Add(new(name, passed)); if (!passed) throw new InvalidDataException(name);
    }
    internal static void Equal(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    internal static void Run(string name, Action action)
    {
        try { action(); } catch (Exception error) { Failures.Add(new(name, Code(error), error.ToString())); }
    }
    internal static string Code(Exception error) => error switch { RigidBodyException e => e.Code, EcsException e => e.Code, _ => error.GetType().Name };
    internal static void Refuse(string name, string expected, Action action, Func<byte[]>? save = null)
    {
        byte[]? before = save?.Invoke(); string? code = null;
        try { action(); } catch (RigidBodyException e) { code = e.Code; } catch (EcsException e) { code = e.Code; }
        Rejections.Add(new(name, code ?? "no-refusal", expected));
        Check(name + "-named-refusal", code == expected);
        if (save is not null) Equal(name + "-complete-owner-held", before!, save());
    }
    internal static T HeldStep<T>(string directory, Func<byte[]> save, Func<T> step)
    {
        byte[] before = save();
        try { return step(); }
        catch
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "failed-before.bin"), before);
            byte[] after = save(); File.WriteAllBytes(Path.Combine(directory, "failed-after.bin"), after);
            Checks.Add(new(Path.GetRelativePath(Output, directory).Replace('\\', '/') + "-failed-step-complete-owner-held", before.AsSpan().SequenceEqual(after)));
            throw;
        }
    }
    internal static void WriteJson<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, type));
}

internal sealed record CheckResult(string Name, bool Passed);
internal sealed record Failure(string Case, string Code, string Detail);
internal sealed record Rejection(string Name, string Code, string ExpectedCode);
internal sealed record Report(int SchemaVersion, string Status, string Mode, string? SelectedCase, int ProcessId,
    string Runtime, string Architecture, string Contract, string ExecutionContract, string? ResumeInputSha256,
    CheckResult[] Checks, Failure[] Failures, Rejection[] Rejections, string[] CoverageGaps, bool FocusedCoverageComplete,
    bool FormalAcceptance, bool G5Certificate, bool NumericPerformancePassed, bool FullLegacyRegressionPassed, string Scope);
internal sealed record Receipt(int SchemaVersion, string Mode, string Lane, string Phase, int ProcessId,
    string Runtime, string Architecture, int? ProducerPid, long StartTick, long EndTick, int Ticks,
    string InputSha256, string FinalSha256, string Contract, string ExecutionContract);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Report))]
[JsonSerializable(typeof(Receipt))]
internal partial class ProbeJson : JsonSerializerContext { }
