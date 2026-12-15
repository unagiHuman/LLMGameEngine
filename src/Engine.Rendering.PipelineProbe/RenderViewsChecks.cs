using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderViewSamplersRun(string shaders, string output, string cookDirectory)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), cookDirectory);
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindResource("viewColor", graph.Texture2D("viewColor", ShaderSemantic.LinearColor));
        glsl.BindResource("viewDepth", graph.Texture2D("viewDepth", ShaderSemantic.None));
        const string materialSource = """
            uniform sampler2D viewColor;
            uniform sampler2D viewDepth;
            void main() {
                vec3 view = texture(viewColor, vUv).rgb;
                float depth = texture(viewDepth, vUv).r;
                gl_FragColor = vec4(view.r, view.g, depth, 1.0);
            }
            """;
        var material = cooker.CookMaterial(graph.BuildSurface("cameraMonitor",
            GlslOutputs.Material(graph, glsl.CompileMaterial(materialSource)))).Package;
        var litGraph = new ShaderGraphBuilder();
        var litGlsl = GlslInputs.Material(litGraph, litGraph.Constant(0f));
        litGlsl.BindResource("viewColor", litGraph.Texture2D("viewColor", ShaderSemantic.LinearColor));
        litGlsl.BindResource("viewDepth", litGraph.Texture2D("viewDepth", ShaderSemantic.None));
        var litMaterial = cooker.CookMaterial(litGraph.BuildSurface("litCameraMonitor", litGlsl.CompileLitMaterial("""
            uniform sampler2D viewColor;
            uniform sampler2D viewDepth;
            void main() {
                vec3 view = texture(viewColor, vUv).rgb;
                float depth = texture(viewDepth, vUv).r;
                materialBaseColor = vec3(view.r, view.g, depth);
            }
            """))).Package;
        paths = paths with { MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage>
        { ["cameraMonitor"] = material, ["litCameraMonitor"] = litMaterial }) };

        var postGraph = new ShaderGraphBuilder();
        var postGlsl = GlslInputs.Post(postGraph);
        postGlsl.BindResource("postView", postGraph.Texture2D("postView", ShaderSemantic.LinearColor));
        var postColor = postGlsl.CompilePost("""
            uniform sampler2D postView;
            void mainImage(out vec4 color, in vec2 point) { color = texture(postView, vUv); }
            """);
        var post = cooker.Cook(postGraph.Build("renderViewPost", GlslOutputs.Color(postGraph, postColor)), RenderShaderKind.Color).Package;
        var pipeline = new ColorPipelineBuilder();
        var stage = pipeline.Shader("camera-post", pipeline.SceneColor, post, samples: new Dictionary<string, ColorSampleBinding>
        { ["postView"] = ColorSampleBinding.RenderViewInput() });
        var plan = pipeline.Build(pipeline.ToneMap("tone", stage));
        var camera = ForwardCamera.Patch with { Ambient = .45f };
        var monitor = new RenderView2D("monitor", camera with { ViewProjection = Matrix4x4.CreateTranslation(-1.35f, 0, 0) },
            RenderViewExtent.Fixed(128, 72), RetainDepth: true, ExcludeReaders: true);
        RenderViewMaterialInput[] materialInputs = [new("screen", "viewColor", "monitor"), new("screen", "viewDepth", "monitor", RenderViewPlane.Depth)];
        RenderViewPostInput[] postInputs = [new("camera-post", "postView", "monitor")];
        var scene = new ForwardScene([ForwardGeometry.Quad()], [Material("screen", Vector4.One) with { ProgramBinding = new("cameraMonitor") },
            Material("orange", new(1, .15f, .02f, 1))],
            [new(1, 0, 0, Matrix4x4.CreateScale(1.4f, .85f, 1), false, "screen"),
             new(2, 0, 1, Matrix4x4.CreateTranslation(1.35f, 0, .1f), false, "orange")], camera);
        var binding = new ForwardBinding("view-samplers", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        var settings = new RenderPipelineSettings(128, 72, 128, 72);
        var materials = ForwardRenderer.CreatePipeline(paths, settings, effects);
        using (materials)
        {
            var lit = materials.CapturePipeline(input with { Scene = scene with { Views = new([monitor], materialInputs) } });
            var center = lit.ColorRgba.AsSpan((36 * 128 + 64) * 4, 4);
            Check("view-glsl-color-depth", center[0] > center[1] && center[2] > 80, string.Join(',', center.ToArray()));
            PngCapture.Write(Path.Combine(output, "glsl-color-depth.png"), lit.ColorRgba, 128, 72);
            var litScene = scene with { Materials = [scene.Materials[0] with { ProgramBinding = new("litCameraMonitor") }, scene.Materials[1]],
                Views = new([monitor], materialInputs) };
            var litFrame = materials.CapturePipeline(input with { Scene = litScene });
            var litCenter = litFrame.ColorRgba.AsSpan((36 * 128 + 64) * 4, 4);
            PngCapture.Write(Path.Combine(output, "lit-glsl-color-depth.png"), litFrame.ColorRgba, 128, 72);
            Check("view-lit-glsl-color-depth", litCenter[0] > litCenter[1] && litCenter[2] > 60, string.Join(',', litCenter.ToArray()));
        }
        var postRenderer = ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = plan });
        using (postRenderer)
        {
            var target = scene with { Views = new([monitor], materialInputs, postInputs: postInputs) };
            var frame = postRenderer.CapturePipeline(input with { Scene = target });
            var center = frame.ColorRgba.AsSpan((36 * 128 + 64) * 4, 4);
            PngCapture.Write(Path.Combine(output, "post-color.png"), frame.ColorRgba, 128, 72);
            Console.WriteLine("Post RGBA: " + string.Join(',', center.ToArray()));
            Check("view-post-color", center[0] > center[1] && center[0] > center[2], string.Join(',', center.ToArray()));
        }
        Check("view-samplers-teardown", materials.Resources().Live == 0 && postRenderer.Resources().Live == 0, "Both renderer owners reclaimed.");
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;
    }

    private static void ThreeViewSamples()
    {
        var renderer = new THREE.WebGLRenderer();
        var camera = new THREE.PerspectiveCamera(55, 1, .1, 10);
        var scene = new THREE.Scene();
        scene.add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.ShaderMaterial(new()
        {
            fragmentShader = "void main(){ gl_FragColor = vec4(1.0); }"
        })));
        var target = new THREE.WebGLRenderTarget(64, 64, new() { samples = 4, depthTexture = new THREE.DepthTexture(64, 64) });
        renderer.setAnimationLoop(() =>
        {
            renderer.setRenderTarget(target);
            renderer.render(scene, camera);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        var draws = renderer.CaptureDraws();
        Check("three-view-samples", draws[renderer.MainDrawIndex].Target is null &&
            renderer.SceneViews()?.Views is [{ Msaa: RenderMsaaSamples.Four, RetainDepth: true }],
            "An intermediate scene keeps its samples and depth independently of the main pass.");
        Check("three-view-default-clear", renderer.SceneViews()!.Views[0].Camera.ClearColor == Vector4.UnitW &&
            draws[renderer.MainDrawIndex].ClearColor is null, "Offscreen black does not override the main camera.");
        var custom = new THREE.WebGLRenderer();
        custom.setAnimationLoop(() =>
        {
            custom.setRenderTarget(target);
            custom.setClearColor(0xff0000, .5);
            custom.clear();
            custom.setClearColor(0x00ff00);
            custom.render(scene, camera);
            custom.setRenderTarget(null);
            custom.render(scene, camera);
        });
        custom.CaptureDraws();
        Check("three-view-explicit-clear", custom.SceneViews()!.Views[0].Camera.ClearColor == new Vector4(1, 0, 0, .5f),
            "An explicit clear retains the color and alpha at clear time.");

        var sampler = new TextureSampler(TextureFilter.Linear, TextureFilter.Linear, TextureMipFilter.Linear) { Anisotropy = 4 };
        const uint nvidia = 0x10de;
        Check("three-view-lod-scope", ForwardRenderer.ThreeMipBias(0, sampler) == 0 &&
            ForwardRenderer.ThreeMipBias(nvidia, sampler with { Anisotropy = 1 }) == 0 &&
            ForwardRenderer.ThreeMipBias(nvidia, sampler with { MipFilter = TextureMipFilter.None }) == 0 &&
            ForwardRenderer.ThreeMipBias(nvidia, sampler with { MinFilter = TextureFilter.Nearest }) == 0,
            "Only anisotropic trilinear NVIDIA Three images need midpoint alignment.");
        foreach (var (ratio, slope) in new[] { (2, 1.5f), (4, 1.75f), (8, 2f), (16, 2f) })
        {
            float bias = ForwardRenderer.ThreeMipBias(nvidia, sampler with { Anisotropy = ratio });
            Check($"three-view-lod-{ratio}", MathF.Abs((.5f + bias) * slope - .5f) < 1e-6f,
                "Alternating black and white mips should give mid-gray at half LOD.");
        }
        var mrt = new THREE.WebGLRenderTarget(64, 64, new()
        {
            samples = 4, count = 2, depthTexture = new THREE.DepthTexture(64, 64)
        });
        Check("three-view-mrt-samples", mrt.samples == 4 && mrt.textures.Count == 2 &&
            mrt.textures[0] != mrt.textures[1] && mrt.depthTexture is not null,
            "A four-sample target keeps both color planes and its depth texture.");
        foreach (var options in new THREE.WebGLRenderTargetOptions[]
            { new() { samples = 3 }, new() { samples = 5, count = 2, depthTexture = new THREE.DepthTexture(64, 64) } })
        {
            try { _ = new THREE.WebGLRenderTarget(64, 64, options); throw new InvalidOperationException("Accepted unsupported scene samples."); }
            catch (RenderContractException error) when (error.Code == "THREE_TARGET_SAMPLES")
            { Check($"three-view-reject-{options.samples}", true, error.Message); }
        }
    }

    private static int RenderViewsRun(string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        ThreeViewSamples();
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 1920, height = 1080;
        var camera = ForwardCamera.Patch with { Ambient = .45f };
        var auxiliaryCamera = camera with { ViewProjection = Matrix4x4.CreateTranslation(-1.35f, 0, 0) };
        var monitor = new RenderView2D("monitor", auxiliaryCamera, RenderViewExtent.Fixed(512, 288),
            RetainDepth: true, ExcludeReaders: true);
        RenderViewMaterialInput monitorInput = new("screen", null, monitor.Id);
        var scene = new ForwardScene([ForwardGeometry.Quad()], [Material("screen", Vector4.One),
            Material("warm", new(1, .05f, .02f, 1)), Material("glass", new(0, .45f, .12f, 1)) with { Blend = ForwardMaterialBlend.Additive }],
            [new(1, 0, 0, Matrix4x4.CreateScale(1.4f, .85f, 1), false, "screen"),
             new(2, 0, 1, Matrix4x4.CreateTranslation(1.35f, 0, .1f), false, "warm"),
             new(3, 0, 2, Matrix4x4.CreateScale(.25f) * Matrix4x4.CreateTranslation(1.35f, 0, .09f), false, "glass")], camera);
        var binding = new ForwardBinding("render-views", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", true, true, []);
        var candidate = scene with { Views = new([monitor], [monitorInput]) };
        var candidateInput = input with { Scene = candidate };

        var oldDocument = RenderSceneDocument.FromScene(scene);
        var viewDocument = RenderSceneDocument.FromScene(candidate);
        File.WriteAllText(Path.Combine(output, "scene-no-views.json"), oldDocument.CanonicalJson);
        File.WriteAllText(Path.Combine(output, "scene-views.json"), viewDocument.CanonicalJson);
        Check("view-schema-roundtrip", viewDocument.JsonSchemaVersion == 17 &&
            RenderSceneDocumentJson.Parse(viewDocument.CanonicalJson).CanonicalJson == viewDocument.CanonicalJson, viewDocument.Sha256);
        Check("view-webgpu-diagnostic", viewDocument.Check("webgpu", "render-authoring-webgpu-v1").Diagnostics
            .Any(diagnostic => diagnostic.Code == "TARGET_RENDER_VIEWS_FORWARD"), "WebGPU reports the unsupported declaration");
        var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height), new(S("effects.comp.spv")), gpuPresentation: true);
        using (renderer)
        {
            var baseline = renderer.CapturePipeline(input);
            WriteViewPpm("no-views", baseline.ColorRgba);
            var frame = renderer.CapturePipeline(candidateInput);
            WriteViewPpm("monitor", frame.ColorRgba);
            var views = renderer.InspectRenderViews();
            Check("view-completed", views is [{ Id: "monitor", Width: 512, Height: 288, RetainDepth: true, VisibleInstances: 2 }],
                string.Join(", ", views.Select(view => view.ToString())));
            Check("view-standard-material", !frame.ColorRgba.AsSpan().SequenceEqual(baseline.ColorRgba), "The monitor changes the main frame.");
            var rotated = monitor with { Camera = auxiliaryCamera with
                { ViewProjection = auxiliaryCamera.ViewProjection * Matrix4x4.CreateRotationZ(.27f) } };
            var single = CaptureMonitor(rotated);
            foreach (var samples in new[] { RenderMsaaSamples.Two, RenderMsaaSamples.Four, RenderMsaaSamples.Eight })
            {
                var multi = rotated with { Msaa = samples };
                try
                {
                    var resolved = CaptureMonitor(multi);
                    Check($"view-resolve-{samples}", renderer.Msaa == RenderMsaaSamples.Disabled &&
                        renderer.InspectRenderViews().Single().Msaa == samples && !resolved.AsSpan().SequenceEqual(single),
                        $"Rotated edges, {(int)samples}x offscreen only: {Hash(resolved)}");
                    var colorOnly = CaptureMonitor(multi with { RetainDepth = false });
                    Check($"view-resolve-color-{samples}", resolved.AsSpan().SequenceEqual(colorOnly),
                        "Depth publication does not change color.");
                }
                catch (RenderContractException error) when (error.Code is "TARGET_RENDER_VIEW_DEVICE_FORMAT" or
                    "TARGET_RENDER_VIEW_DEPTH_RESOLVE" or "TARGET_RENDER_VIEW_MSAA_VERSION")
                {
                    Check($"view-reject-{samples}", error.Message.Contains($"{(int)samples}x"), error.Message);
                }
            }
            Check("view-return-to-single", CaptureMonitor(rotated).AsSpan().SequenceEqual(single), Hash(single));
            RequireRejection("RENDER_VIEW_ATTACHMENT_BUDGET", candidate with { Views = new([monitor with
                { Extent = RenderViewExtent.Fixed(2048, 1024), Msaa = RenderMsaaSamples.Four }], [monitorInput]) });

            byte[] CaptureMonitor(RenderView2D view) => renderer.CapturePipeline(input with
                { Scene = scene with { Views = new([view], [monitorInput]) } }).ColorRgba;

            var moved = candidate with { Views = new([monitor with { Camera = camera }], [monitorInput]) };
            var movedFrame = renderer.CapturePipeline(input with { Scene = moved });
            WriteViewPpm("monitor-moved", movedFrame.ColorRgba);
            Check("view-camera-isolation", !frame.ColorRgba.AsSpan().SequenceEqual(movedFrame.ColorRgba), "Moving the auxiliary camera changes its material.");
            RequireRejection("RENDER_VIEW_READ_ORDER", candidate with { Views = new([monitor with { ExcludeReaders = false }], [monitorInput]) });
            RequireRejection("RENDER_VIEW_DIMENSION", candidate with { Views = new([monitor with { Extent = RenderViewExtent.Fixed(2049, 1) }], [monitorInput]) });
            var large = monitor with { Extent = RenderViewExtent.Fixed(2048, 2048) };
            RequireRejection("RENDER_VIEW_ATTACHMENT_BUDGET", candidate with { Views = new([large, large with { Id = "second", Layers = 0 }], [monitorInput]) });
            Check("view-rejection-preserves-image", renderer.CapturePipeline(input with { Scene = moved }).ColorRgba.AsSpan().SequenceEqual(movedFrame.ColorRgba),
                Hash(movedFrame.ColorRgba));
            var two = candidate with { Views = new([monitor, monitor with { Id = "second", Layers = 2 }], [monitorInput]) };
            var both = renderer.CapturePipeline(input with { Scene = two });
            Check("view-add-target", renderer.InspectRenderViews() is [_, { Id: "second", VisibleInstances: 0 }]
                && both.ColorRgba.AsSpan().SequenceEqual(frame.ColorRgba), "Independent layer mask, empty second view and unchanged monitor.");
            Check("view-remove-targets", renderer.CapturePipeline(input).ColorRgba.AsSpan().SequenceEqual(baseline.ColorRgba)
                && renderer.InspectRenderViews().Length == 0, Hash(baseline.ColorRgba));
            var proxyViews = new RenderViews([monitor], [monitorInput], [new(2, 2), new(3, 2)]).WithMainLayers(1);
            var proxyScene = candidate with { Views = proxyViews };
            var proxyDocument = RenderSceneDocument.FromScene(proxyScene);
            Check("view-main-layers-roundtrip", proxyDocument.JsonSchemaVersion == 21 &&
                RenderSceneDocumentJson.Parse(proxyDocument.CanonicalJson).CanonicalJson == proxyDocument.CanonicalJson,
                proxyDocument.Sha256);
            renderer.CapturePipeline(input with { Scene = proxyScene });
            Check("view-main-layers-preserve-secondary", renderer.InspectRenderViews() is [{ VisibleInstances: 2 }],
                "The additional camera still draws both offscreen proxies.");
            var noMainObjects = scene with { Views = RenderViews.ForMainLayers(4, []) };
            var noMainFrame = renderer.CapturePipeline(input with { Scene = noMainObjects });
            var selection = new PreparedRenderWorld(8);
            selection.Extract(noMainObjects);
            Check("view-main-layers-filter", selection.VisibleCount == 0 &&
                !noMainFrame.ColorRgba.AsSpan().SequenceEqual(baseline.ColorRgba), "The main mask excludes every object.");
            try { _ = proxyViews.WithMainLayers(0); throw new InvalidOperationException("Accepted a zero main mask."); }
            catch (RenderContractException error) when (error.Code == "RENDER_VIEW_MAIN_LAYERS")
            { Check("view-main-layers-reject-zero", true, error.Code); }
            Console.WriteLine(renderer.DeviceInfo);
            Console.WriteLine(views[0]);
            Console.WriteLine("Forward timings (0, 1, 2 views): " + string.Join(", ", new[] {baseline, frame, both}
                .Select(capture => capture.PassTimings.Single(timing => timing.PassId == "forward-pass"))));
        }
        var resources = renderer.Resources();
        Check("view-teardown", resources.Live == 0 && resources.AllocationBytes == 0, resources.ToString());
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;

        void RequireRejection(string code, ForwardScene rejected)
        {
            try { renderer.CapturePipeline(input with { Scene = rejected }); }
            catch (RenderContractException error) when (error.Code == code)
            { Check("view-reject-" + code, true, code); return; }
            throw new RenderContractException("VERIFY_MISSING_VIEW_REJECTION", code);
        }
        void WriteViewPpm(string name, byte[] rgba)
        {
            using var stream = File.Create(Path.Combine(output, name + ".ppm"));
            stream.Write(Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
            for (int index = 0; index < rgba.Length; index += 4) stream.Write(rgba.AsSpan(index, 3));
        }
    }

    private static ForwardMaterial Material(string id, Vector4 color) =>
        new(id, color, 0, .9f, [255, 255, 255, 255], Hash(Encoding.UTF8.GetBytes(id)), "RenderViewsChecks");
}
