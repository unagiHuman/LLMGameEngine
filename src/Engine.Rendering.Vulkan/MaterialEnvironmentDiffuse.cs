using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class MaterialEnvironment
{
    /// <summary>The diffuse component of the existing full IBL recipe. Irradiance/pi and receiver Fresnel response are applied once.</summary>
    public static ShaderExpr<ShaderFloat3> DiffuseRadiance(ShaderGraphBuilder graph, ShaderMaterialSurface surface,
        ShaderSampledCube diffuse, ShaderExpr<ShaderFloat> intensity, ShaderExpr<ShaderFloat> worldToEnvironmentYaw)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(surface);
        var source = new ShaderSourceSpan("<MaterialEnvironment.DiffuseRadiance>", Symbol: "MaterialEnvironment.DiffuseRadiance");
        EnsureFunctions(graph, source);
        var view = graph.ReuseInput<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection, source);
        var normal = graph.Call<ShaderFloat3>("environmentNormalize", source, ShaderValue.From(surface.Normal));
        var direction = graph.Call<ShaderFloat3>("environmentRotate", source, ShaderValue.From(normal), ShaderValue.From(worldToEnvironmentYaw));
        var irradiance = graph.Rgb(graph.SampleCube(diffuse, direction, graph.Constant(0f), source));
        var weight = graph.Call<ShaderFloat3>("environmentDiffuseWeight", source, ShaderValue.From(graph.Rgb(surface.BaseColor)),
            ShaderValue.From(surface.Metallic), ShaderValue.From(surface.Roughness), ShaderValue.From(graph.Saturate(graph.Dot(normal, view))));
        return graph.Scale(graph.Multiply(irradiance, weight), intensity, source);
    }
}
