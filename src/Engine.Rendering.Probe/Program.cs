using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Probe;

internal static class Program
{
    private static readonly string[] Options = ["--vertex", "--fragment", "--replacement", "--invalid", "--output"];

    private static int Main(string[] args)
    {
        if (args.Contains("--compute", StringComparer.Ordinal)) return ComputeProbe.Run(args);
        if (args.Length == 1 && args[0] == "--help")
        {
            Console.WriteLine("W3 hardware Vulkan offscreen probe: --vertex <spirv> --fragment <spirv> --replacement <spirv> --invalid <spirv> --output <new-directory>");
            Console.WriteLine("W4 hardware Vulkan StorageBuffer probe: --compute <spirv> --output <new-directory>");
            return 0;
        }
        if (args.Length != 10)
        {
            Console.Error.WriteLine("Expected exactly five option/value pairs. Use --help."); return 2;
        }
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
            if (!Options.Contains(args[i], StringComparer.Ordinal) || !parsed.TryAdd(args[i], args[i + 1]))
            { Console.Error.WriteLine("Unknown or duplicate option: " + args[i]); return 2; }
        string output;
        try
        {
            output = Path.GetFullPath(parsed["--output"]);
            if (File.Exists(output) || (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()))
                throw new IOException("Use a new or empty output directory; existing evidence cannot be overwritten.");
            Directory.CreateDirectory(output);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        { Console.Error.WriteLine(e.Message); return 2; }
        var report = new RenderProbeReport
        {
            Mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
            RuntimeVersion = Environment.Version.ToString(), Os = RuntimeInformation.OSDescription,
            Limitations = ["W3 fixed offscreen triangle; no window, swapchain, GameView, RenderGraph or production resource manager.",
                "Only this report's GPU/OS/runtime executed; other GPUs/platforms unverified.",
                "Structural SPIR-V guard is not a general semantic validator; only reproducibly compiler-owned assets are supported.",
                "Vulkan validation layer and GPU timing are not enabled; this is not a performance acceptance."]
        };
        try
        {
            using var renderer = new OffscreenTriangle(parsed["--vertex"], parsed["--fragment"]);
            report.Device = renderer.DeviceInfo;
            report.VertexSha256 = renderer.VertexSha256;
            report.InitialFragmentSha256 = renderer.ActiveFragmentSha256;
            byte[] initial = renderer.Capture();
            report.Captures.Add(SaveCapture(output, "initial", initial, renderer));
            CheckImage(report, "initial", initial, [38, 140, 242, 255]);
            report.Replacement = renderer.TryReplaceFragment(parsed["--replacement"]);
            Check(report, "replacement-accepted-epoch-2", report.Replacement.Accepted && renderer.RenderEpoch == 2, report.Replacement.Diagnostic);
            byte[] replacement = renderer.Capture();
            report.Captures.Add(SaveCapture(output, "replacement", replacement, renderer));
            CheckImage(report, "replacement", replacement, [242, 89, 38, 255]);
            Check(report, "replacement-image-changed", !initial.AsSpan().SequenceEqual(replacement), "GPU readback must change after the fragment pipeline exchange.");
            Check(report, "replacement-shader-hash-changed", report.InitialFragmentSha256 != renderer.ActiveFragmentSha256, "Fragment bytes must differ.");
            report.InvalidReplacement = renderer.TryReplaceFragment(parsed["--invalid"]);
            Check(report, "invalid-rejected-before-driver", !report.InvalidReplacement.Accepted &&
                report.InvalidReplacement.Diagnostic.StartsWith("rejected-before-driver:", StringComparison.Ordinal), report.InvalidReplacement.Diagnostic);
            Check(report, "invalid-epoch-preserved", renderer.RenderEpoch == 2, "Rejected asset keeps RenderEpoch 2.");
            byte[] afterInvalid = renderer.Capture();
            report.Captures.Add(SaveCapture(output, "after-invalid", afterInvalid, renderer));
            Check(report, "invalid-image-preserved", replacement.AsSpan().SequenceEqual(afterInvalid), "Full RGBA readback remains unchanged after rejection.");
            Check(report, "invalid-shader-preserved", report.Replacement.ActiveFragmentSha256 == renderer.ActiveFragmentSha256,
                "Active fragment hash stays at the accepted replacement.");
            report.Status = report.Checks.All(c => c.Passed) ? "passed" : "failed";
        }
        catch (Exception e)
        {
            report.Status = "failed"; report.Failure = e.GetType().Name + ": " + e.Message;
        }
        string json = JsonSerializer.Serialize(report, ProbeJsonContext.Default.RenderProbeReport);
        File.WriteAllText(Path.Combine(output, "report.json"), json + "\n");
        Console.WriteLine(json);
        return report.Status == "passed" ? 0 : 1;
    }

    private static void Check(RenderProbeReport report, string name, bool passed, string detail) =>
        report.Checks.Add(new(name, passed, detail));

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static CaptureReport SaveCapture(string output, string name, byte[] bytes, OffscreenTriangle renderer)
    {
        string rawName = name + ".rgba", pngName = name + ".png";
        using (var raw = new FileStream(Path.Combine(output, rawName), FileMode.CreateNew, FileAccess.Write)) raw.Write(bytes);
        PngCapture.Write(Path.Combine(output, pngName), bytes, (int)OffscreenTriangle.Width, (int)OffscreenTriangle.Height);
        return new(name, pngName, rawName, (int)OffscreenTriangle.Width, (int)OffscreenTriangle.Height,
            "R8G8B8A8_UNORM", "tightly-packed; Vulkan positive-height viewport; row 0 is image y=0", Hash(bytes),
            Hash(File.ReadAllBytes(Path.Combine(output, pngName))), renderer.RenderEpoch, renderer.ActiveFragmentSha256,
            Pixel(bytes, 128, 128).Select(v => (int)v).ToArray(), Pixel(bytes, 0, 0).Select(v => (int)v).ToArray());
    }

    private static byte[] Pixel(byte[] bytes, int x, int y) => bytes.AsSpan((y * (int)OffscreenTriangle.Width + x) * 4, 4).ToArray();
    private static bool Near(ReadOnlySpan<byte> actual, ReadOnlySpan<byte> expected)
    {
        for (int i = 0; i < 4; i++) if (Math.Abs(actual[i] - expected[i]) > 2) return false;
        return true;
    }

    private static void CheckImage(RenderProbeReport report, string name, byte[] bytes, byte[] triangle)
    {
        byte[] background = [5, 6, 10, 255];
        Check(report, name + "-center-color", Near(Pixel(bytes, 128, 128), triangle), "Center RGBA must match fragment output within 2 UNORM units.");
        Check(report, name + "-background-corners", Near(Pixel(bytes, 0, 0), background) && Near(Pixel(bytes, 255, 0), background) &&
            Near(Pixel(bytes, 0, 255), background) && Near(Pixel(bytes, 255, 255), background), "All four corners must match the fixed clear color within 2 UNORM units.");
        int covered = 0, unexpected = 0;
        for (int i = 0; i < bytes.Length; i += 4)
            if (Near(bytes.AsSpan(i, 4), triangle)) covered++;
            else if (!Near(bytes.AsSpan(i, 4), background)) unexpected++;
        Check(report, name + "-triangle-coverage", covered is >= 13000 and <= 15000, $"Expected 13000..15000 colored pixels for the fixed 0.65 triangle; observed {covered}.");
        Check(report, name + "-only-shader-and-clear-colors", unexpected == 0, $"Unexpected pixels: {unexpected}.");
        int geometryMismatches = 0, geometrySamples = 0;
        // Independent half-plane reference. Exclude a 2-pixel edge band rather than prescribing raster edge rules.
        double edgeBand = 4.0 / OffscreenTriangle.Width;
        double sideLength = Math.Sqrt(1.25);
        for (int y = 0; y < OffscreenTriangle.Height; y++)
            for (int x = 0; x < OffscreenTriangle.Width; x++)
            {
                double nx = 2.0 * (x + 0.5) / OffscreenTriangle.Width - 1;
                double ny = 2.0 * (y + 0.5) / OffscreenTriangle.Height - 1;
                double minimumDistance = Math.Min(ny + 0.65,
                    Math.Min((0.325 - 0.5 * ny - nx) / sideLength, (0.325 - 0.5 * ny + nx) / sideLength));
                if (Math.Abs(minimumDistance) <= edgeBand) continue;
                geometrySamples++;
                if (!Near(bytes.AsSpan((y * (int)OffscreenTriangle.Width + x) * 4, 4), minimumDistance > 0 ? triangle : background)) geometryMismatches++;
            }
        Check(report, name + "-reference-triangle-geometry", geometryMismatches == 0,
            $"Half-plane reference excluding 2-pixel edges: {geometrySamples} checked, {geometryMismatches} mismatches.");
    }
}

internal sealed class RenderProbeReport
{
    public string Event { get; set; } = "engine.rendering.probe";
    public string SuiteVersion { get; set; } = "w3-vulkan-offscreen-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = "";
    public int ProcessId { get; set; }
    public string Architecture { get; set; } = "";
    public string RuntimeIdentifier { get; set; } = "";
    public string RuntimeVersion { get; set; } = "";
    public string Os { get; set; } = "";
    public VulkanDeviceInfo? Device { get; set; }
    public string? VertexSha256 { get; set; }
    public string? InitialFragmentSha256 { get; set; }
    public ShaderReplacement? Replacement { get; set; }
    public ShaderReplacement? InvalidReplacement { get; set; }
    public List<CaptureReport> Captures { get; set; } = [];
    public List<ProbeCheck> Checks { get; set; } = [];
    public string? Failure { get; set; }
    public string[] Limitations { get; set; } = [];
}

internal sealed record CaptureReport(string Name, string Png, string Rgba, int Width, int Height, string Format,
    string RowOrder, string RgbaSha256, string PngSha256, uint RenderEpoch, string FragmentSha256,
    int[] CenterRgba, int[] CornerRgba);
internal sealed record ProbeCheck(string Name, bool Passed, string Detail);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RenderProbeReport))]
internal partial class ProbeJsonContext : JsonSerializerContext;
