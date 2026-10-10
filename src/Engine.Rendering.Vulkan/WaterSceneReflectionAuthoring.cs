using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit bounded current-screen donor trace. No filtering, History, Probe choice or receiver Fresnel is implicit.</summary>
public sealed record WaterSceneReflectionOptions
{
    public int Steps { get; init; } = 32;
    public int RefinementSteps { get; init; } = 4;
    public float MaximumDistance { get; init; } = 40;
    public float Thickness { get; init; } = .18f;
    public float MaximumRoughness { get; init; } = .8f;
    /// <summary>Use the known world ray's linear View depth from its projection instead of an inverse-VP
    /// roundtrip. Explicit opt-in: forward projection has different float32 rounding at hit boundaries.</summary>
    public bool ReuseProjectedViewDepth { get; init; }
    /// <summary>Use public conditional evaluation to omit march work after a hit or for an ineligible receiver,
    /// and refinement work after its bracket becomes invalid. An earlier bracket still refines after a hit.</summary>
    public bool SkipInactiveTraceWork { get; init; }
    public void Validate()
    {
        if (Steps is < 8 or > 64) throw new RenderContractException("SCREEN_SSR_STEPS");
        if (RefinementSteps is < 1 or > 8) throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");
        if (!float.IsFinite(MaximumDistance) || MaximumDistance is <= 0 or > 100000
            || !float.IsFinite(Thickness) || Thickness <= 0 || Thickness >= MaximumDistance
            || !float.IsFinite(MaximumRoughness) || MaximumRoughness is <= 0 or > 1)
            throw new RenderContractException("SCREEN_EFFECTS_REFLECTION_SETTINGS");
    }
}

/// <summary>Public same-view water receiver / water-excluded donor composition within an author's existing Color/Compute pass.
/// Uses a finite world-step budget and re-sampled binary crossing refinement, not an exhaustive pixel DDA or ray tracing.
/// RGB is unweighted incident LinearColor, confidence is explicit; water Fresnel belongs to WaterSurfaceAuthoring.</summary>
public static class WaterSceneReflectionAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = new("<WaterSceneReflectionAuthoring>", Symbol: name) });

    /// <summary>Reconstruct the receiver and water mask from the main and its explicitly owned excluded Layer.
    /// shadingNormal and roughness are author's same-builder expressions; normal is normalized with a finite/nonzero guard.
    /// The layer must be the exact registered layer of the supplied Deferred outputs, not a copied/foreign View.</summary>
    public static ShaderScreenReflection Trace(RenderShaderBuilder shader, IRenderScreenOutputs receiver,
        RenderDeferredLayerOutputs donor, ShaderExpr<ShaderFloat3> shadingNormal, ShaderExpr<ShaderFloat> roughness,
        WaterSceneReflectionOptions? options = null, string bindingPrefix = "waterSceneReflection")
    {
        ValidateInputs(shader, receiver, donor, options ??= new(), bindingPrefix);
        var g = shader.Graph; var uv = RenderViewShader.TexelUv(g, g.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
        var depth = g.SampleDepth(shader.Depth(bindingPrefix + "ReceiverDepth", receiver.Depth), uv);
        var behind = g.SampleDepth(shader.Depth(bindingPrefix + "MaskDepth", donor.Depth), uv);
        var foreground = g.Less(depth, g.Constant(1f));
        var surface = RenderViewShader.Reconstruct(g, uv, g.Select(foreground, depth, g.Constant(0f)));
        var eligible = g.Select(surface.Valid, g.Select(foreground, g.Less(depth, behind), g.Constant(false)), g.Constant(false));
        return Trace(shader, receiver, donor, surface, eligible, shadingNormal, roughness, options, bindingPrefix);
    }

    /// <summary>Reuse the author's already reconstructed main receiver and eligibility expressions in the same pass.
    /// A false eligibility still validates eager normal/roughness values. The supplied surface must refer to the main View;
    /// the caller's eligibility must exclude opaque/clear/non-water receivers. The registered donor relation is checked.</summary>
    public static ShaderScreenReflection Trace(RenderShaderBuilder shader, IRenderScreenOutputs receiver,
        RenderDeferredLayerOutputs donor, ShaderViewSurface surface, ShaderExpr<ShaderBool> eligible,
        ShaderExpr<ShaderFloat3> shadingNormal, ShaderExpr<ShaderFloat> roughness,
        WaterSceneReflectionOptions? options = null, string bindingPrefix = "waterSceneReflection")
    {
        ValidateInputs(shader, receiver, donor, options ??= new(), bindingPrefix);
        ArgumentNullException.ThrowIfNull(surface);
        var g = shader.Graph;
        var color = shader.Color(bindingPrefix + "DonorColor", donor.Color, TextureFilter.Nearest);
        var depth = shader.Depth(bindingPrefix + "DonorDepth", donor.Depth);
        Native(g, "waterSceneReflectionOrigin", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("offset", ShaderValueType.Float)],
            "(" + Finite("p") + "&&" + Finite("n") + "&&" + Finite("dot(n,n)") + "&&dot(n,n)>=1e-12?p+normalize(n)*offset:float3(" + Invalid + "))");
        Native(g, "waterSceneReflectionDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("i", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + Finite("i") + "&&" + Finite("n") + "&&" + Finite("dot(n,n)") + "&&dot(n,n)>=1e-12&&dot(i,i)>=1e-12?normalize(i-2.0*dot(i,normalize(n))*normalize(n)):float3(" + Invalid + "))");
        Native(g, "waterSceneReflectionPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("r", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("distance", ShaderValueType.Float)], "p+r*distance");
        Native(g, "waterSceneReflectionTake", ShaderValueType.Bool, ShaderSemantic.None,
            [new("found", ShaderValueType.Bool), new("receiver", ShaderValueType.Bool), new("projected", ShaderValueType.Bool), new("surface", ShaderValueType.Bool),
             new("rayDepth", ShaderValueType.Float), new("sceneDepth", ShaderValueType.Float), new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("rough", ShaderValueType.Float), new("maximumRough", ShaderValueType.Float), new("thickness", ShaderValueType.Float), new("slab", ShaderValueType.Float)],
            "!found&&receiver&&projected&&surface&&rough>=0.0&&rough<maximumRough&&dot(p-origin,direction)>2.0*thickness&&rayDepth-sceneDepth>=0.0&&(slab==0.0||rayDepth-sceneDepth<=thickness)");
        Native(g, "waterSceneReflectionConfidence", ShaderValueType.Float, ShaderSemantic.None,
            [new("hit", ShaderValueType.Bool), new("uv", ShaderValueType.Float2), new("distance", ShaderValueType.Float), new("rough", ShaderValueType.Float),
             new("maximum", ShaderValueType.Float), new("maximumRough", ShaderValueType.Float)],
            "(" + Finite("rough") + "&&rough>=0.0&&rough<=1.0?(hit?pow(saturate(1.0-rough/maximumRough),2.0)"
            + "*saturate(1.0-distance/maximum)*saturate(min(min(uv.x,uv.y),min(1.0-uv.x,1.0-uv.y))*10.0):0.0):" + Invalid + ")");
        if (options.SkipInactiveTraceWork)
            Native(g, "waterSceneReflectionStepState", ShaderValueType.Float4, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("rayDepth", ShaderValueType.Float), new("valid", ShaderValueType.Bool),
                 new("candidate", ShaderValueType.Bool), new("take", ShaderValueType.Bool)],
                "float4(uv,rayDepth,(valid?1.0:0.0)+(candidate?2.0:0.0)+(take?4.0:0.0))");
        roughness = g.Divide(roughness, g.Constant(1f));
        var origin = g.Divide(g.Call<ShaderFloat3>("waterSceneReflectionOrigin", null, ShaderValue.From(surface.WorldPosition), ShaderValue.From(shadingNormal),
            ShaderValue.From(g.Constant(MathF.Min(options.Thickness * .5f, options.MaximumDistance * .01f)))), g.Constant(Vector3.One));
        var direction = g.Divide(g.Call<ShaderFloat3>("waterSceneReflectionDirection", null,
            ShaderValue.From(RenderViewShader.IncidentDirection(g, surface.WorldPosition)), ShaderValue.From(shadingNormal)), g.Constant(Vector3.One));
        var maximum = g.Constant(options.MaximumDistance); var thickness = g.Constant(options.Thickness); var maxRough = g.Constant(options.MaximumRoughness);
        ShaderExpr<ShaderBool> And(ShaderExpr<ShaderBool> a, ShaderExpr<ShaderBool> b) => g.Select(a, b, g.Constant(false));
        ShaderExpr<ShaderBool> Not(ShaderExpr<ShaderBool> value) => g.Select(value, g.Constant(false), g.Constant(true));
        var projectedDepths = new Dictionary<int, ShaderExpr<ShaderFloat>>();
        ShaderViewProjection Project(ShaderExpr<ShaderFloat> distance)
        {
            var point = g.Call<ShaderFloat3>("waterSceneReflectionPoint", null,
                ShaderValue.From(origin), ShaderValue.From(direction), ShaderValue.From(distance));
            if (!options.ReuseProjectedViewDepth) return RenderViewShader.Project(g, point);
            var projected = RenderViewShader.ProjectWithDepth(g, point);
            projectedDepths.Add(projected.Uv.NodeId, projected.ViewDepth);
            return new(projected.Uv, projected.DeviceDepth, projected.Valid);
        }
        ShaderExpr<ShaderFloat> RayDepth(ShaderViewProjection projected) => options.ReuseProjectedViewDepth
            ? projectedDepths[projected.Uv.NodeId]
            : RenderViewShader.Reconstruct(g, projected.Uv, projected.DeviceDepth).ViewDepth;
        ShaderExpr<ShaderBool> Take(ShaderExpr<ShaderBool> found, ShaderViewProjection projected, ShaderViewSurface target, ShaderExpr<ShaderFloat> rayDepth, bool strictSlab = true)
            => g.Call<ShaderBool>("waterSceneReflectionTake", null, ShaderValue.From(found), ShaderValue.From(And(eligible, surface.Valid)),
                ShaderValue.From(projected.Valid), ShaderValue.From(target.Valid), ShaderValue.From(rayDepth), ShaderValue.From(target.ViewDepth),
                ShaderValue.From(target.WorldPosition), ShaderValue.From(origin), ShaderValue.From(direction), ShaderValue.From(roughness), ShaderValue.From(maxRough), ShaderValue.From(thickness), ShaderValue.From(g.Constant(strictSlab ? 1f : 0f)));
        ShaderExpr<ShaderFloat4> PackStep(ShaderViewProjection projected, ShaderExpr<ShaderFloat> rayDepth,
            ShaderExpr<ShaderBool> candidate, ShaderExpr<ShaderBool> take)
            => g.Call<ShaderFloat4>("waterSceneReflectionStepState", null, ShaderValue.From(projected.Uv), ShaderValue.From(rayDepth),
                ShaderValue.From(projected.Valid), ShaderValue.From(candidate), ShaderValue.From(take));
        var found = g.Constant(false); var hitUv = g.Constant(Vector2.Zero); var hitDistance = g.Constant(0f);
        var start = Project(g.Constant(0f)); var startRayDepth = RayDepth(start);
        var previousDistance = g.Constant(0f); var previousDepth = startRayDepth; var previousValid = And(eligible, start.Valid);
        var bracket = g.Constant(false); var lower = g.Constant(0f); var upper = g.Constant(0f);
        for (int i = 1; i <= options.Steps; i++)
        {
            if (options.SkipInactiveTraceWork)
            {
                var stepDistance = g.Scale(maximum, g.Constant((float)i / options.Steps));
                var step = g.When(And(eligible, Not(found)), g.Constant(Vector4.Zero), () =>
                {
                    var projectedStep = Project(stepDistance);
                    var readStep = And(eligible, And(projectedStep.Valid, Not(found)));
                    var targetStep = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, projectedStep.Uv),
                        g.SampleDepthWhen(depth, projectedStep.Uv, readStep, g.Constant(1f)));
                    var rayStepDepth = RayDepth(projectedStep);
                    var crossingStep = And(previousValid, And(targetStep.Valid, And(projectedStep.Valid,
                        And(g.Less(previousDepth, targetStep.ViewDepth), Not(g.Less(rayStepDepth, targetStep.ViewDepth))))));
                    var candidateStep = And(Not(bracket), And(Not(found), And(crossingStep,
                        Take(g.Constant(false), projectedStep, targetStep, rayStepDepth, strictSlab: false))));
                    return PackStep(projectedStep, rayStepDepth, candidateStep, Take(found, projectedStep, targetStep, rayStepDepth));
                });
                var stepUv = g.Components<ShaderFloat2>(step, 0, 1);
                var stepDepth = g.Component(step, 2); var flags = g.Component(step, 3);
                // candidate/take imply Valid, so the exact finite flags are 0, 1, 3, 5 or 7.
                var validStep = g.Less(g.Constant(0f), flags);
                var candidateStepResult = g.Select(g.Less(flags, g.Constant(4f)), g.Less(g.Constant(2f), flags), g.Less(g.Constant(6f), flags));
                var takeStep = g.Less(g.Constant(3f), flags);
                lower = g.Select(candidateStepResult, previousDistance, lower); upper = g.Select(candidateStepResult, stepDistance, upper);
                bracket = g.Select(candidateStepResult, g.Constant(true), bracket);
                hitUv = g.Select(takeStep, stepUv, hitUv); hitDistance = g.Select(takeStep, stepDistance, hitDistance);
                found = g.Select(takeStep, g.Constant(true), found);
                previousDistance = stepDistance; previousDepth = stepDepth; previousValid = And(eligible, validStep);
                continue;
            }
            var distance = g.Scale(maximum, g.Constant((float)i / options.Steps)); var projected = Project(distance);
            var read = And(eligible, And(projected.Valid, Not(found)));
            var target = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, projected.Uv), g.SampleDepthWhen(depth, projected.Uv, read, g.Constant(1f)));
            var rayDepth = RayDepth(projected);
            var crossing = And(previousValid, And(target.Valid, And(projected.Valid,
                And(g.Less(previousDepth, target.ViewDepth), Not(g.Less(rayDepth, target.ViewDepth))))));
            var candidate = And(Not(bracket), And(Not(found), And(crossing, Take(g.Constant(false), projected, target, rayDepth, strictSlab: false))));
            lower = g.Select(candidate, previousDistance, lower); upper = g.Select(candidate, distance, upper); bracket = g.Select(candidate, g.Constant(true), bracket);
            var take = Take(found, projected, target, rayDepth);
            hitUv = g.Select(take, projected.Uv, hitUv); hitDistance = g.Select(take, distance, hitDistance); found = g.Select(take, g.Constant(true), found);
            previousDistance = distance; previousDepth = rayDepth; previousValid = And(eligible, projected.Valid);
        }
        var alive = bracket;
        for (int i = 0; i < options.RefinementSteps; i++)
        {
            if (options.SkipInactiveTraceWork)
            {
                var midpoint = g.Scale(g.Add(lower, upper), g.Constant(.5f));
                var decision = g.When(alive, g.Constant(Vector3.Zero), () =>
                {
                    var projectedStep = Project(midpoint); var validStep = And(alive, projectedStep.Valid);
                    var targetStep = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, projectedStep.Uv),
                        g.SampleDepthWhen(depth, projectedStep.Uv, validStep, g.Constant(1f)));
                    var rayStepDepth = RayDepth(projectedStep);
                    var inFront = g.Select(targetStep.Valid, g.Less(rayStepDepth, targetStep.ViewDepth), g.Constant(true));
                    return g.Select(validStep, g.Select(inFront, g.Constant(Vector3.UnitX), g.Constant(Vector3.UnitY)), g.Constant(Vector3.Zero));
                });
                var inFrontStep = g.Less(g.Constant(.5f), g.Dot(decision, g.Constant(Vector3.UnitX)));
                var behindStep = g.Less(g.Constant(.5f), g.Dot(decision, g.Constant(Vector3.UnitY)));
                alive = g.Select(inFrontStep, g.Constant(true), behindStep);
                lower = g.Select(inFrontStep, midpoint, lower); upper = g.Select(behindStep, midpoint, upper);
                continue;
            }
            var mid = g.Scale(g.Add(lower, upper), g.Constant(.5f)); var projected = Project(mid); alive = And(alive, projected.Valid);
            var target = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, projected.Uv), g.SampleDepthWhen(depth, projected.Uv, alive, g.Constant(1f)));
            var rayDepth = RayDepth(projected);
            var front = g.Select(target.Valid, g.Less(rayDepth, target.ViewDepth), g.Constant(true));
            lower = g.Select(And(alive, front), mid, lower); upper = g.Select(And(alive, Not(front)), mid, upper);
        }
        if (options.SkipInactiveTraceWork)
        {
            // A coarse hit does not suppress the earlier crossing bracket: it may produce a nearer fine hit.
            var finalStep = g.When(alive, g.Constant(Vector4.Zero), () =>
            {
                var refinedStep = Project(upper);
                var targetStep = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, refinedStep.Uv),
                    g.SampleDepthWhen(depth, refinedStep.Uv, And(alive, refinedStep.Valid), g.Constant(1f)));
                var rayStepDepth = RayDepth(refinedStep);
                var fineStep = And(alive, Take(g.Constant(false), refinedStep, targetStep, rayStepDepth));
                fineStep = And(fineStep, g.Select(found, g.Less(upper, hitDistance), g.Constant(true)));
                return PackStep(refinedStep, rayStepDepth, g.Constant(false), fineStep);
            });
            var fineUv = g.Components<ShaderFloat2>(finalStep, 0, 1);
            var fineStepResult = g.Less(g.Constant(3f), g.Component(finalStep, 3));
            hitUv = g.Select(fineStepResult, fineUv, hitUv); hitDistance = g.Select(fineStepResult, upper, hitDistance);
            found = g.Select(fineStepResult, g.Constant(true), found);
        }
        else
        {
            var refined = Project(upper); var fineTarget = RenderViewShader.Reconstruct(g, RenderViewShader.TexelUv(g, refined.Uv),
                g.SampleDepthWhen(depth, refined.Uv, And(alive, refined.Valid), g.Constant(1f)));
            var fineRayDepth = RayDepth(refined);
            var fine = And(alive, Take(g.Constant(false), refined, fineTarget, fineRayDepth));
            fine = And(fine, g.Select(found, g.Less(upper, hitDistance), g.Constant(true)));
            hitUv = g.Select(fine, refined.Uv, hitUv); hitDistance = g.Select(fine, upper, hitDistance); found = g.Select(fine, g.Constant(true), found);
        }
        var radiance = g.Rgb(g.SampleWhen(color, hitUv, g.Constant(0f), found, g.Constant(Vector4.Zero, ShaderSemantic.LinearColor)));
        var confidence = g.Divide(g.Call<ShaderFloat>("waterSceneReflectionConfidence", null, ShaderValue.From(found), ShaderValue.From(hitUv),
            ShaderValue.From(hitDistance), ShaderValue.From(roughness), ShaderValue.From(maximum), ShaderValue.From(maxRough)), g.Constant(1f));
        return new(radiance, found, confidence, hitUv, hitDistance);
    }

    /// <summary>Explicit confidence replacement of author's incident Sky/Cloud/Probe fallback. No Fresnel or opacity is applied.
    /// Both radiances and requested confidence are guarded even on a miss; requested confidence clamps to [0,1].
    /// The result is suitable for WaterReflectionConvention.IncidentRadiance and adds no Native, Pass or History.</summary>
    public static ShaderReflectionBlend BlendIncident(RenderShaderBuilder shader, ShaderScreenReflection screen,
        ShaderExpr<ShaderFloat3> fallbackIncident, ShaderExpr<ShaderFloat>? requestedConfidence = null)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(screen);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_SCENE_REFLECTION_STAGE");
        var g = shader.Graph;
        var one = g.Constant(Vector3.One); var fallback = g.Divide(fallbackIncident, one); var current = g.Divide(screen.Radiance, one);
        var requested = g.Divide(requestedConfidence ?? screen.Confidence, g.Constant(1f));
        var weight = g.Select(screen.Hit, g.Saturate(requested), g.Constant(0f));
        return new(g.Lerp(fallback, current, weight), weight);
    }

    private static void ValidateInputs(RenderShaderBuilder shader, IRenderScreenOutputs receiver, RenderDeferredLayerOutputs donor,
        WaterSceneReflectionOptions options, string prefix)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(receiver); ArgumentNullException.ThrowIfNull(donor);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WATER_SCENE_REFLECTION_STAGE");
        options.Validate();
        if (prefix is not { Length: > 0 and <= 40 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("WATER_SCENE_REFLECTION_BINDING_PREFIX");
        if (receiver is not RenderDeferredOutputs deferred || !deferred.Layers.Values.Any(layer => ReferenceEquals(layer, donor)))
            throw new RenderContractException("WATER_REFLECTION_SAME_VIEW_LAYER_REQUIRED");
        if (donor.Selection.Mode != RenderSceneSelectionMode.Exclude || donor.Selection.ObjectIds.Count == 0)
            throw new RenderContractException("WATER_BACKGROUND_EXCLUSION_REQUIRED");
        if (donor.Color.Owner != receiver.Color.Owner || donor.Depth.Owner != receiver.Color.Owner || receiver.Depth.Owner != receiver.Color.Owner)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (donor.Color.ColorSpace != ShaderSemantic.LinearColor) throw new RenderContractException("COLOR_PLAN_SPACE");
    }
}
