using System.Numerics;
using System.Text;

namespace Engine.Rendering;

/// <summary>First real DSL authoring slice: linear HDR to encoded SDR, using the existing 64-byte post ABI.</summary>
public static class PostShaderAuthoring
{
    public const string BindingAbi="engine-post-64-v1";
    public static ShaderProgram Preset(string name)
    {
        if(name is not("tone" or "warm" or "monochrome"))throw new RenderContractException("POST_PRESET");
        var b=new ShaderGraphBuilder();var source=new ShaderSourceSpan("src/Engine.Rendering/PostShaderAuthoring.cs",13,0,"Preset");
        var color=b.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor,source);
        var exposure=b.Uniform<ShaderFloat>("exposure",source:source);var contrast=b.Uniform<ShaderFloat>("contrast",source:source);var saturation=b.Uniform<ShaderFloat>("saturation",source:source);
        var c=b.Scale(b.Rgb(color,source),exposure,source);
        if(name=="warm")c=b.Multiply(c,b.Constant(new Vector3(1.12f,.95f,.78f),source:source),source);
        var l=b.Dot(c,b.Constant(new Vector3(.2126f,.7152f,.0722f),source:source),source);
        var s=name=="monochrome"?b.Constant(0f,source):saturation;
        c=b.Lerp(b.Broadcast(l,source),c,s,source);
        c=b.Max(b.Add(b.Scale(b.Subtract(c,b.Constant(new Vector3(.18f),source:source),source),contrast,source),b.Constant(new Vector3(.18f),source:source),source),b.Constant(Vector3.Zero,source:source),source);
        c=b.Divide(c,b.Add(b.Constant(Vector3.One,source:source),c,source),source);
        return b.Build("engineTone",b.Compose(b.Saturate(b.LinearToSrgb(c,source),source),b.Constant(1f,source),source));
    }
    public static ShaderBuildResult Generate(ShaderProgram program)
    {
        Validate(program);return ShaderCompiler.Generate(program,bindingAbi:BindingAbi);
    }
    public static void Validate(ShaderProgram program)
    {
        if(program.ComputePairOutputs is not null)throw new RenderContractException("POST_COMPUTE_PAIR_UNSUPPORTED");
        if(RenderViewShader.RequiresCoordinates(program))throw new RenderContractException("POST_VIEW_COORDINATE_UNSUPPORTED");
        if (program.Resources.Length != 0) throw new RenderContractException("POST_RESOURCE_UNSUPPORTED");
        if(program.Stage!=ShaderStage.Compute)throw new RenderContractException("POST_STAGE");
        if(program.OutputSemantic!=ShaderSemantic.SrgbColor)throw new RenderContractException("POST_OUTPUT_COLOR_SPACE");
        foreach(var p in program.Parameters)
        {
            bool valid=p.Name switch
            {
                "color"=>p.Kind=="input"&&p.Type==ShaderValueType.Float4&&p.Semantic==ShaderSemantic.LinearColor,
                "uv"=>p.Kind=="input"&&p.Type==ShaderValueType.Float2&&p.Semantic==ShaderSemantic.None,
                "exposure" or "contrast" or "saturation"=>p.Kind=="uniform"&&p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                _=>false
            };
            if(!valid)throw new RenderContractException("POST_PARAMETER_CONTRACT");
        }
    }
    public static string Wrap(ShaderProgram program,ShaderBuildResult generated)
    {
        Validate(program);if(!generated.Success)throw new RenderContractException("POST_IR_INVALID");
        if(generated.Manifest!.IrSha256!=program.IrSha256||generated.Manifest.BindingAbi!=BindingAbi)throw new RenderContractException("POST_GENERATION_IDENTITY");
        string arguments=string.Join(",",program.Parameters.Select(p=>p.Name switch{"color"=>"color","uv"=>"uv",_=>"p."+p.Name}));
        // Generated function goes first: its original 1-based SourceMap line numbers remain valid.
        string source=generated.GeneratedSource+"\n"+"""
        [[vk::binding(1,0)]] StructuredBuffer<float> inputValues;
        [[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;
        struct Parameters { uint width,height,outWidth,outHeight; uint mode,uiCount,pad0,pad1; float threshold,intensity,exposure,contrast; float saturation,pad2,pad3,pad4; };
        [[vk::push_constant]] ConstantBuffer<Parameters> p;
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
            uint index=(tid.y*p.outWidth+tid.x)*4;
            float4 color=float4(inputValues[index],inputValues[index+1],inputValues[index+2],inputValues[index+3]);
            float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
        """+"\n    float4 result="+program.EntryPoint+"("+arguments+");\n"+"""
            outputValues[index]=result.x;outputValues[index+1]=result.y;outputValues[index+2]=result.z;outputValues[index+3]=result.w;
        }
        """+"\n";
        if(program.UsesTranscendentalExpressions||program.RequiresGraphFunctionChecks)
        {
            source=source.Replace("[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;", "[[vk::binding(2,0)]] RWStructuredBuffer<float> outputValues;\n"+ColorShaderAuthoring.SamplingSource(program,0,forceGuard:true),StringComparison.Ordinal);
            source=source.Replace("    float4 result="+program.EntryPoint, "    _engineSampleInvalid=false;\n    float4 result="+program.EntryPoint,StringComparison.Ordinal);
            source=source.Replace("    outputValues[index]=result.x;outputValues[index+1]=result.y;outputValues[index+2]=result.z;outputValues[index+3]=result.w;", "    float4 checkedResult=(_engineSampleInvalid||!_engineSampleFinite(result))?asfloat(uint4(0x7fc00000u)):result;outputValues[index]=checkedResult.x;outputValues[index+1]=checkedResult.y;outputValues[index+2]=checkedResult.z;outputValues[index+3]=checkedResult.w;",StringComparison.Ordinal);
        }
        return source;
    }
}
