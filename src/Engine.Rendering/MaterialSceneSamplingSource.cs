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
        if (MaterialSceneSampling.UsesVolumeMips(program))
            source.AppendLine(VolumeSampling(MaterialSceneSampling.UsesResolvedVolume(program)));
        else if(MaterialSceneSampling.ReadsColor(program))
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

    // Group the four cubic B-spline weights per axis into two linear-filter pairs.
    // Use each level's actual extent, including odd dimensions and the 1x1 tail.
    private static string VolumeSampling(bool resolved) => $$"""
        [[vk::binding({{(resolved ? MaterialSceneSampling.ResolvedVolumeBinding : MaterialSceneSampling.ColorBinding)}},0)]] Texture2D<float4> _engineOpaqueColor;
        [[vk::binding({{MaterialSceneSampling.VolumeSamplerBinding}},0)]] SamplerState _engineVolumeSampler;
        float4 _engineVolumeLevel(float2 uv, uint level)
        {
            uint w,h,count;
            _engineOpaqueColor.GetDimensions(level,w,h,count);
            float2 size = float2(w,h);
            float2 pixel = uv*size - .5;
            float2 f = frac(pixel), r = 1-f;
            float2 left = r*r*r / 6, right = f*f*f / 6;
            float2 pair = 1.0/6 + f*(.5 + f*(.5 - f/3));
            float2 center = floor(pixel)+.5;
            float2 a = (center - left/(1-pair))/size;
            float2 b = (center + 1 + right/pair)/size;
            float4 top = lerp(_engineOpaqueColor.SampleLevel(_engineVolumeSampler,a,level),
                _engineOpaqueColor.SampleLevel(_engineVolumeSampler,float2(b.x,a.y),level),pair.x);
            float4 bottom = lerp(_engineOpaqueColor.SampleLevel(_engineVolumeSampler,float2(a.x,b.y),level),
                _engineOpaqueColor.SampleLevel(_engineVolumeSampler,b,level),pair.x);
            return lerp(top,bottom,pair.y);
        }
        float4 _engineSample_opaqueColor(float2 uv,float blur)
        {
            if (!_engineSurfaceFinite(uv) || !isfinite(blur)) { _engineSurfaceInvalid=true; return float4(0); }
            uint width,height,count;
            _engineOpaqueColor.GetDimensions(0,width,height,count);
            float level = min(log2(float(width))*saturate(blur),float(count-1));
            return lerp(_engineVolumeLevel(uv,uint(floor(level))),_engineVolumeLevel(uv,uint(ceil(level))),frac(level));
        }
        """;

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
                var type=Check("_engineOpaqueColor",MaterialSceneSampling.UsesResolvedVolume(program)
                    ? MaterialSceneSampling.ResolvedVolumeBinding : MaterialSceneSampling.ColorBinding);
                var result=type.GetProperty("resultType");
                var sizes=type.GetProperty("sizes");
                if(type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="texture2D"||
                    result.GetProperty("kind").GetString()!="vector"||result.GetProperty("elementCount").GetInt32()!=4||
                    result.GetProperty("elementType").GetProperty("scalarType").GetString()!="float32"||
                    sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)
                    throw new RenderContractException(code,"_engineOpaqueColor");
            }
            bool volume = MaterialSceneSampling.UsesVolumeMips(program);
            if (volume && Check("_engineVolumeSampler", MaterialSceneSampling.VolumeSamplerBinding).GetProperty("kind").GetString() != "samplerState")
                throw new RenderContractException(code, "_engineVolumeSampler");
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
                    if(p.GetProperty("name").GetString() is not("_engineOpaqueColor" or "_engineSceneFrame") &&
                        !(volume && p.GetProperty("name").GetString() == "_engineVolumeSampler"))p.WriteTo(writer);
                writer.WriteEndArray();writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(filtered.ToArray());
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new RenderContractException(code,error.Message);}
    }
}
