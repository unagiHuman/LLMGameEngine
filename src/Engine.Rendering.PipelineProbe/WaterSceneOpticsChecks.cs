using System.Collections.ObjectModel;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // CPU declaration/generation and independent pure blend checks. No compiler process, Device, Draw or readback.
    internal static void WaterSceneOpticsCpuChecks()
    {
        var defaults = new WaterSurfaceAppearance();
        Check("water-optics-existing-defaults", defaults.SurfaceCoverage is null && defaults.RefractedFallbackOpticalPath is null,
            "Legacy appearance has no new callback nodes or resources unless explicitly requested.");
        Reject("water-optics-fallback-contract-conflict", () => (new WaterSurfaceAppearance
        {
            FallbackOpticalPath = (b, world, incident, maximum) => b.Graph.Constant(1f),
            RefractedFallbackOpticalPath = (b, world, incident, normal, ray, maximum) => b.Graph.Constant(1f)
        }).Validate());
        var coverageBuilder = new RenderShaderBuilder(); var cg = coverageBuilder.Graph;
        var foreignCoverageValue = cg.Constant(.5f);
        var coverage = WaterSurfaceAuthoring.AppearanceCoverage(coverageBuilder, (b, world, normal) => b.Graph.Constant(.35f),
            cg.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), cg.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        var coverageDefinition = coverageBuilder.Build("waterCoverageContract", cg.Compose(cg.Scale(cg.Constant(Vector3.One, ShaderSemantic.LinearColor), coverage), cg.Constant(1f)));
        var coverageGuard = coverageDefinition.Program.NativeFunctions.Single();
        Check("water-optics-coverage-finite-range-guard", ColorShaderAuthoring.Generate(coverageDefinition.Program).Success
            && coverageGuard.Name == "waterAppearanceCoverage" && coverageGuard.Expression.Contains("coverage>=0.0&&coverage<=1.0", StringComparison.Ordinal)
            && coverageGuard.Expression.Contains("asfloat(2143289344)", StringComparison.Ordinal) && coverageDefinition.Program.Resources.Length == 0,
            "The eager world coverage adds one finite/range guard, without a Pass, texture or History.");
        var foreignCoverage = new RenderShaderBuilder();
        ShaderReject("water-optics-coverage-owner", () => WaterSurfaceAuthoring.AppearanceCoverage(foreignCoverage,
            (b, world, normal) => foreignCoverageValue, foreignCoverage.Graph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition),
            foreignCoverage.Graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal)));

        var owner = new ColorPipelineBuilder();
        var donor = new RenderDeferredLayerOutputs(new RenderColor(owner, "q4-donor", ShaderSemantic.LinearColor),
            new RenderDepth(owner, "q4-donor-depth"), RenderSceneSelection.Exclude(7));
        var receiver = new RenderDeferredOutputs(owner.SceneColor)
        { Layers = new ReadOnlyDictionary<string, RenderDeferredLayerOutputs>(new Dictionary<string, RenderDeferredLayerOutputs> { ["donor"] = donor }) };
        var b = new RenderShaderBuilder(); var g = b.Graph;
        var n = g.Constant(Vector3.Normalize(new Vector3(.15f, 1, -.2f)), ShaderSemantic.WorldNormal);
        var hit = WaterSceneReflectionAuthoring.Trace(b, receiver, donor, n, g.Constant(.18f), new() { Steps = 16, RefinementSteps = 4 });
        var blend = WaterSceneReflectionAuthoring.BlendIncident(b, hit, g.Constant(new Vector3(.2f, .4f, .8f), ShaderSemantic.LinearColor));
        var definition = b.Build("waterSceneReflectionContract", g.Compose(blend.Radiance, g.Constant(1f)));
        var generated = ColorShaderAuthoring.Generate(definition.Program);
        Check("water-optics-same-view-receiver-donor-generation", generated.Success && definition.Program.Resources.Length == 4
            && definition.Samples["waterSceneReflectionReceiverDepth"].Resource == receiver.Depth.ResourceId
            && definition.Samples["waterSceneReflectionDonorDepth"].Resource == donor.Depth.ResourceId
            && definition.Samples["waterSceneReflectionDonorColor"].Resource == donor.Color.ResourceId,
            "Receiver reconstructs from main Depth while all march/refinement reads and reflected RGB use the same registered excluded Layer.");
        Check("water-optics-five-native-no-history", definition.Program.NativeFunctions.Length == 5
            && definition.HistoryClockUniforms.Count == 0 && definition.Program.NativeFunctions.All(f => f.Name.StartsWith("waterSceneReflection", StringComparison.Ordinal))
            && definition.Program.Resources.All(r => r.Kind is "depth2D" or "colorBuffer") && definition.Uniforms.Count == 0,
            "Compact world-step/refinement and public pure confidence blend require five Native functions; no AO/filter/unrequested History or uniform is registered.");
        var ray = definition.Program.Nodes.Single(node => node.Operation == "Native" && node.Name == "waterSceneReflectionDirection");
        Check("water-optics-authored-normal-drives-ray", ray.Arguments[1] == n.NodeId
            && definition.Program.Resources.All(r => r.Kind != "normal2D")
            && definition.Program.NativeFunctions.Single(f => f.Name == "waterSceneReflectionOrigin").Expression.Contains("normalize(n)", StringComparison.Ordinal),
            "The caller's shading normal is shared by ray direction and guarded geometric origin offset, rather than fetching a flat donor normal.");
        var donorReads = definition.Program.Nodes.Where(node => node.Operation == "Sample2DWhen" && node.Name == "waterSceneReflectionDonorDepth").ToArray();
        Check("water-optics-bounded-resampled-refinement", donorReads.Length == 21
            && definition.Program.Nodes.Any(node => node.Operation == "Sample2DWhen" && node.Name == "waterSceneReflectionDonorColor")
            && definition.Program.NativeFunctions.Single(f => f.Name == "waterSceneReflectionTake").Expression.Contains("slab==0.0||rayDepth-sceneDepth<=thickness", StringComparison.Ordinal),
            "Sixteen world steps, four re-sampled binary steps and one final donor check keep a coarse hit fallback and accept final refined hits only within the configured slab.");
        var restored = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
        Check("water-optics-owned-ir-roundtrip", restored.IrSha256 == definition.Program.IrSha256 && restored.CanonicalJson == definition.Program.CanonicalJson,
            "The new helper uses existing owned IR, resource meanings and profile limits, without a new schema.");
        Check("water-optics-provenance", generated.SourceMap.Any(item => item.Source.File == "<WaterSceneReflectionAuthoring>"),
            "Ray and confidence contracts retain discoverable authoring provenance.");
        Reject("water-optics-unregistered-donor", () => WaterSceneReflectionAuthoring.Trace(new(), receiver, donor with { }, default, default));
        var include = donor with { Selection = RenderSceneSelection.Include(7) };
        var includeReceiver = receiver with { Layers = new Dictionary<string, RenderDeferredLayerOutputs> { ["donor"] = include } };
        Reject("water-optics-water-exclusion-required", () => WaterSceneReflectionAuthoring.Trace(new(), includeReceiver, include, default, default));
        Reject("water-optics-material-stage-refused", () => WaterSceneReflectionAuthoring.Trace(new(RenderShaderKind.Material), receiver, donor, default, default));
        Reject("water-optics-steps-budget-refused", () => (new WaterSceneReflectionOptions { Steps = 7 }).Validate());
        Reject("water-optics-refinement-budget-refused", () => (new WaterSceneReflectionOptions { RefinementSteps = 9 }).Validate());
        Reject("water-optics-nonfinite-settings-refused", () => (new WaterSceneReflectionOptions { MaximumDistance = float.NaN }).Validate());
        var foreign = new RenderShaderBuilder(); var own = new RenderShaderBuilder();
        ShaderReject("water-optics-shading-normal-owner", () => WaterSceneReflectionAuthoring.Trace(own, receiver, donor,
            foreign.Graph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal), own.Graph.Constant(.2f)));

        var bb = new RenderShaderBuilder(); var bg = bb.Graph;
        var screen = new ShaderScreenReflection(bb.Uniform("screen", new Vector3(2, 3, 4), ShaderSemantic.LinearColor).Expression,
            bg.Less(bg.Constant(0f), bb.Uniform("hit", 1f).Expression),
            bb.Uniform("confidence", .25f).Expression, bg.Constant(Vector2.Zero), bg.Constant(1f));
        var reflected = WaterSceneReflectionAuthoring.BlendIncident(bb, screen,
            bb.Uniform("fallback", new Vector3(.2f, .5f, 1), ShaderSemantic.LinearColor).Expression);
        var blendProgram = bb.Build("waterIncidentBlend", bg.Compose(reflected.Radiance, bg.Constant(1f))).Program;
        var parameters = new Dictionary<string, Vector4> { ["screen"] = new(2, 3, 4, 0), ["fallback"] = new(.2f, .5f, 1, 0), ["hit"] = new(1, 0, 0, 0), ["confidence"] = new(.25f, 0, 0, 0) };
        var blended = ShaderEvaluator.Evaluate(blendProgram, parameters);
        var expected = Vector4.Lerp(new(.2f, .5f, 1, 1), new(2, 3, 4, 1), .25f);
        Check("water-optics-independent-confidence-radiance", Vector4.Distance(blended, expected) < 1e-6f && blendProgram.NativeFunctions.Length == 0,
            "Incident RGB blends once by explicit confidence; Fresnel and water absorption are not applied a second time.");
        parameters["hit"] = Vector4.Zero; parameters["confidence"] = Vector4.One;
        Check("water-optics-miss-keeps-authored-fallback", ShaderEvaluator.Evaluate(blendProgram, parameters) == new Vector4(.2f, .5f, 1, 1),
            "A finite miss retains the author's Sky/Cloud/Probe fallback exactly even if requested confidence is one.");
        parameters["hit"] = Vector4.One; parameters["confidence"] = new(2, 0, 0, 0);
        Check("water-optics-explicit-confidence-clamp", ShaderEvaluator.Evaluate(blendProgram, parameters) == new Vector4(2, 3, 4, 1),
            "The explicit blend's requested confidence uses the documented [0,1] clamp.");
        parameters["hit"] = Vector4.Zero; parameters["screen"] = new(float.NaN, 0, 0, 0);
        ShaderReject("water-optics-hidden-invalid-radiance-refused", () => ShaderEvaluator.Evaluate(blendProgram, parameters));
        Check("water-optics-old-projected-signature", typeof(ScreenSpaceReflectionProjected).GetMethods().Any(method => method.Name == "Trace" && method.GetParameters().Length == 10),
            "Existing same-source projected callers retain their public CLR method signature.");
    }
}
