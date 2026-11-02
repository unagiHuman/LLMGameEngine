using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum WaterReflectionConvention { IncidentRadiance, AlreadyWeighted }

/// <summary>Signal optical-body evaluation. Scoped skips intermediate checks only in the unexecuted body when the water mask is false.</summary>
public enum WaterSignalEvaluation { Eager, Scoped }

/// <summary>Air-side screen refraction, Beer-Lambert colour and instantaneous shallow/slope foam. Distances use Scene world units.</summary>
public sealed partial record WaterSurfaceOptions
{
    /// <summary>Eager preserves the all-pixel contract. Scoped evaluates only the optical Signal body under the water mask; its inactive intermediate, sample, and callback checks are omitted. Inputs, uniforms, mask, shared shading, fallback, selected result, and the executed body remain checked. Changing this option requires rebuilding the composition.</summary>
    public WaterSignalEvaluation SignalEvaluation { get; init; } = WaterSignalEvaluation.Eager;
    public float IndexOfRefraction { get; init; } = 1.333f;
    public float RefractionStrength { get; init; } = 1;
    public float MaximumOpticalPath { get; init; } = 30;
    public Vector3 Absorption { get; init; } = new(.35f, .08f, .035f);
    public Vector3 ScatteringColour { get; init; } = new(.01f, .12f, .18f);
    public float ShoreFoamDepth { get; init; } = .25f;
    public float CrestFoamSlope { get; init; } = .08f;
    public float CrestFoamWidth { get; init; } = .08f;
    public float FoamStrength { get; init; } = .8f;
    public Vector3 FoamColour { get; init; } = new(.8f);
    public Vector3 Up { get; init; } = Vector3.UnitY;
    public WaterReflectionConvention ReflectionConvention { get; init; } = WaterReflectionConvention.IncidentRadiance;
    internal void Validate()
    {
        static bool V(Vector3 v, float maximum) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
            && v.X >= 0 && v.Y >= 0 && v.Z >= 0 && v.X <= maximum && v.Y <= maximum && v.Z <= maximum;
        static bool Range(float v, float min, float max) => float.IsFinite(v) && v >= min && v <= max;
        if (!Range(IndexOfRefraction, 1, 2.5f) || !Range(RefractionStrength, 0, 1) || !Range(MaximumOpticalPath, .001f, 10000)
            || !V(Absorption, 100) || !V(ScatteringColour, 65536) || !V(FoamColour, 65536)
            || !Range(ShoreFoamDepth, .0001f, 1000) || !Range(CrestFoamSlope, 0, 1) || !Range(CrestFoamWidth, .0001f, 1)
            || !Range(FoamStrength, 0, 1) || !Enum.IsDefined(ReflectionConvention) || !Enum.IsDefined(SignalEvaluation) || !ValidResolution()
            || !float.IsFinite(Up.LengthSquared()) || MathF.Abs(Up.LengthSquared() - 1) > .0001f)
            throw new RenderContractException("WATER_SURFACE_OPTIONS");
    }
}

public sealed class WaterSurfaceComposition
{
    public RenderColor Color { get; }
    /// <summary>RGBA=(accepted/fallback UV.xy, optical path, foam). UV=(-1,-1) means no air-side water at this texel.</summary>
    public RenderStorageBuffer Signal { get; }
    public string SignalPassId { get; }
    public string CompositePassId { get; }
    public RenderShaderDefinition SignalShader { get; }
    public RenderShaderDefinition CompositeShader { get; }
    private readonly Func<WaterSurfaceOptions, RenderShaderDefinition> signalValues, compositeValues; private readonly WaterSurfaceOptions structuralOptions;
    internal WaterSurfaceComposition(RenderColor color, RenderStorageBuffer signal, string signalId, string compositeId,
        RenderShaderDefinition signalShader, RenderShaderDefinition compositeShader,
        Func<WaterSurfaceOptions, RenderShaderDefinition> signalValues, Func<WaterSurfaceOptions, RenderShaderDefinition> compositeValues, WaterSurfaceOptions structuralOptions)
    { Color = color; Signal = signal; SignalPassId = signalId; CompositePassId = compositeId; SignalShader = signalShader;
        CompositeShader = compositeShader; this.signalValues = signalValues; this.compositeValues = compositeValues; this.structuralOptions=structuralOptions; }
    /// <summary>Update both definitions before the next Draw. This creates no IR/Cook/native resource; it is not an atomic two-pass setter.</summary>
    public (RenderShaderDefinition Signal, RenderShaderDefinition Composite) WithOptions(WaterSurfaceOptions options)
    { options.Validate(); if(options.SignalEvaluation != structuralOptions.SignalEvaluation) throw new RenderContractException("WATER_SIGNAL_EVALUATION_REQUIRES_REBUILD"); if(options.SignalResolution!=structuralOptions.SignalResolution || options.ColourResolution!=structuralOptions.ColourResolution || options.ReflectionResolution!=structuralOptions.ReflectionResolution) throw new RenderContractException("WATER_RESOLUTION_REQUIRES_REBUILD"); return (signalValues(options), compositeValues(options)); }
}

/// <summary>Water is an ordinary public numeric Compute plus Color Pass. The background layer must exclude exactly the water objects.</summary>
public static partial class WaterSurfaceAuthoring
{
    public static WaterSurfaceComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterSurfaceOptions? options = null,
        RenderColor? reflection = null, RenderColor? backgroundColour = null)
        => BuildCore(composer, surface, background, id, options, reflection, backgroundColour, null, RenderResourceLifetime.Retained);

    /// <summary>Explicit intermediate lifetime. FrameTransient permits reuse after the water Color composite's final read.
    /// The legacy overload retains its binary signature and Retained declaration.</summary>
    public static WaterSurfaceComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, RenderResourceLifetime signalLifetime, WaterSurfaceOptions? options = null,
        RenderColor? reflection = null, RenderColor? backgroundColour = null)
        => BuildCore(composer, surface, background, id, options, reflection, backgroundColour, null, signalLifetime);

    /// <summary>Union the existing instantaneous shore/crest foam with an explicitly anchored accumulated world field.</summary>
    public static WaterSurfaceComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterFoamComposition accumulatedFoam,
        WaterSurfaceOptions? options = null, RenderColor? reflection = null, RenderColor? backgroundColour = null)
        => Build(composer, surface, background, id, accumulatedFoam, RenderResourceLifetime.Retained, options, reflection, backgroundColour);

    /// <summary>Accumulated world foam with an explicitly selected transient or retained optical signal.</summary>
    public static WaterSurfaceComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterFoamComposition accumulatedFoam, RenderResourceLifetime signalLifetime,
        WaterSurfaceOptions? options = null, RenderColor? reflection = null, RenderColor? backgroundColour = null)
    {
        ArgumentNullException.ThrowIfNull(accumulatedFoam);
        return BuildCore(composer, surface, background, id, options, reflection, backgroundColour, accumulatedFoam, signalLifetime);
    }

    /// <summary>Opt into authored shading normals/foam and confidence-weighted air-side refraction.
    /// Callbacks are pure declarations, evaluated on separate Signal and Color builders. They must own their
    /// expressions on the supplied builder; structural changes require a complete candidate.</summary>
    public static WaterSurfaceComposition BuildAuthored(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterSurfaceAppearance appearance,
        WaterFoamComposition? accumulatedFoam = null, RenderResourceLifetime signalLifetime = RenderResourceLifetime.Retained,
        WaterSurfaceOptions? options = null, RenderColor? reflection = null, RenderColor? backgroundColour = null)
    {
        ArgumentNullException.ThrowIfNull(appearance); appearance.Validate();
        if(appearance.CompositeClearBackground&&backgroundColour is null)
            throw new RenderContractException("WATER_CLEAR_BACKGROUND_REQUIRED");
        return BuildCore(composer, surface, background, id, options, reflection, backgroundColour, accumulatedFoam, signalLifetime, appearance);
    }

    private static WaterSurfaceComposition BuildCore(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderDeferredLayerOutputs background, string id, WaterSurfaceOptions? options,
        RenderColor? reflection, RenderColor? backgroundColour, WaterFoamComposition? accumulatedFoam, RenderResourceLifetime signalLifetime,
        WaterSurfaceAppearance? appearance = null, WaterSurfaceShadingFactory? shadingFactory = null,
        Func<WaterSurfaceShadingData, RenderColor>? reflectionFactory = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(surface); ArgumentNullException.ThrowIfNull(background);
        options ??= new(); options.Validate();
        if (options.SignalEvaluation == WaterSignalEvaluation.Scoped && (RenderBuildConfiguration.UseScopedWaterSignalShadingDomain || RenderBuildConfiguration.UseScopedWaterColourDomain))
            throw new RenderContractException("WATER_SIGNAL_SCOPE_INCOMPATIBLE_TARGET_POLICY");
        RenderCompositionDeclaration.Id(id); if (options.ReflectionResolution == WaterPassResolution.Half && reflectionFactory is null) throw new RenderContractException("WATER_LOW_RESOLUTION_REFLECTION_FACTORY_REQUIRED");
        if (!Enum.IsDefined(signalLifetime)) throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
        if (id.Length > 40) throw new RenderContractException("WATER_SURFACE_ID");
        if (background.Selection.Mode != RenderSceneSelectionMode.Exclude || background.Selection.ObjectIds.Count == 0)
            throw new RenderContractException("WATER_BACKGROUND_EXCLUSION_REQUIRED");
        if (appearance?.ReadRefractionDonorIdentity == true)
        {
            var identity = background.Identity;
            if (identity.Owner != composer.Resources || identity.DepthResourceId != background.Depth.ResourceId)
                throw new RenderContractException("WATER_REFRACTION_BACKGROUND_IDENTITY_MISMATCH");
        }
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, id + "-signal"); var g = b.Graph; SignalMath(g);
        var uv = g.Input<ShaderFloat2>("uv"); var primary = b.Depth("waterDepth", surface.Depth);
        b.ConfigureWaterPixel(uv,options.SignalResolution == WaterPassResolution.Full);
        var opaque = b.Depth("opaqueDepth", background.Depth); var normals = b.Normal("waterNormal", surface.Normal);
        var ior = b.Uniform("waterIor", options.IndexOfRefraction); var strength = b.Uniform("waterRefraction", options.RefractionStrength);
        var maximum = b.Uniform("waterMaximumPath", options.MaximumOpticalPath);
        var foam = b.Uniform("waterFoam", new Vector4(options.ShoreFoamDepth, options.CrestFoamSlope, options.CrestFoamWidth, options.FoamStrength));
        var up = b.Uniform("waterUp", options.Up);
        var depth = g.SampleDepth(primary, uv); var bgDepth = g.SampleDepth(opaque, uv);
        var normal = g.Call<ShaderFloat3>("waterUnitNormal", null, ShaderValue.From(g.SampleNormal(normals, uv)));
        var geometricNormal = normal;
        var water = RenderViewShader.Reconstruct(g, uv, depth); var bottom = RenderViewShader.Reconstruct(g, uv, bgDepth);
        var appearanceBase = appearance is null ? normal : g.Select(All(g, water.Valid, g.Less(depth, g.Constant(1f))),
            normal, g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        ShaderExpr<ShaderFloat>? sharedFootprint = null;
        ShaderExpr<ShaderFloat4>? scopedSharedRecord = null;
        bool scopedSignalShading = RenderBuildConfiguration.UseScopedWaterSignalShadingDomain
            && (appearance?.DiagnosticView is null or WaterSurfaceDiagnosticView.None);
        if (scopedSignalShading && shadingFactory is not null)
        {
            // This conservative domain includes front water even when it is back-facing or
            // fails the stricter optical mask. Reflection may still consume its shared data.
            // Outside it v4 owns a finite UnitY/zero-footprint record; it does not promise
            // the legacy authored callback values or callback-internal validity there.
            var shadingDomain = All(g, water.Valid, g.Less(depth, g.Constant(1f)), g.Less(depth, bgDepth));
            scopedSharedRecord = g.When(shadingDomain, g.Constant(new Vector4(0, 1, 0, 0)), () =>
            {
                var shading = shadingFactory(b, water.WorldPosition, appearanceBase)
                    ?? throw new RenderContractException("WATER_SHARED_SHADING_FACTORY");
                if (shading.Normal.Semantic != ShaderSemantic.WorldNormal || shading.Footprint.Semantic != ShaderSemantic.None)
                    throw new RenderContractException("WATER_SHARED_SHADING_SEMANTIC");
                var checkedNormal = AppearanceNormal(b, (_, _, _) => shading.Normal, water.WorldPosition, appearanceBase);
                var checkedFootprint = SharedFootprint(b, shading.Footprint);
                return SharedShadingRecord(b, checkedNormal, checkedFootprint);
            });
            // Only the returned record leaves When. Neither a callback-local expression nor
            // a second callback evaluation can escape its scope. Recover the known normal
            // payload's WorldNormal tag with an identity multiply; do not renormalize it or
            // spend Native-function slots on record readers. The executed checks remain.
            normal = g.Multiply(g.Constant(Vector3.One, ShaderSemantic.WorldNormal),
                g.Components<ShaderFloat3>(scopedSharedRecord.Value, 0, 1, 2));
            sharedFootprint = g.Component(scopedSharedRecord.Value, 3);
        }
        else if (shadingFactory is not null)
        {
            var shading = shadingFactory(b, water.WorldPosition, appearanceBase)
                ?? throw new RenderContractException("WATER_SHARED_SHADING_FACTORY");
            if (shading.Normal.Semantic != ShaderSemantic.WorldNormal || shading.Footprint.Semantic != ShaderSemantic.None)
                throw new RenderContractException("WATER_SHARED_SHADING_SEMANTIC");
            normal = AppearanceNormal(b, (_, _, _) => shading.Normal, water.WorldPosition, appearanceBase);
            sharedFootprint = SharedFootprint(b, shading.Footprint);
        }
        else if (appearance?.Normal is { } authoredNormal)
        {
            if (scopedSignalShading)
            {
                var shadingDomain = All(g, water.Valid, g.Less(depth, g.Constant(1f)), g.Less(depth, bgDepth));
                normal = g.When(shadingDomain, g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal),
                    () => AppearanceNormal(b, authoredNormal, water.WorldPosition, appearanceBase));
            }
            else normal = AppearanceNormal(b, authoredNormal, water.WorldPosition, appearanceBase);
        }
#line 137
        var incident = RenderViewShader.IncidentDirection(g, water.WorldPosition);
        var mask = All(g, water.Valid, g.Less(depth, g.Constant(1f)), g.Less(depth, bgDepth),
            g.Less(g.Constant(0f), g.Call<ShaderFloat>("waterFacing", null, ShaderValue.From(incident), ShaderValue.From(geometricNormal))), RenderViewShader.DepthIsMonotonic(g, uv));
        if (appearance?.SurfaceVisibility is { } visibility)
        {
            if (b.Kind != RenderShaderKind.Compute)
                throw new RenderContractException("WATER_SURFACE_VISIBILITY_COMPUTE_REQUIRED");
            // Preserve every original rejection. Callback true cannot activate
            // water; the same final mask reaches refraction and visible foam.
            mask = All(g, mask, visibility(b, water.WorldPosition, mask));
        }
        ShaderExpr<ShaderFloat4> BuildOpticalRecord()
        {
        var bgValid = All(g, bottom.Valid, g.Less(bgDepth, g.Constant(1f)), g.Less(depth, bgDepth));
        var direction = g.Call<ShaderFloat3>("waterSnell", null, ShaderValue.From(incident), ShaderValue.From(normal), ShaderValue.From(ior.Expression));
        direction = g.Call<ShaderFloat3>("waterDirectionBlend", null, ShaderValue.From(incident), ShaderValue.From(direction), ShaderValue.From(strength.Expression));
        var optical = g.Select(bgValid, g.Call<ShaderFloat>("waterPath", null, ShaderValue.From(water.WorldPosition), ShaderValue.From(bottom.WorldPosition), ShaderValue.From(maximum.Expression)), maximum.Expression);
        var acceptedUv = uv; var acceptedBottom = bottom.WorldPosition; var acceptedValid = bgValid;
        if (appearance is not null) optical = g.Select(bgValid, ProjectedRayDistance(g, water.WorldPosition, bottom.WorldPosition, direction, maximum.Expression), maximum.Expression);
        // Three bounded projected depth corrections; failures keep the explicit unrefracted background.
        for (int step = 0; step < 3; step++)
        {
            var point = g.Call<ShaderFloat3>("waterPoint", null, ShaderValue.From(water.WorldPosition), ShaderValue.From(direction), ShaderValue.From(optical));
            var projected = RenderViewShader.Project(g, point); var enable = All(g, mask, bgValid, projected.Valid);
            var targetUv = RenderViewShader.TexelUv(g, projected.Uv);
            var targetDepth = g.SampleDepthWhen(opaque, targetUv, enable, g.Constant(1f));
            var targetFront = g.SampleDepthWhen(primary, targetUv, enable, g.Constant(1f));
            var target = RenderViewShader.Reconstruct(g, targetUv, targetDepth);
            var valid = All(g, enable, target.Valid, g.Less(targetDepth, g.Constant(1f)), g.Less(targetFront, targetDepth),
                g.Less(water.ViewDepth, target.ViewDepth), RenderViewShader.DepthIsMonotonic(g, targetUv));
            acceptedUv = g.Select(valid, projected.Uv, acceptedUv);
            acceptedBottom = g.Select(valid, target.WorldPosition, acceptedBottom);
            acceptedValid = g.Select(valid, g.Constant(true), acceptedValid);
            var nextDistance = appearance is null
                ? g.Call<ShaderFloat>("waterPath", null, ShaderValue.From(water.WorldPosition), ShaderValue.From(target.WorldPosition), ShaderValue.From(maximum.Expression))
                : ProjectedRayDistance(g, water.WorldPosition, target.WorldPosition, direction, maximum.Expression);
            optical = g.Select(valid, nextDistance, optical);
        }
        if (appearance is not null) optical = g.Select(acceptedValid, g.Call<ShaderFloat>("waterPath", null,
            ShaderValue.From(water.WorldPosition), ShaderValue.From(acceptedBottom), ShaderValue.From(maximum.Expression)), maximum.Expression);
        var coverage = g.Call<ShaderFloat>("waterFoamCoverage", null, ShaderValue.From(water.WorldPosition), ShaderValue.From(acceptedBottom), ShaderValue.From(normal), ShaderValue.From(up.Expression), ShaderValue.From(foam.Expression),
            ShaderValue.From(g.Select(acceptedValid, g.Constant(1f), g.Constant(0f))));
        if (accumulatedFoam is not null)
        {
            if (accumulatedFoam.Field.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
            var accumulated = accumulatedFoam.Sample(b, water.WorldPosition);
            Native(g, "waterFoamUnion", ShaderValueType.Float, ShaderSemantic.None,
                [new("instantaneous", ShaderValueType.Float), new("accumulated", ShaderValueType.Float)],
                "1.0-(1.0-instantaneous)*(1.0-accumulated)");
            coverage = g.Call<ShaderFloat>("waterFoamUnion", null, ShaderValue.From(coverage), ShaderValue.From(accumulated));
        }
        if (appearance?.FoamCoverage is { } authoredFoam) coverage = AppearanceFoam(b, authoredFoam, water.WorldPosition, appearanceBase, coverage);
        else if (appearance?.FoamCoverageWithVisibility is { } visibleFoam)
            coverage = AppearanceFoam(b, (builder, point, n, f) => visibleFoam(builder, point, n, f, mask),
                water.WorldPosition, appearanceBase, coverage);
        return g.Call<ShaderFloat4>("waterSignal", null, ShaderValue.From(acceptedUv), ShaderValue.From(optical), ShaderValue.From(coverage));
        }
        ShaderExpr<ShaderFloat4> opticalRecord;
        if (options.SignalEvaluation == WaterSignalEvaluation.Scoped || RenderBuildConfiguration.UseScopedComputeDomains)
        {
            // Explicit target authoring policy: the optical body is meaningful only on
            // air-side water. Mask/View and every Input/Uniform remain eager; v4 owns
            // the separate shading domain. This uses When, never changes Select.
            opticalRecord = g.When(mask, g.Constant(new Vector4(-1, -1, 0, 0)), BuildOpticalRecord);
        }
        else
        {
            // Preserve the legacy node construction order and eager error behavior.
            var record = BuildOpticalRecord();
            opticalRecord = g.Select(mask, record, g.Constant(new Vector4(-1, -1, 0, 0)));
        }
        string signalId = id + "-signal", compositeId = id + "-colour";
        bool halfSignal = options.SignalResolution == WaterPassResolution.Half;
        var buffer = composer.Resources.StorageBuffer(halfSignal ? signalId + "-half" : signalId,
            halfSignal ? RenderBufferExtent.RenderLevel(1) : RenderBufferExtent.Render, lifetime: signalLifetime);
        RenderShaderDefinition signalShader;
        WaterSurfaceShadingData? sharedShading = null;
        if (sharedFootprint is { } footprint)
        {
            var shadingBuffer = composer.Resources.StorageBuffer(id + (halfSignal ? "-shading-half" : "-shading"),
                halfSignal ? RenderBufferExtent.RenderLevel(1) : RenderBufferExtent.Render, lifetime: signalLifetime);
            signalShader = b.BuildComputePair("waterSignalMain", new("optical", opticalRecord),
                new("shading", scopedSharedRecord ?? SharedShadingRecord(b, normal, footprint)));
            composer.ComputePair(signalId, signalShader, new("optical", buffer), new("shading", shadingBuffer));
            if (halfSignal)
            {
                var reconstructed=ReconstructSignal(composer,surface,id,buffer,shadingBuffer,signalLifetime);
                buffer=reconstructed.Signal;shadingBuffer=reconstructed.Shading!;
            }
            sharedShading = new(shadingBuffer,composer,surface,options.ReflectionResolution);
            reflection = reflectionFactory!(sharedShading) ?? throw new RenderContractException("WATER_SHARED_REFLECTION_REQUIRED");
            if (reflection.Owner != composer.Resources) throw new RenderContractException("COLOR_PLAN_OWNER");
            if(options.ReflectionResolution==WaterPassResolution.Half && !sharedShading.HasDeclaredReflection(reflection))
                throw new RenderContractException("WATER_LOW_RESOLUTION_REFLECTION_DECLARATION_REQUIRED");
        }
        else
        {
            signalShader = b.Build("waterSignalMain", opticalRecord);
            composer.Compute(signalId, buffer, signalShader);
            if (halfSignal) buffer=ReconstructSignal(composer,surface,id,buffer,null,signalLifetime).Signal;
        }

#line 220
        bool authoredFoamRadiance = appearance?.FoamRadiance is not null;
        bool authoredWaterRadiance = appearance?.ScatteringRadiance is not null || appearance?.TransmissionRadiance is not null;
        bool halfColour=options.ColourResolution==WaterPassResolution.Half;
#line 222
        var c = composer.CreateShaderBuilder(halfColour?RenderShaderKind.Compute:RenderShaderKind.Color, id + "-colour"); var h = c.Graph; ColourMath(h, includeOpticalColour: !authoredFoamRadiance && !authoredWaterRadiance);
        var pixelUv = h.Input<ShaderFloat2>("uv"); var input = halfColour ? h.Sample(c.Color("waterLowInput",surface.Color,TextureFilter.Nearest),pixelUv,h.Constant(0f)) : h.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        c.ConfigureWaterPixel(pixelUv,!halfColour);
        var signalSample = c.Buffer("waterSignal", buffer, TextureFilter.Nearest);
        var backgroundSample = c.Color("waterBackground", backgroundColour ?? background.Color, TextureFilter.Linear);
        var reflectionSample = reflection is null ? null : c.Color("waterReflection", reflection, TextureFilter.Nearest);
        var mainDepth = c.Depth("waterDepth", surface.Depth);
        bool needsGeometricColourNormal = sharedShading is null || appearance?.SurfaceCoverage is not null
            || appearance?.DiagnosticView == WaterSurfaceDiagnosticView.GeometricFacing;
        var mainNormal = needsGeometricColourNormal ? c.Normal("waterNormal", surface.Normal) : null;
        var absorption = c.Uniform("waterAbsorption", options.Absorption); var scattering = c.Uniform("waterScattering", options.ScatteringColour, ShaderSemantic.LinearColor);
        var colourIor = c.Uniform("waterIor", options.IndexOfRefraction); var foamColour = c.Uniform("waterFoamColour", options.FoamColour, ShaderSemantic.LinearColor);
        var convention = c.Uniform("waterReflectionWeighted", options.ReflectionConvention == WaterReflectionConvention.AlreadyWeighted ? 1f : 0f);
        var signal = h.Sample(signalSample, pixelUv, h.Constant(0f)); var refractedUv = h.Call<ShaderFloat2>("waterSignalUv", null, ShaderValue.From(signal));
        var active = h.Less(h.Constant(-.5f), h.Call<ShaderFloat>("waterSignalX", null, ShaderValue.From(signal)));
        var transmitted = h.SampleWhen(backgroundSample, refractedUv, h.Constant(0f), active, h.Constant(Vector4.Zero, ShaderSemantic.LinearColor));
        var reflected = reflectionSample is null ? input : h.Sample(reflectionSample, pixelUv, h.Constant(0f));
        var position = RenderViewShader.Reconstruct(h, pixelUv, h.SampleDepth(mainDepth, pixelUv));
        var unitNormal = mainNormal is not null
            ? h.Call<ShaderFloat3>("waterUnitNormal", null, ShaderValue.From(h.SampleNormal(mainNormal, pixelUv))) : default;
        // Other diagnostic variants do not observe this argument. This finite placeholder is never
        // passed to a geometric-normal appearance callback; those explicitly retain the real resource.
        var geometricColourNormal = needsGeometricColourNormal ? unitNormal
            : h.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal);
        if (sharedShading is not null) unitNormal = sharedShading.Sample(c, pixelUv).Normal;
        else if (appearance?.Normal is { } colourNormal) unitNormal = AppearanceNormal(c, colourNormal, position.WorldPosition,
            h.Select(active, unitNormal, h.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal)));
        ShaderExpr<ShaderFloat4> composite;
        if (RenderBuildConfiguration.UseScopedWaterColourDomain && appearance?.DiagnosticView is null or WaterSurfaceDiagnosticView.None)
        {
            composite = ScopedWaterColour(c, appearance, surface, background, options,
                pixelUv, input, signal, refractedUv, active, transmitted, reflected, position, unitNormal,
                geometricColourNormal, backgroundSample, mainDepth, absorption.Expression, scattering.Expression,
                colourIor.Expression, foamColour.Expression, convention.Expression);
        }
        else
        {
            // Keep legacy/v1 declarations and diagnostic evaluation, including their original source spans.
#line 248
        var foamRadiance = foamColour.Expression;
        var scatteringRadiance = scattering.Expression;
        ShaderExpr<ShaderFloat3>? transmissionRadiance = null;
        if (authoredWaterRadiance)
        {
            var radiances = AppearanceWaterRadiances(c, appearance!, position.WorldPosition, unitNormal,
                RenderViewShader.IncidentDirection(h, position.WorldPosition), h.Component(signal, 3),
                foamRadiance, scatteringRadiance);
            foamRadiance = radiances.Foam; scatteringRadiance = radiances.Scattering;
            transmissionRadiance = radiances.Transmission;
        }
        else if (appearance?.FoamRadiance is { } authoredRadiance)
            foamRadiance = AppearanceFoamRadiance(c, authoredRadiance, position.WorldPosition, unitNormal, h.Component(signal, 3));
        ShaderExpr<ShaderFloat>? independentSurfaceCoverage = null;
        ShaderExpr<ShaderFloat>? conditionalFoamCoverage = null;
        if (appearance is { FoamCompositing: WaterSurfaceFoamCompositing.IndependentCoverage,
                SurfaceCoverageFromFoam: { } independentFoamCoverage })
        {
            var rawFoam = h.Component(signal, 3);
            // Evaluate the author once, retain the eager finite/range/s>=f guard,
            // and reuse this exact combined coverage at the outer composite.
            independentSurfaceCoverage = AppearanceCoverage(c,
                (builder, world, _) => independentFoamCoverage(builder, world, rawFoam),
                position.WorldPosition, default, rawFoam);
            if (appearance.DiagnosticView == WaterSurfaceDiagnosticView.None)
            {
                var combined = independentSurfaceCoverage.Value;
                // s=0 is valid only when f=0. A selected 1 denominator is finite
                // even with eager evaluation; every positive s uses exact f/s.
                var denominator = h.Select(h.Less(h.Constant(0f), combined), combined, h.Constant(1f));
                conditionalFoamCoverage = h.Divide(rawFoam, denominator);
            }
        }
        ShaderExpr<ShaderFloat4> colour = default;
        // AuthoredRefraction always supplies the final colour for the opt-in callback. Omit only its
        // unused legacy colour declaration/expression to keep the radiance guard within the Native budget.
        // The null path retains the original declaration and node order exactly.
        if (!authoredFoamRadiance && !authoredWaterRadiance)
        {
            var cos = h.Call<ShaderFloat>("waterFacing", null, ShaderValue.From(RenderViewShader.IncidentDirection(h, position.WorldPosition)), ShaderValue.From(unitNormal));
            colour = h.Call<ShaderFloat4>("waterOpticalColour", null, ShaderValue.From(transmitted), ShaderValue.From(reflected), ShaderValue.From(signal), ShaderValue.From(absorption.Expression),
                ShaderValue.From(scattering.Expression), ShaderValue.From(foamColour.Expression), ShaderValue.From(colourIor.Expression), ShaderValue.From(cos), ShaderValue.From(convention.Expression));
        }
        WaterSurfaceRefractionDonorContext? colourDonor = null;
        ShaderExpr<ShaderFloat>? independentDonorCoverage = null;
        if (appearance is not null) colour = AuthoredRefraction(c, appearance, surface, background, pixelUv, refractedUv,
            active, position, unitNormal, signal, transmitted, reflected, backgroundSample, options,
            absorption.Expression, scatteringRadiance, foamRadiance, colourIor.Expression, convention.Expression,
            geometricColourNormal, appearance.DiagnosticView == WaterSurfaceDiagnosticView.None ? default : h.SampleDepth(mainDepth, pixelUv), out colourDonor,
            out independentDonorCoverage, transmissionRadiance,
            conditionalFoamCoverage);
        var inactiveColour = appearance is { CompositeRejectedSurfaceWithBackground: true, DiagnosticView: WaterSurfaceDiagnosticView.None }
            ? h.Sample(backgroundSample, pixelUv, h.Constant(0f)) : input;
        composite=appearance is { DiagnosticView: not WaterSurfaceDiagnosticView.None }
            ?colour:h.Select(active,colour,inactiveColour);
        if(appearance?.SurfaceCoverage is {} surfaceCoverage)
        {
            // Keep the callback's finite/range guard in every candidate, even when visibility or diagnostics hide it.
            var surfaceCoverageValue=AppearanceCoverage(c,surfaceCoverage,position.WorldPosition,geometricColourNormal);
            if(appearance.DiagnosticView==WaterSurfaceDiagnosticView.None)
                composite=h.Select(active,h.Lerp(h.Sample(backgroundSample,pixelUv,h.Constant(0f)),colour,surfaceCoverageValue),composite);
        }
        else if (appearance?.SurfaceCoverageFromPosition is { } positionCoverage)
        {
            var surfaceCoverageValue = AppearanceCoverage(c, (builder, world, _) => positionCoverage(builder, world),
                position.WorldPosition, default);
            if (appearance.DiagnosticView == WaterSurfaceDiagnosticView.None)
                composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, surfaceCoverageValue), composite);
        }
        else if (appearance?.SurfaceCoverageFromFoam is { } foamCoverage)
        {
            var surfaceCoverageValue = independentSurfaceCoverage ?? AppearanceCoverage(c,
                (builder, world, _) => foamCoverage(builder, world, h.Component(signal, 3)), position.WorldPosition, default);
            if (appearance.DiagnosticView == WaterSurfaceDiagnosticView.None)
                composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, surfaceCoverageValue), composite);
        }
        else if (appearance?.SurfaceCoverageFromDonor is { } donorCoverage)
        {
            var donor = colourDonor ?? throw new RenderContractException("WATER_REFRACTION_CONTEXT_REQUIRED");
            var surfaceCoverageValue = independentDonorCoverage ?? AppearanceCoverage(c,
                (builder, _, _) => donorCoverage(builder, donor, h.Component(signal, 3)), position.WorldPosition, default);
            if (appearance.DiagnosticView == WaterSurfaceDiagnosticView.None)
                composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, surfaceCoverageValue), composite);
        }
        if(appearance?.CompositeClearBackground==true)
            composite=h.Select(h.Less(h.SampleDepth(mainDepth,pixelUv),h.Constant(1f)),composite,
                h.Sample(backgroundSample,pixelUv,h.Constant(0f)));
        }
#line 303
        var compositeShader = c.Build("waterCompositeMain",halfColour?WaterSurfaceReconstruction.NumericColour(c,composite):composite);
        RenderColor output;
        if(halfColour)
        {
            var low=composer.Resources.StorageBuffer(id+"-colour-half",RenderBufferExtent.RenderLevel(1),lifetime:RenderResourceLifetime.FrameTransient);
            composer.Compute(compositeId,low,compositeShader);
            output=WaterSurfaceReconstruction.Colour(composer,surface,surface.Color,low,id+"-colour-reconstruct",
                appearance?.CompositeClearBackground==true||appearance?.CompositeRejectedSurfaceWithBackground==true?backgroundColour??background.Color:null,
                signal:buffer,rejectedBackground:appearance?.CompositeRejectedSurfaceWithBackground==true);
        }
        else output = composer.Color(compositeId, surface.Color, compositeShader);
        return new(output, buffer, signalId, compositeId, signalShader, compositeShader,
            next => signalShader.WithParameter(ior, next.IndexOfRefraction).WithParameter(strength, next.RefractionStrength)
                .WithParameter(maximum, next.MaximumOpticalPath).WithParameter(foam, new Vector4(next.ShoreFoamDepth, next.CrestFoamSlope, next.CrestFoamWidth, next.FoamStrength)).WithParameter(up, next.Up),
            next =>
            {
                var values = compositeShader.WithParameter(absorption, next.Absorption).WithParameter(scattering, next.ScatteringColour)
                    .WithParameter(colourIor, next.IndexOfRefraction).WithParameter(foamColour, next.FoamColour)
                    .WithParameter(convention, next.ReflectionConvention == WaterReflectionConvention.AlreadyWeighted ? 1f : 0f);
                if (appearance is not null) values = values
                    .WithParameter(c.RequireParameter<ShaderFloat>("waterConfidenceRefraction"), next.RefractionStrength)
                    .WithParameter(c.RequireParameter<ShaderFloat>("waterConfidenceMaximumPath"), next.MaximumOpticalPath);
                return values;
            }, options);
    }

    /// <summary>Independent CPU scalar optical reference, for diagnostics only.</summary>
    public static Vector3 EvaluateColour(Vector3 background, Vector3 reflection, float path, float cosine, float foam, WaterSurfaceOptions options)
    {
        options.Validate();
        if (!float.IsFinite(path) || path < 0 || !float.IsFinite(cosine) || !float.IsFinite(foam)
            || !float.IsFinite(background.LengthSquared()) || !float.IsFinite(reflection.LengthSquared())) throw new RenderContractException("WATER_REFERENCE_INPUT");
        double ratio = (options.IndexOfRefraction - 1d) / (options.IndexOfRefraction + 1d), f0 = ratio * ratio;
        double fresnel = f0 + (1 - f0) * Math.Pow(1 - Math.Clamp(cosine, 0, 1), 5);
        float Channel(float bg, float reflected, float absorption, float scatter, float foamColour)
        {
            double t = Math.Exp(-Math.Min(80, absorption * (double)path));
            double radiance = (bg * t + scatter * (1 - t)) * (1 - fresnel)
                + reflected * (options.ReflectionConvention == WaterReflectionConvention.AlreadyWeighted ? 1 : fresnel);
            double coverage = Math.Clamp(foam, 0, 1); return (float)(radiance * (1 - coverage) + foamColour * coverage);
        }
        return new(Channel(background.X, reflection.X, options.Absorption.X, options.ScatteringColour.X, options.FoamColour.X),
            Channel(background.Y, reflection.Y, options.Absorption.Y, options.ScatteringColour.Y, options.FoamColour.Y),
            Channel(background.Z, reflection.Z, options.Absorption.Z, options.ScatteringColour.Z, options.FoamColour.Z));
    }

    private static ShaderExpr<ShaderBool> All(ShaderGraphBuilder g, params ShaderExpr<ShaderBool>[] values)
        => values.Aggregate(g.Constant(true), (a, b) => g.Select(a, b, g.Constant(false)));
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType result, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression)
        => g.RegisterNative(new(name, result, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = new("<WaterSurfaceAuthoring>", Symbol: name) });
    private static void SignalMath(ShaderGraphBuilder g)
    {
        var pos = new ShaderNativeParameter("a", ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        var dir = new ShaderNativeParameter("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        var normal = new ShaderNativeParameter("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal);
        Native(g, "waterUnitNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal, [normal], "n*rsqrt(max(dot(n,n),1e-12))");
        Native(g, "waterFacing", ShaderValueType.Float, ShaderSemantic.None, [dir, normal], "clamp(-dot(i,n),0.0,1.0)");
        Native(g, "waterSnell", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [dir, normal, new("ior", ShaderValueType.Float)],
            "i/ior-(dot(i,n)/ior+sqrt(max(1.0-(1.0-dot(i,n)*dot(i,n))/(ior*ior),0.0)))*n");
        Native(g, "waterDirectionBlend", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [dir, new("t", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("s", ShaderValueType.Float)],
            "lerp(i,t,s)*rsqrt(max(dot(lerp(i,t,s),lerp(i,t,s)),1e-12))");
        Native(g, "waterPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition, [pos, dir, new("d", ShaderValueType.Float)], "a+i*d");
        Native(g, "waterPath", ShaderValueType.Float, ShaderSemantic.None, [pos, new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("m", ShaderValueType.Float)], "min(length(b-a),m)");
        Native(g, "waterFoamCoverage", ShaderValueType.Float, ShaderSemantic.None, [pos, new("b", ShaderValueType.Float3, ShaderSemantic.WorldPosition), normal,
            new("up", ShaderValueType.Float3), new("f", ShaderValueType.Float4), new("valid", ShaderValueType.Float)],
            "f.w*(1.0-(1.0-valid*saturate(1.0-max(dot(a-b,up),0.0)/f.x))*(1.0-saturate((1.0-max(dot(n,up),0.0)-f.y)/f.z)))");
        Native(g, "waterSignal", ShaderValueType.Float4, ShaderSemantic.None, [new("uv", ShaderValueType.Float2), new("d", ShaderValueType.Float), new("f", ShaderValueType.Float)], "float4(uv,d,f)");
    }
    private static void ColourMath(ShaderGraphBuilder g, bool includeOpticalColour = true)
    {
        Native(g, "waterUnitNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal, [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "n*rsqrt(max(dot(n,n),1e-12))");
        Native(g, "waterFacing", ShaderValueType.Float, ShaderSemantic.None, [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)], "clamp(-dot(i,n),0.0,1.0)");
        Native(g, "waterSignalUv", ShaderValueType.Float2, ShaderSemantic.None, [new("s", ShaderValueType.Float4)], "s.xy");
        Native(g, "waterSignalX", ShaderValueType.Float, ShaderSemantic.None, [new("s", ShaderValueType.Float4)], "s.x");
        if (includeOpticalColour) Native(g, "waterOpticalColour", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("b", ShaderValueType.Float4, ShaderSemantic.LinearColor),
            new("r", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("s", ShaderValueType.Float4), new("a", ShaderValueType.Float3),
            new("c", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("foam", ShaderValueType.Float3, ShaderSemantic.LinearColor),
            new("ior", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("weighted", ShaderValueType.Float)],
            "float4(lerp((b.rgb*exp(-min(a*s.z,float3(80.0)))+c*(1.0-exp(-min(a*s.z,float3(80.0)))))*(1.0-(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0)))+r.rgb*lerp(pow((ior-1.0)/(ior+1.0),2.0)+(1.0-pow((ior-1.0)/(ior+1.0),2.0))*pow(1.0-cosine,5.0),1.0,weighted),foam,s.w),1.0)");
    }
#line default

    // Explicit v2 target policy. The legacy/v1 caller and every diagnostic retain their original eager graph.
    private static ShaderExpr<ShaderFloat4> ScopedWaterColour(RenderShaderBuilder c,
        WaterSurfaceAppearance? appearance, IRenderScreenOutputs surface, RenderDeferredLayerOutputs background,
        WaterSurfaceOptions options,
        ShaderExpr<ShaderFloat2> pixelUv, ShaderExpr<ShaderFloat4> input, ShaderExpr<ShaderFloat4> signal,
        ShaderExpr<ShaderFloat2> refractedUv, ShaderExpr<ShaderBool> active,
        ShaderExpr<ShaderFloat4> transmitted, ShaderExpr<ShaderFloat4> reflected, ShaderViewSurface position,
        ShaderExpr<ShaderFloat3> unitNormal, ShaderExpr<ShaderFloat3> geometricColourNormal,
        ShaderSampled2D backgroundSample, ShaderSampled2D mainDepth, ShaderExpr<ShaderFloat3> absorption,
        ShaderExpr<ShaderFloat3> scattering, ShaderExpr<ShaderFloat> colourIor, ShaderExpr<ShaderFloat3> foamColour,
        ShaderExpr<ShaderFloat> convention)
    {
        var h = c.Graph;
        // These root contracts require eager donor evidence/coverage guards even
        // at inactive pixels. Do not silently scope them away on a target that
        // explicitly requests the optional water-colour domain.
        if (appearance?.FoamCompositing == WaterSurfaceFoamCompositing.IndependentCoverage
            || appearance?.SurfaceCoverageFromDonor is not null)
            throw new RenderContractException("WATER_SCOPED_DONOR_COVERAGE_UNSUPPORTED");
        var inactiveColour = appearance is { CompositeRejectedSurfaceWithBackground: true }
            ? h.Sample(backgroundSample, pixelUv, h.Constant(0f)) : input;
        var colour = h.When(active, inactiveColour, () =>
        {
            bool authoredFoamRadiance = appearance?.FoamRadiance is not null;
            bool authoredWaterRadiance = appearance?.ScatteringRadiance is not null || appearance?.TransmissionRadiance is not null;
            var foamRadiance = foamColour; var scatteringRadiance = scattering;
            ShaderExpr<ShaderFloat3>? transmissionRadiance = null;
            if (authoredWaterRadiance)
            {
                var radiances = AppearanceWaterRadiances(c, appearance!, position.WorldPosition, unitNormal,
                    RenderViewShader.IncidentDirection(h, position.WorldPosition), h.Component(signal, 3), foamRadiance, scatteringRadiance);
                foamRadiance = radiances.Foam; scatteringRadiance = radiances.Scattering; transmissionRadiance = radiances.Transmission;
            }
            else if (appearance?.FoamRadiance is { } authoredRadiance)
                foamRadiance = AppearanceFoamRadiance(c, authoredRadiance, position.WorldPosition, unitNormal, h.Component(signal, 3));
            ShaderExpr<ShaderFloat4> waterColour = default;
            if (!authoredFoamRadiance && !authoredWaterRadiance)
            {
                var cos = h.Call<ShaderFloat>("waterFacing", null, ShaderValue.From(RenderViewShader.IncidentDirection(h, position.WorldPosition)), ShaderValue.From(unitNormal));
                waterColour = h.Call<ShaderFloat4>("waterOpticalColour", null, ShaderValue.From(transmitted), ShaderValue.From(reflected), ShaderValue.From(signal),
                    ShaderValue.From(absorption), ShaderValue.From(scattering), ShaderValue.From(foamColour), ShaderValue.From(colourIor), ShaderValue.From(cos), ShaderValue.From(convention));
            }
            if (appearance is not null) waterColour = AuthoredRefraction(c, appearance, surface, background, pixelUv, refractedUv,
                active, position, unitNormal, signal, transmitted, reflected, backgroundSample, options, absorption,
                scatteringRadiance, foamRadiance, colourIor, convention, geometricColourNormal, default,
                out _, out _, transmissionRadiance);
            return waterColour;
        });
        var composite = colour;
        // Coverage remains a shared candidate contract after the water body, including inactive pixels.
        // Preserve each callback's full finite/range guard and eager background blend outside When.
        if (appearance?.SurfaceCoverage is { } surfaceCoverage)
        {
            var coverage = AppearanceCoverage(c, surfaceCoverage, position.WorldPosition, geometricColourNormal);
            composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, coverage), composite);
        }
        else if (appearance?.SurfaceCoverageFromPosition is { } positionCoverage)
        {
            var coverage = AppearanceCoverage(c, (builder, world, _) => positionCoverage(builder, world), position.WorldPosition, default);
            composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, coverage), composite);
        }
        else if (appearance?.SurfaceCoverageFromFoam is { } foamCoverage)
        {
            var coverage = AppearanceCoverage(c, (builder, world, _) => foamCoverage(builder, world, h.Component(signal, 3)), position.WorldPosition, default);
            composite = h.Select(active, h.Lerp(h.Sample(backgroundSample, pixelUv, h.Constant(0f)), colour, coverage), composite);
        }
        if (appearance?.CompositeClearBackground == true)
            composite = h.Select(h.Less(h.SampleDepth(mainDepth, pixelUv), h.Constant(1f)), composite,
                h.Sample(backgroundSample, pixelUv, h.Constant(0f)));
        return composite;
    }
}
