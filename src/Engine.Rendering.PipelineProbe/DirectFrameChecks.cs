using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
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
            Overlay = new UiCanvas(1920, 1080).AddPanel(new(360, 110, 180, 96), new(.7f, .2f, .4f, .55f)).Build()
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
