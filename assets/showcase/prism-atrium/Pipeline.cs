using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PrismAtrium;

/// <summary>
/// Game-side PRISM ATRIUM rendering recipe. All shading, resources and passes use the public
/// authoring contracts; the renderer does not identify this scene or select special shaders.
/// </summary>
internal static class PrismAtriumPipeline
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
    /// explicit current-frame AO/SSR, physical sky and spectral aerial perspective. WindowsDeferred adds
    /// Bloom, Tone and FXAA. The optimized recipe explicitly selects the existing Extended profile;
    /// the direct reference retains its original sixteen author passes and the same storage budget.
    /// </summary>
    internal static RenderColor Compose(RenderAuthoringComposer composer, ForwardCamera camera,
        RenderLighting lights, AtmosphereSky sky, EnvironmentLighting environment, bool optimized = true,
        bool pairTransport = true, bool imageGuides = false, bool reuseSpatialCenter = false, bool conditionalFetches = false,
        bool cloudLightingLut = false, bool cloudGroundShadow = false, bool cloudTemporal = false)
    {
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(lights);
        ArgumentNullException.ThrowIfNull(environment);
        if (cloudTemporal && !optimized) throw new RenderContractException("PRISM_CLOUD_TEMPORAL_REQUIRES_LOW_RESOLUTION");
        if (optimized) composer.Resources.UseResourceProfile(RenderResourceProfile.Extended);

        composer.Material(MaterialProgramId, Surface());
        var sun = lights.Lights.Single(light => light.Type == RenderLightType.Directional && light.CastShadow);
        // One authored medium is shared by the view transport, its retained lighting lattice and
        // the selected-Sun receiver shadow. The weather variant explicitly positions the cloud above
        // the gallery's solar ray so its direct ground shadow can be seen at this low solar elevation.
        var cloudCenter = new Vector3(0f, 60f, -175f);
        if (cloudGroundShadow)
        {
            if (sun.DirectionToLight.Y <= .0001f) throw new RenderContractException("PRISM_WEATHER_SUN_ABOVE_HORIZON_REQUIRED");
            cloudCenter = new Vector3(0f, 0f, -4.5f) + sun.DirectionToLight * (60f / sun.DirectionToLight.Y);
        }
        var cloudMedium = new VolumetricCloudParameters
        {
            LayerMinimum = cloudCenter - new Vector3(160f, 20f, 85f), LayerMaximum = cloudCenter + new Vector3(160f, 20f, 85f),
            ExtinctionPerWorldUnit = new(.0035f), SingleScatteringAlbedo = new(.92f),
            SunDirection = cloudGroundShadow ? sun.DirectionToLight : sky.Model.Parameters.SunDirection,
            SolarIrradiance = sky.Model.Parameters.SolarIrradiance, Anisotropy = .2f, Coverage = .65f, DetailFrequency = .05f
        };
        var fitted = RenderShadowCascadeFitting.Fit("aureoleSun", "world", sun, camera,
            .1f, [14f, 32f, 64f], [1024, 1024, 1024],
            casterDepthPadding: 18f, blendFraction: .15f, depthBias: .0006f, pcfRadius: 1);
        var shadow = composer.DirectionalCascades(fitted.Id, "world", sun, camera,
            fitted.Cascades, fitted.BlendFraction);

        var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        ShaderExpr<ShaderFloat3> direct;
        if (cloudGroundShadow)
            direct = CloudGroundShadowAuthoring.Build(lighting, lights, sun.Id, cloudMedium,
                steps: 8, geometryShadow: shadow).Direct;
        else
        {
            lighting.SetLighting(lights);
            direct = MaterialLighting.Direct(lighting.Graph, lighting.Surface, lighting.Shadow("sunDepth", shadow));
        }
        var indirect = MaterialEnvironment.Radiance(lighting, lighting.Surface, environment,
            intensity: 1f, name: "aureoleEnvironment");
        var radiance = lighting.Graph.Add(direct, indirect);
        var source = composer.Deferred("geometry", "world", "view",
            lighting.BuildRadiance("aureoleLighting", radiance), StorageBudget,
            guideStorage: imageGuides ? RenderDeferredGuideStorage.GBufferImage : RenderDeferredGuideStorage.Decoded);

        var screen = ScreenSpaceEffectsAuthoring.Build(composer, source, "screen",
            new ScreenSpaceEffectsOptions(StorageBudget)
            {
                Temporal = false,
                ReuseSpatialCenterFetches = reuseSpatialCenter,
                ConditionalEffectFetches = conditionalFetches,
                // Three additional low-resolution Temporal buffers plus the lighting LUT fit the
                // explicit 16-buffer profile with two Hi-Z levels in the weather variant.
                HierarchyLevels = cloudTemporal ? 2 : 3,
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

        var options = new AtmosphereGpuOptions { Steps = 16, MaxDistanceWorldUnits = 1200f, ReferenceWorldPosition = camera.Eye };
        var resolution = new VolumeTransportResolutionOptions { DownsampleLevel = 2, RelativeDepthTolerance = .05f, UseComputePair = pairTransport };
        AtmosphereGpuVisibilityFactory visibility = shader =>
        { var map = shader.Shadow("atmosphereShadow", shadow); return point => shader.Graph.ShadowVisibility(map, point); };
        RenderColor airOutput; AtmosphereLookupComposition lookup;
        if (optimized)
        {
            var atmosphere = AtmosphereLowResolutionAuthoring.Build(composer, source, screen.Output, sky.Model, "atmosphere", options,
                resolution, 128, 64, visibility);
            airOutput = atmosphere.Output; lookup = atmosphere.Lookup;
        }
        else
        {
            var atmosphere = AtmosphereGpuAuthoring.Build(composer, source, screen.Output, sky.Model, "atmosphere", options, visibility);
            airOutput = atmosphere.Output; lookup = atmosphere.Lookup;
        }
        var cloudOptions = new VolumetricCloudOptions { Steps = 8, MaxDistance = 1200f, Medium = cloudMedium };
        VolumetricCloudSolarTransmissionFactory solarTransmission = shader =>
            {
                var g = shader.Graph; var table = lookup.Bind(shader);
                var frame = new ShaderAtmosphereGpuFrame(
                    AtmosphereGpuShader.DirectionToSun(g, shader.RequireParameter<ShaderFloat3>("cloudSun").Expression),
                    g.Constant(sky.Model.Parameters.SolarIrradiance, ShaderSemantic.LinearColor),
                    g.Constant(sky.Model.Parameters.ObserverAltitudeMetres), g.Constant(camera.Eye, ShaderSemantic.WorldPosition));
                return point => AtmosphereGpuShader.SolarTransmittance(g, table, point, sky.Model, options.Lookup, frame);
            };
        VolumetricCloudWorldShadowFactory cloudShadow = shader =>
        { var map = shader.Shadow("cloudWorldShadow", shadow); return point => shader.Graph.ShadowVisibility(map, point); };
        var cloudLighting = cloudLightingLut
            ? VolumetricCloudLightingLutAuthoring.Build(composer, "weather", cloudOptions.Medium)
            : null;
        return optimized
            ? VolumetricCloudLowResolutionAuthoring.Build(composer, source, airOutput, "weather", cloudOptions, resolution,
                solarTransmission: solarTransmission, worldShadow: cloudShadow, lightingLut: cloudLighting,
                temporal: cloudTemporal ? new CloudTemporalOptions { Diagnostics = false } : null).Output
            : VolumetricCloudAuthoring.Build(composer, source, airOutput, "weather", cloudOptions,
                solarTransmission: solarTransmission, worldShadow: cloudShadow, lightingLut: cloudLighting).Output;
    }
}
