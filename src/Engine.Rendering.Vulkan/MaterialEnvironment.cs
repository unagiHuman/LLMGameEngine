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
    {
        if(specularMips is <1 or >7)throw new RenderContractException("ENVIRONMENT_MIP_COUNT");
        var source=new ShaderSourceSpan("<MaterialEnvironment.Radiance>",Symbol:"MaterialEnvironment.Radiance");
        EnsureFunctions(graph,source);
        var view=graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection,source);
        var n=graph.Call<ShaderFloat3>("environmentNormalize",source,ShaderValue.From(surface.Normal));
        var r=graph.Call<ShaderFloat3>("environmentReflect",source,ShaderValue.From(view),ShaderValue.From(surface.Normal));
        var dn=graph.Call<ShaderFloat3>("environmentRotate",source,ShaderValue.From(n),ShaderValue.From(worldToEnvironmentYaw));
        var dr=graph.Call<ShaderFloat3>("environmentRotate",source,ShaderValue.From(r),ShaderValue.From(worldToEnvironmentYaw));
        var diffuseColor=graph.Rgb(graph.SampleCube(diffuse,dn,graph.Constant(0f),source));
        var specularColor=graph.Rgb(graph.SampleCube(specular,dr,graph.Multiply(surface.Roughness,graph.Constant(specularMips-1f)),source));
        // Dot merges directions with explicit matching semantics. n and view are unit in the Forward contract.
        var nv=graph.Saturate(graph.Dot(n,view));var baseColor=graph.Rgb(surface.BaseColor);
        var diffuseWeight=graph.Call<ShaderFloat3>("environmentDiffuseWeight",source,ShaderValue.From(baseColor),ShaderValue.From(surface.Metallic),ShaderValue.From(surface.Roughness),ShaderValue.From(nv));
        var specularWeight=graph.Call<ShaderFloat3>("environmentSpecularWeight",source,ShaderValue.From(baseColor),ShaderValue.From(surface.Metallic),ShaderValue.From(surface.Roughness),ShaderValue.From(nv));
        return graph.Scale(graph.Add(graph.Multiply(diffuseColor,diffuseWeight),graph.Multiply(specularColor,specularWeight)),intensity,source);
    }
}
