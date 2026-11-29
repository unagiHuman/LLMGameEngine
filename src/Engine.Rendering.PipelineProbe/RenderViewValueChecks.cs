using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>RenderView2D.MaterialValues: a GLSL material reads uniform vec4 uRenderView, which is zero in the main view and
    /// the view's values in an additional view (Three.js: change a uniform before rendering a reflection).</summary>
    internal static PipelineCheck[] RenderViewValueChecks(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("render-view-values-" + name, passed, detail)); if (!passed) throw new RenderContractException("RENDER_VIEW_VALUES_VERIFY_" + name, detail); }
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "view-values-cook"));

        var flagGraph = new ShaderGraphBuilder();
        var flagGlsl = GlslInputs.Material(flagGraph, flagGraph.Constant(0f));
        var flag = cooker.CookMaterial(flagGraph.BuildSurface("viewFlag", GlslOutputs.Material(flagGraph, flagGlsl.CompileMaterial("""
            uniform vec4 uRenderView;
            void main() { gl_FragColor = uRenderView.x > 0.5 ? vec4(1.0, 0.0, 0.0, 1.0) : vec4(0.0, 1.0, 0.0, 1.0); }
            """, "view-flag.frag.glsl")))).Package;
        var screenGraph = new ShaderGraphBuilder();
        var screenGlsl = GlslInputs.Material(screenGraph, screenGraph.Constant(0f));
        screenGlsl.BindResource("viewColor", screenGraph.Texture2D("viewColor", ShaderSemantic.LinearColor));
        var screen = cooker.CookMaterial(screenGraph.BuildSurface("viewScreen", GlslOutputs.Material(screenGraph, screenGlsl.CompileMaterial("""
            uniform sampler2D viewColor;
            void main() { gl_FragColor = vec4(texture(viewColor, vUv).rgb, 1.0); }
            """, "view-screen.frag.glsl")))).Package;
        bool Declares(MaterialShaderPackage package) => Directory.EnumerateFiles(Path.GetDirectoryName(package.PackagePath)!, "*.slang")
            .Any(file => File.ReadAllText(file).Contains("float4 viewParameters;", StringComparison.Ordinal));
        Check("frame-only-when-read", MaterialShaderAuthoring.ReadsRenderView(flag.Fragment) && Declares(flag)
            && !MaterialShaderAuthoring.ReadsRenderView(screen.Fragment) && !Declares(screen),
            "Only the material that reads uRenderView declares the 224-byte frame; the other keeps the 208-byte frame source.");
        paths = paths with { MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["viewFlag"] = flag, ["viewScreen"] = screen }) };

        // The view looks at the flag (moved to the centre of its image) and excludes the screen that reads it.
        var camera = ForwardCamera.Patch with { Ambient = .45f };
        RenderView2D View(Vector4 values) => new("flag-view", camera with { ViewProjection = Matrix4x4.CreateTranslation(.5f, 0, 0) },
            RenderViewExtent.Fixed(64, 64), ExcludeReaders: true) { MaterialValues = values };
        var scene = new ForwardScene([ForwardGeometry.Quad()],
            [Material("flag", Vector4.One) with { ProgramBinding = new("viewFlag") }, Material("screen", Vector4.One) with { ProgramBinding = new("viewScreen") }],
            [new(1, 0, 0, Matrix4x4.CreateScale(.8f, .8f, 1) * Matrix4x4.CreateTranslation(-.5f, 0, 0), false, "flag"),
             new(2, 0, 1, Matrix4x4.CreateScale(.8f, .8f, 1) * Matrix4x4.CreateTranslation(.5f, 0, 0), false, "screen")], camera);
        var binding = new ForwardBinding("view-values", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);
        RenderViewMaterialInput[] reads = [new("screen", "viewColor", "flag-view")];
        const int width = 128, height = 72;
        byte[] Pixel(byte[] rgba, float x) { int px = (int)((x + 1) / 2 * width), i = (height / 2 * width + px) * 4; return rgba.AsSpan(i, 4).ToArray(); }
        using var renderer = ForwardRenderer.CreatePipeline(paths, new RenderPipelineSettings(width, height, width, height), new RenderPipelineShaderPaths(S("effects.comp.spv")));
        report.Device = renderer.DeviceInfo;
        var valued = renderer.CapturePipeline(input with { Scene = scene with { Views = new([View(new(1, 0, 0, 0))], reads) } }).ColorRgba;
        PngCapture.Write(Path.Combine(output, "render-view-values.png"), valued, width, height);
        var plain = renderer.CapturePipeline(input with { Scene = scene with { Views = new([View(default)], reads) } }).ColorRgba;
        PngCapture.Write(Path.Combine(output, "render-view-values-zero.png"), plain, width, height);
        byte[] mainFlag = Pixel(valued, -.5f), viewed = Pixel(valued, .5f), viewedZero = Pixel(plain, .5f);
        Check("main-zero", mainFlag[1] > 150 && mainFlag[0] < 60, "The main view reads zero: flag " + string.Join(',', mainFlag));
        Check("view-values", viewed[0] > 150 && viewed[1] < 60, "The additional view reads its MaterialValues: the screen shows the red flag " + string.Join(',', viewed));
        Check("view-default-zero", viewedZero[1] > 150 && viewedZero[0] < 60, "A view without MaterialValues reads zero: " + string.Join(',', viewedZero));
        var document = RenderSceneDocument.FromScene(scene with { Views = new([View(new(1, 2, 3, 4))], reads) });
        var restored = RenderSceneDocumentJson.Parse(document.CanonicalJson).ToForwardScene();
        Check("scene-document", document.CanonicalJson.Contains("\"materialValues\"", StringComparison.Ordinal) && restored.Views!.Views[0].MaterialValues == new Vector4(1, 2, 3, 4)
            && !RenderSceneDocument.FromScene(scene with { Views = new([View(default)], reads) }).CanonicalJson.Contains("materialValues", StringComparison.Ordinal),
            "MaterialValues round-trip through the scene document and are written only when set.");
        return checks.ToArray();
    }
}
