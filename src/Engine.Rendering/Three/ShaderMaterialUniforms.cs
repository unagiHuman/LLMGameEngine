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

        private sealed record UniformArray(string Name, Type ArrayType, int Length)
        {
            internal static UniformArray Capture(string name, Array array)
            {
                if (array is not (float[] or Vector2[] or Vector3[] or Vector4[] or Matrix4[]))
                    throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                        $"ShaderMaterial.uniforms['{name}'].value requires float[], Vector2[], Vector3[], Vector4[] or Matrix4[].");
                int maximum = ShaderGlslSyntax.MaximumUniformArrayLength(array is Matrix4[] ? "mat4" : "vec4");
                if (array.Length < 1 || array.Length > maximum)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_ARRAY_LENGTH",
                        $"ShaderMaterial.uniforms['{name}'].value has {array.Length} elements. Use between 1 and {maximum} " +
                        $"({ShaderGlslSyntax.MaximumUniformArraySlots} 16-byte uniform slots; a Matrix4 uses 4).")
                    { Hint = "Split the array, or store larger tables in a DataTexture and read them with texture2D or texelFetch." };
                return new(name, array.GetType(), array.Length);
            }

            // The layout is immutable. Keep names only, never the caller's array or its values.
            private readonly string[] labels = Enumerable.Range(0, Length)
                .Select(i => FormattableString.Invariant($"{Name}[{i}]")).ToArray();
            private readonly string[] bindings = ArrayType == typeof(Matrix4[])
                ? Enumerable.Range(0, Length * 4).Select(k => FormattableString.Invariant($"engineThreeArray{k / 4}_{k % 4}_{Name}")).ToArray()
                : Enumerable.Range(0, Length).Select(i => FormattableString.Invariant($"engineThreeArray{i}_{Name}")).ToArray();

            private string Element(int i) => bindings[i];
            private string Column(int i, int j) => bindings[i * 4 + j];

            internal void Bind(ShaderGraphBuilder graph, ShaderGlslCompiler glsl)
            {
                var indices = Enumerable.Range(0, Length);
                if (ArrayType == typeof(float[]))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat>(Element(i))).ToArray());
                else if (ArrayType == typeof(Vector2[]))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat2>(Element(i))).ToArray());
                else if (ArrayType == typeof(Vector3[]))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat3>(Element(i))).ToArray());
                else if (ArrayType == typeof(Vector4[]))
                    glsl.BindArray(Name, indices.Select(i => graph.Uniform<ShaderFloat4>(Element(i))).ToArray());
                else
                    glsl.BindMatrix4Array(Name, indices.Select(i => Enumerable.Range(0, 4)
                        .Select(j => graph.Uniform<ShaderFloat4>(Column(i, j))).ToArray()).ToArray());
            }

            internal IEnumerable<(string Name, ThreeUniformValue Value)> Values(object? value)
            {
                if (value is not Array array || array.GetType() != ArrayType)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                        $"ShaderMaterial.uniforms['{Name}'].value requires {ArrayType.Name}.");
                if (array.Length != Length)
                    throw new RenderContractException("THREE_SHADER_UNIFORM_ARRAY_LENGTH",
                        $"ShaderMaterial.uniforms['{Name}'].value requires {Length} elements, received {array.Length}. Cook the new layout first.");
                for (int i = 0; i < Length; i++)
                {
                    string label = labels[i];
                    switch (array)
                    {
                        case float[] floats:
                            yield return (Element(i), FiniteUniform(label, ShaderValueType.Float, new(floats[i], 0, 0, 0)));
                            break;
                        case Vector2[] vectors when vectors[i] is { } vector:
                            yield return (Element(i), FiniteUniform(label, ShaderValueType.Float2, new(vector.value, 0, 0)));
                            break;
                        case Vector3[] vectors when vectors[i] is { } vector:
                            yield return (Element(i), FiniteUniform(label, ShaderValueType.Float3, new(vector.value, 0)));
                            break;
                        case Vector4[] vectors when vectors[i] is { } vector:
                            yield return (Element(i), FiniteUniform(label, ShaderValueType.Float4, vector.value));
                            break;
                        case Matrix4[] matrices when matrices[i] is { } matrix:
                            for (int j = 0; j < 4; j++)
                                yield return (Column(i, j), FiniteUniform(label, ShaderValueType.Float4, matrix.Column(j)));
                            break;
                        default:
                            throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE",
                                $"ShaderMaterial.uniforms['{Name}'].value[{i}] cannot be null.");
                    }
                }
            }
        }
    }
}
