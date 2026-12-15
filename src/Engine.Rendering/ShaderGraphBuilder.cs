using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

/// <summary>Bounded construction of pure Compute expressions. The object is a development/build-time graph, not frame storage.</summary>
public sealed partial class ShaderGraphBuilder
{
    public const int MaximumNodes = 4096;
    public const int MaximumParameters = 64;
    public const int MaximumNativeFunctions = 32;
    public const int MaximumResources = 8;
    public const string SampledBindingAbi = "engine-sampled-color-64-v1";
    public const string NumericComponentsCapability = "numeric-components-v1";
    public const string ComputeNativeFunctionsCapability = "compute-native-function-calls-v1";
    private readonly List<ShaderNode> nodes = [];
    private readonly Dictionary<string, ShaderNativeFunction> functions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ShaderResourceBinding> resources = new(StringComparer.Ordinal);
    private readonly HashSet<string> symbols = new(StringComparer.Ordinal);
    private bool frozen;
    private int? displayColorOutput;
    private readonly Dictionary<int,ShaderSourceSpan> glslEncodedResults = new();
    private readonly Dictionary<int,ShaderSourceSpan> outputWarnings = new();
    internal void NoteGlslEncodedResult(ShaderExpr<ShaderFloat4> result,ShaderSourceSpan span)=>glslEncodedResults[result.NodeId]=span;
    internal void CheckGlslColorOutput(ShaderExpr<ShaderFloat4> rgba,ShaderExpr<ShaderFloat4> output,ColorOutputEncoding encoding)
    {
        if(encoding==ColorOutputEncoding.SceneLinear&&glslEncodedResults.TryGetValue(rgba.NodeId,out var source))
            outputWarnings[output.NodeId]=source;
    }
    internal void DeclareColorOutput(ShaderExpr<ShaderFloat4> output,ColorOutputEncoding encoding)
    {
        Mutable();var node=Own(output);
        if(!Enum.IsDefined(encoding))throw new RenderContractException("COLOR_OUTPUT_ENCODING_UNSUPPORTED");
        if(encoding==ColorOutputEncoding.DisplaySrgb){if(displayColorOutput is not null)throw new RenderContractException("COLOR_OUTPUT_ENCODING_DUPLICATE");displayColorOutput=node.Id;}
    }
    private bool usesOutlinedComputeValidation;
    private bool usesComputeConstantProofs;
    private readonly HashSet<string> outlinedComputeNativeFunctions = new(StringComparer.Ordinal);
    private bool conditionalConstructionFailed;
    private int conditionalConstructionDepth;
    private readonly List<(int Start,int End)> closedConditionalBodies = [];
    /// <summary>Keep built-in Compute finite checks, exponential checks, guarded division and raw-buffer reads
    /// as function calls on the verified compiler target. Authored Native functions retain their normal policy.
    /// This explicit structural choice is retained in IR; it adds no Native function or GPU resource.</summary>
    public void OutlineComputeValidation()
    {
        Mutable(); usesOutlinedComputeValidation = true;
    }
    /// <summary>Explicitly retain calls to selected, already declared pure Native functions on the
    /// verified Compute compiler. Names are copied, bounded and unique per call; repeated selections
    /// are idempotent. Native declarations, expression checks and eager argument evaluation remain unchanged.</summary>
    public void OutlineComputeNativeFunctions(params string[] names)
    {
        Mutable();
        if(names is null || (names.Length < 1 || names.Length > NativeLimit) || names.Any(name=>!ShaderTypes.Identifier(name))
            || names.Distinct(StringComparer.Ordinal).Count()!=names.Length)
            throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_NAMES","Select one through 32 unique bounded Native identifiers.");
        foreach(string name in names)
        {
            if(!functions.TryGetValue(name,out var function))throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_UNDEFINED","An outlined Native function must already be declared.",actual:name);
            if(!function.Stages.Contains(ShaderStage.Compute))throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_STAGE","An outlined Native function must support Compute.",actual:name);
        }
        foreach(string name in names)outlinedComputeNativeFunctions.Add(name);
    }
    internal ShaderNode Node(int id) => id >= 0 && id < nodes.Count ? nodes[id] : throw ShaderErrors.Fail("SHADER_NODE_REFERENCE", "The node does not exist.");
    internal ShaderExpr<T> ReuseInput<T>(string name, ShaderSemantic semantic, ShaderSourceSpan? source = null) where T : struct
    {
        Mutable();
        var node=nodes.FirstOrDefault(n=>n.Name==name&&n.Operation is ShaderOperation.Input or ShaderOperation.Uniform);
        if(node is null)return Input<T>(name,semantic,source);
        if(node.Operation!=ShaderOperation.Input||node.Type!=ShaderTypes.Type<T>()||node.Semantic!=semantic)throw ShaderErrors.Fail("MATERIAL_INPUT_CONFLICT","The built-in input already has a different contract.",node);
        return new(this,node.Id);
    }
    /// <summary>Register a reusable explicit function once. Repeating its identical contract is allowed;
    /// a different type, meaning, expression, stage or capability under that name is rejected.</summary>
    public void EnsureNative(ShaderNativeFunction function)
    {
        if(functions.TryGetValue(function.Name,out var existing))
        {
            if(existing.ReturnType!=function.ReturnType||existing.ReturnSemantic!=function.ReturnSemantic||existing.Expression!=function.Expression||!existing.Parameters.SequenceEqual(function.Parameters)||!existing.Stages.SequenceEqual(function.Stages)||!existing.RequiredCapabilities.SequenceEqual(function.RequiredCapabilities))throw ShaderErrors.Fail("SHADER_NATIVE_CONFLICT","The reusable function name has a different contract.",actual:function.Name);
        }
        else RegisterNative(function);
    }

    public ShaderExpr<T> Input<T>(string name, ShaderSemantic semantic = ShaderSemantic.None, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
        => Parameter<T>(ShaderOperation.Input, name, semantic, Source(source, file, line));
    public ShaderExpr<T> Uniform<T>(string name, ShaderSemantic semantic = ShaderSemantic.None, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : struct
        => Parameter<T>(ShaderOperation.Uniform, name, semantic, Source(source, file, line));

    /// <summary>Opaque RGBA8 texture binding. LinearColor means sRGB texture decoding; None is a data texture.</summary>
    public ShaderSampled2D Texture2D(string name, ShaderSemantic semantic = ShaderSemantic.LinearColor)
        => Resource(name, "texture2D", ShaderValueType.Float4, semantic);
    public ShaderSampledCube TextureCube(string name)
    {var resource=Resource(name,"textureCube",ShaderValueType.Float4,ShaderSemantic.LinearColor);return new(this,resource.Binding);}
    public ShaderExpr<ShaderFloat4> SampleCube(ShaderSampledCube resource,ShaderExpr<ShaderFloat3> direction,ShaderExpr<ShaderFloat> lod,ShaderSourceSpan? source=null)
    {
        if(resource is null||!ReferenceEquals(resource.Owner,this)||!resources.TryGetValue(resource.Name,out var binding)||binding!=resource.Binding)throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER","Cube resource belongs to another graph.");
        return Append<ShaderFloat4>(ShaderOperation.SampleCube,ShaderSemantic.LinearColor,[Own(direction).Id,Own(lod).Id],[],resource.Name,source??new("<ShaderGraphBuilder.SampleCube>",Symbol:resource.Name));
    }
    internal ShaderExpr<ShaderFloat4> SampleCubeImplicit(ShaderSampledCube resource, ShaderExpr<ShaderFloat3> direction,
        ShaderSourceSpan source)
    {
        if (!ReferenceEquals(resource.Owner, this) || !resources.TryGetValue(resource.Name, out var binding) || binding != resource.Binding)
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Cube resource belongs to another graph.");
        return Append<ShaderFloat4>(ShaderOperation.SampleCube, ShaderSemantic.LinearColor, [Own(direction).Id], [1f], resource.Name, source);
    }

    internal ShaderExpr<ShaderFloat4> SampleCubeWithFootprint(ShaderSampledCube resource, ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat3> dx, ShaderExpr<ShaderFloat3> dy, ShaderSourceSpan source)
    {
        if (resource is null || !ReferenceEquals(resource.Owner, this))
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Resource belongs to another graph.", source: source);
        return Append<ShaderFloat4>(ShaderOperation.SampleCube, ShaderSemantic.LinearColor,
            [Own(direction).Id, Own(dx).Id, Own(dy).Id], [1f], resource.Name, source);
    }

    /// <summary>Float4 render-extent color buffer binding. Sampling color space must match its producing pass.</summary>
    public ShaderSampled2D ColorBuffer(string name, ShaderSemantic semantic = ShaderSemantic.LinearColor)
        => Resource(name, "colorBuffer", ShaderValueType.Float4, semantic);
    /// <summary>Float4 numerical data buffer with its own producer extent; sampling declares an explicit read.</summary>
    public ShaderSampled2D StorageBuffer(string name) => Resource(name, "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None);
    /// <summary>Describe the storage of a separately authored GLSL sampler. The bound target or data texture must match this layout.</summary>
    public ShaderSampled2D StorageBuffer(string name, TextureMipFilter mipFilter, bool halfFloat = false)
    {
        if (!Enum.IsDefined(mipFilter)) throw new RenderContractException("SHADER_NUMERIC_TEXTURE_LAYOUT");
        return StorageBuffer(name, new NumericTextureLayout(halfFloat, mipFilter));
    }
    internal ShaderSampled2D StorageBuffer(string name, NumericTextureLayout layout)
        => Resource(name, "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None, layout);
    /// <summary>Read one raw base-level numerical texel. Coordinates are Float2/None integer texel indices;
    /// finite nonnegative x/y strictly inside the resolved extent are required. No LOD, filter, addressing or interpolation is applied.
    /// The storageBuffer must belong to this graph. Missing packed channels are zero and invalid runtime coordinates reject the GPU candidate.</summary>
    public ShaderExpr<ShaderFloat4> LoadBufferTexel(ShaderSampled2D buffer, ShaderExpr<ShaderFloat2> texel,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(buffer);
        if (binding.Kind != "storageBuffer" || binding.Type != ShaderValueType.Float4 || binding.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("SHADER_BUFFER_TEXEL_RESOURCE", "LoadBufferTexel requires a same-owner numerical storageBuffer resource.", actual: binding.Kind);
        var coordinate = Own(texel);
        if (coordinate.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("SHADER_BUFFER_TEXEL_COORDINATE", "Raw texel indices must be Float2 with semantic None.", coordinate);
        var at = Source(source, file, line);
        if (binding.HasTexelLevel)
            return LoadBufferTexel(buffer, texel, Constant(0f, at), at);
        return Append<ShaderFloat4>(ShaderOperation.SampleBufferTexel, ShaderSemantic.None, [coordinate.Id], [], binding.Name, at);
    }
    internal ShaderExpr<ShaderFloat2> ThreeTargetSize(ShaderSampled2D target, ShaderSourceSpan source)
        => Append<ShaderFloat2>(ShaderOperation.BufferExtent, ShaderSemantic.None, [], [], Own(target).Name, source);
    internal ShaderExpr<ShaderFloat4> ThreeTargetTexel(ShaderSampled2D target, ShaderExpr<ShaderFloat2> pixel, ShaderSourceSpan source)
        => Append<ShaderFloat4>(ShaderOperation.SampleBufferTexel, ShaderSemantic.None, [Own(pixel).Id], [], Own(target).Name, source);
    internal ShaderExpr<ShaderFloat2> BufferExtent(ShaderSampled2D buffer, ShaderSourceSpan source)
    {
        var binding = Own(buffer);
        if (binding.Kind != "storageBuffer")
            throw ShaderErrors.Fail("SHADER_BUFFER_TEXEL_RESOURCE", "Buffer extent requires a numerical storageBuffer resource.", actual: binding.Kind);
        if (binding.HasTexelLevel)
            return BufferExtent(buffer, Constant(0f, source), source);
        return Append<ShaderFloat2>(ShaderOperation.BufferExtent, ShaderSemantic.None, [], [], binding.Name, source);
    }
    internal ShaderExpr<ShaderFloat2> BufferExtent(ShaderSampled2D buffer, ShaderExpr<ShaderFloat> lod, ShaderSourceSpan source)
        => Append<ShaderFloat2>(ShaderOperation.BufferExtent, ShaderSemantic.None, [Own(lod).Id], [], Own(buffer).Name, source);

    internal ShaderExpr<ShaderFloat4> LoadBufferTexel(ShaderSampled2D buffer, ShaderExpr<ShaderFloat2> texel,
        ShaderExpr<ShaderFloat> lod, ShaderSourceSpan source)
        => Append<ShaderFloat4>(ShaderOperation.SampleBufferTexel, ShaderSemantic.None, [Own(texel).Id, Own(lod).Id], [], Own(buffer).Name, source);

    internal ShaderExpr<T> FragmentDerivativeX<T>(ShaderExpr<T> value, ShaderSourceSpan source) where T : struct
        => Append<T>(ShaderOperation.FragmentDerivativeX, ShaderSemantic.None, [Own(value).Id], [], null, source);
    internal ShaderExpr<T> FragmentDerivativeY<T>(ShaderExpr<T> value, ShaderSourceSpan source) where T : struct
        => Append<T>(ShaderOperation.FragmentDerivativeY, ShaderSemantic.None, [Own(value).Id], [], null, source);

    internal ShaderExpr<ShaderFloat> TextureFootprintLod(ShaderSampled2D sampler, ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan source)
    {
        var extent = BufferExtent(sampler, Constant(0f, source), source);
        var dx = Multiply(FragmentDerivativeX(uv, source), extent, source);
        var dy = Multiply(FragmentDerivativeY(uv, source), extent, source);
        return Append<ShaderFloat>(ShaderOperation.TextureFootprintLod, ShaderSemantic.None, [dx.NodeId, dy.NodeId], [], null, source);
    }

    internal ShaderExpr<T> GlslDerivative<T>(ShaderExpr<T> value, bool x, ShaderSourceSpan source) where T : struct
        => Append<T>(x ? ShaderOperation.GlslDerivativeX : ShaderOperation.GlslDerivativeY,
            ShaderSemantic.None, [Own(value).Id], [], null, source);

    internal ShaderExpr<ShaderFloat> GlslGradientLod(ShaderSampled2D sampler,
        ShaderExpr<ShaderFloat2> dx, ShaderExpr<ShaderFloat2> dy, ShaderSourceSpan source)
    {
        if (Own(sampler).NumericTexture.MipFilter == TextureMipFilter.None)
            return Append<ShaderFloat>(ShaderOperation.GlslGradientLod, ShaderSemantic.None, [], [], null, source);

        var extent = BufferExtent(sampler, Constant(0f, source), source);
        var scaledX = Multiply(dx, extent, source);
        var scaledY = Multiply(dy, extent, source);
        return Append<ShaderFloat>(ShaderOperation.GlslGradientLod, ShaderSemantic.None,
            [scaledX.NodeId, scaledY.NodeId], [], null, source);
    }

    /// <summary>Scalar device-depth binding; normalized device depth is not linear view distance.</summary>
    public ShaderSampled2D Depth2D(string name) => Resource(name, "depth2D", ShaderValueType.Float, ShaderSemantic.None);
    /// <summary>Same-frame final unit World Normal. Background is zero; sample Depth at the same UV to establish validity.</summary>
    public ShaderSampled2D Normal2D(string name) => Resource(name, RenderSurfaceSampling.NormalKind, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
    /// <summary>Same-frame authored roughness in [0,1], before the lighting floor. Background is zero.</summary>
    public ShaderSampled2D Roughness2D(string name) => Resource(name, RenderSurfaceSampling.RoughnessKind, ShaderValueType.Float, ShaderSemantic.None);
    /// <summary>Same-frame Deferred guide Buffer; explicit nearest/clamp World Normal reader.</summary>
    public ShaderSampled2D NormalBuffer(string name) => Resource(name, RenderSurfaceSampling.NormalBufferKind, ShaderValueType.Float3, ShaderSemantic.WorldNormal);
    /// <summary>Same-frame Deferred guide Buffer; explicit nearest/clamp authored roughness reader.</summary>
    public ShaderSampled2D RoughnessBuffer(string name) => Resource(name, RenderSurfaceSampling.RoughnessBufferKind, ShaderValueType.Float, ShaderSemantic.None);
    /// <summary>Same-frame full-precision perspective-correct Surface UV; explicit nearest/clamp reader.</summary>
    public ShaderSampled2D SurfaceUvBuffer(string name) => Resource(name, RenderSurfaceSampling.SurfaceUvBufferKind, ShaderValueType.Float2, ShaderSemantic.None);
    internal ShaderSampled2D MaterialOpaqueColor()
        => MaterialSceneResource(MaterialSceneSampling.Color, ShaderSemantic.LinearColor);
    internal ShaderSampled2D MaterialOpaqueViewDepth()
        => MaterialSceneResource(MaterialSceneSampling.Depth, ShaderSemantic.None);
    internal ShaderExpr<ShaderFloat2> MaterialScreenUv()
        => ReuseInput<ShaderFloat2>(MaterialSceneSampling.ScreenUv, ShaderSemantic.None);
    internal ShaderExpr<ShaderFloat> MaterialFragmentViewDepth()
        => ReuseInput<ShaderFloat>(MaterialSceneSampling.FragmentDepth, ShaderSemantic.None);

    private ShaderSampled2D MaterialSceneResource(string kind, ShaderSemantic semantic)
        => resources.TryGetValue(kind, out var binding) && binding.Kind == kind
            ? new(this, binding) : Resource(kind, kind, ShaderValueType.Float4, semantic);

    private ShaderSampled2D Resource(string name, string kind, ShaderValueType type, ShaderSemantic semantic, NumericTextureLayout numericTexture=default,
        ThreeImageSampler? threeSampler = null)
    {
        Mutable(); Identifier(name);
        if (symbols.Contains(name)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "A parameter, function or resource already uses this name.", actual: name);
        ChargeDeclaration(256 + RenderDeclarationBudget.TextBytes(name));
        if (resources.Count >= ResourceLimit) throw ShaderErrors.Fail("SHADER_RESOURCE_BOUNDS", "The resource limit is exceeded.");
        var binding = new ShaderResourceBinding(name, kind, type, semantic) { NumericTexture = numericTexture, ThreeSampler = threeSampler }; ShaderValidation.Resource(binding);
        resources.Add(name, binding); symbols.Add(name); return new(this, binding);
    }
    public ShaderExpr<ShaderFloat4> Sample(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat> lod,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Type != ShaderValueType.Float4) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "Use SampleDepth, SampleNormal or SampleRoughness for the declared scalar/vector surface resource.", actual: binding.Kind);
        return Append<ShaderFloat4>(ShaderOperation.Sample2D, binding.Semantic, [Own(uv).Id, Own(lod).Id],
            resource.NativePostImage ? [1f] : [], binding.Name, Source(source, file, line));
    }

    internal ShaderExpr<ShaderFloat> SampleThreeDepthCompare(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat> reference, ShaderSourceSpan source)
        => Append<ShaderFloat>(ShaderOperation.ThreeDepthCompare, ShaderSemantic.None,
            [Own(uv).Id, Own(reference).Id], [], Own(resource).Name, source);
    /// <summary>Windows Vulkan Color or Compute image with the bound Texture2DAsset sampler.
    /// Select the mip explicitly with textureLod (GLSL texture in Post or Compute uses level zero).</summary>
    public ShaderSampled2D PostTexture2D(string name, ShaderSemantic semantic = ShaderSemantic.LinearColor)
    {
        var image = Texture2D(name, semantic);
        return new(this, image.Binding) { NativePostImage = true };
    }
    /// <summary>Sample an RGBA8 image in a material fragment using its footprint on screen.</summary>
    public ShaderExpr<ShaderFloat4> SampleImage(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind != "texture2D" && binding.ThreeSampler is null) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleImage requires a Texture2D image.", actual: binding.Kind);
        return Append<ShaderFloat4>(ShaderOperation.SampleImageImplicit, binding.Semantic, [Own(uv).Id], [], binding.Name, Source(source, file, line));
    }

    internal ShaderExpr<ShaderFloat4> SampleImageWithFootprint(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat2> dx, ShaderExpr<ShaderFloat2> dy, ShaderSourceSpan source)
    {
        var binding = Own(resource);
        return Append<ShaderFloat4>(ShaderOperation.SampleImageImplicit, binding.Semantic,
            [Own(uv).Id, Own(dx).Id, Own(dy).Id], [], binding.Name, source);
    }

    public ShaderExpr<ShaderFloat> SampleDepth(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind is not ("depth2D" or RenderIdentitySampling.Kind)) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleDepth requires depth2D or identityDepth2D.", actual: binding.Kind);
        int coordinate = Own(uv).Id;
        return Append<ShaderFloat>(ShaderOperation.Sample2D, ShaderSemantic.None, [coordinate, Constant(0f, source, file, line).NodeId], [], binding.Name, Source(source, file, line));
    }
    /// <summary>Nearest/clamp sampling with LOD zero. Normal coordinates remain world space.</summary>
    public ShaderExpr<ShaderFloat3> SampleNormal(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind is not(RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind)) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleNormal requires normal2D or normalBuffer.", actual: binding.Kind);
        int coordinate = Own(uv).Id;
        return Append<ShaderFloat3>(ShaderOperation.Sample2D, ShaderSemantic.WorldNormal, [coordinate, Constant(0f, source, file, line).NodeId], [], binding.Name, Source(source, file, line));
    }
    /// <summary>Nearest/clamp sampling with LOD zero. Use the same-UV Depth sample for surface validity.</summary>
    public ShaderExpr<ShaderFloat> SampleRoughness(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind is not(RenderSurfaceSampling.RoughnessKind or RenderSurfaceSampling.RoughnessBufferKind)) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleRoughness requires roughness2D or roughnessBuffer.", actual: binding.Kind);
        int coordinate = Own(uv).Id;
        return Append<ShaderFloat>(ShaderOperation.Sample2D, ShaderSemantic.None, [coordinate, Constant(0f, source, file, line).NodeId], [], binding.Name, Source(source, file, line));
    }
    /// <summary>Nearest/clamp full-precision Surface UV. Use current Depth at the same coordinate for validity.</summary>
    public ShaderExpr<ShaderFloat2> SampleSurfaceUv(ShaderSampled2D resource, ShaderExpr<ShaderFloat2> uv,
        ShaderSourceSpan? source = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        var binding = Own(resource);
        if (binding.Kind != RenderSurfaceSampling.SurfaceUvBufferKind) throw ShaderErrors.Fail("SHADER_RESOURCE_TYPE", "SampleSurfaceUv requires surfaceUvBuffer.", actual: binding.Kind);
        int coordinate = Own(uv).Id;
        return Append<ShaderFloat2>(ShaderOperation.Sample2D, ShaderSemantic.None, [coordinate, Constant(0f, source, file, line).NodeId], [], binding.Name, Source(source, file, line));
    }
    private ShaderExpr<T> Parameter<T>(ShaderOperation operation, string name, ShaderSemantic semantic, ShaderSourceSpan source) where T : struct
    {
        Mutable(); Identifier(name);
        if (symbols.Contains(name)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "A parameter or function already uses this name.", actual: name);
        if (Capacity!=ShaderCapacity.DeviceBudget && nodes.Count(node => node.Operation is ShaderOperation.Input or ShaderOperation.Uniform) >= MaximumParameters)
            throw ShaderErrors.Fail("SHADER_PARAMETER_BOUNDS", "The parameter limit is exceeded.");
        ShaderExpr<T> result = Append<T>(operation, semantic, [], [], name, source); symbols.Add(name); return result;
    }
    public ShaderExpr<ShaderFloat> Constant(float value, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderFloat>(ShaderOperation.Constant, ShaderSemantic.None, [], [value], null, Source(source, file, line));
    public ShaderExpr<ShaderFloat2> Constant(Vector2 value, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderFloat2>(ShaderOperation.Constant, ShaderSemantic.None, [], [value.X, value.Y], null, Source(source, file, line));
    public ShaderExpr<ShaderFloat3> Constant(Vector3 value, ShaderSemantic semantic = ShaderSemantic.None, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderFloat3>(ShaderOperation.Constant, semantic, [], [value.X, value.Y, value.Z], null, Source(source, file, line));
    public ShaderExpr<ShaderFloat4> Constant(Vector4 value, ShaderSemantic semantic = ShaderSemantic.None, ShaderSourceSpan? source = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Append<ShaderFloat4>(ShaderOperation.Constant, semantic, [], [value.X, value.Y, value.Z, value.W], null, Source(source, file, line));
    public ShaderExpr<ShaderBool> Constant(bool value, ShaderSourceSpan? source = null)
        => Append<ShaderBool>(ShaderOperation.Constant, ShaderSemantic.None, [], [value ? 1 : 0], null, Source(source, "", 0));

    public ShaderExpr<T> Add<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Add, a, b, source);
    public ShaderExpr<T> Subtract<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Subtract, a, b, source);
    public ShaderExpr<T> Multiply<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Multiply, a, b, source);
    public ShaderExpr<T> Divide<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Divide, a, b, source);
    public ShaderExpr<T> Max<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Max, a, b, source);
    public ShaderExpr<T> Min<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Min, a, b, source);
    private ShaderExpr<T> Binary<T>(ShaderOperation operation, ShaderExpr<T> a, ShaderExpr<T> b, ShaderSourceSpan? source) where T : struct
    {
        ShaderNode left = Own(a), right = Own(b); Numeric(left); Numeric(right); Arithmetic(left); Arithmetic(right);
        return Append<T>(operation, Merge(left, right), [left.Id, right.Id], [], null, Source(source, "", 0));
    }
    public ShaderExpr<T> Scale<T>(ShaderExpr<T> value, ShaderExpr<ShaderFloat> scalar, ShaderSourceSpan? source = null) where T : struct
    {
        ShaderNode left = Own(value), right = Own(scalar); Numeric(left); Arithmetic(left);
        return Append<T>(ShaderOperation.Scale, Merge(left, right), [left.Id, right.Id], [], null, Source(source, "", 0));
    }
    public ShaderExpr<ShaderFloat3> Broadcast(ShaderExpr<ShaderFloat> value, ShaderSourceSpan? source = null)
        => Append<ShaderFloat3>(ShaderOperation.Broadcast, ShaderSemantic.None, [Own(value).Id], [], null, Source(source, "", 0));
    public ShaderExpr<ShaderFloat3> Rgb(ShaderExpr<ShaderFloat4> value, ShaderSourceSpan? source = null)
    { ShaderNode node = Own(value); return Append<ShaderFloat3>(ShaderOperation.Rgb, node.Semantic, [node.Id], [], null, Source(source, "", 0)); }
    /// <summary>Explicit numerical Float4/None component selection for Compute or Fragment. The output tag determines the
    /// required count (1..4); indices are 0..3, may repeat and are retained in IR. No color or coordinate conversion is implied.</summary>
    public ShaderExpr<T> Components<T>(ShaderExpr<ShaderFloat4> value, params int[] components) where T : struct
    {
        Mutable(); var node = Own(value); var type = ShaderTypes.Type<T>();
        if (node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("SHADER_COMPONENTS_SEMANTIC", "Component selection requires numerical Float4/None input.", node);
        if (!ShaderTypes.Numeric(type) || components is null || components.Length != ShaderTypes.Components(type)
            || components.Any(component => component is < 0 or > 3))
            throw ShaderErrors.Fail("SHADER_COMPONENTS_INDICES", "The numeric output tag requires 1..4 indices matching its width, each within 0..3.", node);
        return Append<T>(ShaderOperation.Components, ShaderSemantic.None, [node.Id],
            components.Select(component => (float)component).ToArray(), null, new("<ShaderGraphBuilder.Components>", Symbol: "Components"));
    }
    /// <summary>Select one numerical Float4/None component (0..3) in Compute or Fragment.</summary>
    public ShaderExpr<ShaderFloat> Component(ShaderExpr<ShaderFloat4> value, int component)
        => Components<ShaderFloat>(value, component);
    public ShaderExpr<ShaderFloat4> Compose(ShaderExpr<ShaderFloat3> rgb, ShaderExpr<ShaderFloat> alpha, ShaderSourceSpan? source = null)
    { ShaderNode node = Own(rgb); return Append<ShaderFloat4>(ShaderOperation.Compose, node.Semantic, [node.Id, Own(alpha).Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<ShaderFloat> Dot(ShaderExpr<ShaderFloat3> a, ShaderExpr<ShaderFloat3> b, ShaderSourceSpan? source = null)
    { ShaderNode left = Own(a), right = Own(b); Arithmetic(left); Arithmetic(right); _ = Merge(left, right); return Append<ShaderFloat>(ShaderOperation.Dot, ShaderSemantic.None, [left.Id, right.Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<T> Lerp<T>(ShaderExpr<T> a, ShaderExpr<T> b, ShaderExpr<ShaderFloat> factor, ShaderSourceSpan? source = null) where T : struct
    { ShaderNode left = Own(a), right = Own(b); Numeric(left); Arithmetic(left); Arithmetic(right); return Append<T>(ShaderOperation.Lerp, Merge(left, right), [left.Id, right.Id, Own(factor).Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<T> Saturate<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct
    { ShaderNode node = Own(value); Numeric(node); return Append<T>(ShaderOperation.Saturate, node.Semantic, [node.Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<T> Exp<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct
    { ShaderNode node = Own(value); Numeric(node); Arithmetic(node); return Append<T>(ShaderOperation.Exp, node.Semantic, [node.Id], [], null, Source(source, "", 0)); }
    /// <summary>Component-wise transcendental operations; domains are not clamped.</summary>
    public ShaderExpr<T> Sin<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct => Transcendental(ShaderOperation.Sin, value, source);
    public ShaderExpr<T> Cos<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct => Transcendental(ShaderOperation.Cos, value, source);
    public ShaderExpr<T> Sqrt<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct => Transcendental(ShaderOperation.Sqrt, value, source);
    public ShaderExpr<T> Log<T>(ShaderExpr<T> value, ShaderSourceSpan? source = null) where T : struct => Transcendental(ShaderOperation.Log, value, source);
    public ShaderExpr<T> Atan2<T>(ShaderExpr<T> y, ShaderExpr<T> x, ShaderSourceSpan? source = null) where T : struct => Binary(ShaderOperation.Atan2, y, x, source);
    private ShaderExpr<T> Transcendental<T>(ShaderOperation operation, ShaderExpr<T> value, ShaderSourceSpan? source) where T : struct
    { ShaderNode node = Own(value); Numeric(node); Arithmetic(node); return Append<T>(operation, node.Semantic, [node.Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<T> Pow<T>(ShaderExpr<T> value, ShaderExpr<ShaderFloat> exponent, ShaderSourceSpan? source = null) where T : struct
    { ShaderNode node = Own(value); Numeric(node); Arithmetic(node); return Append<T>(ShaderOperation.Pow, node.Semantic, [node.Id, Own(exponent).Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<ShaderBool> Less(ShaderExpr<ShaderFloat> a, ShaderExpr<ShaderFloat> b, ShaderSourceSpan? source = null)
        => Append<ShaderBool>(ShaderOperation.Less, ShaderSemantic.None, [Own(a).Id, Own(b).Id], [], null, Source(source, "", 0));
    public ShaderExpr<T> Select<T>(ShaderExpr<ShaderBool> condition, ShaderExpr<T> whenTrue, ShaderExpr<T> whenFalse, ShaderSourceSpan? source = null) where T : struct
    { ShaderNode left = Own(whenTrue), right = Own(whenFalse); return Append<T>(ShaderOperation.Select, Merge(left, right), [Own(condition).Id, left.Id, right.Id], [], null, Source(source, "", 0)); }
    public ShaderExpr<ShaderFloat3> LinearToSrgb(ShaderExpr<ShaderFloat3> value, ShaderSourceSpan? source = null)
    {
        ShaderNode node = Own(value);
        if (node.Semantic != ShaderSemantic.LinearColor) throw ShaderErrors.Fail("SHADER_COLOR_SPACE", "sRGB encoding requires explicitly linear RGB.", node, "LinearColor", node.Semantic.ToString());
        return Append<ShaderFloat3>(ShaderOperation.LinearToSrgb, ShaderSemantic.SrgbColor, [node.Id], [], null, Source(source, "", 0));
    }

    /// <summary>Explicitly declare an unlabelled Float3 to be a world-space position. This is an
    /// author assertion, not a coordinate transform: the caller must already supply world coordinates.
    /// Values tagged with another meaning, including ViewPosition, are rejected. The declaration is
    /// retained as a typed identity function in the existing owned shader IR.</summary>
    public ShaderExpr<ShaderFloat3> DeclareWorldPosition(ShaderExpr<ShaderFloat3> value, ShaderSourceSpan? source = null)
    {
        ShaderNode node = Own(value);
        if (node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("SHADER_WORLD_POSITION_DECLARATION", "Declaring world position requires an unlabelled Float3; transform or use an existing world-space value explicitly.", node, "None", node.Semantic.ToString());
        const string name = "engineDeclareWorldPosition";
        EnsureNative(new(name, ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("value", ShaderValueType.Float3, ShaderSemantic.None)], "value",
            [ShaderStage.Compute, ShaderStage.Vertex, ShaderStage.Fragment], ["float32"]));
        return Call<ShaderFloat3>(name, source, ShaderValue.From(value));
    }

    public void RegisterNative(ShaderNativeFunction function)
    {
        Mutable(); ArgumentNullException.ThrowIfNull(function); Identifier(function.Name);
        ChargeDeclaration(checked(512L + RenderDeclarationBudget.TextBytes(function.Expression) + (function.Parameters?.Length??0) * 128L));
        if (functions.Count >= NativeLimit) throw new ShaderBuildException(ShaderErrors.Diagnostic("SHADER_NATIVE_BOUNDS",
            $"Registering {function.Name} would use {functions.Count + 1} Native slots; the limit is {MaximumNativeFunctions}.",
            source: function.Source ?? new("<native-expression>", Symbol: function.Name),
            expected: MaximumNativeFunctions.ToString(System.Globalization.CultureInfo.InvariantCulture), actual: (functions.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (symbols.Contains(function.Name)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "A parameter or function already uses this name.", actual: function.Name);
        ShaderValidation.Native(function); functions.Add(function.Name, ShaderTypes.Copy(function)); symbols.Add(function.Name);
    }
    public ShaderExpr<T> Call<T>(string name, ShaderSourceSpan? source = null, params ShaderValue[] arguments) where T : struct
    {
        if (!functions.TryGetValue(name, out ShaderNativeFunction? function)) throw ShaderErrors.Fail("SHADER_NATIVE_UNDEFINED", "The native function is not registered.", actual: name);
        if (function.ReturnType != ShaderTypes.Type<T>() || function.Parameters.Length != arguments.Length)
            throw ShaderErrors.Fail("SHADER_NATIVE_SIGNATURE", "The return type or argument count does not match the declared signature.");
        var ids = new int[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            if (!ReferenceEquals(arguments[i].Builder, this)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Expressions belong to different graphs.");
            ShaderNode node = Node(arguments[i].NodeId); RequireConditionalReference(node); var parameter = function.Parameters[i];
            if (node.Type != parameter.Type || node.Semantic != parameter.Semantic)
                throw ShaderErrors.Fail("SHADER_NATIVE_SIGNATURE", "The argument type or meaning does not match the explicit signature.", node, $"{parameter.Type}/{parameter.Semantic}", $"{node.Type}/{node.Semantic}");
            ids[i] = node.Id;
        }
        return Append<T>(ShaderOperation.Native, function.ReturnSemantic, ids, [], name, Source(source, "", 0));
    }
    public ShaderProgram Build(string entry, ShaderExpr<ShaderFloat4> output,ShaderStage stage=ShaderStage.Compute)
        =>Build(entry,output,stage,ColorOutputEncoding.SceneLinear);
    /// <summary>Build a Color shader with an explicit final output contract.</summary>
    public ShaderProgram Build(string entry, ShaderExpr<ShaderFloat4> output,ColorOutputEncoding encoding)
        =>Build(entry,output,ShaderStage.Compute,encoding);
    private ShaderProgram Build(string entry, ShaderExpr<ShaderFloat4> output,ShaderStage stage,ColorOutputEncoding encoding)
    {
        Mutable(); RequireClosedConditionalConstruction(); RequireClosedFoldConstruction(); RequireComponentStage(stage); Identifier(entry); ShaderNode node = Own(output);
        if (glslFragmentDepths.ContainsKey(node.Id))
            throw ShaderErrors.Fail("SHADER_GLSL_FRAG_DEPTH_ENTRY", "Authored fragment depth requires an opaque material surface.", source: node.Source,
                hint: "Build the shader with BuildSurface and GlslOutputs.Material.");
        RequireNumericScope("single " + stage + " output node " + node.Id, stage == ShaderStage.Compute && glslOutputs.Contains(node.Id));
        if(displayColorOutput is {} declared){if(declared!=node.Id||encoding!=ColorOutputEncoding.SceneLinear)throw new RenderContractException("COLOR_OUTPUT_DECLARATION_MISMATCH");encoding=ColorOutputEncoding.DisplaySrgb;}
        if (symbols.Contains(entry)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "The entry point conflicts with a parameter or native function.");
        ShaderDiagnostic[] warnings=encoding==ColorOutputEncoding.SceneLinear&&outputWarnings.TryGetValue(node.Id,out var warningSource)
            ? [new("GLSL_POST_DOUBLE_SRGB","warning","Post ends with LinearToSrgb but is declared SceneLinear; tone and sRGB encoding will still follow.",Source:warningSource,Hint:"If the result is display-encoded, select ColorOutputEncoding.DisplaySrgb and use it as the final Color.")] : [];
        var program = new ShaderProgram(entry, node.Id, nodes.ToArray(), functions.Values.OrderBy(value => value.Name, StringComparer.Ordinal).ToArray(),stage,resources.Values.ToArray(),usesOutlinedComputeValidation:usesOutlinedComputeValidation,usesComputeConstantProofs:usesComputeConstantProofs,outlinedComputeNativeFunctions:outlinedComputeNativeFunctions.ToArray(),componentDeclarations:InspectComponentDeclarations(),capacity:Capacity,inputBudgetBytes:InputBudgetBytes,automaticBudget:automaticBudget,colorOutputEncoding:encoding,authoringWarnings:[..warnings,..glslControlDiagnostics],numericChecks:NumericChecks,graphFunctions:graphFunctions.Values.ToArray(),glslVaryings:glslVaryings.ToArray(),marksVertexUniforms:stage==ShaderStage.Vertex&&nodes.Any(n=>n.Operation==ShaderOperation.Uniform),glslPassSource:glslPassOutputs.GetValueOrDefault(node.Id),usesGlslPostView:usesGlslPostView, fullscreenFragment: FullscreenFragment);
        ShaderValidation.Program(program); frozen = true; return program;
    }

    private bool usesGlslPostView;
    internal void NoteGlslPostView() => usesGlslPostView = true;

    private int? optionalVertexClock;
    private readonly List<ShaderGlslVarying> glslVaryings=[];
    internal void NoteGlslVaryings(IEnumerable<ShaderGlslVarying> reads)=>glslVaryings.AddRange(reads);
    internal void DeferVertexClock(ShaderExpr<ShaderFloat> clock)
    {
        var node=Own(clock);
        if(node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)optionalVertexClock=node.Id;
    }
    /// <summary>Build local-space mesh position and normal outputs.</summary>
    public ShaderProgram BuildVertex(GlslVertexOutputs outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        var position=Compose(outputs.Transformed,Constant(1f));
        Mutable();RequireClosedConditionalConstruction();RequireClosedFoldConstruction();RequireComponentStage(ShaderStage.Vertex);
        RequireNumericScope("Vertex",outputs.Source is not null);
        var vertexResources=resources.Values.ToArray();
        if(outputs.Source is {} glslSource)
        {
            var reads=nodes.Where(n=>n.Operation is ShaderOperation.Sample2D or ShaderOperation.SampleBufferTexel or ShaderOperation.BufferExtent or ShaderOperation.SampleImageImplicit)
                .Select(n=>n.Name).ToHashSet(StringComparer.Ordinal);
            vertexResources=vertexResources.Where(r=>reads.Contains(r.Name)).ToArray();
            if(vertexResources.Any(r=>r.Kind!="storageBuffer")||nodes.Any(n=>n.Operation is ShaderOperation.Sample2DWhen or ShaderOperation.SampleCube or ShaderOperation.ShadowVisibility or ShaderOperation.DirectLighting or ShaderOperation.DirectLightingShadowed))
                throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_RESOURCE",ShaderGlslCompiler.VertexResourceHint,source:glslSource);
        }
        const string entry="engineVertex";
        if(symbols.Contains(entry))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","The entry point conflicts with a parameter or native function.");
        var p=Own(position);var n=Own(outputs.ObjectNormal);var declarations=InspectComponentDeclarations();
        var retained=nodes.ToArray();int pId=p.Id,nId=n.Id;
        var varyings=outputs.Varyings.Select(v=>
        {
            if(v.Value is null)return v.Declaration;
            var value=v.Value.Value;
            if(!ReferenceEquals(value.Builder,this))throw ShaderErrors.Fail("SHADER_GRAPH_OWNER","Varying output belongs to another graph.");
            return v.Declaration with{NodeId=value.NodeId};
        }).ToArray();
        if(outputs.Source is {} origin)
        {
            ShaderSourceSpan Find(int id,ShaderSourceSpan fallback)=>retained[id].Source.File==origin.File?retained[id].Source:fallback;
            retained[pId]=retained[pId] with{Source=Find(p.Arguments[0],origin)};
            retained[nId]=retained[nId] with{Source=Find(nId,origin)};
            foreach(var varying in varyings)
                if(varying.NodeId is {} id)retained[id]=retained[id] with{Source=Find(id,varying.Source)};
        }
        // A caller-created clock is a deferred GLSL binding. Remove only the unreferenced
        // input itself; all other authored nodes retain their eager validation behavior.
        if(optionalVertexClock is {} unused&&unused!=pId&&unused!=nId&&!varyings.Any(v=>v.NodeId==unused)&&!retained.Any(node=>node.Arguments.Contains(unused))
           &&!declarations.Any(d=>d.Inputs.Any(v=>v.NodeId==unused)||d.Outputs.Any(v=>v.NodeId==unused)||unused>=d.Structure.FirstNodeId&&unused<d.Structure.FirstNodeId+d.Structure.AuthoredNodes))
        {
            int Map(int id)=>id>unused?id-1:id;
            retained=retained.Where(node=>node.Id!=unused).Select(node=>node with{Id=Map(node.Id),Arguments=node.Arguments.Select(Map).ToArray()}).ToArray();
            declarations=declarations.Select(d=>d with{
                Structure=d.Structure with{FirstNodeId=Map(d.Structure.FirstNodeId),OutputNodeIds=d.Structure.OutputNodeIds.Select(Map).ToArray()},
                Inputs=d.Inputs.Select(v=>v with{NodeId=Map(v.NodeId)}).ToArray(),Outputs=d.Outputs.Select(v=>v with{NodeId=Map(v.NodeId)}).ToArray()}).ToArray();
            pId=Map(pId);nId=Map(nId);
            varyings=varyings.Select(v=>v.NodeId is {} id?v with{NodeId=Map(id)}:v).ToArray();
        }
        var program=new ShaderProgram(entry,pId,retained,functions.Values.OrderBy(v=>v.Name,StringComparer.Ordinal).ToArray(),ShaderStage.Vertex,vertexResources,usesOutlinedComputeValidation:usesOutlinedComputeValidation,usesComputeConstantProofs:usesComputeConstantProofs,outlinedComputeNativeFunctions:outlinedComputeNativeFunctions.ToArray(),componentDeclarations:declarations,capacity:Capacity,inputBudgetBytes:InputBudgetBytes,automaticBudget:automaticBudget,graphFunctions:graphFunctions.Values.ToArray(),vertexNormalNodeId:nId,authoringWarnings:[..glslControlDiagnostics],numericChecks:NumericChecks,glslVertexSource:outputs.Source,glslVaryings:varyings,marksVertexUniforms:outputs.Source is null&&retained.Any(n=>n.Operation==ShaderOperation.Uniform),displacementBound:outputs.DisplacementBound);
        ShaderValidation.Program(program);frozen=true;return program;
    }

    public ShaderProgram BuildSurface(string entry,ShaderMaterialSurface surface)
        =>BuildSurface(entry,surface,false);

    private Dictionary<int, ShaderComputeOutput[]>? glslRasterOutputs;
    internal void NoteGlslRasterOutputs(ShaderExpr<ShaderFloat4> color, ShaderComputeOutput[] outputs) =>
        (glslRasterOutputs ??= [])[color.NodeId] = outputs;
    internal ShaderComputeOutput[]? GlslRasterOutputs(ShaderExpr<ShaderFloat4> color) =>
        glslRasterOutputs?.GetValueOrDefault(color.NodeId);
    /// <summary>Build a Forward cutout with fractional main-view coverage and a binary 0.5 cutoff in single-sample views and shadows.</summary>
    public ShaderProgram BuildAlphaToCoverageSurface(string entry, ShaderMaterialSurface surface, bool deviceMaterialAbi = false)
    {
        Identifier(entry);
        ArgumentNullException.ThrowIfNull(surface);
        if (surface.GlslCoverage is not null || surface.GlslFragmentDepth is not null ||
            surface.GlslTranslucentSource is not null || surface.Temporal is not null || surface.ClassicLighting is not null)
            throw new RenderContractException("MATERIAL_ALPHA_TO_COVERAGE_SURFACE",
                "Set materialOpacity or BaseColor alpha. Remove GLSL discard, authored depth and transparent outputs.");
        return BuildSurface(MaterialShaderAuthoring.AlphaToCoverageEntryPoint(entry, surface.GlslLit), surface, deviceMaterialAbi);
    }
    /// <summary>新Material ABIを明示選択する。DeviceBudgetの入力予算と実device検査が必要。</summary>
    public ShaderProgram BuildSurface(string entry,ShaderMaterialSurface surface,bool deviceMaterialAbi)
    {
        Mutable();RequireClosedConditionalConstruction();RequireClosedFoldConstruction();RequireComponentStage(ShaderStage.Fragment);Identifier(entry);ArgumentNullException.ThrowIfNull(surface);
        var glslTranslucent=surface.GlslTranslucentSource;
        RequireNumericScope("Surface", glslTranslucent is not null || surface.GlslLit ||
            ThreeAuthoredGlsl && deviceMaterialAbi && MaterialShaderAuthoring.IsForwardPremultipliedEntry(entry) ||
            surface.GlslOpaque && surface.Temporal is null && !MaterialShaderAuthoring.IsMaskedEntry(entry) &&
                !MaterialShaderAuthoring.IsPremultipliedEntry(entry) && !MaterialShaderAuthoring.IsStraightAlphaEntry(entry));
        if (surface.ClassicLighting is not null && (!surface.GlslLit || surface.GlslCoverage is not null || surface.GlslFragmentDepth is not null))
            throw new RenderContractException("MATERIAL_CLASSIC_OPAQUE_REQUIRED", "Classic lighting requires an opaque GLSL Forward surface without authored fragment depth.");
        if (surface.GlslLit && (surface.LightingRadiance is not null || surface.Temporal is not null ||
            MaterialShaderAuthoring.IsPremultipliedEntry(entry) && !MaterialShaderAuthoring.IsLitForwardPremultipliedEntry(entry) ||
            MaterialShaderAuthoring.IsStraightAlphaEntry(entry)))
            throw new RenderContractException("MATERIAL_GLSL_LIT_FORWARD_REQUIRED", "Use standard lighting on an opaque Forward surface.");
        if (surface.GlslCoverage is { } coverage)
        {
            if (glslTranslucent is not null || surface.Temporal is not null ||
                MaterialShaderAuthoring.IsPremultipliedEntry(entry) || MaterialShaderAuthoring.IsStraightAlphaEntry(entry))
                throw new RenderContractException("MATERIAL_GLSL_DISCARD_OPAQUE_REQUIRED", "GLSL discard requires an opaque Forward surface.");
            var color = Compose(Rgb(surface.BaseColor), coverage);
            surface = surface with { BaseColor = color };
            entry = MaterialShaderAuthoring.GlslMaskedEntryPoint(entry, surface.GlslLit);
        }
        else if (surface.GlslLit)
        {
            if (MaterialShaderAuthoring.IsMaskedEntry(entry) && !MaterialShaderAuthoring.IsAlphaToCoverageEntry(entry))
                throw new RenderContractException("MATERIAL_GLSL_LIT_MASK_REQUIRED", "Use a discard statement in the GLSL entry to declare coverage.");
            if (!MaterialShaderAuthoring.IsAlphaToCoverageEntry(entry) && !MaterialShaderAuthoring.IsLitForwardPremultipliedEntry(entry))
                entry = surface.ClassicLighting is { } model
                    ? MaterialShaderAuthoring.ClassicLightingEntryPoint(entry, model)
                    : MaterialShaderAuthoring.GlslLitEntryPoint(entry);
        }
        else if (surface.GlslOpaque && !MaterialShaderAuthoring.IsAlphaToCoverageEntry(entry))
        {
            entry = MaterialShaderAuthoring.GlslOpaqueEntryPoint(entry);
        }
        if(glslTranslucent is not null)
        {
            if(surface.Temporal is not null||MaterialShaderAuthoring.IsTemporalEntry(entry))
                throw new RenderContractException("MATERIAL_TEMPORAL_SURFACE_ENTRY",MaterialShaderAuthoring.GlslTranslucentSupport);
            if(MaterialShaderAuthoring.IsStraightAlphaEntry(entry)||MaterialShaderAuthoring.IsMaskedEntry(entry))
                throw new RenderContractException("MATERIAL_GLSL_TRANSLUCENT_BLEND_REQUIRED",MaterialShaderAuthoring.GlslTranslucentSupport);
            if(!MaterialShaderAuthoring.IsPremultipliedEntry(entry))entry=MaterialShaderAuthoring.PremultipliedEntryPoint(entry);
        }
        if(displayColorOutput is not null)throw new RenderContractException("COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED");
        if(symbols.Contains(entry))throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE","The entry point conflicts with a parameter or native function.");
        var outputs=new ShaderSurfaceOutputs(Own(surface.BaseColor).Id,Own(surface.Metallic).Id,Own(surface.Roughness).Id,Own(surface.Emission).Id,Own(surface.Normal).Id,surface.LightingRadiance is {} lighting?Own(lighting).Id:null);
        if (surface.GlslRasterOutputs is { } raster)
        {
            if (glslTranslucent is not null || surface.Temporal is not null ||
                MaterialShaderAuthoring.IsPremultipliedEntry(entry) || MaterialShaderAuthoring.IsStraightAlphaEntry(entry))
                throw new RenderContractException("SHADER_GLSL_RASTER_MRT_TRANSLUCENT", "Use an opaque Forward material for raster MRT.");
            var extra = raster.Skip(1).Select(output => new ShaderComputeOutputNode(output.Name, Own(output.Value).Id)).ToArray();
            outputs = outputs with { Raster = new(raster[0].Name, extra[0], extra.ElementAtOrDefault(1), extra.ElementAtOrDefault(2)) };
        }
        if(surface.Temporal is {} temporal)outputs=outputs with{Temporal=new(Own(temporal.PreviousWorldPosition).Id,Own(temporal.Valid).Id,Own(temporal.Identity).Id,Own(temporal.Reactive).Id)};
        if (surface.GlslFragmentDepth is { } depth) outputs = outputs with { FragmentDepth = Own(depth).Id };
        if (surface.ThreePbrFactors is { } factors) outputs = outputs with { ThreePbrFactors = Own(factors).Id };
        if (surface.GlslPhysical is { } physical)
            outputs = outputs with { Physical = new(Own(physical.CoatAnisotropy).Id, Own(physical.CoatNormal).Id,
                Own(physical.Film).Id, Own(physical.Specular).Id, Own(physical.Ior).Id, Own(physical.Sheen).Id) };
        var program=new ShaderProgram(entry,outputs.BaseColor,nodes.ToArray(),functions.Values.OrderBy(v=>v.Name,StringComparer.Ordinal).ToArray(),ShaderStage.Fragment,resources.Values.Where(resource=>!MaterialSceneSampling.IsResource(resource.Kind)||
            nodes.Any(node=>node.Operation==ShaderOperation.Sample2D&&node.Name==resource.Name)).ToArray(),outputs,usesOutlinedComputeValidation:usesOutlinedComputeValidation,usesComputeConstantProofs:usesComputeConstantProofs,outlinedComputeNativeFunctions:outlinedComputeNativeFunctions.ToArray(),componentDeclarations:InspectComponentDeclarations(),capacity:Capacity,inputBudgetBytes:InputBudgetBytes,automaticBudget:automaticBudget,usesDeviceMaterialAbi:deviceMaterialAbi,graphFunctions:graphFunctions.Values.ToArray(),glslVaryings:glslVaryings.ToArray(),authoringWarnings:[..glslControlDiagnostics],numericChecks:NumericChecks,glslTranslucentSource:glslTranslucent);
        ShaderValidation.Program(program);frozen=true;return program;
    }

    /// <summary>Build two named Float4/None outputs from one graph. Their declared order is retained in IR and bindings.</summary>
    public ShaderProgram BuildComputePair(string entry, ShaderComputeOutput first, ShaderComputeOutput second)
        => BuildComputePairCore(entry, [first, second], null);

    internal ShaderProgram BuildGlslComputeOutputs(string entry, ShaderComputeOutput[] outputs)
    {
        var origin = glslPassOutputs.GetValueOrDefault(outputs[0].Value.NodeId);
        if (origin is null || outputs.Any(output => glslPassOutputs.GetValueOrDefault(output.Value.NodeId)?.File != origin.File))
            throw ShaderErrors.Fail("SHADER_GLSL_PASS_OUTPUT", "All numerical outputs must belong to the same CompilePassOutputs entry.");
        return BuildComputePairCore(entry, outputs, origin);
    }

    private ShaderProgram BuildComputePairCore(string entry, ShaderComputeOutput[] values, ShaderSourceSpan? origin)
    {
        Mutable(); RequireClosedConditionalConstruction(); RequireClosedFoldConstruction(); RequireComponentStage(ShaderStage.Compute); Identifier(entry);
        foreach (var value in values) Identifier(value.Name);
        RequireNumericScope("Compute pair");
        if(displayColorOutput is not null)throw new RenderContractException("COLOR_OUTPUT_DISPLAY_COLOR_REQUIRED");
        if (values.Select(value => value.Name).Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_NAME", "Compute output names must be distinct.");
        if (symbols.Contains(entry)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "The entry point conflicts with a parameter or native function.");
        var roots = values.Select(value => new ShaderComputeOutputNode(value.Name, Own(value.Value).Id)).ToArray();
        var outputs = new ShaderComputePairOutputs(roots[0], roots[1]) { Third = roots.ElementAtOrDefault(2), Fourth = roots.ElementAtOrDefault(3) };
        var program = new ShaderProgram(entry, outputs.First.NodeId, nodes.ToArray(),
            functions.Values.OrderBy(value => value.Name, StringComparer.Ordinal).ToArray(), ShaderStage.Compute,
            resources.Values.ToArray(), computePairOutputs: outputs, usesOutlinedComputeValidation:usesOutlinedComputeValidation,usesComputeConstantProofs:usesComputeConstantProofs,outlinedComputeNativeFunctions:outlinedComputeNativeFunctions.ToArray(),componentDeclarations:InspectComponentDeclarations(),capacity:Capacity,inputBudgetBytes:InputBudgetBytes,automaticBudget:automaticBudget,graphFunctions:graphFunctions.Values.ToArray(),glslPassSource:origin,authoringWarnings:[..glslControlDiagnostics],numericChecks:origin is null?ShaderNumericChecks.PerNode:NumericChecks, fullscreenFragment: FullscreenFragment);
        ShaderValidation.Program(program); frozen = true; return program;
    }

    private ShaderNode Own<T>(ShaderExpr<T> value) where T : struct
    {
        if (!ReferenceEquals(value.Builder, this)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Expressions belong to different graphs or are default values.");
        ShaderNode node = Node(value.NodeId); RequireConditionalReference(node); RequireFoldReference(node);
        if (node.Type != ShaderTypes.Type<T>()) throw ShaderErrors.Fail("SHADER_TYPE_MISMATCH", "The GPU value tag does not match the node.", node);
        return node;
    }
    private ShaderResourceBinding Own(ShaderSampled2D? resource)
    {
        if (resource is null || !ReferenceEquals(resource.Owner, this) || !resources.TryGetValue(resource.Name, out var binding) || binding != resource.Binding)
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "The resource belongs to a different graph or is missing.");
        return binding;
    }
    private ShaderExpr<T> Append<T>(ShaderOperation operation, ShaderSemantic semantic, int[] arguments, float[] values, string? name, ShaderSourceSpan source) where T : struct
        => new(this, AppendNode(operation, ShaderTypes.Type<T>(), semantic, arguments, values, name, source));

    private int AppendNode(ShaderOperation operation, ShaderValueType type, ShaderSemantic semantic, int[] arguments, float[] values, string? name, ShaderSourceSpan source)
    {
        ChargeDeclaration(checked(128L + arguments.Length * 4L + values.Length * 4L + RenderDeclarationBudget.TextBytes(name) + RenderDeclarationBudget.TextBytes(source.File))); Mutable(); if (NodeCount >= NodeLimit) throw ShaderErrors.Fail("SHADER_NODE_BOUNDS", $"The node limit is exceeded (capacity {Capacity}).", expected:NodeLimit.ToString(System.Globalization.CultureInfo.InvariantCulture), actual:NodeCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach(int argument in arguments){RequireConditionalReference(Node(argument));RequireFoldReference(Node(argument));}
        var node = new ShaderNode(nodes.Count, operation, type, semantic, arguments, values, name, source);
        ShaderValidation.Node(node, nodes, functions, resources, graphFunctions, FullscreenFragment || NumericChecks == ShaderNumericChecks.ThreeGpu,
            postImageExtent: operation == ShaderOperation.BufferExtent && name is not null && ThreeNearestViews?.Contains(name) == true);
        nodes.Add(node); return node.Id;
    }
    private void Mutable() { RequireValidComponentConstruction(); if(foldConstructionFailed)throw ShaderErrors.Fail("SHADER_FOLD_CONSTRUCTION_FAILED","A Fold step failed; construct a separate candidate graph."); if(conditionalConstructionFailed)throw ShaderErrors.Fail("SHADER_CONDITIONAL_CONSTRUCTION_FAILED","A conditional factory failed; construct a separate candidate graph."); if (frozen) throw ShaderErrors.Fail("SHADER_GRAPH_FROZEN", "Build completed; construct a separate candidate graph to make changes."); }
    private static void Identifier(string value) { if (!ShaderTypes.Identifier(value)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "Use a nonreserved ASCII Shader identifier of at most 64 characters.", actual: value); }
    private static void Numeric(ShaderNode node) { if (!ShaderTypes.Numeric(node.Type)) throw ShaderErrors.Fail("SHADER_NUMERIC_TYPE", "This operation requires a numeric value.", node); }
    private static void Arithmetic(ShaderNode node) { if (node.Semantic == ShaderSemantic.SrgbColor) throw ShaderErrors.Fail("SHADER_COLOR_SPACE", "Encoded color arithmetic requires an explicit decoding boundary.", node, "LinearColor", "SrgbColor"); }
    internal static ShaderSemantic Merge(ShaderNode left, ShaderNode right)
    {
        if (left.Semantic == ShaderSemantic.None) return right.Semantic;
        if (right.Semantic == ShaderSemantic.None || left.Semantic == right.Semantic) return left.Semantic;
        throw ShaderErrors.Fail("SHADER_SEMANTIC_MISMATCH", "Color spaces or coordinate spaces cannot be mixed implicitly.", right, left.Semantic.ToString(), right.Semantic.ToString());
    }
    private static ShaderSourceSpan Source(ShaderSourceSpan? source, string file, int line)
        => source ?? new(string.IsNullOrEmpty(file) ? "<constructed>" : file.Replace('\\', '/'), line);
}

/// <summary>Type-erased argument solely for an explicitly typed native signature.</summary>
public readonly struct ShaderValue
{
    internal ShaderGraphBuilder? Builder { get; }
    public int NodeId { get; }
    internal ShaderValue(ShaderGraphBuilder? builder, int id) { Builder = builder; NodeId = id; }
    public static ShaderValue From<T>(ShaderExpr<T> value) where T : struct => new(value.Builder, value.NodeId);
}
