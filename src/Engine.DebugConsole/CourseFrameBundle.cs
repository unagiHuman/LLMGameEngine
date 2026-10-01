using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record RenderBoxEvidence(string Id,string XRaw,string YRaw,string ZRaw,string HalfXRaw,string HalfYRaw,string HalfZRaw,float[] Color)
{
    internal static RenderBoxEvidence From(RenderBox box) => new(box.Id,Number(box.XRaw),Number(box.YRaw),Number(box.ZRaw),
        Number(box.HalfXRaw),Number(box.HalfYRaw),Number(box.HalfZRaw),[box.Color.X,box.Color.Y,box.Color.Z,box.Color.W]);
    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
internal sealed class CourseCameraEvidence
{
    public float[] Eye { get; set; } = [];
    public float[] Target { get; set; } = [];
    public float[] Up { get; set; } = [];
    public float VerticalFovRadians { get; set; }
    public float Near { get; set; }
    public float Far { get; set; }
    public float Aspect { get; set; } = 1;
    public float[] ViewProjectionCoefficients { get; set; } = [];
    public string Convention { get; set; } = "RH Y-up; row-vector .NET world*view*projection, projection.M22 flipped; explicit x/y/z/w float4 coefficients; positive-height viewport; clip 0<=Z<=W.";
    internal static CourseCameraEvidence From(PerspectiveCamera camera) => new()
    {
        Eye=[camera.Eye.X,camera.Eye.Y,camera.Eye.Z],Target=[camera.Target.X,camera.Target.Y,camera.Target.Z],Up=[camera.Up.X,camera.Up.Y,camera.Up.Z],
        VerticalFovRadians=camera.VerticalFovRadians,Near=camera.Near,Far=camera.Far,ViewProjectionCoefficients=BoxSceneRenderer.CameraCoefficients(camera)
    };
}
internal sealed class CourseFrameBundle
{
    public string ContractId { get; set; } = "w11-course-frame-v1";
    public string FrameNumber { get; set; } = "";
    public string Tick { get; set; } = "";
    public string SceneRevision { get; set; } = "";
    public string SceneId { get; set; } = "";
    public string SavedSourceSha256 { get; set; } = "";
    public string InputSha256 { get; set; } = "";
    public string NumericContract { get; set; } = "";
    public string RuleContract { get; set; } = "kinematic-course-v1";
    public string? SourceCommit { get; set; }
    public string SourceCommitReason { get; set; } = "Not supplied by harness.";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string? SelectedEntityId { get; set; }
    public string CanonicalState { get; set; } = "";
    public string StateSha256 { get; set; } = "";
    public string RgbaSha256 { get; set; } = "";
    public string? PngSha256 { get; set; }
    public int Width { get; set; } = 256;
    public int Height { get; set; } = 256;
    public string Format { get; set; } = "R8G8B8A8_UNORM; row0 Vulkan framebuffer y=0; positive-height viewport.";
    public string VertexShaderSha256 { get; set; } = "";
    public string FragmentShaderSha256 { get; set; } = "";
    public VulkanDeviceInfo? Device { get; set; }
    public string DepthFormat { get; set; } = "";
    public bool DepthTestEnabled { get; set; } = true;
    public bool DepthWriteEnabled { get; set; } = true;
    public string DepthCompare { get; set; } = "LESS; clear=1";
    public string? DepthReadbackSha256 { get; set; }
    public string DepthReadbackReason { get; set; } = "Depth is an actual GPU attachment; raw depth readback has not been implemented. Occlusion has separate real GPU controls.";
    public RenderBoxEvidence[] Boxes { get; set; } = [];
    public CourseCameraEvidence Camera { get; set; } = new();
    public FileEvidence[] AppArtifacts { get; set; } = [];
    public string AppBuildHash { get; set; } = "";
    public FileEvidence? RuntimeHost { get; set; }
    public string? RuntimeHostReason { get; set; }
    public string SimEpoch { get; set; } = "1";
    public string RenderEpoch { get; set; } = "1";
    public string EpochReason { get; set; } = "No code replacement or shader replacement in this fixed-code session.";
    public double InterpolationAlpha { get; set; }
    public string InterpolationReason { get; set; } = "No interpolation; complete canonical Tick State supplied synchronously.";
    public double? GpuMilliseconds { get; set; }
    public string GpuMillisecondsReason { get; set; } = "GPU timestamp queries are unimplemented.";
    public string Scope { get; set; } = "Actual perspective 3D boxes with depth, limited kinematic course. No general rigid-body solver or XR certification.";
    internal void Save(string directory,byte[] rgba)
    {
        if (File.Exists(directory) || Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()) throw new IOException("Course frame directory must be new or empty.");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory,"frame.rgba"),rgba);
        PngCapture.Write(Path.Combine(directory,"frame.png"),rgba,Width,Height);
        PngSha256=FrameBundle.Hash(File.ReadAllBytes(Path.Combine(directory,"frame.png")));
        File.WriteAllBytes(Path.Combine(directory,"state.json"),Encoding.UTF8.GetBytes(CanonicalState));
        File.WriteAllText(Path.Combine(directory,"bundle.json"),JsonSerializer.Serialize(this,ConsoleJsonContext.Default.CourseFrameBundle)+"\n");
    }
}
