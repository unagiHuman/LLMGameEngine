using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Current same-View donor evidence already inspected by the water's strict depth/ray checks.
/// DonorUv is the Color sampling coordinate; DonorTexelUv is the snapped Depth reconstruction coordinate.
/// DonorValid may be false at clear/inactive pixels, whose numerical values still remain eager and finite.</summary>
public sealed record WaterSurfaceRefractionDonorContext(ShaderExpr<ShaderFloat3> WaterWorldPosition,
    ShaderExpr<ShaderFloat3> RefractedWorldDirection, ShaderExpr<ShaderFloat> FallbackOpticalPath,
    ShaderExpr<ShaderFloat2> DonorUv, ShaderExpr<ShaderFloat2> DonorTexelUv,
    ShaderExpr<ShaderFloat3> DonorWorldPosition, ShaderExpr<ShaderFloat> DonorViewDepth,
    ShaderExpr<ShaderFloat> DonorDeviceDepth, ShaderExpr<ShaderBool> DonorValid)
{
    /// <summary>Opt-in exact background ObjectId at DonorTexelUv: low16/high16/0/valid.
    /// Clear or out-of-range yields zero. It identifies the current visible background surface,
    /// not hidden geometry or a refraction first-hit; DonorValid and strict confidence still apply.
    /// Null means ReadRefractionDonorIdentity was not declared.</summary>
    public ShaderExpr<ShaderFloat4>? DonorIdentity { get; init; }
    /// <summary>Opt-in background identity at the water pixel's own UV, with the same low/high/0/valid
    /// packing. Useful for coverage policy on thin water; it does not replace accepted donor evidence.
    /// The outer active-water mask still determines whether the water actually lies in front.</summary>
    public ShaderExpr<ShaderFloat4>? SameUvIdentity { get; init; }
}

/// <summary>Optional finite [0,1] multiplier for strict donor confidence, evaluated eagerly after fallback
/// authoring. This declaration cannot change donor UV, loosen validity, or cross Shader owners.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceRefractionDonorSurfaceConfidence(RenderShaderBuilder shader,
    WaterSurfaceRefractionDonorContext donor);

public sealed record WaterRefractionSurfaceMatchOptions
{
    public float WorldDistanceTolerance { get; init; } = .12f;
    public float ViewDepthTolerance { get; init; } = .08f;
    public float RelativeTolerance { get; init; } = .01f;
    public float UvToleranceTexels { get; init; } = 8;
    public float EdgeFadeUv { get; init; } = .035f;
    public void Validate()
    {
        static bool Range(float v, float a, float b) => float.IsFinite(v) && v >= a && v <= b;
        if (!Range(WorldDistanceTolerance, .00001f, 100) || !Range(ViewDepthTolerance, .00001f, 100)
            || !Range(RelativeTolerance, 0, 1) || !Range(UvToleranceTexels, .5f, 100)
            || !Range(EdgeFadeUv, .00001f, .25f)) throw new RenderContractException("WATER_REFRACTION_SURFACE_MATCH_OPTIONS");
    }
}

/// <summary>Compare a known World reference endpoint to a current donor, without extra texture reads.
/// The reference must describe the same Scene surface. This is a confidence test, not a first-hit tracer.</summary>
public static class WaterRefractionSurfaceMatchAuthoring
{
    public static ShaderExpr<ShaderFloat> Confidence(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> referenceWorldPosition, WaterSurfaceRefractionDonorContext donor,
        WaterRefractionSurfaceMatchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(donor);
        options ??= new(); options.Validate();
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("WATER_REFRACTION_SURFACE_MATCH_STAGE");
        var g = shader.Graph;
        var projected = RenderViewShader.ProjectWithDepth(g, referenceWorldPosition);
        const string invalid = "asfloat(2143289344)";
        static string F(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
        const string distance = "length(a-b)", uvError = "length((uv-duv)/texel)";
        // Share the repeated absolute View depth scale in the typed graph. q.w is not a new
        // contract parameter; it keeps the single Native within its existing expression bound.
        var negative = g.Constant(-1f);
        var scale = g.Max(g.Max(projected.ViewDepth, g.Scale(projected.ViewDepth, negative)),
            g.Max(donor.DonorViewDepth, g.Scale(donor.DonorViewDepth, negative)));
        var tolerances = g.Compose(g.Constant(new Vector3(options.WorldDistanceTolerance,
            options.ViewDepthTolerance, options.RelativeTolerance)), scale);
        const string wt = "(q.x+q.z*q.w)", dt = "(q.y+q.z*q.w)";
        g.EnsureNative(new("waterRefractionSurfaceMatch", ShaderValueType.Float, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("uv", ShaderValueType.Float2), new("duv", ShaderValueType.Float2), new("d", ShaderValueType.Float),
             new("dd", ShaderValueType.Float), new("texel", ShaderValueType.Float2), new("q", ShaderValueType.Float4),
             new("limits", ShaderValueType.Float2), new("expected", ShaderValueType.Bool), new("accepted", ShaderValueType.Bool),
             new("water", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("path", ShaderValueType.Float), new("tuv", ShaderValueType.Float2), new("device", ShaderValueType.Float)],
            "(" + F("a") + "&&" + F("b") + "&&all(abs(a)<=1000000.0)&&all(abs(b)<=1000000.0)"
            + "&&" + F("float4(uv,duv)") + "&&" + F("float4(d,dd,texel)") + "&&" + F("q")
            + "&&all(texel>0.0)&&" + F(distance) + "&&" + F(uvError)
            + "&&" + F("water") + "&&" + F("ray") + "&&" + F("float4(path,tuv,device)")
            + "&&path>=0.0&&device>=0.0&&device<=1.0"
            + "?(!expected||!accepted?0.0:"
            + "smoothstep(0.0,limits.y,min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y)))"
            + "*(1.0-smoothstep(0.25*" + wt + "," + wt + "," + distance + "))"
            + "*(1.0-smoothstep(0.25*" + dt + "," + dt + ",abs(d-dd)))"
            + "*(1.0-smoothstep(0.25*limits.x,limits.x," + uvError + "))):" + invalid + ")",
            [ShaderStage.Compute], ["float32"]) { Source = new("<WaterRefractionSurfaceMatchAuthoring>") });
        return g.Divide(g.Call<ShaderFloat>("waterRefractionSurfaceMatch", null,
            ShaderValue.From(referenceWorldPosition), ShaderValue.From(donor.DonorWorldPosition),
            ShaderValue.From(projected.Uv), ShaderValue.From(donor.DonorUv), ShaderValue.From(projected.ViewDepth),
            ShaderValue.From(donor.DonorViewDepth), ShaderValue.From(RenderViewShader.TexelSize(g)),
            ShaderValue.From(tolerances), ShaderValue.From(g.Constant(new Vector2(options.UvToleranceTexels, options.EdgeFadeUv))),
            ShaderValue.From(projected.Valid), ShaderValue.From(donor.DonorValid),
            ShaderValue.From(donor.WaterWorldPosition), ShaderValue.From(donor.RefractedWorldDirection), ShaderValue.From(donor.FallbackOpticalPath),
            ShaderValue.From(donor.DonorTexelUv), ShaderValue.From(donor.DonorDeviceDepth)), g.Constant(1f));
    }
}

public static partial class WaterSurfaceAuthoring
{
    private static ShaderExpr<ShaderFloat> AppearanceRefractionDonorSurfaceConfidence(RenderShaderBuilder b,
        WaterSurfaceRefractionDonorSurfaceConfidence callback, WaterSurfaceRefractionDonorContext donor)
    {
        if (b.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_REFRACTION_SURFACE_CONFIDENCE_STAGE");
        var g = b.Graph;
        var value = g.Divide(callback(b, donor), g.Constant(1f));
        Native(g, "waterAppearanceDonorSurfaceConfidence", ShaderValueType.Float, ShaderSemantic.None,
            [new("c", ShaderValueType.Float), new("w", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("path", ShaderValueType.Float),
             new("uv", ShaderValueType.Float2), new("tuv", ShaderValueType.Float2),
             new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("d", ShaderValueType.Float), new("depth", ShaderValueType.Float)],
            "(" + AppearanceFinite("c") + "&&c>=0.0&&c<=1.0&&" + AppearanceFinite("w") + "&&" + AppearanceFinite("r")
            + "&&" + AppearanceFinite("path") + "&&path>=0.0&&" + AppearanceFinite("uv") + "&&" + AppearanceFinite("tuv")
            + "&&" + AppearanceFinite("p") + "&&" + AppearanceFinite("d") + "&&" + AppearanceFinite("depth")
            + "&&depth>=0.0&&depth<=1.0?c:" + AppearanceInvalid + ")");
        return g.Divide(g.Call<ShaderFloat>("waterAppearanceDonorSurfaceConfidence", null, ShaderValue.From(value),
            ShaderValue.From(donor.WaterWorldPosition), ShaderValue.From(donor.RefractedWorldDirection),
            ShaderValue.From(donor.FallbackOpticalPath), ShaderValue.From(donor.DonorUv), ShaderValue.From(donor.DonorTexelUv),
            ShaderValue.From(donor.DonorWorldPosition), ShaderValue.From(donor.DonorViewDepth), ShaderValue.From(donor.DonorDeviceDepth)), g.Constant(1f));
    }
}
