using System.Numerics;

namespace Engine.Rendering;

/// <summary>One nearest donor checked against depth, normal and exact object identity.</summary>
public sealed class ShaderTemporalSurface
{
    internal ShaderGraphBuilder Owner {get;}
    public ShaderExpr<ShaderFloat4> Decision {get;}
    public ShaderExpr<ShaderFloat2> HistoryUv {get;}
    public ShaderExpr<ShaderBool> HistoryAccepted {get;}
    /// <summary>The same nearest decoded donor guide, when the reprojection recipe exposes it.
    /// This is a same-graph expression, not a new History or a raw pixel checkpoint.</summary>
    public ShaderExpr<ShaderFloat4>? PreviousGuide { get; internal init; }
    /// <summary>Same-frame exact identity used by this donor decision, when exposed by the recipe.</summary>
    public ShaderExpr<ShaderFloat4>? CurrentIdentity { get; internal init; }
    internal ShaderTemporalSurface(ShaderGraphBuilder owner,ShaderExpr<ShaderFloat4> decision,
        ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderBool> accepted)
    {Owner=owner;Decision=decision;HistoryUv=uv;HistoryAccepted=accepted;}
}
public sealed record ShaderTemporalAmbientOcclusion(ShaderExpr<ShaderFloat4> Record,
    ShaderExpr<ShaderFloat> Visibility,ShaderExpr<ShaderBool> HistoryAccepted);
public sealed record ShaderTemporalReflection(ShaderExpr<ShaderFloat4> Record,
    ShaderExpr<ShaderFloat3> Radiance,ShaderExpr<ShaderFloat> Confidence,ShaderExpr<ShaderBool> HistoryAccepted);

/// <summary>Typed temporal signal operations. Authors explicitly declare every pass, history store and composite.</summary>
public static class TemporalScreenSpaceEffects
{
    public const float MaximumHistoryWeight=.95f;
    /// <summary>Apply a stored AO visibility to the supplied linear color, preserving its alpha. This is an explicit whole-color multiplication.</summary>
    public static ShaderExpr<ShaderFloat4> ApplyAmbientOcclusion(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> color,ShaderExpr<ShaderFloat4> record,ShaderExpr<ShaderFloat> strength)
    {
        ArgumentNullException.ThrowIfNull(graph);Fields(graph);
        return ScreenSpaceAmbientOcclusion.Apply(graph,color,Value(graph,record),strength);
    }
    /// <summary>Explicitly add stored radiance weighted by its stored confidence and author strength, preserving color alpha.</summary>
    public static ShaderExpr<ShaderFloat4> AddReflection(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> color,ShaderExpr<ShaderFloat4> record,ShaderExpr<ShaderFloat> strength)
    {
        ArgumentNullException.ThrowIfNull(graph);Fields(graph);
        var confidence=graph.Call<ShaderFloat>("temporalEffectConfidence",null,ShaderValue.From(record));
        var reflection=new ShaderScreenReflection(graph.Rgb(record),graph.Less(graph.Constant(0f),confidence),confidence,graph.Constant(Vector2.Zero),graph.Constant(0f));
        return ScreenSpaceReflection.Add(graph,color,reflection,strength);
    }
    private const string Invalid="asfloat(2143289344)";
    private static string Finite(string v)=>"all((asuint("+v+")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n)=>new(n,ShaderValueType.Float);
    private static ShaderNativeParameter V(string n,ShaderSemantic s=ShaderSemantic.None)=>new(n,ShaderValueType.Float4,s);
    private static void Function(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderSemantic semantic,
        ShaderNativeParameter[] parameters,string expression)
        =>g.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],["float32"])
        {Source=new("<TemporalScreenSpaceEffects>",Symbol:name)});
    private static void Fields(ShaderGraphBuilder g)
    {
        Function(g,"temporalEffectUv",ShaderValueType.Float2,ShaderSemantic.None,[V("v")],"v.xy");
        Function(g,"temporalEffectAccepted",ShaderValueType.Bool,ShaderSemantic.None,[V("v")],"v.z==1.0&&v.w==1.0");
        Function(g,"temporalEffectX",ShaderValueType.Float,ShaderSemantic.None,[V("v")],"v.x");
        Function(g,"temporalEffectConfidence",ShaderValueType.Float,ShaderSemantic.None,[V("v",ShaderSemantic.LinearColor)],"v.w");
    }
    private static string GuideValid(string v)=>"("+v+".x>=0.0&&"+v+".x<1.0&&dot("+v+".yzw,"+v+".yzw)>=0.99&&dot("+v+".yzw,"+v+".yzw)<=1.01)";
    private static string IdentityValid(string v)=>"("+v+".w==1.0&&all("+v+".xy>=0.0)&&all("+v+".xy<=65535.0)&&all(floor("+v+".xy)=="+v+".xy)&&("+v+".x!=0.0||"+v+".y!=0.0))";
    private static void Resource(ShaderSampled2D r,string kind,ShaderSemantic semantic)
    {if(r is null||r.Kind!=kind||r.Semantic!=semantic)throw new RenderContractException("TEMPORAL_EFFECT_RESOURCE");}
    private static void Own(ShaderGraphBuilder g,ShaderTemporalSurface surface)
    {ArgumentNullException.ThrowIfNull(g);if(surface is null||!ReferenceEquals(surface.Owner,g))throw new RenderContractException("TEMPORAL_EFFECT_OWNER");}

    /// <summary>Float4/None(device depth, world normal.xyz). Background is (1,0,0,0).</summary>
    public static ShaderExpr<ShaderFloat4> SurfaceGuideRecord(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat> deviceDepth,ShaderExpr<ShaderFloat3> worldNormal)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph,"temporalEffectGuide",ShaderValueType.Float4,ShaderSemantic.None,
            [F("d"),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "("+Finite("d")+"&&"+Finite("n")+"&&d>=0.0&&d<=1.0?(d==1.0?float4(1,0,0,0):(dot(n,n)>=0.99&&dot(n,n)<=1.01?float4(d,n):float4("+Invalid+"))):float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("temporalEffectGuide",null,ShaderValue.From(deviceDepth),ShaderValue.From(worldNormal));
    }
    /// <summary>Float4/None(visibility,0,0,surface-valid); background visibility is one.</summary>
    public static ShaderExpr<ShaderFloat4> AmbientOcclusionRecord(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat> visibility,ShaderExpr<ShaderFloat4> currentGuide)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph,"temporalEffectAoRecord",ShaderValueType.Float4,ShaderSemantic.None,[F("a"),V("guide")],
            "("+Finite("a")+"&&"+Finite("guide")+"&&a>=0.0&&a<=1.0?("+GuideValid("guide")+"?float4(a,0,0,1):float4(1,0,0,0)):float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("temporalEffectAoRecord",null,ShaderValue.From(visibility),ShaderValue.From(currentGuide));
    }
    /// <summary>Linear Float4(radiance.rgb,confidence). Current misses are zero.</summary>
    public static ShaderExpr<ShaderFloat4> ReflectionRecord(ShaderGraphBuilder graph,ShaderScreenReflection reflection)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(reflection);
        Function(graph,"temporalEffectReflectionRecord",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("rgb",ShaderValueType.Float3,ShaderSemantic.LinearColor),F("confidence"),new("hit",ShaderValueType.Bool)],
            "("+Finite("rgb")+"&&"+Finite("confidence")+"&&confidence>=0.0&&confidence<=1.0?(hit?float4(rgb,confidence):float4(0)):float4("+Invalid+"))");
        return graph.Call<ShaderFloat4>("temporalEffectReflectionRecord",null,ShaderValue.From(reflection.Radiance),ShaderValue.From(reflection.Confidence),ShaderValue.From(reflection.Hit));
    }
    /// <summary>Compare one previous donor's depth, world normal and low16/high16 exact identity. Normal comparison is conservative for rotating objects.</summary>
    public static ShaderTemporalSurface Reproject(ShaderGraphBuilder graph,ShaderSampled2D motion,
        ShaderExpr<ShaderFloat4> currentGuide,ShaderSampled2D previousGuide,ShaderSampled2D previousIdentity,
        ShaderExpr<ShaderFloat> deviceDepthThreshold,ShaderExpr<ShaderFloat> normalCosThreshold)
    {
        ArgumentNullException.ThrowIfNull(graph);Resource(previousGuide,"storageBuffer",ShaderSemantic.None);Resource(previousIdentity,"storageBuffer",ShaderSemantic.None);
        Fields(graph);var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);var center=RenderViewShader.TexelUv(graph,uv);
        var m=RenderMotionShader.Sample(graph,motion,center);var donor=RenderViewShader.TexelUv(graph,m.PreviousUv);
        var oldGuide=graph.Sample(previousGuide,donor,graph.Constant(0f));var oldId=graph.Sample(previousIdentity,donor,graph.Constant(0f));
        var id=RenderMotionShader.SurfaceIdentity(graph,motion,center);
        string config=Finite("depthTolerance")+"&&"+Finite("normalCos")+"&&depthTolerance>0.0&&depthTolerance<1.0&&normalCos>=0.0&&normalCos<=1.0";
        string accepted="motionValid&&"+GuideValid("currentGuide")+"&&"+GuideValid("oldGuide")+"&&"+IdentityValid("id")+"&&"+IdentityValid("oldId")
            +"&&all(id.xy==oldId.xy)&&abs(oldGuide.x-expectedDepth)<=depthTolerance&&dot(currentGuide.yzw,oldGuide.yzw)/max(sqrt(dot(currentGuide.yzw,currentGuide.yzw)*dot(oldGuide.yzw,oldGuide.yzw)),0.00000001)>=normalCos";
        Function(graph,"temporalEffectDecision",ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("motionValid",ShaderValueType.Bool),F("expectedDepth"),V("currentGuide"),V("oldGuide"),V("id"),V("oldId"),F("depthTolerance"),F("normalCos")],
            "("+config+"&&"+Finite("currentGuide")+"&&"+Finite("oldGuide")+"&&"+Finite("id")+"&&"+Finite("oldId")+"?float4(uv,("+accepted+"?1.0:0.0),1.0):float4("+Invalid+"))");
        var decision=graph.Call<ShaderFloat4>("temporalEffectDecision",null,ShaderValue.From(donor),ShaderValue.From(m.Valid),ShaderValue.From(m.PreviousDeviceDepth),
            ShaderValue.From(currentGuide),ShaderValue.From(oldGuide),ShaderValue.From(id),ShaderValue.From(oldId),ShaderValue.From(deviceDepthThreshold),ShaderValue.From(normalCosThreshold));
        return new(graph,decision,graph.Call<ShaderFloat2>("temporalEffectUv",null,ShaderValue.From(decision)),graph.Call<ShaderBool>("temporalEffectAccepted",null,ShaderValue.From(decision)));
    }
    /// <summary>Accept an explicit typed Motion producer while retaining the same depth, world-normal and exact identity donor checks.</summary>
    public static ShaderTemporalSurface ReprojectMotion(ShaderGraphBuilder graph,ShaderMotionSample motion,ShaderSampled2D currentIdentity,
        ShaderExpr<ShaderFloat4> currentGuide,ShaderSampled2D previousGuide,ShaderSampled2D previousIdentity,
        ShaderExpr<ShaderFloat> deviceDepthThreshold,ShaderExpr<ShaderFloat> normalCosThreshold)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(motion);
        Resource(previousGuide,"storageBuffer",ShaderSemantic.None);Resource(previousIdentity,"storageBuffer",ShaderSemantic.None);
        Fields(graph);var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);var center=RenderViewShader.TexelUv(graph,uv);
        var donor=RenderViewShader.TexelUv(graph,motion.PreviousUv);
        var oldGuide=graph.Sample(previousGuide,donor,graph.Constant(0f));var oldId=graph.Sample(previousIdentity,donor,graph.Constant(0f));
        var id=RenderMotionShader.SurfaceIdentity(graph,currentIdentity,center);
        string config=Finite("depthTolerance")+"&&"+Finite("normalCos")+"&&depthTolerance>0.0&&depthTolerance<1.0&&normalCos>=0.0&&normalCos<=1.0";
        string accepted="motionValid&&"+GuideValid("currentGuide")+"&&"+GuideValid("oldGuide")+"&&"+IdentityValid("id")+"&&"+IdentityValid("oldId")
            +"&&all(id.xy==oldId.xy)&&abs(oldGuide.x-expectedDepth)<=depthTolerance&&dot(currentGuide.yzw,oldGuide.yzw)/max(sqrt(dot(currentGuide.yzw,currentGuide.yzw)*dot(oldGuide.yzw,oldGuide.yzw)),0.00000001)>=normalCos";
        Function(graph,"temporalEffectDecision",ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("motionValid",ShaderValueType.Bool),F("expectedDepth"),V("currentGuide"),V("oldGuide"),V("id"),V("oldId"),F("depthTolerance"),F("normalCos")],
            "("+config+"&&"+Finite("currentGuide")+"&&"+Finite("oldGuide")+"&&"+Finite("id")+"&&"+Finite("oldId")+"?float4(uv,("+accepted+"?1.0:0.0),1.0):float4("+Invalid+"))");
        var decision=graph.Call<ShaderFloat4>("temporalEffectDecision",null,ShaderValue.From(donor),ShaderValue.From(motion.Valid),ShaderValue.From(motion.PreviousDeviceDepth),
            ShaderValue.From(currentGuide),ShaderValue.From(oldGuide),ShaderValue.From(id),ShaderValue.From(oldId),ShaderValue.From(deviceDepthThreshold),ShaderValue.From(normalCosThreshold));
        return new(graph,decision,graph.Call<ShaderFloat2>("temporalEffectUv",null,ShaderValue.From(decision)),graph.Call<ShaderBool>("temporalEffectAccepted",null,ShaderValue.From(decision)));
    }
    /// <summary>Reproject valid AO, clamp to valid current 3x3 visibility, then blend. Weight is [0,.95].</summary>
    public static ShaderTemporalAmbientOcclusion ResolveAmbientOcclusion(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> current,ShaderSampled2D currentSource,ShaderSampled2D previous,
        ShaderTemporalSurface surface,ShaderExpr<ShaderFloat> historyWeight)
    {
        Own(graph,surface);Resource(currentSource,"storageBuffer",ShaderSemantic.None);Resource(previous,"storageBuffer",ShaderSemantic.None);Fields(graph);
        var old=graph.Sample(previous,surface.HistoryUv,graph.Constant(0f));var lo=Value(graph,current);var hi=lo;
        var center=RenderViewShader.TexelUv(graph,graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None));var size=RenderViewShader.TexelSize(graph);
        Function(graph,"temporalEffectAoNeighbor",ShaderValueType.Float,ShaderSemantic.None,[V("v"),F("fallback")],"(v.w==1.0?v.x:fallback)");
        foreach(var offset in Neighbors())
        {
            var neighbor=graph.Sample(currentSource,graph.Add(center,graph.Multiply(size,graph.Constant(offset))),graph.Constant(0f));
            var a=graph.Call<ShaderFloat>("temporalEffectAoNeighbor",null,ShaderValue.From(neighbor),ShaderValue.From(Value(graph,current)));
            lo=graph.Min(lo,a);hi=graph.Max(hi,a);
        }
        string use="decision.z==1.0&&decision.w==1.0&&current.w==1.0&&old.w==1.0";
        Function(graph,"temporalEffectAoUse",ShaderValueType.Bool,ShaderSemantic.None,[V("current"),V("old"),V("decision")],use);
        Function(graph,"temporalEffectAoResolve",ShaderValueType.Float4,ShaderSemantic.None,[V("current"),V("old"),V("decision"),F("lo"),F("hi"),F("weight")],
            "("+Finite("current")+"&&"+Finite("old")+"&&"+Finite("decision")+"&&"+Finite("weight")+"&&weight>=0.0&&weight<=0.95&&current.x>=0.0&&current.x<=1.0&&old.x>=0.0&&old.x<=1.0&&(current.w==0.0||current.w==1.0)&&(old.w==0.0||old.w==1.0)?(current.w==1.0?float4(lerp(current.x,clamp(old.x,lo,hi),("+use+"?weight:0.0)),0,0,1):float4(1,0,0,0)):float4("+Invalid+"))");
        var record=graph.Call<ShaderFloat4>("temporalEffectAoResolve",null,ShaderValue.From(current),ShaderValue.From(old),ShaderValue.From(surface.Decision),ShaderValue.From(lo),ShaderValue.From(hi),ShaderValue.From(historyWeight));
        return new(record,Value(graph,record),graph.Call<ShaderBool>("temporalEffectAoUse",null,ShaderValue.From(current),ShaderValue.From(old),ShaderValue.From(surface.Decision)));
    }
    /// <summary>Reproject current hits only, clamp old RGB to current hit neighbors and blend confidence separately. A current miss drops history immediately.</summary>
    public static ShaderTemporalReflection ResolveReflection(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> current,ShaderSampled2D currentSource,ShaderSampled2D previous,
        ShaderTemporalSurface surface,ShaderExpr<ShaderFloat> historyWeight)
    {
        Own(graph,surface);Resource(currentSource,"colorBuffer",ShaderSemantic.LinearColor);Resource(previous,"colorBuffer",ShaderSemantic.LinearColor);Fields(graph);
        var old=graph.Sample(previous,surface.HistoryUv,graph.Constant(0f));var lo=graph.Rgb(current);var hi=lo;
        var center=RenderViewShader.TexelUv(graph,graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None));var size=RenderViewShader.TexelSize(graph);
        Function(graph,"temporalEffectReflectionNeighbor",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [V("v",ShaderSemantic.LinearColor),new("fallback",ShaderValueType.Float3,ShaderSemantic.LinearColor)],"(v.w>0.0?v.rgb:fallback)");
        foreach(var offset in Neighbors())
        {
            var neighbor=graph.Sample(currentSource,graph.Add(center,graph.Multiply(size,graph.Constant(offset))),graph.Constant(0f));
            var rgb=graph.Call<ShaderFloat3>("temporalEffectReflectionNeighbor",null,ShaderValue.From(neighbor),ShaderValue.From(graph.Rgb(current)));
            lo=graph.Min(lo,rgb);hi=graph.Max(hi,rgb);
        }
        string use="decision.z==1.0&&decision.w==1.0&&current.w>0.0&&old.w>0.0";
        Function(graph,"temporalEffectReflectionUse",ShaderValueType.Bool,ShaderSemantic.None,[V("current",ShaderSemantic.LinearColor),V("old",ShaderSemantic.LinearColor),V("decision")],use);
        Function(graph,"temporalEffectReflectionResolve",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [V("current",ShaderSemantic.LinearColor),V("old",ShaderSemantic.LinearColor),V("decision"),new("lo",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("hi",ShaderValueType.Float3,ShaderSemantic.LinearColor),F("weight")],
            "("+Finite("current")+"&&"+Finite("old")+"&&"+Finite("decision")+"&&"+Finite("weight")+"&&weight>=0.0&&weight<=0.95&&current.w>=0.0&&current.w<=1.0&&old.w>=0.0&&old.w<=1.0?(current.w>0.0?float4(lerp(current.rgb,clamp(old.rgb,lo,hi),("+use+"?weight:0.0)),lerp(current.w,old.w,("+use+"?weight:0.0))):float4(0)):float4("+Invalid+"))");
        var record=graph.Call<ShaderFloat4>("temporalEffectReflectionResolve",null,ShaderValue.From(current),ShaderValue.From(old),ShaderValue.From(surface.Decision),ShaderValue.From(lo),ShaderValue.From(hi),ShaderValue.From(historyWeight));
        return new(record,graph.Rgb(record),graph.Call<ShaderFloat>("temporalEffectConfidence",null,ShaderValue.From(record)),
            graph.Call<ShaderBool>("temporalEffectReflectionUse",null,ShaderValue.From(current),ShaderValue.From(old),ShaderValue.From(surface.Decision)));
    }
    private static ShaderExpr<ShaderFloat> Value(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> record)
        =>graph.Call<ShaderFloat>("temporalEffectX",null,ShaderValue.From(record));
    private static IEnumerable<Vector2> Neighbors()
    {for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)if(x!=0||y!=0)yield return new(x,y);}
}
