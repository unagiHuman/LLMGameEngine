using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int TaaHistoryRun(string shaders, string output, bool appearanceOnly = false)
    {
        Directory.CreateDirectory(output);
        string S(string file) => Path.Combine(shaders, file);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int width = 160, height = 96;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var setup = job.CreateSession(paths, settings, effects);
        var camera = ForwardCamera.Patch;
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("surface"))
            .AddMaterial(Material("panel", Vector4.One))
            .AddInstance("panel", "surface", "panel", Matrix4x4.CreateScale(1.8f, 1.8f, .2f) *
                Matrix4x4.CreateTranslation(0, 0, .4f), 1, false)
            .AddCamera("camera", camera).BuildFrame(Input(new string('0', 64)).Binding, "camera", shadowEnabled: false)
            .ToForwardFrameInput();

        foreach (var (policy, authored) in new[]
        {
            (ForwardTaaAppearancePolicy.PreserveOnValueChange, false),
            (ForwardTaaAppearancePolicy.PreserveOnValueChange, true),
            (ForwardTaaAppearancePolicy.ResetOnValueChange, false),
            (ForwardTaaAppearancePolicy.ResetOnValueChange, true)
        })
        {
            bool keep = policy == ForwardTaaAppearancePolicy.PreserveOnValueChange;
            string label = $"{policy}-{authored}";
            var build = job.Build(c =>
            {
                var forward = c.Forward("geometry", "world", "view");
                foreach (var program in new[] { "first", "second" })
                {
                    var material = new RenderShaderBuilder(RenderShaderKind.Material);
                    var g = material.Graph;
                    var glsl = GlslInputs.Material(g, g.Constant(0f));
                    glsl.Bind("uMaterialTime", material.Uniform("uMaterialTime", 0f).Expression);
                    var color = glsl.CompileMaterial("""
                        uniform float uMaterialTime;
                        void main() { gl_FragColor = vec4(0.3 + uMaterialTime * 0.01, 0.4, 0.6, 1.0); }
                        """);
                    c.Material(program, material.BuildSurface(program, GlslOutputs.Material(g, color)));
                }
                var post = new RenderShaderBuilder();
                var graph = post.Graph;
                var compiler = GlslInputs.Post(graph);
                compiler.Bind("uEdge", post.Uniform("uEdge", .5f).Expression);
                var animated = compiler.CompilePost("""
                    uniform float uEdge;
                    void mainImage(out vec4 color, in vec2 pixel) {
                        color = vUv.x < uEdge ? vec4(0.9, 0.1, 0.1, 1.0) : vec4(0.0, 0.1, 0.7, 1.0);
                    }
                    """);
                var input = c.Color("moving-edge", forward.Color, post.Build("movingEdge", GlslOutputs.Color(graph, animated)));
                if (authored)
                {
                    var author = c.Resources.History("author");
                    c.Resources.StoreHistory(author, input);
                }
                return c.TemporalAntialiasing("taa", input, new() { AppearancePolicy = policy });
            }, RenderTargetProfile.WindowsForwardTaa, setup.Capabilities);
            if (!build.Succeeded) foreach (var diagnostic in build.Diagnostics) Console.WriteLine(diagnostic);
            var plan = build.RequirePlan();
            if (keep && !authored)
            {
                var pass = plan.Passes.Single(pass => pass.Id == "user-moving-edge");
                var clocks = new ColorPipelineBuilder();
                var color = clocks.Shader("moving-edge", clocks.SceneColor, pass.Shader!, pass.Uniforms);
                string? rejection = null;
                try { clocks.HistoryClock("moving-edge", "uEdge"); }
                catch (RenderContractException error) when (error.Code == "COLOR_HISTORY_CLOCK_PASS") { rejection = error.Message; }
                Check("history-clock-author-id", rejection?.Contains("Use 'user-moving-edge'", StringComparison.Ordinal) == true,
                    rejection ?? "Unprefixed author ID unexpectedly accepted.");
                clocks.HistoryClock("user-moving-edge", "uEdge");
                Check("history-clock-inspected-id", clocks.Build(clocks.ToneMap("clock-test-tone", color)).Inspect()
                        .Single(pass => pass.Id == "user-moving-edge").HistoryClockUniforms?.SequenceEqual(["uEdge"]) == true,
                    "The inspected ID accepts the scalar clock.");
            }
            var packages = plan.Passes.Where(pass => pass.Shader is not null).Select(pass => pass.Shader!)
                .DistinctBy(shader => shader.Manifest.CacheKey).ToDictionary(shader => shader.Manifest.CacheKey);
            static string WritePlan(ColorPipelinePlan plan) =>
                ColorPipelineJson.Write(plan, package => package.Manifest.CacheKey, _ => throw new InvalidOperationException());
            var json = WritePlan(plan);
            var planPath = Path.Combine(output, label + ".json");
            File.WriteAllText(planPath, json);
            var restored = ColorPipelineJson.Read(File.ReadAllBytes(planPath), output, key => packages[key]);
            using var document = JsonDocument.Parse(json);
            Check("taa-history-ir-" + label, json == WritePlan(restored) &&
                (document.RootElement.GetProperty("schemaVersion").GetInt32() == 42) == keep &&
                json.Contains("preserveTaaOnValueChange", StringComparison.Ordinal) == keep, "Round trip and conditional schema 42.");
            var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPrograms = build.MaterialPrograms },
                settings, effects with { ColorPipeline = restored });
            using (renderer)
            {
                var first = Frame(0, .65f);
                renderer.CapturePipeline(first);
                long cold = renderer.Resources().SubmittedSerial;
                renderer.CapturePipeline(Frame(1, .65f));
                long warm = renderer.Resources().SubmittedSerial;
                renderer.CapturePipeline(Frame(1, .65f));
                long unchanged = renderer.Resources().SubmittedSerial;
                if (!authored)
                    Check("taa-history-no-reset-submit-" + label, warm - cold == unchanged - warm,
                        $"changed={warm - cold}, unchanged={unchanged - warm} submissions");

                // The red edge vacates this three-pixel-safe interior. Keep the
                // underlying depth and object ID constant to exercise the clamp.
                int pixel = (height / 2 * width + width / 2) * 4;
                float before = renderer.ReadPipelineTensor("user-color-taa")[pixel];
                float maxRed = 0;
                for (int i = 2; i <= 36; i++)
                {
                    renderer.CapturePipeline(Frame(i, .34f - i * .001f));
                    if (i <= 4) maxRed = Math.Max(maxRed, renderer.ReadPipelineTensor("user-color-taa")[pixel]);
                }
                var motion = renderer.InspectRenderMotion()!;
                var histories = renderer.InspectColorHistory();
                var observation = renderer.InspectAppearanceReset();
                Check("taa-history-motion-" + label, motion.ReprojectionValid == keep &&
                    motion.Frames == (keep ? 38 : 1) &&
                    histories.Where(h => h.Id.StartsWith("taa-", StringComparison.Ordinal)).All(h => h.Valid && h.Frames == (keep ? 38 : 1)),
                    $"motionFrames={motion.Frames}, matched={motion.MatchedObjects}, reprojection={motion.ReprojectionValid}");
                bool expectsWarning = !keep;
                Check("taa-history-diagnostic-" + label, observation is { ConsecutiveFrames: >= 30 } &&
                    observation.TaaHistoryPreserved == keep &&
                    (expectsWarning
                        ? observation.Warning?.Contains("PreserveOnValueChange", StringComparison.Ordinal) == true &&
                            (!authored || observation.Warning.Contains("kept: color history 'author'", StringComparison.Ordinal))
                        : observation.Warning is null),
                    observation?.Warning ?? "no warning");
                if (expectsWarning)
                {
                    renderer.CapturePipeline(Frame(36, .34f - 36 * .001f));
                    Check("taa-history-diagnostic-clears-" + label, renderer.InspectAppearanceReset() is { Warning: null },
                        "A stable frame ends the repeated-reset warning.");
                }
                Check("taa-history-ghost-" + label, before > .85f && maxRed <= 1e-5f,
                    $"red before={before:R}, maximum after first to third frame={maxRed:R}");
                if (authored)
                    Check("taa-history-authored-kept-" + label, histories.Single(h => h.Id == "author") is
                        { Frames: 38, ResetReason: "created" }, "Only the TAA pair follows its appearance policy.");
                if (keep)
                {
                    renderer.CapturePipeline(Frame(37, .3f, "second"));
                    CheckReset("material-program", renderer, "appearance-change");
                    renderer.CapturePipeline(Frame(38, .3f, "second"));
                    renderer.CapturePipeline(Frame(39, .3f, "second") with { TemporalResetReason = "camera-cut" });
                    CheckReset("camera-cut", renderer, "camera-cut");
                }
            }
            Check("taa-history-resources-" + label, renderer.Resources() is { Live: 0, AllocationBytes: 0 },
                renderer.Resources().ToString());
        }
        if (!appearanceOnly)
        {
            TaaHistorySharedPreparation(job, setup, paths, effects);
            TaaHistoryLocalResets(job, setup, paths, effects);
            TaaRetainedMotionRanges(job, setup, paths, effects);
        }
        foreach (var check in Checks) Console.WriteLine(check);
        return 0;

        ForwardFrameInput Frame(int tick, float edge, string program = "first") => scene with
        {
            Scene = scene.Scene with
            {
                Camera = camera with { Exposure = 1 + tick * .001f, LightIntensity = 1 + tick * .001f },
                Materials = [scene.Scene.Materials[0] with { ProgramBinding = new(program,
                    uniforms: new Dictionary<string, float[]> { ["uMaterialTime"] = [tick / 64f] }) }]
            },
            ColorUniforms = new Dictionary<string, IReadOnlyDictionary<string, float[]>>
            {
                ["user-moving-edge"] = new Dictionary<string, float[]> { ["uEdge"] = [edge] }
            }
        };

        static void CheckReset(string stage, ForwardRenderer renderer, string reason)
        {
            Check("taa-history-" + stage, renderer.InspectRenderMotion() is { ReprojectionValid: false, Frames: 1 } m &&
                m.ResetReason == reason && renderer.InspectColorHistory().Where(h => h.Id.StartsWith("taa-", StringComparison.Ordinal))
                    .All(h => h.Frames == 1 && h.ResetReason == reason), reason);
        }
    }

    private static void TaaHistorySharedPreparation(RenderAuthoringJob job, PipelineDevelopmentSession setup,
        ForwardShaderPaths paths, RenderPipelineShaderPaths effects)
    {
        var plan = job.Build(c => c.TemporalAntialiasing("taa", c.Forward("geometry", "world", "view").Color,
            new() { AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange }),
            RenderTargetProfile.WindowsForwardTaa, setup.Capabilities).RequirePlan();
        var camera = SfxCamera(true);
        var view = RenderPlanarReflector.View("mirror", new(1, Vector3.Zero, Vector3.UnitZ),
            RenderViewExtent.Fixed(160, 96));
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("block"))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
            .AddInstance("block", "block", "paint", Matrix4x4.CreateTranslation(0, 0, .4f), 1, false)
            .AddCamera("view", camera).BuildFrame(Input(Hash("taa-shared-preparation"u8)).Binding, "view", shadowEnabled: false)
            .WithViews(new RenderViews([view]));
        var frames = Enumerable.Range(0, 6).Select(i => scene.WithCamera(camera with
        {
            Ambient = .05f + .02f * i,
            ViewProjection = Matrix4x4.CreateTranslation(i * .005f, 0, 0) * camera.ViewProjection
        })).ToArray();
        var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080);
        nint window = NativeDemo.Create(0, "STATIC", "TAA shared preparation verification",
            0x10cf0000, 0, 0, 1280, 720, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("GPU1_PREPARATION_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            byte[] Render(bool prepare, int slots = 1)
            {
                var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
                var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(slots));
                byte[] image;
                try
                {
                    foreach (var frame in frames)
                    {
                        if (prepare) presenter.BeginPresent(frame, "world");
                        else presenter.Present(frame, "world", captureDiagnostic: ReferenceEquals(frame, frames[^1]));
                    }
                    if (prepare) presenter.EndPresent(captureDiagnostic: true);
                    image = presenter.CaptureDiagnosticRgba();
                    Check("taa-history-shared-motion-" + prepare,
                        renderer.InspectRenderMotion() is { Frames: 6, ReprojectionValid: true }, "Six completed jittered frames.");
                    if (prepare && slots == 1)
                        Check("taa-history-shared-prepared", renderer.InspectSharedFramePreparation().EarlyPreparationSkip == "forward-taa-recording",
                            "Uses early CPU preparation while leaving jittered recording after the preceding receipt.");
                    if (slots == 2)
                        Check("taa-history-shared-overlapped", presenter.InspectFramePacing() is
                            { PeakPendingFrames: 2, TemporalResetDrains: 0 },
                            "Value-only appearance changes preserve the History pair without draining submitted frames.");
                }
                finally { presenter.Dispose(); renderer.Dispose(); }
                Check("taa-history-shared-resources-" + prepare, renderer.Resources() is { Live: 0, AllocationBytes: 0 } &&
                    presenter.Resources() is { Live: 0, AllocationBytes: 0 }, "Both owners reclaimed all tracked resources.");
                return image;
            }
            var reference = Render(false);
            Check("taa-history-shared-image", reference.AsSpan().SequenceEqual(Render(true)),
                "Early and synchronous preparation produce exactly the same captured pixels.");
            Check("taa-history-shared-overlapped-image", reference.AsSpan().SequenceEqual(Render(true, 2)),
                "Overlapped value changes produce the same captured pixels.");

            // A standalone author history has no TAA or motion to reset. Only
            // the explicitly preserved variant may keep both submissions queued.
            foreach (bool preserve in new[] { false, true })
            {
                var authored = job.Build(c =>
                {
                    var color = c.Forward("geometry", "world", "view").Color;
                    var history = c.Resources.History("trail");
                    if (preserve) c.Resources.HistoryResetScope(history, RenderHistoryResetScope.PreserveAppearance);
                    c.Resources.StoreHistory(history, color);
                    return color;
                }, RenderTargetProfile.WindowsLight, setup.Capabilities).RequirePlan();
                using var renderer = ForwardRenderer.CreatePipeline(paths, settings,
                    effects with { ColorPipeline = authored }, gpuPresentation: true);
                using var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(2));
                presenter.Present(frames[0], "world"); // Complete the initial upload before queuing two frames.
                presenter.BeginPresent(frames[0], "world");
                presenter.BeginPresent(frames[1], "world");
                presenter.EndPresent();
                var pacing = presenter.InspectFramePacing();
                var trail = renderer.InspectColorHistory().Single(h => h.Id == "trail");
                Console.WriteLine($"Author history preserved={preserve} peak={pacing.PeakPendingFrames} drains={pacing.TemporalResetDrains} frames={trail.Frames}");
                Check("author-history-appearance-drains-" + preserve,
                    (!preserve || pacing.PeakPendingFrames == 2) && pacing.TemporalResetDrains == (preserve ? 0 : 1) &&
                    trail.Frames == (preserve ? 3 : 1),
                    $"Observed {pacing.TemporalResetDrains} drains after a value change.");
                presenter.BeginPresent(frames[1], "world");
                presenter.BeginPresent(frames[1].WithTemporalReset("camera-cut"), "world");
                presenter.EndPresent();
                Check("author-history-cut-drains-" + preserve,
                    presenter.InspectFramePacing().TemporalResetDrains == pacing.TemporalResetDrains + 1 &&
                    renderer.InspectColorHistory().Single(h => h.Id == "trail") is { Frames: 1, ResetReason: "camera-cut" },
                    "Explicit camera cuts still drain and reset the author history.");
            }
        }
        finally { NativeDemo.Destroy(window); }
    }

    [System.Diagnostics.CodeAnalysis.DynamicDependency("_appearancePool", typeof(ForwardRenderer))]
    private static void TaaHistoryLocalResets(RenderAuthoringJob job, PipelineDevelopmentSession setup,
        ForwardShaderPaths paths, RenderPipelineShaderPaths effects)
    {
        var plan = job.Build(c => c.TemporalAntialiasing("taa", c.Forward("geometry", "world", "view").Color),
            RenderTargetProfile.WindowsForwardTaa, setup.Capabilities).RequirePlan();
        var camera = SfxCamera(true);
        var mirror = RenderPlanarReflector.View("mirror", new(1, Vector3.Zero, Vector3.UnitZ),
            RenderViewExtent.Fixed(160, 96));
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("block"))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1))
            .AddInstance("block", "block", "paint", Matrix4x4.CreateTranslation(0, 0, .4f), 1, false)
            .AddCamera("view", camera).BuildFrame(Input(Hash("taa-local-resets"u8)).Binding, "view", shadowEnabled: false)
            .WithViews(new RenderViews([mirror]));
        var jumpedCamera = camera with { ViewProjection = camera.ViewProjection * Matrix4x4.CreateTranslation(.25f, 0, 0) };
        var jumped = scene.WithCamera(jumpedCamera);
        var changedAppearance = jumped.WithCamera(jumpedCamera with { Ambient = jumpedCamera.Ambient + .2f });
        var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080);
        nint window = NativeDemo.Create(0, "STATIC", "TAA local frame resets", 0x10cf0000, 0, 0, 640, 360,
            0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("LOCAL_FRAMES_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            var reference = Run(1);
            var overlapped = Run(2);
            for (int i = 0; i < reference.Length; i++)
                Check("taa-local-reset-image-" + i, reference[i].AsSpan().SequenceEqual(overlapped[i]),
                    "Completed one-slot and two-slot captures agree byte for byte.");

            byte[][] Run(int slots)
            {
                var renderer = ForwardRenderer.CreatePipeline(paths, settings,
                    effects with { ColorPipeline = plan }, gpuPresentation: true);
                var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate, new RenderFramePacing(slots));
                var captures = new List<byte[]>();
                System.Collections.ICollection appearancePool;
                int retained;
                try
                {
                    // Local slots are available only after the initial upload completes.
                    presenter.Present(scene, "world");
                    presenter.BeginPresent(scene, "world");
                    presenter.BeginPresent(scene, "world");
                    if (slots == 2)
                        Check("taa-local-queued", presenter.InspectFramePacing().PeakPendingFrames == 2,
                            "Two TAA submissions admitted with an additional view.");
                    Capture("created", 3);

                    presenter.BeginPresent(scene, "world");
                    presenter.BeginPresent(jumped.WithTemporalReset("camera-cut"), "world");
                    Capture("camera-cut", 1);

                    presenter.BeginPresent(jumped, "world");
                    presenter.BeginPresent(changedAppearance, "world");
                    Capture("appearance-change", 1);
                    var pacing = presenter.InspectFramePacing();
                    Check("taa-local-reset-drains-" + slots, pacing.TemporalResetDrains == (slots == 2 ? 2 : 0),
                        $"Observed {pacing.TemporalResetDrains} drains for explicit camera and appearance resets.");
                    // Observe the actual pool across Dispose without adding a renderer API for probes.
                    appearancePool = (System.Collections.ICollection)typeof(ForwardRenderer).GetField("_appearancePool",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(renderer)!;
                    retained = appearancePool.Count;
                }
                finally { presenter.Dispose(); renderer.Dispose(); }
                var resources = presenter.Resources();
                Check("taa-local-reset-teardown-" + slots, renderer.Resources() is { Live: 0, AllocationBytes: 0 } &&
                    resources is { Live: 0, AllocationBytes: 0 } && resources.NtHandlesOpened == resources.NtHandlesClosed &&
                    retained > 0 && appearancePool.Count == 0,
                    $"Renderer, presenter and imported handles reclaimed. Appearance pool {retained} -> {appearancePool.Count}.");
                return captures.ToArray();

                void Capture(string reason, int count)
                {
                    presenter.EndPresent(captureDiagnostic: true);
                    captures.Add(presenter.CaptureDiagnosticRgba());
                    Check($"taa-local-history-{slots}-{reason}", renderer.InspectColorHistory().All(history =>
                        history.Valid && history.Frames == count && history.ResetReason == reason),
                        $"Completed History has {count} frame(s), reset reason {reason}.");
                }
            }
        }
        finally { NativeDemo.Destroy(window); }
    }

    private static void TaaRetainedMotionRanges(RenderAuthoringJob job, PipelineDevelopmentSession setup,
        ForwardShaderPaths paths, RenderPipelineShaderPaths effects)
    {
        const int count = 1000;
        var plan = job.Build(c => c.TemporalAntialiasing("taa", c.Forward("geometry", "world", "view").Color,
            new() { AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange }),
            RenderTargetProfile.WindowsForwardTaa, setup.Capabilities).RequirePlan();
        var camera = ForwardCamera.Patch;
        var transforms = Enumerable.Range(0, count).Select(i => Matrix4x4.CreateScale(.025f) *
            Matrix4x4.CreateTranslation((i % 40 - 19.5f) * .035f, (i / 40 - 12) * .04f, .4f)).ToArray();
        var builder = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("boxes"))
            .AddOpaqueMaterial("paint", new(.7f, .3f, .2f, 1)).AddCamera("view", camera)
            .AddInstances("boxes", "boxes", "paint", transforms, 100, castShadow: false);
        var binding = Input(Hash("taa-retained-motion-ranges"u8)).Binding;
        RenderSceneFrame Frame() => builder.BuildRetainedFrame(binding, "view", shadowEnabled: false);
        var frames = new List<RenderSceneFrame> { Frame(), Frame() };
        foreach (int moved in new[] { 10, 100 })
        {
            // Move a different contiguous range on each step and hold it on the
            // next frame, which also exercises restoration of stationary rows.
            int start = moved;
            builder.SetInstanceTransforms("boxes", start, Enumerable.Range(start, moved)
                .Select(row => transforms[row] * Matrix4x4.CreateTranslation(.018f, 0, 0)).ToArray());
            frames.Add(Frame());
            frames.Add(Frame());
        }
        frames.Add(Frame().WithCamera(camera with { ViewProjection = camera.ViewProjection * Matrix4x4.CreateTranslation(.02f, 0, 0) }));

        nint window = NativeDemo.Create(0, "STATIC", "TAA retained motion verification", 0x10cf0000,
            0, 0, 320, 240, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("GPU1_PREPARATION_WINDOW_CREATE");
        const string diagnostic = "ENGINE_GPU_PROFILE_FULL_VALIDATION";
        var prior = Environment.GetEnvironmentVariable(diagnostic);
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            byte[][] Render(bool full)
            {
                Environment.SetEnvironmentVariable(diagnostic, full ? "1" : null);
                var renderer = ForwardRenderer.CreatePipeline(paths, new(1920, 1080, 1920, 1080),
                    effects with { ColorPipeline = plan }, gpuPresentation: true);
                var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
                var images = new List<byte[]>();
                try
                {
                    for (int i = 0; i < frames.Count; i++)
                    {
                        presenter.Present(frames[i], "world", captureDiagnostic: true);
                        var motion = renderer.InspectRenderMotion();
                        Check($"taa-retained-motion-{full}-{i}", motion is not null && motion.MatchedObjects == (i == 0 ? 0 : count) &&
                            motion.ReprojectionValid == (i != 0), "Motion uses the last completed pose across range and camera edits.");
                        images.Add(presenter.CaptureDiagnosticRgba());
                    }
                }
                finally { presenter.Dispose(); renderer.Dispose(); }
                Check($"taa-retained-motion-resources-{full}", renderer.Resources() is { Live: 0, AllocationBytes: 0 } &&
                    presenter.Resources() is { Live: 0, AllocationBytes: 0 }, "TAA range probe releases both owners.");
                return images.ToArray();
            }
            var optimized = Render(false);
            var exact = Render(true);
            Check("taa-retained-motion-images", optimized.Zip(exact).All(pair => pair.First.AsSpan().SequenceEqual(pair.Second)),
                "The 1% and 10% range edits, stopped rows and moving camera match full validation.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(diagnostic, prior);
            NativeDemo.Destroy(window);
        }
    }
}
