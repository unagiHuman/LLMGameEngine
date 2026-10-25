using System.Numerics;
namespace Engine.Rendering;

/// <summary>RGBA32 hierarchy: device min/max, conservative View-depth min/max. Coverage is derived from device depth.
/// Empty cells are (1,1,0,0). A surface that cannot be reconstructed retains [0,float.MaxValue], never an empty cell.</summary>
public static class ScreenDepthViewHierarchy
{
    private static void F(ShaderGraphBuilder g,string n,ShaderValueType t,ShaderNativeParameter[] p,string e)
        =>g.EnsureNative(new(n,t,ShaderSemantic.None,p,e,[ShaderStage.Compute],["float32"]){Source=new("<ScreenDepthViewHierarchy>",Symbol:n)});
    private static ShaderNativeParameter V(string n)=>new(n,ShaderValueType.Float4);
    private static ShaderNativeParameter U(string n)=>new(n,ShaderValueType.Float2);
    private static ShaderExpr<ShaderFloat2> Extent(ShaderGraphBuilder g,int level)
    {
        if(level is <0 or >ScreenDepthHierarchy.MaximumRenderLevel)throw new RenderContractException("SCREEN_DEPTH_LEVEL");
        var full=g.Floor(g.Add(g.Divide(g.Constant(Vector2.One),RenderViewShader.TexelSize(g)),g.Constant(new Vector2(.5f))));
        return g.Max(g.Constant(Vector2.One),g.Floor(g.Scale(g.Add(full,g.Constant(new Vector2((1<<level)-1))),g.Constant(1f/(1<<level)))));
    }
    private static ShaderExpr<ShaderFloat4> Merge(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> a,ShaderExpr<ShaderFloat4> b,ShaderExpr<ShaderFloat4> c,ShaderExpr<ShaderFloat4> d)
    {
        F(g,"screenViewDepthMerge",ShaderValueType.Float4,[V("a"),V("b"),V("c"),V("d")],
            "float4(min(min(a.x,b.x),min(c.x,d.x)),max(max(a.y,b.y),max(c.y,d.y)),min(min(a.x<1?a.z:3.402823466e38,b.x<1?b.z:3.402823466e38),min(c.x<1?c.z:3.402823466e38,d.x<1?d.z:3.402823466e38)),max(max(a.w,b.w),max(c.w,d.w)))");
        var r=g.Call<ShaderFloat4>("screenViewDepthMerge",null,ShaderValue.From(a),ShaderValue.From(b),ShaderValue.From(c),ShaderValue.From(d));
        return g.Select(g.Less(g.Component(r,0),g.Constant(1f)),r,g.Constant(new Vector4(1,1,0,0)));
    }
    /// <summary>Fuse four full-resolution depth reconstructions and the first reduction; output is RenderLevel(1).</summary>
    public static ShaderExpr<ShaderFloat4> SeedReducedView(ShaderGraphBuilder g,ShaderSampled2D depth,ShaderExpr<ShaderFloat2> uv)
    {
        var extent=Extent(g,0);
        F(g,"screenViewDepthChildUv",ShaderValueType.Float2,[U("uv"),U("extent"),U("offset")],"(min(min(floor(saturate(uv)*ceil(extent*.5)),ceil(extent*.5)-1)*2+offset+.5,extent-.5)/extent)");
        ShaderExpr<ShaderFloat4> Child(float x,float y)
        {
            var at=g.Call<ShaderFloat2>("screenViewDepthChildUv",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(g.Constant(new Vector2(x,y))));
            var d=g.SampleDepth(depth,at);var surface=RenderViewShader.Reconstruct(g,at,d);
            var record=ScreenDepthHierarchy.DepthRecord(g,d); // Retain finite/range validation of actual device depth.
            return g.Vector4(g.Component(record,0),g.Component(record,1),g.Select(surface.Valid,surface.ViewDepth,g.Constant(0f)),g.Select(g.Less(d,g.Constant(1f)),g.Select(surface.Valid,surface.ViewDepth,g.Constant(float.MaxValue)),g.Constant(0f)));
        }
        return Merge(g,Child(0,0),Child(1,0),Child(0,1),Child(1,1));
    }
    private static ShaderExpr<ShaderFloat4> Validate(ShaderGraphBuilder g,ShaderExpr<ShaderFloat4> r)
    {
        F(g,"screenViewDepthValidate",ShaderValueType.Float4,[V("r")],"all((asuint(r)&2139095040)!=2139095040)&&r.x>=0&&r.x<=r.y&&r.y<=1&&r.z<=r.w&&(r.x<1||(r.z==0&&r.w==0))?r:float4(asfloat(2143289344))");
        return g.Call<ShaderFloat4>("screenViewDepthValidate",null,ShaderValue.From(r));
    }
    public static ShaderExpr<ShaderFloat4> ReduceView(ShaderGraphBuilder g,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int level)
    {
        Resource(source);if(level==ScreenDepthHierarchy.MaximumRenderLevel)throw new RenderContractException("SCREEN_DEPTH_LEVEL");var extent=Extent(g,level);
        F(g,"screenViewDepthChildUv",ShaderValueType.Float2,[U("uv"),U("extent"),U("offset")],"(min(min(floor(saturate(uv)*ceil(extent*.5)),ceil(extent*.5)-1)*2+offset+.5,extent-.5)/extent)");
        ShaderExpr<ShaderFloat4> Child(float x,float y)=>Validate(g,g.Sample(source,g.Call<ShaderFloat2>("screenViewDepthChildUv",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(g.Constant(new Vector2(x,y)))),g.Constant(0f)));
        return Merge(g,Child(0,0),Child(1,0),Child(0,1),Child(1,1));
    }
    /// <summary>Fetch the device/View record for the original full-resolution pixel's power-of-two cell, including NPOT edges.</summary>
    public static ShaderExpr<ShaderFloat4> SampleView(ShaderGraphBuilder g,ShaderSampled2D source,ShaderExpr<ShaderFloat2> uv,int level)
    {
        Resource(source);var extent=Extent(g,level);var full=Extent(g,0);
        F(g,"screenViewDepthLevelUv",ShaderValueType.Float2,[U("uv"),U("full"),U("extent"),new("scale",ShaderValueType.Float)],"((floor(min(floor(saturate(uv)*full),full-1)/scale)+.5)/extent)");
        var at=g.Call<ShaderFloat2>("screenViewDepthLevelUv",null,ShaderValue.From(uv),ShaderValue.From(full),ShaderValue.From(extent),ShaderValue.From(g.Constant((float)(1<<level))));
        return Validate(g,g.Sample(source,at,g.Constant(0f)));
    }
    private static void Resource(ShaderSampled2D source)
    {if(source is null||source.Kind!="storageBuffer"||source.Semantic!=ShaderSemantic.None)throw new RenderContractException("SCREEN_DEPTH_RESOURCE");}
}
