using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World-anchored foam advection plus fixed-ground wetting/drying in one History. No fifth History is required.</summary>
public sealed record WaterCoastOptions
{
    public WaterFoamOptions Foam {get;init;}=new();
    public float WettingRate {get;init;}=5;
    public float DryingRate {get;init;}=.04f;
    /// <summary>Publish current per-texel flow from the same Compute pass into one retained RGBA32F field.
    /// Requires the explicit flowSource overload. Default false preserves the original single-output graph and History.</summary>
    public bool ExportFlowField {get;init;}
    /// <summary>Numerical buffers only, excluding source resources. The optional current flow adds one field, no History.</summary>
    public long LogicalBufferBytes=>Foam.LogicalBufferBytes+(ExportFlowField?1L*Foam.Resolution*Foam.Resolution*16:0);
    public void Validate()
    {
        if(Foam is null)throw new RenderContractException("WATER_COAST_OPTIONS");Foam.Validate();
        if(!float.IsFinite(WettingRate)||WettingRate is <0 or >100||!float.IsFinite(DryingRate)||DryingRate is <0 or >100)
            throw new RenderContractException("WATER_COAST_OPTIONS");
    }
}

/// <summary>RGBA=(foam coverage, completed absolute clock, wetness, valid). Wetness stays at the ground texel while foam advects.</summary>
public sealed class WaterCoastComposition
{
    public WaterFoamComposition Foam {get;}
    public WaterCoastOptions Options {get;}
    public RenderStorageBuffer Field=>Foam.Field;
    public RenderStorageBuffer? FlowField=>Foam.FlowField;
    public RenderShaderDefinition WithTime(float seconds)=>Foam.WithTime(seconds);
    internal WaterCoastComposition(WaterFoamComposition foam,WaterCoastOptions options){Foam=foam;Options=options;}
    /// <summary>Sample wetness from the current same-owner field in Material Fragment or numerical Compute.</summary>
    public ShaderExpr<ShaderFloat> SampleWetness(RenderShaderBuilder shader,ShaderExpr<ShaderFloat3> world,string bindingName="coastWetness")
        =>WaterFoamAuthoring.SampleCoastWetness(shader,this,world,bindingName);
    /// <summary>Current instantaneous (AxisU,AxisV) metres/second from the same completed pass; this is not the stored clock's flow.
    /// Clear domains return zero outside and repeated domains wrap. World XZ use requires an explicit basis conversion when needed.</summary>
    public ShaderExpr<ShaderFloat2> SampleFlow(RenderShaderBuilder shader,ShaderExpr<ShaderFloat3> world,string bindingName="coastFlow")
        =>Foam.SampleFlow(shader,world,bindingName);
}

public static partial class WaterFoamAuthoring
{
    private static string CoastRecordValid(string v)=>Finite(v)+"&&"+v+".x>=0.0&&"+v+".x<=1.0&&abs("+v+".y)<=86400.0&&"+v+".z>=0.0&&"+v+".z<=1.0&&("+v+".w==0.0||"+v+".w==1.0)";
    /// <summary>Explicit foam production and independent ground contact, both bounded [0,1]. Repeated clocks hold; rewind/long gaps restart empty.</summary>
    public static WaterCoastComposition BuildCoast(RenderAuthoringComposer composer,string id,WaterFoamSource foamSource,WaterFoamSource groundContact,WaterCoastOptions? options=null,float initialTime=0)
    {
        ArgumentNullException.ThrowIfNull(groundContact);options??=new();options.Validate();
        if(options.ExportFlowField)throw new RenderContractException("WATER_COAST_FLOW_SOURCE_REQUIRED");
        return new(BuildCore(composer,id,foamSource,options.Foam,initialTime,groundContact,options.WettingRate,options.DryingRate),options);
    }
    /// <summary>Opt-in same-frame flow in the explicitly authored Foam plane; only foam advects. Wetness stays at its ground texel.</summary>
    public static WaterCoastComposition BuildCoast(RenderAuthoringComposer composer,string id,WaterFoamSource foamSource,WaterFoamSource groundContact,WaterCoastOptions? options,float initialTime,WaterFoamFlowSource flowSource)
    {
        ArgumentNullException.ThrowIfNull(groundContact);ArgumentNullException.ThrowIfNull(flowSource);options??=new();options.Validate();
        return new(BuildCore(composer,id,foamSource,options.Foam,initialTime,groundContact,options.WettingRate,options.DryingRate,flowSource,options.ExportFlowField),options);
    }
    internal static ShaderExpr<ShaderFloat2> SampleFlow(RenderShaderBuilder shader,WaterFoamComposition foam,ShaderExpr<ShaderFloat3> world,string bindingName)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(foam);
        var field=foam.FlowField??throw new RenderContractException("WATER_COAST_FLOW_NOT_EXPORTED");
        if(!ReferenceEquals(field.Owner,foam.Field.Owner)||field.Extent!=foam.Field.Extent||field.Format!=RenderBufferFormat.Rgba32Float
            ||field.Lifetime!=RenderResourceLifetime.Retained)throw new RenderContractException("WATER_COAST_FLOW_FIELD_CONTRACT");
        var g=shader.Graph;var options=foam.Options;
        g.EnsureNative(new("waterCoastWorldUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("world",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("origin",ShaderValueType.Float3),new("u",ShaderValueType.Float3),new("v",ShaderValueType.Float3),new("size",ShaderValueType.Float2)],
            "float2(dot(world-origin,u),dot(world-origin,v))/size",[ShaderStage.Compute,ShaderStage.Fragment],["float32"]){Source=Source with{Symbol="waterCoastWorldUv"}});
        var uv=g.Call<ShaderFloat2>("waterCoastWorldUv",Source,ShaderValue.From(world),ShaderValue.From(g.Constant(options.Origin)),
            ShaderValue.From(g.Constant(options.AxisU)),ShaderValue.From(g.Constant(options.AxisV)),ShaderValue.From(g.Constant(options.Size)));
        var sample=g.Sample(shader.Buffer(bindingName,field,TextureFilter.Linear,
            options.Boundary==WaterFoamBoundary.Repeat?TextureAddress.Repeat:TextureAddress.Clamp),uv,g.Constant(0f));
        g.EnsureNative(new("waterCoastFlowRead",ShaderValueType.Float2,ShaderSemantic.None,
            [V("v"),new("uv",ShaderValueType.Float2),F("maximumFlow"),F("repeat")],
            "("+Finite("v")+"&&all(abs(v.xy)<=maximumFlow)&&v.z==0.0&&v.w==1.0&&"+Finite("uv")
            +"?(repeat==1.0||all(uv>=0.0)&&all(uv<1.0)?v.xy:float2(0.0)):float2("+Invalid+"))",
            [ShaderStage.Compute,ShaderStage.Fragment],["float32"]){Source=Source with{Symbol="waterCoastFlowRead"}});
        return g.Call<ShaderFloat2>("waterCoastFlowRead",Source,ShaderValue.From(sample),ShaderValue.From(uv),
            ShaderValue.From(g.Constant(options.MaximumFlowSpeed)),ShaderValue.From(g.Constant(options.Boundary==WaterFoamBoundary.Repeat?1f:0f)));
    }
    internal static ShaderExpr<ShaderFloat> SampleCoastWetness(RenderShaderBuilder shader,WaterCoastComposition coast,ShaderExpr<ShaderFloat3> world,string bindingName)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(coast);
        var g=shader.Graph;var options=coast.Options.Foam;
        g.EnsureNative(new("waterCoastWorldUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("world",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("origin",ShaderValueType.Float3),new("u",ShaderValueType.Float3),new("v",ShaderValueType.Float3),new("size",ShaderValueType.Float2)],
            "float2(dot(world-origin,u),dot(world-origin,v))/size",[ShaderStage.Compute,ShaderStage.Fragment],["float32"]){Source=Source with{Symbol="waterCoastWorldUv"}});
        var uv=g.Call<ShaderFloat2>("waterCoastWorldUv",Source,ShaderValue.From(world),ShaderValue.From(g.Constant(options.Origin)),
            ShaderValue.From(g.Constant(options.AxisU)),ShaderValue.From(g.Constant(options.AxisV)),ShaderValue.From(g.Constant(options.Size)));
        var sample=g.Sample(shader.Buffer(bindingName,coast.Field),uv,g.Constant(0f));
        g.EnsureNative(new("waterCoastWetnessRead",ShaderValueType.Float,ShaderSemantic.None,[V("v"),new("uv",ShaderValueType.Float2)],
            "("+CoastRecordValid("v")+"&&"+Finite("uv")+"?(all(uv>=0.0)&&all(uv<1.0)&&v.w==1.0?v.z:0.0):"+Invalid+")",
            [ShaderStage.Compute,ShaderStage.Fragment],["float32"]){Source=Source with{Symbol="waterCoastWetnessRead"}});
        return g.Call<ShaderFloat>("waterCoastWetnessRead",Source,ShaderValue.From(sample),ShaderValue.From(uv));
    }
}
