using System.Numerics;
using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

/// <summary>Public static IBL assembly. Diffuse is irradiance/pi, specular is a GGX-prefiltered cube. World-to-environment yaw is radians.</summary>
public static partial class MaterialEnvironment
{
    public static ShaderExpr<ShaderFloat3> Radiance(RenderGBufferLightingBuilder builder,ShaderMaterialSurface surface,EnvironmentLighting environment,
        float intensity=1,float worldToEnvironmentYaw=0,string name="environment")
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(environment);
        if(!float.IsFinite(intensity)||intensity<0||!float.IsFinite(worldToEnvironmentYaw))throw new RenderContractException("ENVIRONMENT_VALUE");
        return Radiance(builder.Graph,surface,builder.Cube(name+"_diffuse",environment.DiffuseCube),builder.Cube(name+"_specular",environment.SpecularCube),
            environment.SpecularCube.MipCount,builder.Uniform(name+"_intensity",intensity).Expression,builder.Uniform(name+"_yaw",worldToEnvironmentYaw).Expression);
    }
    public static ShaderExpr<ShaderFloat3> Radiance(RenderShaderBuilder builder,ShaderMaterialSurface surface,EnvironmentLighting environment,
        float intensity=1,float worldToEnvironmentYaw=0,string name="environment")
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(environment);
        if(!float.IsFinite(intensity)||intensity<0||!float.IsFinite(worldToEnvironmentYaw))throw new RenderContractException("ENVIRONMENT_VALUE");
        return Radiance(builder.Graph,surface,builder.Cube(name+"_diffuse",environment.DiffuseCube),builder.Cube(name+"_specular",environment.SpecularCube),
            environment.SpecularCube.MipCount,builder.Uniform(name+"_intensity",intensity).Expression,builder.Uniform(name+"_yaw",worldToEnvironmentYaw).Expression);
    }
    public static ShaderExpr<ShaderFloat3> Radiance(ShaderGraphBuilder graph,ShaderMaterialSurface surface,ShaderSampledCube diffuse,ShaderSampledCube specular,
        int specularMips,ShaderExpr<ShaderFloat> intensity,ShaderExpr<ShaderFloat> worldToEnvironmentYaw)
        => MaterialEnvironmentShader.Radiance(graph,surface,diffuse,specular,specularMips,intensity,worldToEnvironmentYaw);

    /// <summary>Opt a Forward material graph into the scene environment's split-sum GGX and energy compensation.
    /// The environment must be produced by EnvironmentLighting.Cook. World-to-environment yaw is radians.</summary>
    public static ShaderExpr<ShaderFloat3> Radiance(EnvironmentCookResult cooked, RenderShaderBuilder builder, ShaderMaterialSurface surface,
        float intensity = 1, float worldToEnvironmentYaw = 0, string name = "environment")
    {
        ArgumentNullException.ThrowIfNull(cooked);
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(surface);
        var environment = cooked.Lighting;
        ArgumentNullException.ThrowIfNull(environment);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if (!environment.UsesPerceptualSpecularLod)
            throw new RenderContractException("ENVIRONMENT_FILTERED_COOK_REQUIRED", "Cook the source with EnvironmentLighting.Cook before binding multiscattered radiance.");
        if (!float.IsFinite(intensity) || intensity < 0 || !float.IsFinite(worldToEnvironmentYaw))
            throw new RenderContractException("ENVIRONMENT_VALUE");
        return MaterialEnvironmentShader.MultiscatteredRadiance(builder.Graph, surface,
            builder.Cube(name + "_diffuse", environment.DiffuseCube), builder.Cube(name + "_specular", environment.SpecularCube),
            builder.Texture(name + "_dfg", EnvironmentDfg.Lookup), environment.SpecularCube.MipCount,
            builder.Uniform(name + "_intensity", intensity).Expression, builder.Uniform(name + "_yaw", worldToEnvironmentYaw).Expression);
    }
}
