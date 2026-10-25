namespace Engine.Rendering;

/// <summary>Shared graph-level static IBL: irradiance/pi diffuse and GGX-prefiltered specular radiance.</summary>
public static partial class MaterialEnvironmentShader
{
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
