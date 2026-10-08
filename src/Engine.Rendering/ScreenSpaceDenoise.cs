using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit same-surface 3x3 signal filtering; authors choose its position relative to temporal resolve.</summary>
public static class ScreenSpaceDenoise
{
    private const string Invalid="asfloat(2143289344)";
    private static string Finite(string v)=>"all((asuint("+v+")&2139095040)!=2139095040)";
    private static string Guide(string v)=>"("+v+".x>=0&&"+v+".x<1&&dot("+v+".yzw,"+v+".yzw)>=0.99&&dot("+v+".yzw,"+v+".yzw)<=1.01)";
    private static string Id(string v)=>"("+v+".w==1&&all("+v+".xy>=0)&&all("+v+".xy<=65535)&&all(floor("+v+".xy)=="+v+".xy)&&("+v+".x!=0||"+v+".y!=0))";
    private static ShaderNativeParameter V(string n,ShaderSemantic s=ShaderSemantic.None)=>new(n,ShaderValueType.Float4,s);
    private static ShaderNativeParameter F(string n)=>new(n,ShaderValueType.Float);
    private static void Function(ShaderGraphBuilder g,string n,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] args,string expression)
        =>g.EnsureNative(new(n,type,semantic,args,expression,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceDenoise>",Symbol:n)});
    private static void Resource(ShaderSampled2D r,string kind,ShaderSemantic semantic)
    {if(r is null||r.Kind!=kind||r.Semantic!=semantic)throw new RenderContractException("SCREEN_DENOISE_RESOURCE");}
    public static ShaderExpr<ShaderFloat4> AmbientOcclusion(ShaderGraphBuilder graph,ShaderSampled2D signal,
        ShaderSampled2D guide,ShaderSampled2D identity,ShaderExpr<ShaderFloat> viewDepthTolerance,ShaderExpr<ShaderFloat> normalCos)
        =>Filter(graph,signal,guide,identity,viewDepthTolerance,normalCos,false,false);
    /// <summary>Optionally reuse the already sampled center signal, guide, identity and reconstructed View depth for the center tap; the 3x3 kernel and addition order are unchanged.</summary>
    public static ShaderExpr<ShaderFloat4> AmbientOcclusion(ShaderGraphBuilder graph,ShaderSampled2D signal,
        ShaderSampled2D guide,ShaderSampled2D identity,ShaderExpr<ShaderFloat> viewDepthTolerance,ShaderExpr<ShaderFloat> normalCos,
        bool reuseCenterFetches)
        =>Filter(graph,signal,guide,identity,viewDepthTolerance,normalCos,false,reuseCenterFetches);
    public static ShaderExpr<ShaderFloat4> Reflection(ShaderGraphBuilder graph,ShaderSampled2D signal,
        ShaderSampled2D guide,ShaderSampled2D identity,ShaderExpr<ShaderFloat> viewDepthTolerance,ShaderExpr<ShaderFloat> normalCos)
        =>Filter(graph,signal,guide,identity,viewDepthTolerance,normalCos,true,false);
    /// <summary>Optionally reuse the already sampled center signal, guide, identity and reconstructed View depth for the center tap; confidence, finite checks and the 3x3 kernel are unchanged.</summary>
    public static ShaderExpr<ShaderFloat4> Reflection(ShaderGraphBuilder graph,ShaderSampled2D signal,
        ShaderSampled2D guide,ShaderSampled2D identity,ShaderExpr<ShaderFloat> viewDepthTolerance,ShaderExpr<ShaderFloat> normalCos,
        bool reuseCenterFetches)
        =>Filter(graph,signal,guide,identity,viewDepthTolerance,normalCos,true,reuseCenterFetches);
    private static ShaderExpr<ShaderFloat4> Filter(ShaderGraphBuilder g,ShaderSampled2D source,ShaderSampled2D guide,ShaderSampled2D identity,
        ShaderExpr<ShaderFloat> depthTolerance,ShaderExpr<ShaderFloat> normalCos,bool reflection,bool reuseCenterFetches)
    {
        ArgumentNullException.ThrowIfNull(g);Resource(source,reflection?"colorBuffer":"storageBuffer",reflection?ShaderSemantic.LinearColor:ShaderSemantic.None);
        Resource(guide,"storageBuffer",ShaderSemantic.None);Resource(identity,"storageBuffer",ShaderSemantic.None);
        Function(g,"spatialDepth",ShaderValueType.Float,ShaderSemantic.None,[V("v")],"v.x");
        Function(g,"spatialInBounds",ShaderValueType.Bool,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"all(uv>=0)&&all(uv<=1)");
        string valid=Guide("a")+"&&"+Guide("b")+"&&"+Id("ai")+"&&"+Id("bi")+"&&all(ai.xy==bi.xy)&&abs(ad-bd)<=tolerance&&dot(a.yzw,b.yzw)/max(sqrt(dot(a.yzw,a.yzw)*dot(b.yzw,b.yzw)),0.00000001)>=normalCos";
        Function(g,"spatialWeight",ShaderValueType.Float,ShaderSemantic.None,[V("a"),V("b"),V("ai"),V("bi"),F("ad"),F("bd"),new("inBounds",ShaderValueType.Bool),F("tolerance"),F("normalCos"),F("weight")],
            "("+Finite("a")+"&&"+Finite("b")+"&&"+Finite("ai")+"&&"+Finite("bi")+"&&"+Finite("tolerance")+"&&"+Finite("normalCos")+"&&tolerance>0&&normalCos>=0&&normalCos<=1?(inBounds&&"+valid+"?weight:0):"+Invalid+")");
        var semantic=reflection?ShaderSemantic.LinearColor:ShaderSemantic.None;
        Function(g,reflection?"spatialReflectionTap":"spatialAoTap",ShaderValueType.Float4,semantic,[V("v",semantic),F("w")],
            "("+Finite("v")+"&&"+Finite("w")+"&&v.w>=0&&v.w<=1"+(reflection?"":"&&v.x>=0&&v.x<=1&&(v.w==0||v.w==1)")+"?"+(reflection?"float4(v.rgb*v.w*w,v.w*w)":"float4(v.x*v.w*w,v.w*w,0,0)")+":float4("+Invalid+"))");
        var uv=RenderViewShader.TexelUv(g,g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None));var size=RenderViewShader.TexelSize(g);var zero=g.Constant(0f);
        var center=g.Sample(source,uv,zero);var cg=g.Sample(guide,uv,zero);var ci=g.Sample(identity,uv,zero);
        var cd=RenderViewShader.Reconstruct(g,uv,g.Call<ShaderFloat>("spatialDepth",null,ShaderValue.From(cg))).ViewDepth;
        var sum=g.Constant(Vector4.Zero,semantic);var weights=g.Constant(0f);
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
        {
            var at=g.Add(uv,g.Multiply(size,g.Constant(new Vector2(x,y))));
            bool reuseCenter=reuseCenterFetches&&x==0&&y==0;
            var ng=reuseCenter?cg:g.Sample(guide,at,zero);var ni=reuseCenter?ci:g.Sample(identity,at,zero);var signal=reuseCenter?center:g.Sample(source,at,zero);
            var nd=reuseCenter?cd:RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,at),g.Call<ShaderFloat>("spatialDepth",null,ShaderValue.From(ng))).ViewDepth;
            float kernel=(x==0?2:1)*(y==0?2:1);
            var w=g.Call<ShaderFloat>("spatialWeight",null,ShaderValue.From(cg),ShaderValue.From(ng),ShaderValue.From(ci),ShaderValue.From(ni),ShaderValue.From(cd),ShaderValue.From(nd),
                ShaderValue.From(g.Call<ShaderBool>("spatialInBounds",null,ShaderValue.From(at))),ShaderValue.From(depthTolerance),ShaderValue.From(normalCos),ShaderValue.From(g.Constant(kernel)));
            weights=g.Add(weights,w);sum=g.Add(sum,g.Call<ShaderFloat4>(reflection?"spatialReflectionTap":"spatialAoTap",null,ShaderValue.From(signal),ShaderValue.From(w)));
        }
        Function(g,reflection?"spatialReflectionResult":"spatialAoResult",ShaderValueType.Float4,semantic,[V("center",semantic),V("guide"),V("id"),V("sum",semantic),F("weights")],
            "("+Finite("center")+"&&"+Finite("sum")+"&&"+Finite("weights")+"?"+
            "("+Guide("guide")+"&&"+Id("id")+"&&center.w>0&&weights>0&&"+(reflection?"sum.w>0":"sum.y>0")+"?"+
            (reflection?"float4(sum.rgb/max(sum.w,0.00000001),sum.w/max(weights,0.00000001))":"float4(sum.x/max(sum.y,0.00000001),0,0,1)")+
            ":"+(reflection?"float4(0)":"float4(1,0,0,0)")+"):float4("+Invalid+"))");
        return g.Call<ShaderFloat4>(reflection?"spatialReflectionResult":"spatialAoResult",null,ShaderValue.From(center),ShaderValue.From(cg),ShaderValue.From(ci),ShaderValue.From(sum),ShaderValue.From(weights));
    }
}
