using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    /// <summary>Identify a GLSL vertex attribute as an instance stream. Declare it in the source with attribute or in.</summary>
    public void BindInstanceAttribute<T>(string name) where T : struct
        => BindDeferred(name, () => graph.InstanceAttribute<T>(name));

    private sealed partial class Lower
    {
        private Data ReadVertexAttribute(Declaration declaration)
        {
            var name = declaration.Identifier.Text;
            var type = declaration.Type.Text;
            var source = declaration.Identifier.Span;
            if (name == "color")
            {
                var rgba = graph.VertexColor();
                if (type == "vec4") return new(type, ShaderGlslArithmetic.From(rgba));
                if (type == "vec3") return new(type, ShaderGlslArithmetic.From(graph.Rgb(rgba)));
                throw TypeError(source, "The vertex color is vec3 or vec4.", type);
            }
            var value = type switch
            {
                "float" => ShaderGlslArithmetic.From(graph.VertexAttribute<ShaderFloat>(name)),
                "vec2" => ShaderGlslArithmetic.From(graph.VertexAttribute<ShaderFloat2>(name)),
                "vec3" => ShaderGlslArithmetic.From(graph.VertexAttribute<ShaderFloat3>(name)),
                "vec4" => ShaderGlslArithmetic.From(graph.VertexAttribute<ShaderFloat4>(name)),
                _ => throw TypeError(source, "Attributes are float, vec2, vec3 or vec4.", type)
            };
            return new(type, value);
        }
    }
}
