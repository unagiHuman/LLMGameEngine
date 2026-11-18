using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    private static string SceneReadHelpers(ShaderProgram program)
    {
        bool depth = MaterialSceneSampling.ReadsDepth(program);
        var source = new StringBuilder();
        if(MaterialSceneSampling.UsesFrame(program))
            source.AppendLine("""
                struct _engineSceneFrameBlock { float4 inverseRows[4]; float4 inverseExtent; };
                [[vk::push_constant]] ConstantBuffer<_engineSceneFrameBlock> _engineSceneFrame;
                """);
        if(depth||MaterialSceneSampling.UsesFragmentDepth(program))
            source.AppendLine("""
                float _engineFragmentViewDepth(float3 fromEye)
                {
                    return max(0.0,dot(fromEye,-normalizedOr(frame.viewDirectionOrtho.xyz,float3(0,0,1))));
                }
                """);
        if(depth)
            source.AppendLine("""
                float4 _engineSample_opaqueViewDepth(float2 uv,float lod)
                {
                    if(!_engineSurfaceFinite(uv)) { _engineSurfaceInvalid=true; return float4(0); }
                    uint width,height; _engineOpaqueDepth.GetDimensions(width,height);
                    int2 size=int2(width,height);
                    int2 texel=min(int2(saturate(uv)*float2(size)),size-1);
                    float depth=_engineOpaqueDepth.Load(int3(texel,0));
                    if(depth>=1.0) return float4(1000000.0,0,0,1);
                    float2 ndc=(float2(texel)+0.5)*_engineSceneFrame.inverseExtent.xy*2.0-1.0;
                    float4 relative=transformRows(float4(ndc,depth,1),_engineSceneFrame.inverseRows);
                    if(!_engineSurfaceFinite(relative)||relative.w==0.0) { _engineSurfaceInvalid=true; return float4(0); }
                    return float4(_engineFragmentViewDepth(relative.xyz/relative.w),0,0,1);
                }
                """);
        if(MaterialSceneSampling.ReadsColor(program))
            source.AppendLine($$"""
                [[vk::binding({{MaterialSceneSampling.ColorBinding}},0)]] Texture2D<float4> _engineOpaqueColor;
                float4 _engineSample_opaqueColor(float2 uv,float lod)
                {
                    if(!_engineSurfaceFinite(uv)) { _engineSurfaceInvalid=true; return float4(0); }
                    uint width,height; _engineOpaqueColor.GetDimensions(width,height);
                    int2 last=int2(width,height)-1;
                    float2 pixel=saturate(uv)*float2(width,height)-0.5;
                    int2 low=int2(floor(pixel));
                    float2 weight=frac(pixel);
                    float4 a=_engineOpaqueColor.Load(int3(clamp(low,0,last),0));
                    float4 b=_engineOpaqueColor.Load(int3(clamp(low+int2(1,0),0,last),0));
                    float4 c=_engineOpaqueColor.Load(int3(clamp(low+int2(0,1),0,last),0));
                    float4 d=_engineOpaqueColor.Load(int3(clamp(low+1,0,last),0));
                    return lerp(lerp(a,b,weight.x),lerp(c,d,weight.x),weight.y);
                }
                """);
        return source.ToString();
    }

    private static string ValidateSceneReadReflection(string json,ShaderProgram program)
    {
        const string code="MATERIAL_SCENE_READ_REFLECTION";
        try
        {
            using var doc=JsonDocument.Parse(json);
            var parameters=doc.RootElement.GetProperty("parameters");
            JsonElement Check(string name,int index)
            {
                var match=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()==name);
                var binding=match.GetProperty("binding");
                if(binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=index||
                    (binding.TryGetProperty("space",out var space)?space.GetInt32():0)!=0)
                    throw new RenderContractException(code,name);
                return match.GetProperty("type");
            }
            if(MaterialSceneSampling.ReadsColor(program))
            {
                var type=Check("_engineOpaqueColor",MaterialSceneSampling.ColorBinding);
                var result=type.GetProperty("resultType");
                var sizes=type.GetProperty("sizes");
                if(type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="texture2D"||
                    result.GetProperty("kind").GetString()!="vector"||result.GetProperty("elementCount").GetInt32()!=4||
                    result.GetProperty("elementType").GetProperty("scalarType").GetString()!="float32"||
                    sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)
                    throw new RenderContractException(code,"_engineOpaqueColor");
            }
            if(MaterialSceneSampling.UsesFrame(program))
            {
                var push=parameters.EnumerateArray().Single(p=>p.GetProperty("name").GetString()=="_engineSceneFrame");
                var binding=push.GetProperty("binding");
                if(binding.GetProperty("kind").GetString()!="pushConstantBuffer"||binding.GetProperty("index").GetInt32()!=0)
                    throw new RenderContractException(code,"_engineSceneFrame");
                var type=push.GetProperty("type");
                var element=type.GetProperty("elementType");
                var fields=element.GetProperty("fields");
                if(type.GetProperty("kind").GetString()!="constantBuffer"||element.GetProperty("kind").GetString()!="struct"||
                    fields.GetArrayLength()!=2||fields[0].GetProperty("name").GetString()!="inverseRows"||
                    fields[0].GetProperty("binding").GetProperty("offset").GetInt32()!=0||
                    fields[0].GetProperty("binding").GetProperty("size").GetInt32()!=64||
                    fields[1].GetProperty("name").GetString()!="inverseExtent"||
                    fields[1].GetProperty("binding").GetProperty("offset").GetInt32()!=64||
                    fields[1].GetProperty("binding").GetProperty("size").GetInt32()!=16)
                    throw new RenderContractException(code,"_engineSceneFrame");
            }
            using var filtered=new MemoryStream();
            using(var writer=new Utf8JsonWriter(filtered))
            {
                writer.WriteStartObject();writer.WriteStartArray("parameters");
                foreach(var p in parameters.EnumerateArray())
                    if(p.GetProperty("name").GetString() is not("_engineOpaqueColor" or "_engineSceneFrame"))p.WriteTo(writer);
                writer.WriteEndArray();writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(filtered.ToArray());
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new RenderContractException(code,error.Message);}
    }
}
