using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Unlit Forward material presets built through the public GLSL and Surface authoring APIs.</summary>
public static class ForwardUnlitMaterials
{
    public static RenderShaderDefinition Basic(string entry, Vector3 color, Texture2DAsset? map = null,
        ForwardDepthFogSettings? fog = null)
        => Build(entry, color, map, fog, false, """
            vec3 shade(vec3 baseColor, vec2 uv) { return baseColor; }
            """);

    public static RenderShaderDefinition Normal(string entry, bool flatShading = false)
        => Build(entry, Vector3.One, null, null, flatShading, """
            vec3 shade(vec3 normalInView) { return normalize(normalInView) * 0.5 + 0.5; }
            """, "shade(vMaterialViewNormal)");

    /// <summary>BasicDepthPacking's grayscale view of normalized device depth.</summary>
    public static RenderShaderDefinition Depth(string entry)
        => Build(entry, Vector3.One, null, null, false, """
            vec3 shade(float deviceDepth) { return vec3(1.0 - deviceDepth); }
            """, "shade(vMaterialDeviceDepth)");

    public static RenderShaderDefinition Matcap(string entry, Vector3 color, Texture2DAsset? matcap = null,
        Texture2DAsset? map = null, bool flatShading = false, ForwardDepthFogSettings? fog = null)
        => Build(entry, color, map, fog, flatShading, """
            vec2 matcapUv(vec3 n, vec3 viewDirection)
            {
                vec3 view = normalize(viewDirection);
                vec3 x = normalize(vec3(view.z, 0.0, -view.x));
                vec3 y = cross(view, x);
                return vec2(dot(x, n), dot(y, n)) * 0.495 + 0.5;
            }
            """,
            matcap is null
                ? "baseColor * mix(0.2, 0.8, matcapUv(normalize(vMaterialViewNormal), vMaterialViewDirection).y)"
                : "baseColor * texture(matcapMap, matcapUv(normalize(vMaterialViewNormal), vMaterialViewDirection)).rgb",
            matcap);

    private static RenderShaderDefinition Build(string entry, Vector3 color, Texture2DAsset? map,
        ForwardDepthFogSettings? fog, bool flat, string functions, string shade = "shade(baseColor, vUv)",
        Texture2DAsset? matcap = null)
    {
        var author = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = author.Graph;
        var glsl = flat ? GlslInputs.FlatMaterial(graph, graph.Constant(0f)) : GlslInputs.Material(graph, graph.Constant(0f));
        string declarations = "";
        string baseColor = "vec3(1.0)";
        if (shade.Contains("baseColor", StringComparison.Ordinal))
        {
            glsl.Bind("materialTint", author.Uniform("materialTint", color).Expression);
            declarations += "uniform vec3 materialTint;\n";
            baseColor = "materialTint";
        }
        if (map is not null)
        {
            glsl.BindResource("baseColorMap", author.Texture("baseColorMap", map));
            declarations += "uniform sampler2D baseColorMap;\n";
            baseColor += " * texture(baseColorMap, vUv).rgb";
        }
        if (matcap is not null)
        {
            glsl.BindResource("matcapMap", author.Texture("matcapMap", matcap));
            declarations += "uniform sampler2D matcapMap;\n";
        }
        string fogExpression = "lit";
        if (fog is not null)
        {
            fog.Validate();
            glsl.Bind("fogColor", author.Uniform("fogColor", fog.ColorLinear).Expression);
            declarations += "uniform vec3 fogColor;\n";
            functions += "\n" + GlslMaterialFog.Functions;
            if (fog.Mode == ForwardDepthFogMode.Range)
            {
                glsl.Bind("fogNear", author.Uniform("fogNear", fog.Near).Expression);
                glsl.Bind("fogFar", author.Uniform("fogFar", fog.Far).Expression);
                declarations += "uniform float fogNear;\nuniform float fogFar;\n";
                fogExpression = "applyRangeFog(lit, fogColor, vMaterialViewDepth, fogNear, fogFar)";
            }
            else
            {
                glsl.Bind("fogDensity", author.Uniform("fogDensity", fog.Density).Expression);
                declarations += "uniform float fogDensity;\n";
                fogExpression = "applyExponentialSquaredFog(lit, fogColor, vMaterialViewDepth, fogDensity)";
            }
        }
        string fragment = declarations + functions + $$"""

            void main()
            {
                vec3 baseColor = {{baseColor}};
                vec3 lit = {{shade}};
                gl_FragColor = vec4({{fogExpression}}, 1.0);
            }
            """;
        return author.BuildSurface(entry, GlslOutputs.Material(graph, glsl.CompileMaterial(fragment)));
    }
}
