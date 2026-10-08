using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class WaterCausticsChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("water-caustics-api-" + name, passed, detail));
            if (!passed) throw new RenderContractException("WATER_CAUSTICS_API_VERIFY_" + name);
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (RenderContractException e) { Check(name, e.Code == code, e.Message); return; }
            catch (ShaderBuildException e) { Check(name, e.Diagnostic.Code == code, e.Message); return; }
            Check(name, false, "Invalid caustics declaration was accepted.");
        }
        static bool Near(float a, float b, float tolerance = .00001f) => MathF.Abs(a - b) <= tolerance;
        var receiver = new Vector3(3, -2, -4); var up = Vector3.UnitY;
        var flat = new WaterCausticsSurfaceSample(0, Vector2.Zero, Vector2.Zero, Vector2.Zero);
        var focusing = flat with { DerivativeX = new(-.8f, 0), DerivativeZ = new(0, -.8f) };
        var options = new WaterCausticsOptions();
        var a = WaterCausticsAuthoring.Evaluate(receiver, up, flat, up, 1, 0);
        Check("flat-no-added-light", a.Enhancement == 0 && Near(a.Jacobian, 1) && Near(a.FlatJacobian, 1)
            && Near(a.OpticalPath, 2) && a.RefractedDirection == -up,
            "A flat surface supplies no artificial caustics; vertical Snell rays have unit mapping and the declared receiver depth.");
        var focus = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 1, .01f);
        var defocus = WaterCausticsAuthoring.Evaluate(receiver, up, focusing with { DerivativeX = new(.8f, 0), DerivativeZ = new(0, .8f) }, up, 1, .01f);
        Check("curvature-focusing-sign", focus.Enhancement > .1f && focus.Jacobian < 1 && defocus.Enhancement == 0 && defocus.Jacobian > 1,
            "Current wave curvature changes the refracted differential; diverging areas add no light. Jacobian=" + focus.Jacobian);
        var strongest = WaterCausticsAuthoring.Evaluate(receiver, up, focusing with { DerivativeX = new(-2, 0), DerivativeZ = new(0, -2) }, up, 1, 0);
        Check("finite-caustic-bound", float.IsFinite(strongest.Enhancement) && strongest.Enhancement <= options.MaximumEnhancement,
            "A near-singular footprint is finite and bounded by the explicit maximum enhancement.");
        var dark = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 0, 0);
        var half = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, .5f, .01f);
        Check("explicit-sun-visibility", dark.Enhancement == 0 && Near(half.Enhancement, focus.Enhancement * .5f),
            "The author supplies current cloud/shadow visibility; zero visibility cannot produce caustics.");
        Check("land-and-deep-zero", WaterCausticsAuthoring.Evaluate(receiver with { Y = .1f }, up, focusing, up, 1, 0).Enhancement == 0
            && WaterCausticsAuthoring.Evaluate(receiver with { Y = -20 }, up, focusing, up, 1, 0).Enhancement == 0,
            "Receivers on land and beyond the explicit depth envelope add no light.");
        Check("night-and-backface-zero", WaterCausticsAuthoring.Evaluate(receiver, up, focusing, -up, 1, 0).Enhancement == 0
            && WaterCausticsAuthoring.Evaluate(receiver, -up, focusing, up, 1, 0).Enhancement == 0,
            "Night and downward receiver normals cannot gain solar caustics.");
        var opaque = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 1, .01f, options with { Extinction = 4 });
        var clear = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 1, .01f, options with { Extinction = 0 });
        Check("path-extinction", opaque.Enhancement < focus.Enhancement && clear.Enhancement > focus.Enhancement,
            "Optical-path attenuation removes the pattern in murky water, rather than changing texture phase.");
        var broadSun = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 1, .01f, options with { SunAngularRadius = .1f });
        var far = WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 1, 5);
        Check("solar-and-pixel-footprint-filter", broadSun.Enhancement < focus.Enhancement && far.Enhancement == 0,
            "Finite solar angular radius and explicit pixel footprint suppress unresolved focusing.");
        var angledSun = Vector3.Normalize(new Vector3(.4f, .8f, -.2f));
        var angled = WaterCausticsAuthoring.Evaluate(receiver, up, focusing with { Slope = new(.3f, -.2f) }, angledSun, 1, .01f);
        Check("snell-direction", Near(angled.RefractedDirection.Length(), 1) && angled.RefractedDirection.Y < 0
            && Vector3.Distance(angled.RefractedDirection, focus.RefractedDirection) > .1f,
            "The same authored Sun and current wave slope alter the transmitted direction.");
        var tilted = Vector3.Normalize(new Vector3(.3f, 1, -.1f));
        var tiltedFlat = WaterCausticsAuthoring.Evaluate(receiver, tilted, flat, angledSun, 1, 0);
        Check("receiver-plane-baseline", Near(tiltedFlat.Jacobian, tiltedFlat.FlatJacobian) && tiltedFlat.Enhancement == 0,
            "Receiver inclination alone does not manufacture caustics; the flat ray map normalizes its baseline.");
        var shifted = WaterCausticsAuthoring.Evaluate(receiver + new Vector3(4, 0, -8), up, focusing, up, 1, .01f);
        Check("local-field-coordinate-contract", shifted == focus,
            "The helper uses explicitly supplied local wave derivatives; XZ changes affect results through those fields, with no hidden random or camera phase.");
        static float Height(Vector2 p) => .2f + .3f * p.X - .4f * p.Y + .5f * p.X * p.X + .2f * p.X * p.Y - .35f * p.Y * p.Y;
        var patch = WaterCausticsAuthoring.EvaluateHeightPatch(new(.25f, -.4f), .1f, Height);
        Check("height-patch-slope-hessian", Near(patch.Slope.X, .3f + .25f + .2f * -.4f, .0001f)
            && Near(patch.Slope.Y, -.4f + .2f * .25f - .7f * -.4f, .0001f)
            && Vector2.Distance(patch.DerivativeX, new(1, .2f)) < .0001f
            && Vector2.Distance(patch.DerivativeZ, new(.2f, -.7f)) < .0001f,
            "Six owned source-height samples recover an independent quadratic height field's slope and symmetric Hessian.");
        int reads = 0;
        _ = WaterCausticsAuthoring.EvaluateHeightPatch(Vector2.Zero, .5f, p => { reads++; return Height(p); });
        Check("height-read-cost", reads == 6, "The optional height patch evaluates exactly six heights; direct derivative input requires no sampled resource.");
        foreach (var kind in new[] { RenderShaderKind.Compute, RenderShaderKind.Color, RenderShaderKind.Material })
        {
            var b = new RenderShaderBuilder(kind); var g = b.Graph;
            var value = Declare(b, g.Constant(receiver, ShaderSemantic.WorldPosition), g.Constant(up, ShaderSemantic.WorldNormal),
                g.Constant(up, ShaderSemantic.WorldDirection));
            RenderShaderDefinition definition;
            if (kind == RenderShaderKind.Material)
            {
                var material = b.MaterialSurface();
                definition = b.BuildSurface("causticsMaterialFixture", material with { Emission = g.Scale(g.Constant(Vector3.One, ShaderSemantic.LinearColor), value) });
            }
            else definition = b.Build("causticsNumericFixture", g.Compose(kind == RenderShaderKind.Color
                ? g.Scale(g.Constant(Vector3.One, ShaderSemantic.LinearColor), value) : g.Broadcast(value), g.Constant(1f)));
            var generated = kind == RenderShaderKind.Compute ? ComputeShaderAuthoring.Generate(definition.Program)
                : ShaderCompiler.Generate(definition.Program, bindingAbi: kind == RenderShaderKind.Material ? MaterialShaderAuthoring.AbiFor(definition.Program) : ColorShaderAuthoring.AbiFor(definition.Program));
            Check("typed-stage-" + kind, generated.Success && definition.Program.Resources.Length == 0
                && definition.Program.NativeFunctions.Length == 9 && value.Semantic == ShaderSemantic.None,
                "The public helper declares nine shared pure Native functions and zero Resource/Pass/History for " + kind + ".");
            var parsed = ShaderProgram.ParseJson(definition.Program.CanonicalJson);
            Check("owned-ir-" + kind, parsed.IrSha256 == definition.Program.IrSha256 && parsed.CanonicalJson == definition.Program.CanonicalJson,
                "The same stage-specific owned IR roundtrips through the existing schema.");
        }
        var heightBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var hg = heightBuilder.Graph; int callbackCount = 0; bool heightCoordinatesHaveWorldMeaning = true;
        var shaderPatch = WaterCausticsAuthoring.SampleHeightPatch(heightBuilder, hg.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), .5f,
            (b, p) => { callbackCount++; heightCoordinatesHaveWorldMeaning &= p.Semantic == ShaderSemantic.WorldPosition; return b.Graph.Constant(0f); });
        var heightEnhancement = WaterCausticsAuthoring.SampleEnhancement(heightBuilder,
            hg.Constant(receiver, ShaderSemantic.WorldPosition), hg.Constant(up, ShaderSemantic.WorldNormal), shaderPatch,
            hg.Constant(up, ShaderSemantic.WorldDirection), hg.Constant(1f), hg.Constant(.01f));
        var heightDefinition = heightBuilder.Build("causticsHeightFixture", hg.Compose(hg.Broadcast(heightEnhancement), hg.Constant(1f)));
        Check("height-patch-shader-cost", callbackCount == 6 && heightCoordinatesHaveWorldMeaning && heightDefinition.Program.NativeFunctions.Length == 11
            && ComputeShaderAuthoring.Generate(heightDefinition.Program).Success,
            "The convenience entrance adds two reusable Native declarations and six explicit WorldPosition callback reads, with no resource allocation.");
        Reject("options-index", "WATER_CAUSTICS_OPTIONS", () => (options with { RefractiveIndex = 1 }).Validate());
        Reject("options-depth", "WATER_CAUSTICS_OPTIONS", () => (options with { MaximumDepth = options.DepthFadeStart }).Validate());
        Reject("spacing", "WATER_CAUSTICS_SPACING", () => WaterCausticsAuthoring.EvaluateHeightPatch(Vector2.Zero, 0, Height));
        Reject("cpu-nonfinite-wave", "WATER_CAUSTICS_INPUT", () => WaterCausticsAuthoring.Evaluate(receiver, up, focusing with { Height = float.NaN }, up, 1, 0));
        Reject("cpu-curvature-envelope", "WATER_CAUSTICS_INPUT", () => WaterCausticsAuthoring.Evaluate(receiver, up,
            focusing with { DerivativeX = new(1000, 0) }, up, 1, 0));
        Reject("cpu-direction-unit", "WATER_CAUSTICS_INPUT", () => WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up * 2, 1, 0));
        Reject("cpu-visibility-envelope", "WATER_CAUSTICS_INPUT", () => WaterCausticsAuthoring.Evaluate(receiver, up, focusing, up, 2, 0));
        var owner = new RenderShaderBuilder(RenderShaderKind.Compute); var foreign = new RenderShaderBuilder(RenderShaderKind.Compute);
        Reject("shader-owner", "SHADER_GRAPH_OWNER", () => Declare(owner,
            foreign.Graph.Constant(receiver, ShaderSemantic.WorldPosition), owner.Graph.Constant(up, ShaderSemantic.WorldNormal), owner.Graph.Constant(up, ShaderSemantic.WorldDirection)));
        var meaning = new RenderShaderBuilder(RenderShaderKind.Compute);
        Reject("shader-meaning", "WATER_CAUSTICS_MEANING", () => Declare(meaning,
            meaning.Graph.Constant(receiver), meaning.Graph.Constant(up, ShaderSemantic.WorldNormal), meaning.Graph.Constant(up, ShaderSemantic.WorldDirection)));
        var direction = new RenderShaderBuilder(RenderShaderKind.Compute);
        Reject("shader-unit-direction", "WATER_CAUSTICS_INPUT", () => Declare(direction,
            direction.Graph.Constant(receiver, ShaderSemantic.WorldPosition), direction.Graph.Constant(up, ShaderSemantic.WorldNormal), direction.Graph.Constant(up * 2, ShaderSemantic.WorldDirection)));
        var host = new RenderShaderBuilder(RenderShaderKind.Compute);
        Reject("height-callback-owner", "SHADER_GRAPH_OWNER", () => WaterCausticsAuthoring.SampleHeightPatch(host,
            host.Graph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), .5f, (_, _) => foreign.Graph.Constant(0f)));
        return checks.ToArray();

        ShaderExpr<ShaderFloat> Declare(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> p, ShaderExpr<ShaderFloat3> n, ShaderExpr<ShaderFloat3> sun)
        {
            var g = b.Graph;
            return WaterCausticsAuthoring.SampleEnhancement(b, p, n,
                new(g.Constant(0f), g.Constant(Vector2.Zero), g.Constant(new Vector2(-.8f, 0)), g.Constant(new Vector2(0, -.8f))),
                sun, g.Constant(1f), g.Constant(.01f));
        }
    }
}
