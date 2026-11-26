using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

static class PostFxGpu
{
    private static ForwardFrameInput Scene(int width, int height, Vector3 eye, int tick)
    {
        var camera = ForwardCamera.Create(eye, new(0, .7f, 0), new(3, 5, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)width / height, .1f, 100);
        projection.M22 = -projection.M22;
        camera = camera with
        {
            ViewProjection = Matrix4x4.CreateLookAt(eye, new(0, .7f, 0), Vector3.UnitY) * projection,
            Ambient = .45f, LightIntensity = 8f
        };
        var b = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube("cube"));
        b.AddOpaqueMaterial("ivory", new(.75f, .65f, .52f, 1), 0, .65f)
            .AddOpaqueMaterial("red", new(.85f, .1f, .035f, 1), .1f, .34f)
            .AddOpaqueMaterial("blue", new(.05f, .3f, .8f, 1), 0, .48f);
        void Box(string name, string material, Vector3 size, Vector3 position, uint id)
            => b.AddInstance(name, "cube", material, Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(position), id, false);
        Box("floor", "ivory", new(6, .12f, 6), new(0, -.06f, 0), 1);
        Box("back", "ivory", new(6, 3, .12f), new(0, 1.5f, -2.4f), 2);
        Box("pillar", "blue", new(.55f, 2.2f, .5f), new(-.9f, 1.1f, -.95f), 3);
        Box("tabletop", "red", new(1.7f, .1f, .95f), new(.6f, .78f, .1f), 4);
        for (int i = 0; i < 4; i++)
            Box($"leg-{i}", "red", new(.12f, .75f, .12f), new(i % 2 == 0 ? 0 : 1.2f, .375f, i < 2 ? -.25f : .45f), (uint)(5 + i));
        Box("cup", "blue", new(.28f, .4f, .28f), new(.9f + tick * .025f, 1.025f, .2f), 9);
        Box("diagonal", "blue", new(.018f, 1.3f, .025f), new(-1.2f, .65f, .8f), 10);
        const string state = "postfx";
        var binding = new ForwardBinding("postfx", new string('a', 64), state,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), new string('b', 64), tick, 1, 1);
        return b.AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false).ToForwardFrameInput();
    }

    internal static void Run(string root, string shaders, string output, string stage)
    {
        Directory.CreateDirectory(output);
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        var caps = new RenderDeviceCapabilities("postfx", "1.3", true, true, true, true, true, 8,
            128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false);
        var profile = RenderTargetProfile.WindowsForwardFxaa;
        ColorPipelinePlan Plan(Func<RenderAuthoringComposer, RenderColor> recipe, RenderTargetProfile? selected = null)
            => job.Build(recipe, selected ?? profile, caps).RequirePlan();

        var plans = new Dictionary<string, ColorPipelinePlan>();
        if (stage == "1")
        {
            foreach (var tone in new ToneMapOperator?[] { null, ToneMapOperator.AcesFilmic, ToneMapOperator.AgX, ToneMapOperator.Neutral })
                plans.Add(tone?.ToString() ?? "default", Plan(c =>
                {
                    if (tone is { } op) c.SetToneMap(op, 1f);
                    return c.Forward("geometry", "world", "view").Color;
                }));
        }
        else if (stage == "2")
        {
            plans.Add("default", Plan(c => c.Forward("geometry", "world", "view").Color));
            foreach (bool half in new[] { false, true })
            foreach (bool visibility in new[] { false, true })
                plans.Add($"ssao-{(half ? "half" : "full")}{(visibility ? "-visibility" : "")}", Plan(c =>
                    c.AmbientOcclusion("ao", c.Forward("geometry", "world", "view").Color,
                        new(HalfResolution: half, VisibilityOnly: visibility))));
        }
        else if (stage == "3")
        {
            plans.Add("fxaa", Plan(c => c.Forward("geometry", "world", "view").Color));
            plans.Add("msaa", Plan(c => c.Forward("geometry", "world", "view").Color, profile.WithMsaa(RenderMsaaSamples.Four)));
            plans.Add("taa", Plan(c => c.TemporalAntialiasing("taa", c.Forward("geometry", "world", "view").Color),
                RenderTargetProfile.WindowsForwardTaa));
            var saved = Path.Combine(output, "taa.plan.json");
            File.WriteAllText(saved, ColorPipelineJson.Write(plans["taa"]));
            var restored = ColorPipelineJson.Load(saved);
            if (ColorPipelineJson.Write(restored) != File.ReadAllText(saved))
                throw new InvalidOperationException("The saved TAA plan changed during restore.");
            plans["taa"] = restored;
        }
        else throw new ArgumentException("Unknown postfx stage.", nameof(stage));

        foreach (var (name, plan) in plans)
        {
            Capture(name, plan, 1920, 1080, false);
            if (!name.EndsWith("-visibility", StringComparison.Ordinal))
                Capture(name, plan, 1920, 1080, true);
        }

        void Capture(string name, ColorPipelinePlan plan, int width, int height, bool measure)
        {
            var settings = new RenderPipelineSettings(width, height, width, height);
            var materialPaths = plan.Inspect().Any(pass => pass.ReadsSurface)
                ? paths with { MaterialPackage = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package }
                : paths;
            var renderer = ForwardRenderer.CreatePipeline(materialPaths, settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
            try
            {
                int count = measure ? 5 : stage == "3" ? 12 : 2;
                for (int frame = 0; frame < count; frame++)
                {
                    bool moving = !measure && stage == "3" && frame >= 8;
                    int motionFrame = moving ? frame - 8 : 0;
                    var eye = frame == 1 && !measure && stage != "3" ? new Vector3(1f, 1.38f, 2.45f)
                        : new Vector3(3.5f + motionFrame * .075f, 2.7f, 4.7f);
                    var capture = renderer.CapturePipeline(Scene(width, height, eye, measure ? frame : stage == "3" ? motionFrame : frame));
                    if (!measure && (stage != "3" || frame >= 7))
                    {
                        var view = moving ? $"move{motionFrame}" : frame == 1 ? "near" : "wide";
                        var file = Path.Combine(output, $"{name}-{view}.ppm");
                        WritePpm(file, width, height, capture.ColorRgba);
                        Console.WriteLine($"{Path.GetFileName(file)} {Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))}");
                    }
                    if (measure && frame is 0 or 4)
                    {
                        double gpu = capture.PassTimings.Sum(timing => timing.GpuMilliseconds ?? 0);
                        Console.WriteLine(FormattableString.Invariant($"{name} {width}x{height} frame={frame} gpu-ms={gpu:F4} peak-bytes={renderer.Resources().PeakAllocationBytes}"));
                    }
                }
            }
            finally { renderer.Dispose(); }
            if (renderer.Resources() is not { Live: 0, AllocationBytes: 0 })
                throw new InvalidOperationException("PostFX GPU resources remain live.");
        }
    }

    private static void WritePpm(string file, int width, int height, byte[] rgba)
    {
        using var stream = File.Create(file);
        stream.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"P6\n{width} {height}\n255\n")));
        var row = new byte[width * 3];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                rgba.AsSpan((y * width + x) * 4, 3).CopyTo(row.AsSpan(x * 3, 3));
            stream.Write(row);
        }
    }
}
