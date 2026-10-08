using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public delegate ShaderExpr<ShaderFloat3> WaterSurfaceNormal(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> baseNormal);
public delegate ShaderExpr<ShaderFloat> WaterSurfaceFoam(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> baseNormal, ShaderExpr<ShaderFloat> coverage);

/// <summary>Explicit game-authored appearance on the ordinary water passes. No additional buffer/History is required.
/// Normal returns a finite nonzero WorldNormal; FoamCoverage returns finite coverage in [0,1].
/// Refraction confidence fades inside strict valid depth/ray bounds and blends optical radiances, never UVs or distances.</summary>
public sealed record WaterSurfaceAppearance
{
    public WaterSurfaceNormal? Normal { get; init; }
    public WaterSurfaceFoam? FoamCoverage { get; init; }
    public float RefractionEdgeFadeUv { get; init; } = .02f;
    public float RefractionRayErrorWorldUnits { get; init; } = .2f;
    public float RefractionRayErrorRelative { get; init; } = .015f;
    public void Validate()
    {
        if (!float.IsFinite(RefractionEdgeFadeUv) || RefractionEdgeFadeUv is < .00001f or > .25f
            || !float.IsFinite(RefractionRayErrorWorldUnits) || RefractionRayErrorWorldUnits is < .00001f or > 100
            || !float.IsFinite(RefractionRayErrorRelative) || RefractionRayErrorRelative is < 0 or > 1)
            throw new RenderContractException("WATER_SURFACE_APPEARANCE");
    }
}

public static partial class WaterSurfaceAuthoring
{
    private const string AppearanceInvalid = "asfloat(2143289344)";
    private static string AppearanceFinite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderExpr<ShaderFloat3> AppearanceNormal(RenderShaderBuilder b, WaterSurfaceNormal callback,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> normal)
    {
        var g = b.Graph; var result = g.Divide(callback(b, world, normal), g.Constant(Vector3.One));
        Native(g, "waterAppearanceNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + AppearanceFinite("n") + "&&" + AppearanceFinite("dot(n,n)") + "&&dot(n,n)>=1e-12?normalize(n):float3(" + AppearanceInvalid + "))");
        return g.Divide(g.Call<ShaderFloat3>("waterAppearanceNormal", null, ShaderValue.From(result)), g.Constant(Vector3.One));
    }
    private static ShaderExpr<ShaderFloat> AppearanceFoam(RenderShaderBuilder b, WaterSurfaceFoam callback,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        var g = b.Graph; var result = g.Divide(callback(b, world, normal, coverage), g.Constant(1f));
        Native(g, "waterAppearanceFoam", ShaderValueType.Float, ShaderSemantic.None, [new("f", ShaderValueType.Float)],
            "(" + AppearanceFinite("f") + "&&f>=0.0&&f<=1.0?f:" + AppearanceInvalid + ")");
        return g.Divide(g.Call<ShaderFloat>("waterAppearanceFoam", null, ShaderValue.From(result)), g.Constant(1f));
    }
    private static ShaderExpr<ShaderFloat> ProjectedRayDistance(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> water,
        ShaderExpr<ShaderFloat3> bottom, ShaderExpr<ShaderFloat3> direction, ShaderExpr<ShaderFloat> maximum)
    {
        g.EnsureNative(new("waterProjectedRayDistance", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("m", ShaderValueType.Float)],
            "clamp(dot(b-a,r),0.0,m)", [ShaderStage.Compute], ["float32"])
            { Source = new("<WaterSurfaceAuthoring>", Symbol: "waterProjectedRayDistance") });
        return g.Call<ShaderFloat>("waterProjectedRayDistance", null, ShaderValue.From(water), ShaderValue.From(bottom), ShaderValue.From(direction), ShaderValue.From(maximum));
    }
    private static ShaderExpr<ShaderFloat4> AuthoredRefraction(RenderShaderBuilder b, WaterSurfaceAppearance appearance,
        IRenderScreenOutputs surface, RenderDeferredLayerOutputs background, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat2> acceptedUv, ShaderExpr<ShaderBool> active, ShaderViewSurface position,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat4> signal, ShaderExpr<ShaderFloat4> transmitted,
        ShaderExpr<ShaderFloat4> reflection, ShaderSampled2D backgroundColour, WaterSurfaceOptions options,
        ShaderExpr<ShaderFloat3> absorption, ShaderExpr<ShaderFloat3> scatter, ShaderExpr<ShaderFloat3> foamColour,
        ShaderExpr<ShaderFloat> ior, ShaderExpr<ShaderFloat> convention)
    {
        var g = b.Graph;
        var bgDepth = b.Depth("waterConfidenceDepth", background.Depth);
        var acceptedTexelUv = RenderViewShader.TexelUv(g, acceptedUv);
        var acceptedDepth = g.SampleDepthWhen(bgDepth, acceptedTexelUv, active, g.Constant(1f));
        var fallbackDepth = g.SampleDepth(bgDepth, uv);
        var accepted = RenderViewShader.Reconstruct(g, acceptedTexelUv, acceptedDepth);
        var fallback = RenderViewShader.Reconstruct(g, uv, fallbackDepth);
        var valid = All(g, active, accepted.Valid, g.Less(acceptedDepth, g.Constant(1f)),
            g.Less(position.ViewDepth, accepted.ViewDepth), RenderViewShader.DepthIsMonotonic(g, acceptedTexelUv));
        Native(g, "waterAppearanceSnell", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
             new("ior", ShaderValueType.Float), new("s", ShaderValueType.Float)],
            "normalize(lerp(i,i/ior-(dot(i,n)/ior+sqrt(max(1.0-(1.0-dot(i,n)*dot(i,n))/(ior*ior),0.0)))*n,s))");
        var refraction = b.Uniform("waterConfidenceRefraction", options.RefractionStrength);
        var maximum = b.Uniform("waterConfidenceMaximumPath", options.MaximumOpticalPath);
        var incident = RenderViewShader.IncidentDirection(g, position.WorldPosition);
        var direction = g.Call<ShaderFloat3>("waterAppearanceSnell", null, ShaderValue.From(incident), ShaderValue.From(normal), ShaderValue.From(ior), ShaderValue.From(refraction.Expression));
        Native(g, "waterRefractionConfidence", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("uv", ShaderValueType.Float2),
             new("q", ShaderValueType.Float3), new("valid", ShaderValueType.Bool)],
            "(" + AppearanceFinite("a") + "&&" + AppearanceFinite("p") + "&&" + AppearanceFinite("r") + "&&" + AppearanceFinite("uv")
            + "?(!valid?0.0:smoothstep(0.0,q.x,min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y)))"
            + "*(1.0-smoothstep(0.25*(q.y+q.z*length(p-a)),q.y+q.z*length(p-a),length((p-a)-r*max(dot(p-a,r),0.0))))):" + AppearanceInvalid + ")");
        var confidence = g.Divide(g.Call<ShaderFloat>("waterRefractionConfidence", null, ShaderValue.From(position.WorldPosition),
            ShaderValue.From(accepted.WorldPosition), ShaderValue.From(direction), ShaderValue.From(acceptedUv),
            ShaderValue.From(g.Constant(new Vector3(appearance.RefractionEdgeFadeUv, appearance.RefractionRayErrorWorldUnits, appearance.RefractionRayErrorRelative))), ShaderValue.From(valid)), g.Constant(1f));
        var fallbackValid = All(g, fallback.Valid, g.Less(fallbackDepth, g.Constant(1f)), g.Less(position.ViewDepth, fallback.ViewDepth));
        Native(g, "waterAppearanceFallbackPath", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("m", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "valid?min(length(b-a),m):m");
        var path = g.Call<ShaderFloat>("waterAppearanceFallbackPath", null, ShaderValue.From(position.WorldPosition), ShaderValue.From(fallback.WorldPosition), ShaderValue.From(maximum.Expression), ShaderValue.From(fallbackValid));
        var fallbackColour = g.SampleWhen(backgroundColour, uv, g.Constant(0f), active, g.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
        Native(g, "waterAppearanceOpticalBlend", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("accepted", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("fallback", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("reflection", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("s", ShaderValueType.Float4), new("path", ShaderValueType.Float),
             new("confidence", ShaderValueType.Float), new("a", ShaderValueType.Float3), new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("foam", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("ior", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("weighted", ShaderValueType.Float)],
            "float4(lerp(lerp(fallback.rgb*exp(-min(a*path,float3(80.0)))+scatter*(1.0-exp(-min(a*path,float3(80.0)))),"
            + "accepted.rgb*exp(-min(a*s.z,float3(80.0)))+scatter*(1.0-exp(-min(a*s.z,float3(80.0)))),confidence)"
            + "*(1.0-(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0)))"
            + "+reflection.rgb*lerp(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0),1.0,weighted),foam,s.w),1.0)");
        var cosine = g.Call<ShaderFloat>("waterFacing", null, ShaderValue.From(incident), ShaderValue.From(normal));
        return g.Divide(g.Call<ShaderFloat4>("waterAppearanceOpticalBlend", null, ShaderValue.From(transmitted), ShaderValue.From(fallbackColour), ShaderValue.From(reflection),
            ShaderValue.From(signal), ShaderValue.From(path), ShaderValue.From(confidence), ShaderValue.From(absorption), ShaderValue.From(scatter),
            ShaderValue.From(foamColour), ShaderValue.From(ior), ShaderValue.From(cosine), ShaderValue.From(convention)), g.Constant(Vector4.One));
    }
}
