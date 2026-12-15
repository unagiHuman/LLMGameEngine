using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

// These tags describe GPU values. They do not run C# arithmetic on the GPU.
public readonly struct ShaderFloat { }
public readonly struct ShaderFloat2 { }
public readonly struct ShaderFloat3 { }
public readonly struct ShaderFloat4 { }
public readonly struct ShaderBool { }

public enum ShaderValueType { Float, Float2, Float3, Float4, Bool, Int, Int2, Int3, Int4, UInt, UInt2, UInt3, UInt4, Bool2, Bool3, Bool4 }
public enum ShaderSemantic { None, LinearColor, SrgbColor, WorldPosition, ViewPosition, WorldNormal, ViewNormal, WorldDirection, TangentNormal }
/// <summary>Contract of an authored screen Color output. DisplaySrgb is already display-encoded.</summary>
public enum ColorOutputEncoding { SceneLinear = 0, DisplaySrgb = 1 }

internal static class ColorOutputContract
{
    internal static RenderContractException DisplayMustBeFinal() => new(
        "COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL",
        "DisplaySrgb must feed presentation directly or through a final FXAA pass. Bloom, tone and other Color consumers are not allowed.");
}
public enum ShaderStage { Compute, Vertex, Fragment }
public sealed record ShaderSourceSpan(string File, int Line = 0, int Column = 0, string Symbol = "");
public sealed record ShaderDiagnostic(string Code, string Severity, string Message, int? NodeId = null,
    ShaderSourceSpan? Source = null, string? Expected = null, string? Actual = null, string? Hint = null);
public sealed record ShaderSourceMapEntry(int GeneratedLineStart, int GeneratedLineEnd, int? NodeId, ShaderSourceSpan Source);
public sealed record ShaderParameter(string Name, ShaderValueType Type, ShaderSemantic Semantic, string Kind);
/// <summary>An explicitly bound sampled resource, separate from function parameters. Kinds include texture2D/colorBuffer/storageBuffer/depth2D and current Forward normal2D/roughness2D.</summary>
public sealed record ShaderResourceBinding(string Name, string Kind, ShaderValueType Type, ShaderSemantic Semantic)
{
    internal NumericTextureLayout NumericTexture { get; init; }
    internal ThreeImageSampler? ThreeSampler { get; init; }
    internal bool HasTexelLevel => NumericTexture.IsExtended || ThreeSampler is not null;
}
public sealed record ShaderNativeParameter(string Name, ShaderValueType Type, ShaderSemantic Semantic = ShaderSemantic.None);

/// <summary>Opaque builder-owned resource handle. Sample uses explicit UV/LOD; there is no implicit derivative or CLR resource access.</summary>
public sealed class ShaderSampled2D
{
    internal ShaderGraphBuilder Owner { get; }
    internal ShaderResourceBinding Binding { get; }
    internal bool NativePostImage { get; init; }
    internal bool ThreeTarget { get; set; }
    internal bool CompareLessOrEqual { get; set; }
    internal bool ThreeLinearDepthCompare { get; set; }
    internal Engine.Three.THREE.ThreeImageLayout? ThreeImage { get; set; }
    public string Name => Binding.Name;
    public string Kind => Binding.Kind;
    public ShaderValueType Type => Binding.Type;
    public ShaderSemantic Semantic => Binding.Semantic;
    internal ShaderSampled2D(ShaderGraphBuilder owner, ShaderResourceBinding binding) { Owner = owner; Binding = binding; }
}
/// <summary>Owned linear HDR cube radiance resource; direction sampling is explicit.</summary>
public sealed class ShaderSampledCube
{
    internal ShaderGraphBuilder Owner{get;}internal ShaderResourceBinding Binding{get;}
    public string Name=>Binding.Name;public ShaderSemantic Semantic=>Binding.Semantic;
    internal ShaderSampledCube(ShaderGraphBuilder owner,ShaderResourceBinding binding){Owner=owner;Binding=binding;}
}

/// <summary>Native functions have an explicit pure expression signature. Resource declarations and statement bodies are unsupported in this first ABI.</summary>
public sealed record ShaderNativeFunction(string Name, ShaderValueType ReturnType, ShaderSemantic ReturnSemantic,
    ShaderNativeParameter[] Parameters, string Expression, ShaderStage[] Stages, string[] RequiredCapabilities)
{
    public ShaderSourceSpan? Source { get; init; }
}

public sealed class ShaderBuildException : Exception
{
    public ShaderDiagnostic Diagnostic { get; }
    public ShaderBuildException(ShaderDiagnostic diagnostic) : base(diagnostic.Code + ": " + diagnostic.Message) => Diagnostic = diagnostic;
}

public readonly struct ShaderExpr<T> where T : struct
{
    internal readonly ShaderGraphBuilder? Builder;
    public int NodeId { get; }
    internal ShaderExpr(ShaderGraphBuilder builder, int id) { Builder = builder; NodeId = id; }
    public ShaderValueType Type => ShaderTypes.Type<T>();
    public ShaderSemantic Semantic => Owner.Node(NodeId).Semantic;
    private ShaderGraphBuilder Owner => Builder ?? throw ShaderErrors.Fail("SHADER_EXPRESSION_DEFAULT", "The expression has no owning graph.");
    public static ShaderExpr<T> operator +(ShaderExpr<T> a, ShaderExpr<T> b) => a.Owner.Add(a, b);
    public static ShaderExpr<T> operator -(ShaderExpr<T> a, ShaderExpr<T> b) => a.Owner.Subtract(a, b);
    public static ShaderExpr<T> operator *(ShaderExpr<T> a, ShaderExpr<T> b) => a.Owner.Multiply(a, b);
    public static ShaderExpr<T> operator /(ShaderExpr<T> a, ShaderExpr<T> b) => a.Owner.Divide(a, b);
}

internal enum ShaderOperation { Input, Uniform, Constant, Add, Subtract, Multiply, Divide, Scale, Broadcast, Rgb, Compose, Max, Min, Dot, Lerp, Saturate, Exp, Pow, Less, Select, LinearToSrgb, Native, Sample2D, DirectLighting, SampleCube, ViewWorldPosition, ViewDepth, ViewDistance, ViewValid, ViewProjectedUv, ViewProjectedDepth, ViewProjectedValid, ViewEye, ViewTexelUv, ViewIncidentDirection, ViewTexelSize, SampleSurfaceIdentity, Sample2DWhen, ViewDepthMonotonic, ShadowVisibility, DirectLightingShadowed, SampleBufferTexel, PreviousViewProjectedUv, PreviousViewProjectedDepth, PreviousViewProjectedValid, When, ViewProjectedViewDepth, Components, FoldIndex, FoldAccumulator, FoldRange, PreviousViewIncidentDirection, PreviousViewIncidentValid, NumericConstruct, Abs, Floor, Frac, Equal, Not, And, Or, ViewDepthBounds, Sin, Cos, Sqrt, Log, Atan2, Call, BufferExtent, FragmentDerivativeX, FragmentDerivativeY, TextureFootprintLod, GlslDerivativeX, GlslDerivativeY, GlslGradientLod, SampleImageImplicit, GlslTypedNumeric, GlslControl, ViewMatrixColumn, ThreeDepthCompare, UniformIndex }
internal sealed record ShaderNode(int Id, ShaderOperation Operation, ShaderValueType Type, ShaderSemantic Semantic,
    int[] Arguments, float[] Values, string? Name, ShaderSourceSpan Source);
public sealed record ShaderNodeInspection(int Id, string Operation, ShaderValueType Type, ShaderSemantic Semantic,
    int[] Arguments, float[] Values, string? Name, ShaderSourceSpan Source);

/// <summary>Five typed opaque Surface fields from one builder; Normal is explicitly in world space.</summary>
public sealed record ShaderMaterialSurface(ShaderExpr<ShaderFloat4> BaseColor,ShaderExpr<ShaderFloat> Metallic,
    ShaderExpr<ShaderFloat> Roughness,ShaderExpr<ShaderFloat3> Emission,ShaderExpr<ShaderFloat3> Normal)
{
    public ShaderExpr<ShaderFloat3>? LightingRadiance {get;init;}
    public ShaderMaterialTemporalSurface? Temporal {get;init;}
    internal ShaderSourceSpan? GlslTranslucentSource {get;init;}
    internal bool GlslLit {get;init;}
    internal bool GlslOpaque {get;init;}
    internal ShaderPhysicalSurface? GlslPhysical { get; init; }
    internal ForwardClassicLighting? ClassicLighting { get; init; }
    internal ShaderExpr<ShaderFloat>? GlslCoverage {get;init;}
    internal ShaderExpr<ShaderFloat>? GlslFragmentDepth {get;init;}
    internal ShaderExpr<ShaderFloat2>? ThreePbrFactors { get; init; }
    internal ShaderComputeOutput[]? GlslRasterOutputs { get; init; }
}
/// <summary>Explicit previous corresponding world point and exact nonzero identity. Invalid/newborn points reject History;
/// Reactive is a finite unit confidence loss. This does not change authoritative simulation state.</summary>
public sealed record ShaderMaterialTemporalSurface(ShaderExpr<ShaderFloat3> PreviousWorldPosition,ShaderExpr<ShaderBool> Valid,
    ShaderExpr<ShaderFloat> Identity,ShaderExpr<ShaderFloat> Reactive);
public sealed record ShaderTemporalSurfaceOutputs(int PreviousWorldPosition,int Valid,int Identity,int Reactive);
/// <summary>Owned immutable field-to-node mapping retained in canonical IR and package inspection.</summary>
public sealed record ShaderSurfaceOutputs(int BaseColor,int Metallic,int Roughness,int Emission,int Normal,[property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]int? LightingRadiance=null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public ShaderTemporalSurfaceOutputs? Temporal {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? FragmentDepth {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? ThreePbrFactors { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShaderPhysicalSurfaceOutputs? Physical { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShaderRasterOutputs? Raster { get; init; }
}
/// <summary>The authored GLSL names in location order. Location zero uses the normal Forward color path.</summary>
public sealed record ShaderRasterOutputs(string Color, ShaderComputeOutputNode First,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ShaderComputeOutputNode? Second = null,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ShaderComputeOutputNode? Third = null)
{
    internal const int Schema = 57;
    internal const int VulkanLocationBase = 3;
    internal const string SamplerPrefix = "rasterMrt_";
    internal static bool TargetName(string name) => ShaderTypes.Identifier(name) && name.Length <= 48;
    public IEnumerable<ShaderComputeOutputNode> Additional()
    {
        yield return First;
        if (Second is not null) yield return Second;
        if (Third is not null) yield return Third;
    }
}
/// <summary>One named numeric float4 root of a same-graph Compute pair.</summary>
public readonly record struct ShaderComputeOutput(string Name, ShaderExpr<ShaderFloat4> Value);
/// <summary>Immutable name-to-node identity retained by a paired Compute program.</summary>
public sealed record ShaderComputeOutputNode(string Name, int NodeId);
/// <summary>Exactly two ordered numeric outputs, evaluated together by one Compute invocation.</summary>
public sealed record ShaderComputePairOutputs(ShaderComputeOutputNode First, ShaderComputeOutputNode Second)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShaderComputeOutputNode? Third { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShaderComputeOutputNode? Fourth { get; init; }
    internal ShaderComputeOutputNode[] Ordered() => Fourth is { } fourth ? [First, Second, Third!, fourth] : Third is { } third ? [First, Second, third] : [First, Second];
}
/// <summary>CPU expression values before lighting and before normal normalization.</summary>
public readonly record struct MaterialSurfaceValue(Vector4 BaseColor,float Metallic,float Roughness,Vector3 Emission,Vector3 Normal)
{
    public Vector3? LightingRadiance { get; init; }
    public MaterialTemporalSurfaceValue? Temporal { get; init; }
    public MaterialPhysicalSurfaceValue? Physical { get; init; }
}
public sealed record MaterialTemporalSurfaceValue(Vector3 PreviousWorldPosition,bool Valid,float Identity,float Reactive);

/// <summary>An owned, validated expression program. Returned graph data is isolated from the compiled program.</summary>
public sealed class ShaderProgram
{
    private readonly ShaderNode[] nodes;
    private readonly ShaderNativeFunction[] nativeFunctions;
    private readonly ShaderGraphFunction[] graphFunctions;
    private readonly ShaderParameter[] parameters;
    private readonly ShaderResourceBinding[] resources;
    private readonly string[] outlinedComputeNativeFunctions;
    private readonly ShaderComponentDeclaration[] componentDeclarations;
    /// <summary>Fresh C# Build metadata only. Cold canonical IR has no component authoring receipts.</summary>
    public bool HasComponentAuthoringMetadata { get; }
    internal IReadOnlyList<ShaderComponentDeclaration> ComponentDeclarations => componentDeclarations;
    public const int SchemaVersion = 1;
    public string EntryPoint { get; }
    public ShaderStage Stage { get; }
    public ShaderCapacity Capacity {get;}
    public long InputBudgetBytes {get;}
    internal const int LegacyInputBytes = 2 << 20;
    internal const int ExtendedBudgetSchema = 60, ExtendedMaterialBudgetSchema = 61;
    internal bool ExtendedBudget => InputBudgetBytes > LegacyInputBytes;
    private long AutomaticLimit { get; }
    private long ConstructionBudget => Math.Max(AutomaticLimit, InputBudgetBytes);
    internal static void ValidateInputBudget(ShaderCapacity capacity, long bytes)
    {
        if (!Enum.IsDefined(capacity) || bytes < 1 ||
            bytes > (capacity == ShaderCapacity.DeviceBudget ? Array.MaxLength : LegacyInputBytes))
            throw new RenderContractException("SHADER_INPUT_BUDGET", $"Invalid {capacity} shader file budget: {bytes} bytes.");
    }
    public bool UsesDeviceMaterialAbi {get;}
    public int IrSchemaVersion => ThreeShadowCoverage is not null ? ThreeCutoutSchema : SurfaceOutputs?.Raster is not null ? ShaderRasterOutputs.Schema : SurfaceOutputs?.ThreePbrFactors is not null ? ThreePbrFactorsSchema : SurfaceOutputs?.Physical is not null ? ShaderPhysicalSurfaceOutputs.Schema : SurfaceOutputs?.FragmentDepth is not null ? 55 : UsesGlslRuntimeControl ? ShaderGlslControl.SchemaVersion : UsesGlslTypedNumeric ? ShaderGlslTypedNumeric.SchemaVersion : LegacyIrSchemaVersion;
    internal const int ThreeCutoutSchema = 58;
    internal const int ThreePbrFactorsSchema = 59;
    internal bool UsesUniformIndex { get; }
    // Fullscreen fragments keep the Color/Compute resource ABI.
    internal bool FullscreenFragment { get; }
    internal bool UsesThreeGpuMath => NumericChecks == ShaderNumericChecks.ThreeGpu;
    internal bool UsesThreeNumericPolicy => NumericChecks is ShaderNumericChecks.ThreeGpu or ShaderNumericChecks.ThreeDiagnostic;
    internal bool CanDiagnoseGlslResult => NumericChecks is ShaderNumericChecks.FinalOutput or ShaderNumericChecks.ThreeDiagnostic;
    internal ShaderProgram? ThreeShadowCoverage { get; }
    public bool UsesGlslRuntimeControl => nodes.Any(ShaderGlslControl.IsOperation)
        || graphFunctions.Any(function => function.NodeData.ToArray().Any(ShaderGlslControl.IsOperation));
    public bool UsesGlslTypedNumeric => nodes.Any(ShaderGlslTypedNumeric.IsOperation)
        || graphFunctions.Any(function => function.NodeData.ToArray().Any(ShaderGlslTypedNumeric.IsOperation));
    internal int LegacyIrSchemaVersion => UsesImplicitImageSampling ? 52 : UsesGlslFragmentDerivatives ? 51 : UsesFragmentDerivatives ? 50 : UsesNumericTextures ? 49 : UsesGlslPostView ? ShaderGlslPostView.Schema : UsesGlslPassRowCoordinates ? 47 : UsesGlslVertexFields ? 46 : IsGlslPass ? 45 : UsesBufferExtent ? 44 : MaterialSceneSampling.UsesScene(this) ? 43 : HasGlslTranslucentMaterial ? 42 : DisplacementBound.HasValue ? 41 : HasMaterialVertexInterface ? 40 : graphFunctions.Length != 0 ? 39 : NumericChecks!=ShaderNumericChecks.PerNode?38:BudgetSchemaVersion;
    public bool UsesNumericTextures => NumericTarget.IsExtended || resources.Any(resource => resource.NumericTexture.IsExtended);
    internal NumericTextureLayout NumericTarget { get; }
    internal bool UsesImplicitImageSampling => nodes.Any(node => node.Operation == ShaderOperation.SampleImageImplicit);
    internal bool UsesFragmentDerivatives => nodes.Any(node => node.Operation is ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY);
    internal bool UsesGlslFragmentDerivatives => nodes.Any(IsGlslFragmentOperation)
        || graphFunctions.Any(function => function.UsesGlslFragmentDerivatives);
    internal static bool IsGlslFragmentOperation(ShaderNode node)
        => node.Operation is ShaderOperation.GlslDerivativeX or ShaderOperation.GlslDerivativeY or ShaderOperation.GlslGradientLod;
    internal bool UsesGlslNoiseLibrary => graphFunctions.Any(function => function.IsGlslNoiseLibrary);
    internal bool UsesGlslPostView { get; }
    public bool IsGlslPass => GlslPassSource is not null;
    internal ShaderSourceSpan? GlslPassSource { get; }
    internal const string GlslPassRowCoordinate = "glslPassRowCoord";
    internal const string GlslPassFragCoordinate = "glslPassFragCoord";
    internal bool UsesGlslPassRowCoordinates => IsGlslPass && nodes.Any(n=>n.Operation==ShaderOperation.Input&&n.Name==GlslPassRowCoordinate);
    internal bool UsesGlslVertexFields => HasGlslVertex && resources.Length!=0;
    internal static bool IsGlslPassDispatchInput(ShaderParameter p) => p.Kind == "input" &&
        p.Semantic == ShaderSemantic.None && (p.Name, p.Type) is
        ("uv", ShaderValueType.Float2) or (GlslPassFragCoordinate or GlslPassRowCoordinate, ShaderValueType.Float4) or ("glslResolution", ShaderValueType.Float2);
    internal int BudgetSchemaVersion => ExtendedBudget ? (UsesDeviceMaterialAbi ? ExtendedMaterialBudgetSchema : ExtendedBudgetSchema) :
        UsesDeviceMaterialAbi?35:Capacity==ShaderCapacity.DeviceBudget?34:ColorOutputEncoding==ColorOutputEncoding.DisplaySrgb?37:SemanticSchemaVersion;
    public ColorOutputEncoding ColorOutputEncoding { get; }
    public ShaderNumericChecks NumericChecks { get; }
    // Private diagnostic products are verified with this same in-memory program.
    // An empty name checks the entry, with outlined function calls checked at their return.
    internal string? DevelopmentCheckedFunction { get; private init; }
    private readonly ShaderDiagnostic[] authoringWarnings;
    /// <summary>Transient authoring notices; they do not alter shader IR or cooked bytes.</summary>
    public ShaderDiagnostic[] AuthoringWarnings => authoringWarnings.Where(d => d.Code != ShaderAuthoringInspection.GlslPreference).ToArray();
    internal IReadOnlyList<ShaderDiagnostic> AuthoringDiagnostics => authoringWarnings;
    internal bool UsesBufferExtent => nodes.Any(n => n.Operation == ShaderOperation.BufferExtent);
    internal int SemanticSchemaVersion => UsesTranscendentalExpressions?36:RenderViewShader.RequiresDepthBounds(this)?33: UsesExtendedNumericExpressions?32:RenderIdentitySampling.RequiresIdentity(this)?31:RenderPreviousViewShader.RequiresIncidentDirection(this)?30:UsesFoldRanges?29:UsesOutlinedComputeNativeFunctions?28:UsesNumericComponents?27:SurfaceOutputs?.Temporal is not null?26:RenderViewShader.RequiresProjectedViewDepth(this)?25:UsesConditionalRegions || UsesComputeConstantProofs ? 24 : UsesOutlinedComputeValidation?23:RenderShadowSampling.RequiresInterpolated(this)?22:RenderPreviousViewShader.RequiresPreviousView(this)?21:Stage==ShaderStage.Compute&&nodes.Any(n=>n.Operation==ShaderOperation.SampleBufferTexel)?20:ComputePairOutputs is not null?19:RenderCubeSampling.IsGeneric(this)?RenderCubeSampling.IrSchemaVersion:RenderShadowSampling.IsGeneric(this)?17:RenderSurfaceSampling.RequiresBuffer(this)?16:resources.Any(r=>r.Kind==RenderShadowSampling.CascadeKind)?15:resources.Any(r=>r.Kind==RenderGBufferSampling.Kind)?14:resources.Any(r=>r.Kind==RenderShadowSampling.Kind)?13:nodes.Any(n=>n.Operation is ShaderOperation.Sample2DWhen or ShaderOperation.ViewDepthMonotonic)?12:nodes.Any(n=>n.Operation==ShaderOperation.SampleSurfaceIdentity)?11:resources.Any(r=>r.Kind==RenderMotionSampling.Kind)?10:nodes.Any(n=>RenderViewShader.IsOperation(n.Operation))?9:resources.Any(r=>r.Kind=="textureCube")?8:SurfaceOutputs?.LightingRadiance is not null ? 7 : resources.Any(r => RenderSurfaceSampling.IsSurfaceResource(r.Kind)) ? 6 : SurfaceOutputs is not null ? (resources.Length>0?5:4) : resources.Length != 0 ? 3 : Stage==ShaderStage.Compute?1:2;
    /// <summary>Explicit compiler policy: built-in Compute finite/exponential checks, guarded division and
    /// raw-buffer reads remain function calls on the verified target. Authored Native functions are unaffected.</summary>
    public bool UsesOutlinedComputeValidation { get; }
    /// <summary>Explicit pure Native call policy. Returned names are copied and sorted; this does not
    /// change Native signatures, expressions or eager Compute validation.</summary>
    public string[] OutlinedComputeNativeFunctions => [..outlinedComputeNativeFunctions];
    public bool UsesOutlinedComputeNativeFunctions => outlinedComputeNativeFunctions.Length!=0;
    /// <summary>Explicit scoped conditional execution; inactive body expressions are not evaluated.</summary>
    public bool UsesConditionalRegions => nodes.Any(n => n.Operation == ShaderOperation.When);
    /// <summary>Explicit numerical component selection. Legacy Compute Float4 programs retain their original IR.</summary>
    public bool UsesNumericComponents => nodes.Any(n => n.Operation == ShaderOperation.Components);
    /// <summary>Typed numerical construction, math and boolean operations in Compute or Fragment.
    /// The extension also covers Float2/3 selection and Fragment selection; legacy Compute Float4 selection remains schema27.</summary>
    public bool UsesExtendedNumericExpressions => nodes.Any(n => n.Operation is ShaderOperation.NumericConstruct or ShaderOperation.Abs or ShaderOperation.Floor or ShaderOperation.Frac or ShaderOperation.Equal or ShaderOperation.Not or ShaderOperation.And or ShaderOperation.Or
        || n.Operation == ShaderOperation.Components && (Stage != ShaderStage.Compute || n.Arguments.Length == 1
            && n.Arguments[0] >= 0 && n.Arguments[0] < nodes.Length && nodes[n.Arguments[0]].Type != ShaderValueType.Float4));
    /// <summary>Typed transcendental operations requiring schema 36.</summary>
    public bool UsesTranscendentalExpressions => nodes.Any(n => n.Operation is ShaderOperation.Sin or ShaderOperation.Cos or ShaderOperation.Sqrt or ShaderOperation.Log or ShaderOperation.Atan2) || graphFunctions.Any(f => f.NodeData.ToArray().Any(n => n.Operation is ShaderOperation.Sin or ShaderOperation.Cos or ShaderOperation.Sqrt or ShaderOperation.Log or ShaderOperation.Atan2));
    internal bool RequiresGraphFunctionChecks => graphFunctions.Length != 0 && NumericChecks == ShaderNumericChecks.PerNode;
    internal bool UsesFunctionConditionalRegions => graphFunctions.Any(f => f.NodeData.ToArray().Any(n => n.Operation == ShaderOperation.When));
    internal bool UsesFunctionFoldRanges => graphFunctions.Any(f => f.NodeData.ToArray().Any(n => n.Operation is ShaderOperation.FoldIndex or ShaderOperation.FoldAccumulator or ShaderOperation.FoldRange));
    internal bool UsesFunctionNumericComponents => graphFunctions.Any(f => f.NodeData.ToArray().Any(n => n.Operation == ShaderOperation.Components));
    internal bool UsesFunctionExtendedNumericExpressions => graphFunctions.Any(f =>
    {
        var body = f.NodeData.ToArray();
        return body.Any(n => n.Operation is ShaderOperation.NumericConstruct or ShaderOperation.Abs or ShaderOperation.Floor or ShaderOperation.Frac or ShaderOperation.Equal or ShaderOperation.Not or ShaderOperation.And or ShaderOperation.Or ||
            n.Operation == ShaderOperation.Components && (Stage != ShaderStage.Compute || n.Arguments.Length == 1 && n.Arguments[0] >= 0 && n.Arguments[0] < body.Length && body[n.Arguments[0]].Type != ShaderValueType.Float4));
    });
    /// <summary>Bounded non-unrolled numerical Compute loops, with saved lexical accumulator scope.</summary>
    public bool UsesFoldRanges => nodes.Any(n => n.Operation is ShaderOperation.FoldRange or ShaderOperation.FoldIndex or ShaderOperation.FoldAccumulator);
    /// <summary>Reuse validation of finite numeric literals when emitting numerical Compute checks.</summary>
    public bool UsesComputeConstantProofs { get; }
    public ShaderSurfaceOutputs? SurfaceOutputs {get;}
    public ShaderComputePairOutputs? ComputePairOutputs {get;}
    /// <summary>Local-space normal output of an authored vertex program.</summary>
    public int? VertexNormalNodeId {get;}
    private readonly ShaderGlslVarying[] glslVaryings;
    /// <summary>Declared vertex outputs or the fragment varyings used by this program.</summary>
    public ShaderGlslVarying[] GlslVaryings => [.. glslVaryings];
    internal ReadOnlySpan<ShaderGlslVarying> GlslVaryingData => glslVaryings;
    internal ShaderSourceSpan? GlslVertexSource { get; }
    public bool HasGlslVertex => GlslVertexSource is not null;
    internal ShaderSourceSpan? GlslTranslucentSource { get; }
    public bool HasGlslTranslucentMaterial => GlslTranslucentSource is not null;
    /// <summary>Maximum local-space distance between the mesh and displaced positions, if declared.</summary>
    public float? DisplacementBound { get; }
    internal bool HasMaterialVertexInterface => HasGlslVertex || glslVaryings.Length != 0 || MarksVertexUniforms;
    internal bool MarksVertexUniforms { get; }
    public int OutputNodeId { get; }
    public ShaderSemantic OutputSemantic => nodes[OutputNodeId].Semantic;
    public string CanonicalJson { get; }
    public string IrSha256 { get; }
    public ShaderParameter[] Parameters => [.. parameters];
    public ShaderNodeInspection[] Nodes => nodes.Select(node => new ShaderNodeInspection(node.Id, node.Operation.ToString(), node.Type,
        node.Semantic, [.. node.Arguments], [.. node.Values], node.Name, node.Source)).ToArray();
    public ShaderNativeFunction[] NativeFunctions => nativeFunctions.Select(ShaderTypes.Copy).ToArray();
    public ShaderGraphFunction[] GraphFunctions => graphFunctions.Select(f => f.Copy()).ToArray();
    internal IReadOnlyList<ShaderGraphFunction> GraphFunctionData => graphFunctions;
    public int TotalNodeCount => checked(nodes.Length + graphFunctions.Sum(f => f.NodeData.Length));
    public ShaderResourceBinding[] Resources => [.. resources];
    internal ReadOnlySpan<ShaderNode> NodeData => nodes;
    internal IReadOnlySet<string>? ThreeComparisonDepthNames { get; }
    internal ReadOnlySpan<ShaderNativeFunction> NativeData => nativeFunctions;
    internal ReadOnlySpan<ShaderResourceBinding> ResourceData => resources;
    internal ShaderProgram(string entry, int output, ShaderNode[] nodes, ShaderNativeFunction[] functions,ShaderStage stage=ShaderStage.Compute,
        ShaderResourceBinding[]? resources = null,ShaderSurfaceOutputs? surfaceOutputs=null,ShaderComputePairOutputs? computePairOutputs=null,
        bool usesOutlinedComputeValidation=false, bool usesComputeConstantProofs=false,string[]? outlinedComputeNativeFunctions=null,
        ShaderComponentDeclaration[]? componentDeclarations=null,ShaderCapacity capacity=ShaderCapacity.Standard,long inputBudgetBytes=2097152,bool usesDeviceMaterialAbi=false,ColorOutputEncoding colorOutputEncoding=ColorOutputEncoding.SceneLinear,ShaderDiagnostic[]? authoringWarnings=null,ShaderNumericChecks numericChecks=ShaderNumericChecks.PerNode,ShaderGraphFunction[]? graphFunctions=null,int? vertexNormalNodeId=null,
        ShaderSourceSpan? glslVertexSource=null,ShaderGlslVarying[]? glslVaryings=null,bool marksVertexUniforms=false,float? displacementBound=null,ShaderSourceSpan? glslTranslucentSource=null,ShaderSourceSpan? glslPassSource=null,bool usesGlslPostView=false,NumericTextureLayout numericTarget=default,
        ShaderProgram? threeShadowCoverage = null, bool automaticBudget = false, bool fullscreenFragment = false)
    {
        if (fullscreenFragment && stage != ShaderStage.Compute)
            throw new RenderContractException("SHADER_FULLSCREEN_STAGE");
        FullscreenFragment = fullscreenFragment;
        if(glslTranslucentSource is not null&&(stage!=ShaderStage.Fragment||surfaceOutputs is null||surfaceOutputs.Temporal is not null||
            !MaterialShaderAuthoring.IsPremultipliedEntry(entry)||MaterialShaderAuthoring.IsTemporalEntry(entry)))
            throw new RenderContractException("MATERIAL_GLSL_TRANSLUCENT_BLEND_REQUIRED",MaterialShaderAuthoring.GlslTranslucentSupport);
        GlslTranslucentSource=glslTranslucentSource;
        if(!Enum.IsDefined(numericChecks) || numericChecks != ShaderNumericChecks.PerNode &&
            glslTranslucentSource is null &&
            !(stage == ShaderStage.Compute && surfaceOutputs is null && computePairOutputs is null
                || stage == ShaderStage.Vertex && glslVertexSource is not null && surfaceOutputs is null
                || stage == ShaderStage.Fragment && surfaceOutputs is { Temporal: null } &&
                   (MaterialShaderAuthoring.IsGlslOpaqueEntry(entry) ||
                    numericChecks is ShaderNumericChecks.ThreeGpu or ShaderNumericChecks.ThreeDiagnostic &&
                    (MaterialShaderAuthoring.IsMaskedEntry(entry) || usesDeviceMaterialAbi && MaterialShaderAuthoring.IsForwardPremultipliedEntry(entry)))))
            throw new RenderContractException("SHADER_NUMERIC_CHECKS_SCOPE");
        NumericChecks=numericChecks;
        if(!Enum.IsDefined(colorOutputEncoding))throw new RenderContractException("COLOR_OUTPUT_ENCODING_UNSUPPORTED");
        if(colorOutputEncoding==ColorOutputEncoding.DisplaySrgb&&(stage!=ShaderStage.Compute||surfaceOutputs is not null||computePairOutputs is not null))throw new RenderContractException("COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED");
        ColorOutputEncoding=colorOutputEncoding;
        this.authoringWarnings=authoringWarnings?.ToArray()??[];
        Capacity=capacity;InputBudgetBytes=inputBudgetBytes;UsesDeviceMaterialAbi=usesDeviceMaterialAbi;
        if(usesDeviceMaterialAbi&&(capacity!=ShaderCapacity.DeviceBudget||stage!=ShaderStage.Fragment||surfaceOutputs is null))throw new RenderContractException("SHADER_MATERIAL_DEVICE_ABI");
        ValidateInputBudget(capacity, inputBudgetBytes);
        // Keep the historical serialization and dependency keys for small implicit Three graphs.
        if (automaticBudget && inputBudgetBytes > LegacyInputBytes)
        {
            AutomaticLimit = inputBudgetBytes;
            InputBudgetBytes = LegacyInputBytes;
        }
        if(!Enum.IsDefined(stage))throw ShaderErrors.Fail("SHADER_STAGE_UNSUPPORTED","Unknown Shader stage.");
        if(usesOutlinedComputeValidation&&stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_COMPUTE_VALIDATION_STAGE","Outlined Compute validation requires the Compute stage.",actual:stage.ToString());
        string[] selected=outlinedComputeNativeFunctions is null?[]:outlinedComputeNativeFunctions.ToArray();
        if(capacity!=ShaderCapacity.DeviceBudget&&selected.Length>ShaderGraphBuilder.MaximumNativeFunctions || selected.Any(name=>!ShaderTypes.Identifier(name))
            || selected.Distinct(StringComparer.Ordinal).Count()!=selected.Length)
            throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_NAMES","Outlined Native names must be unique bounded identifiers, at most 32.");
        if(selected.Length!=0&&stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_STAGE","Outlined Native functions require the Compute stage.",actual:stage.ToString());
        foreach(string name in selected)
        {
            var function=functions.FirstOrDefault(function=>function.Name==name);
            if(function is null)throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_UNDEFINED","An outlined Native function must be declared.",actual:name);
            if(!function.Stages.Contains(ShaderStage.Compute))throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_STAGE","An outlined Native function must support Compute.",actual:name);
        }
        this.outlinedComputeNativeFunctions=selected.Order(StringComparer.Ordinal).ToArray();
        HasComponentAuthoringMetadata = componentDeclarations is not null;
        this.componentDeclarations = componentDeclarations?.Select(ShaderAuthoringInspection.Copy).ToArray() ?? [];
        EntryPoint = entry; OutputNodeId = output;Stage=stage;SurfaceOutputs=surfaceOutputs;ComputePairOutputs=computePairOutputs;VertexNormalNodeId=vertexNormalNodeId;
        GlslVertexSource=glslVertexSource;
        if(displacementBound is {} bound)
        {
            if(stage!=ShaderStage.Vertex||glslVertexSource is null)
                throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_DISPLACEMENT_BOUND","A displacement bound requires a GLSL vertex program.");
            ShaderGlslCompiler.ValidateDisplacementBound(bound,glslVertexSource);
        }
        DisplacementBound=displacementBound;
        this.glslVaryings=glslVaryings?.ToArray()??[];
        MarksVertexUniforms=marksVertexUniforms;
        UsesOutlinedComputeValidation=usesOutlinedComputeValidation;
        if(usesComputeConstantProofs&&stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_COMPUTE_PROOF_STAGE","Finite literal proof reuse requires the Compute stage.",actual:stage.ToString());
        UsesComputeConstantProofs=usesComputeConstantProofs;
        this.nodes = nodes.Select(node => node with { Arguments = [.. node.Arguments], Values = [.. node.Values] }).ToArray();
        HashSet<string>? comparisonDepthNames = null;
        foreach (var node in this.nodes)
            if (node is { Operation: ShaderOperation.ThreeDepthCompare, Name: { } depthName })
                (comparisonDepthNames ??= new(StringComparer.Ordinal)).Add(depthName);
        ThreeComparisonDepthNames = comparisonDepthNames;
        if(colorOutputEncoding==ColorOutputEncoding.DisplaySrgb&&(output<0||output>=this.nodes.Length||this.nodes[output].Semantic!=ShaderSemantic.LinearColor))throw new RenderContractException("COLOR_OUTPUT_DISPLAY_COLOR_REQUIRED");
        nativeFunctions = functions.Select(ShaderTypes.Copy).ToArray();
        this.graphFunctions = graphFunctions?.Select(f => f.Copy()).ToArray() ?? [];
        this.resources = resources is null ? [] : resources.OrderBy(resource => resource.Name, StringComparer.Ordinal).ToArray();
        UsesUniformIndex = this.nodes.Any(n => n.Operation == ShaderOperation.UniformIndex);
        parameters = this.nodes.Where(node => node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)
            .Select(node => new ShaderParameter(node.Name!, node.Type, node.Semantic, node.Operation == ShaderOperation.Input ? "input" : "uniform")).ToArray();
        GlslPassSource = glslPassSource;
        NumericTarget = numericTarget;
        if (numericTarget.IsExtended && !IsGlslPass)
            throw ShaderErrors.Fail("SHADER_NUMERIC_TARGET_STAGE", "An extended numerical target requires CompilePass.");
        if (IsGlslPass && (Stage != ShaderStage.Compute || OutputSemantic != ShaderSemantic.None ||
            SurfaceOutputs is not null || NumericTarget.IsExtended && ComputePairOutputs is not null || ColorOutputEncoding != ColorOutputEncoding.SceneLinear))
            throw new RenderContractException("SHADER_GLSL_PASS_OUTPUT", "Build raw RGBA Compute results from CompilePass or CompilePassPair.");
        if (usesGlslPostView && (IsGlslPass || Stage != ShaderStage.Compute || ComputePairOutputs is not null ||
            OutputSemantic != ShaderSemantic.LinearColor || !RenderViewInputs.RequiresView(this)))
            throw ShaderErrors.Fail("SHADER_GLSL_POST_VIEW", "GLSL post view inputs require a Color output using current view coordinates.");
        UsesGlslPostView = usesGlslPostView;
        if (threeShadowCoverage is { } coverage && (!CanPairThreeCutout(coverage) || !UsesGlslRuntimeControl))
            throw ShaderErrors.Fail("SHADER_GLSL_CUTOUT_PAIR", "Color and shadow cutout programs must use the same material bindings and compatible fragment outputs.");
        ThreeShadowCoverage = threeShadowCoverage;
        CanonicalJson = ShaderJson.Write(this);
        if (capacity == ShaderCapacity.DeviceBudget)
        {
            int bytes = System.Text.Encoding.UTF8.GetByteCount(CanonicalJson);
            if (AutomaticLimit > 0 && (bytes > LegacyInputBytes || threeShadowCoverage?.ExtendedBudget == true))
            {
                InputBudgetBytes = AutomaticLimit;
                CanonicalJson = ShaderJson.Write(this);
                bytes = System.Text.Encoding.UTF8.GetByteCount(CanonicalJson);
            }
            RenderDeclarationBudget.Check(bytes, InputBudgetBytes);
        }
        IrSha256 = ShaderTypes.Hash(CanonicalJson);
    }

    // The generated source or SPIR-V can outgrow a small IR. Only an implicit budget may be promoted.
    internal bool CanExpand => AutomaticLimit > InputBudgetBytes;
    internal ShaderProgram ExpandForCook() => !CanExpand ? this :
        new ShaderProgram(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions,
            HasComponentAuthoringMetadata ? componentDeclarations : null, Capacity, AutomaticLimit, UsesDeviceMaterialAbi,
            ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions, VertexNormalNodeId, GlslVertexSource,
            glslVaryings, MarksVertexUniforms, DisplacementBound, GlslTranslucentSource, GlslPassSource, UsesGlslPostView,
            NumericTarget, ThreeShadowCoverage) { DevelopmentCheckedFunction = DevelopmentCheckedFunction };

    internal bool CanPairThreeCutout(ShaderProgram coverage) =>
        coverage.ThreeShadowCoverage is null && UsesDeviceMaterialAbi && coverage.UsesDeviceMaterialAbi &&
        ThreeVertexInputs.IsThreeProgram(this) && ThreeVertexInputs.IsThreeProgram(coverage) &&
        MaterialShaderAuthoring.IsGlslDiscard(this) && MaterialShaderAuthoring.IsGlslDiscard(coverage) &&
        SurfaceOutputs is { Raster: null, Physical: null, Temporal: null, FragmentDepth: null } &&
        coverage.SurfaceOutputs is { Raster: null, Physical: null, Temporal: null, FragmentDepth: null } &&
        EntryPoint == coverage.EntryPoint && NumericChecks == coverage.NumericChecks &&
        resources.SequenceEqual(coverage.resources) &&
        parameters.Where(p => p.Kind == "uniform").SequenceEqual(coverage.parameters.Where(p => p.Kind == "uniform")) &&
        glslVaryings.Select(v => (v.Name, v.Type, v.Flat, v.Centroid)).SequenceEqual(coverage.glslVaryings.Select(v => (v.Name, v.Type, v.Flat, v.Centroid))) &&
        !coverage.nodes.Any(n => ShaderGlslControl.IsOperation(n) && n.Name == "discard-coverage");

    internal ShaderProgram WithThreeShadowCoverage(ShaderProgram? coverage, ShaderDiagnostic? notice = null)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs,
            componentDeclarations: HasComponentAuthoringMetadata ? componentDeclarations : null,
            capacity: Capacity, inputBudgetBytes: ConstructionBudget, automaticBudget: CanExpand, usesDeviceMaterialAbi: UsesDeviceMaterialAbi,
            authoringWarnings: notice is null ? authoringWarnings :
                [.. authoringWarnings.Where(d => !ShaderAuthoringInspection.IsEager(d)), notice],
            numericChecks: NumericChecks, graphFunctions: graphFunctions, glslVaryings: glslVaryings,
            threeShadowCoverage: coverage);
    public static ShaderProgram ParseJson(string json) => ShaderJson.Read(json);
    // Used only for an already-built fixed convenience recipe when it is attached to
    // an explicitly budgeted scene. The typed declaration and authoring receipts are retained.
    internal ShaderProgram WithDeviceBudget()
        => Capacity == ShaderCapacity.DeviceBudget ? this : new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage,
            resources, SurfaceOutputs, ComputePairOutputs, UsesOutlinedComputeValidation, UsesComputeConstantProofs,
            outlinedComputeNativeFunctions, HasComponentAuthoringMetadata ? componentDeclarations : null,
            ShaderCapacity.DeviceBudget, InputBudgetBytes, UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions,VertexNormalNodeId,GlslVertexSource,glslVaryings,MarksVertexUniforms,DisplacementBound,GlslTranslucentSource,GlslPassSource,UsesGlslPostView,NumericTarget, fullscreenFragment: FullscreenFragment);
    internal ShaderProgram WithColorOutputEncoding(ColorOutputEncoding encoding)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions,
            HasComponentAuthoringMetadata ? componentDeclarations : null, Capacity, ConstructionBudget, UsesDeviceMaterialAbi, encoding, authoringWarnings, NumericChecks, graphFunctions,VertexNormalNodeId,GlslVertexSource,glslVaryings,MarksVertexUniforms,DisplacementBound,GlslTranslucentSource,GlslPassSource,UsesGlslPostView,NumericTarget, automaticBudget: CanExpand, fullscreenFragment: FullscreenFragment);
    internal ShaderProgram WithNumericChecks(ShaderNumericChecks checks, string? developmentCheckedFunction = null)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs, UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, HasComponentAuthoringMetadata ? componentDeclarations : null, Capacity, ConstructionBudget, UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, checks, graphFunctions,VertexNormalNodeId,GlslVertexSource,glslVaryings,MarksVertexUniforms,DisplacementBound,GlslTranslucentSource,GlslPassSource,UsesGlslPostView,NumericTarget,
            threeShadowCoverage: ThreeShadowCoverage?.WithNumericChecks(checks, developmentCheckedFunction), automaticBudget: CanExpand, fullscreenFragment: FullscreenFragment)
        { DevelopmentCheckedFunction = developmentCheckedFunction };

    internal ShaderProgram WithNumericTextures(ShaderResourceBinding[] bindings, NumericTextureLayout target)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, bindings, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions,
            HasComponentAuthoringMetadata ? componentDeclarations : null, Capacity, ConstructionBudget,
            UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions,
            VertexNormalNodeId, GlslVertexSource, glslVaryings, MarksVertexUniforms, DisplacementBound,
            GlslTranslucentSource, GlslPassSource, UsesGlslPostView, target, automaticBudget: CanExpand, fullscreenFragment: FullscreenFragment);
    internal ShaderProgram WithGlslPostView()
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, null,
            Capacity, InputBudgetBytes, UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks,
            graphFunctions, usesGlslPostView: true, fullscreenFragment: FullscreenFragment);
    internal ShaderProgram WithGlslPhysical(ShaderPhysicalSurfaceOutputs physical)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs! with { Physical = physical }, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, null, Capacity, InputBudgetBytes,
            UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions, VertexNormalNodeId, GlslVertexSource,
            glslVaryings, MarksVertexUniforms, DisplacementBound, GlslTranslucentSource, GlslPassSource, UsesGlslPostView, NumericTarget);
    internal ShaderProgram WithGlslFragmentDepth(int node)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, SurfaceOutputs! with { FragmentDepth = node }, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, null, Capacity, InputBudgetBytes,
            UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions, VertexNormalNodeId, GlslVertexSource,
            glslVaryings, MarksVertexUniforms, DisplacementBound, GlslTranslucentSource, GlslPassSource, UsesGlslPostView, NumericTarget);
    internal ShaderProgram WithRasterOutputs(ShaderRasterOutputs? raster) => WithSurfaceOutputs(SurfaceOutputs! with { Raster = raster });
    internal ShaderProgram WithThreePbrFactors(int? factors) => WithSurfaceOutputs(SurfaceOutputs! with { ThreePbrFactors = factors });
    private ShaderProgram WithSurfaceOutputs(ShaderSurfaceOutputs surface)
        => new(EntryPoint, OutputNodeId, nodes, nativeFunctions, Stage, resources, surface, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions,
            HasComponentAuthoringMetadata ? componentDeclarations : null, Capacity, ConstructionBudget, UsesDeviceMaterialAbi,
            ColorOutputEncoding, AuthoringWarnings, NumericChecks, graphFunctions, VertexNormalNodeId, GlslVertexSource,
            glslVaryings, MarksVertexUniforms, DisplacementBound, GlslTranslucentSource, GlslPassSource, UsesGlslPostView, NumericTarget, automaticBudget: CanExpand, fullscreenFragment: FullscreenFragment)
        { DevelopmentCheckedFunction = DevelopmentCheckedFunction };
    internal ShaderProgram WithGlslPass(ShaderNode[] restoredNodes, ShaderSourceSpan origin)
        => new(EntryPoint, OutputNodeId, restoredNodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, null, Capacity,
            InputBudgetBytes, UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, NumericChecks, graphFunctions,
            VertexNormalNodeId, GlslVertexSource, glslVaryings, MarksVertexUniforms, DisplacementBound, GlslTranslucentSource, origin, fullscreenFragment: FullscreenFragment);

    internal ShaderProgram WithGlslTranslucentMaterial(ShaderNode[] restoredNodes,ShaderSourceSpan origin,ShaderNumericChecks checks)
        =>new(EntryPoint,OutputNodeId,restoredNodes,nativeFunctions,Stage,resources,SurfaceOutputs,ComputePairOutputs,
            UsesOutlinedComputeValidation,UsesComputeConstantProofs,outlinedComputeNativeFunctions,null,Capacity,
            InputBudgetBytes,UsesDeviceMaterialAbi,ColorOutputEncoding,authoringWarnings,checks,graphFunctions,
            VertexNormalNodeId,GlslVertexSource,glslVaryings,MarksVertexUniforms,DisplacementBound,origin);
    internal ShaderProgram WithMaterialVertexInterface(ShaderNode[] restoredNodes, ShaderSourceSpan? origin,
        ShaderGlslVarying[] varyings, bool vertexUniforms, ShaderNumericChecks checks,float? displacementBound)
        => new(EntryPoint, OutputNodeId, restoredNodes, nativeFunctions, Stage, resources, SurfaceOutputs, ComputePairOutputs,
            UsesOutlinedComputeValidation, UsesComputeConstantProofs, outlinedComputeNativeFunctions, null, Capacity,
            InputBudgetBytes, UsesDeviceMaterialAbi, ColorOutputEncoding, authoringWarnings, checks, graphFunctions,
            VertexNormalNodeId, origin, varyings, vertexUniforms, displacementBound);
}

public sealed record ShaderTargetProfile(string CompilerId = "slang-2026.19", string Backend = "spirv", string Profile = "spirv_1_3",
    string[]? Capabilities = null);
public sealed record ShaderPackageManifest(int SchemaVersion, string IrSha256, string SourceSha256, string CacheKey,
    string CompilerId, string Backend, string Profile, string BindingAbi, string EntryPoint, string Stage,
    ShaderSemantic OutputSemantic, ShaderParameter[] Parameters, string[] Capabilities)
{public ShaderSurfaceOutputs? SurfaceOutputs{get;init;}public ShaderComputePairOutputs? ComputePairOutputs{get;init;}}

/// <summary>Generation evidence, not a claim that a compiler, Reflection or GPU execution has succeeded.</summary>
public sealed class ShaderBuildResult
{
    private readonly ShaderDiagnostic[] diagnostics;
    private readonly ShaderSourceMapEntry[] sourceMap;
    private readonly ShaderPackageManifest? manifest;
    public bool Success => manifest is not null && diagnostics.All(diagnostic => diagnostic.Severity != "error");
    public string GeneratedSource { get; }
    public ShaderDiagnostic[] Diagnostics => [.. diagnostics];
    public ShaderSourceMapEntry[] SourceMap => [.. sourceMap];
    public ShaderPackageManifest? Manifest => manifest is null ? null : manifest with { Parameters = [.. manifest.Parameters], Capabilities = [.. manifest.Capabilities] };
    internal ShaderBuildResult(string source, ShaderSourceMapEntry[] map, ShaderDiagnostic[] diagnostics, ShaderPackageManifest? manifest)
    { GeneratedSource = source; sourceMap = [.. map]; this.diagnostics = [.. diagnostics]; this.manifest = manifest; }
    public ShaderDiagnostic CompilerDiagnostic(string message, int generatedLine, string code = "SHADER_COMPILER")
    {
        ShaderSourceMapEntry? origin = sourceMap.FirstOrDefault(item => generatedLine >= item.GeneratedLineStart && generatedLine <= item.GeneratedLineEnd);
        return ShaderErrors.Diagnostic(code, message, origin?.NodeId, origin?.Source,
            hint: "Inspect the generated line and its original C# node. The active package must remain unchanged.");
    }
    public string ManifestJson => manifest is null ? "null" : ShaderJson.Manifest(manifest);
    public string DiagnosticsJson => ShaderJson.Diagnostics(diagnostics);
    public string SourceMapJson => ShaderJson.SourceMap(sourceMap);
}

internal static class ShaderTypes
{
    internal static ShaderValueType Type<T>() where T : struct => typeof(T) == typeof(ShaderFloat) ? ShaderValueType.Float
        : typeof(T) == typeof(ShaderFloat2) ? ShaderValueType.Float2 : typeof(T) == typeof(ShaderFloat3) ? ShaderValueType.Float3
        : typeof(T) == typeof(ShaderFloat4) ? ShaderValueType.Float4 : typeof(T) == typeof(ShaderBool) ? ShaderValueType.Bool
        : throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED", "This CLR type is not a supported GPU value tag.", actual: typeof(T).Name);
    internal static string Slang(ShaderValueType type) => type switch
    { ShaderValueType.Float => "float", ShaderValueType.Float2 => "float2", ShaderValueType.Float3 => "float3", ShaderValueType.Float4 => "float4", ShaderValueType.Bool => "bool", _ when ShaderGlslTypedNumeric.Extended(type) && Enum.IsDefined(type) => type.ToString().ToLowerInvariant(), _ => throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED", "Unknown value type.") };
    internal static bool Numeric(ShaderValueType type) => type is >= ShaderValueType.Float and <= ShaderValueType.Float4;
    internal static int Components(ShaderValueType type) => type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 or ShaderValueType.Int2 or ShaderValueType.UInt2 or ShaderValueType.Bool2 => 2, ShaderValueType.Float3 or ShaderValueType.Int3 or ShaderValueType.UInt3 or ShaderValueType.Bool3 => 3, ShaderValueType.Float4 or ShaderValueType.Int4 or ShaderValueType.UInt4 or ShaderValueType.Bool4 => 4, _ => 1 };
    internal static bool Identifier(string? value) => value is { Length: > 0 and <= 64 } && (char.IsAsciiLetter(value[0]) || value[0] == '_') && value.All(character => char.IsAsciiLetterOrDigit(character) || character == '_')
        && !value.StartsWith("_engine", StringComparison.Ordinal) && !Reserved.Contains(value);
    private static readonly HashSet<string> Reserved = ["float", "float2", "float3", "float4", "bool", "int", "uint", "void", "return", "if", "else", "for", "while", "struct", "true", "false", "cbuffer", "register", "groupshared", "static", "const", "uniform", "in", "out", "inout", "texture", "sampler", "discard", "switch", "case", "break", "continue"];
    internal static bool Capability(string? value) => value is { Length: > 0 and <= 64 } && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static ShaderNativeFunction Copy(ShaderNativeFunction value) => value with { Parameters = [.. value.Parameters], Stages = [.. value.Stages], RequiredCapabilities = [.. value.RequiredCapabilities] };
}

internal static class ShaderErrors
{
    internal static ShaderBuildException Fail(string code, string message, ShaderNode? node = null, string? expected = null, string? actual = null,
        string? hint = null, ShaderSourceSpan? source = null) => new(Diagnostic(code, message, node?.Id, node?.Source??source, expected, actual, hint));
    internal static ShaderDiagnostic Diagnostic(string code, string message, int? nodeId = null, ShaderSourceSpan? source = null,
        string? expected = null, string? actual = null, string? hint = null)
    {
        ShaderSourceSpan? boundedSource = source is null ? null : new(Clip(source.File, 4096) ?? "<unknown>", Math.Max(0, source.Line),
            Math.Max(0, source.Column), Clip(source.Symbol, 4096) ?? "");
        return new(Clip(code, 64)!, "error", Clip(message, 4096)!, nodeId, boundedSource, Clip(expected, 1024), Clip(actual, 1024), Clip(hint, 4096));
    }
    private static string? Clip(string? value, int limit)
    {
        if (value is null || value.Length <= limit) return value;
        int end = limit - 1; if (char.IsHighSurrogate(value[end - 1])) end--;
        return value[..end] + "…";
    }
}
