using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit static-world cloud reprojection approximation. Wind/deformation needs a new complete candidate or an explicit reset.</summary>
public sealed record CloudTemporalOptions
{
    public const float MaximumHistoryWeight = .95f;
    public float HistoryWeight { get; init; } = .85f;
    public float DeviceDepthTolerance { get; init; } = .002f;
    public float MaximumAnchorDistance { get; init; } = .5f;
    public bool Diagnostics { get; init; }
    public void Validate()
    {
        if (!float.IsFinite(HistoryWeight) || HistoryWeight is < 0f or > MaximumHistoryWeight) throw new RenderContractException("CLOUD_TEMPORAL_WEIGHT");
        if (!float.IsFinite(DeviceDepthTolerance) || DeviceDepthTolerance is < 0f or >= 1f) throw new RenderContractException("CLOUD_TEMPORAL_DEPTH_TOLERANCE");
        if (!float.IsFinite(MaximumAnchorDistance) || MaximumAnchorDistance is <= 0f or > VolumeFogShader.MaximumDistance) throw new RenderContractException("CLOUD_TEMPORAL_ANCHOR_TOLERANCE");
    }
}

public sealed record ShaderCloudTemporalResult(ShaderExpr<ShaderFloat4> ScatteringDepth,
    ShaderExpr<ShaderFloat4> Transmittance, ShaderExpr<ShaderFloat4> Decision);

/// <summary>Typed S/T history and an explicit world-space Box segment midpoint. Camera metadata is used independently of surface/object Motion.</summary>
public static class CloudTemporalShader
{
    private static readonly ShaderSourceSpan Source = new("<CloudTemporalShader>");
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter V(string n) => new(n, ShaderValueType.Float4);
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] parameters,
        string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source with { Symbol = name } });
    private static void Buffer(ShaderSampled2D r)
    { if (r is null || r.Kind != "storageBuffer" || r.Semantic != ShaderSemantic.None) throw new RenderContractException("CLOUD_TEMPORAL_RESOURCE"); }
    private static void Fields(ShaderGraphBuilder graph)
    {
        Native(graph, "cloudTemporalScatter", ShaderValueType.Float4, [V("v")],
            "(" + Finite("v") + "&&all(v.xyz>=0.0)&&v.w>=0.0&&v.w<=1.0?v:float4(" + Invalid + "))");
        Native(graph, "cloudTemporalTransmission", ShaderValueType.Float4, [V("v")],
            "(" + Finite("v") + "&&all(v.xyz>=0.0)&&all(v.xyz<=1.0)&&v.w==1.0?v:float4(" + Invalid + "))");
        Native(graph, "cloudTemporalDepth", ShaderValueType.Float, [V("v")], "v.w");
        Native(graph, "cloudTemporalWorld", ShaderValueType.Float3, [V("v")],
            "(" + Finite("v") + "&&(v.w==0.0||v.w==1.0)&&all(abs(v.xyz)<=1000000.0)?v.xyz:float3(" + Invalid + "))", ShaderSemantic.WorldPosition);
    }

    /// <summary>Float4/None(world midpoint.xyz,optical-hit). No-hit is zero; this is a geometric segment anchor, not cloud velocity or a density centroid.</summary>
    public static ShaderExpr<ShaderFloat4> Anchor(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum, ShaderExpr<ShaderFloat4> transmission)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray);
        var clipped = VolumetricCloudShader.ClipToLayer(graph, ray, minimum, maximum);
        Native(graph, "cloudTemporalAnchor", ShaderValueType.Float4,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), F("distance"), V("t")],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&"
            + Finite("t") + "&&all(t.xyz>=0.0)&&all(t.xyz<=1.0)&&t.w==1.0?"
            + "(distance>0.000001&&(t.x<0.999999||t.y<0.999999||t.z<0.999999)?float4(origin+direction*(distance*0.5),1.0):float4(0)):float4(" + Invalid + "))");
        return graph.Call<ShaderFloat4>("cloudTemporalAnchor", Source, ShaderValue.From(clipped.Origin), ShaderValue.From(clipped.Direction),
            ShaderValue.From(clipped.Distance), ShaderValue.From(transmission));
    }

    /// <summary>Nearest previous donor, cloud world-anchor and independent terrain-depth rejection, current 3x3 S/T clamp, then physical component blending.
    /// All records are validated even when rejected; invalid data cannot be hidden behind a zero history weight.</summary>
    public static ShaderCloudTemporalResult Resolve(ShaderGraphBuilder graph, ShaderSampled2D motion,
        ShaderSampled2D scattering, ShaderSampled2D transmission, ShaderSampled2D anchors,
        ShaderSampled2D previousScattering, ShaderSampled2D previousTransmission, ShaderSampled2D previousAnchors,
        ShaderExpr<ShaderFloat2> uv, int downsampleLevel, ShaderExpr<ShaderFloat> historyWeight,
        ShaderExpr<ShaderFloat> deviceDepthTolerance, ShaderExpr<ShaderFloat> anchorTolerance)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (downsampleLevel is < 0 or > 3) throw new RenderContractException("VOLUME_RESOLUTION_LEVEL");
        foreach (var buffer in new[] { scattering, transmission, anchors, previousScattering, previousTransmission, previousAnchors }) Buffer(buffer);
        Fields(graph);
        ShaderExpr<ShaderFloat4> Scatter(ShaderExpr<ShaderFloat4> value) => graph.Call<ShaderFloat4>("cloudTemporalScatter", Source, ShaderValue.From(value));
        ShaderExpr<ShaderFloat4> Transmission(ShaderExpr<ShaderFloat4> value) => graph.Call<ShaderFloat4>("cloudTemporalTransmission", Source, ShaderValue.From(value));
        var currentS = Scatter(graph.Sample(scattering, uv, graph.Constant(0f)));
        var currentT = Transmission(graph.Sample(transmission, uv, graph.Constant(0f)));
        var currentAnchor = graph.Sample(anchors, uv, graph.Constant(0f));
        var world = graph.Call<ShaderFloat3>("cloudTemporalWorld", Source, ShaderValue.From(currentAnchor));
        var projected = RenderPreviousViewShader.Project(graph, motion, world, Source);
        var oldS = Scatter(graph.Sample(previousScattering, projected.Uv, graph.Constant(0f)));
        var oldT = Transmission(graph.Sample(previousTransmission, projected.Uv, graph.Constant(0f)));
        var oldAnchor = graph.Sample(previousAnchors, projected.Uv, graph.Constant(0f));
        var depth = graph.Call<ShaderFloat>("cloudTemporalDepth", Source, ShaderValue.From(currentS));
        var surface = RenderViewShader.Reconstruct(graph, RenderViewShader.TexelUv(graph, uv), depth, Source);
        var oldSurface = RenderPreviousViewShader.Project(graph, motion, surface.WorldPosition, Source);
        string validGuide(string v) => Finite(v) + "&&(" + v + ".w==0.0||" + v + ".w==1.0)&&all(abs(" + v + ".xyz)<=1000000.0)";
        string depthAccepted = "((currentS.w==1.0&&oldS.w==1.0)||(currentS.w<1.0&&oldS.w<1.0&&surfaceValid&&abs(oldS.w-expectedDepth)<=depthTolerance))";
        string use = "cameraValid&&currentAnchor.w==1.0&&oldAnchor.w==1.0&&distance(currentAnchor.xyz,oldAnchor.xyz)<=anchorTolerance&&" + depthAccepted;
        // length(a-b) uses the existing native whitelist rather than introducing a new language intrinsic.
        use = use.Replace("distance(currentAnchor.xyz,oldAnchor.xyz)", "length(currentAnchor.xyz-oldAnchor.xyz)", StringComparison.Ordinal);
        Native(graph, "cloudTemporalDecision", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), new("cameraValid", ShaderValueType.Bool), new("surfaceValid", ShaderValueType.Bool), F("expectedDepth"), V("currentS"), V("oldS"), V("currentAnchor"), V("oldAnchor"), F("depthTolerance"), F("anchorTolerance")],
            "(" + Finite("uv") + "&&" + Finite("expectedDepth") + "&&" + Finite("currentS") + "&&" + Finite("oldS") + "&&" + validGuide("currentAnchor") + "&&" + validGuide("oldAnchor")
            + "&&" + Finite("depthTolerance") + "&&depthTolerance>=0.0&&depthTolerance<1.0&&" + Finite("anchorTolerance") + "&&anchorTolerance>0.0&&anchorTolerance<=1000000.0?float4(uv,(" + use + "?1.0:0.0),1.0):float4(" + Invalid + "))");
        var decision = graph.Call<ShaderFloat4>("cloudTemporalDecision", Source, ShaderValue.From(projected.Uv), ShaderValue.From(projected.Valid), ShaderValue.From(oldSurface.Valid),
            ShaderValue.From(oldSurface.DeviceDepth), ShaderValue.From(currentS), ShaderValue.From(oldS), ShaderValue.From(currentAnchor), ShaderValue.From(oldAnchor),
            ShaderValue.From(deviceDepthTolerance), ShaderValue.From(anchorTolerance));
        Native(graph, "cloudTemporalExtent", ShaderValueType.Float2, [new("texel", ShaderValueType.Float2), F("scale")], "ceil(round(1.0/texel)/scale)");
        Native(graph, "cloudTemporalTap", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "clamp(floor(uv*extent)+offset,float2(0.0),extent-1.0)");
        var extent = graph.Call<ShaderFloat2>("cloudTemporalExtent", Source, ShaderValue.From(RenderViewShader.TexelSize(graph)), ShaderValue.From(graph.Constant((float)(1 << downsampleLevel))));
        var loS = graph.Rgb(currentS); var hiS = loS; var loT = graph.Rgb(currentT); var hiT = loT;
        for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
        {
            if (x == 0 && y == 0) continue;
            var tap = graph.Call<ShaderFloat2>("cloudTemporalTap", Source, ShaderValue.From(uv), ShaderValue.From(extent), ShaderValue.From(graph.Constant(new Vector2(x, y))));
            var s = graph.Rgb(Scatter(graph.LoadBufferTexel(scattering, tap))); var t = graph.Rgb(Transmission(graph.LoadBufferTexel(transmission, tap)));
            loS = graph.Min(loS, s); hiS = graph.Max(hiS, s); loT = graph.Min(loT, t); hiT = graph.Max(hiT, t);
        }
        ShaderExpr<ShaderFloat4> Blend(string name, ShaderExpr<ShaderFloat4> current, ShaderExpr<ShaderFloat4> old,
            ShaderExpr<ShaderFloat3> lo, ShaderExpr<ShaderFloat3> hi, bool scatter)
        {
            Native(graph, name, ShaderValueType.Float4, [V("current"), V("old"), V("decision"), new("lo", ShaderValueType.Float3), new("hi", ShaderValueType.Float3), F("weight")],
                "(" + Finite("current") + "&&" + Finite("old") + "&&" + Finite("decision") + "&&" + Finite("lo") + "&&" + Finite("hi") + "&&" + Finite("weight")
                + "&&weight>=0.0&&weight<=0.95?float4(lerp(current.xyz,clamp(old.xyz,lo,hi),decision.z==1.0?weight:0.0)," + (scatter ? "current.w" : "1.0") + "):float4(" + Invalid + "))");
            return graph.Call<ShaderFloat4>(name, Source, ShaderValue.From(current), ShaderValue.From(old), ShaderValue.From(decision), ShaderValue.From(lo), ShaderValue.From(hi), ShaderValue.From(historyWeight));
        }
        return new(Blend("cloudTemporalResolveS", currentS, oldS, loS, hiS, true), Blend("cloudTemporalResolveT", currentT, oldT, loT, hiT, false), decision);
    }
}
