using System.Numerics;

namespace Engine.Rendering;

/// <summary>Opt-in receiver and reflected-source aware filtering of an incident-HDR reflection signal.</summary>
public static partial class ReflectionSignalFilter
{
    private const string Invalid="asfloat(2143289344)";
    private static string Finite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
    private static string Guide(string value)=>"("+value+".x>=0&&"+value+".x<1&&dot("+value+".yzw,"+value+".yzw)>=0.99&&dot("+value+".yzw,"+value+".yzw)<=1.01)";
    private static string Identity(string value)=>"("+value+".w==1&&all("+value+".xy>=0)&&all("+value+".xy<=65535)&&all(floor("+value+".xy)=="+value+".xy)&&("+value+".x!=0||"+value+".y!=0))";
    private static ShaderNativeParameter Record(string name,ShaderSemantic semantic=ShaderSemantic.None)=>new(name,ShaderValueType.Float4,semantic);
    private static ShaderNativeParameter Scalar(string name)=>new(name,ShaderValueType.Float);

    /// <summary>
    /// Preserve the existing 3x3 receiver gate and confidence-weighted average, accepting only taps with the same
    /// exact reflected visible ObjectId. Reflected-source records are (low16,high16,motionValid,hitValid), or zero
    /// for a miss. Motion validity does not reject spatial taps. Current misses stay zero; this does not filter GGX
    /// roughness or prove that two rays reach the same point within an object.
    /// </summary>
    public static ShaderExpr<ShaderFloat4> Reflection(ShaderGraphBuilder graph,ShaderSampled2D signal,
        ShaderSampled2D guide,ShaderSampled2D identity,ShaderSampled2D reflectedSource,
        ShaderExpr<ShaderFloat> viewDepthTolerance,ShaderExpr<ShaderFloat> normalCos)
    {
        ArgumentNullException.ThrowIfNull(graph);
        void Resource(ShaderSampled2D resource,string kind,ShaderSemantic semantic)
        {if(resource is null||resource.Kind!=kind||resource.Semantic!=semantic)throw new RenderContractException("SCREEN_DENOISE_RESOURCE");}
        Resource(signal,"colorBuffer",ShaderSemantic.LinearColor);Resource(guide,"storageBuffer",ShaderSemantic.None);
        Resource(identity,"storageBuffer",ShaderSemantic.None);Resource(reflectedSource,"storageBuffer",ShaderSemantic.None);
        void Function(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression)
            =>graph.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],["float32"])
                {Source=new("<ReflectionSignalFilter>",Symbol:name)});
        Function("reflectionFilterDepth",ShaderValueType.Float,ShaderSemantic.None,[Record("value")],"value.x");
        Function("reflectionFilterInBounds",ShaderValueType.Bool,ShaderSemantic.None,[new("uv",ShaderValueType.Float2)],"all(uv>=0)&&all(uv<=1)");
        Function("reflectionFilterSource",ShaderValueType.Float4,ShaderSemantic.None,[Record("value")],
            "("+Finite("value")+"&&(("+Identity("value")+"&&(value.z==0||value.z==1))||(value.w==0&&all(value.xyz==0)))?value:float4("+Invalid+"))");
        string receiver=Guide("a")+"&&"+Guide("b")+"&&"+Identity("ai")+"&&"+Identity("bi")+"&&all(ai.xy==bi.xy)"
            +"&&abs(ad-bd)<=tolerance&&dot(a.yzw,b.yzw)/max(sqrt(dot(a.yzw,a.yzw)*dot(b.yzw,b.yzw)),0.00000001)>=normalCos";
        string source="asource.w==1&&bsource.w==1&&all(asource.xy==bsource.xy)";
        Function("reflectionFilterWeight",ShaderValueType.Float,ShaderSemantic.None,
            [Record("a"),Record("b"),Record("ai"),Record("bi"),Record("asource"),Record("bsource"),Scalar("ad"),Scalar("bd"),
             new("inBounds",ShaderValueType.Bool),Scalar("tolerance"),Scalar("normalCos"),Scalar("weight")],
            "("+Finite("a")+"&&"+Finite("b")+"&&"+Finite("ai")+"&&"+Finite("bi")+"&&"+Finite("asource")+"&&"+Finite("bsource")
            +"&&"+Finite("tolerance")+"&&"+Finite("normalCos")+"&&tolerance>0&&normalCos>=0&&normalCos<=1?"
            +"(inBounds&&"+receiver+"&&"+source+"?weight:0):"+Invalid+")");
        Function("reflectionFilterTap",ShaderValueType.Float4,ShaderSemantic.LinearColor,[Record("value",ShaderSemantic.LinearColor),Scalar("weight")],
            "("+Finite("value")+"&&"+Finite("weight")+"&&value.w>=0&&value.w<=1?float4(value.rgb*value.w*weight,value.w*weight):float4("+Invalid+"))");
        Function("reflectionFilterResult",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [Record("center",ShaderSemantic.LinearColor),Record("guide"),Record("id"),Record("source"),Record("sum",ShaderSemantic.LinearColor),Scalar("weights")],
            "("+Finite("center")+"&&"+Finite("sum")+"&&"+Finite("weights")+"?("+Guide("guide")+"&&"+Identity("id")
            +"&&source.w==1&&center.w>0&&weights>0&&sum.w>0?float4(sum.rgb/max(sum.w,0.00000001),sum.w/max(weights,0.00000001)):float4(0)):float4("+Invalid+"))");
        var uv=RenderViewShader.TexelUv(graph,graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None));var size=RenderViewShader.TexelSize(graph);var zero=graph.Constant(0f);
        ShaderExpr<ShaderFloat4> Source(ShaderExpr<ShaderFloat2> at)=>graph.Divide(graph.Call<ShaderFloat4>("reflectionFilterSource",null,
            ShaderValue.From(graph.Sample(reflectedSource,at,zero))),graph.Constant(Vector4.One));
        var center=graph.Sample(signal,uv,zero);var currentGuide=graph.Sample(guide,uv,zero);var currentIdentity=graph.Sample(identity,uv,zero);var currentSource=Source(uv);
        var currentDepth=RenderViewShader.Reconstruct(graph,uv,graph.Call<ShaderFloat>("reflectionFilterDepth",null,ShaderValue.From(currentGuide))).ViewDepth;
        var sum=graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor);var weights=graph.Constant(0f);
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
        {
            var at=graph.Add(uv,graph.Multiply(size,graph.Constant(new Vector2(x,y))));
            var tapGuide=graph.Sample(guide,at,zero);var tapIdentity=graph.Sample(identity,at,zero);var tapSignal=graph.Sample(signal,at,zero);var tapSource=Source(at);
            var tapDepth=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,at),
                graph.Call<ShaderFloat>("reflectionFilterDepth",null,ShaderValue.From(tapGuide))).ViewDepth;
            var weight=graph.Call<ShaderFloat>("reflectionFilterWeight",null,ShaderValue.From(currentGuide),ShaderValue.From(tapGuide),
                ShaderValue.From(currentIdentity),ShaderValue.From(tapIdentity),ShaderValue.From(currentSource),ShaderValue.From(tapSource),
                ShaderValue.From(currentDepth),ShaderValue.From(tapDepth),ShaderValue.From(graph.Call<ShaderBool>("reflectionFilterInBounds",null,ShaderValue.From(at))),
                ShaderValue.From(viewDepthTolerance),ShaderValue.From(normalCos),ShaderValue.From(graph.Constant((x==0?2:1)*(y==0?2:1))));
            weights=graph.Add(weights,weight);sum=graph.Add(sum,graph.Call<ShaderFloat4>("reflectionFilterTap",null,ShaderValue.From(tapSignal),ShaderValue.From(weight)));
        }
        return graph.Call<ShaderFloat4>("reflectionFilterResult",null,ShaderValue.From(center),ShaderValue.From(currentGuide),
            ShaderValue.From(currentIdentity),ShaderValue.From(currentSource),ShaderValue.From(sum),ShaderValue.From(weights));
    }
}
