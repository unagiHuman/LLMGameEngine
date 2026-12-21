using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using THREE = Engine.Three.THREE;
using System.Text.Json;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ThreeFrameAllocationChecks()
    {
        var renderer = new THREE.WebGLRenderer();
        var camera = new THREE.PerspectiveCamera(55, 1, .1, 10);
        camera.position.z = 3;
        var scene = new THREE.Scene();
        scene.add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.ShaderMaterial(new()
        {
            fragmentShader = "void main(){ gl_FragColor = vec4(1.0); }"
        })));
        var view = new THREE.WebGLRenderTarget(64, 64);
        renderer.setAnimationLoop(() =>
        {
            renderer.setRenderTarget(view);
            renderer.render(scene, camera);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        renderer.CapturePrograms();
        var builder = new RenderSceneBuilder();
        builder.AddCamera("main", renderer.Setup(builder));
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
        var binding = new ForwardBinding("allocation", hash, "{}", hash, hash, 0, 1, 1);
        var target = new UploadReuseTarget(128);
        var staging = new RenderGpuUploadStaging<UploadReuseTarget>(false);
        long preparation = 0, submission = 0;
        void Frame(int i)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var current = renderer.Update(builder, i * 16, static (_, _, _) => { });
            var views = renderer.SceneViews()!;
            var frame = builder.BuildRetainedFrame(binding, "main");
            long prepared = GC.GetAllocatedBytesForCurrentThread();
            if (frame.Camera != current) throw new InvalidOperationException("Unexpected camera change");
            Span<System.Numerics.Matrix4x4> matrices = stackalloc System.Numerics.Matrix4x4[2]
                { current.ViewProjection, views.Views[0].Camera.ViewProjection };
            staging.BeginFrame();
            staging.Append(target, 0, 128, MemoryMarshal.AsBytes(matrices));
            ReplayGpuUploadWrites(staging);
            staging.MarkSubmitted();
            staging.CompleteFence();
            submission += GC.GetAllocatedBytesForCurrentThread() - prepared;
            preparation += prepared - before;
        }
        for (int i = 0; i < 32; i++) Frame(i);
        preparation = submission = 0;
        for (int i = 32; i < 160; i++) Frame(i);
        Check("three-steady-frame-cpu", preparation == 0 && submission == 0,
            $"128 retained frames with main and offscreen draws. CPU preparation {preparation} B, upload submission {submission} B.");
        staging.Clear();
    }

    private static void MovingThreeFrameAllocationChecks()
    {
        var renderer = new THREE.WebGLRenderer();
        var camera = new THREE.PerspectiveCamera(55, 1, .1, 10);
        var secondary = new THREE.PerspectiveCamera(50, 1, .1, 10);
        camera.position.z = secondary.position.z = 3;
        var tint = new THREE.Vector3();
        var shader = new THREE.ShaderMaterial(new()
        {
            uniforms = new() { ["tint"] = new(tint) },
            fragmentShader = "uniform vec3 tint; void main(){ gl_FragColor = vec4(tint, 1.0); }"
        });
        var mesh = new THREE.Mesh(new THREE.PlaneGeometry(1, 1), shader);
        var intermittent = new THREE.Mesh(new THREE.PlaneGeometry(.5, .5), shader);
        var scene = new THREE.Scene();
        scene.add(mesh);
        scene.add(intermittent);
        var view = new THREE.WebGLRenderTarget(64, 64);
        renderer.setAnimationLoop(() =>
        {
            renderer.setRenderTarget(view);
            renderer.render(scene, secondary);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        renderer.CapturePrograms();
        var builder = new RenderSceneBuilder();
        builder.AddCamera("main", renderer.Setup(builder));
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
        var binding = new ForwardBinding("allocation", hash, "{}", hash, hash, 0, 1, 1);
        var original = builder.BuildRetainedFrame(binding, "main", shadowEnabled: false);
        var host = new ThreePresentation();
        var target = new UploadReuseTarget(192);
        var staging = new RenderGpuUploadStaging<UploadReuseTarget>(false);
        float submitted = 0;
        Action<string, string, THREE.ThreeUniformValue> update = (_, _, value) =>
        {
            if (value.Type == ShaderValueType.Float3) submitted = value.Value.X;
        };
        static void RequireNoBytes(long before, int frame, string method)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (frame > 32 && bytes != 0)
                throw new InvalidOperationException($"frame {frame}, {method}: {bytes} B");
        }

        Span<System.Numerics.Matrix4x4> matrices = stackalloc System.Numerics.Matrix4x4[3];
        RenderSceneFrame? previous = null, older = null;
        RenderSceneFrame? published = null;
        ForwardFrameInput? exported = null;
        for (int i = 1; i <= 160; i++)
        {
            float x = i / 512f;
            long before = GC.GetAllocatedBytesForCurrentThread();
            mesh.position.x = tint.x = x;
            intermittent.position.y = (i / 2) / 512f;
            camera.position.x = -x;
            secondary.position.y = x;
            var current = host.Update(renderer, builder, i * 16, update);
            RequireNoBytes(before, i, "ThreePresentation.Update (WebGLRenderer.Update, ShaderMaterial.SubmitValues, SceneViews)");
            before = GC.GetAllocatedBytesForCurrentThread();
            var frame = host.Build(builder, current, hash, hash, i, false, false, false);
            var input = frame.BorrowForRendering().Input;
            RequireNoBytes(before, i, "ThreePresentation.Build / RenderSceneFrame.BorrowForRendering");
            before = GC.GetAllocatedBytesForCurrentThread();
            var extra = input.Scene.Views!.Views[0].Camera;
            if (submitted != x || input.Scene.Instances[0].World.M41 != x || current.Eye.X != -x ||
                input.Scene.Instances[1].World.M42 != (i / 2) / 512f ||
                extra.Eye.Y != x || input.Binding.Tick != i ||
                previous is not null && (previous.Binding.Tick != i - 1 || previous.Camera.Eye.X != -(i - 1) / 512f) ||
                older is not null && (older.Binding.Tick != i - 2 || older.OwnedScene.Instances[0].World.M41 != (i - 2) / 512f ||
                    older.PrivateViews!.Views[0].Camera.Eye.Y != (i - 2) / 512f))
                throw new InvalidOperationException($"ThreePresentation ownership or uniform mismatch at {i}: {submitted}/{x}.");
            older = previous;
            previous = frame;
            matrices[0] = current.ViewProjection;
            matrices[1] = extra.ViewProjection;
            matrices[2] = input.Scene.Instances[0].World;
            staging.BeginFrame();
            staging.Append(target, 0, 192, MemoryMarshal.AsBytes(matrices));
            ReplayGpuUploadWrites(staging);
            staging.MarkSubmitted();
            staging.CompleteFence();
            RequireNoBytes(before, i, "RenderGpuUploadStaging.Append / MarkSubmitted / CompleteFence");
            if (i == 8)
            {
                exported = frame.ToForwardFrameInput();
                published = builder.BuildRetainedFrame(binding, "main", shadowEnabled: false);
            }
        }
        Check("three-moving-frame-cpu", original.OwnedScene.Instances[0].World.M41 == 0 &&
            published!.OwnedScene.Instances[0].World.M41 == 8 / 512f &&
            exported!.Binding.Tick == 8 && exported.Scene.Instances[0].World.M41 == 8 / 512f &&
            exported.Scene.Camera.Eye.X == -8 / 512f && exported.Scene.Views!.Views[0].Camera.Eye.Y == 8 / 512f,
            "32 warmup + 128 moving frames, two cameras, instance, ShaderMaterial uniform and CPU upload submission: 0 B.");
        staging.Clear();
    }

    private static void SteadySubmission(string shaders)
    {
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
            Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        var composition = new RenderTargetCompositionBuilder();
        var source = composition.Forward("geometry", "world", "view");
        var plan = composition.Compile(source.Color, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
        var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv")) { ColorPipeline = plan };
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("panel", .7f))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
            .AddInstances("panels", "panel", "paint", [System.Numerics.Matrix4x4.Identity], 1, castShadow: false)
            .AddCamera("view", ForwardCamera.Patch);
        var binding = Input(Hash("steady-submission"u8)).Binding;
        var window = NativeDemo.Create(0, "STATIC", "Vulkan allocation check", 0x10cf0000,
            0, 0, 640, 360, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("STEADY_SUBMISSION_WINDOW");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            using var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080), effects, gpuPresentation: true);
            using var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
            void Submit() => presenter.BeginPresent(scene.BuildRetainedFrame(binding, "view", shadowEnabled: false), "world");
            for (int i = 0; i < 32; i++) Submit();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 128; i++) Submit();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            presenter.EndPresent();
            long presents = presenter.Observation().PresentCount;
            long direct = renderer.InspectPresentationDraws();
            bool enabled = Environment.GetEnvironmentVariable("ENGINE_RENDER_DIRECT_FRAME") != "0";
            Check("steady-frame-vulkan", bytes == 0 && presents == 160 && direct == (enabled ? 160 : 0),
                $"128 retained frames including GPU submission and previous fence retirement: {bytes} B, {presents} presents including warmup, {direct} directly rendered.");
        }
        finally { NativeDemo.Destroy(window); }
    }

    private static int RenderFrameAllocationApiRun(string? shaders = null)
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try
        {
            RenderShaderValueReuseChecks();
            RenderGpuUploadReuseChecks();
            ThreeFrameAllocationChecks();
            MovingThreeFrameAllocationChecks();
            if (shaders is not null) { SteadySubmission(shaders); SteadyViewPostSubmission(shaders); report.GpuStatus = "passed"; }
            report.Status = "passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }

    // P105: a 2D view read by a post pass, followed by a pass that reads its own color history, presented in a window.
    // Steady frames bind the view to the post pass, write its extent, rebind the history descriptors
    // and record the history copy. The P105 engine (00f3a074) allocated 2,336 B per frame here; after P105
    // 1,376 B per frame remain (listed in artifacts/three-entry/p105/report.md). The bound is that remainder,
    // so any removed allocation that comes back fails. Lower it to 0 as the remainder is removed.
    private static void SteadyViewPostSubmission(string shaders)
    {
        string Shader(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
            Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
        string cook = Path.Combine(Path.GetTempPath(), "engine-alloc-view-post-" + Environment.ProcessId);
        try
        {
            ColorPipelinePlan plan;
            using (var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), cook))
            {
                var graph = new ShaderGraphBuilder();
                var glsl = GlslInputs.Post(graph);
                glsl.BindResource("postView", graph.Texture2D("postView", ShaderSemantic.LinearColor));
                var color = glsl.CompilePost("""
                    uniform sampler2D postView;
                    void mainImage(out vec4 color, in vec2 point) { color = texture(postView, vUv); }
                    """);
                var post = cooker.Cook(graph.Build("allocationViewPost", GlslOutputs.Color(graph, color)), RenderShaderKind.Color).Package;
                var blendGraph = new ShaderGraphBuilder();
                var uv = blendGraph.Input<ShaderFloat2>("uv");
                var previous = blendGraph.Sample(blendGraph.ColorBuffer("previous"), uv, blendGraph.Constant(0f));
                var blend = cooker.Cook(blendGraph.Build("allocationViewHistory", blendGraph.Lerp(
                    blendGraph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), previous, blendGraph.Constant(.5f))),
                    RenderShaderKind.Color).Package;
                // The same target declaration route as an authored scene presented with its scene id.
                var composition = new RenderTargetCompositionBuilder();
                var source = composition.Forward("geometry", "world", "view");
                var pipeline = composition.Colors;
                var history = pipeline.History("trail", initial: new(.1f, .2f, .3f, .4f));
                var stage = pipeline.Shader("view-post", source.Color, post, samples: new Dictionary<string, ColorSampleBinding>
                { ["postView"] = ColorSampleBinding.RenderViewInput() });
                var trail = pipeline.Shader("trail", stage, blend, samples: new Dictionary<string, ColorSampleBinding>
                { ["previous"] = ColorSampleBinding.History(history, TextureFilter.Nearest) });
                pipeline.StoreHistory(history, trail);
                plan = composition.Compile(trail, RenderTargetProfile.WindowsLight, TargetDeclaredCapabilities());
            }
            var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv")) { ColorPipeline = plan };
            var monitor = new RenderView2D("monitor", ForwardCamera.Patch with { ViewProjection = System.Numerics.Matrix4x4.CreateTranslation(-.5f, 0, 0) },
                RenderViewExtent.Fixed(128, 72), RetainDepth: true, ExcludeReaders: true);
            var views = new RenderViews([monitor], postInputs: [new RenderViewPostInput("view-post", "postView", "monitor")]);
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("panel", .7f))
                .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
                .AddInstances("panels", "panel", "paint", [System.Numerics.Matrix4x4.Identity], 1, castShadow: false)
                .AddCamera("view", ForwardCamera.Patch);
            var binding = Input(Hash("steady-view-post"u8)).Binding;
            var window = NativeDemo.Create(0, "STATIC", "Vulkan view post allocation check", 0x10cf0000,
                0, 0, 640, 360, 0, 0, NativeDemo.Module(null), 0);
            if (window == 0) throw new InvalidOperationException("STEADY_VIEW_POST_WINDOW");
            try
            {
                NativeDemo.Show(window, 5);
                NativeDemo.Update(window);
                using var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080), effects, gpuPresentation: true);
                using var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
                long bytes = 0;
                void Submit(bool measure)
                {
                    var frame = scene.BuildRetainedFrame(binding, "view", shadowEnabled: false).WithViews(views);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    presenter.BeginPresent(frame, "world");
                    if (measure) bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                }
                for (int i = 0; i < 32; i++) Submit(false);
                for (int i = 0; i < 128; i++) Submit(true);
                presenter.EndPresent();
                var history = renderer.InspectColorHistory();
                long presents = presenter.Observation().PresentCount;
                const long remainderPerFrame = 1376;
                Check("steady-view-post-vulkan", bytes <= 128 * remainderPerFrame && presents == 160 && history.Length == 1 && history[0].Valid,
                    $"128 window frames with a 2D view read by a post pass and its color history: {bytes} B in BeginPresent (bound {128 * remainderPerFrame} B), {presents} presents including warmup, history valid {history.Length == 1 && history[0].Valid}.");
            }
            finally { NativeDemo.Destroy(window); }
        }
        finally { try { Directory.Delete(cook, recursive: true); } catch (IOException) { } }
    }
}
