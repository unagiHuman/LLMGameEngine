using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Opt an authored Forward material into fog after lighting and before its alpha blend.</summary>
public static class ForwardMaterialFog
{
    /// <summary>The named Forward PBR surface using the draw's base image, tint, metallic and roughness.</summary>
    public static RenderShaderDefinition Standard(string entry, ForwardDepthFogSettings? fog, bool flatShading = false)
    {
        var author = new RenderShaderBuilder(RenderShaderKind.Material);
        var surface = author.MaterialSurface() with { GlslLit = true };
        if (flatShading)
            surface = surface with { Normal = author.Graph.ReuseInput<ShaderFloat3>(MaterialShaderAuthoring.FlatNormalInput, ShaderSemantic.WorldNormal) };
        return BuildSurface(author, entry, surface, fog);
    }

    public static RenderShaderDefinition BuildSurface(RenderShaderBuilder author, string entry, ShaderMaterialSurface surface,
        ForwardDepthFogSettings? fog, bool premultiplied = false)
    {
        ArgumentNullException.ThrowIfNull(author);
        ArgumentNullException.ThrowIfNull(surface);
        if (fog is not null)
        {
            fog.Validate();
            author.Uniform(MaterialShaderAuthoring.OutputFogColor, fog.ColorLinear);
            author.Uniform(MaterialShaderAuthoring.OutputFogSettings, fog.Mode == ForwardDepthFogMode.Range
                ? new Vector4(0, fog.Near, fog.Far, 0)
                : new Vector4(1, 0, 1, fog.Density));
            entry += MaterialShaderAuthoring.OutputFogSuffix;
        }
        return premultiplied ? author.BuildPremultipliedSurface(entry, surface) : author.BuildSurface(entry, surface);
    }
}
