using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public enum RenderLightType { Directional, Point, Spot }

/// <summary>Immutable light. Directional uses radiance; Point/Spot use radiant intensity with inverse-square attenuation.</summary>
public sealed class RenderLight
{
    public string Id {get;}
    public RenderLightType Type {get;}
    public Vector3 Position {get;}
    /// <summary>Directional: surface-to-light. Spot: outward emission direction. Point: zero.</summary>
    public Vector3 Direction {get;}
    public Vector3 DirectionToLight=>Type==RenderLightType.Directional?Direction:throw new RenderContractException("RENDER_LIGHT_DIRECTION_TYPE");
    public Vector3 EmissionDirection=>Type==RenderLightType.Spot?Direction:throw new RenderContractException("RENDER_LIGHT_DIRECTION_TYPE");
    public Vector3 LinearColor {get;}
    public float Intensity {get;}
    public float Range {get;}
    public float InnerRadians {get;}
    public float OuterRadians {get;}
    public bool CastShadow {get;}
    internal static void ValidateId(string id)
    {if(id is not{Length:>0 and <=64}||!id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-'))throw new RenderContractException("RENDER_LIGHT_ID");}
    public RenderLight(string id,RenderLightType type,Vector3 position,Vector3 direction,Vector3 linearColor,float intensity,
        float range=10f,float innerRadians=0f,float outerRadians=MathF.PI/4,bool castShadow=false)
        :this(id,type,position,direction,linearColor,intensity,range,innerRadians,outerRadians,castShadow,false){}
    private RenderLight(string id,RenderLightType type,Vector3 position,Vector3 direction,Vector3 linearColor,float intensity,
        float range,float innerRadians,float outerRadians,bool castShadow,bool preserveDirection)
    {
        ValidateId(id);if(!Enum.IsDefined(type))throw new RenderContractException("RENDER_LIGHT_TYPE");
        if(castShadow&&type!=RenderLightType.Directional)throw new RenderContractException("RENDER_LIGHT_SHADOW_UNSUPPORTED");
        if(!RenderMath.Finite(position)||!RenderMath.Finite(direction)||!RenderMath.Finite(linearColor)||linearColor.X<0||linearColor.Y<0||linearColor.Z<0||!float.IsFinite(intensity)||intensity<0||!float.IsFinite(range)||!float.IsFinite(innerRadians)||!float.IsFinite(outerRadians))throw new RenderContractException("RENDER_LIGHT_VALUE");
        if(type!=RenderLightType.Directional&&range<=0)throw new RenderContractException("RENDER_LIGHT_RANGE");
        if(type==RenderLightType.Spot&&(innerRadians<0||outerRadians<=innerRadians||outerRadians>MathF.PI/2))throw new RenderContractException("RENDER_LIGHT_CONE");
        if(type==RenderLightType.Spot&&!(MathF.Cos(innerRadians)>MathF.Cos(outerRadians)))throw new RenderContractException("RENDER_LIGHT_CONE");
        if(type!=RenderLightType.Point)
        {
            float square=direction.LengthSquared();if(!float.IsFinite(square)||square<=0)throw new RenderContractException("RENDER_LIGHT_DIRECTION");
            if(preserveDirection){if(MathF.Abs(square-1f)>1e-5f)throw new RenderContractException("RENDER_LIGHT_DIRECTION");}
            else direction=Vector3.Normalize(direction);
            if(!RenderMath.Finite(direction))throw new RenderContractException("RENDER_LIGHT_DIRECTION");
        }
        Id=id;Type=type;CastShadow=castShadow;Position=type==RenderLightType.Directional?Vector3.Zero:position;
        Direction=type==RenderLightType.Point?Vector3.Zero:direction;LinearColor=linearColor;Intensity=intensity;
        Range=type==RenderLightType.Directional?0:range;InnerRadians=type==RenderLightType.Spot?innerRadians:0;OuterRadians=type==RenderLightType.Spot?outerRadians:0;
    }
    public static RenderLight Directional(string id,Vector3 directionToLight,Vector3 linearColor,float radiance,bool castShadow=false)
        =>new(id,RenderLightType.Directional,Vector3.Zero,directionToLight,linearColor,radiance,0,0,0,castShadow);
    public static RenderLight Point(string id,Vector3 position,Vector3 linearColor,float radiantIntensity,float range,bool castShadow=false)
        =>new(id,RenderLightType.Point,position,Vector3.Zero,linearColor,radiantIntensity,range,0,0,castShadow);
    public static RenderLight Spot(string id,Vector3 position,Vector3 emissionDirection,Vector3 linearColor,float radiantIntensity,float range,float innerRadians,float outerRadians,bool castShadow=false)
        =>new(id,RenderLightType.Spot,position,emissionDirection,linearColor,radiantIntensity,range,innerRadians,outerRadians,castShadow);
    /// <summary>Change only the immutable intensity, preserving the exact ID, direction and shadow dependency.</summary>
    public RenderLight WithIntensity(float intensity)
        =>new(Id,Type,Position,Direction,LinearColor,intensity,Range,InnerRadians,OuterRadians,CastShadow,true);
    internal static RenderLight Restore(string id,RenderLightType type,Vector3 position,Vector3 direction,Vector3 linearColor,float intensity,
        float range,float innerRadians,float outerRadians,bool castShadow)
        =>new(id,type,position,direction,linearColor,intensity,range,innerRadians,outerRadians,castShadow,true);
}

/// <summary>Owned ordinal light set. Shadow requests require explicit Material shadow resources; null lighting retains the legacy route.</summary>
public sealed class RenderLighting
{
    public const int MaximumLights=16,LightBufferBytes=1040;
    public const float MinimumDistanceSquared=.0001f;
    private readonly RenderLight[] lights;
    private readonly byte[] buffer;
    public RenderBudgetPolicy? DeviceBudget {get;}
    public int BufferBytes=>buffer.Length;
    public RenderLight[] Lights=>lights.ToArray();
    public int Count=>lights.Length;
    public string ContentSha256 {get;}
    public RenderLighting(IEnumerable<RenderLight>? lights=null):this(lights,null){}
    public RenderLighting(IEnumerable<RenderLight>? lights,RenderBudgetPolicy? deviceBudget)
    {
        DeviceBudget=deviceBudget;int limit=deviceBudget is null?MaximumLights:(int)Math.Min(Math.Max(0,(deviceBudget.InputBytes-16)/64),16777216);var owned=lights?.Take(checked(limit+1)).ToArray()??[];deviceBudget?.ValidateInput(checked(16L+owned.Length*64L));
        if(owned.Length>limit||owned.Any(l=>l is null))throw new RenderContractException("RENDER_LIGHT_CAPACITY");
        if(owned.Select(l=>l.Id).Distinct(StringComparer.Ordinal).Count()!=owned.Length)throw new RenderContractException("RENDER_LIGHT_DUPLICATE_ID");
        this.lights=owned.OrderBy(l=>l.Id,StringComparer.Ordinal).ToArray();buffer=new byte[deviceBudget is null?LightBufferBytes:checked(16+64*owned.Length)];
        void Float(int index,float value)=>BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(index*4,4),BitConverter.SingleToInt32Bits(value));
        Float(0,owned.Length);
        for(int i=0;i<this.lights.Length;i++)
        {
            var light=this.lights[i];int o=4+i*16;
            Float(o,light.Position.X);Float(o+1,light.Position.Y);Float(o+2,light.Position.Z);Float(o+3,(float)light.Type);
            Float(o+4,light.Direction.X);Float(o+5,light.Direction.Y);Float(o+6,light.Direction.Z);Float(o+7,light.Range);
            Float(o+8,light.LinearColor.X);Float(o+9,light.LinearColor.Y);Float(o+10,light.LinearColor.Z);Float(o+11,light.Intensity);
            Float(o+12,MathF.Cos(light.InnerRadians));Float(o+13,MathF.Cos(light.OuterRadians));
        }
        // IDs participate in ownership/value identity; they do not become GPU floating-point data.
        ContentSha256=ShaderTypes.Hash((deviceBudget is null?"render-lighting-v1\n":"render-lighting-device-v2\n")+string.Join('\n',this.lights.Select(l=>l.Id))+"\n"+Convert.ToHexStringLower(buffer));
        if(this.lights.Any(l=>l.CastShadow))ContentSha256=ShaderTypes.Hash("render-lighting-shadow-v1\n"+ContentSha256+"\n"+string.Join('\n',this.lights.Where(l=>l.CastShadow).Select(l=>l.Id)));
    }
    public RenderLighting WithLight(RenderLight light)
    {ArgumentNullException.ThrowIfNull(light);return new(lights.Where(l=>l.Id!=light.Id).Append(light),DeviceBudget);}
    public RenderLighting WithoutLight(string id)
    {RenderLight.ValidateId(id);if(!lights.Any(l=>l.Id==id))throw new RenderContractException("RENDER_LIGHT_ID_UNKNOWN");return new(lights.Where(l=>l.Id!=id),DeviceBudget);}
    public byte[] ExportBuffer()=>buffer.ToArray();
    public void WriteBuffer(Span<byte> destination)
    {if(destination.Length<buffer.Length)throw new ArgumentException("照明bufferの領域が不足しています。",nameof(destination));buffer.CopyTo(destination);}
    public string ToJson()
    {using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))WriteTo(writer);return Encoding.UTF8.GetString(stream.ToArray());}
    public void WriteTo(Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);writer.WriteStartObject();writer.WriteNumber("schemaVersion",DeviceBudget is null?1:2);if(DeviceBudget is{} policy){writer.WriteString("capability",MaterialShaderAuthoring.DeviceMaterialCapability);writer.WritePropertyName("budget");policy.WriteTo(writer);}writer.WriteStartArray("lights");
        void Vector(string name,Vector3 value){writer.WriteStartArray(name);writer.WriteNumberValue(value.X);writer.WriteNumberValue(value.Y);writer.WriteNumberValue(value.Z);writer.WriteEndArray();}
        foreach(var light in lights)
        {
            writer.WriteStartObject();writer.WriteString("id",light.Id);writer.WriteString("type",light.Type.ToString());
            Vector("position",light.Position);Vector("direction",light.Direction);Vector("linearColor",light.LinearColor);
            writer.WriteNumber("intensity",light.Intensity);writer.WriteNumber("range",light.Range);writer.WriteNumber("innerRadians",light.InnerRadians);writer.WriteNumber("outerRadians",light.OuterRadians);writer.WriteBoolean("castShadow",light.CastShadow);writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteEndObject();
    }
    public static RenderLighting ParseJson(string json)=>ParseJson(json,null);
    public static RenderLighting ParseJson(string json,RenderBudgetPolicy? budget)
    {
        if(json is null||Encoding.UTF8.GetByteCount(json)>(budget?.InputBytes??16384))throw new RenderContractException("RENDER_LIGHT_JSON_SIZE");
        try
        {
            using var document=JsonDocument.Parse(json,new(){MaxDepth=5});var root=document.RootElement;int version=root.GetProperty("schemaVersion").GetInt32();if(version==2){if(budget is null)throw new RenderContractException("RENDER_LIGHT_DEVICE_BUDGET_REQUIRED");Keys(root,"schemaVersion","capability","budget","lights");if(root.GetProperty("capability").GetString()!=MaterialShaderAuthoring.DeviceMaterialCapability)throw new RenderContractException("RENDER_LIGHT_JSON_VERSION");var saved=RenderBudgetPolicy.Read(root.GetProperty("budget"));if(saved.InputBytes>budget.InputBytes||saved.NativeBytes>budget.NativeBytes)throw new RenderContractException("RENDER_LIGHT_READER_BUDGET");budget=saved;}else {Keys(root,"schemaVersion","lights");if(version!=1)throw new RenderContractException("RENDER_LIGHT_JSON_VERSION");budget=null;}

            var entries=root.GetProperty("lights");if(entries.ValueKind!=JsonValueKind.Array||entries.GetArrayLength()>(budget is null?MaximumLights:Math.Min((budget.InputBytes-16)/64,16777216)))throw new RenderContractException("RENDER_LIGHT_CAPACITY");
            Vector3 Vector(JsonElement value){if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()!=3)throw new RenderContractException("RENDER_LIGHT_JSON_SCHEMA");return new(value[0].GetSingle(),value[1].GetSingle(),value[2].GetSingle());}
            var lights=new List<RenderLight>();
            foreach(var entry in entries.EnumerateArray())
            {
                Keys(entry,"id","type","position","direction","linearColor","intensity","range","innerRadians","outerRadians","castShadow");
                string text=entry.GetProperty("type").GetString()??"";if(!Enum.TryParse<RenderLightType>(text,false,out var type)||!Enum.IsDefined(type)||type.ToString()!=text)throw new RenderContractException("RENDER_LIGHT_TYPE");
                lights.Add(RenderLight.Restore(entry.GetProperty("id").GetString()??"",type,Vector(entry.GetProperty("position")),Vector(entry.GetProperty("direction")),Vector(entry.GetProperty("linearColor")),entry.GetProperty("intensity").GetSingle(),entry.GetProperty("range").GetSingle(),entry.GetProperty("innerRadians").GetSingle(),entry.GetProperty("outerRadians").GetSingle(),entry.GetProperty("castShadow").GetBoolean()));
            }
            return new(lights,budget);
        }
        catch(Exception error)when(error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException){throw new RenderContractException("RENDER_LIGHT_JSON_SCHEMA");}
    }
    private static void Keys(JsonElement value,params string[] keys)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new RenderContractException("RENDER_LIGHT_JSON_SCHEMA");var names=value.EnumerateObject().Select(p=>p.Name).ToArray();
        if(names.Length!=keys.Length||names.Distinct(StringComparer.Ordinal).Count()!=names.Length||names.Any(n=>!keys.Contains(n,StringComparer.Ordinal)))throw new RenderContractException("RENDER_LIGHT_JSON_SCHEMA");
    }
}
