using System.Numerics;
using System.Diagnostics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>
/// Game-side AUREOLE rendering recipe. All shading, resources and passes use the public
/// authoring contracts; the renderer does not identify this scene or select special shaders.
/// </summary>
internal static class GraphicsShowcasePipeline
{
    internal const string MaterialProgramId = "showcaseSurface";
    internal const string EmissionUniform = "glowRadiance";
    internal const long StorageBudget = 256L * 1024 * 1024;

    /// <summary>
    /// One reusable opaque surface. Base color, metallic and roughness are ordinary Scene
    /// material values. Each material owns its linear HDR emission in its program binding.
    /// </summary>
    internal static RenderShaderDefinition Surface()
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var surface = shader.MaterialSurface();
        var emission = shader.Uniform(EmissionUniform, Vector3.Zero, ShaderSemantic.LinearColor);
        return shader.BuildSurface("aureoleSurface", surface with { Emission = emission.Expression });
    }

    internal static MaterialProgramBinding MaterialBinding(Vector3 emission)
        => new(MaterialProgramId, new Dictionary<string, float[]>(StringComparer.Ordinal)
        {
            [EmissionUniform] = [emission.X, emission.Y, emission.Z]
        });

    /// <summary>
    /// Deferred surface + three PCF cascades + direct lights and static GGX environment;
    /// explicit current-frame AO/SSR, background sky, height fog. WindowsDeferred adds
    /// Bloom, Tone and FXAA, reaching sixteen author passes without changing any budget.
    /// The caller deliberately chooses spatial-only effects to leave room for fog and sky.
    /// </summary>
    internal static RenderColor Compose(RenderAuthoringComposer composer, ForwardCamera camera,
        RenderLighting lights, TextureCubeAsset environment, Action<double>? environmentBakeTiming = null)
    {
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(lights);
        ArgumentNullException.ThrowIfNull(environment);

        composer.Material(MaterialProgramId, Surface());
        var sun = lights.Lights.Single(light => light.Type == RenderLightType.Directional && light.CastShadow);
        var fitted = RenderShadowCascadeFitting.Fit("aureoleSun", "world", sun, camera,
            .1f, [14f, 32f, 64f], [1024, 1024, 1024],
            casterDepthPadding: 18f, blendFraction: .15f, depthBias: .0006f, pcfRadius: 1);
        var shadow = composer.DirectionalCascades(fitted.Id, "world", sun, camera,
            fitted.Cascades, fitted.BlendFraction);

        // This is a creation-time environment convolution, not a Scene-captured GI probe.
        // The author-provided procedural HDR sky remains an explicit immutable input.
        var bakeClock = Stopwatch.StartNew();
        var bakedEnvironment = EnvironmentLighting.Bake(environment, diffuseSize: 4,
            specularSize: 16, samples: 64);
        environmentBakeTiming?.Invoke(bakeClock.Elapsed.TotalMilliseconds);
        var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        lighting.SetLighting(lights);
        var direct = MaterialLighting.Direct(lighting.Graph, lighting.Surface,
            lighting.Shadow("sunDepth", shadow));
        var indirect = MaterialEnvironment.Radiance(lighting, lighting.Surface, bakedEnvironment,
            intensity: .85f, name: "aureoleEnvironment");
        var radiance = lighting.Graph.Add(direct, indirect);
        var source = composer.Deferred("geometry", "world", "view",
            lighting.BuildRadiance("aureoleLighting", radiance), StorageBudget);

        var screen = ScreenSpaceEffectsAuthoring.Build(composer, source, "screen",
            new ScreenSpaceEffectsOptions(StorageBudget)
            {
                Temporal = false,
                HierarchyLevels = 3,
                AmbientOcclusionSamples = 16,
                ReflectionSteps = 16,
                ReflectionRefinementSteps = 4,
                AmbientOcclusionRadius = 1.25f,
                AmbientOcclusionBias = .035f,
                AmbientOcclusionStrength = .65f,
                ReflectionMaxDistance = 14f,
                ReflectionThickness = .16f,
                ReflectionMaxRoughness = .56f,
                ReflectionStrength = .45f,
                SpatialDepthTolerance = .12f,
                SpatialNormalCosine = .86f
            });

        var sky = Sky(composer, source, screen.Output, sun.DirectionToLight);
        var fog = VolumeFogAuthoring.Build(composer, source, sky, "atmosphere",
            new VolumeFogOptions { Steps = 16, MaxDistance = 64f }, shader =>
            {
                var density = shader.Uniform("heightDensity", .012f);
                var height = shader.Uniform("heightBase", .6f);
                var falloff = shader.Uniform("heightFalloff", .40f);
                var haze = shader.Uniform("hazeRadiance", new Vector3(.20f, .16f, .22f));
                var linearHaze = VolumeFogShader.LinearRadiance(shader.Graph, haze.Expression);
                return point => new ShaderVolumeFogSample(
                    VolumeFogShader.HeightExtinction(shader.Graph, point.WorldPosition,
                        density.Expression, height.Expression, falloff.Expression), linearHaze);
            });
        return fog.Output;
    }

    private static RenderColor Sky(RenderAuthoringComposer composer, RenderDeferredOutputs source,
        RenderColor input, Vector3 directionToSun)
    {
        var shader = new RenderShaderBuilder();
        var g = shader.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = g.SampleDepth(shader.Depth("skyDepth", source.Depth), uv);
        // A finite point on the near plane gives a stable eye-to-pixel ray even on clear depth.
        var near = RenderViewShader.Reconstruct(g, uv, g.Constant(0f));
        var ray = RenderViewShader.IncidentDirection(g, near.WorldPosition);
        var vertical = g.Dot(ray, g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection));
        var blend = g.Saturate(g.Scale(g.Add(vertical, g.Constant(.35f)), g.Constant(1.6f)));
        var horizon = g.Constant(new Vector3(.28f, .085f, .07f), ShaderSemantic.LinearColor);
        var zenith = g.Constant(new Vector3(.004f, .012f, .040f), ShaderSemantic.LinearColor);
        var gradient = g.Lerp(horizon, zenith, blend);
        var alignment = g.Max(g.Dot(ray, g.Constant(directionToSun,
            ShaderSemantic.WorldDirection)), g.Constant(0f));
        var disc = g.Pow(alignment, g.Constant(1536f));
        var halo = g.Pow(alignment, g.Constant(12f));
        var sun = g.Scale(g.Constant(new Vector3(8f, 3.5f, 1.3f), ShaderSemantic.LinearColor), disc);
        var glow = g.Scale(g.Constant(new Vector3(.23f, .075f, .02f), ShaderSemantic.LinearColor), halo);
        var background = g.Compose(g.Add(gradient, g.Add(sun, glow)), g.Constant(1f));
        var output = g.Select(g.Less(depth, g.Constant(.999999f)), color, background);
        return composer.Color("sunset-sky", input, shader.Build("aureoleSky", output));
    }
}
