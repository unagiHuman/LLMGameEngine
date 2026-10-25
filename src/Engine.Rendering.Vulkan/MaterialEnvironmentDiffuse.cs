using Engine.Rendering;
namespace Engine.Rendering.Vulkan;
public static partial class MaterialEnvironment
{
    public static ShaderExpr<ShaderFloat3> DiffuseRadiance(ShaderGraphBuilder graph,ShaderMaterialSurface surface,ShaderSampledCube diffuse,
        ShaderExpr<ShaderFloat> intensity,ShaderExpr<ShaderFloat> worldToEnvironmentYaw)
        => MaterialEnvironmentShader.DiffuseRadiance(graph,surface,diffuse,intensity,worldToEnvironmentYaw);
}
