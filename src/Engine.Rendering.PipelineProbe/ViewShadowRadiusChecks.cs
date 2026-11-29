using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>RenderView2D.ShadowPcfRadius: an additional view reads directional cascades with its own PCF radius while the
    /// main view keeps the cascade radius.</summary>
    internal static PipelineCheck[] ViewShadowRadiusChecks(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("view-shadow-radius-" + name, passed, detail)); if (!passed) throw new RenderContractException("VIEW_SHADOW_RADIUS_VERIFY_" + name, detail); }
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "view-shadow-cook"));
        var screenGraph = new ShaderGraphBuilder();
        var screenGlsl = GlslInputs.Material(screenGraph, screenGraph.Constant(0f));
        screenGlsl.BindResource("viewColor", screenGraph.Texture2D("viewColor", ShaderSemantic.LinearColor));
        var screen = cooker.CookMaterial(screenGraph.BuildSurface("shadowScreen", GlslOutputs.Material(screenGraph, screenGlsl.CompileMaterial("""
            uniform sampler2D viewColor;
            void main() { gl_FragColor = vec4(texture(viewColor, vUv).rgb, 1.0); }
            """, "shadow-screen.frag.glsl")))).Package;
        paths = paths with { MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["shadowScreen"] = screen }) };

        var sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.6f, 0, .8f)), Vector3.One, 2, castShadow: true);
        var camera = ForwardCamera.Patch with { LightIntensity = 0, Ambient = .1f };
        RenderDirectionalShadow Shadow(int radius)
        {
            var toLight = sun.DirectionToLight;
            var lens = Matrix4x4.CreateOrthographic(3, 3, .1f, 20);
            lens.M22 = -lens.M22;
            var map = new RenderShadowCascade("near", Matrix4x4.CreateLookTo(toLight * 10, -toLight, Vector3.UnitY) * lens, 256, 0, 100, .002f, radius);
            return new RenderDirectionalShadow("sun-maps", "main", sun, camera, [map], .1f, RenderShadowFilter.Interpolated);
        }
        // The ground receives the caster's shadow; the view centres the ground and the screen on the right shows that view.
        var ground = new ForwardMaterial("ground", new(.8f, .8f, .8f, 1), 0, .6f, [255, 255, 255, 255], new string('0', 64), "ViewShadowRadiusChecks");
        var scene = new ForwardScene([ForwardGeometry.Quad("plane", 0)],
            [ground, Material("screen", Vector4.One) with { ProgramBinding = new("shadowScreen") }],
            [new(1, 0, 0, Matrix4x4.CreateScale(.8f, .8f, 1) * Matrix4x4.CreateTranslation(-.5f, 0, .25f), false, "ground"),
             new(7, 0, 0, Matrix4x4.CreateScale(.12f, .3f, 1) * Matrix4x4.CreateTranslation(-.3f, 0, .6f), true, "caster"),
             new(2, 0, 1, Matrix4x4.CreateScale(.8f, .8f, 1) * Matrix4x4.CreateTranslation(.5f, 0, .25f), false, "screen")], camera);
        var binding = new ForwardBinding("view-shadow", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);
        RenderViewMaterialInput[] reads = [new("screen", "viewColor", "ground-view")];
        RenderView2D View(int? radius) => new("ground-view", camera with { ViewProjection = Matrix4x4.CreateTranslation(.5f, 0, 0) },
            RenderViewExtent.Fixed(128, 128), ExcludeReaders: true) { ShadowPcfRadius = radius };
        const int width = 128, height = 72;
        using var renderer = ForwardRenderer.CreatePipeline(paths, new RenderPipelineSettings(width, height, width, height), new RenderPipelineShaderPaths(S("effects.comp.spv")));
        report.Device = renderer.DeviceInfo;
        byte[] Capture(string name, int cascadeRadius, int? viewRadius)
        {
            var lighting = new ForwardSceneLighting(new RenderLighting([sun]), null, null,
                new Dictionary<string, ForwardLightShadow> { ["sun"] = ForwardLightShadow.ProjectedDirectionalCascades(Shadow(cascadeRadius)) });
            var rgba = renderer.CapturePipeline(input with { Scene = scene with { Lighting = lighting, Views = new([View(viewRadius)], reads) } }).ColorRgba;
            PngCapture.Write(Path.Combine(output, "view-shadow-" + name + ".png"), rgba, width, height);
            return rgba;
        }
        byte[] Half(byte[] rgba, bool right)
        {
            var half = new List<byte>();
            for (int y = 0; y < height; y++) half.AddRange(rgba.AsSpan((y * width + (right ? width / 2 : 0)) * 4, width / 2 * 4).ToArray());
            return half.ToArray();
        }
        var sharp = Capture("radius0", 0, null);
        var wide = Capture("radius2", 2, null);
        var mixed = Capture("radius2-view0", 2, 0);
        Check("view-uses-view-radius", Half(mixed, true).SequenceEqual(Half(sharp, true)) && !Half(wide, true).SequenceEqual(Half(sharp, true)),
            "With ShadowPcfRadius 0 the view's picture equals a cascade of radius 0, and differs from the radius-2 picture.");
        Check("main-keeps-cascade-radius", Half(mixed, false).SequenceEqual(Half(wide, false)) && !Half(sharp, false).SequenceEqual(Half(wide, false)),
            "The main view keeps the cascade radius 2 while the view reads radius 0.");
        string rejected;
        try { _ = new RenderViews([View(5)]); rejected = "accepted"; } catch (RenderContractException error) { rejected = error.Code; }
        Check("range", rejected == "RENDER_VIEW_SHADOW_PCF", "ShadowPcfRadius outside 0 to 4: " + rejected);
        var document = RenderSceneDocument.FromScene(scene with { Views = new([View(1)], reads) });
        Check("scene-document", RenderSceneDocumentJson.Parse(document.CanonicalJson).ToForwardScene().Views!.Views[0].ShadowPcfRadius == 1
            && !RenderSceneDocument.FromScene(scene with { Views = new([View(null)], reads) }).CanonicalJson.Contains("shadowPcfRadius", StringComparison.Ordinal),
            "ShadowPcfRadius round-trips through the scene document and is written only when set.");
        return checks.ToArray();
    }
}
