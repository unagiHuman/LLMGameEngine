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
        => Resolve(graph,currentColor,currentSource,previousColor,previousDepth,motion,historyWeight,depthThreshold,null);

    internal static ShaderTemporalResolve Resolve(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderSampled2D previousDepth,ShaderSampled2D motion,
        ShaderExpr<ShaderFloat> historyWeight,ShaderExpr<ShaderFloat> depthThreshold,ShaderExpr<ShaderFloat2>? jitterDeltaUv)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Require(currentSource,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousColor,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousDepth,"storageBuffer",ShaderSemantic.None);
        Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.TexelUv(graph,uv);
        var reprojection=RenderMotionShader.Sample(graph,motion,center);
        return ResolveDepthChecked(graph,currentColor,currentSource,previousColor,previousDepth,reprojection,center,historyWeight,depthThreshold,jitterDeltaUv);
    }
    /// <summary>Resolve explicit typed GPU Motion with the same previous-depth, nearest-donor, 3x3 clamp and weight contract as Resolve.</summary>
    public static ShaderTemporalResolve ResolveMotion(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderSampled2D previousDepth,ShaderMotionSample motion,
        ShaderExpr<ShaderFloat> historyWeight,ShaderExpr<ShaderFloat> depthThreshold)
    {
        ArgumentNullException.ThrowIfNull(graph);ArgumentNullException.ThrowIfNull(motion);
        Require(currentSource,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousColor,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousDepth,"storageBuffer",ShaderSemantic.None);
        Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.TexelUv(graph,uv);
        return ResolveDepthChecked(graph,currentColor,currentSource,previousColor,previousDepth,motion,center,historyWeight,depthThreshold);
    }
    /// <summary>Resolve HDR using the same-graph nearest donor already checked for depth, normal and exact identity.
    /// Reuses the surface decision without another depth History; clamps history to the current 3x3 RGB range,
    /// preserves current alpha and requires a finite history weight in [0,0.95].</summary>
    public static ShaderTemporalResolve ResolveSurface(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderTemporalSurface surface,ShaderExpr<ShaderFloat> historyWeight)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(surface is null||!ReferenceEquals(surface.Owner,graph))throw new RenderContractException("TEMPORAL_EFFECT_OWNER");
        Require(currentSource,"colorBuffer",ShaderSemantic.LinearColor);
        Require(previousColor,"colorBuffer",ShaderSemantic.LinearColor);
        Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.TexelUv(graph,uv);
        return ResolveColor(graph,currentColor,currentSource,previousColor,center,surface.HistoryUv,surface.HistoryAccepted,historyWeight,graph.Constant(.01f));
    }
    /// <summary>Resolve a linear float4 2D sampled current source with the same 3x3 RGB clamp and alpha preservation
    /// as ResolveSurface. This explicit entry point accepts texture2D handles, including linear sampled images;
    /// the caller must bind the current source with nearest/clamp sampling at the current view's render extent.
    /// A shader handle does not prove an image-resource origin or a matching render-view owner/extent: those
    /// checks belong to the composing resource API. Color buffers, numeric/depth resources and cube handles
    /// are outside this entry point. Previous color remains a linear color-buffer declaration; the composing
    /// resource API also proves its History ownership.</summary>
    public static ShaderTemporalResolve ResolveSurfaceSampled(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderTemporalSurface surface,ShaderExpr<ShaderFloat> historyWeight)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(surface is null||!ReferenceEquals(surface.Owner,graph)||!ReferenceEquals(currentColor.Builder,graph)||!ReferenceEquals(historyWeight.Builder,graph))
            throw new RenderContractException("TEMPORAL_EFFECT_OWNER");
        if(currentColor.Semantic!=ShaderSemantic.LinearColor)throw new RenderContractException("TEMPORAL_COLOR_CONTRACT");
        Require(currentSource,"texture2D",ShaderSemantic.LinearColor);
        Require(previousColor,"colorBuffer",ShaderSemantic.LinearColor);
        if(currentSource.Type!=ShaderValueType.Float4||previousColor.Type!=ShaderValueType.Float4)
            throw new RenderContractException("TEMPORAL_RESOURCE_CONTRACT");
        if(!ReferenceEquals(currentSource.Owner,graph)||!ReferenceEquals(previousColor.Owner,graph))
            throw new RenderContractException("TEMPORAL_RESOURCE_OWNER");
        Register(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.TexelUv(graph,uv);
        return ResolveColor(graph,currentColor,currentSource,previousColor,center,surface.HistoryUv,surface.HistoryAccepted,historyWeight,graph.Constant(.01f));
    }
    private static ShaderTemporalResolve ResolveDepthChecked(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,
        ShaderSampled2D previousColor,ShaderSampled2D previousDepth,ShaderMotionSample reprojection,
        ShaderExpr<ShaderFloat2> center,ShaderExpr<ShaderFloat> historyWeight,ShaderExpr<ShaderFloat> depthThreshold,
        ShaderExpr<ShaderFloat2>? jitterDeltaUv = null)
    {
        var donor=RenderViewShader.TexelUv(graph,reprojection.PreviousUv);
        var depth=graph.Sample(previousDepth,donor,graph.Constant(0f));
        var accepted=graph.Call<ShaderBool>("temporalDepthAccepted",null,
            ShaderValue.From(reprojection.Valid),ShaderValue.From(depth),
            ShaderValue.From(reprojection.PreviousDeviceDepth),ShaderValue.From(depthThreshold));
        // Depth was rasterized in the previous jittered projection. Resolved RGB
        // accumulates samples on the output grid, so its donor excludes jitter.
        if (jitterDeltaUv is { } delta)
            donor = RenderViewShader.TexelUv(graph, graph.Add(reprojection.PreviousUv, delta));
        return ResolveColor(graph,currentColor,currentSource,previousColor,center,donor,accepted,historyWeight,depthThreshold);
    }
    private static ShaderTemporalResolve ResolveColor(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat4> currentColor,ShaderSampled2D currentSource,ShaderSampled2D previousColor,
        ShaderExpr<ShaderFloat2> center,ShaderExpr<ShaderFloat2> donor,ShaderExpr<ShaderBool> accepted,
        ShaderExpr<ShaderFloat> historyWeight,ShaderExpr<ShaderFloat> depthThreshold)
    {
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
