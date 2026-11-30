using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static PipelineCheck[] MaterialShadowRadiusChecks(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("material-shadow-radius-" + name, passed, detail));
            if (!passed) throw new RenderContractException("MATERIAL_SHADOW_RADIUS_VERIFY_" + name, detail);
        }
        static string Rejection(Action action)
        {
            try { action(); return "accepted"; }
            catch (RenderContractException error) { return error.Code; }
        }

        string S(string name) => Path.Combine(shaders, name);
        var paths = DeferredPaths(shaders, MaterialShaderPackage.Load(S("material-default/package.json")));
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "material-shadow-cook"));
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindResource("viewColor", graph.Texture2D("viewColor", ShaderSemantic.LinearColor));
        var screen = cooker.CookMaterial(graph.BuildSurface("shadowScreen", GlslOutputs.Material(graph, glsl.CompileMaterial("""
            uniform sampler2D viewColor;
            void main() { gl_FragColor = vec4(texture(viewColor, vUv).rgb, 1.0); }
            """, "material-shadow-screen.frag.glsl")))).Package;
        var forwardPaths = paths with { MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["shadowScreen"] = screen }) };

        var sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.6f, 0, .8f)), Vector3.One, 2, castShadow: true);
        var camera = ForwardCamera.Patch with { LightIntensity = 0, Ambient = .1f };
        var lens = Matrix4x4.CreateOrthographic(3, 3, .1f, 20);
        lens.M22 = -lens.M22;
        var projection = Matrix4x4.CreateLookTo(sun.DirectionToLight * 10, -sun.DirectionToLight, Vector3.UnitY) * lens;
        var direct = new RenderLighting([sun]);
        ForwardSceneLighting Lights(ForwardLightShadow shadow) => new(direct, null, null,
            new Dictionary<string, ForwardLightShadow> { ["sun"] = shadow });
        ForwardSceneLighting Cascades(int radius) => Lights(ForwardLightShadow.ProjectedDirectionalCascades(
            new RenderDirectionalShadow("sun-maps", "main", sun, camera,
                [new RenderShadowCascade("near", projection, 256, 0, 100, .002f, radius)], .1f, RenderShadowFilter.Interpolated)));

        var a = Material("receiverA", new(.8f, .8f, .8f, 1));
        var b = a with { Id = "receiverB" };
        var screenMaterial = Material("screen", Vector4.One) with { ProgramBinding = new("shadowScreen") };
        static Matrix4x4 Place(float w, float h, float x, float y, float z)
            => Matrix4x4.CreateScale(w, h, 1) * Matrix4x4.CreateTranslation(x, y, z);
        var scene = new ForwardScene([ForwardGeometry.Quad("plane", 0)], [a, b, screenMaterial],
            [new(1, 0, 0, Place(.8f, .48f, -.5f, -.34f, .25f), false, "receiverA"),
             new(3, 0, 0, Place(.12f, .24f, -.3f, -.34f, .6f), true, "casterA"),
             new(2, 0, 1, Place(.8f, .48f, -.5f, .34f, .25f), false, "receiverB"),
             new(4, 0, 1, Place(.12f, .24f, -.3f, .34f, .6f), true, "casterB"),
             new(5, 0, 2, Place(.8f, .8f, .5f, 0, .25f), false, "screen")], camera);
        var binding = new ForwardBinding("material-shadow", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);
        const int width = 128, height = 128;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        using var renderer = ForwardRenderer.CreatePipeline(forwardPaths, settings, effects);
        report.Device = renderer.DeviceInfo;

        byte[] Capture(string name, ForwardSceneLighting lighting, int? materialRadius = null, int? viewRadius = null)
        {
            var view = new RenderView2D("receivers", camera with { ViewProjection = Matrix4x4.CreateTranslation(.5f, 0, 0) },
                RenderViewExtent.Fixed(width, height), ExcludeReaders: true) { ShadowPcfRadius = viewRadius };
            var next = scene with
            {
                Materials = [a with { ShadowPcfRadius = materialRadius }, b, screenMaterial],
                Lighting = lighting,
                Views = new([view], [new("screen", "viewColor", "receivers")])
            };
            var rgba = renderer.CapturePipeline(input with { Scene = next }).ColorRgba;
            PngCapture.Write(Path.Combine(output, "material-shadow-" + name + ".png"), rgba, width, height);
            return rgba;
        }

        static bool EqualRegion(byte[] x, byte[] y, int x0, int x1, int y0, int y1)
        {
            for (int row = y0; row < y1; row++)
            {
                int offset = (row * width + x0) * 4;
                int bytes = (x1 - x0) * 4;
                if (!x.AsSpan(offset, bytes).SequenceEqual(y.AsSpan(offset, bytes))) return false;
            }
            return true;
        }
        static bool A(byte[] x, byte[] y) => EqualRegion(x, y, 0, 64, 0, 64);
        static bool B(byte[] x, byte[] y) => EqualRegion(x, y, 0, 64, 64, 128);
        static bool ScreenA(byte[] x, byte[] y) => EqualRegion(x, y, 64, 128, 0, 64);

        var sharp = Capture("cascade0", Cascades(0));
        var medium = Capture("cascade1", Cascades(1));
        var wide = Capture("cascade2", Cascades(2));
        var mixed = Capture("cascade2-material0", Cascades(2), 0);
        Check("main-material-a", A(mixed, sharp) && !A(sharp, wide), "All bytes for A match radius 0 and differ from radius 2.");
        Check("main-material-b", B(mixed, wide) && !B(sharp, wide), "All bytes for B match radius 2 and differ from radius 0.");
        var viewMinimum0 = Capture("cascade2-material0-view1", Cascades(2), 0, 1);
        var viewMinimum1 = Capture("cascade2-material3-view1", Cascades(2), 3, 1);
        Check("view-minimum", ScreenA(viewMinimum0, sharp) && ScreenA(viewMinimum1, medium) && !ScreenA(sharp, medium),
            "View receiver A reads radius 0 with material 0 and radius 1 with material 3.");

        var single = Lights(new ForwardLightShadow(256) { DirectionalProjection = projection, Filter = ForwardLocalShadowFilter.Pcf });
        Check("single-map", Capture("single-map-default", single).SequenceEqual(Capture("single-map-material0", single, 0, 1)),
            "A single directional map ignores material and view radii after the same owner rendered cascades.");
        Check("range", Rejection(() => (a with { ShadowPcfRadius = -1 }).Validate()) == ForwardMaterial.ShadowPcfRadiusRangeCode
            && Rejection(() => (a with { ShadowPcfRadius = 5 }).Validate()) == ForwardMaterial.ShadowPcfRadiusRangeCode,
            "Both range boundaries reject values outside 0–4.");

        var documentScene = scene with { Materials = [a with { ShadowPcfRadius = 0 }, b], Instances = scene.Instances[..4] };
        var document = RenderSceneDocument.FromScene(documentScene);
        var plain = RenderSceneDocument.FromScene(documentScene with { Materials = [a, b] });
        var restored = RenderSceneDocumentJson.Parse(document.CanonicalJson);
        Check("scene-document", restored.ToForwardScene().Materials.Select(m => m.ShadowPcfRadius).SequenceEqual(new int?[] { 0, null })
            && restored.CanonicalJson == document.CanonicalJson
            && document.CanonicalJson.Replace(",\"shadowPcfRadius\":0", "", StringComparison.Ordinal) == plain.CanonicalJson,
            "Scene JSON round-trips and emits only the specified radius.");

        var planBuilder = new RenderAuthoringBuilder();
        var webPlan = planBuilder.Build(planBuilder.ToneMap("tone", planBuilder.SceneColor));
        var webCode = ForwardMaterial.ShadowPcfRadiusUnsupportedCode;
        Check("webgpu-reject", document.Check(webPlan, "webgpu").Diagnostics.Any(d => d.Code == webCode)
            && Rejection(() => _ = document.ToWebGpuPacketJson(webPlan)) == webCode
            && Rejection(() => _ = new RenderWebScene(documentScene)).Contains(webCode, StringComparison.Ordinal),
            "WebGPU scene checks, Cook packet creation and the runtime scene adapter explicitly reject a material radius.");
        File.WriteAllText(Path.Combine(output, "material-shadow-webgpu-scene.json"), document.CanonicalJson);
        File.WriteAllText(Path.Combine(output, "material-shadow-webgpu-plan.json"), RenderAuthoringPlanJson.Write(webPlan));

        var surface = DeferredSurface();
        var light = DeferredDirect(RenderGBufferLayout.Standard, DeferredRig());
        var post = DeferredColor();
        var job = new RenderAuthoringJob(cooker);
        var deferredPaths = paths with { MaterialPackage = cooker.CookMaterial(surface).Package };
        var deferred = job.Build(c => DeferredCompose(c, light.Definition, post.Shader), RenderTargetProfile.WindowsDeferred,
            renderer.Capabilities, defaultSurface: surface);
        using var deferredRenderer = ForwardRenderer.CreatePipeline(deferredPaths, settings, effects with { ColorPipeline = deferred.RequirePlan() });
        var rejected = Rejection(() => deferredRenderer.CapturePipeline(input with { Scene = documentScene }));
        Check("deferred-reject", rejected == ForwardMaterial.ShadowPcfRadiusUnsupportedCode, "Deferred capture rejects the material radius: " + rejected);
        return checks.ToArray();
    }
}
