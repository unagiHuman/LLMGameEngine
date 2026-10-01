using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record FileEvidence(string Path, string Sha256);
internal sealed class FrameBundle
{
    public string ContractId { get; set; } = "w8-gameview-frame-v1";
    public string FrameNumber { get; set; } = "";
    public string Tick { get; set; } = "";
    public string SceneRevision { get; set; } = "";
    public string SceneId { get; set; } = "";
    public string SavedSourceSha256 { get; set; } = "";
    public string? SourceCommit { get; set; }
    public string SourceCommitReason { get; set; } = "Not supplied by the source verification harness.";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string? SelectedEntityId { get; set; }
    public string CanonicalState { get; set; } = "";
    public string StateSha256 { get; set; } = "";
    public string RgbaSha256 { get; set; } = "";
    public string? PngSha256 { get; set; }
    public int Width { get; set; } = 256;
    public int Height { get; set; } = 256;
    public string Format { get; set; } = "R8G8B8A8_UNORM; row 0 is Vulkan positive-height viewport image y=0";
    public string VertexShaderSha256 { get; set; } = "";
    public string FragmentShaderSha256 { get; set; } = "";
    public VulkanDeviceInfo? Device { get; set; }
    public FileEvidence[] AppArtifacts { get; set; } = [];
    public string AppBuildHash { get; set; } = "";
    public FileEvidence? RuntimeHost { get; set; }
    public string? RuntimeHostReason { get; set; }
    public string SimEpoch { get; set; } = "1";
    public string SimEpochReason { get; set; } = "No code/module replacement occurs in this fixed-code session.";
    public string RenderEpoch { get; set; } = "1";
    public string RenderEpochReason { get; set; } = "Both shader assets remain fixed during this session.";
    public double InterpolationAlpha { get; set; }
    public string InterpolationReason { get; set; } = "No interpolation; pixels use the current complete fixed Tick snapshot.";
    public string Camera { get; set; } = "Fixed one-axis proxy camera: centerX=worldPosition/8, radius=worldRadius/8; vertical center=0; viewport256x256.";
    public double? GpuMilliseconds { get; set; }
    public string GpuMillisecondsReason { get; set; } = "GPU timestamp queries have not been implemented.";
    public string Scope { get; set; } = "Real GPU one-axis triangular debug proxies; fixed camera x/8 and radius/8. No 3D game renderer or HMD certification.";

    internal void Save(string directory, byte[] rgba)
    {
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()) throw new IOException("Frame capture directory must be new or empty.");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, "frame.rgba"), rgba);
        PngCapture.Write(Path.Combine(directory, "frame.png"), rgba, 256, 256);
        PngSha256 = Hash(File.ReadAllBytes(Path.Combine(directory, "frame.png")));
        File.WriteAllBytes(Path.Combine(directory, "state.json"), Encoding.UTF8.GetBytes(CanonicalState));
        File.WriteAllText(Path.Combine(directory, "bundle.json"), JsonSerializer.Serialize(this, ConsoleJsonContext.Default.FrameBundle) + "\n");
    }
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static FileEvidence[] BuildArtifacts()
    {
        string[] names = RuntimeFeature.IsDynamicCodeSupported
            ? ["Engine.DebugConsole.dll", "Engine.Diagnostics.dll", "Engine.Course.dll", "Engine.Commands.dll", "Engine.Simulation.dll", "Engine.Authoring.dll", "Engine.Contracts.dll", "Engine.Core.dll", "Engine.Rendering.dll", "Engine.Rendering.Vulkan.dll", "Silk.NET.Vulkan.dll", "Silk.NET.Core.dll"]
            : ["Engine.DebugConsole.exe"];
        foreach (string name in names)
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, name))) throw new FileNotFoundException("A required application artifact is missing.", name);
        return names.OrderBy(name => name, StringComparer.Ordinal).Select(name => Path.Combine(AppContext.BaseDirectory, name))
            .Select(path => new FileEvidence(path, Hash(File.ReadAllBytes(path)))).ToArray();
    }
    internal static string BuildHash(FileEvidence[] files) => Hash(Encoding.UTF8.GetBytes(string.Join("\n", files
        .OrderBy(file => Path.GetFileName(file.Path), StringComparer.Ordinal).Select(file => Path.GetFileName(file.Path) + "=" + file.Sha256)) + "\n"));
}
