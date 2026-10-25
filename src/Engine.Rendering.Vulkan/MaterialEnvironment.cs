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
}
