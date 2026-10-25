using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit fixed dimensions for a public depth hierarchy. Each reduction uses ceil(size/2).</summary>
public readonly record struct ScreenDepthExtent(int Width,int Height)
{
    public const int MaximumDimension=512;
    public ScreenDepthExtent Downsampled
    {
        get { Validate();return new((Width+1)/2,(Height+1)/2); }
    }
    public ScreenDepthExtent AtLevel(int level)
    {
        Validate();if(level is <0 or >9)throw new RenderContractException("SCREEN_DEPTH_LEVEL");
        var result=this;
        for(int i=0;i<level;i++)
        {
            if(result.Width==1&&result.Height==1)throw new RenderContractException("SCREEN_DEPTH_LEVEL");
            result=result.Downsampled;
        }
        return result;
    }
    internal void Validate()
    {if(Width is <1 or >MaximumDimension||Height is <1 or >MaximumDimension)throw new RenderContractException("SCREEN_DEPTH_EXTENT");}
    internal Vector2 Vector=>new(Width,Height);
}

/// <summary>Conservative device-depth range and explicit surface coverage for one hierarchy cell.</summary>
public sealed record ShaderDepthRange(ShaderExpr<ShaderFloat4> Record,ShaderExpr<ShaderFloat> Minimum,
    ShaderExpr<ShaderFloat> Maximum,ShaderExpr<ShaderBool> AnySurface,ShaderExpr<ShaderBool> AllSurface);

/// <summary>Typed min/max reduction expressions. Authors declare every numerical buffer and Compute pass.</summary>
public static class ScreenDepthHierarchy
{
    public const int MaximumRenderLevel=11;
    private const string Invalid="asfloat(2143289344)";
    private static string Finite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
    private static ShaderNativeParameter V(string name)=>new(name,ShaderValueType.Float4);
    private static ShaderNativeParameter U(string name)=>new(name,ShaderValueType.Float2);
    private static void Function(ShaderGraphBuilder graph,string name,ShaderValueType type,
        ShaderNativeParameter[] parameters,string expression)
        =>graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"])
        {Source=new("<ScreenDepthHierarchy>",Symbol:name)});

    /// <summary>Float4/None(min device depth,max device depth,any surface,all surface). Background is (1,1,0,0).</summary>
    public static ShaderExpr<ShaderFloat4> DepthRecord(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> deviceDepth)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph,"screenDepthLeaf",ShaderValueType.Float4,[new("d",ShaderValueType.Float)],
            "("+Finite("d")+"&&d>=0.0&&d<=1.0?float4(d,d,d<1.0?1.0:0.0,d<1.0?1.0:0.0):float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("screenDepthLeaf",null,ShaderValue.From(deviceDepth));
    }

    /// <summary>Seed one record per current Depth texel; the declaration must match the actual current View extent.</summary>
    public static ShaderExpr<ShaderFloat4> Seed(ShaderGraphBuilder graph,ShaderSampled2D depth,
        ShaderExpr<ShaderFloat2> uv,ScreenDepthExtent baseExtent)
    {
        ArgumentNullException.ThrowIfNull(graph);baseExtent.Validate();
        var record=DepthRecord(graph,graph.SampleDepth(depth,RenderViewShader.TexelUv(graph,uv)));
        Function(graph,"screenDepthSeedExtent",ShaderValueType.Float4,[V("record"),U("texel"),U("extent")],
            "(all(abs(texel-1.0/extent)<=0.00000001)?record:float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("screenDepthSeedExtent",null,ShaderValue.From(record),
            ShaderValue.From(RenderViewShader.TexelSize(graph)),ShaderValue.From(graph.Constant(baseExtent.Vector)));
    }

    /// <summary>Seed one record per actual current View texel. Declare the output at Render extent.</summary>
    public static ShaderExpr<ShaderFloat4> SeedView(ShaderGraphBuilder graph,ShaderSampled2D depth,ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return DepthRecord(graph,graph.SampleDepth(depth,RenderViewShader.TexelUv(graph,uv)));
    }

    /// <summary>Fuse full-resolution seed and first reduction. Declare the output at RenderLevel(1).
    /// Exactly the same four records and clamped NPOT edge children as SeedView followed by ReduceView(0).</summary>
    public static ShaderExpr<ShaderFloat4> SeedReducedView(ShaderGraphBuilder graph,ShaderSampled2D depth,ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(graph);var extent=ViewExtent(graph,0);
        Function(graph,"screenDepthChildUv",ShaderValueType.Float2,[U("uv"),U("extent"),U("offset")],
            "(min(min(floor(saturate(uv)*ceil(extent*0.5)),ceil(extent*0.5)-1.0)*2.0+offset+0.5,extent-0.5)/extent)");
        ShaderExpr<ShaderFloat4> Child(float x,float y)
        {
            var at=graph.Call<ShaderFloat2>("screenDepthChildUv",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(graph.Constant(new Vector2(x,y))));
            return DepthRecord(graph,graph.SampleDepth(depth,at));
        }
        var a=Child(0,0);var b=Child(1,0);var c=Child(0,1);var d=Child(1,1);
        Function(graph,"screenDepthMerge",ShaderValueType.Float4,[V("a"),V("b"),V("c"),V("d")],
            "float4(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)),max(max(a.z,b.z),max(c.z,d.z)),min(min(a.w,b.w),min(c.w,d.w)))");
        return graph.Call<ShaderFloat4>("screenDepthMerge",null,ShaderValue.From(a),ShaderValue.From(b),ShaderValue.From(c),ShaderValue.From(d));
    }

    private static void RenderLevel(int level)
    {if(level is <0 or >MaximumRenderLevel)throw new RenderContractException("SCREEN_DEPTH_LEVEL");}
    private static ShaderExpr<ShaderFloat2> ViewExtent(ShaderGraphBuilder graph,int level)
    {
        RenderLevel(level);
        Function(graph,"screenDepthViewExtent",ShaderValueType.Float2,[U("texel"),new("scale",ShaderValueType.Float)],
            "("+Finite("texel")+"&&all(texel>0.0)&&all(texel<=1.0)?max(float2(1),ceil(round(1.0/texel)/scale)):float2("+Invalid+"))");
        return graph.Call<ShaderFloat2>("screenDepthViewExtent",null,ShaderValue.From(RenderViewShader.TexelSize(graph)),ShaderValue.From(graph.Constant((float)(1<<level))));
    }

    /// <summary>Reduce Render-level source into the next ceil-divided Render level. Bind with Nearest/Clamp.</summary>
    public static ShaderExpr<ShaderFloat4> ReduceView(ShaderGraphBuilder graph,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int sourceLevel)
    {
        ArgumentNullException.ThrowIfNull(graph);Resource(source);RenderLevel(sourceLevel);
        if(sourceLevel==MaximumRenderLevel)throw new RenderContractException("SCREEN_DEPTH_LEVEL");
        var extent=ViewExtent(graph,sourceLevel);
        Function(graph,"screenDepthChildUv",ShaderValueType.Float2,[U("uv"),U("extent"),U("offset")],
            "(min(min(floor(saturate(uv)*ceil(extent*0.5)),ceil(extent*0.5)-1.0)*2.0+offset+0.5,extent-0.5)/extent)");
        ShaderExpr<ShaderFloat4> Child(float x,float y)
        {
            var childUv=graph.Call<ShaderFloat2>("screenDepthChildUv",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(graph.Constant(new Vector2(x,y))));
            return ValidateRecord(graph,graph.Sample(source,childUv,graph.Constant(0f)));
        }
        var a=Child(0,0);var b=Child(1,0);var c=Child(0,1);var d=Child(1,1);
        Function(graph,"screenDepthMerge",ShaderValueType.Float4,[V("a"),V("b"),V("c"),V("d")],
            "float4(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)),max(max(a.z,b.z),max(c.z,d.z)),min(min(a.w,b.w),min(c.w,d.w)))");
        return graph.Call<ShaderFloat4>("screenDepthMerge",null,ShaderValue.From(a),ShaderValue.From(b),ShaderValue.From(c),ShaderValue.From(d));
    }

    /// <summary>Sample the Render-level cell containing the actual View texel, preserving NPOT grouping.</summary>
    public static ShaderDepthRange SampleView(ShaderGraphBuilder graph,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int level)
        =>SampleViewCore(graph,source,uv,level,null);

    /// <summary>Conditional cell fetch with an explicit background record. Coordinates and mapping are still evaluated when disabled.</summary>
    public static ShaderDepthRange SampleViewWhen(ShaderGraphBuilder graph,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int level,
        ShaderExpr<ShaderBool> enabled)
        =>SampleViewCore(graph,source,uv,level,enabled);

    private static ShaderDepthRange SampleViewCore(ShaderGraphBuilder graph,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int level,
        ShaderExpr<ShaderBool>? enabled)
    {
        ArgumentNullException.ThrowIfNull(graph);Resource(source);RenderLevel(level);
        var baseExtent=ViewExtent(graph,0);var extent=ViewExtent(graph,level);
        Function(graph,"screenDepthLevelUv",ShaderValueType.Float2,[U("uv"),U("baseExtent"),U("levelExtent"),new("scale",ShaderValueType.Float)],
            "((floor(min(floor(saturate(uv)*baseExtent),baseExtent-1.0)/scale)+0.5)/levelExtent)");
        var cell=graph.Call<ShaderFloat2>("screenDepthLevelUv",null,ShaderValue.From(uv),ShaderValue.From(baseExtent),ShaderValue.From(extent),ShaderValue.From(graph.Constant((float)(1<<level))));
        var sampled=ValidateRecord(graph,enabled is {} condition
            ?graph.SampleWhen(source,cell,graph.Constant(0f),condition,graph.Constant(new Vector4(1,1,0,0)))
            :graph.Sample(source,cell,graph.Constant(0f)));
        Function(graph,"screenDepthScreenRecord",ShaderValueType.Float4,[V("record"),U("uv")],
            "("+Finite("uv")+"?(all(uv>=0.0)&&all(uv<=1.0)?record:float4(1,1,0,0)):float4("+Invalid+"))");
        var record=graph.Call<ShaderFloat4>("screenDepthScreenRecord",null,ShaderValue.From(sampled),ShaderValue.From(uv));
        Function(graph,"screenDepthMinimum",ShaderValueType.Float,[V("record")],"record.x");
        Function(graph,"screenDepthMaximum",ShaderValueType.Float,[V("record")],"record.y");
        Function(graph,"screenDepthAny",ShaderValueType.Bool,[V("record")],"record.z==1.0");
        Function(graph,"screenDepthAll",ShaderValueType.Bool,[V("record")],"record.w==1.0");
        return new(record,graph.Call<ShaderFloat>("screenDepthMinimum",null,ShaderValue.From(record)),
            graph.Call<ShaderFloat>("screenDepthMaximum",null,ShaderValue.From(record)),
            graph.Call<ShaderBool>("screenDepthAny",null,ShaderValue.From(record)),graph.Call<ShaderBool>("screenDepthAll",null,ShaderValue.From(record)));
    }

    /// <summary>Reduce a declared level into a buffer of sourceExtent.Downsampled. Bind the source with Nearest/Clamp.</summary>
    public static ShaderExpr<ShaderFloat4> Reduce(ShaderGraphBuilder graph,ShaderSampled2D source,
        ShaderExpr<ShaderFloat2> uv,ScreenDepthExtent sourceExtent)
    {
        ArgumentNullException.ThrowIfNull(graph);sourceExtent.Validate();Resource(source);
        var extent=graph.Constant(sourceExtent.Vector);
        Function(graph,"screenDepthChildUv",ShaderValueType.Float2,[U("uv"),U("extent"),U("offset")],
            "(min(min(floor(saturate(uv)*ceil(extent*0.5)),ceil(extent*0.5)-1.0)*2.0+offset+0.5,extent-0.5)/extent)");
        ShaderExpr<ShaderFloat4> Child(float x,float y)
        {
            var childUv=graph.Call<ShaderFloat2>("screenDepthChildUv",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(graph.Constant(new Vector2(x,y))));
            return ValidateRecord(graph,graph.Sample(source,childUv,graph.Constant(0f)));
        }
        var a=Child(0,0);var b=Child(1,0);var c=Child(0,1);var d=Child(1,1);
        Function(graph,"screenDepthMerge",ShaderValueType.Float4,[V("a"),V("b"),V("c"),V("d")],
            "float4(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)),max(max(a.z,b.z),max(c.z,d.z)),min(min(a.w,b.w),min(c.w,d.w)))");
        // Clamping missing NPOT children duplicates the edge cell. Min/max and Boolean union/intersection are idempotent.
        return graph.Call<ShaderFloat4>("screenDepthMerge",null,ShaderValue.From(a),ShaderValue.From(b),ShaderValue.From(c),ShaderValue.From(d));
    }

    /// <summary>Sample the hierarchy cell containing the selected base texel. NPOT levels retain exact power-of-two grouping.</summary>
    public static ShaderDepthRange Sample(ShaderGraphBuilder graph,ShaderSampled2D source,
        ShaderExpr<ShaderFloat2> uv,ScreenDepthExtent baseExtent,int level)
        =>SampleCore(graph,source,uv,baseExtent,level,null);

    /// <summary>Conditional fixed-extent cell fetch; disabled reads return background and retain UV/LOD/fallback guards.</summary>
    public static ShaderDepthRange SampleWhen(ShaderGraphBuilder graph,ShaderSampled2D source,
        ShaderExpr<ShaderFloat2> uv,ScreenDepthExtent baseExtent,int level,ShaderExpr<ShaderBool> enabled)
        =>SampleCore(graph,source,uv,baseExtent,level,enabled);

    private static ShaderDepthRange SampleCore(ShaderGraphBuilder graph,ShaderSampled2D source,
        ShaderExpr<ShaderFloat2> uv,ScreenDepthExtent baseExtent,int level,ShaderExpr<ShaderBool>? enabled)
    {
        ArgumentNullException.ThrowIfNull(graph);Resource(source);var extent=baseExtent.AtLevel(level);
        Function(graph,"screenDepthLevelUv",ShaderValueType.Float2,[U("uv"),U("baseExtent"),U("levelExtent"),new("scale",ShaderValueType.Float)],
            "((floor(min(floor(saturate(uv)*baseExtent),baseExtent-1.0)/scale)+0.5)/levelExtent)");
        var cell=graph.Call<ShaderFloat2>("screenDepthLevelUv",null,ShaderValue.From(uv),ShaderValue.From(graph.Constant(baseExtent.Vector)),
            ShaderValue.From(graph.Constant(extent.Vector)),ShaderValue.From(graph.Constant((float)(1<<level))));
        var sampled=ValidateRecord(graph,enabled is {} condition
            ?graph.SampleWhen(source,cell,graph.Constant(0f),condition,graph.Constant(new Vector4(1,1,0,0)))
            :graph.Sample(source,cell,graph.Constant(0f)));
        Function(graph,"screenDepthScreenRecord",ShaderValueType.Float4,[V("record"),U("uv")],
            "("+Finite("uv")+"?(all(uv>=0.0)&&all(uv<=1.0)?record:float4(1,1,0,0)):float4("+Invalid+"))");
        var record=graph.Call<ShaderFloat4>("screenDepthScreenRecord",null,ShaderValue.From(sampled),ShaderValue.From(uv));
        Function(graph,"screenDepthMinimum",ShaderValueType.Float,[V("record")],"record.x");
        Function(graph,"screenDepthMaximum",ShaderValueType.Float,[V("record")],"record.y");
        Function(graph,"screenDepthAny",ShaderValueType.Bool,[V("record")],"record.z==1.0");
        Function(graph,"screenDepthAll",ShaderValueType.Bool,[V("record")],"record.w==1.0");
        return new(record,graph.Call<ShaderFloat>("screenDepthMinimum",null,ShaderValue.From(record)),
            graph.Call<ShaderFloat>("screenDepthMaximum",null,ShaderValue.From(record)),
            graph.Call<ShaderBool>("screenDepthAny",null,ShaderValue.From(record)),graph.Call<ShaderBool>("screenDepthAll",null,ShaderValue.From(record)));
    }

    private static ShaderExpr<ShaderFloat4> ValidateRecord(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> record)
    {
        string valid=Finite("r")+"&&r.x>=0.0&&r.x<=r.y&&r.y<=1.0&&(r.z==0.0||r.z==1.0)&&(r.w==0.0||r.w==1.0)&&r.w<=r.z"
            +"&&(r.z==0.0?(r.x==1.0&&r.y==1.0):(r.x<1.0&&(r.w==1.0?r.y<1.0:r.y==1.0)))";
        Function(graph,"screenDepthValidate",ShaderValueType.Float4,[V("r")],"("+valid+"?r:float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("screenDepthValidate",null,ShaderValue.From(record));
    }
    private static void Resource(ShaderSampled2D source)
    {if(source is null||source.Kind!="storageBuffer"||source.Semantic!=ShaderSemantic.None)throw new RenderContractException("SCREEN_DEPTH_RESOURCE");}
}
