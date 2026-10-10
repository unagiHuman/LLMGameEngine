using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    private const string PreviousFrameDeclaration="struct _enginePreviousFrameParameters {float4 values[7];};\n[[vk::binding(4,0)]] ConstantBuffer<_enginePreviousFrameParameters> _enginePreviousFrame;\n";
    private const string TemporalMaterialHelpers="""
        void _engineWriteTransparentTemporal(inout FragmentOutput o,_engineSurface s,VertexOutput i)
        {
            if(s.baseColor.w<=0.0)discard;
            o.temporalColor=o.color;
            bool fields=_engineSurfaceFinite(s.previousWorldPosition)&&_engineSurfaceFinite(s.temporalIdentity)&&s.temporalIdentity>=1.0&&s.temporalIdentity<=16777216.0&&floor(s.temporalIdentity)==s.temporalIdentity&&_engineSurfaceFinite(s.temporalReactive)&&s.temporalReactive>=0.0&&s.temporalReactive<=1.0;
            o.temporalGuide=fields?float4(i.position.z,s.temporalIdentity,s.baseColor.w,s.temporalReactive):asfloat(uint4(0x7fc00000u));
            o.temporalCoverage=s.baseColor.w;
            o.temporalMotion=float4(0.0);
            if(!fields||!s.temporalValid||_enginePreviousFrame.values[6].x!=1.0)return;
            float3 p=s.previousWorldPosition;
            float4 clip=p.x*_enginePreviousFrame.values[0]+p.y*_enginePreviousFrame.values[1]+p.z*_enginePreviousFrame.values[2]+_enginePreviousFrame.values[3];
            if(!_engineSurfaceFinite(clip)||clip.w<=1e-8)return;
            float3 ndc=clip.xyz/clip.w;float2 uv=ndc.xy*.5+.5;
            if(!_engineSurfaceFinite(ndc)||any(uv<0.0)||any(uv>1.0)||ndc.z<0.0||ndc.z>=1.0)return;
            o.temporalMotion=float4(uv,ndc.z,1.0);
        }
        """;
    private static string WrapTemporalSurface(string source,ShaderProgram fragment)
    {
        if(!IsTemporal(fragment))return source;
        const string target="uint objectId:SV_Target1;";
        if(!source.Contains(target,StringComparison.Ordinal))throw new RenderContractException("MATERIAL_TEMPORAL_WRAPPER_SOURCE");
        source=source.Replace(target,target+"float4 temporalMotion:SV_Target3;float4 temporalGuide:SV_Target4;float temporalCoverage:SV_Target5;float4 temporalColor:SV_Target6;",StringComparison.Ordinal);
        const string insertion="[shader(\"fragment\")]\nFragmentOutput fragmentMain";
        int fragmentStart=source.IndexOf(insertion,StringComparison.Ordinal);
        if(fragmentStart<0)throw new RenderContractException("MATERIAL_TEMPORAL_WRAPPER_SOURCE");
        // The vertex entry point has the same object-ID return tail. Only the fragment region
        // contains an authored Surface and may write the temporal MRTs or discard coverage.
        string fragmentSource=source[fragmentStart..];
        fragmentSource=fragmentSource.Replace("o.objectId=i.objectId;return o;","_engineWriteTransparentTemporal(o,_engineAuthoredSurface,i);o.objectId=i.objectId;return o;",StringComparison.Ordinal);
        fragmentSource=fragmentSource.Replace("FragmentOutput invalid;invalid.color=","FragmentOutput invalid;invalid.temporalMotion=float4(0.0);invalid.temporalGuide=asfloat(uint4(0x7fc00000u));invalid.temporalCoverage=0.0;invalid.temporalColor=asfloat(uint4(0x7fc00000u));invalid.color=",StringComparison.Ordinal);
        return PreviousFrameDeclaration+source[..fragmentStart]+TemporalMaterialHelpers+"\n"+fragmentSource;
    }
    private static string ValidatePreviousFrameReflection(string json)
    {
        try
        {
            using var document=JsonDocument.Parse(json);var parameters=document.RootElement.GetProperty("parameters");
            var matches=parameters.EnumerateArray().Where(p=>p.GetProperty("name").GetString()=="_enginePreviousFrame").ToArray();
            if(matches.Length!=1)throw new RenderContractException("MATERIAL_PREVIOUS_VIEW_REFLECTION");
            var p=matches[0];var binding=p.GetProperty("binding");var type=p.GetProperty("type");
            if(binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=4
                ||(binding.TryGetProperty("space",out var space)?space.GetInt32():0)!=0||type.GetProperty("kind").GetString()!="constantBuffer")throw new RenderContractException("MATERIAL_PREVIOUS_VIEW_REFLECTION");
            var element=type.GetProperty("elementType");var fields=element.GetProperty("fields");
            if(element.GetProperty("kind").GetString()!="struct"||element.GetProperty("sizes").EnumerateArray().Single(v=>v.GetProperty("kind").GetString()=="uniform").GetProperty("value").GetInt32()!=112||fields.GetArrayLength()!=1)throw new RenderContractException("MATERIAL_PREVIOUS_VIEW_REFLECTION");
            var field=fields[0];var slot=field.GetProperty("binding");var array=field.GetProperty("type");var vector=array.GetProperty("elementType");
            if(field.GetProperty("name").GetString()!="values"||slot.GetProperty("kind").GetString()!="uniform"||slot.GetProperty("offset").GetInt32()!=0||slot.GetProperty("size").GetInt32()!=112||slot.GetProperty("elementStride").GetInt32()!=16||array.GetProperty("kind").GetString()!="array"||array.GetProperty("elementCount").GetInt32()!=7||array.GetProperty("uniformStride").GetInt32()!=16||vector.GetProperty("kind").GetString()!="vector"||vector.GetProperty("elementCount").GetInt32()!=4||vector.GetProperty("elementType").GetProperty("kind").GetString()!="scalar"||vector.GetProperty("elementType").GetProperty("scalarType").GetString()!="float32")throw new RenderContractException("MATERIAL_PREVIOUS_VIEW_REFLECTION");
            using var result=new MemoryStream();using(var writer=new Utf8JsonWriter(result)){writer.WriteStartObject();writer.WriteStartArray("parameters");foreach(var item in parameters.EnumerateArray())if(item.GetProperty("name").GetString()!="_enginePreviousFrame")item.WriteTo(writer);writer.WriteEndArray();writer.WriteEndObject();}
            return Encoding.UTF8.GetString(result.ToArray());
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new RenderContractException("MATERIAL_PREVIOUS_VIEW_REFLECTION");}
    }
}
