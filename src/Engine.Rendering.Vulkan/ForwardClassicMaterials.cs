using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Classic opaque material recipes using authored Surface fields and the shared Forward light inputs.</summary>
public static class ForwardClassicMaterials
{
    public static RenderShaderDefinition Lambert(string entry, Vector3 color, Texture2DAsset? map = null,
        bool flatShading = false, ForwardDepthFogSettings? fog = null)
        => Preset(entry, ForwardClassicLighting.Lambert, color, map, flatShading, fog);

    public static RenderShaderDefinition Phong(string entry, Vector3 color, Vector3 specular, float shininess = 30,
        Texture2DAsset? map = null, bool flatShading = false, ForwardDepthFogSettings? fog = null)
        => Preset(entry, ForwardClassicLighting.Phong, color, map, flatShading, fog, specular, shininess);

    public static RenderShaderDefinition Toon(string entry, Vector3 color, Texture2DAsset? gradientMap = null,
        Texture2DAsset? map = null, bool flatShading = false, ForwardDepthFogSettings? fog = null)
        => Preset(entry, ForwardClassicLighting.Toon, color, map, flatShading, fog, gradientMap: gradientMap);

    /// <summary>Apply a classic lighting recipe to fields authored with CompileLitMaterial.</summary>
    public static RenderShaderDefinition BuildSurface(RenderShaderBuilder author, string entry, ShaderMaterialSurface surface,
        ForwardClassicLighting model, Vector3? specular = null, float shininess = 30, Texture2DAsset? gradientMap = null,
        ForwardDepthFogSettings? fog = null)
    {
        ArgumentNullException.ThrowIfNull(author);
        ArgumentNullException.ThrowIfNull(surface);
        if (!Enum.IsDefined(model)) throw new RenderContractException("MATERIAL_CLASSIC_MODEL");
        if (specular is not null && model != ForwardClassicLighting.Phong ||
            shininess != 30 && model != ForwardClassicLighting.Phong)
            throw new RenderContractException("MATERIAL_CLASSIC_PHONG_SETTINGS");
        if (gradientMap is not null && (model != ForwardClassicLighting.Toon || gradientMap.Height != 1 ||
            gradientMap.ColorSpace != TextureColorSpace.Data || gradientMap.GenerateMips ||
            !gradientMap.HasLegacySampler || gradientMap.Address != TextureAddress.Clamp))
            throw new RenderContractException("MATERIAL_CLASSIC_TOON_GRADIENT", "Supply a one-row data texture with a nearest or linear clamp sampler.");
        if (model == ForwardClassicLighting.Phong)
        {
            var color = specular ?? new Vector3(.005605f);
            if (!RenderMath.Finite(color) || Vector3.Min(color, Vector3.Zero) != Vector3.Zero ||
                Vector3.Max(color, Vector3.One) != Vector3.One || !float.IsFinite(shininess) || shininess < 0)
                throw new RenderContractException("MATERIAL_CLASSIC_PHONG_SETTINGS");
            author.Uniform(MaterialShaderAuthoring.ClassicSpecularUniform, color);
            author.Uniform(MaterialShaderAuthoring.ClassicShininessUniform, shininess);
        }
        if (gradientMap is not null) author.Texture(MaterialShaderAuthoring.ClassicGradientMap, gradientMap);
        return ForwardMaterialFog.BuildSurface(author, entry, surface with { ClassicLighting = model }, fog);
    }

    private static RenderShaderDefinition Preset(string entry, ForwardClassicLighting model, Vector3 color,
        Texture2DAsset? map, bool flat, ForwardDepthFogSettings? fog, Vector3? specular = null, float shininess = 30,
        Texture2DAsset? gradientMap = null)
    {
        var author = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = author.Graph;
        var glsl = flat ? GlslInputs.FlatMaterial(graph, graph.Constant(0f)) : GlslInputs.Material(graph, graph.Constant(0f));
        glsl.Bind("classicTint", author.Uniform("classicTint", color).Expression);
        string fragment = """
            uniform vec3 classicTint;
            void main() { materialBaseColor = classicTint; }
            """;
        if (map is not null)
        {
            glsl.BindResource("classicColorMap", author.Texture("classicColorMap", map));
            fragment = """
                uniform vec3 classicTint;
                uniform sampler2D classicColorMap;
                void main() { materialBaseColor = classicTint * texture(classicColorMap, vUv).rgb; }
                """;
        }
        var surface = glsl.CompileLitMaterial(fragment);
        return BuildSurface(author, entry, surface, model, specular, shininess, gradientMap, fog);
    }
}
