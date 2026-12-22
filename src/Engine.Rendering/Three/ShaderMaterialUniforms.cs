using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public partial class ShaderMaterial
    {
        // Keep the engine's generated inputs and an author's equally named uniform
        // distinct, while preserving the stored names of ordinary uniforms.
        private static string UniformBinding(string name)
            => name is "glslTime" or "glslResolution" or MaterialShaderAuthoring.FrontFacingInput ||
                MaterialShaderAuthoring.IsSurfaceWrapperName(name)
                ? "engineThreeAuthor_" + name : name;

        private static ThreeUniformValue FiniteUniform(string name, ShaderValueType type, N.Vector4 value)
            => RenderMath.Finite(value) ? new(type, value)
                : throw new RenderContractException("THREE_SHADER_UNIFORM_VALUE", $"ShaderMaterial.uniforms['{name}'].value must be finite.");

        private sealed record UniformArray(string Name, Type ElementType, int Length)
        {
            // JavaScript has one array: numbers may arrive as float[], double[] or a list, and a vec3[] as vectors or colors.
            private static Type? ElementOf(object? value) => value switch
            {
                float[] or double[] or List<float> or List<double> => typeof(float),
                Vector2[] or List<Vector2> => typeof(Vector2),
                Vector3[] or List<Vector3> or Color[] or List<Color> => typeof(Vector3),
                Vector4[] or List<Vector4> => typeof(Vector4),
                Matrix4[] or List<Matrix4> => typeof(Matrix4),
                _ => null
            };

            internal static UniformArray Capture(string name, System.Collections.IList array)
            {
                if (ElementOf(array) is not { } element)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                        $"ShaderMaterial.uniforms['{name}'].value requires an array or List of numbers, Vector2, Vector3, Color, Vector4 or Matrix4.");
                int maximum = ShaderGlslSyntax.MaximumUniformArrayLength(element == typeof(Matrix4) ? "mat4" : "vec4");
                if (array.Count < 1 || array.Count > maximum)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_ARRAY_LENGTH",
                        $"ShaderMaterial.uniforms['{name}'].value has {array.Count} elements. Use between 1 and {maximum} " +
                        $"({ShaderGlslSyntax.MaximumUniformArraySlots} 16-byte uniform slots; a Matrix4 uses 4).")
                    { Hint = "Split the array, or store larger tables in a DataTexture and read them with texture2D or texelFetch." };
                return new(name, element, array.Count);
            }

            // The layout is immutable. Keep names only, never the caller's array or its values.
            private readonly string[] labels = Enumerable.Range(0, Length)
                .Select(i => FormattableString.Invariant($"{Name}[{i}]")).ToArray();
            private readonly string[] bindings = ElementType == typeof(Matrix4)
                ? Enumerable.Range(0, Length * 4).Select(k => FormattableString.Invariant($"engineThreeArray{k / 4}_{k % 4}_{Name}")).ToArray()
                : Enumerable.Range(0, Length).Select(i => FormattableString.Invariant($"engineThreeArray{i}_{Name}")).ToArray();

            private string Element(int i) => bindings[i];
            private string Column(int i, int j) => bindings[i * 4 + j];

            internal void Bind(ShaderGraphBuilder graph, ShaderGlslCompiler glsl)
            {
                var indices = Enumerable.Range(0, Length);
                if (ElementType == typeof(float))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat>(Element(i))).ToArray());
                else if (ElementType == typeof(Vector2))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat2>(Element(i))).ToArray());
                else if (ElementType == typeof(Vector3))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat3>(Element(i))).ToArray());
                else if (ElementType == typeof(Vector4))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat4>(Element(i))).ToArray());
                else
                    glsl.BindMatrix4Array(Name, indices.Select(i => Enumerable.Range(0, 4)
                        .Select(j => graph.Uniform<ShaderFloat4>(Column(i, j))).ToArray()).ToArray());
            }

            internal Elements Values(object? value)
            {
                if (value is not System.Collections.IList array || ElementOf(value) != ElementType)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                        $"ShaderMaterial.uniforms['{Name}'].value requires {ElementType.Name}[].");
                if (array.Count != Length)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_ARRAY_LENGTH",
                        $"ShaderMaterial.uniforms['{Name}'].value requires {Length} elements, received {array.Count}. Cook the new layout first.");
                return new(this, array);
            }

            // Both the initial snapshot and frame updates walk the same immutable layout.
            internal struct Elements(UniformArray layout, System.Collections.IList array)
            {
                private int slot = -1;
                public readonly Elements GetEnumerator() => this;
                public bool MoveNext() => ++slot < layout.bindings.Length;
                public readonly (string Name, ThreeUniformValue Value) Current
                {
                    get
                    {
                        int i = layout.ElementType == typeof(Matrix4) ? slot / 4 : slot;
                        string label = layout.labels[i];
                        ThreeUniformValue value = array switch
                        {
                            float[] f => FiniteUniform(label, ShaderValueType.Float, new(f[i], 0, 0, 0)),
                            double[] f => FiniteUniform(label, ShaderValueType.Float, new(ToFloat(f[i]), 0, 0, 0)),
                            List<float> f => FiniteUniform(label, ShaderValueType.Float, new(f[i], 0, 0, 0)),
                            List<double> f => FiniteUniform(label, ShaderValueType.Float, new(ToFloat(f[i]), 0, 0, 0)),
                            List<Vector2> a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float2, new(v.value, 0, 0)),
                            List<Vector3> a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float3, new(v.value, 0)),
                            Color[] a when a[i] is { } c => FiniteUniform(label, ShaderValueType.Float3, new(c.value, 0)),
                            List<Color> a when a[i] is { } c => FiniteUniform(label, ShaderValueType.Float3, new(c.value, 0)),
                            List<Vector4> a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float4, v.value),
                            List<Matrix4> a when a[i] is { } m => FiniteUniform(label, ShaderValueType.Float4, m.Column(slot % 4)),
                            Vector2[] a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float2, new(v.value, 0, 0)),
                            Vector3[] a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float3, new(v.value, 0)),
                            Vector4[] a when a[i] is { } v => FiniteUniform(label, ShaderValueType.Float4, v.value),
                            Matrix4[] a when a[i] is { } m => FiniteUniform(label, ShaderValueType.Float4, m.Column(slot % 4)),
                            _ => throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                                $"ShaderMaterial.uniforms['{layout.Name}'].value[{i}] cannot be null.")
                        };
                        return (layout.bindings[slot], value);
                    }
                }
            }
        }
    }
}
