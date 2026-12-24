using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// A translucent GLSL material without per-value checks (ThreeGpu) must show the same picture as the checked one,
// also when it reads an image, the opaque depth, or both. args: repository root, folder of the compiled standard shaders.
string S(string name) => Path.Combine(args[1], name);
int failed = 0;
void Check(string name, bool ok, string detail = "") { if (!ok) failed++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {detail}"); }
string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
string hash = Hash("quick-material");
string work = Path.Combine(Path.GetTempPath(), "quick-material-" + Environment.ProcessId);

string Glsl(string pattern, string gap) => $$"""
    varying vec2 vUv;
    {{(pattern.Contains("noise") ? "uniform sampler2D noise;" : "")}}
    {{(gap.Contains("opaqueViewDepth") ? "uniform sampler2D opaqueViewDepth;" : "")}}
    void main() {
        vec3 paint = {{pattern}}; float gap = {{gap}};
        gl_FragColor = vec4(paint, clamp(gap, 0.0, 0.8));
    }
    """;
const string Plain = "vec3(0.5 * vUv, 0.3)", Read = "textureLod(noise, vUv * 3.0, 0.0).rgb", Implicit = "texture(noise, vUv * 3.0).rgb";
const string Level = "0.7", Depth = "0.6 * (textureLod(opaqueViewDepth, vScreenUv, 0.0).r - vViewDepth)";

try
{
    using var cooker = new ShaderDevelopmentCooker(args[0], work);
    MaterialShaderPackage Cook(string source, ShaderNumericChecks checks)
    {
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, checks); var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        if (source.Contains("sampler2D noise")) glsl.BindResource("noise", graph.Texture2D("noise", ShaderSemantic.None));
        var surface = GlslOutputs.TranslucentMaterial(graph, glsl.CompileTranslucentMaterial(source, "glass.frag.glsl"));
        return cooker.CookMaterial(graph.BuildSurface("glass", surface)).Package;
    }
    var standard = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
    var random = new Random(3); var dots = new byte[16 * 16 * 4]; random.NextBytes(dots); for (int i = 3; i < dots.Length; i += 4) dots[i] = 255;
    var noise = new Texture2DAsset(16, 16, dots, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Repeat);
    using var window = new GameWindow(new InputActionMap([new("exit", InputSource.Keyboard, "escape")]), new("Quick material") { Visible = false, Width = 640, Height = 360 });

    // The wall leans away, so the gap behind the glass grows from one side to the other.
    byte[] Draw(MaterialShaderPackage package, bool image)
    {
        var wall = ForwardGeometry.Quad("wall", 1); for (int i = 0; i < wall.Vertices.Length; i++) wall.Vertices[i].Position.Z = -.8f - .7f * wall.Vertices[i].Position.X;
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = standard, MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["glass"] = package }) };
        var renderer = new ForwardRenderer(paths, new RenderPipelineSettings(1920, 1080, 1920, 1080) { HdrColor = RenderHdrColorFormat.Rgba16Float }, new RenderPipelineShaderPaths(S("effects.comp.spv")), gpuPresentation: true);
        byte[] picture = [];
        using (renderer) using (var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate))
            for (int n = 0; n < 2; n++)
            {
                window.PumpEvents();
                ForwardMaterial[] materials = [new("wall", new(.2f, .5f, .3f, 1), 0, .8f, [255, 255, 255, 255], hash, "probe"),
                    new("glass", Vector4.One, 0, 1, [255, 255, 255, 255], hash, "probe") { ProgramBinding = new("glass", textures: image ? new Dictionary<string, Texture2DAsset> { ["noise"] = noise } : []), Blend = ForwardMaterialBlend.Premultiplied, AuthorOrderedPremultiplied = true }];
                ForwardInstance[] instances = [new(1, 0, 0, Matrix4x4.CreateScale(2, 2, 1), false, "wall"), new(2, 1, 1, Matrix4x4.CreateScale(.8f), false, "glass")];
                var binding = new ForwardBinding("quick-material", hash, "state", Hash("state"), hash, n, 1, 1);
                presenter.Present(new ForwardFrameInput(binding, new([wall, ForwardGeometry.Quad("glass", 1)], materials, instances, ForwardCamera.Patch), "Desktop", false, false, []), true); picture = presenter.CaptureDiagnosticRgba();
            }
        Check("released", renderer.Resources().Live == 0); return picture;
    }
    (double Mean, int Most) Apart(byte[] a, byte[] b) { double sum = 0; int most = 0; for (int i = 0; i < a.Length; i++) { int d = Math.Abs(a[i] - b[i]); sum += d; most = Math.Max(most, d); } return (sum / a.Length, most); }

    var seen = new List<byte[]>();
    foreach (var (name, pattern, gap) in new[] { ("plain", Plain, Level), ("image", Read, Level), ("depth", Plain, Depth), ("image-and-depth", Read, Depth) })
    {
        bool image = pattern == Read; var expected = Draw(Cook(Glsl(pattern, gap), ShaderNumericChecks.FinalOutput), image);
        Check(name + "-reference", seen.All(other => Apart(other, expected).Mean > .5), "differs from the other pictures"); seen.Add(expected);
        void Same(string route, string source, ShaderNumericChecks checks) { var (mean, most) = Apart(expected, Draw(Cook(source, checks), image)); Check(route, most <= 3, $"mean {mean:F3}, most {most} of 255"); }
        Same(name + "-quick", Glsl(pattern, gap), ShaderNumericChecks.ThreeGpu);
        if (!image) continue;
        Same(name + "-implicit-quick", Glsl(Implicit, gap), ShaderNumericChecks.ThreeGpu); Same(name + "-implicit-checked", Glsl(Implicit, gap), ShaderNumericChecks.FinalOutput);
    }
}
finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed"); return failed == 0 ? 0 : 1;
