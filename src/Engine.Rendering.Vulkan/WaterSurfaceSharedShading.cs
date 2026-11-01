using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Same-builder water shading declarations. Normal is finite and nonzero WorldNormal;
/// Footprint is a finite world-space filter width in [0, 10000], including reconstructed clear pixels.</summary>
public sealed record ShaderWaterSurfaceShading(ShaderExpr<ShaderFloat3> Normal, ShaderExpr<ShaderFloat> Footprint);

/// <summary>Evaluate water shading once on the Signal Compute builder, using the current same-pixel
/// WorldPosition and geometric unit WorldNormal. Animation clocks remain ordinary declared Uniforms.</summary>
public delegate ShaderWaterSurfaceShading WaterSurfaceShadingFactory(RenderShaderBuilder shader,
    ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> geometricNormal);

/// <summary>Owned, same-frame RGBA32Float water shading: xyz=validated unit WorldNormal, w=world footprint.
/// The water Signal's existing UV sentinel controls visibility; this field is finite at every pixel.
/// Sample at the current View's full-resolution pixel, never at a refracted/reprojected donor or another View.
/// FrameTransient fields remain valid through their declared consumers only; they are not History.</summary>
public sealed partial class WaterSurfaceShadingData
{
    public const float MaximumFootprint = 10000;
    private const string ValidRecord = "all((asuint(v)&2139095040)!=2139095040)"
        + "&&abs(dot(v.xyz,v.xyz)-1.0)<=0.001&&v.w>=0.0&&v.w<=10000.0";

    /// <summary>The numeric second output. It has the Signal's Render extent and selected lifetime.</summary>
    public RenderStorageBuffer Buffer { get; }

    internal WaterSurfaceShadingData(RenderStorageBuffer buffer,RenderAuthoringComposer composer,IRenderScreenOutputs surface,WaterPassResolution reflectionResolution)
    {
        if (buffer.Extent != RenderBufferExtent.Render || buffer.Format != RenderBufferFormat.Rgba32Float)
            throw new RenderContractException("WATER_SHARED_SHADING_LAYOUT");
        Buffer = buffer;this.composer=composer;this.surface=surface;this.reflectionResolution=reflectionResolution;
    }

    /// <summary>Nearest, clamp, mip-zero lookup at the current full-resolution View pixel.
    /// Checks finite/unit-normal/footprint bounds without renormalizing the stored normal.
    /// The caller must use the same View and current pixel UV as the producer. A separate name is required
    /// for another declaration on the same builder; expressions cannot cross builder ownership.</summary>
    public ShaderWaterSurfaceShading Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> uv,
        string name = "waterSharedShading")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("WATER_SHARED_SHADING_SAMPLE_KIND");
        var g = shader.Graph;
        var pixel = RenderViewShader.TexelUv(g, uv);
        var record = g.Sample(shader.Buffer(name, Buffer, TextureFilter.Nearest, TextureAddress.Clamp), pixel, g.Constant(0f));
        g.EnsureNative(new("waterSharedShadingNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("v", ShaderValueType.Float4)],
            "(" + ValidRecord + "?v.xyz:float3(asfloat(2143289344)))", [ShaderStage.Compute], ["float32"])
            { Source = new("<WaterSurfaceShadingData.Sample>", Symbol: "waterSharedShadingNormal") });
        g.EnsureNative(new("waterSharedShadingFootprint", ShaderValueType.Float, ShaderSemantic.None,
            [new("v", ShaderValueType.Float4)],
            "(" + ValidRecord + "?v.w:asfloat(2143289344))", [ShaderStage.Compute], ["float32"])
            { Source = new("<WaterSurfaceShadingData.Sample>", Symbol: "waterSharedShadingFootprint") });
        return new(g.Call<ShaderFloat3>("waterSharedShadingNormal", null, ShaderValue.From(record)),
            g.Call<ShaderFloat>("waterSharedShadingFootprint", null, ShaderValue.From(record)));
    }
}

public static partial class WaterSurfaceAuthoring
{
    /// <summary>Opt into one same-frame shading evaluation shared by optical Signal, authored reflection,
    /// and water Color. The Signal dispatch writes its unchanged RGBA UV/path/foam record and a second
    /// RGBA32Float unit-normal/footprint field, then reflectionFactory declares its consumers before Color.
    /// No Pass or History is added by sharing; one Render-size numeric buffer is added. The factory must
    /// return expressions owned by its supplied builder, finite at opaque and clear pixels as well.
    /// appearance.Normal conflicts with factory. SurfaceCoverage keeps its real geometric-normal input;
    /// SurfaceCoverageFromPosition can omit that Color resource except for GeometricFacing diagnostics.
    /// Previous Build/BuildAuthored overloads keep their IR when new appearance fields are null.
    /// Structural changes require a complete candidate; clock/options changes use existing value APIs.</summary>
    public static WaterSurfaceComposition BuildAuthoredShared(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterSurfaceAppearance appearance,
        WaterSurfaceShadingFactory factory, Func<WaterSurfaceShadingData, RenderColor> reflectionFactory,
        WaterFoamComposition? accumulatedFoam = null, RenderResourceLifetime signalLifetime = RenderResourceLifetime.FrameTransient,
        WaterSurfaceOptions? options = null, RenderColor? backgroundColour = null)
    {
        ArgumentNullException.ThrowIfNull(appearance); ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(reflectionFactory); appearance.Validate();
        if (appearance.Normal is not null) throw new RenderContractException("WATER_SHARED_SHADING_NORMAL_CONFLICT");
        if (appearance.CompositeClearBackground && backgroundColour is null)
            throw new RenderContractException("WATER_CLEAR_BACKGROUND_REQUIRED");
        return BuildCore(composer, surface, background, id, options, null, backgroundColour, accumulatedFoam,
            signalLifetime, appearance, factory, reflectionFactory);
    }

    private static ShaderExpr<ShaderFloat> SharedFootprint(RenderShaderBuilder b, ShaderExpr<ShaderFloat> footprint)
    {
        var g = b.Graph;
        Native(g, "waterSharedFootprint", ShaderValueType.Float, ShaderSemantic.None,
            [new("f", ShaderValueType.Float)],
            "((asuint(f)&2139095040)!=2139095040&&f>=0.0&&f<=10000.0?f:asfloat(2143289344))");
        return g.Call<ShaderFloat>("waterSharedFootprint", null, ShaderValue.From(footprint));
    }

    private static ShaderExpr<ShaderFloat4> SharedShadingRecord(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat> footprint)
    {
        var g = b.Graph;
        Native(g, "waterSharedShadingRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("f", ShaderValueType.Float)], "float4(n,f)");
        return g.Call<ShaderFloat4>("waterSharedShadingRecord", null, ShaderValue.From(normal), ShaderValue.From(footprint));
    }
}
