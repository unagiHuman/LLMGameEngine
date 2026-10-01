using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Probe;

internal static class ComputeProbe
{
    private const float Sentinel = -12345.5f;
    private const double AbsoluteTolerance = 0.000001;

    internal static int Run(string[] args)
    {
        if (args.Length != 4)
        { Console.Error.WriteLine("Compute mode requires --compute <spirv> --output <new-directory>."); return 2; }
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
            if ((args[i] != "--compute" && args[i] != "--output") || !options.TryAdd(args[i], args[i + 1]))
            { Console.Error.WriteLine("Unknown or duplicate compute option: " + args[i]); return 2; }
        string output;
        try
        {
            output = Path.GetFullPath(options["--output"]);
            if (File.Exists(output) || (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()))
                throw new IOException("Use a new or empty output directory; existing evidence cannot be overwritten.");
            Directory.CreateDirectory(output);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { Console.Error.WriteLine(e.Message); return 2; }
        var report = new ComputeProbeReport
        {
            Mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier, RuntimeVersion = Environment.Version.ToString(),
            Os = RuntimeInformation.OSDescription, AbsoluteTolerance = AbsoluteTolerance,
            ElementCount = (int)StorageCompute.ElementCount, AllocatedElements = (int)StorageCompute.AllocatedElements,
            LocalSizeX = (int)StorageCompute.LocalSize, GroupCountX = (int)StorageCompute.GroupCount,
            GuardElements = (int)(StorageCompute.AllocatedElements - StorageCompute.ElementCount), SentinelRawBits = Bits(Sentinel),
            InputDefinition = "x[i]=(i-500)/8 for i=0..999; elements 1000..1023 are -12345.5 guard sentinels",
            ReferenceDefinition = "expected[i]=(float)(2.0*(double)input[i]+1.0); independent CPU double arithmetic",
            Limitations = ["One fixed affine Compute canary; no NN weights, model execution, training, RenderGraph or performance acceptance.",
                "Float input/output stays in Presentation; not a deterministic Simulation arithmetic path.",
                "Windows system-loader adapter only; other CPUs, GPUs and platforms are unverified.",
                "Structural SPIR-V guard is not a semantic validator; only reproducibly compiler-owned assets are supported.",
                "Vulkan validation layer and GPU timing are not enabled; guards cover dispatched padded indices, not arbitrary memory errors."]
        };
        try
        {
            if (!BitConverter.IsLittleEndian) throw new NotSupportedException("The W4 float readback contract requires a little-endian host.");
            float[] input = Enumerable.Repeat(Sentinel, (int)StorageCompute.AllocatedElements).ToArray();
            float[] initialOutput = Enumerable.Repeat(Sentinel, (int)StorageCompute.AllocatedElements).ToArray();
            for (int i = 0; i < StorageCompute.ElementCount; i++) input[i] = (i - 500) / 8f;
            SaveRaw(report, output, "input", input);
            SaveRaw(report, output, "initial-output", initialOutput);
            using var compute = new StorageCompute(options["--compute"]);
            report.Device = compute.DeviceInfo; report.Capabilities = compute.Capabilities; report.ShaderSha256 = compute.ShaderSha256;
            ComputeReadback actual = compute.Dispatch(input, initialOutput);
            SaveRaw(report, output, "output", actual.Output);
            SaveRaw(report, output, "input-after-dispatch", actual.InputAfterDispatch);
            int finite = 0, failed = 0, written = 0;
            double maximumError = 0;
            for (int i = 0; i < StorageCompute.ElementCount; i++)
            {
                float expected = (float)(2.0 * (double)input[i] + 1.0);
                float value = actual.Output[i];
                bool isFinite = float.IsFinite(value);
                double? error = isFinite ? Math.Abs((double)value - expected) : null;
                bool passed = isFinite && error <= AbsoluteTolerance;
                if (isFinite) { finite++; maximumError = Math.Max(maximumError, error!.Value); }
                if (!passed) failed++;
                if (Bits(value) != Bits(Sentinel)) written++;
                report.Observations.Add(new(i, input[i], expected, isFinite ? (double)value : null, Bits(expected), Bits(value), error, passed));
            }
            report.MaximumAbsoluteError = maximumError;
            report.FailedElements = failed;
            Check(report, "non-workgroup-multiple", StorageCompute.ElementCount % StorageCompute.LocalSize != 0,
                "1000 logical elements are not a multiple of the 64-thread local size.");
            Check(report, "padded-dispatch-and-guard-count", StorageCompute.AllocatedElements == 1024 &&
                StorageCompute.AllocatedElements - StorageCompute.ElementCount == 24, "16 groups dispatch 1024 invocations, including 24 guarded indices.");
            Check(report, "all-logical-outputs-finite", finite == StorageCompute.ElementCount, $"Finite outputs: {finite}/1000.");
            Check(report, "all-logical-outputs-match-cpu-reference", failed == 0, $"Failed outputs: {failed}/1000; maximum absolute error {maximumError:R}; tolerance 1e-6.");
            Check(report, "all-logical-output-slots-written", written == StorageCompute.ElementCount, $"Output slots differing from initialization: {written}/1000.");
            int guardChanges = 0, inputChanges = 0;
            for (int i = (int)StorageCompute.ElementCount; i < StorageCompute.AllocatedElements; i++)
                if (Bits(actual.Output[i]) != Bits(Sentinel)) guardChanges++;
            for (int i = 0; i < StorageCompute.AllocatedElements; i++)
                if (Bits(input[i]) != Bits(actual.InputAfterDispatch[i])) inputChanges++;
            Check(report, "output-guard-bits-preserved", guardChanges == 0, $"Changed output guard elements: {guardChanges}/24.");
            Check(report, "input-all-bits-preserved", inputChanges == 0, $"Changed read-only input elements: {inputChanges}/1024.");
            Check(report, "reference-covers-negative-zero-positive", report.Observations.Any(o => o.Expected < 0) &&
                report.Observations.Any(o => o.Expected == 0) && report.Observations.Any(o => o.Expected > 0),
                "Fixed inputs exercise negative, zero and positive output reference values.");
            report.Status = report.Checks.All(c => c.Passed) ? "passed" : "failed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.GetType().Name + ": " + e.Message; }
        string json = JsonSerializer.Serialize(report, ComputeJsonContext.Default.ComputeProbeReport);
        File.WriteAllText(Path.Combine(output, "report.json"), json + "\n");
        Console.WriteLine(json);
        return report.Status == "passed" ? 0 : 1;
    }

    private static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);
    private static void Check(ComputeProbeReport report, string name, bool passed, string detail) => report.Checks.Add(new(name, passed, detail));
    private static void SaveRaw(ComputeProbeReport report, string output, string name, float[] values)
    {
        byte[] bytes = new byte[checked(values.Length * sizeof(float))];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * sizeof(float), sizeof(float)), Bits(values[i]));
        string file = name + ".f32le";
        using (var stream = new FileStream(Path.Combine(output, file), FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes);
        report.Buffers.Add(new(name, file, values.Length, bytes.Length, "float32-little-endian", Convert.ToHexStringLower(SHA256.HashData(bytes))));
    }
}

internal sealed class ComputeProbeReport
{
    public string Event { get; set; } = "engine.compute.probe";
    public string SuiteVersion { get; set; } = "w4-vulkan-storage-compute-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = "";
    public int ProcessId { get; set; }
    public string Architecture { get; set; } = "";
    public string RuntimeIdentifier { get; set; } = "";
    public string RuntimeVersion { get; set; } = "";
    public string Os { get; set; } = "";
    public VulkanDeviceInfo? Device { get; set; }
    public ComputeCapabilities? Capabilities { get; set; }
    public string? ShaderSha256 { get; set; }
    public int ElementCount { get; set; }
    public int AllocatedElements { get; set; }
    public int LocalSizeX { get; set; }
    public int GroupCountX { get; set; }
    public int GuardElements { get; set; }
    public uint SentinelRawBits { get; set; }
    public string InputDefinition { get; set; } = "";
    public string ReferenceDefinition { get; set; } = "";
    public double AbsoluteTolerance { get; set; }
    public double MaximumAbsoluteError { get; set; }
    public int FailedElements { get; set; }
    public List<ComputeObservation> Observations { get; set; } = [];
    public List<ComputeBufferReport> Buffers { get; set; } = [];
    public List<ProbeCheck> Checks { get; set; } = [];
    public string? Failure { get; set; }
    public string[] Limitations { get; set; } = [];
}
internal sealed record ComputeObservation(int Index, float Input, float Expected, double? Actual, uint ExpectedRawBits,
    uint ActualRawBits, double? AbsoluteError, bool Passed);
internal sealed record ComputeBufferReport(string Name, string File, int Elements, int Bytes, string Format, string Sha256);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ComputeProbeReport))]
internal partial class ComputeJsonContext : JsonSerializerContext;
