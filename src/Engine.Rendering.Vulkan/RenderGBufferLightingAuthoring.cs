using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Build one explicit Linear HDR lighting expression from a same-pixel Surface, using the existing typed arithmetic and lighting functions.</summary>
public sealed class RenderGBufferLightingBuilder
{
    private readonly object owner = new();
    private readonly Dictionary<string, float[]> uniforms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextureCubeAsset> cubes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderDirectionalShadow> shadows = new(StringComparer.Ordinal);
    private RenderLighting? lighting;
    public ShaderGraphBuilder Graph { get; } = new() { GBufferBuilderOrigin = true };
    public RenderGBufferLayout Layout { get; }
    public ShaderGBufferSurface Resource { get; }
    public ShaderGBufferPixel Pixel { get; }
    public ShaderMaterialSurface Surface => Pixel.Surface;
    public RenderGBufferLightingBuilder(RenderGBufferLayout layout) : this(layout, ShaderNumericChecks.PerNode) { }
    /// <summary>G-buffer lighting retains PerNode checks; FinalOutput is outside this ABI.</summary>
    public RenderGBufferLightingBuilder(RenderGBufferLayout layout, ShaderNumericChecks numericChecks)
    {
        if (!Enum.IsDefined(numericChecks)) throw new ArgumentOutOfRangeException(nameof(numericChecks));
        if (numericChecks != ShaderNumericChecks.PerNode) throw new RenderContractException("SHADER_NUMERIC_CHECKS_SCOPE");
        ArgumentNullException.ThrowIfNull(layout); Layout = layout; Resource = Graph.GBufferSurface(); Pixel = Graph.CurrentPixel(Resource);
    }
    public void SetLighting(RenderLighting lighting) { ArgumentNullException.ThrowIfNull(lighting); this.lighting = lighting; }
    public ShaderSampledCube Cube(string name, TextureCubeAsset asset)
    { ArgumentNullException.ThrowIfNull(asset); var resource = Graph.TextureCube(name); cubes.Add(name, asset); return resource; }
    public ShaderShadowMap2D Shadow(string name, RenderDirectionalShadow shadow)
    { ArgumentNullException.ThrowIfNull(shadow); var resource = shadow.IsCascaded?Graph.ShadowCascades2D(name,shadow.Filter):Graph.ShadowMap2D(name,shadow.Filter); shadows.Add(name, shadow); return resource; }
    public RenderShaderParameter<ShaderFloat> Uniform(string name, float value, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value], () => Graph.Uniform<ShaderFloat>(name, source: new(file, line)));
    public RenderShaderParameter<ShaderFloat2> Uniform(string name, Vector2 value, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y], () => Graph.Uniform<ShaderFloat2>(name, source: new(file, line)));
    public RenderShaderParameter<ShaderFloat3> Uniform(string name, Vector3 value, ShaderSemantic semantic = ShaderSemantic.None,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y, value.Z], () => Graph.Uniform<ShaderFloat3>(name, semantic, new(file, line)));
    public RenderShaderParameter<ShaderFloat4> Uniform(string name, Vector4 value, ShaderSemantic semantic = ShaderSemantic.None,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y, value.Z, value.W], () => Graph.Uniform<ShaderFloat4>(name, semantic, new(file, line)));
    private RenderShaderParameter<T> Parameter<T>(string name, float[] value, Func<ShaderExpr<T>> expression) where T : struct
    {
        if (value.Any(v => !float.IsFinite(v))) throw new RenderContractException("AUTHORING_PARAMETER_NONFINITE");
        var result = expression(); uniforms.Add(name, value); return new(owner, name, result);
    }
    /// <summary>Build LinearColor radiance or an explicit Float4/None record. Numeric records have finite-only output validation and zero background; Deferred lighting requires radiance.</summary>
    public RenderGBufferLightingDefinition Build(string entry, ShaderExpr<ShaderFloat4> linearHdr)
        => new(owner, Graph.Build(entry, linearHdr), Layout, new(uniforms, lighting, cubes, shadows));
    /// <summary>Explicit convenience formula: authored radiance plus Surface emission exactly once, with opaque alpha. Build accepts the author's complete formula without modification.</summary>
    public RenderGBufferLightingDefinition BuildRadiance(string entry, ShaderExpr<ShaderFloat3> radiance, bool addEmission = true)
        => Build(entry, Graph.Compose(addEmission ? Graph.Add(radiance, Surface.Emission) : radiance, Graph.Constant(1f)));
}

/// <summary>Owned lighting intent and bindings. Instance values can change while retaining the same IR, layout and Cook dependency.</summary>
public sealed class RenderGBufferLightingDefinition
{
    /// <summary>Own a portable Shader IR and checked values without rebuilding its graph or cooking a new package.</summary>
    public static RenderGBufferLightingDefinition FromProgram(ShaderProgram program,RenderGBufferLayout layout,RenderGBufferLightingBinding? binding=null)
        =>new(new object(),program,layout,binding??new RenderGBufferLightingBinding());
    private readonly object owner;
    public ShaderProgram Program { get; }
    public RenderGBufferLayout Layout { get; }
    public RenderGBufferLightingBinding Binding { get; }
    public IReadOnlyDictionary<string, float[]> Uniforms => Binding.Uniforms;
    public IReadOnlyDictionary<string, TextureCubeAsset> Cubes => Binding.Cubes;
    public RenderLighting? Lighting => Binding.Lighting;
    public IReadOnlyDictionary<string, RenderDirectionalShadow> Shadows => Binding.Shadows;
    internal RenderGBufferLightingDefinition(object owner, ShaderProgram program, RenderGBufferLayout layout, RenderGBufferLightingBinding binding)
    { GBufferLightingShaderAuthoring.Validate(program, layout); GBufferLightingShaderAuthoring.ValidateBinding(program, binding); this.owner = owner; Program = program; Layout = layout; Binding = binding; }
    public RenderGBufferLightingDefinition WithLighting(RenderLighting? lighting) => new(owner, Program, Layout, Binding.WithLighting(lighting));
    public RenderGBufferLightingDefinition WithCubes(IReadOnlyDictionary<string, TextureCubeAsset> cubes) => new(owner, Program, Layout, Binding.WithCubes(cubes));
    public RenderGBufferLightingDefinition WithShadows(IReadOnlyDictionary<string, RenderDirectionalShadow> shadows) => new(owner, Program, Layout, Binding.WithShadows(shadows));
    /// <summary>Replace a complete immutable value binding atomically, including related Light/Shadow changes.</summary>
    public RenderGBufferLightingDefinition WithBinding(RenderGBufferLightingBinding binding) => new(owner, Program, Layout, binding);
    public RenderGBufferLightingDefinition WithParameter(RenderShaderParameter<ShaderFloat> parameter, float value) => Change(parameter, [value]);
    public RenderGBufferLightingDefinition WithParameter(RenderShaderParameter<ShaderFloat2> parameter, Vector2 value) => Change(parameter, [value.X, value.Y]);
    public RenderGBufferLightingDefinition WithParameter(RenderShaderParameter<ShaderFloat3> parameter, Vector3 value) => Change(parameter, [value.X, value.Y, value.Z]);
    public RenderGBufferLightingDefinition WithParameter(RenderShaderParameter<ShaderFloat4> parameter, Vector4 value) => Change(parameter, [value.X, value.Y, value.Z, value.W]);
    private RenderGBufferLightingDefinition Change<T>(RenderShaderParameter<T> parameter, float[] values) where T : struct
    {
        if (parameter is null || !ReferenceEquals(owner, parameter.Owner)) throw new RenderContractException("AUTHORING_PARAMETER_OWNER");
        var node = Program.Nodes.SingleOrDefault(n => n.Id == parameter.Expression.NodeId); var next = Binding.Uniforms.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        if (node is null || node.Name != parameter.Name || !next.TryGetValue(parameter.Name, out var current) || current.Length != values.Length) throw new RenderContractException("AUTHORING_PARAMETER_BINDING");
        if (values.Any(v => !float.IsFinite(v))) throw new RenderContractException("AUTHORING_PARAMETER_NONFINITE");
        next[parameter.Name] = values; return new(owner, Program, Layout, Binding.WithUniforms(next));
    }
}
