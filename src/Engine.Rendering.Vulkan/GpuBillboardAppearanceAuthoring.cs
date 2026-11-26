using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A normalized lifetime coordinate and an unassociated linear RGB color multiplier.</summary>
public readonly record struct RenderColorCurveKey(float Age, Vector3 Value);

/// <summary>Four immutable linear-color keys. The endpoints are age zero and one; values are in [0,1].
/// The keys become typed Shader IR constants, so owned Shader saving retains the curve without a new schema.</summary>
public sealed record RenderColorCurve4(RenderColorCurveKey P0, RenderColorCurveKey P1,
    RenderColorCurveKey P2, RenderColorCurveKey P3)
{
    public static RenderColorCurve4 Constant(Vector3 value)
        => new(new(0, value), new(1f / 3, value), new(2f / 3, value), new(1, value));

    public void Validate()
    {
        static bool Valid(RenderColorCurveKey p) => float.IsFinite(p.Age)
            && GpuParticleEmitterOptions.Finite(p.Value)
            && p.Value.X is >= 0 and <= 1 && p.Value.Y is >= 0 and <= 1 && p.Value.Z is >= 0 and <= 1;
        if (!Valid(P0) || !Valid(P1) || !Valid(P2) || !Valid(P3)
            || P0.Age != 0 || P3.Age != 1
            || P1.Age - P0.Age < .0001f || P2.Age - P1.Age < .0001f || P3.Age - P2.Age < .0001f)
            throw new RenderContractException("RENDER_COLOR_CURVE_KEYS");
    }
}

/// <summary>Public piecewise-linear color evaluation. All four key times, colors and LinearColor semantics
/// are retained in the existing IR; neither a mutable key array nor a runtime CPU curve lookup is required.</summary>
public static class RenderColorCurveAuthoring
{
    public static ShaderExpr<ShaderFloat3> Evaluate(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> age,
        RenderColorCurve4 curve, ShaderStage stage = ShaderStage.Compute)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(curve);
        curve.Validate();
        if (stage is not (ShaderStage.Compute or ShaderStage.Fragment))
            throw new RenderContractException("RENDER_COLOR_CURVE_STAGE");
        graph.EnsureNative(new("renderColorCurve4", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("age", ShaderValueType.Float), new("times", ShaderValueType.Float4),
             new("first", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("second", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("third", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("fourth", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "age<times.y?lerp(first,second,saturate((age-times.x)/(times.y-times.x))):age<times.z?lerp(second,third,saturate((age-times.y)/(times.z-times.y))):lerp(third,fourth,saturate((age-times.z)/(times.w-times.z)))",
            [stage], ["float32"])
        { Source = new("<RenderColorCurveAuthoring>", Symbol: "Evaluate") });
        return graph.Call<ShaderFloat3>("renderColorCurve4", new("<RenderColorCurveAuthoring>", Symbol: "Evaluate"),
            ShaderValue.From(age), ShaderValue.From(graph.Constant(new Vector4(curve.P0.Age, curve.P1.Age, curve.P2.Age, curve.P3.Age))),
            ShaderValue.From(graph.Constant(curve.P0.Value, ShaderSemantic.LinearColor)),
            ShaderValue.From(graph.Constant(curve.P1.Value, ShaderSemantic.LinearColor)),
            ShaderValue.From(graph.Constant(curve.P2.Value, ShaderSemantic.LinearColor)),
            ShaderValue.From(graph.Constant(curve.P3.Value, ShaderSemantic.LinearColor)));
    }
}

/// <summary>Explicit continuous billboard appearance. RGB is atlas RGB times ColorOverLife times
/// RadianceOverLife times RadianceScale; opacity also retains the geometry's birth/death fade and metre soft fade.
/// Curves are immutable declarations. Changing these values creates a new owned Material candidate.</summary>
public sealed record GpuBillboardAppearanceOptions
{
    public RenderColorCurve4 ColorOverLife { get; init; } = RenderColorCurve4.Constant(Vector3.One);
    public RenderScalarCurve4 OpacityOverLife { get; init; } = new(new(0, 1), new(1f / 3, 1), new(2f / 3, 1), new(1, 1));
    public RenderScalarCurve4 RadianceOverLife { get; init; } = new(new(0, 1), new(1f / 3, 1), new(2f / 3, 1), new(1, 1));
    public float RadianceScale { get; init; } = 1;
    public float Opacity { get; init; } = .35f;
    public float SoftDistanceMetres { get; init; } = .15f;

    public void Validate()
    {
        if (ColorOverLife is null || OpacityOverLife is null || RadianceOverLife is null
            || !float.IsFinite(RadianceScale) || RadianceScale is < 0 or > 64
            || !float.IsFinite(Opacity) || Opacity is < 0 or > 1
            || !float.IsFinite(SoftDistanceMetres) || SoftDistanceMetres is < .00001f or > 1000)
            throw new RenderContractException("GPU_BILLBOARD_APPEARANCE_OPTIONS");
        ColorOverLife.Validate();
        OpacityOverLife.Validate(0, 1);
        RadianceOverLife.Validate(0, 1);
    }
}

/// <summary>Opt-in game-authored lifetime appearance over the public same-owner billboard fields.
/// Existing SpriteMaterial APIs and shader declarations are unchanged. HDR radiance is unassociated here;
/// the explicit Premultiplied Material ABI applies coverage exactly once.</summary>
public static class GpuBillboardAppearanceAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<GpuBillboardAppearanceAuthoring>");
    private static ShaderNativeParameter P(string name, ShaderValueType type, ShaderSemantic semantic = ShaderSemantic.None)
        => new(name, type, semantic);
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Fragment], ["float32"])
        { Source = Source with { Symbol = name } });

    public static RenderShaderDefinition Material(Texture2DAsset atlas, GpuBillboardParticleOptions geometry,
        GpuBillboardAppearanceOptions appearance, RenderStorageBuffer centers, RenderStorageBuffer sortedSlots,
        RenderStorageBuffer? previousShape = null, RenderStorageBuffer? correspondence = null)
        => Material(atlas, geometry, appearance, centers, sortedSlots, previousShape, correspondence, null);

    /// <summary>Opt shaped billboard radiance into fog before opacity is applied.</summary>
    public static RenderShaderDefinition Material(Texture2DAsset atlas, GpuBillboardParticleOptions geometry,
        GpuBillboardAppearanceOptions appearance, RenderStorageBuffer centers, RenderStorageBuffer sortedSlots,
        RenderStorageBuffer? previousShape, RenderStorageBuffer? correspondence, ForwardDepthFogSettings? fog)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(appearance);
        geometry.Validate();
        appearance.Validate();
        if (!geometry.InterpolatedAppearance || atlas is null || atlas.ColorSpace != TextureColorSpace.Data
            || atlas.Width % geometry.AtlasColumns != 0 || atlas.Height % geometry.AtlasRows != 0
            || centers is null || sortedSlots is null || centers.Extent != geometry.Emitter.StateExtent || sortedSlots.Extent != centers.Extent)
            throw new RenderContractException("GPU_BILLBOARD_APPEARANCE_INPUT");
        if (centers.Owner != sortedSlots.Owner
            || previousShape is not null && previousShape.Owner != centers.Owner
            || correspondence is not null && correspondence.Owner != centers.Owner)
            throw new RenderContractException("GPU_BILLBOARD_APPEARANCE_OWNER");
        if (geometry.TemporalAppearance && (previousShape is null || correspondence is null
            || previousShape.Extent != centers.Extent || correspondence.Extent != centers.Extent))
            throw new RenderContractException("GPU_BILLBOARD_APPEARANCE_TEMPORAL_INPUT");

        var builder = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = builder.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var extent = graph.Constant(new Vector2(centers.Extent.Width, centers.Extent.Height));
        ShaderExpr<ShaderFloat2> TexelUv(ShaderExpr<ShaderFloat2> texel)
            => graph.Divide(graph.Add(texel, graph.Constant(new Vector2(.5f))), extent);
        Native(graph, "appearanceRankTexel", ShaderValueType.Float2,
            [P("uv", ShaderValueType.Float2), P("extent", ShaderValueType.Float2)],
            "float2(floor(uv.x*0.5)-extent.x*floor(floor(uv.x*0.5)/extent.x),floor(floor(uv.x*0.5)/extent.x))");
        var order = graph.Sample(builder.Buffer("appearanceOrder", sortedSlots, TextureFilter.Nearest),
            TexelUv(graph.Call<ShaderFloat2>("appearanceRankTexel", Source, ShaderValue.From(uv), ShaderValue.From(extent))), graph.Constant(0f));
        Native(graph, "appearanceSourceTexel", ShaderValueType.Float2,
            [P("order", ShaderValueType.Float4), P("extent", ShaderValueType.Float2)],
            "float2(order.x-extent.x*floor(order.x/extent.x),floor(order.x/extent.x))");
        var sourceTexel = graph.Call<ShaderFloat2>("appearanceSourceTexel", Source, ShaderValue.From(order), ShaderValue.From(extent));
        var data = graph.Sample(builder.Buffer("appearanceCenters", centers, TextureFilter.Nearest), TexelUv(sourceTexel), graph.Constant(0f));
        Native(graph, "appearanceAge", ShaderValueType.Float, [P("data", ShaderValueType.Float4)], "saturate(data.w)");
        var age = graph.Call<ShaderFloat>("appearanceAge", Source, ShaderValue.From(data));
        var layout = graph.Constant(new Vector4(geometry.AtlasColumns, geometry.AtlasRows,
            atlas.Width / geometry.AtlasColumns, atlas.Height / geometry.AtlasRows));
        Native(graph, "appearanceAtlasUv", ShaderValueType.Float2,
            [P("uv", ShaderValueType.Float2), P("data", ShaderValueType.Float4), P("atlas", ShaderValueType.Float4), P("next", ShaderValueType.Float)],
            "(float2(frac(min(floor(saturate(data.w)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x)*atlas.x,floor(min(floor(saturate(data.w)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x))+(saturate(float2(uv.x-floor(uv.x*0.5)*2.0,uv.y))*(atlas.zw-1.0)+0.5)/atlas.zw)/atlas.xy");
        var texture = builder.Texture("appearanceAtlas", atlas);
        ShaderExpr<ShaderFloat4> Frame(float next) => graph.Sample(texture,
            graph.Call<ShaderFloat2>("appearanceAtlasUv", Source, ShaderValue.From(uv), ShaderValue.From(data),
                ShaderValue.From(layout), ShaderValue.From(graph.Constant(next))), graph.Constant(0f));
        var first = Frame(0);
        var second = Frame(1);
        var fade = graph.Constant(new Vector2(geometry.FadeInFraction, geometry.FadeOutFraction));
        Native(graph, "appearanceLifeOpacity", ShaderValueType.Float,
            [P("age", ShaderValueType.Float), P("curve", ShaderValueType.Float), P("opacity", ShaderValueType.Float), P("fade", ShaderValueType.Float2)],
            "curve*opacity*smoothstep(0.0,fade.x,age)*(1.0-smoothstep(1.0-fade.y,1.0,age))");
        ShaderExpr<ShaderFloat> LifeOpacity(ShaderExpr<ShaderFloat> value) => graph.Call<ShaderFloat>("appearanceLifeOpacity", Source,
            ShaderValue.From(value), ShaderValue.From(RenderScalarCurveAuthoring.Evaluate(graph, value, appearance.OpacityOverLife, ShaderStage.Fragment)),
            ShaderValue.From(graph.Constant(appearance.Opacity)), ShaderValue.From(fade));
        ShaderExpr<ShaderFloat3> LifeRadiance(ShaderExpr<ShaderFloat> value) => graph.Scale(
            RenderColorCurveAuthoring.Evaluate(graph, value, appearance.ColorOverLife, ShaderStage.Fragment),
            graph.Multiply(RenderScalarCurveAuthoring.Evaluate(graph, value, appearance.RadianceOverLife, ShaderStage.Fragment), graph.Constant(appearance.RadianceScale)));
        var lifeOpacity = LifeOpacity(age);
        var lifeRadiance = LifeRadiance(age);
        Native(graph, "appearanceCoverage", ShaderValueType.Float,
            [P("first", ShaderValueType.Float4), P("second", ShaderValueType.Float4), P("data", ShaderValueType.Float4),
             P("order", ShaderValueType.Float4), P("atlas", ShaderValueType.Float4), P("opacity", ShaderValueType.Float),
             P("gap", ShaderValueType.Float), P("softness", ShaderValueType.Float)],
            "order.z>0.0?saturate(lerp(first.w,second.w,frac(saturate(data.w)*(atlas.x*atlas.y-1.0))))*opacity*saturate(gap/softness):0.0");
        var alpha = graph.Call<ShaderFloat>("appearanceCoverage", Source, ShaderValue.From(first), ShaderValue.From(second),
            ShaderValue.From(data), ShaderValue.From(order), ShaderValue.From(layout), ShaderValue.From(lifeOpacity),
            ShaderValue.From(builder.MaterialOpaqueRayDistanceGap()), ShaderValue.From(graph.Constant(appearance.SoftDistanceMetres)));
        Native(graph, "appearanceRadiance", ShaderValueType.Float3,
            [P("first", ShaderValueType.Float4), P("second", ShaderValueType.Float4), P("data", ShaderValueType.Float4),
             P("atlas", ShaderValueType.Float4), P("life", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "lerp(first.rgb,second.rgb,frac(saturate(data.w)*(atlas.x*atlas.y-1.0)))*life", ShaderSemantic.LinearColor);
        var color = graph.Call<ShaderFloat3>("appearanceRadiance", Source, ShaderValue.From(first), ShaderValue.From(second),
            ShaderValue.From(data), ShaderValue.From(layout), ShaderValue.From(lifeRadiance));
        var normal = graph.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal);
        if (fog is not null) color = MaterialFragmentFog.Apply(graph, color, fog);
        var surface = new ShaderMaterialSurface(graph.Compose(color, alpha), graph.Constant(0f), graph.Constant(1f), color, normal)
        { LightingRadiance = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        if (!geometry.TemporalAppearance) return builder.BuildPremultipliedSurface("billboardLifeAppearance", surface);

        var oldShape = graph.Sample(builder.Buffer("appearancePreviousShape", previousShape!, TextureFilter.Nearest), TexelUv(sourceTexel), graph.Constant(0f));
        var prior = graph.Sample(builder.Buffer("appearanceCorrespondence", correspondence!, TextureFilter.Nearest), TexelUv(sourceTexel), graph.Constant(0f));
        var previousPoint = GpuBillboardShapeAuthoring.PreviousPoint(builder, uv, oldShape, prior, geometry);
        Native(graph, "appearancePriorValid", ShaderValueType.Bool,
            [P("prior", ShaderValueType.Float4), P("cameraValid", ShaderValueType.Bool)], "prior.x==1.0&&cameraValid");
        var valid = graph.Call<ShaderBool>("appearancePriorValid", Source, ShaderValue.From(prior), ShaderValue.From(builder.MaterialPreviousCameraValid()));
        Native(graph, "appearanceIdentity", ShaderValueType.Float, [P("prior", ShaderValueType.Float4)], "prior.y");
        var identity = graph.Call<ShaderFloat>("appearanceIdentity", Source, ShaderValue.From(prior));
        Native(graph, "appearancePriorAge", ShaderValueType.Float, [P("prior", ShaderValueType.Float4)], "saturate(prior.z)");
        var previousAge = graph.Call<ShaderFloat>("appearancePriorAge", Source, ShaderValue.From(prior));
        var previousOpacity = LifeOpacity(previousAge);
        var previousRadiance = LifeRadiance(previousAge);
        Native(graph, "appearanceReactive", ShaderValueType.Float,
            [P("data", ShaderValueType.Float4), P("prior", ShaderValueType.Float4), P("frames", ShaderValueType.Float),
             P("color", ShaderValueType.Float3, ShaderSemantic.LinearColor), P("oldColor", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             P("opacity", ShaderValueType.Float), P("oldOpacity", ShaderValueType.Float)],
            "prior.x==1.0?saturate(max(abs(data.w-prior.z)*max(1.0,frames-1.0)*2.0,max(abs(opacity-oldOpacity)*2.0,max(max(abs(color.x-oldColor.x),abs(color.y-oldColor.y)),abs(color.z-oldColor.z))*2.0/max(1.0,max(max(max(color.x,color.y),color.z),max(max(oldColor.x,oldColor.y),oldColor.z)))))):1.0");
        var reactive = graph.Call<ShaderFloat>("appearanceReactive", Source, ShaderValue.From(data), ShaderValue.From(prior),
            ShaderValue.From(graph.Constant((float)(geometry.AtlasColumns * geometry.AtlasRows))), ShaderValue.From(lifeRadiance),
            ShaderValue.From(previousRadiance), ShaderValue.From(lifeOpacity), ShaderValue.From(previousOpacity));
        return builder.BuildPremultipliedTemporalSurface("billboardLifeAppearance", surface, new(previousPoint, valid, identity, reactive));
    }
}
