using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int DirectSceneInputRun(string root, string shaders, string output)
    {
        string S(string file) => Path.Combine(shaders, file);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
            { OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
        using var cooker = new ShaderDevelopmentCooker(root, output);
        var graph = new ShaderGraphBuilder();
        var rgba = GlslInputs.Post(graph).CompilePost("""
            uniform sampler2D iChannel0;
            uniform sampler2D opaqueViewDepth;
            void mainImage(out vec4 c, in vec2 p) {
                vec3 rgb = texture(iChannel0, vUv + vec2(0.0003, -0.001)).rgb;
                c = vec4(rgb * (0.8 + 0.2 * min(texture(opaqueViewDepth, vUv).r, 1.0)), 1.0);
            }
            """, "display-image.glsl");
        var post = cooker.Cook(graph.Build("displaySceneInput", GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb)),
            RenderShaderKind.Color).Package;
        var plan = AuthorShaderComposition.BuildPostPlan(post, cooker, new(), targets => new(targets.SceneColor));
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"))
            { ColorPipeline = plan, UpscaleBeforeDisplay = true, PresentationUpscale = RenderSpatialUpscale.Bilinear };
        // Partial work groups and non-integral source coordinates on both axes.
        var settings = new RenderPipelineSettings(640, 362, 966, 546, Fxaa: true);
        var input = Input(Hash("display-scene"u8)) with
        {
            Ui = [],
            Overlay = new UiCanvas(966, 546).AddPanel(new(4, 22, 80, 60), new(.7f, .2f, .4f, .55f)).Build()
        };
        nint window = NativeDemo.Create(0, "STATIC", "Display input verification", 0x10cf0000,
            0, 0, 966, 546, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("DIRECT_FRAME_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            using var renderer = ForwardRenderer.CreateWindowPipeline(paths, settings, effects);
            using var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
            var passes = presenter.PresentWithTimings(input).Passes.Select(p => p.PassId).ToArray();
            Check("display-image-input", passes.Contains("user-post") && passes.Contains("display-fxaa") &&
                !passes.Any(p => p is "extract-pass" or "display-hdr-upscale-pass"), string.Join(", ", passes));
            presenter.Present(input, captureDiagnostic: true);
            byte[] pixels = presenter.CaptureDiagnosticRgba();
            var tensor = renderer.ReadPipelineTensor("display-upscaled-hdr");
            var full = renderer.CapturePipeline(input);
            Check("display-image-tensor", tensor.AsSpan().SequenceEqual(renderer.ReadPipelineTensor("display-upscaled-hdr")),
                "Deferred display tensor matches explicit reconstruction.");
            int maximum = pixels.Zip(full.ColorRgba, (a, b) => Math.Abs(a - b)).Max();
            Check("display-image-fxaa", pixels.Length == full.ColorRgba.Length && maximum <= 2, $"max={maximum}");
            presenter.Present(input, captureDiagnostic: true);
            Check("display-image-resume", pixels.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
                "Diagnostic capture preserves the next image.");
            var rectangles = input with { Ui = [new(.2f, .3f, .4f, .2f, new(.3f, .4f, .1f, 1))] };
            presenter.Present(rectangles, captureDiagnostic: true);
            var fallback = presenter.CaptureDiagnosticRgba();
            var rectangleCapture = renderer.CapturePipeline(rectangles).ColorRgba;
            Check("display-image-rectangles", fallback.AsSpan().SequenceEqual(rectangleCapture),
                "Legacy rectangles keep the full output path with the authored post and overlay.");
            presenter.Dispose();
            renderer.Dispose();
            var consumer = presenter.Resources();
            Check("display-image-release", renderer.Resources() is { Live: 0, AllocationBytes: 0 } &&
                consumer is { Live: 0, AllocationBytes: 0 } && consumer.NtHandlesOpened == consumer.NtHandlesClosed,
                "Released all display resources.");
            foreach (var check in Checks) Console.WriteLine(check);
            return 0;
        }
        finally { NativeDemo.Destroy(window); }
    }

    private static int DirectFrameRun(string shaders)
    {
        string S(string file) => Path.Combine(shaders, file);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
            { OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
        var input = Input(Hash("direct-frame"u8)) with
        {
            Ui = [new(.151f, .103f, .313f, .54f, new(.27f, .4f, .31f, 1)),
                new(.25f, .32f, .19f, .21f, new(.68f, .125f, .56f, 1))],
            // An engine panel, an HTML one that covers a part of a solid one, and an engine one again: two ways of blending in one overlay.
            Overlay = UiLayer.Compose(new UiCanvas(1920, 1080).AddPanel(new(360, 110, 180, 96), new(.7f, .2f, .4f, .55f)).AddPanel(new(100, 900, 90, 60), new(.7f, .2f, .4f, 1)).Build(),
                new UiCanvas(1920, 1080) { Browser = true }.AddPanel(new(130, 900, 60, 60), new(0, .5f, 0, .5f)).Build(),
                new UiCanvas(1920, 1080).AddPanel(new(160, 900, 30, 60), new(0, .5f, 0, .5f)).Build())
        };
        nint window = NativeDemo.Create(0, "STATIC", "Direct frame verification", 0x10cf0000,
            0, 0, 960, 540, 0, 0, NativeDemo.Module(null), 0);
        if (window == 0) throw new InvalidOperationException("DIRECT_FRAME_WINDOW_CREATE");
        try
        {
            NativeDemo.Show(window, 5);
            NativeDemo.Update(window);
            foreach (bool scaled in new[] { false, true })
            {
                string id = scaled ? "scaled" : "native";
                var settings = new RenderPipelineSettings(scaled ? 1280 : 1920, scaled ? 720 : 1080, 1920, 1080,
                    Bloom: true, BloomThreshold: .1f, Exposure: 1.2f, Contrast: .96f, Saturation: .84f, Fxaa: scaled);
                var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"))
                    { PresentationUpscale = scaled ? RenderSpatialUpscale.Bilinear : null };
                using var renderer = ForwardRenderer.CreateWindowPipeline(paths, settings, effects);
                using var presenter = renderer.CreateWindowPresenter(window, RenderPresentMode.Immediate);
                var passes = presenter.PresentWithTimings(input).Passes.Select(p => p.PassId).ToArray();
                Check(id + "-presentation", passes.Contains("display-fragment") &&
                    passes.Contains("display-scale") == scaled && passes.Contains("display-fxaa") == scaled &&
                    !passes.Any(p => p is "extract-pass" or "ui-pack-pass" or "output-copy-pass"), string.Join(", ", passes));
                presenter.Present(input, captureDiagnostic: true);
                var visible = presenter.CaptureDiagnosticRgba();
                var tensor = renderer.ReadPipelineTensor("extracted");
                var full = renderer.CapturePipeline(input);
                Check(id + "-capture", full.Graph.Passes.Any(p => p.Id == "extract-pass") &&
                    full.Graph.Passes.Any(p => p.Id == "readback-pass") &&
                    tensor.AsSpan().SequenceEqual(renderer.ReadPipelineTensor("extracted")),
                    "Readback of the last displayed color and explicit extraction agree.");
                byte[] At(int x) => visible.AsSpan((930 * 1920 + x) * 4, 3).ToArray();
                static double Light(double v) => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
                byte[] solid = At(115), html = At(145), both = At(175); double[] green = [0, .5, 0];
                Check(id + "-html-blend", Enumerable.Range(0, 3).All(c => Math.Abs(html[c] - (solid[c] * .5 + green[c] * 127.5)) <= 1) &&
                    Enumerable.Range(0, 3).All(c => Math.Abs(Light(both[c] / 255.0) - (Light(html[c] / 255.0) * .5 + green[c] * .5)) < .01),
                    $"HTML quads blend stored values, engine quads light: {string.Join(',', solid)} {string.Join(',', html)} {string.Join(',', both)}");
                int maximum = 0, changed = 0;
                for (int i = 0; i < visible.Length; i += 4)
                {
                    int difference = 0;
                    for (int c = 0; c < 4; c++)
                        difference = Math.Max(difference, Math.Abs(visible[i + c] - full.ColorRgba[i + c]));
                    if (difference > 0) changed++;
                    maximum = Math.Max(maximum, difference);
                }
                Console.WriteLine($"{id}: max={maximum} pixels={changed}");
                Check(id + "-color", visible.Length == full.ColorRgba.Length && maximum <= 2,
                    "Bloom, tone, legacy rectangle coverage and translucent overlay agree.");
                presenter.Present(input, captureDiagnostic: true);
                Check(id + "-resume", visible.AsSpan().SequenceEqual(presenter.CaptureDiagnosticRgba()),
                    "The frame after a diagnostic capture uses the same presentation pixels.");
                presenter.Dispose();
                renderer.Dispose();
                var consumer = presenter.Resources();
                Check(id + "-release", renderer.Resources() is { Live: 0, AllocationBytes: 0 } &&
                    consumer is { Live: 0, AllocationBytes: 0 } && consumer.NtHandlesOpened == consumer.NtHandlesClosed,
                    "All shared handles and resources were reclaimed.");
            }
            foreach (var check in Checks) Console.WriteLine(check);
            return 0;
        }
        finally { NativeDemo.Destroy(window); }
    }
}
