using System.Globalization;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public const Side FrontSide = Side.FrontSide;
    public const Side BackSide = Side.BackSide;
    public const Side DoubleSide = Side.DoubleSide;

    public enum Side { FrontSide = 0, BackSide = 1, DoubleSide = 2 }

    /// <summary>A reference shared by any number of ShaderMaterial uniforms dictionaries.</summary>
    public sealed class Uniform(object value)
    {
        public object value { get; set; } = value;
    }

    public sealed class Uniforms : Dictionary<string, Uniform>
    {
        public Uniforms() : base(StringComparer.Ordinal) { }
    }

    public sealed class ShaderMaterialParameters
    {
        public Uniforms uniforms { get; init; } = new();
        public string? vertexShader { get; init; }
        public string? fragmentShader { get; init; }
        public Side side { get; init; } = Side.FrontSide;
        public bool transparent { get; init; }
        public bool depthWrite { get; init; } = true;
        public bool forceSinglePass { get; init; } = true;
        public bool lights { get; init; }
        public Dictionary<string, bool> extensions { get; init; } = new(StringComparer.Ordinal);

        /// <summary>Optional engine bound in local mesh units for culling displaced vertices. Omit to use the original geometry bounds.</summary>
        public float? displacementBound { get; init; }
    }

    /// <summary>A named Forward shader recipe. Source and pipeline state are selected at Cook time.</summary>
    public sealed class ShaderMaterial
    {
        public Uniforms uniforms { get; }
        public string vertexShader { get; }
        public string fragmentShader { get; }
        public Side side { get; }
        public bool transparent { get; }
        public bool depthWrite { get; }
        public bool forceSinglePass { get; }
        public float? displacementBound { get; }
        internal (string Name, ShaderValueType Type)[] UniformLayout { get; }
        public IReadOnlyDictionary<string, Texture> Samplers { get; }
        internal bool CustomVertexShader { get; }

        public ShaderMaterial(ShaderMaterialParameters? parameters = null)
        {
            parameters ??= new();
            if (parameters.extensions.Count != 0)
                throw ThreeContract.Unsupported("ShaderMaterial.extensions." + parameters.extensions.Keys.First());
            if (parameters.lights)
                throw ThreeContract.Unsupported("ShaderMaterial.lights = true", "Supply lighting through uniforms and your fragmentShader in P0.");
            if (!Enum.IsDefined(parameters.side)) throw ThreeContract.Unsupported("ShaderMaterial.side");
            if (parameters.displacementBound is { } bound) ShaderGlslCompiler.ValidateDisplacementBound(bound, null);
            uniforms = parameters.uniforms;
            CustomVertexShader = parameters.vertexShader is not null;
            vertexShader = parameters.vertexShader ?? "void main() { gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }";
            fragmentShader = parameters.fragmentShader ?? "void main() { gl_FragColor = vec4(1.0, 0.0, 0.0, 1.0); }";
            (side, transparent, depthWrite, forceSinglePass, displacementBound) =
                (parameters.side, parameters.transparent, parameters.depthWrite, parameters.forceSinglePass, parameters.displacementBound);
            foreach (string name in uniforms.Keys)
            {
                if (!ShaderTypes.Identifier(name) || name.StartsWith("engineThree", StringComparison.Ordinal) ||
                    name is "position" or "normal" or "uv" or "instanceMatrix" or "instanceColor" or "modelMatrix" or "modelViewMatrix" or "projectionMatrix" or
                        "viewMatrix" or "normalMatrix" or "cameraPosition" or "worldNormal" or "worldPosition" or
                        "sampled" or "factor" or "metallic" or "roughness" or "worldTangent" or "worldBitangent" or "worldViewDirection")
                    throw new RenderContractException("THREE_SHADER_UNIFORM_NAME", $"ShaderMaterial.uniforms['{name}'] conflicts with a built-in or is not a GLSL identifier.");
            }
            Samplers = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Texture>(uniforms
                .Where(pair => pair.Value?.value is Texture)
                .ToDictionary(pair => pair.Key, pair => (Texture)pair.Value.value, StringComparer.Ordinal));
            UniformLayout = uniforms.Where(pair => !Samplers.ContainsKey(pair.Key))
                .Select(pair => (pair.Key, ReadUniform(pair.Key, pair.Value).Type)).ToArray();
        }

        internal void CheckLayout()
        {
            if (uniforms.Count != UniformLayout.Length + Samplers.Count)
                throw ThreeContract.Unsupported("ShaderMaterial.uniforms layout changed", "Cook the new layout before rendering.");
            foreach (var (name, texture) in Samplers)
                if (!uniforms.TryGetValue(name, out var uniform) || !ReferenceEquals(uniform?.value, texture))
                    throw new RenderContractException("THREE_SAMPLER_CHANGED", $"ShaderMaterial.uniforms['{name}'] changed its texture. Cook the new binding.");
        }

        public IReadOnlyDictionary<string, float[]> InitialValues(ShaderProgram program)
            => UniformLayout.Where(input => program.Parameters.Any(p => p.Kind == "uniform" && p.Name == input.Name))
                .ToDictionary(input => input.Name, input => Read(input.Name, input.Type).Components(), StringComparer.Ordinal);

        public void BindValues(ShaderGraphBuilder graph, ShaderGlslCompiler glsl)
        {
            foreach (var (name, type) in UniformLayout)
                ThreeMaterialRecipe.BindUniform(graph, glsl, name, name, type);
        }

        internal ThreeUniformValue Read(string name, ShaderValueType expected)
        {
            if (!uniforms.TryGetValue(name, out var uniform))
                throw ThreeContract.Unsupported($"ShaderMaterial.uniforms['{name}'] removed after construction", "Cook the new uniform layout.");
            var result = ReadUniform(name, uniform);
            if (result.Type != expected)
                throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE", $"ShaderMaterial.uniforms['{name}'].value requires {expected}, received {result.Type}.");
            return result;
        }

        private static ThreeUniformValue ReadUniform(string name, Uniform? uniform)
        {
            var result = uniform?.value switch
            {
                float n => new ThreeUniformValue(ShaderValueType.Float, new(n, 0, 0, 0)),
                double n => new ThreeUniformValue(ShaderValueType.Float, new((float)n, 0, 0, 0)),
                int n => new ThreeUniformValue(ShaderValueType.Float, new(n, 0, 0, 0)),
                bool b => new ThreeUniformValue(ShaderValueType.Bool, new(b ? 1 : 0, 0, 0, 0)),
                Vector3 v => new ThreeUniformValue(ShaderValueType.Float3, new(v.value, 0)),
                Color c => new ThreeUniformValue(ShaderValueType.Float3, new(c.r, c.g, c.b, 0)),
                N.Vector2 v => new ThreeUniformValue(ShaderValueType.Float2, new(v, 0, 0)),
                N.Vector4 v => new ThreeUniformValue(ShaderValueType.Float4, v),
                _ => throw ThreeContract.Unsupported($"ShaderMaterial.uniforms['{name}'].value ({uniform?.value?.GetType().Name ?? "null"})",
                    "Use a scalar, bool, Vector3, Color or System.Numerics.Vector2 or Vector4.")
            };
            if (!RenderMath.Finite(result.Value))
                throw new RenderContractException("THREE_SHADER_UNIFORM_VALUE", $"ShaderMaterial.uniforms['{name}'].value must be finite.");
            return result;
        }

        internal ForwardMaterial Forward(string id) => new(id, N.Vector4.One, 0, 1, [255, 255, 255, 255], new string('0', 64), "THREE.ShaderMaterial")
        {
            CullWithVertexDisplacement = displacementBound.HasValue,
            RasterState = new()
            {
                Side = side switch { Side.FrontSide => ForwardSide.Front, Side.BackSide => ForwardSide.Back, _ => ForwardSide.Double },
                DepthCompare = ForwardDepthCompare.LessOrEqual,
                DepthWrite = depthWrite,
                ForceSinglePass = forceSinglePass
            }
        };
    }

    public readonly record struct ThreeUniformValue(ShaderValueType Type, N.Vector4 Value)
    {
        internal float[] Components() => Type switch
        {
            ShaderValueType.Float or ShaderValueType.Bool => [Value.X],
            ShaderValueType.Float2 => [Value.X, Value.Y],
            ShaderValueType.Float3 => [Value.X, Value.Y, Value.Z],
            _ => [Value.X, Value.Y, Value.Z, Value.W]
        };
    }

    /// <summary>Bridge for ISkeletonMaterialPrograms. Compile only in the Cook or shader development host.</summary>
    public sealed class ThreeMaterialRecipe(string id, ShaderMaterial material)
    {
        public string Id { get; } = id;
        public ShaderMaterial Material { get; } = material;
        internal Func<string, ShaderGraphBuilder, ShaderSampled2D>? Sample { get; init; }
        internal InstancedMesh? Instanced { get; init; }
        internal IReadOnlyDictionary<string, ShaderValueType> InstanceAttributes { get; init; } = new Dictionary<string, ShaderValueType>();

        public ThreeMaterialProgram Cook()
        {
            var fragmentGraph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
            var vertexGraph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var fragment = new ShaderGlslCompiler(fragmentGraph);
            var vertex = GlslInputs.Vertex(vertexGraph, vertexGraph.Constant(0f));
            vertex.EnableThreeVertexBuiltins = true;
            var values = new Dictionary<string, float[]>(StringComparer.Ordinal);
            foreach (var (name, type) in Material.UniformLayout)
            {
                values.Add(name, Material.Read(name, type).Components());
                BindUniform(fragmentGraph, fragment, name, name, type);
            }
            foreach (var name in Material.Samplers.Keys)
            {
                var sampler = Sample ?? throw new RenderContractException("THREE_SAMPLER_PRODUCER",
                    $"Capture ShaderMaterial '{Id}' through its WebGLRenderer before cooking a texture sampler.");
                fragment.BindResource(name, sampler(name, fragmentGraph));
            }

            var fragmentView = BindUniformMatrix(fragmentGraph, "engineThreeView");
            var fragmentProjection = BindUniformMatrix(fragmentGraph, "engineThreeProjection");
            fragment.BindMatrix("viewMatrix", fragmentView);
            fragment.BindMatrix("projectionMatrix", fragmentProjection);
            BindUniform(fragmentGraph, fragment, "cameraPosition", "engineThreeEye", ShaderValueType.Float3);
            var view = BindUniformMatrix(vertexGraph, "engineThreeView");
            var projection = BindUniformMatrix(vertexGraph, "engineThreeProjection");
            vertex.BindMatrix("viewMatrix", view);
            vertex.BindMatrix("projectionMatrix", projection);
            BindUniform(vertexGraph, vertex, "cameraPosition", "engineThreeEye", ShaderValueType.Float3);
            vertex.EnableThreeInstanceBuiltins = Instanced is not null;
            vertex.BindThreeObjectMatrices(view);
            foreach (var (name, type) in InstanceAttributes) vertex.BindThreeInstanceAttribute(name, type);
            foreach (var (name, type) in Material.UniformLayout)
                BindUniform(vertexGraph, vertex, name, name, type);

            var identity = N.Matrix4x4.Identity;
            foreach (var (name, value) in CameraValues(identity, identity, N.Vector3.Zero))
                values.Add(name, value.Components());
            if (Instanced is not null)
                foreach (var (name, value) in ObjectValues(identity))
                    values.Add(name, value.Components());

            try
            {
                var cookedVertex = vertexGraph.BuildVertex(vertex.CompileThreeVertex(Material.vertexShader, Material.displacementBound, Id + ".vert"));
                var rgba = Material.transparent
                    ? fragment.CompileTranslucentMaterial(Material.fragmentShader, Id + ".frag", cookedVertex)
                    : fragment.CompileMaterial(Material.fragmentShader, Id + ".frag", cookedVertex);
                var surface = Material.transparent ? GlslOutputs.TranslucentMaterial(fragmentGraph, rgba) : GlslOutputs.Material(fragmentGraph, rgba);
                var cookedFragment = fragmentGraph.BuildSurface(Id, surface, deviceMaterialAbi: true);
                return new(cookedFragment, cookedVertex, values);
            }
            catch (ShaderBuildException error)
            {
                var diagnostic = error.Diagnostic;
                throw new RenderContractException("THREE_SHADER_GLSL",
                    $"ShaderMaterial '{Id}' {diagnostic.Source}: {error.Message}") { Hint = diagnostic.Hint };
            }
        }

        private static ShaderExpr<ShaderFloat4>[] BindUniformMatrix(ShaderGraphBuilder graph, string prefix)
            => Enumerable.Range(0, 4).Select(i => graph.Uniform<ShaderFloat4>(ColumnName(prefix, i))).ToArray();

        internal static void BindUniform(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, string name, string binding, ShaderValueType type)
        {
            switch (type)
            {
                case ShaderValueType.Float: compiler.Bind(name, graph.Uniform<ShaderFloat>(binding)); break;
                case ShaderValueType.Float2: compiler.Bind(name, graph.Uniform<ShaderFloat2>(binding)); break;
                case ShaderValueType.Float3: compiler.Bind(name, graph.Uniform<ShaderFloat3>(binding)); break;
                case ShaderValueType.Float4: compiler.Bind(name, graph.Uniform<ShaderFloat4>(binding)); break;
                case ShaderValueType.Bool: compiler.Bind(name, graph.Uniform<ShaderBool>(binding)); break;
            }
        }

        private static readonly string[] CameraNames =
        [
            "engineThreeView0", "engineThreeView1", "engineThreeView2", "engineThreeView3",
            "engineThreeProjection0", "engineThreeProjection1", "engineThreeProjection2", "engineThreeProjection3", "engineThreeEye"
        ];

        internal static IEnumerable<(string Name, ThreeUniformValue Value)> CameraValues(N.Matrix4x4 view, N.Matrix4x4 projection, N.Vector3 eye)
        {
            yield return (CameraNames[0], new(ShaderValueType.Float4, new(view.M11, view.M12, view.M13, view.M14)));
            yield return (CameraNames[1], new(ShaderValueType.Float4, new(view.M21, view.M22, view.M23, view.M24)));
            yield return (CameraNames[2], new(ShaderValueType.Float4, new(view.M31, view.M32, view.M33, view.M34)));
            yield return (CameraNames[3], new(ShaderValueType.Float4, new(view.M41, view.M42, view.M43, view.M44)));
            yield return (CameraNames[4], new(ShaderValueType.Float4, new(projection.M11, projection.M12, projection.M13, projection.M14)));
            yield return (CameraNames[5], new(ShaderValueType.Float4, new(projection.M21, projection.M22, projection.M23, projection.M24)));
            yield return (CameraNames[6], new(ShaderValueType.Float4, new(projection.M31, projection.M32, projection.M33, projection.M34)));
            yield return (CameraNames[7], new(ShaderValueType.Float4, new(projection.M41, projection.M42, projection.M43, projection.M44)));
            yield return (CameraNames[8], new(ShaderValueType.Float3, new(eye, 0)));
        }

        internal static IEnumerable<(string Name, ThreeUniformValue Value)> ObjectValues(N.Matrix4x4 model)
        {
            if (!N.Matrix4x4.Invert(model, out var inverse))
                throw new RenderContractException("THREE_INSTANCE_TRANSFORM", "InstancedMesh matrixWorld is singular.");
            foreach (var (prefix, matrix) in new[] { ("engineThreeBatchModel", model), ("engineThreeBatchInverse", inverse) })
            {
                yield return (ColumnName(prefix, 0), new(ShaderValueType.Float4, new(matrix.M11, matrix.M12, matrix.M13, matrix.M14)));
                yield return (ColumnName(prefix, 1), new(ShaderValueType.Float4, new(matrix.M21, matrix.M22, matrix.M23, matrix.M24)));
                yield return (ColumnName(prefix, 2), new(ShaderValueType.Float4, new(matrix.M31, matrix.M32, matrix.M33, matrix.M34)));
                yield return (ColumnName(prefix, 3), new(ShaderValueType.Float4, new(matrix.M41, matrix.M42, matrix.M43, matrix.M44)));
            }
        }

        private static string ColumnName(string prefix, int i) => prefix + i.ToString(CultureInfo.InvariantCulture);
    }

    public sealed record ThreeMaterialProgram(ShaderProgram Fragment, ShaderProgram Vertex, IReadOnlyDictionary<string, float[]> InitialUniforms);
}
