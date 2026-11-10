using Engine.Rendering;
using Engine.Rendering.Vulkan;
using System.Numerics;
using System;
using Engine.Gameplay;

namespace SdkExamples;

/// <summary>Public-API composition pieces, not a standalone beach or a complete scene.</summary>
public static class CoastalWaterParts
{
    public static OceanFftDefinition CreateOcean() => OceanFftAuthoring.Build(new OceanFftSettings());

    public static OceanFftComposition AddOcean(RenderAuthoringComposer composer, OceanFftDefinition ocean,
        string meshId) => ocean.Compose(composer, "ocean", meshId);

    // The two wavelength windows are resolved by the 33x33 grid and do not overlap.
    public static OceanCascadeDefinition CreateCascade()
    {
        var grid = new OceanGridDefinition(33, 33, new(6, 5), Vector3.Zero);
        var swell = OceanFftAuthoring.Build(new() { Resolution = 64, Size = new(12, 10), MaximumAmplitude = .25f,
            MinimumWavelength = 2, Choppiness = .3f, Seed = 7 });
        var detail = OceanFftAuthoring.Build(new() { Resolution = 64, Size = new(6, 5), MaximumAmplitude = .05f,
            MinimumWavelength = .375f, MaximumWavelength = 2, Choppiness = .2f, Seed = 17 });
        return OceanCascadeAuthoring.Build(grid, [new(swell), new(detail, LodStartDistance: 1.5f, LodEndDistance: 3)], 8 * 1024 * 1024);
    }

    // This source is valid for the default non-choppy FFT. Keep the field aligned to its FFT period.
    public static WaterFoamComposition AddFoam(RenderAuthoringComposer composer, OceanFftComposition ocean)
    {
        var settings = ocean.Recipe.Settings;
        if (settings.Choppiness != 0) throw new ArgumentException("SlopeSource requires the height-and-slopes FFT layout.");
        var origin = settings.Origin - new Vector3(settings.Size.X / 2, 0, settings.Size.Y / 2);
        return WaterFoamAuthoring.Build(composer, "foam",
            (shader, uv, world) => WaterFoamAuthoring.SlopeSource(shader, ocean.SpatialBuffer, uv),
            new WaterFoamOptions { Resolution = 16, Size = settings.Size, Origin = origin, Boundary = WaterFoamBoundary.Repeat });
    }

    public static WaterSurfaceComposition AddSurface(RenderAuthoringComposer composer,
        IRenderScreenOutputs view, RenderDeferredLayerOutputs withoutWater, WaterFoamComposition foam) =>
        WaterSurfaceAuthoring.Build(composer, view, withoutWater, "water", foam);

    // One same-view donor excludes object 1, the water. Caustics, runup and film remain unconnected.
    public static RenderColor Compose(RenderAuthoringComposer composer, OceanFftDefinition ocean)
    {
        composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        var waves = AddOcean(composer, ocean, "water-mesh");
        var foam = AddFoam(composer, waves);
        RenderGBufferLightingDefinition Lighting(string id)
        {
            var light = new RenderGBufferLightingBuilder(RenderGBufferLayout.StandardHalf);
            light.SetLighting(new RenderLighting([RenderLight.Directional("sun", Vector3.Normalize(new Vector3(-.3f, 1, .4f)), new Vector3(1, .95f, .8f), 2)]));
            return light.BuildRadiance(id, MaterialLighting.Direct(light.Graph, light.Surface));
        }
        var view = composer.Deferred("geometry", "world", "view", Lighting("mainLight"),
            memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("without-water", RenderSceneSelection.Exclude(1), Lighting("donorLight"))]);
        var donor = view.Layers["without-water"];
        var hits = composer.Resources.StorageBuffer("reflection-hits", RenderBufferExtent.Render);
        var trace = composer.CreateShaderBuilder(RenderShaderKind.Compute, "reflection-hits"); var g = trace.Graph;
        var uv = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var waterDepth = g.SampleDepth(trace.Depth("coastalDepth", view.Depth), uv);
        var donorDepth = g.SampleDepth(trace.Depth("coastalDonorDepth", donor.Depth), uv);
        var waterNormal = g.SampleNormal(trace.Normal("coastalNormal", view.Normal), uv);
        var traceNormal = g.Select(g.Less(waterDepth, donorDepth), waterNormal, g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        var hit = WaterSceneReflectionAuthoring.Trace(trace, view, donor, traceNormal, g.Constant(.14f));
        composer.Compute("reflection-hits", hits, trace.Build("coastalReflectionHit", ScreenReflectionHitRecord.Encode(g, hit)));
        var blend = composer.CreateShaderBuilder(RenderShaderKind.Color, "reflection"); var bg = blend.Graph;
        var decoded = ScreenReflectionHitRecord.Decode(bg, blend.Buffer("coastalHits", hits, TextureFilter.Nearest),
            blend.Color("coastalDonor", donor.Color, TextureFilter.Nearest), bg.Input<ShaderFloat2>("uv"));
        var reflected = WaterSceneReflectionAuthoring.BlendIncident(blend, decoded,
            bg.Constant(new Vector3(.2f, .35f, .5f), ShaderSemantic.LinearColor));
        var reflection = composer.Color("reflection", view.Color, blend.Build("coastalIncident", bg.Compose(reflected.Radiance, bg.Constant(1f))));
        return WaterSurfaceAuthoring.Build(composer, view, donor, "water", foam, reflection: reflection).Color;
    }

    public static RenderSceneFrame Scene(OceanFftDefinition ocean, bool near)
    {
        Vector3 eye = near ? new(1.3f, 1.2f, 3.6f) : new(4, 5, 8);
        var camera = ForwardCamera.Create(eye, Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 1, .1f, 50); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * projection };
        var binding = new ForwardBinding("coastal-parts", GameFormat.Hash("coastal-build"), "{}", GameFormat.Hash("{}"), GameFormat.Hash("coastal-assets"), 0, 1, 1);
        return new RenderSceneBuilder().AddMesh(ocean.CreateGeometry("water-mesh")).AddMesh(ForwardGeometry.Cube("sand-mesh"))
            .AddOpaqueMaterial("water-material", new(.025f, .09f, .14f, 1), 0, .1f)
            .AddOpaqueMaterial("sand-material", new(.65f, .5f, .28f, 1), 0, .8f)
            .AddInstance("water", "water-mesh", "water-material", Matrix4x4.Identity, 1, false)
            .AddInstance("sand", "sand-mesh", "sand-material", Matrix4x4.CreateScale(8, .3f, 7) * Matrix4x4.CreateRotationZ(.12f) * Matrix4x4.CreateTranslation(0, -.4f, 0), 2, false)
            .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false, instanced: false);
    }
}
