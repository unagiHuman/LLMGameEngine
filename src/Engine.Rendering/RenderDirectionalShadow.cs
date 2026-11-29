using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Immutable scene-owned directional device-depth producer. Projection uses C# row-vector matrices and device depth in [0,1].</summary>
public sealed partial class RenderDirectionalShadow
{
    public const int MaximumMaps=1,MinimumSize=16,MaximumSize=2048,ParameterBytes=80;
    /// <summary>Largest PcfRadius for a cascaded map. Single-map declarations keep 0 or 1.</summary>
    public const int MaximumCascadePcfRadius=4;
    private const int MaximumDrawOptionJsonBytes=65536;
    public string Id {get;}
    public string SceneId {get;}
    public string LightId {get;}
    public Vector3 DirectionToLight {get;}
    public Matrix4x4 ViewProjection {get;}
    public int Size {get;}
    /// <summary>Nonnegative bias in device-depth units, subtracted from receiver depth before comparison.</summary>
    public float DepthBias {get;}
    /// <summary>Zero selects one filtered comparison; r averages a (2r+1)x(2r+1) texel box (r=1 is 3x3). Interpolated maps weight the edge texels bilinearly.
    /// Single maps accept 0 or 1; cascaded maps accept 0 to MaximumCascadePcfRadius. Out-of-map receivers and taps are lit.</summary>
    public int PcfRadius {get;}
    /// <summary>Comparison filter selected by the declaration and its cooked sampling product.</summary>
    public RenderShadowFilter Filter {get;}
    public string ContentSha256 {get;}
    public RenderDirectionalShadow(string id,string sceneId,RenderLight light,Matrix4x4 viewProjection,int size,float depthBias=.001f,int pcfRadius=1,RenderShadowFilter filter=RenderShadowFilter.Nearest)
        :this(id,sceneId,Light(light).Id,light.DirectionToLight,viewProjection,size,depthBias,pcfRadius,filter){}
    private static RenderLight Light(RenderLight? light)
    {
        if(light is null||light.Type!=RenderLightType.Directional||!light.CastShadow)throw new RenderContractException("RENDER_SHADOW_LIGHT");
        return light;
    }
    private RenderDirectionalShadow(string id,string sceneId,string lightId,Vector3 directionToLight,Matrix4x4 viewProjection,int size,float depthBias,int pcfRadius,RenderShadowFilter filter,int maximumPcfRadius=1)
    {
        RenderLight.ValidateId(id);RenderLight.ValidateId(sceneId);RenderLight.ValidateId(lightId);
        if(size is <MinimumSize or >MaximumSize)throw new RenderContractException("RENDER_SHADOW_SIZE");
        if(!float.IsFinite(depthBias)||depthBias is <0 or >1)throw new RenderContractException("RENDER_SHADOW_SAMPLING");
        if(pcfRadius<0||pcfRadius>maximumPcfRadius)throw new RenderContractException("RENDER_SHADOW_SAMPLING",maximumPcfRadius==1
            ?"A single-map directional shadow accepts PcfRadius 0 or 1. Use cascades for radius 2 to "+MaximumCascadePcfRadius+"."
            :"Cascaded shadow maps accept PcfRadius 0 to "+MaximumCascadePcfRadius+".");
        if(filter is not (RenderShadowFilter.Nearest or RenderShadowFilter.Interpolated))throw new RenderContractException("RENDER_SHADOW_FILTER");
        if(!RenderMath.Finite(directionToLight)||MathF.Abs(directionToLight.LengthSquared()-1)>1e-5f)throw new RenderContractException("RENDER_SHADOW_DIRECTION");
        if(!RenderMath.Finite(viewProjection)||viewProjection.M14!=0||viewProjection.M24!=0||viewProjection.M34!=0||viewProjection.M44!=1||!Matrix4x4.Invert(viewProjection,out var inverse)||!RenderMath.Finite(inverse))throw new RenderContractException("RENDER_SHADOW_PROJECTION");
        var gradient=new Vector3(viewProjection.M13,viewProjection.M23,viewProjection.M33);
        if(!float.IsFinite(gradient.LengthSquared())||gradient.LengthSquared()<=0||Vector3.Dot(Vector3.Normalize(gradient),-directionToLight)<1-1e-5f)throw new RenderContractException("RENDER_SHADOW_PROJECTION_DIRECTION");
        Id=id;SceneId=sceneId;LightId=lightId;DirectionToLight=directionToLight;ViewProjection=viewProjection;Size=size;DepthBias=depthBias;PcfRadius=pcfRadius;Filter=filter;
        cascades=[new(id,viewProjection,size,0,1,depthBias,pcfRadius)];
        ContentSha256=ShaderTypes.Hash((Filter==RenderShadowFilter.Nearest?"render-directional-shadow-v1\n":"render-directional-shadow-v2\n")+ToJson());
    }
    public string ToJson()
    {using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))WriteTo(writer);return Encoding.UTF8.GetString(stream.ToArray());}
    public void WriteTo(Utf8JsonWriter writer)
    {
        if(IsCascaded){WriteCascadesTo(writer);return;}
        ArgumentNullException.ThrowIfNull(writer);writer.WriteStartObject();writer.WriteNumber("schemaVersion",Filter==RenderShadowFilter.Nearest?1:3);writer.WriteString("id",Id);writer.WriteString("sceneId",SceneId);writer.WriteString("lightId",LightId);
        writer.WriteStartArray("directionToLight");writer.WriteNumberValue(DirectionToLight.X);writer.WriteNumberValue(DirectionToLight.Y);writer.WriteNumberValue(DirectionToLight.Z);writer.WriteEndArray();
        var m=ViewProjection;writer.WriteStartArray("viewProjection");foreach(float v in new[]{m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44})writer.WriteNumberValue(v);writer.WriteEndArray();
        writer.WriteNumber("size",Size);writer.WriteNumber("depthBias",DepthBias);writer.WriteNumber("pcfRadius",PcfRadius);
        if(Filter==RenderShadowFilter.Interpolated)writer.WriteString("filter","Interpolated");writer.WriteEndObject();
    }
    public static RenderDirectionalShadow ParseJson(string json)
    {
        // Schema 5 can carry instance layers; the other schemas keep their 16 KiB limit.
        if(json is null||Encoding.UTF8.GetByteCount(json)>MaximumDrawOptionJsonBytes)throw new RenderContractException("RENDER_SHADOW_JSON_SIZE");
        try
        {
            using var document=JsonDocument.Parse(json,new(){MaxDepth=4});var root=document.RootElement;
            int version=root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("schemaVersion",out var schema)?schema.GetInt32():0;
            if(version==5)return ParseDrawOptionCascades(root);
            if(Encoding.UTF8.GetByteCount(json)>16384)throw new RenderContractException("RENDER_SHADOW_JSON_SIZE");
            if(version is 2 or 4)return ParseCascades(root,version==4);
            if(Encoding.UTF8.GetByteCount(json)>4096)throw new RenderContractException("RENDER_SHADOW_JSON_SIZE");
            string[] keys=version==3?["schemaVersion","id","sceneId","lightId","directionToLight","viewProjection","size","depthBias","pcfRadius","filter"]:["schemaVersion","id","sceneId","lightId","directionToLight","viewProjection","size","depthBias","pcfRadius"];
            if(root.ValueKind!=JsonValueKind.Object)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");var names=root.EnumerateObject().Select(p=>p.Name).ToArray();
            if(names.Length!=keys.Length||names.Distinct(StringComparer.Ordinal).Count()!=names.Length||names.Any(n=>!keys.Contains(n,StringComparer.Ordinal)))throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
            if(root.GetProperty("schemaVersion").GetInt32() is not (1 or 3))throw new RenderContractException("RENDER_SHADOW_JSON_VERSION");
            var filter=version==3?ReadFilteredMode(root):RenderShadowFilter.Nearest;
            var d=root.GetProperty("directionToLight");var p=root.GetProperty("viewProjection");if(d.ValueKind!=JsonValueKind.Array||d.GetArrayLength()!=3||p.ValueKind!=JsonValueKind.Array||p.GetArrayLength()!=16)throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
            float[] m=p.EnumerateArray().Select(v=>v.GetSingle()).ToArray();
            return new(root.GetProperty("id").GetString()??"",root.GetProperty("sceneId").GetString()??"",root.GetProperty("lightId").GetString()??"",new(d[0].GetSingle(),d[1].GetSingle(),d[2].GetSingle()),new(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]),root.GetProperty("size").GetInt32(),root.GetProperty("depthBias").GetSingle(),root.GetProperty("pcfRadius").GetInt32(),filter);
        }
        catch(Exception error)when(error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException){throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");}
    }
    private static RenderShadowFilter ReadFilteredMode(JsonElement root)
    {
        var value=root.GetProperty("filter");
        if(value.ValueKind!=JsonValueKind.String||value.GetString()!="Interpolated")throw new RenderContractException("RENDER_SHADOW_JSON_SCHEMA");
        return RenderShadowFilter.Interpolated;
    }
}
