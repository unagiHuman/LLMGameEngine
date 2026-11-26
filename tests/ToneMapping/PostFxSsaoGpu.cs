using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static partial class PostFxGpu
{
    private static void RunSsao(string output, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        ShaderDevelopmentCooker cooker, Func<Func<RenderAuthoringComposer, RenderColor>, ColorPipelinePlan> plan, bool timing)
    {
        const int width = 1920, height = 1080;
        var settings = new RenderPipelineSettings(width, height, width, height);
        var wide = new Vector3(3.5f, 2.7f, 4.7f);
        var near = new Vector3(1f, 1.38f, 2.45f);

        void Run(string name, ForwardAmbientOcclusionSettings? ao, Action<ForwardRenderer> capture)
        {
            var recipe = plan(c =>
            {
                var scene = c.Forward("geometry", "world", "view").Color;
                return ao is null ? scene : c.AmbientOcclusion("ao", scene, ao);
            });
            var materialPaths = recipe.Inspect().Any(pass => pass.ReadsSurface)
                ? paths with { MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package }
                : paths;
            var renderer = ForwardRenderer.CreatePipeline(materialPaths, settings, effects with { ColorPipeline = recipe },
                gpuPresentation: true);
            try { capture(renderer); }
            finally
            {
                renderer.Dispose();
                var resources = renderer.Resources();
                Console.WriteLine(FormattableString.Invariant(
                    $"{name} device={renderer.Capabilities.DeviceName} created={resources.Created} destroyed={resources.Destroyed} live={resources.Live} allocated={resources.AllocationBytes} peak={resources.PeakAllocationBytes}"));
                if (resources.Live != 0 || resources.AllocationBytes != 0 || resources.Created != resources.Destroyed)
                    throw new InvalidOperationException($"SSAO resources remain live in {name}.");
            }
        }

        if (timing)
        {
            (string Name, ForwardAmbientOcclusionSettings? Settings)[] cases =
                [("default", null), ("ssao-full", new(HalfResolution: false)), ("ssao-half", new())];
            // Start a process per setting. Measure the first renderer and a subsequent
            // renderer once each under the same conditions.
            foreach (var (name, ao) in cases.Where(c => c.Name == Environment.GetEnvironmentVariable("SSAO_TIMING_CASE")))
            for (int rendererIndex = 0; rendererIndex < 2; rendererIndex++)
            {
                int order = rendererIndex;
                Run(name, ao, renderer =>
                {
                    for (int frame = 0; frame < 5; frame++)
                    {
                        var result = renderer.CapturePipeline(Scene(width, height, wide, frame));
                        if (frame is 0 or 4)
                            Console.WriteLine(FormattableString.Invariant(
                                $"{DateTime.UtcNow:O} {name} renderer={order} frame={frame} gpu-ms={result.PassTimings.Sum(t => t.GpuMilliseconds ?? throw new InvalidOperationException("Missing GPU timestamp.")):F4}"));
                    }
                });
            }
            return;
        }

        void Views(string name, ForwardAmbientOcclusionSettings? ao, bool controls = false)
        {
            Run(name, ao, renderer =>
            {
                void Capture(string view, Vector3 eye, int tick, bool floorOnly = false)
                {
                    var result = renderer.CapturePipeline(Scene(width, height, eye, tick, floorOnly));
                    WritePpm(Path.Combine(output, $"{name}-{view}.ppm"), width, height, result.ColorRgba);
                }
                Capture("wide", wide, 0);
                Capture("near", near, 1);
                if (controls) Capture("floor", wide, 0, floorOnly: true);
                if (!controls && ao?.VisibilityOnly == true) return;
                for (int i = 0; i < 4; i++)
                    Capture($"move{i}", wide + new Vector3(i * .075f, 0, 0), i);
            });
        }

        Views("default", null);
        foreach (bool half in new[] { false, true })
        {
            string name = half ? "ssao-half" : "ssao-full";
            var ao = new ForwardAmbientOcclusionSettings(HalfResolution: half);
            Views(name, ao);
            Views(name + "-visibility", ao with { VisibilityOnly = true }, controls: true);
        }
        var diagnostic = new ForwardAmbientOcclusionSettings(HalfResolution: false, VisibilityOnly: true);
        Views("ssao-unblurred", diagnostic with { Blur = false });
        Views("ssao-tiny", diagnostic with { Radius = .001f, Bias = 0f });
        Views("ssao-no-bias", diagnostic with { Bias = 0f });
    }

    internal static void AssertSsao(string output, string? prefix)
    {
        const int width = 1920, height = 1080;
        var header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
        string[] cases = prefix is null ? ["ssao-full-visibility", "ssao-half-visibility"] : [prefix];
        var failures = new List<string>();

        foreach (string name in cases)
        {
            double Mean(string view, int x, int y, int columns, int rows)
            {
                var data = File.ReadAllBytes(Path.Combine(output, $"{name}-{view}.ppm"));
                if (data.Length != header.Length + width * height * 3 || !data.AsSpan(0, header.Length).SequenceEqual(header))
                    throw new InvalidDataException($"Unexpected SSAO capture format: {name}-{view}.");
                double sum = 0;
                for (int row = y; row < y + rows; row++)
                for (int column = x; column < x + columns; column++)
                {
                    double srgb = data[header.Length + (row * width + column) * 3] / 255.0;
                    double tone = srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
                    sum += Math.Min(1, tone / (1 - tone));
                }
                return sum / (columns * rows);
            }

            double table = Mean("near", 500, 715, 40, 12);
            double wall = Mean("wide", 1730, 656, 48, 12);
            double open = Mean("wide", 450, 892, 160, 80);
            Console.WriteLine(FormattableString.Invariant($"{name} table={table:F6} wall={wall:F6} open={open:F6}"));

            // Three.js r187 SSAOPass at radius .6 measured .287/.952/1.000.
            // Allow a quarter of reference contrast at the table and half to twice
            // reference contrast at the subtle wall-floor boundary.
            if (table is < .109 or > .466 || wall is < .904 or > .976 ||
                open < .99 || table >= open || wall >= open)
                failures.Add($"{name}: contact contrast");

            // The intentional small-radius variant uses the same contact assertions.
            if (prefix is null)
            {
                double flat = Mean("floor", 0, 0, width, height);
                Console.WriteLine(FormattableString.Invariant($"{name} flat={flat:F6}"));
                if (flat < .99) failures.Add($"{name}: flat-floor visibility");
            }
        }
        if (failures.Count != 0)
            throw new InvalidOperationException("VERIFY_forward-ssao-visibility: " + string.Join(", ", failures));
    }
}
