using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum RenderShaderKind { Color, Compute, Material, Post }

/// <summary>The current full-resolution water pixel. Texel contains integral Float2 indices suitable for LoadBufferTexel.</summary>
public readonly record struct WaterPixelPosition(ShaderExpr<ShaderFloat2> Uv, ShaderExpr<ShaderFloat2> Texel);

/// <summary>A typed uniform in one authoring definition; neither its name nor CLR type grants ownership.</summary>
public sealed class RenderShaderParameter<T> where T : struct
{
    internal object Owner { get; }
    public string Name { get; }
    public ShaderExpr<T> Expression { get; }
    internal RenderShaderParameter(object owner, string name, ShaderExpr<T> expression)
    { Owner = owner; Name = name; Expression = expression; }
}

/// <summary>Ordinary C# builds the existing IR, while parameter values and resource connections travel with it.</summary>
public sealed class RenderShaderBuilder
{
    private readonly object owner = new();
    private readonly Dictionary<string, float[]> uniforms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> parameters = new(StringComparer.Ordinal);
    private readonly HashSet<string> historyClocks = new(StringComparer.Ordinal);
    private readonly HashSet<string> numericHistoryInputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ColorSampleBinding> samples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextureCubeAsset> cubes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderDirectionalShadow> shadows = new(StringComparer.Ordinal);
    private RenderLighting? lighting;
    public ShaderGraphBuilder Graph { get; }
    public RenderShaderKind Kind { get; }
    private ShaderExpr<ShaderFloat2>? waterPixelUv;
    private bool waterPixelFullExtent;
    internal void ConfigureWaterPixel(ShaderExpr<ShaderFloat2> uv,bool fullExtent)
    { waterPixelUv=uv; waterPixelFullExtent=fullExtent; }
    /// <summary>Return the current render-extent pixel for a water Signal or Colour authoring callback.
    /// Unavailable outside that context and for reduced-resolution water passes; no implicit coordinate conversion is performed.</summary>
    public WaterPixelPosition CurrentWaterPixel()
    {
        if(waterPixelUv is not {} uv)throw new RenderContractException("WATER_PIXEL_CONTEXT_REQUIRED");
        if(!waterPixelFullExtent)throw new RenderContractException("WATER_PIXEL_FULL_EXTENT_REQUIRED");
        var texel=Graph.Floor(Graph.Divide(uv,RenderViewShader.TexelSize(Graph)));
        return new(uv,texel);
    }
    /// <summary>Load this water pixel from an explicitly render-sized numerical buffer. Its owner, coordinates and finite values use the ordinary checked buffer path.</summary>
    public ShaderExpr<ShaderFloat4> LoadCurrentWaterPixel(string name,RenderStorageBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if(buffer.Extent!=RenderBufferExtent.Render)throw new RenderContractException("WATER_PIXEL_BUFFER_EXTENT");
        if(Kind!=RenderShaderKind.Compute)throw new RenderContractException("WATER_PIXEL_RAW_LOAD_COMPUTE_REQUIRED");
        return Graph.LoadBufferTexel(Buffer(name,buffer,TextureFilter.Nearest),CurrentWaterPixel().Texel);
    }
    internal string BudgetSource { get; set; } = "explicit-shader-builder";
    public void SetLighting(RenderLighting lighting)
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");ArgumentNullException.ThrowIfNull(lighting);this.lighting=lighting;}
    public RenderShaderBuilder(RenderShaderKind kind = RenderShaderKind.Color):this(kind,ShaderCapacity.Standard){}
    public RenderShaderBuilder(RenderShaderKind kind,ShaderCapacity capacity,long inputBudgetBytes=2097152)
        : this(kind,capacity,ShaderNumericChecks.PerNode,inputBudgetBytes) { }
    /// <summary>Select numeric checks for a GLSL single output; PerNode remains the default.</summary>
    public RenderShaderBuilder(RenderShaderKind kind,ShaderCapacity capacity,ShaderNumericChecks numericChecks)
        : this(kind,capacity,numericChecks,2097152) { }
    public RenderShaderBuilder(RenderShaderKind kind,ShaderCapacity capacity,long inputBudgetBytes,ShaderNumericChecks numericChecks)
        : this(kind,capacity,numericChecks,inputBudgetBytes) { }
    public RenderShaderBuilder(RenderShaderKind kind,ShaderCapacity capacity,ShaderNumericChecks numericChecks,long inputBudgetBytes)
    {
        if (!Enum.IsDefined(kind)) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if (kind == RenderShaderKind.Post) throw new RenderContractException("AUTHORING_POST_SETTINGS_REQUIRED");
        Kind = kind;Graph=new(capacity,numericChecks,inputBudgetBytes) { RenderBuilderOrigin = true };
    }

    public RenderShaderParameter<ShaderFloat> Uniform(string name, float value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value], () => Graph.Uniform<ShaderFloat>(name, source: new(file, line)));
    /// <summary>Declare a finite scalar animation clock whose value changes keep derived History warm.
    /// The author must validate elapsed time and point correspondence in the History consumer.
    /// This changes Pass metadata only; the Uniform still participates in dispatch and reuse dependencies.</summary>
    public RenderShaderParameter<ShaderFloat> HistoryClockUniform(string name, float value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        if (Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("AUTHORING_HISTORY_CLOCK_KIND");
        var parameter = Parameter(name, [value], () => Graph.Uniform<ShaderFloat>(name, source: new(file, line)));
        historyClocks.Add(name); return parameter;
    }
    public RenderShaderParameter<ShaderFloat2> Uniform(string name, Vector2 value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y], () => Graph.Uniform<ShaderFloat2>(name, source: new(file, line)));
    public RenderShaderParameter<ShaderFloat3> Uniform(string name, Vector3 value, ShaderSemantic semantic = ShaderSemantic.None,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y, value.Z], () => Graph.Uniform<ShaderFloat3>(name, semantic, new(file, line)));
    public RenderShaderParameter<ShaderFloat4> Uniform(string name, Vector4 value, ShaderSemantic semantic = ShaderSemantic.None,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => Parameter(name, [value.X, value.Y, value.Z, value.W], () => Graph.Uniform<ShaderFloat4>(name, semantic, new(file, line)));
    /// <summary>Declare a finite numerical state input whose value changes keep NumericHistory warm.
    /// Compute must sample NumericHistory; color History cannot share the initial input-role Plan.
    /// The consumer owns event/reset semantics. Dispatch and reuse still depend on these values.</summary>
    public RenderShaderParameter<ShaderFloat> NumericHistoryInputUniform(string name, float value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericHistoryInputParameter(name, [value], () => Graph.Uniform<ShaderFloat>(name, source: new(file, line)));
    public RenderShaderParameter<ShaderFloat2> NumericHistoryInputUniform(string name, Vector2 value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericHistoryInputParameter(name, [value.X, value.Y], () => Graph.Uniform<ShaderFloat2>(name, source: new(file, line)));
    public RenderShaderParameter<ShaderFloat3> NumericHistoryInputUniform(string name, Vector3 value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericHistoryInputParameter(name, [value.X, value.Y, value.Z], () => Graph.Uniform<ShaderFloat3>(name, ShaderSemantic.None, new(file, line)));
    public RenderShaderParameter<ShaderFloat4> NumericHistoryInputUniform(string name, Vector4 value,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        => NumericHistoryInputParameter(name, [value.X, value.Y, value.Z, value.W], () => Graph.Uniform<ShaderFloat4>(name, ShaderSemantic.None, new(file, line)));
    private RenderShaderParameter<T> NumericHistoryInputParameter<T>(string name, float[] value, Func<ShaderExpr<T>> expression) where T : struct
    {
        if (Kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_KIND");
        var parameter = Parameter(name, value, expression); numericHistoryInputs.Add(name); return parameter;
    }
    private RenderShaderParameter<T> Parameter<T>(string name, float[] value, Func<ShaderExpr<T>> expression) where T : struct
    {
        if (Kind == RenderShaderKind.Material && name is "factor" or "metallic" or "roughness")
            throw new RenderContractException("AUTHORING_MATERIAL_FIXED_PARAMETER");
        if (value.Any(v => !float.IsFinite(v))) throw new RenderContractException("AUTHORING_PARAMETER_NONFINITE");
        var result = expression(); uniforms.Add(name, value); var parameter = new RenderShaderParameter<T>(owner, name, result);
        parameters.Add(name, parameter); return parameter;
    }
    /// <summary>Read the same typed handle from a composition callback without declaring a duplicate symbol.
    /// Does not create a parameter or infer its type; missing and mismatched declarations are diagnosed.</summary>
    public RenderShaderParameter<T> RequireParameter<T>(string name) where T : struct
    {
        if (!parameters.TryGetValue(name, out var parameter)) throw new RenderContractException("AUTHORING_PARAMETER_MISSING");
        return parameter as RenderShaderParameter<T> ?? throw new RenderContractException("AUTHORING_PARAMETER_TYPE");
    }
    /// <summary>Fixed surface inputs come from the Scene material; custom Uniforms carry separate owned values.</summary>
    public ShaderMaterialSurface MaterialSurface()
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        var color = Graph.Multiply(Graph.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor),
            Graph.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
        return new(color, Graph.Uniform<ShaderFloat>("metallic"), Graph.Uniform<ShaderFloat>("roughness"),
            Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor), Graph.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal));
    }
    public ShaderSampled2D Texture(string name, Texture2DAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var resource = Graph.Texture2D(name, asset.ColorSpace == TextureColorSpace.Srgb ? ShaderSemantic.LinearColor : ShaderSemantic.None);
        samples.Add(name, Kind == RenderShaderKind.Material ? ColorSampleBinding.MaterialImage(asset) : ColorSampleBinding.Texture(asset));
        return resource;
    }
    public ShaderSampledCube Cube(string name, TextureCubeAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var resource = Graph.TextureCube(name);
        if(Kind==RenderShaderKind.Material)cubes.Add(name,asset);else samples.Add(name,ColorSampleBinding.Cube(asset));
        return resource;
    }
    /// <summary>Create the GLSL material compiler with the scene's two environment cubes and scalar values.
    /// Pass the same ForwardEnvironment snapshot used by RenderSceneFrame.WithEnvironment.</summary>
    public ShaderGlslCompiler GlslMaterial(ShaderExpr<ShaderFloat> time, ForwardEnvironment environment)
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        ArgumentNullException.ThrowIfNull(environment);
        environment.Validate();
        var compiler = GlslInputs.Material(Graph, time);
        compiler.BindCubeDeferred("sceneEnvironmentDiffuse", () => Cube("sceneEnvironmentDiffuse", environment.Lighting.DiffuseCube));
        compiler.BindCubeDeferred("sceneEnvironmentSpecular", () => Cube("sceneEnvironmentSpecular", environment.Lighting.SpecularCube));
        compiler.BindDeferred("sceneEnvironmentSpecularMipCount", () => Uniform("sceneEnvironmentSpecularMipCount", (float)environment.Lighting.SpecularCube.MipCount).Expression);
        compiler.BindDeferred("sceneEnvironmentIntensity", () => Uniform("sceneEnvironmentIntensity", environment.Intensity).Expression);
        compiler.BindDeferred("sceneEnvironmentYaw", () => Uniform("sceneEnvironmentYaw", environment.WorldToEnvironmentYaw).Expression);
        return compiler;
    }

    /// <summary>Declare GLSL environment inputs supplied by the frame of a named skeleton MaterialModule.
    /// The same cooked program follows scene environment changes without being recompiled.</summary>
    public ShaderGlslCompiler GlslMaterialWithSceneEnvironment(ShaderExpr<ShaderFloat> time)
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        var compiler = GlslInputs.Material(Graph, time);
        foreach (string name in AuthorShaderComposition.SceneEnvironmentCubes)
            compiler.BindCubeDeferred(name["skeleton".Length..], () => Cube(name, AuthorShaderComposition.EmptySceneCube.Value));
        foreach (string name in AuthorShaderComposition.SceneEnvironmentUniforms)
            compiler.BindDeferred(name["skeleton".Length..], () => Uniform(name, 0f).Expression);
        return compiler;
    }

    public ShaderShadowMap2D Shadow(string name,RenderDirectionalShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(shadow);
        var resource=shadow.IsCascaded?Graph.ShadowCascades2D(name,shadow.Filter):Graph.ShadowMap2D(name,shadow.Filter);if(Kind==RenderShaderKind.Material)shadows.Add(name,shadow);else samples.Add(name,ColorSampleBinding.Shadow(shadow));return resource;
    }
    /// <summary>Read the named Forward sun's actual map and projection or cascade selection in a Color pass.</summary>
    public ShaderShadowMap2D ForwardDirectionalShadow(string name, string lightId,
        RenderShadowFilter filter = RenderShadowFilter.Interpolated)
    {
        if (Kind != RenderShaderKind.Color)
            throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_SHADOW_STAGE",
                "Read the Forward light in a Color shader. Use RenderShaderBuilder.Shadow for a separately declared shadow producer.");
        var binding = ColorSampleBinding.ForwardDirectionalShadow(lightId, filter);
        var resource = Graph.ShadowCascades2D(name, filter);
        samples.Add(name, binding);
        return resource;
    }
    public ShaderSampled2D Color(string name, RenderColor color, TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        var binding = ColorSampleBinding.Color(color, filter, address);
        var resource = Graph.ColorBuffer(name, color.ColorSpace); samples.Add(name, binding); return resource;
    }
    /// <summary>Bind the declared data texture sampler to a C# shader or GLSL sampler2D of the same name.</summary>
    public ShaderSampled2D DataTexture(string name, RenderStorageBuffer texture)
    {
        var binding=ColorSampleBinding.DataTexture(texture);
        var resource=texture.Sampler(Graph,name);samples.Add(name,binding);return resource;
    }
    /// <summary>Bind a declared 2D array or 3D texture to its matching GLSL uniform sampler.</summary>
    public void BindGlslDataTexture(ShaderGlslCompiler compiler, string name, RenderLayeredDataTexture texture)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(texture);
        compiler.BindVolume(name, DataTexture(name, texture.Storage), texture.Layout);
    }
    public ShaderSampled2D Buffer(string name, RenderStorageBuffer buffer, TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        var binding = ColorSampleBinding.Buffer(buffer, filter, address);
        var resource = buffer.Sampler(Graph,name); samples.Add(name, binding); return resource;
    }
    // Build-time provenance inspection. Traverse existing nodes without constructing a Shader expression.
    internal bool HasSampleDependency<T>(ShaderExpr<T> expression, Func<ColorSampleBinding, bool> match) where T : struct
    {
        if (!ReferenceEquals(expression.Builder, Graph)) return false;
        var visited = new HashSet<int>(); var pending = new Stack<int>(); pending.Push(expression.NodeId);
        while (pending.TryPop(out int id)) if (visited.Add(id))
        {
            var node = Graph.Node(id);
            if (node.Name is { } name && samples.TryGetValue(name, out var binding) && match(binding)) return true;
            foreach (int input in node.Arguments) pending.Push(input);
        }
        return false;
    }
    public ShaderSampled2D Image(string name,RenderImage image,TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp)
    {var binding=ColorSampleBinding.Image(image,filter,address);var resource=Graph.Texture2D(name,image.Semantic);samples.Add(name,binding);return resource;}
    public ShaderSampled2D Depth(string name, RenderDepth depth)
    {
        var binding = ColorSampleBinding.Depth(depth);
        var resource = Graph.Depth2D(name); samples.Add(name, binding); return resource;
    }
    public ShaderSampled2D Normal(string name, RenderNormal normal)
    {
        var binding=ColorSampleBinding.Normal(normal);var resource=Graph.Normal2D(name);samples.Add(name,binding);return resource;
    }
    public ShaderSampled2D Roughness(string name, RenderRoughness roughness)
    {
        var binding=ColorSampleBinding.Roughness(roughness);var resource=Graph.Roughness2D(name);samples.Add(name,binding);return resource;
    }
    public ShaderSampled2D NormalBuffer(string name, RenderNormal normal)
    {var binding=ColorSampleBinding.NormalBuffer(normal);var resource=Graph.NormalBuffer(name);samples.Add(name,binding);return resource;}
    public ShaderSampled2D RoughnessBuffer(string name, RenderRoughness roughness)
    {var binding=ColorSampleBinding.RoughnessBuffer(roughness);var resource=Graph.RoughnessBuffer(name);samples.Add(name,binding);return resource;}
    public ShaderSampled2D Motion(string name,RenderMotion motion)
    {
        if(Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        var binding=ColorSampleBinding.Motion(motion);var resource=Graph.Motion2D(name);samples.Add(name,binding);return resource;
    }
    /// <summary>One explicit same-View resource supports both Depth and exact SurfaceIdentity reads,
    /// borrowing the Layer's native attachments without allocating a Motion table.</summary>
    public ShaderSampled2D Identity(string name, RenderIdentity identity)
    {
        if(Kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_SHADER_KIND");
        var binding=ColorSampleBinding.Identity(identity);var resource=Graph.IdentityDepth2D(name);samples.Add(name,binding);return resource;
    }
    public ShaderSampled2D History(string name, RenderHistory history, TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        var binding = ColorSampleBinding.History(history, filter, address);
        var resource = Graph.ColorBuffer(name, history.ColorSpace); samples.Add(name, binding); return resource;
    }
    public ShaderSampled2D NumericHistory(string name, RenderHistory history, TextureFilter filter = TextureFilter.Nearest, TextureAddress address = TextureAddress.Clamp)
    {
        var binding=ColorSampleBinding.NumericHistory(history,filter,address);
        var resource=history.Sampler(Graph,name);samples.Add(name,binding);return resource;
    }
    public RenderShaderDefinition Build(string entry, ShaderExpr<ShaderFloat4> output)
    {
        if (Kind == RenderShaderKind.Material) throw new RenderContractException("AUTHORING_MATERIAL_SURFACE_REQUIRED");
        return new(owner, Kind, Graph.Build(entry, output), uniforms, samples, historyClocks: historyClocks, numericHistoryInputs: numericHistoryInputs) { BudgetSource = BudgetSource };
    }
    /// <summary>Select the Color output contract. DisplaySrgb feeds presentation directly or through final FXAA.</summary>
    public RenderShaderDefinition Build(string entry, ShaderExpr<ShaderFloat4> output,ColorOutputEncoding encoding)
    {
        if(Kind!=RenderShaderKind.Color)throw new RenderContractException("COLOR_OUTPUT_DISPLAY_COLOR_REQUIRED");
        return new(owner,Kind,Graph.Build(entry,output,encoding),uniforms,samples,historyClocks:historyClocks,numericHistoryInputs:numericHistoryInputs){BudgetSource=BudgetSource};
    }
    public RenderShaderDefinition BuildSurface(string entry, ShaderMaterialSurface surface)
        =>BuildSurface(entry,surface,false);
    /// <summary>明示DeviceBudgetの可変Material ABIでSurfaceを構築する。</summary>
    public RenderShaderDefinition BuildSurface(string entry, ShaderMaterialSurface surface,bool deviceMaterialAbi)
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        return new(owner, Kind, Graph.BuildSurface(entry, surface,deviceMaterialAbi), uniforms, samples,lighting,cubes,shadows) { BudgetSource = BudgetSource };
    }
    /// <summary>Opaque binary cutout for Forward and Deferred. BaseColor.w is finite coverage in [0,1];
    /// fragments below .5 are discarded after numeric validation. Surviving RGB is not premultiplied.
    /// Authored Temporal fields are unsupported and every referencing Scene instance must set CastShadow=false.</summary>
    public RenderShaderDefinition BuildMaskedSurface(string entry,ShaderMaterialSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if(surface.Temporal is not null)throw new RenderContractException("MATERIAL_MASKED_TEMPORAL_UNSUPPORTED");
        return BuildSurface(MaterialShaderAuthoring.MaskedEntryPoint(entry),surface);
    }
    /// <summary>Explicit HDR Forward premultiplied surface. BaseColor.w is finite opacity in [0,1];
    /// the backend multiplies final linear radiance once. Existing BuildSurface keeps opaque alpha one.</summary>
    public RenderShaderDefinition BuildPremultipliedSurface(string entry,ShaderMaterialSurface surface)
        =>BuildSurface(MaterialShaderAuthoring.PremultipliedEntryPoint(entry),surface);
    /// <summary>Opt-in corresponding previous-world point, identity and reactive MRT guides. Existing opaque guides remain opaque.</summary>
    public RenderShaderDefinition BuildPremultipliedTemporalSurface(string entry,ShaderMaterialSurface surface,ShaderMaterialTemporalSurface temporal)
        {ArgumentNullException.ThrowIfNull(temporal);return BuildSurface(MaterialShaderAuthoring.PremultipliedTemporalEntryPoint(entry),surface with{Temporal=temporal});}
    public ShaderExpr<ShaderFloat3> MaterialPreviousCameraRight()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderFloat3>("materialPreviousCameraRight",ShaderSemantic.WorldDirection);}
    public ShaderExpr<ShaderFloat3> MaterialPreviousCameraUp()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderFloat3>("materialPreviousCameraUp",ShaderSemantic.WorldDirection);}
    public ShaderExpr<ShaderBool> MaterialPreviousCameraValid()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderBool>("materialPreviousCameraValid",ShaderSemantic.None);}
    /// <summary>Same-view opaque-only device depth sampled after opaque Raster. Artistic device-depth units, not metres.</summary>
    public ShaderExpr<ShaderFloat> MaterialOpaqueDeviceDepth()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderFloat>("opaqueDeviceDepth",ShaderSemantic.None);}
    /// <summary>Opaque-only render-resolution linear HDR, sampled at LOD zero with linear filtering and clamp.</summary>
    public ShaderSampled2D MaterialOpaqueColor()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.MaterialOpaqueColor();}
    /// <summary>Opaque-only positive camera-forward depth in world units in R. Empty pixels return 1e6.
    /// Sample at LOD zero with nearest filtering and clamp.</summary>
    public ShaderSampled2D MaterialOpaqueViewDepth()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.MaterialOpaqueViewDepth();}
    /// <summary>Current fragment's pixel-center UV in the same orientation as the opaque scene samples.</summary>
    public ShaderExpr<ShaderFloat2> MaterialScreenUv()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.MaterialScreenUv();}
    /// <summary>Current fragment's positive camera-forward depth in world units.</summary>
    public ShaderExpr<ShaderFloat> MaterialFragmentViewDepth()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.MaterialFragmentViewDepth();}
    /// <summary>Current Fragment Vulkan device depth in [0,1]. Available only to an explicitly premultiplied surface.</summary>
    public ShaderExpr<ShaderFloat> MaterialFragmentDeviceDepth()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderFloat>("fragmentDeviceDepth",ShaderSemantic.None);}
    /// <summary>Signed world-space distance along the current camera ray from this Fragment to the opaque-only depth.
    /// Perspective and orthographic cameras use their current runtime projection. Empty opaque depth returns a finite far gap.
    /// Available only to explicitly premultiplied surfaces; degenerate projections conservatively return zero.</summary>
    public ShaderExpr<ShaderFloat> MaterialOpaqueRayDistanceGap()
    {if(Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");return Graph.ReuseInput<ShaderFloat>("opaqueRayDistanceGap",ShaderSemantic.None);}
    /// <summary>Two ordered named numeric outputs share one owned Compute graph and one invocation.</summary>
    public RenderShaderDefinition BuildComputePair(string entry, ShaderComputeOutput first, ShaderComputeOutput second)
    {
        if (Kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_SHADER_KIND");
        return new(owner, Kind, Graph.BuildComputePair(entry, first, second), uniforms, samples, historyClocks: historyClocks, numericHistoryInputs: numericHistoryInputs) { BudgetSource = BudgetSource };
    }

    /// <summary>Compile two GLSL numerical outputs with the builder's owned resources.</summary>
    public RenderShaderDefinition BuildGlslPassPair(string entry, string source, string module = "<glsl-pass-pair>", Action<ShaderGlslCompiler>? bind = null)
    {
        if (Kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_SHADER_KIND");
        var compiler = GlslInputs.Pass(Graph);
        bind?.Invoke(compiler);
        return new(owner, Kind, compiler.CompilePassPair(entry, source, module), uniforms, samples, historyClocks: historyClocks, numericHistoryInputs: numericHistoryInputs) { BudgetSource = BudgetSource };
    }

    /// <summary>Cook a single numerical dispatch that writes two to four ordered GLSL outputs.</summary>
    public RenderShaderDefinition BuildGlslPassOutputs(string entry, string source, string module = "<glsl-pass-outputs>", Action<ShaderGlslCompiler>? bind = null)
    {
        if (Kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_SHADER_KIND");
        var compiler = GlslInputs.Pass(Graph);
        bind?.Invoke(compiler);
        return new(owner, Kind, compiler.CompilePassOutputs(entry, source, module), uniforms, samples, historyClocks: historyClocks, numericHistoryInputs: numericHistoryInputs) { BudgetSource = BudgetSource };
    }
}

/// <summary>Owned shader intent. WithParameter changes values, retaining the identical IR and Cook dependency.</summary>
public sealed class RenderShaderDefinition
{
    private static readonly ConditionalWeakTable<ShaderProgram, ShaderProgram> SceneBudgetVariants = new();
    private readonly object owner;
    private readonly Dictionary<string, float[]> uniforms;
    private readonly Dictionary<string, ColorSampleBinding> samples;
    private readonly Dictionary<string, TextureCubeAsset> cubes;
    private readonly Dictionary<string, RenderDirectionalShadow> shadows;
    private readonly string[] historyClocks;
    private readonly string[] numericHistoryInputs;
    private readonly bool legacyValueUpdates;
    public ShaderProgram Program { get; }
    internal string BudgetSource { get; set; } = "explicit-shader-builder";
    internal bool FixedRecipeSceneBudget { get; set; }
    public RenderShaderKind Kind { get; }
    public RenderLighting? Lighting {get;}
    /// <summary>Constructor-fixed policy used by future WithParameter calls, not the initial declaration validation.</summary>
    public string ValueUpdateMode => legacyValueUpdates ? "legacy-declaration" : "validated-values";
    public IReadOnlyDictionary<string, float[]> Uniforms => uniforms.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    public IReadOnlyDictionary<string, ColorSampleBinding> Samples => new Dictionary<string, ColorSampleBinding>(samples, StringComparer.Ordinal);
    public IReadOnlyDictionary<string, TextureCubeAsset> Cubes => new Dictionary<string, TextureCubeAsset>(cubes, StringComparer.Ordinal);
    public IReadOnlyDictionary<string, RenderDirectionalShadow> Shadows => new Dictionary<string, RenderDirectionalShadow>(shadows, StringComparer.Ordinal);
    /// <summary>Explicit animation clock Uniforms excluded only from the temporal appearance signature.</summary>
    public IReadOnlyList<string> HistoryClockUniforms => Array.AsReadOnly(historyClocks.ToArray());
    /// <summary>Explicit finite state-input Uniforms excluded from the temporal appearance signature.</summary>
    public IReadOnlyList<string> NumericHistoryInputUniforms => Array.AsReadOnly(numericHistoryInputs.ToArray());
    // Engine-only read access to immutable private values. No array or mutable container is returned.
    internal int OwnedUniformCount=>uniforms.Count;
    internal ReadOnlySpan<float> OwnedUniformValue(string name)=>uniforms.TryGetValue(name,out var value)?value:ReadOnlySpan<float>.Empty;
    internal int OwnedSampleCount=>samples.Count;
    internal bool TryGetOwnedSample(string name,out ColorSampleBinding value)=>samples.TryGetValue(name,out value!);
    internal ReadOnlySpan<string> OwnedHistoryClockUniforms=>historyClocks;
    internal ReadOnlySpan<string> OwnedNumericHistoryInputUniforms=>numericHistoryInputs;
    internal RenderShaderDefinition(object owner, RenderShaderKind kind, ShaderProgram program,
        IReadOnlyDictionary<string, float[]> values, IReadOnlyDictionary<string, ColorSampleBinding> resources,RenderLighting? lighting=null,IReadOnlyDictionary<string, TextureCubeAsset>? cubes=null,IReadOnlyDictionary<string, RenderDirectionalShadow>? shadows=null,IEnumerable<string>? historyClocks=null,bool? legacyValueUpdates=null,IEnumerable<string>? numericHistoryInputs=null)
    {
        this.owner = owner; Kind = kind; Program = program;Lighting=lighting;
        this.legacyValueUpdates = legacyValueUpdates ?? Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES") == "1";
        if(lighting is not null&&kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");
        uniforms = values.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
        samples = new(resources, StringComparer.Ordinal);
        if (kind == RenderShaderKind.Color && ShaderGlslPostView.ReadsOpaqueDepth(program))
            samples.TryAdd(ShaderGlslPostView.DepthResource, ColorSampleBinding.Depth());
        this.cubes = cubes is null ? new(StringComparer.Ordinal) : new(cubes, StringComparer.Ordinal);
        this.shadows=shadows is null?new(StringComparer.Ordinal):new(shadows,StringComparer.Ordinal);
        this.historyClocks = ColorPipelineBuilder.ValidateHistoryClockUniforms(program, historyClocks ?? [], program.EntryPoint);
        this.numericHistoryInputs = ColorPipelineBuilder.ValidateNumericHistoryInputUniforms(program, numericHistoryInputs ?? [], program.EntryPoint);
        if (this.historyClocks.Length > 0 && kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("AUTHORING_HISTORY_CLOCK_KIND");
        if (this.numericHistoryInputs.Length > 0)
        {
            if (kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_NUMERIC_HISTORY_INPUT_KIND");
            if (!samples.Values.Any(s=>s.Kind=="storageBuffer"&&s.HistoryHandle?.ColorSpace==ShaderSemantic.None))
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_SAMPLE_REQUIRED",
                    $"Compute shader '{program.EntryPoint}' must sample NumericHistory. For ordinary inputs ({string.Join(", ", this.numericHistoryInputs)}) use Uniform instead of NumericHistoryInputUniform.");
            if (this.numericHistoryInputs.Intersect(this.historyClocks,StringComparer.Ordinal).Any())
                throw new RenderContractException("NUMERIC_HISTORY_INPUT_CLOCK_OVERLAP");
        }
        if (this.cubes.Count > 0 && kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(this.shadows.Count>0&&kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");
        switch (kind)
        {
            case RenderShaderKind.Color: ColorShaderAuthoring.Validate(program); break;
            case RenderShaderKind.Compute: ComputeShaderAuthoring.Validate(program); break;
            case RenderShaderKind.Material: MaterialShaderAuthoring.ValidateFragment(program); break;
            case RenderShaderKind.Post: PostShaderAuthoring.Validate(program); break;
            default: throw new RenderContractException("AUTHORING_SHADER_KIND");
        }
        if (kind == RenderShaderKind.Material) _ = MaterialBinding("validation");
        else _ = ColorPipelineBuilder.ValidateUniforms(program, uniforms);
        var sampledResources = kind == RenderShaderKind.Material ? MaterialShaderAuthoring.TextureResources(program).Concat(MaterialShaderAuthoring.FieldResources(program)).ToArray() : program.Resources;
        if (samples.Count + this.cubes.Count != sampledResources.Length) throw new RenderContractException("COLOR_SAMPLE_BINDINGS");
        foreach (var resource in sampledResources)
            if (kind==RenderShaderKind.Material&&resource.Kind == "textureCube")
            {
                if (!this.cubes.ContainsKey(resource.Name) || resource.Semantic != ShaderSemantic.LinearColor) throw new RenderContractException("MATERIAL_CUBE_BINDING");
            }
            else if (!samples.TryGetValue(resource.Name, out var binding) || binding.Kind != resource.Kind || binding.Semantic != resource.Semantic)
                throw new RenderContractException("COLOR_SAMPLE_KIND");
    }
    // Only Change may enter here, after checking one typed Uniform in the already validated
    // immutable declaration. Shared private arrays and resource dictionaries are never mutated;
    // public exports still copy every mutable container. Structural edits use the full constructor.
    private RenderShaderDefinition(RenderShaderDefinition source, Dictionary<string, float[]> values)
    {
        owner = source.owner; Kind = source.Kind; Program = source.Program; Lighting = source.Lighting;
        BudgetSource = source.BudgetSource;
        FixedRecipeSceneBudget = source.FixedRecipeSceneBudget;
        uniforms = values; samples = source.samples; cubes = source.cubes; shadows = source.shadows;
        historyClocks = source.historyClocks; numericHistoryInputs = source.numericHistoryInputs; legacyValueUpdates = source.legacyValueUpdates;
    }
    public RenderShaderDefinition WithParameter(RenderShaderParameter<ShaderFloat> parameter, float value) => Change(parameter, [value]);
    public RenderShaderDefinition WithParameter(RenderShaderParameter<ShaderFloat2> parameter, Vector2 value) => Change(parameter, [value.X, value.Y]);
    public RenderShaderDefinition WithParameter(RenderShaderParameter<ShaderFloat3> parameter, Vector3 value) => Change(parameter, [value.X, value.Y, value.Z]);
    public RenderShaderDefinition WithParameter(RenderShaderParameter<ShaderFloat4> parameter, Vector4 value) => Change(parameter, [value.X, value.Y, value.Z, value.W]);
    internal RenderShaderDefinition WithSceneDeviceBudget()
        => Program.Capacity == ShaderCapacity.DeviceBudget ? this : new(owner, Kind, SceneBudgetVariants.GetValue(Program, p => p.WithDeviceBudget()), uniforms, samples,
            Lighting, cubes, shadows, historyClocks, legacyValueUpdates, numericHistoryInputs) { BudgetSource = "scene-device-budget:default-shader-input", FixedRecipeSceneBudget = FixedRecipeSceneBudget };
    internal bool MatchesAcceptedProgram(ShaderProgram accepted)
        => accepted.IrSha256 == Program.IrSha256 || FixedRecipeSceneBudget && Program.Capacity == ShaderCapacity.Standard
            && accepted.Capacity == ShaderCapacity.DeviceBudget && accepted.IrSha256 == SceneBudgetVariants.GetValue(Program, p => p.WithDeviceBudget()).IrSha256;
    public RenderShaderDefinition WithLighting(RenderLighting lighting)
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        ArgumentNullException.ThrowIfNull(lighting);
        return new(owner, Kind, Program, uniforms, samples, lighting, cubes,shadows,historyClocks,legacyValueUpdates,numericHistoryInputs) { BudgetSource = BudgetSource, FixedRecipeSceneBudget = FixedRecipeSceneBudget };
    }
    private RenderShaderDefinition Change<T>(RenderShaderParameter<T> parameter, float[] values) where T : struct
    {
        if (parameter is null || !ReferenceEquals(owner, parameter.Owner)) throw new RenderContractException("AUTHORING_PARAMETER_OWNER");
        int nodeId = parameter.Expression.NodeId;
        bool bound;
        if (legacyValueUpdates)
        {
            var node = Program.Nodes.SingleOrDefault(n => n.Id == nodeId);
            bound = node is not null && node.Operation == nameof(ShaderOperation.Uniform)
                && node.Name == parameter.Name && node.Type == parameter.Expression.Type;
        }
        else
        {
            // ShaderProgram validation guarantees contiguous immutable IDs. Avoid exporting
            // the whole graph (including every Arguments/Values array) for a value-only edit.
            var nodes = Program.NodeData;
            bound = (uint)nodeId < (uint)nodes.Length && nodes[nodeId].Id == nodeId
                && nodes[nodeId].Operation == ShaderOperation.Uniform
                && nodes[nodeId].Name == parameter.Name && nodes[nodeId].Type == parameter.Expression.Type;
        }
        int width = parameter.Expression.Type switch
        { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => 0 };
        if (!bound || !uniforms.TryGetValue(parameter.Name, out var current) || current.Length != width || values.Length != width)
            throw new RenderContractException("AUTHORING_PARAMETER_BINDING");
        foreach (float value in values)
            if (!float.IsFinite(value)) throw new RenderContractException("AUTHORING_PARAMETER_NONFINITE");
        if (legacyValueUpdates)
        {
            var copied = uniforms.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal); copied[parameter.Name] = values;
            return new(owner, Kind, Program, copied, samples,Lighting,cubes,shadows,historyClocks,legacyValueUpdates,numericHistoryInputs);
        }
        var next = new Dictionary<string, float[]>(uniforms, StringComparer.Ordinal) { [parameter.Name] = values };
        return new(this, next);
    }
    public MaterialProgramBinding MaterialBinding(string programId)
    {
        if (Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        var textures = new Dictionary<string, Texture2DAsset>(StringComparer.Ordinal);
        var fields = new Dictionary<string, RenderMaterialFieldBinding>(StringComparer.Ordinal);
        foreach (var pair in samples)
        {
            if(pair.Value.BufferProducer is {} field)
            {
                if(field.Lifetime!=RenderResourceLifetime.Retained||field.Format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float)||field.Extent.Width==0)throw new RenderContractException("MATERIAL_FIELD_LAYOUT");
                fields.Add(pair.Key,new(field.ResourceId,field.Extent.Width,field.Extent.Height,pair.Value.Filter,pair.Value.Address){LayerRows=field.Extent.LayerRows,SliceHeight=field.Extent.SliceHeight});continue;
            }
            if (pair.Value.Asset is not { } texture) throw new RenderContractException("MATERIAL_RESOURCE_UNSUPPORTED");
            textures.Add(pair.Key, texture);
        }
        var binding = new MaterialProgramBinding(programId, uniforms, textures,Lighting,cubes,shadows,fields,MaterialShaderAuthoring.UsesDeviceAbi(Program)?new RenderBudgetPolicy(inputBytes:Program.InputBudgetBytes):null);
        MaterialShaderAuthoring.ValidateBinding(Program, binding); return binding;
    }
}
