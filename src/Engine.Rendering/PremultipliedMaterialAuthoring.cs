using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string PremultipliedSurfaceBindingAbi="engine-premultiplied-surface-v1";
    public const string PremultipliedTemporalBindingAbi="engine-premultiplied-temporal-surface-v1";
    public const string TransparentTemporalCapability="forward-transparent-temporal-v1";
    private const string PremultipliedPrefix="enginePremultiplied_";
    internal const string ThreeBlendCutoutMarker = "tCut_";
    internal static bool IsThreeBlendCutout(ShaderProgram program) => program.HasGlslTranslucentMaterial &&
        program.EntryPoint.StartsWith(PremultipliedPrefix + ThreeBlendCutoutMarker, StringComparison.Ordinal);
    private const string UnmultipliedForwardMarker = "engineStraightBlend_";
    internal static string UnmultipliedForwardEntryPoint(string entry) => UnmultipliedForwardMarker + entry;
    /// <summary>The same output for a built-in Three material, whose model, light and output names leave little of the 64 characters.</summary>
    internal const string ThreeStraightBlendMarker = "bM_";
    internal static bool HasUnmultipliedForwardOutput(ShaderProgram program) =>
        IsPremultiplied(program) && (program.EntryPoint.Contains(UnmultipliedForwardMarker, StringComparison.Ordinal) ||
            IsForwardPremultipliedEntry(program.EntryPoint) && HasOutputFog(program) &&
            program.EntryPoint.Contains("_" + ThreeStraightBlendMarker, StringComparison.Ordinal));
    private const string ForwardPremultipliedPrefix=PremultipliedPrefix+"surface_";
    internal static string ForwardPremultipliedEntryPoint(string entry, bool lit, ForwardClassicLighting? model) =>
        PremultipliedEntryPoint("surface_" + (model?.ToString() ?? (lit ? "Pbr" : "Unlit")) + "_" + entry);
    internal static bool IsForwardPremultipliedEntry(string entry) =>
        entry.StartsWith(ForwardPremultipliedPrefix+"Unlit_",StringComparison.Ordinal) || IsLitForwardPremultipliedEntry(entry);
    internal static bool IsLitForwardPremultipliedEntry(string entry) =>
        entry.StartsWith(ForwardPremultipliedPrefix+"Pbr_",StringComparison.Ordinal) || ClassicPremultipliedModel(entry) is not null;
    private static ForwardClassicLighting? ClassicPremultipliedModel(string entry) =>
        entry.StartsWith(ForwardPremultipliedPrefix+"Lambert_",StringComparison.Ordinal) ? ForwardClassicLighting.Lambert :
        entry.StartsWith(ForwardPremultipliedPrefix+"Phong_",StringComparison.Ordinal) ? ForwardClassicLighting.Phong :
        entry.StartsWith(ForwardPremultipliedPrefix+"Toon_",StringComparison.Ordinal) ? ForwardClassicLighting.Toon : null;
    /// <summary>An explicit entry-point marker is retained in owned IR; no field or old IR serialization changes.</summary>
    public static string PremultipliedEntryPoint(string entry)
    {if(!ShaderTypes.Identifier(entry))throw new RenderContractException("MATERIAL_PREMULTIPLIED_ENTRY");return PremultipliedPrefix+entry;}
    internal const string GlslTranslucentSupport="Use GlslOutputs.TranslucentMaterial with the Forward premultiplied blend. It respects author order, keeps opaque depth, and cannot cast shadows.";
    internal static bool IsPremultipliedEntry(string entry)=>entry.StartsWith(PremultipliedPrefix,StringComparison.Ordinal);
    internal static bool IsTemporalEntry(string entry)=>entry.StartsWith(PremultipliedPrefix+"temporal_",StringComparison.Ordinal);
    public static bool IsPremultiplied(ShaderProgram program)=>program.SurfaceOutputs is not null&&IsPremultipliedEntry(program.EntryPoint);
    public static string PremultipliedTemporalEntryPoint(string entry)=>PremultipliedEntryPoint("temporal_"+entry);
    public static bool IsTemporal(ShaderProgram program)=>program.SurfaceOutputs?.Temporal is not null&&program.EntryPoint.StartsWith(PremultipliedPrefix+"temporal_",StringComparison.Ordinal);
    public static bool RequiresOpaqueDepth(ShaderProgram program)=>IsPremultiplied(program)&&program.Parameters.Any(p=>p.Kind=="input"&&p.Name is "opaqueDeviceDepth" or "opaqueRayDistanceGap");
    private const string OpaqueRayDistanceHelper="""
        float _engineOpaqueRayDistanceGap(float3 world,float4 pixel)
        {
            float depth=_engineOpaqueDepth.Load(int3(int2(pixel.xy),0));
            if(depth>=1.0)return 1000000.0;
            float4 point=transformRows(float4(world,1.0),frame.viewRows);
            float gap=0.0;
            if(frame.viewDirectionOrtho.w>0.0)
            {
                float3 direction=-normalizedOr(frame.viewDirectionOrtho.xyz,float3(0,0,1));
                float4 ray=transformRows(float4(direction,0.0),frame.viewRows);
                float denominator=ray.z-depth*ray.w;
                if(abs(denominator)>1e-20)gap=(depth*point.w-point.z)/denominator;
            }
            else
            {
                float3 delta=world-frame.eyeExposure.xyz;
                float4 eye=transformRows(float4(frame.eyeExposure.xyz,1.0),frame.viewRows);
                float4 ray=point-eye;
                float denominator=ray.z-depth*ray.w;
                if(abs(denominator)>1e-20)gap=((depth*eye.w-eye.z)/denominator-1.0)*length(delta);
            }
            return isfinite(gap)?gap:0.0;
        }
        """;
    private static string ValidateOpaqueDepthReflection(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);var parameters=doc.RootElement.GetProperty("parameters");
            var matches=parameters.EnumerateArray().Where(p=>p.GetProperty("name").GetString()=="_engineOpaqueDepth").ToArray();
            if(matches.Length!=1)throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_REFLECTION");
            var parameter=matches[0];var binding=parameter.GetProperty("binding");var type=parameter.GetProperty("type");
            if(binding.GetProperty("kind").GetString()!="descriptorTableSlot"||binding.GetProperty("index").GetInt32()!=3
                ||(binding.TryGetProperty("space",out var space)?space.GetInt32():0)!=0
                ||type.GetProperty("kind").GetString()!="resource"||type.GetProperty("baseShape").GetString()!="texture2D")
                throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_REFLECTION");
            var result=type.GetProperty("resultType");var sizes=type.GetProperty("sizes");
            if(result.GetProperty("kind").GetString()!="scalar"||result.GetProperty("scalarType").GetString()!="float32"
                ||sizes.GetArrayLength()!=1||sizes[0].GetProperty("kind").GetString()!="descriptorTableSlot"||sizes[0].GetProperty("value").GetInt32()!=1)
                throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_REFLECTION");
            using var filtered=new MemoryStream();using(var writer=new Utf8JsonWriter(filtered))
            {writer.WriteStartObject();writer.WriteStartArray("parameters");foreach(var p in parameters.EnumerateArray())if(p.GetProperty("name").GetString()!="_engineOpaqueDepth")p.WriteTo(writer);writer.WriteEndArray();writer.WriteEndObject();}
            return Encoding.UTF8.GetString(filtered.ToArray());
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {throw new RenderContractException("MATERIAL_OPAQUE_DEPTH_REFLECTION");}
    }
}
