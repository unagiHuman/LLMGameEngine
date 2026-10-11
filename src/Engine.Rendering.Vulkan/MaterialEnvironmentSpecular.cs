using Engine.Rendering;
namespace Engine.Rendering.Vulkan;
public static partial class MaterialEnvironment
{
    public static ShaderExpr<ShaderFloat3> SpecularRadiance(ShaderGraphBuilder graph,ShaderMaterialSurface surface,ShaderSampledCube specular,
        int specularMips,ShaderExpr<ShaderFloat> intensity,ShaderExpr<ShaderFloat> worldToEnvironmentYaw,ShaderExpr<ShaderFloat3>? sampleDirection=null)
        => MaterialEnvironmentShader.SpecularRadiance(graph,surface,specular,specularMips,intensity,worldToEnvironmentYaw,sampleDirection);
}
