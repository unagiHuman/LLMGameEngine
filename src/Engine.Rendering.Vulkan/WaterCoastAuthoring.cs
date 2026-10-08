using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World-anchored foam advection plus fixed-ground wetting/drying in one History. No fifth History is required.</summary>
public sealed record WaterCoastOptions
{
    public WaterFoamOptions Foam {get;init;}=new();
    public float WettingRate {get;init;}=5;
    public float DryingRate {get;init;}=.04f;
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
    public RenderShaderDefinition WithTime(float seconds)=>Foam.WithTime(seconds);
    internal WaterCoastComposition(WaterFoamComposition foam,WaterCoastOptions options){Foam=foam;Options=options;}
    /// <summary>Sample wetness from the current same-owner field in Material Fragment or numerical Compute.</summary>
    public ShaderExpr<ShaderFloat> SampleWetness(RenderShaderBuilder shader,ShaderExpr<ShaderFloat3> world,string bindingName="coastWetness")
        =>WaterFoamAuthoring.SampleCoastWetness(shader,this,world,bindingName);
}

public static partial class WaterFoamAuthoring
{
    private static string CoastRecordValid(string v)=>Finite(v)+"&&"+v+".x>=0.0&&"+v+".x<=1.0&&abs("+v+".y)<=86400.0&&"+v+".z>=0.0&&"+v+".z<=1.0&&("+v+".w==0.0||"+v+".w==1.0)";
    /// <summary>Explicit foam production and independent ground contact, both bounded [0,1]. Repeated clocks hold; rewind/long gaps restart empty.</summary>
    public static WaterCoastComposition BuildCoast(RenderAuthoringComposer composer,string id,WaterFoamSource foamSource,WaterFoamSource groundContact,WaterCoastOptions? options=null,float initialTime=0)
    {
        ArgumentNullException.ThrowIfNull(groundContact);options??=new();options.Validate();
        return new(BuildCore(composer,id,foamSource,options.Foam,initialTime,groundContact,options.WettingRate,options.DryingRate),options);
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
