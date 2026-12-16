namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string MaskedSurfaceBindingAbi="engine-masked-surface-v1";
    public const float MaskedSurfaceCutoff=.5f;
    private const string MaskedPrefix="engineMasked_";
    /// <summary>Explicit binary cutout Surface: BaseColor.w is finite coverage in [0,1].
    /// Coverage below .5 is discarded after numeric validation; surviving RGB is not premultiplied.
    /// The marker stays in owned IR without changing its schema or existing Surface outputs.</summary>
    public static string MaskedEntryPoint(string entry)
    {if(!ShaderTypes.Identifier(entry))throw new RenderContractException("MATERIAL_MASKED_ENTRY");return MaskedPrefix+entry;}
    internal static bool IsMaskedEntry(string entry)=>entry.StartsWith(MaskedPrefix,StringComparison.Ordinal);
    public static bool IsMasked(ShaderProgram program) => program.SurfaceOutputs is not null &&
        (IsMaskedEntry(program.EntryPoint) || IsThreeAlphaTest(program) && !IsPremultiplied(program));
    public static bool CastsMaskedShadow(ShaderProgram program) => IsThreeAlphaTest(program) ||
        IsMasked(program) && program.EntryPoint.StartsWith(MaskedPrefix+"shadowCaster_",StringComparison.Ordinal);
    public static string MaskedShadowEntryPoint(string entry)=>MaskedEntryPoint("shadowCaster_"+entry);
    private const string GlslLitPrefix = "engineGlslLit_";
    private const string GlslOpaquePrefix = "engineGlslOpaque_";
    private const string GlslDiscardPrefix = MaskedPrefix + "shadowCaster_glslDiscard_";
    private const string AlphaToCoveragePrefix = MaskedPrefix + "shadowCaster_alphaToCoverage_";
    internal static string AlphaToCoverageEntryPoint(string entry, bool lit) =>
        AlphaToCoveragePrefix + (lit ? "lit_" : "surface_") + entry;
    internal static bool IsAlphaToCoverageEntry(string entry) =>
        entry.StartsWith(AlphaToCoveragePrefix, StringComparison.Ordinal);
    public static bool IsAlphaToCoverage(ShaderProgram program) =>
        program.SurfaceOutputs is not null && IsAlphaToCoverageEntry(program.EntryPoint);
    internal static string GlslLitEntryPoint(string entry) => GlslLitPrefix + entry;
    internal static string GlslOpaqueEntryPoint(string entry) => GlslOpaquePrefix + entry;
    internal static bool IsGlslOpaqueEntry(string entry) =>
        entry.StartsWith(GlslLitPrefix, StringComparison.Ordinal) || entry.StartsWith(GlslOpaquePrefix, StringComparison.Ordinal) ||
        entry.StartsWith(GlslDiscardPrefix, StringComparison.Ordinal) || IsAlphaToCoverageEntry(entry) ||
        ClassicLightingModel(entry) is not null;
    internal static string GlslMaskedEntryPoint(string entry, bool lit) =>
        GlslDiscardPrefix + (lit ? "lit_" : "emissive_") + entry;
    public static bool IsGlslLit(ShaderProgram program) => program.SurfaceOutputs is not null &&
        (program.EntryPoint.StartsWith(GlslLitPrefix, StringComparison.Ordinal) ||
         ClassicLightingModel(program) is not null || IsLitForwardPremultipliedEntry(program.EntryPoint) ||
         program.EntryPoint.StartsWith(AlphaToCoveragePrefix + "lit_", StringComparison.Ordinal) ||
         program.EntryPoint.StartsWith(GlslDiscardPrefix + "lit_", StringComparison.Ordinal));
    internal static bool IsGlslDiscard(ShaderProgram program) =>
        program.SurfaceOutputs is not null && program.EntryPoint.StartsWith(GlslDiscardPrefix, StringComparison.Ordinal);

    internal const string ThreeAlphaTestUniform = "threeAlphaTest";
    internal const string ThreeAlphaTestMarker = "aT_";
    internal const string ThreeCoverageMarker = "aC_";
    internal const string ThreeBillboardCoverageMarker = "bC_";
    internal static bool UsesThreeCoverageCutoff(ShaderProgram program) =>
        program.EntryPoint.Contains(ThreeCoverageMarker, StringComparison.Ordinal) && IsThreeAlphaTest(program) ||
        program.EntryPoint.Contains(ThreeBillboardCoverageMarker, StringComparison.Ordinal) &&
        program.Parameters.Any(p => p is { Name: "billboardCutoff", Kind: "uniform", Type: ShaderValueType.Float });
    internal const string ThreeTransmissionMarker = "tx_";
    internal static bool IsThreeAlphaTest(ShaderProgram program) => program.SurfaceOutputs is not null &&
        (program.EntryPoint.Contains(ThreeAlphaTestMarker, StringComparison.Ordinal) ||
         program.EntryPoint.Contains(ThreeCoverageMarker, StringComparison.Ordinal)) &&
        program.Parameters.Any(parameter => parameter is { Name: ThreeAlphaTestUniform, Kind: "uniform", Type: ShaderValueType.Float, Semantic: ShaderSemantic.None });

    private static string MaskedCutoff(ShaderProgram fragment, ShaderProgram? vertex) => IsThreeAlphaTest(fragment)
        ? BoundArgument(fragment, fragment.Parameters.Single(parameter => parameter.Name == ThreeAlphaTestUniform), vertex) : ".5";

    private static bool IsShadowViewInput(string name) =>
        name is "worldViewDirection" or ViewDepthInput or ViewNormalInput or ViewDirectionInput or DeviceDepthInput ||
        CameraProjectionColumns.Contains(name);

    internal static bool IsShadowMaterialTexture(string kind) => kind is "texture2D" or "textureCube" or "storageBuffer";

    internal static string? ShadowInputKind(string name, ShaderValueType type, ShaderSemantic semantic)
    {
        if (name is "uv" or "sampled" or "worldPosition" or "worldNormal" or "surfaceObserver" or FrontFacingInput or MaterialAttributeInputs.FragmentColor or ThreeFragCoord ||
            IsShadowViewInput(name) || ThreeVertexInputs.ShadowCameraArgument(new(name, type, semantic, "input")) is not null)
            return null;
        if (MaterialAttributeInputs.TryAttribute(new(name, type, semantic, "input"), out var attribute))
            return attribute.PerInstance ? "instance attribute" : "vertex attribute";
        if (name is FlatNormalInput or FlatViewNormalInput) return "derivative-based normal";
        return name == RenderViewInput ? "color-view uniform" : "screen-space input";
    }

    internal static string ShadowSceneInputKind(string name) => name switch
    {
        MaterialSceneSampling.Color => "opaque scene color",
        MaterialSceneSampling.Depth => "opaque scene depth",
        _ => "screen-space input"
    };

    private static string ShadowInputName(string name) => name switch
    {
        "worldViewDirection" => "vViewDirection",
        RenderViewInput => "uRenderView",
        ViewDepthInput => "vMaterialViewDepth",
        ViewNormalInput or FlatViewNormalInput => "vMaterialViewNormal",
        FlatNormalInput => "vNormal",
        ViewDirectionInput => "vMaterialViewDirection",
        DeviceDepthInput => "vMaterialDeviceDepth",
        MaterialSceneSampling.ScreenUv => "vScreenUv",
        MaterialSceneSampling.FragmentDepth => "vViewDepth",
        ShaderProgram.GlslPassRowCoordinate or ThreeFragCoord => "gl_FragCoord",
        _ => name
    };

    internal static ShaderBuildException DiscardShadowError(string name, string kind, ShaderSourceSpan source)
    {
        string hint = kind switch
        {
            "instance attribute" or "vertex attribute" => "Read the attribute in CompileVertex and pass it through a linked varying to CompileLitMaterial.",
            "screen-space derivative" or "texture gradient" => "Use textureLod(leafAtlas, vUv, 0.0) for explicit filtering, or pass a mesh-space value from CompileVertex through a linked varying.",
            "derivative-based normal" => "Use GlslInputs.Material for the interpolated mesh normal, or pass a normal from CompileVertex through a linked varying.",
            "opaque scene color" or "opaque scene depth" => "Use a bound material texture for coverage, for example textureLod(leafAtlas, vUv, 0.0). Keep opaque scene reads in a separate translucent material.",
            "color-view uniform" => "Bind a material uniform for the value shared by all projections, or use vViewDirection for the active raster eye.",
            _ => "Use mesh UVs for coverage, for example textureLod(leafAtlas, vUv, 0.0) with a bound DataTexture or Texture2DAsset."
        };
        return ShaderErrors.Fail("SHADER_GLSL_DISCARD_SHADOW", $"'{name}' ({kind}) is unavailable in the shared cutout shadow evaluation.",
            source: source, actual: name, hint: hint);
    }

    internal static ShaderSourceSpan ShadowInputSource(ShaderProgram fragment, string name)
    {
        var nodes = fragment.NodeData;
        var origin = nodes.ToArray().FirstOrDefault(node => node.Name == name);
        if (origin is { Source: { Line: > 0, Column: > 0 } }) return origin.Source;
        if (origin is not null)
            foreach (var node in nodes)
                if (node.Source is { Line: > 0, Column: > 0 } && node.Arguments.Contains(origin.Id)) return node.Source;
        foreach (var node in nodes)
            if (node.Source is { Line: > 0, Column: > 0 }) return node.Source;
        return new ShaderSourceSpan(fragment.EntryPoint, 1, 1);
    }

    private static void ValidateMaskedShadowInputs(ShaderProgram fragment)
    {
        bool glsl = IsGlslDiscard(fragment) || IsAlphaToCoverage(fragment) || IsThreeAlphaTest(fragment);
        var resource = fragment.Resources.FirstOrDefault(r => !IsShadowMaterialTexture(r.Kind));
        var input = fragment.Parameters.FirstOrDefault(p => p.Kind == "input"
            && !(IsThreeAlphaTest(fragment) && p.Name == FlatNormalInput)
            && !(glsl && IsGlslVaryingInput(fragment, p))
            && !(glsl && ThreeVertexInputs.IsDisplayInput(p) && ThreeVertexInputs.IsThreeProgram(fragment))
            && (glsl ? ShadowInputKind(p.Name, p.Type, p.Semantic) is not null
                : p.Name is not ("uv" or "sampled" or "worldPosition" or "worldNormal" or "surfaceObserver") &&
                  !IsShadowViewInput(p.Name)));
        if ((!IsMasked(fragment) && !IsThreeAlphaTest(fragment)) || resource is not null || input is not null)
        {
            if (!glsl) throw new RenderContractException("MATERIAL_MASKED_SHADOW_INPUTS");
            string name = resource?.Name ?? input!.Name;
            string kind = resource is not null && MaterialSceneSampling.IsResource(resource.Kind)
                ? ShadowSceneInputKind(resource.Kind) : resource?.Kind ?? ShadowInputKind(name, input!.Type, input.Semantic)!;
            var location = ShadowInputSource(fragment, name);
            throw DiscardShadowError(ShadowInputName(name), kind, location);
        }
    }

    /// <summary>Evaluate cutout coverage in the light projection using the material's existing textures.
    /// Built-in view inputs follow the light. The explicit surfaceObserver keeps its color-camera value.</summary>
    public static string WrapMaskedShadow(string source,ShaderProgram fragment)
        => WrapMaskedShadow(source, fragment, null);

    internal static string WrapMaskedShadow(string source, ShaderProgram fragment, ShaderProgram? vertex,
        bool threeCamera = true)
    {
        ValidateMaskedShadowInputs(fragment);
        int entry=source.IndexOf("FragmentOutput fragmentMain(",StringComparison.Ordinal);
        int start=entry<0?-1:source.IndexOf("_engineSurfaceInvalid=false;",entry,StringComparison.Ordinal);
        int end=start<0?-1:source.IndexOf("if(!_engineSurfaceValid(_engineAuthoredSurface))",start,StringComparison.Ordinal);
        if(start<0||end<0)throw new RenderContractException("MATERIAL_MASKED_SHADOW_SOURCE");
        string evaluation = ShadowViewEvaluation(source[start..end], fragment, out string helpers);
        string shadowVertex = "vertexMain";
        bool clipOutput = vertex is not null && ThreeVertexInputs.ClipOutputIndex(vertex) >= 0;
        if (threeCamera)
        {
            evaluation = ThreeShadowEvaluation(evaluation, fragment, out string cameraHelper);
            if (!source.Contains(ThreeShadowEye, StringComparison.Ordinal)) helpers += cameraHelper;
            if (vertex is not null && ThreeVertexInputs.IsThreeProgram(vertex)
                && (clipOutput || vertex.Parameters.Any(p => ThreeVertexInputs.ShadowCameraArgument(p) is not null)))
            {
                shadowVertex = "_engineThreeMaskedVertex";
                string body = ShadowVertexBody(source);
                body = clipOutput ? ThreeClipShadowBody(body, vertex, out cameraHelper) : ThreeShadowEvaluation(body, vertex, out cameraHelper);
                if (!helpers.Contains(ThreeShadowEye, StringComparison.Ordinal) &&
                    !source.Contains(ThreeShadowEye, StringComparison.Ordinal)) helpers += cameraHelper;
                helpers += "\nVertexOutput " + shadowVertex + "(VertexInput i)" + body + "return o;}\n";
            }
        }
        // The Three depth material uses a binary half-alpha test for a coverage caster.
        string shadowCutoff = UsesThreeCoverageCutoff(fragment) ? ".5" : MaskedCutoff(fragment, vertex);
        string position = clipOutput && threeCamera ? "" : "o.position=transformRows(float4(o.world,1),frame.lightRows);";
        return source+helpers+"\n[shader(\"vertex\")] VertexOutput maskedShadowMain(VertexInput i){VertexOutput o="+shadowVertex+"(i);"+position+"return o;}\n"
            +"[shader(\"fragment\")] void maskedShadowFragmentMain(VertexOutput i"+(ReadsFrontFacing(fragment)?",bool _engineFrontFacing:SV_IsFrontFace":"")+"){"+evaluation
            +"if(!_engineSurfaceValid(_engineAuthoredSurface)||_engineAuthoredSurface.baseColor.w<"+shadowCutoff+")discard;}\n";
    }

    internal static int? MaskedShadowAlpha(ShaderProgram fragment)
    {
        // Eager scalar/vector FinalOutput expressions have a topological evaluation
        // order. Sampling, derivatives and structured control can depend on where
        // execution diverges, so retain their original shadow fragment.
        if (!CastsMaskedShadow(fragment) || IsThreeAlphaTest(fragment) || fragment.NumericChecks != ShaderNumericChecks.FinalOutput ||
            fragment.DevelopmentCheckedFunction is not null || fragment.ResourceData.Length != 0 ||
            fragment.GraphFunctionData.Count != 0 || fragment.UsesConditionalRegions || fragment.UsesFoldRanges ||
            fragment.UsesGlslRuntimeControl || fragment.UsesFragmentDerivatives || fragment.UsesGlslFragmentDerivatives)
            return null;
        foreach (var function in fragment.NativeData)
            if (ShaderValidation.UsesFragmentDerivatives(function.Expression)) return null;

        var nodes = fragment.NodeData;
        var color = nodes[fragment.SurfaceOutputs!.BaseColor];
        if (color.Operation != ShaderOperation.Compose || color.Arguments is not [_, int alpha]) return null;
        var opacity = nodes[alpha];
        return opacity.Type == ShaderValueType.Float && opacity.Operation != ShaderOperation.Constant ? alpha : null;
    }

    internal static string WrapProjectedMaskedShadow(string legacy, ShaderProgram fragment, ShaderProgram vertex, int alpha)
    {
        var generated = ShaderCompiler.GenerateMaskedShadowFragment(fragment, vertex, AbiFor(fragment, vertex), alpha);
        string surface = "_engineSurface " + fragment.EntryPoint + "(";
        int definition = generated.GeneratedSource.IndexOf(surface, StringComparison.Ordinal);
        int entry = legacy.LastIndexOf("[shader(\"fragment\")] void maskedShadowFragmentMain(", StringComparison.Ordinal);
        if (!generated.Success || definition < 0 || entry < 0) return legacy;

        const string cutout = "_engineMaskedShadowSurface";
        string function = ScopeSurfaceFunctions(generated.GeneratedSource[definition..], fragment, "Fragment");
        function = "_engineSurface " + cutout + function[(surface.Length - 1)..];
        string wrapper = legacy[entry..].Replace("_engineAuthoredSurface=" + fragment.EntryPoint + "(",
            "_engineAuthoredSurface=" + cutout + "(", StringComparison.Ordinal);
        // A fragment that survives alpha still takes the exact legacy validity check.
        return legacy[..entry] + function + wrapper;
    }
}
