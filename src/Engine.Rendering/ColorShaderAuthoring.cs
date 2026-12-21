using System.Numerics;
using Engine.Three.Addons;

namespace Engine.Rendering;

/// <summary>Pointwise color programs for composable GPU passes. Bindings are supplied by the public color plan.</summary>
public static partial class ColorShaderAuthoring
{
    internal const string ThreeFullscreenCoordinate = "float4(float(tid.x)+.5,float(p.outHeight-1-tid.y)+.5,0,1)";
    public const string BindingAbi = "engine-color-64-v1";
    public const string SampledBindingAbi = "engine-sampled-color-64-v1";
    public const string ViewBindingAbi = "engine-view-color-64-v1";
    public const string ViewSampledBindingAbi = "engine-view-sampled-color-64-v1";
    public const string SurfaceSampledBindingAbi = "engine-surface-sampled-color-64-v1";
    public const string SurfaceViewSampledBindingAbi = "engine-surface-view-sampled-color-64-v1";
    public const string CoordinateBindingAbi = "engine-coordinate-color-64-v1";
    public const string CoordinateSampledBindingAbi = "engine-coordinate-sampled-color-64-v1";
    public const string SurfaceCoordinateBindingAbi = "engine-surface-coordinate-sampled-color-64-v1";
    public const string MotionBindingAbi = "engine-motion-sampled-color-64-v1";
    public const string SurfaceBufferBindingAbi = "engine-surface-buffer-color-64-v1";
    public static bool UsesView(ShaderProgram program)=>RenderViewInputs.RequiresView(program);
    public static string AbiFor(ShaderProgram program)=>RenderCubeSampling.WithCubeAbi(BaseAbiFor(program),program);
    private static string BaseAbiFor(ShaderProgram program)=>RenderShadowSampling.IsGeneric(program)?RenderShadowSampling.ColorBindingAbi:RenderSurfaceSampling.RequiresBuffer(program)?SurfaceBufferBindingAbi:RenderMotionSampling.RequiresMotion(program)?MotionBindingAbi:RenderViewShader.RequiresCoordinates(program)
        ?RenderSurfaceSampling.RequiresSurface(program)?SurfaceCoordinateBindingAbi:program.Resources.Length==0?CoordinateBindingAbi:CoordinateSampledBindingAbi
        :RenderSurfaceSampling.RequiresSurface(program)
        ?UsesView(program)?SurfaceViewSampledBindingAbi:SurfaceSampledBindingAbi
        :UsesView(program)
        ?program.Resources.Length==0?ViewBindingAbi:ViewSampledBindingAbi
        :program.Resources.Length==0?BindingAbi:SampledBindingAbi;
    public static ShaderProgram Preset(string name)
    {
        if(name=="distance-fog")return DistanceFog();
        var b = new ShaderGraphBuilder();
        if(name=="nonfinite")
        {var invalid=b.Divide(b.Constant(Vector2.One),b.Constant(Vector2.Zero));return b.Build("engineColor",b.Sample(b.ColorBuffer("invalidWitness"),invalid,b.Constant(0f)));}
        var color = b.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        ShaderExpr<ShaderFloat4> result = name switch
        {
            "tint" => b.Multiply(color, b.Uniform<ShaderFloat4>("tint", ShaderSemantic.None)),
            "mix" => b.Lerp(color, b.Input<ShaderFloat4>("auxColor", ShaderSemantic.LinearColor), b.Uniform<ShaderFloat>("weight")),
            "fog" => b.Lerp(color, b.Uniform<ShaderFloat4>("fogColor", ShaderSemantic.LinearColor),
                b.Saturate(b.Multiply(b.Input<ShaderFloat>("depth"), b.Uniform<ShaderFloat>("density")))),
            "nonfinite" => b.Divide(color, b.Constant(Vector4.Zero)),
            _ => throw new RenderContractException("COLOR_PRESET")
        };
        return b.Build("engineColor", result);
    }
    /// <summary>A game-side distance-fog example; background stays unchanged and density is inverse world units.</summary>
    public static ShaderProgram DistanceFog()
    {
        var b=new ShaderGraphBuilder();var color=b.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var distance=b.Input<ShaderFloat>(RenderViewInputs.CameraDistanceInput);var valid=b.Input<ShaderBool>(RenderViewInputs.SurfaceValidInput);
        var amount=b.Saturate(b.Multiply(distance,b.Uniform<ShaderFloat>("density")));
        var fog=b.Lerp(color,b.Uniform<ShaderFloat4>("fogColor",ShaderSemantic.LinearColor),amount);
        return b.Build("engineDistanceFog",b.Select(valid,fog,color));
    }
    public static ShaderBuildResult Generate(ShaderProgram program)
        =>Generate(program,false);
    public static ShaderBuildResult Generate(ShaderProgram program,bool packedBuffers)
    { Validate(program); return ShaderCompiler.Generate(program, bindingAbi: packedBuffers?ComputeShaderAuthoring.WithPackedBuffers(AbiFor(program)):AbiFor(program)); }
    public static void Validate(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(program.ComputePairOutputs is not null)throw new RenderContractException("COLOR_SHADER_COMPUTE_PAIR_UNSUPPORTED");
        if(RenderGBufferSampling.RequiresGBuffer(program))throw new RenderContractException("COLOR_SHADER_GBUFFER_ABI_REQUIRED");
        if (program.Stage != ShaderStage.Compute) throw new RenderContractException("COLOR_SHADER_STAGE");
        bool view=UsesView(program);
        bool ViewReserved(string name)=>view&&(name.StartsWith("_engineView",StringComparison.Ordinal)||RenderViewInputs.IsViewInput(name));
        bool Reserved(string name)=>name is "depthValues" or "inputValues" or "outputValues" or "uniformValues" or "auxValues" or "authoredMain" or "Parameters" or "p" || name.StartsWith("sampleResource",StringComparison.Ordinal)||RenderCubeSampling.RequiresCube(program)&&name.StartsWith("_engineColorCube",StringComparison.Ordinal)||ViewReserved(name)||RenderMotionSampling.RequiresMotion(program)&&name.StartsWith("_engineMotion",StringComparison.Ordinal)||RenderIdentitySampling.RequiresIdentity(program)&&name.StartsWith("_engineIdentity",StringComparison.Ordinal);
        if(Reserved(program.EntryPoint)||program.NativeFunctions.Any(f=>Reserved(f.Name))||program.Resources.Any(r=>ViewReserved(r.Name)||RenderIdentitySampling.RequiresIdentity(program)&&r.Name.StartsWith("_engineIdentity",StringComparison.Ordinal)))throw new RenderContractException("COLOR_SHADER_RESERVED_SYMBOL");
        if (!Color(program.OutputSemantic)) throw new RenderContractException("COLOR_SHADER_OUTPUT_SPACE");
        foreach (var p in program.Parameters)
        {
            bool valid = p.Kind == "uniform" ? p.Type != ShaderValueType.Bool && p.Name is not ("color" or "auxColor" or "depth" or "uv")&&!ViewReserved(p.Name)
                : p.Name switch
                {
                    "color" or "auxColor" => p.Type == ShaderValueType.Float4 && Color(p.Semantic),
                    "depth" => p.Type == ShaderValueType.Float && p.Semantic == ShaderSemantic.None,
                    "uv" => p.Type == ShaderValueType.Float2 && p.Semantic == ShaderSemantic.None,
                    ShaderProgram.GlslPassFragCoordinate => program.UsesThreeNumericPolicy && p.Type == ShaderValueType.Float4 && p.Semantic == ShaderSemantic.None,
                    RenderViewInputs.WorldPositionInput => p.Type == ShaderValueType.Float3 && p.Semantic == ShaderSemantic.WorldPosition,
                    RenderViewInputs.ViewDepthInput or RenderViewInputs.CameraDistanceInput => p.Type == ShaderValueType.Float && p.Semantic == ShaderSemantic.None,
                    RenderViewInputs.SurfaceValidInput => p.Type == ShaderValueType.Bool && p.Semantic == ShaderSemantic.None,
                    _ => false
                };
            if (!valid)
            {
#if SHADER_DEVELOPMENT_WORKER
                var error = new RenderContractException("COLOR_SHADER_PARAMETER");
                var node = program.Nodes.FirstOrDefault(n => n.Name == p.Name && n.Operation == (p.Kind == "uniform" ? "Uniform" : "Input"));
                if (node is not null) error.Data[nameof(ShaderSourceSpan)] = node.Source;
                throw error;
#else
                throw new RenderContractException("COLOR_SHADER_PARAMETER");
#endif
            }
        }
    }
    private static bool Color(ShaderSemantic value) => value is ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor;
    // Target samplers identify newly cooked Three programs. Existing packages
    // keep their exact original wrapper and read-only auxiliary binding.
    internal static bool CanPackDisplay(ShaderProgram program) =>
        program.UsesThreeGpuMath && program.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb &&
        !UsesView(program) && program.Resources.Any(r => r.ThreeSampler is { IsTarget: true }) &&
        !program.Parameters.Any(p => p.Name is "color" or "auxColor");

    // A depth filter revisits a neighborhood for each output pixel. Dispatch
    // these display-only filters in 8x8 tiles when no raster footprint is needed.
    // Keep the fullscreen IR, image samplers and vector stores identical.
    internal static bool DispatchDisplayFilter(ShaderProgram program)
    {
        if (!program.FullscreenFragment || !CanPackDisplay(program) || program.UsesGlslFragmentDerivatives)
            return false;
        string? depth = null;
        foreach (var resource in program.ResourceData)
        {
            if (resource.ThreeSampler is not null) continue;
            if (resource.Kind != "depth2D" || depth is not null) return false;
            depth = resource.Name;
        }
        if (depth is null) return false;
        int depthReads = 0, colorReads = 0;
        foreach (var node in program.NodeData)
        {
            if (node.Operation is ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY or
                ShaderOperation.TextureFootprintLod or ShaderOperation.SampleImageImplicit or ShaderOperation.ThreeDepthCompare)
                return false;
            if (node.Operation != ShaderOperation.Sample2D) continue;
            if (node.Name == depth) depthReads++;
            else colorReads++;
        }
        // Use a static cost heuristic. Color-heavy composites with just a
        // few depth taps measured faster on the existing fragment path.
        return depthReads > 1 && depthReads > colorReads;
    }

    // This target is already four contiguous 32-bit words per pixel.
    // One vector store keeps adjacent raster lanes on adjacent RGBA pixels.
    internal static bool VectorOutput(ShaderProgram program) =>
        program.FullscreenFragment && program.UsesThreeGpuMath && program.Resources.Length > 0 && !UsesView(program);

    internal const int DisplayPackMode = 16;
    internal const int DisplayImageMode = 17;
    internal const int ColorAttachmentMode = 18;
    internal const string ColorAttachmentEntry = "float4 authoredMain(float4 position:SV_Position):SV_Target0";
    internal const string DisplayImageBinding =
        "[[vk::binding(0,1)]] [[vk::image_format(\"rgba8\")]] RWTexture2D<float4> displayPixels;\n";
    // Keep byte rounding identical to the packed path, including exact half steps.
    // Older portable packages have no storage-image binding.
    private static string DisplayPackSource(bool legacy) => $$"""
            if (p.mode == 16u{{(legacy ? "" : " || p.mode == 17u")}})
            {
                float3 rgb = result.xyz;
                for (uint i = 0; i < p.uiCount; ++i)
                {
                    uint j = 8u*i;
                    float4 rect = float4(inputValues[j],inputValues[j+1],inputValues[j+2],inputValues[j+3]);
                    if (all(uv >= rect.xy) && all(uv < rect.xy+rect.zw))
                    {
                        float3 l = max(float3(inputValues[j+4],inputValues[j+5],inputValues[j+6]),0);
                        rgb = float3(l.x<=.0031308?l.x*12.92:1.055*pow(l.x,1/2.4)-.055,
                                     l.y<=.0031308?l.y*12.92:1.055*pow(l.y,1/2.4)-.055,
                                     l.z<=.0031308?l.z*12.92:1.055*pow(l.z,1/2.4)-.055);
                    }
                }
                uint3 b = uint3(floor(saturate(rgb)*255+.5));
                {{(legacy ? "" : "if (p.mode == 17u) displayPixels[tid.xy] = float4(float3(b)/255.0,1.0);\n        else ")}}auxValues[index/4] = b.x | (b.y<<8) | (b.z<<16) | (255u<<24);
            }

        """;

    // Storage bindings stay identical. Fragment helper lanes never commit a store.
    internal const string FragmentEntry = """
        [shader("fragment")]
        void authoredMain(float4 position:SV_Position)
        {
            uint3 tid=uint3(uint2(position.xy),0);
        """;

    public static string Wrap(ShaderProgram program, ShaderBuildResult generated)
        =>Wrap(program,generated,LegacyScalarBufferSampling);
    internal static string Wrap(ShaderProgram program,ShaderBuildResult generated,bool scalarBuffers,bool legacyDisplayDepth=false,bool legacyPack=false,
        bool legacyFragment=false, bool legacyDisplayFragment=false, bool sceneImage=false)
    {
        Validate(program);
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256 || ComputeShaderAuthoring.WithoutPackedBuffers(generated.Manifest.BindingAbi) != AbiFor(program))
            throw new RenderContractException("COLOR_GENERATION_IDENTITY");
        int offset = 0;
        string Uniform(ShaderParameter p)
        {
            int size = p.Type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, _ => 4 };
            string value = string.Join(",", Enumerable.Range(offset, size).Select(i => "uniformValues[" + i + "]"));
            offset += size;
            string argument = size == 1 ? value : "float" + size + "(" + value + ")";
            // Share one descriptor set across both draws. The quad can override
            // the selector through the unused spatial push constant. Z then
            // carries the original output mode for the private bounce shader.
            if (program.UsesThreeGpuMath && size == 4 && (program.EntryPoint, p.Name) is
                (ScreenEffectState.SsrBlend or ScreenEffectState.Bounce, "modeInfo") or (ScreenEffectState.AoBlend, "aoOutput"))
                return $"(p.pad2 == 0 ? {argument} : float4(p.pad2, {argument}.y, {argument}.x, {argument}.w))";
            return argument;
        }
        string args = string.Join(",", program.Parameters.Select(p => p.Kind == "uniform" ? Uniform(p) :
            p.Name == ShaderProgram.GlslPassFragCoordinate ? ThreeFullscreenCoordinate : p.Name));
        bool sampled=program.Resources.Length>0;bool guarded=sampled||program.UsesTranscendentalExpressions||program.RequiresGraphFunctionChecks;
        if(UsesView(program))return WrapView(program,generated,args,offset,sampled,scalarBuffers,legacyDisplayDepth,sceneImage && CanSampleDisplayScene(program));
        bool pack = CanPackDisplay(program);
        bool vectorOutput = VectorOutput(program);
        bool attachment = !legacyFragment && program.FullscreenFragment && program.UsesThreeGpuMath &&
            program.ColorOutputEncoding == ColorOutputEncoding.SceneLinear;
        bool fragment = program.FullscreenFragment && (legacyDisplayFragment || !DispatchDisplayFilter(program));
        string fragmentEntry = attachment
            ? FragmentEntry.Replace("void authoredMain(float4 position:SV_Position)", ColorAttachmentEntry)
            : FragmentEntry;
        // The generated function remains first so its SourceMap lines keep their original positions.
        return generated.GeneratedSource + "\n" + """
        [[vk::binding(0,0)]] Texture2D<float> depthValues;
        [[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
        """ + "\n" + (vectorOutput ? "[[vk::binding(2,0)]] RWStructuredBuffer<uint4> outputValues;" :
            sampled?"[[vk::binding(2,0)]] RWStructuredBuffer<uint> outputValues;":"[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;") + "\n" + """
        [[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;
        """ + "\n" + (pack ? "[[vk::binding(4,0)]] RWStructuredBuffer<uint> auxValues;" :
            "[[vk::binding(4,0)]] StructuredBuffer<float> auxValues;") + "\n" + UniformIndexSource.Helpers(program) + (guarded?SamplingSource(program,offset,forceGuard:program.UsesTranscendentalExpressions||program.RequiresGraphFunctionChecks,scalarBuffers:scalarBuffers,packedBuffers:ComputeShaderAuthoring.UsesPackedBuffers(generated.Manifest!.BindingAbi)):"") + """
        struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
        [[vk::push_constant]] ConstantBuffer<Parameters> p;
        """ + "\n" + (pack && !legacyPack ? DisplayImageBinding : "") + (fragment ? fragmentEntry : """
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
        """) + """

            uint index=(tid.y*p.outWidth+tid.x)*4;
        """ + "\n" + (pack ? "" : """
            float4 color=float4(inputValues[index],inputValues[index+1],inputValues[index+2],inputValues[index+3]);
            float4 auxColor=float4(auxValues[index],auxValues[index+1],auxValues[index+2],auxValues[index+3]);
        """ + "\n") + """
            float depth=depthValues.Load(int3(tid.xy,0));
            float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
        """ + "\n" + (guarded?"    _engineSampleInvalid=false;\n":"") + "    float4 result=" + program.EntryPoint + "(" + args + ");\n" + (pack ? DisplayPackSource(legacyPack) : "") +
        (attachment ? $"    if (p.mode == {ColorAttachmentMode}u) return result;\n" : "") +
        (vectorOutput ? "    outputValues[index/4]=asuint(result);\n" :
        sampled?(program.UsesThreeGpuMath ? "    uint4 bits=asuint(result);" : "    uint4 bits=(_engineSampleInvalid||!_engineSampleFinite(result))?uint4(0x7fc00000u):asuint(result);")+"\n    outputValues[index]=bits.x;outputValues[index+1]=bits.y;outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;\n":
        program.UsesThreeGpuMath ? "    outputValues[index]=result.x;outputValues[index+1]=result.y;outputValues[index+2]=result.z;outputValues[index+3]=result.w;\n" :
        guarded?"    float4 checkedResult=(_engineSampleInvalid||!_engineSampleFinite(result))?asfloat(uint4(0x7fc00000u)):result;outputValues[index]=checkedResult.x;outputValues[index+1]=checkedResult.y;outputValues[index+2]=checkedResult.z;outputValues[index+3]=checkedResult.w;\n":"    outputValues[index]=result.x;outputValues[index+1]=result.y;outputValues[index+2]=result.z;outputValues[index+3]=result.w;\n") +
        (attachment ? "    return result;\n" : "") + "}\n";
    }
}
