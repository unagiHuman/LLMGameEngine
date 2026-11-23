using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

sealed partial class ThreeJsExamples
{
    public void EnvironmentLight()
    {
        // Linear RGBA cube faces, in +X, -X, +Y, -Y, +Z, -Z order. Alpha is one.
        float[][] faces = [[2.5f, .32f, .14f, 1], [.06f, .35f, 2f, 1], [1.4f, 1.45f, 1.7f, 1],
            [.08f, .05f, .03f, 1], [.3f, .6f, 1.25f, 1], [.08f, .12f, .3f, 1]];
        var environment = EnvironmentLighting.Bake(new TextureCubeAsset(1, faces), 4, 16, 32);
        CaptureEnvironment("environment", environment);
    }

    private void CaptureEnvironment(string name, EnvironmentLighting environment)
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var surface = shader.MaterialSurface();
        var material = shader.BuildSurface("lit", surface with
        {
            LightingRadiance = MaterialEnvironment.Radiance(shader, surface, environment)
        });
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Sphere())
            .AddOpaqueMaterial("metal", new(.82f, .74f, .64f, 1), metallic: .85f, roughness: .25f)
            .BindMaterialProgram("metal", material.MaterialBinding("lit"))
            .AddInstance("sphere", "sphere", "metal", Matrix4x4.Identity, 1, false)
            .AddCamera("view", Camera(new(2, 1.3f, 3), Vector3.Zero, 0));
        Capture(name, Frame(scene), c =>
        {
            c.Material("lit", material);
            return Forward(c);
        });
    }

    public void Probe()
    {
        const int faceSize = 16;
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube())
            .AddOpaqueMaterial("wall", new(.95f, .3f, .12f, 1))
            .AddInstance("wall", "cube", "wall",
                Matrix4x4.CreateScale(.12f, 2, 2) * Matrix4x4.CreateTranslation(-2, 0, 0), 1, false)
            .AddCamera("view", Camera(new(2, 1, 3), Vector3.Zero, 0));
        var frame = Frame(scene);
        var options = new StaticSpecularProbeCaptureOptions("probe", Vector3.Zero, 6, faceSize,
            StaticDiffuseProbeSource.DirectAndEmissionOnly)
            { DiffuseSize = 4, SpecularSize = 8, Samples = 16, BackgroundRadiance = new(.16f, .29f, .7f) };
        var estimate = StaticProbePairBakePlanning.Estimate(options);
        var budget = new StaticProbePairBakeBudget(
            new(estimate.Probe.CaptureRadianceTensorBytes, estimate.Probe.ConvolutionIterations, estimate.Probe.SavedAssetBytes),
            new(estimate.Visibility.DepthReadbackBytes, estimate.Visibility.SavedAssetBytes), estimate.CombinedSavedBytes);

        // The source package is an opaque, direct-light Forward composition at one face's extent.
        var size = new RenderPipelineSettings(faceSize, faceSize, faceSize, faceSize);
        var effects = Effects();
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(Paths(), size, effects);
        Apply(job, session, frame, Forward, size, effects);
        var package = DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
        session.Dispose();
        Released(session.Resources());

        using var update = new DynamicProbeUpdateJob(package, frame.ToForwardFrameInput(), options, budget,
            maximumStagingPayloadBytes: 8 * 1024 * 1024);
        var slice = new DynamicProbeFrameBudget(1, 512, 512, 2);
        for (int step = 0; step < 100 && !update.Completed; step++)
        {
            var status = update.Advance(slice);
            if (status.Stage is DynamicProbeUpdateStage.Failed or DynamicProbeUpdateStage.Canceled)
                throw new InvalidOperationException($"Probe {status.Stage}: {status.FailureCode}");
        }
        var result = update.Complete();
        Released(result.CaptureTeardown);
        CaptureEnvironment("probe", result.Probe.SpecularProbe!.Environment);
    }

    public void AmbientOcclusion()
    {
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground()).AddMesh(ForwardGeometry.Cube())
            .AddOpaqueMaterial("plaster", new(.62f, .59f, .54f, 1))
            .AddInstance("ground", "ground", "plaster", Matrix4x4.Identity, 1, false)
            .AddInstance("box", "cube", "plaster", Matrix4x4.CreateScale(.65f)
                * Matrix4x4.CreateTranslation(0, .65f, 0), 2, false)
            .AddCamera("view", Camera(new(3, 2.6f, 3.6f), new(0, .3f, 0)));
        Capture("ao", Frame(scene), c => ScreenSpaceEffectsAuthoring.Build(c,
            c.Forward("geometry", "world", "view"), "screen", new(32 * 1024 * 1024)
            {
                AmbientOcclusionStrength = 1, AmbientOcclusionRadius = 1.1f,
                ReflectionStrength = 0, Temporal = false
            }).Output);
    }

    public void Bloom()
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var surface = shader.MaterialSurface() with
        {
            Emission = shader.Graph.Constant(new Vector3(8, 2.1f, .3f), ShaderSemantic.LinearColor)
        };
        var material = shader.BuildSurface("bright", surface);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Sphere())
            .AddOpaqueMaterial("bright", new(.1f, .03f, .01f, 1))
            .BindMaterialProgram("bright", material.MaterialBinding("bright"))
            .AddInstance("lamp", "sphere", "bright", Matrix4x4.CreateScale(.3f), 1, false)
            .AddCamera("view", Camera(new(0, 0, 3), Vector3.Zero));
        Capture("bloom", Frame(scene), c =>
        {
            c.Material("bright", material);
            return MultiScaleBloomAuthoring.Build(c, "bloom", Forward(c), new()
            {
                Threshold = .65f, Intensity = 1.4f, MaximumPrefilterLevel = 1
            }).Color;
        });
    }

    public void Resolution()
    {
        var settings = new RenderPipelineSettings(RenderWidth: 960, RenderHeight: 540,
            OutputWidth: 1920, OutputHeight: 1080);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Cube())
            .AddOpaqueMaterial("cube", new(.1f, .5f, .8f, 1))
            .AddInstance("cube", "cube", "cube", Matrix4x4.Identity, 1, false)
            .AddCamera("view", Camera(new(2, 2, 3), Vector3.Zero));

        foreach (var mode in Enum.GetValues<RenderSpatialUpscale>())
        {
            var effects = Effects() with
            {
                PresentationUpscale = mode, Fsr1Compute = Shader("fsr1-upscale.comp.spv"),
                NisCompute = Shader("nis-upscale.comp.spv")
            };
            using var renderer = new ForwardRenderer(Paths(), settings, effects, gpuPresentation: true);
            var image = renderer.CapturePipeline(Frame(scene).ToForwardFrameInput());
            if (image.RenderWidth != 960 || image.RenderHeight != 540 ||
                image.OutputWidth != 1920 || image.OutputHeight != 1080)
                throw new InvalidOperationException("Expected separate render and output extents.");
            if (mode == RenderSpatialUpscale.Fsr1) Save("resolution", image);
            Console.WriteLine(mode);
            renderer.Dispose();
            Released(renderer.Resources());
        }
    }
}
