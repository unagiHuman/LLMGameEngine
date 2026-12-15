using System.Globalization;

namespace Engine.Rendering;

/// <summary>Cooked float4 data programs. The owning Pass supplies extent and explicitly declared resource bindings.</summary>
public static class ComputeShaderAuthoring
{
    public const string BindingAbi = "engine-storage-compute-64-v1";
    public const string SurfaceBindingAbi = "engine-surface-storage-compute-64-v1";
    public const string ViewBindingAbi = "engine-coordinate-storage-compute-64-v1";
    public const string SurfaceViewBindingAbi = "engine-surface-coordinate-storage-compute-64-v1";
    public const string MotionBindingAbi = "engine-motion-storage-compute-64-v1";
    public const string SurfaceBufferBindingAbi = "engine-surface-buffer-storage-compute-64-v1";
    private const string PackedSuffix = "-packed-buffer-v1";
    private const string PairSuffix = "-pair-v1";
    private const string Mrt3Suffix = "-mrt3-v1", Mrt4Suffix = "-mrt4-v1";
    internal static string AdditionalOutputName(int extra) => extra == 0 ? "thirdOutputValues" : "fourthOutputValues";
    internal static int AdditionalOutputBinding(int extra) => 64 + extra;
    public const string PairCapability = "numeric-compute-pair-v1";
    public static bool UsesPackedBuffers(string? abi)=>abi?.EndsWith(PackedSuffix,StringComparison.Ordinal)==true;
    public static string WithoutPackedBuffers(string abi)=>UsesPackedBuffers(abi)?abi[..^PackedSuffix.Length]:abi;
    public static string WithPackedBuffers(string abi)=>UsesPackedBuffers(abi)?abi:abi+PackedSuffix;
    public static bool UsesPairOutputs(string? abi) => abi is not null && WithoutPairOutputs(WithoutPackedBuffers(abi)) != WithoutPackedBuffers(abi);
    /// <summary>Remove the outer pair suffix. Remove a packed-buffer suffix first when present.</summary>
    public static string WithoutPairOutputs(string abi)
        => abi.EndsWith(PairSuffix, StringComparison.Ordinal) ? abi[..^PairSuffix.Length]
            : abi.EndsWith(Mrt3Suffix, StringComparison.Ordinal) ? abi[..^Mrt3Suffix.Length]
            : abi.EndsWith(Mrt4Suffix, StringComparison.Ordinal) ? abi[..^Mrt4Suffix.Length] : abi;
    public static bool IsBindingAbi(string abi) => RenderCubeSampling.WithoutCubeAbi(WithoutPairOutputs(WithoutPackedBuffers(abi))) is BindingAbi or SurfaceBindingAbi or ViewBindingAbi or SurfaceViewBindingAbi or MotionBindingAbi or SurfaceBufferBindingAbi or RenderShadowSampling.ComputeBindingAbi;
    public static string AbiFor(ShaderProgram program)
    {
        string abi = RenderCubeSampling.WithCubeAbi(RenderShadowSampling.IsGeneric(program)?RenderShadowSampling.ComputeBindingAbi:RenderSurfaceSampling.RequiresBuffer(program)?SurfaceBufferBindingAbi:RenderMotionSampling.RequiresMotion(program)?MotionBindingAbi:RenderViewShader.RequiresCoordinates(program)?RenderSurfaceSampling.RequiresSurface(program)?SurfaceViewBindingAbi:ViewBindingAbi:RenderSurfaceSampling.RequiresSurface(program) ? SurfaceBindingAbi : BindingAbi,program);
        return abi + (program.ComputePairOutputs switch { { Fourth: not null } => Mrt4Suffix, { Third: not null } => Mrt3Suffix, not null => PairSuffix, _ => "" });
    }

    public static ShaderBuildResult Generate(ShaderProgram program)
        =>Generate(program,false);
    public static ShaderBuildResult Generate(ShaderProgram program,bool packedBuffers)
    { Validate(program); return ShaderCompiler.Generate(program, bindingAbi: packedBuffers?WithPackedBuffers(AbiFor(program)):AbiFor(program)); }

    public static void Validate(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(RenderGBufferSampling.RequiresGBuffer(program))throw new RenderContractException("COMPUTE_SHADER_GBUFFER_ABI_REQUIRED");
        if (program.Stage != ShaderStage.Compute || program.SurfaceOutputs is not null)
            throw new RenderContractException("COMPUTE_SHADER_STAGE");
        if (program.OutputSemantic != ShaderSemantic.None)
            throw new RenderContractException("COMPUTE_SHADER_OUTPUT_MEANING");
        bool Reserved(string name) => name is "depthValues" or "inputValues" or "outputValues" or "uniformValues" or "auxValues" or "authoredMain" or "Parameters" or "p"
            || program.ComputePairOutputs is not null && name == "secondOutputValues"
            || program.ComputePairOutputs is { Third: not null } && (name is "thirdOutputValues" or "fourthOutputValues")
            || name.StartsWith("sampleResource", StringComparison.Ordinal)
            || RenderCubeSampling.RequiresCube(program)&&name.StartsWith("_engineColorCube",StringComparison.Ordinal)
            || RenderMotionSampling.RequiresMotion(program)&&name.StartsWith("_engineMotion",StringComparison.Ordinal)
            || RenderIdentitySampling.RequiresIdentity(program)&&name.StartsWith("_engineIdentity",StringComparison.Ordinal)
            || RenderViewShader.RequiresCoordinates(program)&&name.StartsWith("_engineView",StringComparison.Ordinal)
            || RenderViewInputs.IsViewInput(name);
        if (Reserved(program.EntryPoint) || program.NativeFunctions.Any(f => Reserved(f.Name))
            || program.Resources.Any(r => Reserved(r.Name)))
            throw new RenderContractException("COMPUTE_SHADER_RESERVED_SYMBOL");
        foreach (var parameter in program.Parameters)
        {
            bool valid = parameter.Kind == "uniform"
                ? parameter.Type != ShaderValueType.Bool && (parameter.Semantic == ShaderSemantic.None || parameter.Semantic == ShaderSemantic.LinearColor && parameter.Type is ShaderValueType.Float3 or ShaderValueType.Float4)
                    && parameter.Name is not ("color" or "auxColor" or "depth" or "uv") && !Reserved(parameter.Name)
                : program.IsGlslPass ? ShaderProgram.IsGlslPassDispatchInput(parameter)
                : parameter.Kind == "input" && parameter.Name == "uv" && parameter.Type == ShaderValueType.Float2 && parameter.Semantic == ShaderSemantic.None;
            if (!valid) throw new RenderContractException("COMPUTE_SHADER_PARAMETER");
        }
    }

    public static int UniformFloatCount(ShaderProgram program)
    { Validate(program); return program.Parameters.Where(p => p.Kind == "uniform").Sum(p => ShaderTypes.Components(p.Type)); }

    /// <summary>Own exact numeric values in declaration order; sampled-resource metadata is supplied separately by the executor.</summary>
    public static (float[] Values, Dictionary<string, float[]> Owned) FlattenUniforms(ShaderProgram program, IReadOnlyDictionary<string, float[]>? uniforms)
    {
        Validate(program);
        var expected = program.Parameters.Where(p => p.Kind == "uniform").ToArray();
        if ((uniforms?.Count ?? 0) != expected.Length) throw new RenderContractException("COMPUTE_SHADER_UNIFORMS");
        var values = new List<float>(); var owned = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var parameter in expected)
        {
            if (uniforms is null || !uniforms.TryGetValue(parameter.Name, out var value) || value is null
                || value.Length != ShaderTypes.Components(parameter.Type) || value.Any(v => !float.IsFinite(v)))
                throw new RenderContractException("COMPUTE_SHADER_UNIFORM_VALUE");
            owned.Add(parameter.Name, value.ToArray()); values.AddRange(value);
        }
        return (values.ToArray(), owned);
    }

    public static string Wrap(ShaderProgram program, ShaderBuildResult generated)
        =>Wrap(program,generated,ColorShaderAuthoring.LegacyScalarBufferSampling);
    internal static string Wrap(ShaderProgram program,ShaderBuildResult generated,bool scalarBuffers)
    {
        Validate(program);
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256 || WithoutPackedBuffers(generated.Manifest.BindingAbi) != AbiFor(program))
            throw new RenderContractException("COMPUTE_GENERATION_IDENTITY");
        int offset = 0;
        string Uniform(ShaderParameter parameter)
        {
            int count = ShaderTypes.Components(parameter.Type);
            string value = string.Join(",", Enumerable.Range(offset, count).Select(i => "uniformValues[" + i.ToString(CultureInfo.InvariantCulture) + "]"));
            offset += count;
            return count == 1 ? value : "float" + count.ToString(CultureInfo.InvariantCulture) + "(" + value + ")";
        }
        string Argument(ShaderParameter parameter) => parameter.Kind == "uniform" ? Uniform(parameter)
            : program.IsGlslPass ? parameter.Name switch
            {
                ShaderProgram.GlslPassRowCoordinate => "float4(float2(tid.xy)+.5,0,1)",
                ShaderProgram.GlslPassFragCoordinate => ColorShaderAuthoring.ThreeFullscreenCoordinate,
                "glslResolution" => "float2(p.outWidth,p.outHeight)",
                _ => parameter.Name
            } : parameter.Name;
        string arguments = string.Join(",", program.Parameters.Select(Argument));
        // Retain the generated function's source-map positions. Unused compatibility descriptor slots do not imply public graph reads.
        bool view=RenderViewShader.RequiresCoordinates(program);
        bool packed=UsesPackedBuffers(generated.Manifest!.BindingAbi);
        string source=generated.GeneratedSource + "\n" + """
        [[vk::binding(0,0)]] Texture2D<float> depthValues;
        [[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
        [[vk::binding(2,0)]] RWStructuredBuffer<uint> outputValues;
        [[vk::binding(3,0)]] StructuredBuffer<float> uniformValues;
        [[vk::binding(4,0)]] StructuredBuffer<float> auxValues;
        """ + "\n" + UniformIndexSource.Helpers(program) +  ColorShaderAuthoring.SamplingSource(program, offset, forceGuard:true,scalarBuffers:scalarBuffers,packedBuffers:packed)+(view?ColorShaderAuthoring.ViewSource(program,offset):"") + """
        struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
        [[vk::push_constant]] ConstantBuffer<Parameters> p;

        """ + (program.FullscreenFragment ? ColorShaderAuthoring.FragmentEntry : """
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
        """) + """

            uint index=(tid.y*p.outWidth+tid.x)*4;
            float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
            _engineSampleInvalid=false;
        """ + (view?"\n    _engineViewInvalid=false;\n":"") + "\n    float4 _engineComputeResult=" + program.EntryPoint + "(" + arguments + ");\n" +
            (program.UsesThreeGpuMath ? "    uint4 _engineComputeBits=asuint(_engineComputeResult);\n" :
            "    uint4 _engineComputeBits=(_engineSampleInvalid||"+(view?"_engineViewInvalid||":"")+"!_engineSampleFinite(_engineComputeResult))?uint4(0x7fc00000u):asuint(_engineComputeResult);\n")+"""
            outputValues[index]=_engineComputeBits.x;outputValues[index+1]=_engineComputeBits.y;outputValues[index+2]=_engineComputeBits.z;outputValues[index+3]=_engineComputeBits.w;
        }
        """ + "\n";
        if (program.ComputePairOutputs is not null)
        {
            // The paired ABI owns two RGBA32F outputs; packed input sampling remains available.
            // Preserve the legacy wrapper verbatim when there is no pair metadata.
            string firstGuard = "    uint4 _engineComputeBits=(_engineSampleInvalid||" + (view ? "_engineViewInvalid||" : "")
                + "!_engineSampleFinite(_engineComputeResult))?uint4(0x7fc00000u):asuint(_engineComputeResult);\n";
            source = source.Replace("[[vk::binding(4,0)]] StructuredBuffer<float> auxValues;",
                    "[[vk::binding(4,0)]] RWStructuredBuffer<uint> secondOutputValues;", StringComparison.Ordinal)
                .Replace("    float4 _engineComputeResult=" + program.EntryPoint + "(" + arguments + ");\n",
                    "    _engineComputePair _engineComputeResults=" + program.EntryPoint + "(" + arguments + ");\n"
                    + "    float4 _engineComputeResult=_engineComputeResults.first;\n"
                    + "    float4 _engineComputeSecondResult=_engineComputeResults.second;\n", StringComparison.Ordinal)
                .Replace(firstGuard, "    bool _engineComputePairInvalid=_engineSampleInvalid||" + (view ? "_engineViewInvalid||" : "")
                    + "!_engineSampleFinite(_engineComputeResult)||!_engineSampleFinite(_engineComputeSecondResult);\n"
                    + "    uint4 _engineComputeBits=_engineComputePairInvalid?uint4(0x7fc00000u):asuint(_engineComputeResult);\n"
                    + "    uint4 _engineComputeSecondBits=_engineComputePairInvalid?uint4(0x7fc00000u):asuint(_engineComputeSecondResult);\n", StringComparison.Ordinal)
                .Replace("outputValues[index+3]=_engineComputeBits.w;", "outputValues[index+3]=_engineComputeBits.w;\n"
                    + "    secondOutputValues[index]=_engineComputeSecondBits.x;secondOutputValues[index+1]=_engineComputeSecondBits.y;"
                    + "secondOutputValues[index+2]=_engineComputeSecondBits.z;secondOutputValues[index+3]=_engineComputeSecondBits.w;", StringComparison.Ordinal);
            int extras = program.ComputePairOutputs.Ordered().Length - 2;
            if (extras > 0)
            {
                string declarations = "", invalid = "", stores = "";
                for (int extra = 0; extra < extras; extra++)
                {
                    string field = extra == 0 ? "third" : "fourth", name = AdditionalOutputName(extra), bits = "_engineMrtBits" + extra;
                    declarations += $"[[vk::binding({AdditionalOutputBinding(extra)},0)]] RWStructuredBuffer<uint> {name};\n";
                    invalid += $"||!_engineSampleFinite(_engineComputeResults.{field})";
                    stores += $"\n    uint4 {bits}=_engineComputePairInvalid?uint4(0x7fc00000u):asuint(_engineComputeResults.{field});\n"
                        + $"    {name}[index]={bits}.x;{name}[index+1]={bits}.y;{name}[index+2]={bits}.z;{name}[index+3]={bits}.w;";
                }
                source = source.Replace("[shader(\"compute\")]", declarations + "[shader(\"compute\")]", StringComparison.Ordinal)
                    .Replace("||!_engineSampleFinite(_engineComputeSecondResult);", "||!_engineSampleFinite(_engineComputeSecondResult)" + invalid + ";", StringComparison.Ordinal)
                    .Replace("secondOutputValues[index+3]=_engineComputeSecondBits.w;", "secondOutputValues[index+3]=_engineComputeSecondBits.w;" + stores, StringComparison.Ordinal);
            }
            return source;
        }
        if(program.NumericTarget.IsExtended)return NumericTextureShaderSource.ComputeTarget(source, program.NumericTarget);
        if(!packed)return source;
        // The full authored result is guarded before any channel is discarded. Narrow storage is explicit in the owning Plan.
        return source.Replace("uint index=(tid.y*p.outWidth+tid.x)*4;","uint channels=p.pad0==0?4:p.pad0; uint index=(tid.y*p.outWidth+tid.x)*channels;",StringComparison.Ordinal)
            .Replace("outputValues[index]=_engineComputeBits.x;outputValues[index+1]=_engineComputeBits.y;outputValues[index+2]=_engineComputeBits.z;outputValues[index+3]=_engineComputeBits.w;",
                "outputValues[index]=_engineComputeBits.x;if(channels>1)outputValues[index+1]=_engineComputeBits.y;if(channels>2)outputValues[index+2]=_engineComputeBits.z;if(channels>3)outputValues[index+3]=_engineComputeBits.w;",StringComparison.Ordinal);
    }
}
