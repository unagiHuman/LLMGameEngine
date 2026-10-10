using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class TemporalAppearanceApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool condition, string detail)
        {
            checks.Add(new("temporal-appearance-api-" + name, condition, detail));
            if (!condition) throw new RenderContractException("TEMPORAL_APPEARANCE_API_VERIFY_" + name);
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Message); return; }
            catch (RenderContractException error) { Check(name, error.Code == code, error.Message); return; }
            Check(name, false, "Invalid appearance input was accepted.");
        }
        static Vector4 Color(float value) => new(value, value, value, 1);
        var options = new TemporalAppearanceOptions { AbsoluteColorTolerance = .1f, RelativeColorTolerance = 0, RejectionMultiplier = 3 };
        Check("stable-retains-history", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(.3f), Color(.3f), options) == 1,
            "Equal current/donor appearance keeps full authored history weight.");
        Check("within-tolerance-retains-history", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(.3f), Color(.35f), options) == 1,
            "Small appearance changes are accepted independently from geometry correspondence.");
        float middle = TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(.3f), Color(.5f), options);
        Check("smooth-disagreement", MathF.Abs(middle - .5f) < .00001f
            && TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(.3f), Color(.65f), options) == 0,
            "A discrepancy twice the explicit tolerance halves confidence; beyond three times rejects old appearance.");
        Check("disappearing-foam-rejects", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(.04f), Color(.85f)) == 0,
            "A bright old foam patch cannot be retained solely because depth/normal/identity agree.");
        Check("darkness-no-singularity", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(0), Color(0)) == 1
            && float.IsFinite(TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(0), Color(.08f))),
            "Absolute tolerance keeps near-black colors well defined.");
        var hdr = new TemporalAppearanceOptions { AbsoluteColorTolerance = .000001f, RelativeColorTolerance = .2f, RejectionMultiplier = 3 };
        Check("relative-hdr-envelope", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(100), Color(110), hdr) == 1
            && TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(100), Color(400), hdr) == 0,
            "The tolerance is relative to linear HDR magnitude instead of clamping light to display white.");
        Check("channel-specific-changes", TemporalAppearanceAuthoring.EvaluateColorConfidence(new(.1f, .1f, .1f, 1), new(.1f, .8f, .1f, 1), options) == 0,
            "A green-only change is detected; RGB averaging cannot cancel a color change.");
        Check("alpha-independent-current", TemporalAppearanceAuthoring.EvaluateColorConfidence(new(.3f, .3f, .3f, 0), new(.3f, .3f, .3f, 1), options) == 1,
            "Finite alpha does not change RGB confidence; the existing resolve preserves current alpha.");
        Check("negative-and-extreme-hdr", TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(-10), Color(-10), hdr) == 1
            && TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(float.MaxValue), Color(-float.MaxValue), hdr) == 0,
            "Signed finite linear HDR is valid; double-precision diagnostics avoid float difference overflow.");
        Reject("zero-tolerance", "TEMPORAL_APPEARANCE_OPTIONS", () => (options with { AbsoluteColorTolerance = 0 }).Validate());
        Reject("relative-envelope", "TEMPORAL_APPEARANCE_OPTIONS", () => (options with { RelativeColorTolerance = 1.1f }).Validate());
        Reject("reject-envelope", "TEMPORAL_APPEARANCE_OPTIONS", () => (options with { RejectionMultiplier = 1 }).Validate());
        Reject("nonfinite-options", "TEMPORAL_APPEARANCE_OPTIONS", () => (options with { RelativeColorTolerance = float.NaN }).Validate());
        Reject("nonfinite-current", "TEMPORAL_APPEARANCE_INPUT", () => TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(float.NaN), Color(0), options));
        Reject("nonfinite-alpha", "TEMPORAL_APPEARANCE_INPUT", () => TemporalAppearanceAuthoring.EvaluateColorConfidence(Color(0), new(0, 0, 0, float.PositiveInfinity), options));
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = shader.Graph;
        var c = graph.Constant(Color(.3f), ShaderSemantic.LinearColor);
        var p = graph.Constant(Color(.5f), ShaderSemantic.LinearColor);
        var confidence = TemporalAppearanceAuthoring.ColorConfidence(shader, c, p, options);
        var reactive = TemporalAppearanceAuthoring.ReactiveConfidence(shader, graph.Constant(.4f));
        var weighted = TemporalAppearanceAuthoring.ScaleHistoryWeight(shader, graph.Constant(.56f), graph.Multiply(confidence, reactive));
        var definition = shader.Build("temporalAppearanceFixture", graph.Compose(graph.Constant(Vector3.Zero), weighted));
        var generated = ComputeShaderAuthoring.Generate(definition.Program);
        Check("compute-generation", generated.Success, string.Join(';', generated.Diagnostics.Select(d => d.Code)));
        Check("no-extra-resources-or-clock", definition.Program.Resources.Length == 0 && definition.HistoryClockUniforms.Count == 0
            && definition.Program.NativeFunctions.Length == 4,
            "The independent expression uses four shared Native functions and no texture/field/History/clock declarations.");
        Check("diagnostic-provenance", generated.SourceMap.Any(s => s.Source.File == "<TemporalAppearanceAuthoring>"),
            "Compiler diagnostics identify the public contract.");
        Check("existing-ir-roundtrip", ShaderProgram.ParseJson(definition.Program.CanonicalJson).IrSha256 == definition.Program.IrSha256,
            "Existing IR schema preserves the explicit appearance confidence declaration.");
        var owner = new RenderShaderBuilder(RenderShaderKind.Compute); var og = owner.Graph;
        Reject("foreign-owner", "SHADER_GRAPH_OWNER", () => TemporalAppearanceAuthoring.ColorConfidence(owner, c, og.Constant(Vector4.Zero, ShaderSemantic.LinearColor)));
        Reject("color-meaning", "TEMPORAL_APPEARANCE_MEANING", () => TemporalAppearanceAuthoring.ColorConfidence(owner, og.Constant(Vector4.Zero), og.Constant(Vector4.Zero, ShaderSemantic.LinearColor)));
        Reject("reactive-envelope", "TEMPORAL_APPEARANCE_INPUT", () => TemporalAppearanceAuthoring.ReactiveConfidence(owner, og.Constant(1.1f)));
        Reject("confidence-envelope", "TEMPORAL_APPEARANCE_INPUT", () => TemporalAppearanceAuthoring.ScaleHistoryWeight(owner, og.Constant(.56f), og.Constant(-.1f)));
        Reject("weight-envelope", "TEMPORAL_APPEARANCE_INPUT", () => TemporalAppearanceAuthoring.ScaleHistoryWeight(owner, og.Constant(1), og.Constant(1)));
        var material = new RenderShaderBuilder(RenderShaderKind.Material); var mg = material.Graph;
        Reject("material-stage", "TEMPORAL_APPEARANCE_STAGE", () => TemporalAppearanceAuthoring.ReactiveConfidence(material, mg.Constant(.5f)));
        return checks.ToArray();
    }
}
