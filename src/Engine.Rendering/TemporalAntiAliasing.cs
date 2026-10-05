using System.Numerics;

namespace Engine.Rendering;

/// <summary>Current-frame color and the explicit result of depth-checked history acceptance.</summary>
public sealed record ShaderTemporalResolve(ShaderExpr<ShaderFloat4> Color,
    ShaderExpr<ShaderBool> HistoryAccepted,ShaderExpr<ShaderFloat2> HistoryUv);

/// <summary>Single-view linear-HDR temporal resolve built from public resources and typed expressions.</summary>
public static class TemporalAntiAliasing
{
    public const float MaximumHistoryWeight=.95f;
    /// <summary>
    /// Previous depth is numeric float4(deviceDepth,0,0,surfaceValid). Both history reads use
    /// one nearest texel center. History storage and jitter remain explicit author declarations.
    /// </summary>
    public static ShaderTemporalResolve Resolve(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderSampled2D previousDepth,ShaderSampled2D motion,
        ShaderExpr<ShaderFloat> historyWeight,ShaderExpr<ShaderFloat> depthThreshold)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Require(currentSource,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousColor,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousDepth,"storageBuffer",ShaderSemantic.None);
        Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.TexelUv(graph,uv);
        var reprojection=RenderMotionShader.Sample(graph,motion,center);
        var donor=RenderViewShader.TexelUv(graph,reprojection.PreviousUv);
        var depth=graph.Sample(previousDepth,donor,graph.Constant(0f));
        var accepted=graph.Call<ShaderBool>("temporalDepthAccepted",null,
            ShaderValue.From(reprojection.Valid),ShaderValue.From(depth),
            ShaderValue.From(reprojection.PreviousDeviceDepth),ShaderValue.From(depthThreshold));
        var history=graph.Rgb(graph.Sample(previousColor,donor,graph.Constant(0f)));
        var lo=graph.Rgb(currentColor);var hi=lo;
        var size=RenderViewShader.TexelSize(graph);
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
        {
            if(x==0&&y==0)continue;
            var offset=graph.Multiply(size,graph.Constant(new Vector2(x,y)));
            var neighbor=graph.Rgb(graph.Sample(currentSource,graph.Add(center,offset),graph.Constant(0f)));
            lo=graph.Min(lo,neighbor);hi=graph.Max(hi,neighbor);
        }
        var clamped=graph.Min(graph.Max(history,lo),hi);
        var result=graph.Call<ShaderFloat4>("temporalResolveColor",null,
            ShaderValue.From(currentColor),ShaderValue.From(clamped),ShaderValue.From(accepted),
            ShaderValue.From(historyWeight),ShaderValue.From(depthThreshold));
        return new(result,accepted,donor);
    }
    /// <summary>Pack current device depth for an explicit numeric History Store pass.</summary>
    public static ShaderExpr<ShaderFloat4> DepthRecord(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> deviceDepth)
    {
        ArgumentNullException.ThrowIfNull(graph);Register(graph);
        return graph.Call<ShaderFloat4>("temporalDepthRecord",null,ShaderValue.From(deviceDepth));
    }
    private static void Require(ShaderSampled2D value,string kind,ShaderSemantic semantic)
    {
        if(value is null||value.Kind!=kind||value.Semantic!=semantic)
            throw new RenderContractException("TEMPORAL_RESOURCE_CONTRACT");
    }
    private static void Register(ShaderGraphBuilder graph)
    {
        void Function(string name,ShaderValueType type,ShaderSemantic semantic,
            ShaderNativeParameter[] parameters,string expression)
            =>graph.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Compute],["float32"])
            {Source=new("<TemporalAntiAliasing>",Symbol:name)});
        const string nan="asfloat(2143289344)";
        static string Finite(string v)=>"all((asuint("+v+")&2139095040)!=2139095040)";
        Function("temporalDepthAccepted",ShaderValueType.Bool,ShaderSemantic.None,
            [new("motionValid",ShaderValueType.Bool),new("depthRecord",ShaderValueType.Float4),
             new("expectedDepth",ShaderValueType.Float),new("threshold",ShaderValueType.Float)],
            "(motionValid&&depthRecord.w==1.0&&depthRecord.x>=0.0&&depthRecord.x<1.0&&abs(depthRecord.x-expectedDepth)<=threshold)");
        Function("temporalDepthRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("depth",ShaderValueType.Float)],
            "("+Finite("depth")+"?float4(depth,0,0,depth>=0.0&&depth<1.0?1.0:0.0):float4("+nan+"))");
        Function("temporalResolveColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("current",ShaderValueType.Float4,ShaderSemantic.LinearColor),
             new("history",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("accepted",ShaderValueType.Bool),
             new("weight",ShaderValueType.Float),new("threshold",ShaderValueType.Float)],
            "("+Finite("weight")+"&&"+Finite("threshold")+"&&weight>=0.0&&weight<=0.95&&threshold>0.0&&threshold<1.0?float4(lerp(current.rgb,history,accepted?weight:0.0),current.a):float4("+nan+"))");
    }
}
