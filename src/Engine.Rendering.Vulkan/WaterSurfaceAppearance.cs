using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Declares whether optical foam is part of complete water radiance or
/// has its own pixel coverage inside the author's combined surface coverage.</summary>
public enum WaterSurfaceFoamCompositing
{
    WithinSurface,
    IndependentCoverage
}

/// <summary>Additional restriction of the current depth/facing/monotonic water mask on the
/// existing Signal Compute builder. Returns a same-builder Boolean; the original mask is
/// always ANDed with this result and cannot be activated by returning true. Evaluation is
/// eager at inactive/clear pixels too. The author must validate any sampled numeric identity
/// or other evidence before turning it into Boolean visibility; no numeric bit guard is inferred.</summary>
public delegate ShaderExpr<ShaderBool> WaterSurfaceVisibility(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderBool> depthVisibility);

public delegate ShaderExpr<ShaderFloat3> WaterSurfaceNormal(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> baseNormal);
public delegate ShaderExpr<ShaderFloat> WaterSurfaceFoam(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> baseNormal, ShaderExpr<ShaderFloat> coverage);
/// <summary>Explicit water visibility for conditional reads of water-only author data. The Boolean is the
/// current depth/facing/monotonic mask. Use Graph.When for unsafe water-only coordinates; callbacks and
/// final coverage guards are otherwise eager. This does not identify arbitrary Scene objects.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceFoamWithVisibility(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> baseNormal, ShaderExpr<ShaderFloat> coverage,
    ShaderExpr<ShaderBool> activeWater);
/// <summary>Pure declaration on the existing Color Compute builder. World position and authored shading
/// normal are from the same current water sample; coverage is the final optical Signal.w in [0,1].
/// Returns same-builder Float3/LinearColor surface radiance, with finite RGB in [0,65536], before the
/// existing coverage mix. It does not alter foam mass, absorption, Fresnel or water coverage.
/// Expressions and guards are eager, including inactive/clear pixels and diagnostic output. Invalid
/// values reject the complete candidate; no implicit clamping, light binding or replacement is supplied.</summary>
public delegate ShaderExpr<ShaderFloat3> WaterSurfaceFoamRadiance(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> shadingNormal, ShaderExpr<ShaderFloat> coverage);
/// <summary>Pure Color Compute declaration of the local water scattering source radiance. Inputs are the
/// same current reconstructed World position, resolved shading WorldNormal and normalized Camera incident
/// WorldDirection. Returns same-builder Float3/LinearColor, finite RGB in [0,65536]. The existing accepted
/// and fallback Beer-Lambert paths multiply it by (1-transmittance), then apply Fresnel and foam coverage.
/// It replaces only ScatteringColour, without changing absorption, optical paths, reflection or foam.
/// Expressions and guards are eager at inactive/clear pixels and in diagnostic output.</summary>
public delegate ShaderExpr<ShaderFloat3> WaterSurfaceScatteringRadiance(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> shadingNormal,
    ShaderExpr<ShaderFloat3> incidentWorldDirection);
/// <summary>Pure Color Compute declaration of additional water-path radiance such as explicitly authored
/// crest transmission. Inputs are the same current World position, resolved shading WorldNormal and
/// normalized Camera incident WorldDirection. Returns same-builder Float3/LinearColor, finite RGB in
/// [0,65536], before the existing (1-Fresnel) and foam mix. The author supplies the light, extinction,
/// thickness and phase model; this callback does not infer crest thickness or recover occluded geometry.
/// Expressions and guards are eager at inactive/clear pixels and in diagnostic output.</summary>
public delegate ShaderExpr<ShaderFloat3> WaterSurfaceTransmissionRadiance(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> shadingNormal,
    ShaderExpr<ShaderFloat3> incidentWorldDirection);
/// <summary>World-anchored finite [0,1] subpixel water coverage. The geometric normal is independent of shading detail.
/// Expressions are eager and must remain finite at reconstructed clear pixels as well.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceCoverage(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> geometricNormal);
/// <summary>Position-only finite [0,1] water coverage. No geometric normal dependency is declared.
/// The callback must remain finite at reconstructed opaque and clear pixels as well.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceCoverageFromPosition(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition);
/// <summary>Finite [0,1] compositing coverage from the same current position and final optical foam
/// coverage. Allows a raised porous rim to remain visible without reclassifying its lifted water depth.
/// No additional texture, normal dependency or hidden contact query is introduced.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceCoverageFromFoam(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat> foamCoverage);
/// <summary>Finite [0,1] compositing coverage with current refraction donor evidence and final foam.
/// Evaluated eagerly at inactive pixels too. Donor identity is optional unless explicitly requested.
/// This changes only coverage between complete water radiance and same-UV background, not visibility,
/// refraction confidence or the optical path. The result cannot make rejected water active.</summary>
public delegate ShaderExpr<ShaderFloat> WaterSurfaceCoverageFromDonor(RenderShaderBuilder shader,
    WaterSurfaceRefractionDonorContext donor, ShaderExpr<ShaderFloat> foamCoverage);

/// <summary>Explicit game-authored appearance on the ordinary water passes. No additional buffer/History is required.
/// Normal returns a finite nonzero WorldNormal; FoamCoverage returns finite coverage in [0,1].
/// Refraction confidence fades inside strict valid depth/ray bounds and blends optical radiances, never UVs or distances.</summary>
public sealed record WaterSurfaceAppearance
{
    public WaterSurfaceNormal? Normal { get; init; }
    /// <summary>Optional further restriction of the original Signal water mask, evaluated only
    /// on its Compute builder. The final ANDed mask also reaches FoamCoverageWithVisibility
    /// and the existing Signal-active Color path. Null preserves prior IR, Source and handles.
    /// This declares no automatic identity read, additional Pass, resource or History.</summary>
    public WaterSurfaceVisibility? SurfaceVisibility { get; init; }
    public WaterSurfaceFoam? FoamCoverage { get; init; }
    /// <summary>Explicit alternative to FoamCoverage with the existing water mask; mutually exclusive.
    /// Adds no resource, Pass or History. Null retains the legacy callback's graph.</summary>
    public WaterSurfaceFoamWithVisibility? FoamCoverageWithVisibility { get; init; }
    /// <summary>Optional explicitly shaded foam surface radiance. This replaces only the FoamColour
    /// contribution after the current shading normal is resolved, on the existing Color pass.
    /// FoamColour remains a valid WithOptions parameter but this callback takes precedence while present.
    /// Null preserves the previous graph, generated source and parameter handles. No Pass or History is added.</summary>
    public WaterSurfaceFoamRadiance? FoamRadiance { get; init; }
    /// <summary>Optional local scattering source. ScatteringColour remains a valid WithOptions parameter,
    /// but this callback takes precedence while present. Null preserves the previous graph and handles.</summary>
    public WaterSurfaceScatteringRadiance? ScatteringRadiance { get; init; }
    /// <summary>Optional additional water-path radiance, inserted before Fresnel transmission and foam
    /// coverage. Null preserves the previous graph. No extra Pass, resource or History is implied.</summary>
    public WaterSurfaceTransmissionRadiance? TransmissionRadiance { get; init; }
    /// <summary>Optional coverage of thin water at the geometric shoreline. In ordinary Color output only,
    /// active water pixels blend the complete water radiance with the explicitly bound same-UV background.
    /// Opaque/clear pixels and structural diagnostic views keep their previous selection. No Pass or History is added.</summary>
    public WaterSurfaceCoverage? SurfaceCoverage { get; init; }
    /// <summary>Explicit position-only alternative to SurfaceCoverage, with the same finite [0,1] guard
    /// and compositing behavior. Mutually exclusive with SurfaceCoverage. Shared shading can omit the
    /// Color pass's geometric normal resource when no geometric-normal diagnostic requires it.</summary>
    public WaterSurfaceCoverageFromPosition? SurfaceCoverageFromPosition { get; init; }
    /// <summary>Explicit alternative using the already resolved Signal.w. Mutually exclusive with
    /// the other coverage callbacks; guarded on inactive pixels and diagnostics as well.</summary>
    public WaterSurfaceCoverageFromFoam? SurfaceCoverageFromFoam { get; init; }
    /// <summary>WithinSurface retains the original complete-water blend and graph.
    /// IndependentCoverage requires SurfaceCoverageFromFoam or SurfaceCoverageFromDonor to return combined
    /// coverage s with 0 &lt;= final Signal.w f &lt;= s &lt;= 1, for example
    /// f+(1-f)*film. Ordinary Color blends foam at f/s inside the surface, then
    /// composites with the same guarded s: the final foam coefficient is f.
    /// The exact zero case uses f/1=0; no epsilon changes positive coverage.
    /// Raw Signal.w remains the input to radiance callbacks and diagnostics.
    /// This does not activate rejected water, alter depth or infer wet contact.
    /// Default preserves existing IR, generated Source and coverage semantics.</summary>
    public WaterSurfaceFoamCompositing FoamCompositing { get; init; }
    /// <summary>Explicit alternative to the other coverage callbacks, using the same refraction
    /// context as donor surface confidence. Reuses the existing coverage guard/Pass; no new resource.
    /// Null preserves the old graph. Identity requires ReadRefractionDonorIdentity=true.</summary>
    public WaterSurfaceCoverageFromDonor? SurfaceCoverageFromDonor { get; init; }
    /// <summary>Explicitly composite rejected water pixels from the declared same-UV background
    /// instead of the primary surface Color. This covers facing/depth/monotonicity rejection, not
    /// failed numeric contracts; eager guards and structural diagnostics are unchanged.
    /// Use a background View that excludes the authored water objects. False preserves the old graph.
    /// No normal/resource/Pass/History is added and underwater transport is not inferred.</summary>
    public bool CompositeRejectedSurfaceWithBackground { get; init; }
    /// <summary>Optional continuous same-UV fallback optical path in Scene world units, independent of screen donor-depth validity.
    /// The callback executes in the existing Color Compute graph and must return finite [0, maximum] on that same builder.
    /// It changes Beer-Lambert transmission/scattering only; background RGB uses the existing same-UV donor unless FallbackRadiance is also supplied.
    /// Null retains the previous valid-depth distance / maximum-path fallback and its identical graph.</summary>
    public WaterSurfaceFallbackOpticalPath? FallbackOpticalPath { get; init; }
    /// <summary>Opt-in fallback path callback supplied with the current authored shading normal and the exact
    /// normalized, RefractionStrength-blended Snell direction used by the accepted screen ray.
    /// Mutually exclusive with FallbackOpticalPath. Null keeps the existing fallback contract and graph.</summary>
    public WaterSurfaceRefractedFallbackOpticalPath? RefractedFallbackOpticalPath { get; init; }
    /// <summary>Optional author's continuous local ground/medium LinearColor radiance baseline, independent of same-UV depth validity.
    /// It replaces only the fallback background RGB; accepted screen-space donor RGB still uses existing confidence.
    /// Null preserves the existing same-UV background Color and its identical graph.</summary>
    public WaterSurfaceFallbackRadiance? FallbackRadiance { get; init; }
    /// <summary>Optional finite [0,1] multiplier for the existing strict screen-donor confidence.
    /// It receives the same current normalized Snell ray and the authored fallback optical path,
    /// after path authoring. It may reject a donor when the author's reference ray exits the View.
    /// Eager evaluation includes inactive/clear pixels; null retains the previous graph and IR.</summary>
    public WaterSurfaceRefractionDonorConfidence? RefractionDonorConfidence { get; init; }
    /// <summary>Optional additional finite [0,1] multiplier with the current accepted donor's UV,
    /// reconstructed World position and linear View depth. It retains strict depth/ray validity;
    /// numerical context and result are eager even at inactive pixels. Null preserves the old graph.</summary>
    public WaterSurfaceRefractionDonorSurfaceConfidence? RefractionDonorSurfaceConfidence { get; init; }
    /// <summary>Read the water-excluded background's exact current ObjectId at the accepted Depth texel.
    /// Exposes DonorIdentity on the surface-confidence context. Depth and identity share one declared
    /// sampled resource; no image, Pass, Motion table or History is allocated. Requires an authored
    /// Deferred background Identity. False retains the previous Shader graph and bindings.</summary>
    public bool ReadRefractionDonorIdentity { get; init; }
    /// <summary>Explicitly share the authored fallback/accepted Beer-Lambert transmittance and Fresnel terms
    /// in the existing Color graph. Expressions and invalid-value guards remain eager, including inactive
    /// pixels; no resource, Pass or History is added. False preserves the previous IR and generated Source.
    /// This is a structural declaration change requiring candidate Cook, not a per-frame value update.</summary>
    public bool ReuseOpticalTerms { get; init; }
    /// <summary>Use the explicitly supplied backgroundColour at pixels whose main surface depth is clear (depth=1).
    /// This combines Sky/Cloud clear background in the existing water Color pass, including diagnostic mode.
    /// Requires an explicit same-owner LinearColor backgroundColour. False preserves the original graph and output.</summary>
    public bool CompositeClearBackground { get; init; }
    public float RefractionEdgeFadeUv { get; init; } = .02f;
    public float RefractionRayErrorWorldUnits { get; init; } = .2f;
    public float RefractionRayErrorRelative { get; init; } = .015f;
    /// <summary>Opt-in structural diagnostic output on the existing Color pass. None preserves the existing graph.
    /// Inspect this output before tone mapping/Temporal; it is numerical debug colour, not water radiance.</summary>
    public WaterSurfaceDiagnosticView DiagnosticView { get; init; }
    public void Validate()
    {
        if (FallbackOpticalPath is not null && RefractedFallbackOpticalPath is not null)
            throw new RenderContractException("WATER_FALLBACK_PATH_CONFLICT");
        if (FoamCoverage is not null && FoamCoverageWithVisibility is not null)
            throw new RenderContractException("WATER_FOAM_COVERAGE_CONFLICT");
        if ((SurfaceCoverage is not null ? 1 : 0) + (SurfaceCoverageFromPosition is not null ? 1 : 0)
            + (SurfaceCoverageFromFoam is not null ? 1 : 0)
            + (SurfaceCoverageFromDonor is not null ? 1 : 0) > 1)
            throw new RenderContractException("WATER_SURFACE_COVERAGE_CONFLICT");
        if (!Enum.IsDefined(FoamCompositing))
            throw new RenderContractException("WATER_FOAM_COMPOSITING");
        if (FoamCompositing == WaterSurfaceFoamCompositing.IndependentCoverage
            && SurfaceCoverageFromFoam is null && SurfaceCoverageFromDonor is null)
            throw new RenderContractException("WATER_FOAM_INDEPENDENT_COVERAGE_REQUIRED");
        if (!float.IsFinite(RefractionEdgeFadeUv) || RefractionEdgeFadeUv is < .00001f or > .25f
            || !float.IsFinite(RefractionRayErrorWorldUnits) || RefractionRayErrorWorldUnits is < .00001f or > 100
            || !float.IsFinite(RefractionRayErrorRelative) || RefractionRayErrorRelative is < 0 or > 1)
            throw new RenderContractException("WATER_SURFACE_APPEARANCE");
        if (!Enum.IsDefined(DiagnosticView)) throw new RenderContractException("WATER_SURFACE_DIAGNOSTIC_VIEW");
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
    private static ShaderExpr<ShaderFloat3> AppearanceFoamRadiance(RenderShaderBuilder b, WaterSurfaceFoamRadiance callback,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> coverage)
    {
        if (b.Kind != RenderShaderKind.Color) throw new RenderContractException("WATER_SURFACE_FOAM_RADIANCE_STAGE");
        var g = b.Graph;
        // Divide records invalid values monotonically even when visibility or a structural diagnostic
        // excludes the foam contribution. Native call validation retains ownership and LinearColor meaning.
        var result = g.Divide(callback(b, world, normal, coverage), g.Constant(Vector3.One));
        Native(g, "waterAppearanceFoamRadiance", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("radiance", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(" + AppearanceFinite("radiance") + "&&all(radiance>=0.0)&&all(radiance<=65536.0)"
            + "?radiance:float3(" + AppearanceInvalid + "))");
        return g.Divide(g.Call<ShaderFloat3>("waterAppearanceFoamRadiance", null, ShaderValue.From(result)),
            g.Constant(Vector3.One));
    }
    private static (ShaderExpr<ShaderFloat3> Foam, ShaderExpr<ShaderFloat3> Scattering,
        ShaderExpr<ShaderFloat3> Transmission) AppearanceWaterRadiances(RenderShaderBuilder b,
        WaterSurfaceAppearance appearance, ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> normal,
        ShaderExpr<ShaderFloat3> incident, ShaderExpr<ShaderFloat> coverage,
        ShaderExpr<ShaderFloat3> foamDefault, ShaderExpr<ShaderFloat3> scatterDefault)
    {
        if (b.Kind != RenderShaderKind.Color) throw new RenderContractException("WATER_SURFACE_RADIANCE_STAGE");
        var g = b.Graph;
        var foam = appearance.FoamRadiance is { } foamCallback
            ? g.Divide(foamCallback(b, world, normal, coverage), g.Constant(Vector3.One)) : foamDefault;
        var scattering = appearance.ScatteringRadiance is { } scatterCallback
            ? g.Divide(scatterCallback(b, world, normal, incident), g.Constant(Vector3.One)) : scatterDefault;
        var transmission = appearance.TransmissionRadiance is { } transmissionCallback
            ? g.Divide(transmissionCallback(b, world, normal, incident), g.Constant(Vector3.One))
            : g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        // One eager checkpoint checks all selected radiances. In the opt-in path it replaces the
        // foam-only guard, keeping the existing Native budget without weakening any output's contract.
        static string Valid(string v) => AppearanceFinite(v) + "&&all(" + v + ">=0.0)&&all(" + v + "<=65536.0)";
        Native(g, "waterAppearanceRadianceGuard", ShaderValueType.Float, ShaderSemantic.None,
            [new("foam", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("transmission", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(" + Valid("foam") + "&&" + Valid("scatter") + "&&" + Valid("transmission")
            + "?1.0:" + AppearanceInvalid + ")");
        var guard = g.Divide(g.Call<ShaderFloat>("waterAppearanceRadianceGuard", null,
            ShaderValue.From(foam), ShaderValue.From(scattering), ShaderValue.From(transmission)), g.Constant(1f));
        return (g.Scale(foam, guard), g.Scale(scattering, guard), g.Scale(transmission, guard));
    }
    internal static ShaderExpr<ShaderFloat> AppearanceCoverage(RenderShaderBuilder b, WaterSurfaceCoverage callback,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> geometricNormal)
        => AppearanceCoverage(b, callback, world, geometricNormal, null);
    internal static ShaderExpr<ShaderFloat> AppearanceCoverage(RenderShaderBuilder b, WaterSurfaceCoverage callback,
        ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat3> geometricNormal,
        ShaderExpr<ShaderFloat>? minimumFoamCoverage)
    {
        var g = b.Graph; var result = g.Divide(callback(b, world, geometricNormal), g.Constant(1f));
        if (minimumFoamCoverage is { } foam)
        {
            // Replaces this one guard declaration in the independent branch;
            // no additional Native is needed. Insufficient surface coverage is
            // invalid, rather than silently clamping or amplifying the author.
            Native(g, "waterAppearanceCoverage", ShaderValueType.Float, ShaderSemantic.None,
                [new("coverage", ShaderValueType.Float),new("foam", ShaderValueType.Float)],
                "(" + AppearanceFinite("coverage") + "&&" + AppearanceFinite("foam")
                + "&&coverage>=0.0&&coverage<=1.0&&foam>=0.0&&foam<=1.0&&coverage>=foam?coverage:"
                + AppearanceInvalid + ")");
            return g.Divide(g.Call<ShaderFloat>("waterAppearanceCoverage", null,
                ShaderValue.From(result), ShaderValue.From(foam)), g.Constant(1f));
        }
        Native(g, "waterAppearanceCoverage", ShaderValueType.Float, ShaderSemantic.None, [new("coverage", ShaderValueType.Float)],
            "(" + AppearanceFinite("coverage") + "&&coverage>=0.0&&coverage<=1.0?coverage:" + AppearanceInvalid + ")");
        return g.Divide(g.Call<ShaderFloat>("waterAppearanceCoverage", null, ShaderValue.From(result)), g.Constant(1f));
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
        ShaderExpr<ShaderFloat> ior, ShaderExpr<ShaderFloat> convention, ShaderExpr<ShaderFloat3> geometricNormal,
        ShaderExpr<ShaderFloat> waterDepth, out WaterSurfaceRefractionDonorContext donorContext,
        out ShaderExpr<ShaderFloat>? independentDonorCoverage,
        ShaderExpr<ShaderFloat3>? transmissionRadiance = null,
        ShaderExpr<ShaderFloat>? foamMixCoverage = null)
    {
        var g = b.Graph;
        independentDonorCoverage = null;
        var bgDepth = appearance.ReadRefractionDonorIdentity
            ? b.Identity("waterConfidenceDepth", background.Identity
                ?? throw new RenderContractException("WATER_REFRACTION_BACKGROUND_IDENTITY_REQUIRED"))
            : b.Depth("waterConfidenceDepth", background.Depth);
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
        if (appearance.FallbackOpticalPath is { } fallbackPath)
            path = AppearanceFallbackOpticalPath(b, fallbackPath, position.WorldPosition, incident, maximum.Expression);
        else if (appearance.RefractedFallbackOpticalPath is { } refractedFallbackPath)
            path = AppearanceFallbackOpticalPath(b,
                (builder, world, incoming, limit) => refractedFallbackPath(builder, world, incoming, normal, direction, limit),
                position.WorldPosition, incident, maximum.Expression);
        var fallbackColour = g.SampleWhen(backgroundColour, uv, g.Constant(0f), active, g.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
        if (appearance.FallbackRadiance is { } radiance)
            fallbackColour = AppearanceFallbackRadiance(b, radiance, position.WorldPosition, incident);
        if (appearance.RefractionDonorConfidence is { } donorConfidence)
            confidence = g.Multiply(confidence, AppearanceRefractionDonorConfidence(b, donorConfidence,
                position.WorldPosition, direction, path));
        donorContext = new(position.WorldPosition, direction, path, acceptedUv, acceptedTexelUv,
            accepted.WorldPosition, accepted.ViewDepth, acceptedDepth, valid)
        {
            DonorIdentity = appearance.ReadRefractionDonorIdentity
                ? RenderMotionShader.SurfaceIdentity(g, bgDepth, acceptedTexelUv) : null,
            SameUvIdentity = appearance.ReadRefractionDonorIdentity
                ? RenderMotionShader.SurfaceIdentity(g, bgDepth, uv) : null
        };
        if (appearance.RefractionDonorSurfaceConfidence is { } surfaceConfidence)
            confidence = g.Multiply(confidence, AppearanceRefractionDonorSurfaceConfidence(b, surfaceConfidence, donorContext));
        if (appearance is { FoamCompositing: WaterSurfaceFoamCompositing.IndependentCoverage,
                SurfaceCoverageFromDonor: { } donorCoverage })
        {
            // This declaration needs the real donor context, so it is evaluated
            // here exactly once, after all original donor evidence is available.
            // Keep raw foam and context unchanged; return the same guarded s to
            // the outer composite rather than executing the callback again.
            var coverageContext = donorContext;
            var rawFoam = g.Component(signal, 3);
            independentDonorCoverage = AppearanceCoverage(b,
                (builder, _, _) => donorCoverage(builder, coverageContext, rawFoam),
                position.WorldPosition, default, rawFoam);
            if (appearance.DiagnosticView == WaterSurfaceDiagnosticView.None)
            {
                var combined = independentDonorCoverage.Value;
                var denominator = g.Select(g.Less(g.Constant(0f), combined), combined, g.Constant(1f));
                foamMixCoverage = g.Divide(rawFoam, denominator);
            }
        }
        if (!appearance.ReuseOpticalTerms) Native(g, "waterAppearanceOpticalBlend", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("accepted", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("fallback", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("reflection", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("s", ShaderValueType.Float4), new("path", ShaderValueType.Float),
             new("confidence", ShaderValueType.Float), new("a", ShaderValueType.Float3), new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("foam", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("ior", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("weighted", ShaderValueType.Float),
             .. transmissionRadiance is null ? Array.Empty<ShaderNativeParameter>() : [new("transmission", ShaderValueType.Float3, ShaderSemantic.LinearColor)]],
            "float4(lerp(" + (transmissionRadiance is null ? "" : "(")
            + "lerp(fallback.rgb*exp(-min(a*path,float3(80.0)))+scatter*(1.0-exp(-min(a*path,float3(80.0)))),"
            + "accepted.rgb*exp(-min(a*s.z,float3(80.0)))+scatter*(1.0-exp(-min(a*s.z,float3(80.0)))),confidence)"
            + (transmissionRadiance is null ? "" : "+transmission)")
            + "*(1.0-(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0)))"
            + "+reflection.rgb*lerp(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0),1.0,weighted),foam,s.w),1.0)");
        var cosine = g.Call<ShaderFloat>("waterFacing", null, ShaderValue.From(incident), ShaderValue.From(normal));
        if (appearance.DiagnosticView != WaterSurfaceDiagnosticView.None)
        {
            var eligible = All(g, position.Valid, g.Less(waterDepth, g.Constant(1f)), g.Less(waterDepth, fallbackDepth),
                RenderViewShader.DepthIsMonotonic(g, uv));
            return DiagnosticColour(g, appearance.DiagnosticView, eligible, active, incident, geometricNormal,
                confidence, fallbackValid, valid, signal, path, maximum.Expression);
        }
        // Only the ordinary optical mix receives conditional foam. Refraction
        // evidence, path, raw radiance callbacks and diagnostics retain Signal.w.
        var blendSignal = foamMixCoverage is { } conditionalFoam
            ? g.Compose(g.Components<ShaderFloat3>(signal, 0, 1, 2), conditionalFoam) : signal;
        if (appearance.ReuseOpticalTerms)
            return SharedOpticalBlend(b, transmitted, fallbackColour, reflection, blendSignal, path,
                confidence, absorption, scatter, foamColour, ior, cosine, convention, transmissionRadiance);
        return g.Divide(g.Call<ShaderFloat4>("waterAppearanceOpticalBlend", null, [ShaderValue.From(transmitted), ShaderValue.From(fallbackColour), ShaderValue.From(reflection),
            ShaderValue.From(blendSignal), ShaderValue.From(path), ShaderValue.From(confidence), ShaderValue.From(absorption), ShaderValue.From(scatter),
            ShaderValue.From(foamColour), ShaderValue.From(ior), ShaderValue.From(cosine), ShaderValue.From(convention),
            .. transmissionRadiance is { } additional ? new[] { ShaderValue.From(additional) } : Array.Empty<ShaderValue>()]), g.Constant(Vector4.One));
    }
}
