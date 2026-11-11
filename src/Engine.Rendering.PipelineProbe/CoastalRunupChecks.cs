using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // CPU reference, typed IR and source-generation checks only. No cooker, Vulkan owner or GPU readback is created.
    private static void CoastalRunupCpuChecks()
    {
        var options = new CoastalRunupOptions { SourceMaximumHeightDisplacement = 1, SourceMaximumSlope = 1,
            SourceMaximumHeightRate = 1, RunupGain = 2, MaximumRunupHeight = .6f, MaximumBackwashDepth = .3f,
            ShorewardDirection = Vector2.UnitY, MinimumBeachSlope = .02f, MaximumFlowSpeed = 4 };
        var slope = new Vector2(.1f, .2f); var wave = new CoastalRunupWave(.2f, new(.04f, .06f), .1f);
        var deep = CoastalRunupAuthoring.Evaluate(Vector3.Zero, -2, slope, wave, options);
        Check("coastal-runup-deep-source-fallback", deep.SurfaceHeight == wave.Height && deep.HeightGradient == wave.Gradient
            && deep.CoastalWeight == 0 && deep.Flow == Vector2.Zero,
            "Valid deep water preserves the supplied offshore height/gradient; the authored shore flow vanishes.");
        var rising = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave with { Height = .1f }, options);
        var retreating = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave with { Height = .09f, HeightRate = -.1f }, options);
        var dry = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave with { Height = .03f, HeightRate = -.1f }, options);
        Check("coastal-runup-signed-land-arrival-retreat", rising.SurfaceHeight > .12f && rising.Thickness > 0 && rising.Contact == 1
            && rising.Flow.Y > 0 && retreating.Thickness > 0 && retreating.Flow.Y < 0 && retreating.SurfaceHeight < rising.SurfaceHeight
            && dry.Thickness == 0 && dry.Contact == 0 && dry.Flow == Vector2.Zero,
            "Positive signed land gets water from the bounded excursion; the same phase gives backwash and returns to exactly dry contact.");
        var capped = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave with { Height = .4f }, options);
        var backwash = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave with { Height = -.4f }, options);
        Check("coastal-runup-excursion-envelope", capped.SurfaceHeight == options.MaximumRunupHeight && capped.HeightGradient == Vector2.Zero
            && capped.Flow == Vector2.Zero && backwash.SurfaceHeight >= -options.MaximumBackwashDepth,
            "The authored high/low caps bound height; cap derivatives are defined as zero on the fully coastal side.");
        var boundary = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope,
            wave with { Height = options.MaximumRunupHeight / options.RunupGain }, options);
        var still = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .12f, slope, wave,
            options with { MaximumRunupHeight = 0, MaximumBackwashDepth = 0 });
        Check("coastal-runup-degenerate-cap-and-boundary", boundary.HeightGradient == Vector2.Zero && boundary.Flow == Vector2.Zero
            && still.SurfaceHeight == options.MeanWaterHeight && still.Thickness == 0 && still.Flow == Vector2.Zero,
            "The declared zero derivative also applies at a cap boundary; zero excursion envelopes remain finite and dry on signed land.");
        var film = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .19f, slope, wave with { Height = .1f }, options);
        Check("coastal-runup-thin-film-shared-contact", film.Thickness > 0 && film.Thickness < options.ContactThickness
            && film.Contact > 0 && film.Contact < 1 && film.Flow.Length() <= options.MaximumFlowSpeed * film.Contact + .00001f,
            "Thin-film contact and flow use the same positive thickness and a bounded smooth coverage.");

        const float ground = -.35f, step = .0005f;
        var blend = CoastalRunupAuthoring.Evaluate(Vector3.Zero, ground, slope, wave, options); float maxGradientError = 0;
        foreach (var axis in new[] { Vector2.UnitX, Vector2.UnitY })
        {
            float dh = Vector2.Dot(wave.Gradient, axis) * step, dg = Vector2.Dot(slope, axis) * step;
            float hi = CoastalRunupAuthoring.Evaluate(Vector3.Zero, ground + dg, slope, wave with { Height = wave.Height + dh }, options).SurfaceHeight;
            float lo = CoastalRunupAuthoring.Evaluate(Vector3.Zero, ground - dg, slope, wave with { Height = wave.Height - dh }, options).SurfaceHeight;
            maxGradientError = MathF.Max(maxGradientError, MathF.Abs((hi - lo) / (2 * step) - Vector2.Dot(blend.HeightGradient, axis)));
        }
        Check("coastal-runup-blend-full-gradient", blend.CoastalWeight > 0 && blend.CoastalWeight < 1 && maxGradientError < .0002f,
            "Central differences vary both signed terrain and offshore height through the transition; maximum=" + maxGradientError);
        var bounds = options.ExpandBounds(new(new(-2, -.1f, -3), new(2, .1f, 3))); bool bounded = true;
        for (int i = 0; i <= 32; i++)
        {
            var value = CoastalRunupAuthoring.Evaluate(Vector3.Zero, -2 + 3f * i / 32, slope,
                wave with { Height = -1 + 2f * i / 32 }, options);
            bounded &= float.IsFinite(value.SurfaceHeight) && value.SurfaceHeight >= bounds.Minimum.Y && value.SurfaceHeight <= bounds.Maximum.Y;
        }
        Check("coastal-runup-conservative-y-bounds", bounded && bounds.Minimum.X == -2 && bounds.Maximum.Z == 3,
            "The Y envelope covers source fallback and capped swash while preserving the source horizontal bounds.");
        CoastalRunupWave At(float time) => wave with { Height = .2f * MathF.Sin(time), HeightRate = .2f * MathF.Cos(time) };
        var original = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .02f, slope, At(.2f), options);
        _ = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .02f, slope, At(8), options);
        _ = CoastalRunupAuthoring.Evaluate(Vector3.Zero, .02f, slope, At(-.1f), options);
        Check("coastal-runup-stateless-time-correspondence", original == CoastalRunupAuthoring.Evaluate(Vector3.Zero, .02f, slope, At(.2f), options),
            "The complete same-time source reproduces exactly after a gap and rewind; this helper owns no clock or cached state.");
        Reject("coastal-runup-invalid-direction", () => (options with { ShorewardDirection = Vector2.Zero }).Validate());
        Reject("coastal-runup-invalid-blend", () => (options with { OffshoreBlendDepth = options.CoastBlendDepth }).Validate());
        Reject("coastal-runup-nonfinite-ground", () => CoastalRunupAuthoring.Evaluate(Vector3.Zero, float.NaN, slope, wave, options));
        Reject("coastal-runup-source-envelope", () => CoastalRunupAuthoring.Evaluate(Vector3.Zero, ground, slope, wave with { Height = 2 }, options));
        Reject("coastal-runup-source-rate", () => CoastalRunupAuthoring.Evaluate(Vector3.Zero, ground, slope, wave with { HeightRate = float.PositiveInfinity }, options));
        Reject("coastal-runup-deep-invalid-source", () => CoastalRunupAuthoring.Evaluate(Vector3.Zero, -2, slope, wave with { Height = float.NaN }, options));

        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var world = g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition); var gh = g.Constant(ground); var gg = g.Constant(slope);
        var shaderWave = new ShaderCoastalRunupWave(g.Constant(wave.Height), g.Constant(wave.Gradient), g.Constant(wave.HeightRate));
        var sample = CoastalRunupAuthoring.SampleExpressions(b, world, gh, gg, shaderWave, options);
        var second = CoastalRunupAuthoring.SampleExpressions(b, world, gh, gg, shaderWave, options with { RunupGain = 1.5f });
        var definition = b.Build("coastalRunupFixture", g.Lerp(sample.Signal, second.Signal, g.Constant(.5f)));
        var program = definition.Program; var generated = ComputeShaderAuthoring.Generate(program);
        Check("coastal-runup-public-ir-budgets", generated.Success && program.Resources.Length == 0 && program.NativeFunctions.Length == 4
            && program.NativeFunctions.All(n => n.Expression.Length <= 4096 && n.Expression.Count(c => c == '(') <= 64)
            && definition.HistoryClockUniforms.Count == 0 && ShaderProgram.ParseJson(program.CanonicalJson).IrSha256 == program.IrSha256,
            "Repeated public composition reuses four Native declarations, no resource/history/clock, and strict owned IR; diagnostic=" + generated.Diagnostics.FirstOrDefault()?.Code);
        var declaredBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var dg2 = declaredBuilder.Graph;
        var numericPosition = dg2.Constant(new Vector3(1, 0, 2));
        var declaredPosition = dg2.DeclareWorldPosition(numericPosition);
        var declaredSample = CoastalRunupAuthoring.SampleExpressions(declaredBuilder, declaredPosition,
            dg2.Constant(ground), dg2.Constant(slope),
            new(dg2.Constant(wave.Height), dg2.Constant(wave.Gradient), dg2.Constant(wave.HeightRate)), options);
        var declaredProgram = declaredBuilder.Build("declaredWorldRunup", declaredSample.Signal).Program;
        Check("coastal-explicit-world-position-ir", declaredPosition.Semantic == ShaderSemantic.WorldPosition
            && ComputeShaderAuthoring.Generate(declaredProgram).Success
            && ShaderProgram.ParseJson(declaredProgram.CanonicalJson).IrSha256 == declaredProgram.IrSha256,
            "The explicit author assertion connects numerical position to runup and survives owned IR round-trip.");
        var wrongGraph = new ShaderGraphBuilder(); var wrongPosition = wrongGraph.Constant(Vector3.Zero, ShaderSemantic.ViewPosition);
        string? wrongCode = null; try { wrongGraph.DeclareWorldPosition(wrongPosition); } catch (ShaderBuildException e) { wrongCode = e.Diagnostic.Code; }
        Check("coastal-explicit-world-reject-view", wrongCode == "SHADER_WORLD_POSITION_DECLARATION",
            "View coordinates are not silently retagged as world coordinates.");
        var otherGraph = new ShaderGraphBuilder(); string? ownerCode = null;
        try { otherGraph.DeclareWorldPosition(wrongGraph.Constant(Vector3.Zero)); } catch (ShaderBuildException e) { ownerCode = e.Diagnostic.Code; }
        Check("coastal-explicit-world-reject-foreign", ownerCode == "SHADER_GRAPH_OWNER", "The graph still owns the asserted value.");
        var cb = new RenderShaderBuilder(RenderShaderKind.Compute); var cg = cb.Graph;
        var position = cg.Constant(new Vector3(1, .1f, 2));
        var temporalSurface = new OceanSurfaceTemporalExpressions(new(position, cg.Constant(Vector3.UnitX), cg.Constant(Vector3.UnitZ)), cg.Constant(Vector3.Zero));
        var coastal = OceanCoastalSurfaceAuthoring.SampleExpressions(cb, temporalSurface, cg.DeclareWorldPosition(position),
            cg.Constant(ground), cg.Constant(slope), options);
        var coastalProgram = cb.Build("explicitCoastalGeometry", cg.Compose(coastal.Surface.Surface.Position, cg.Constant(1f))).Program;
        Check("coastal-explicit-world-film-geometry", coastal.Surface.Surface.Position.Semantic == ShaderSemantic.None
            && ComputeShaderAuthoring.Generate(coastalProgram).Success
            && ShaderProgram.ParseJson(coastalProgram.CanonicalJson).IrSha256 == coastalProgram.IrSha256,
            "Runup and film accept an explicit corresponding world position while geometry remains numeric/local.");
        var foreign = new RenderShaderBuilder(RenderShaderKind.Compute); var owner = new RenderShaderBuilder(RenderShaderKind.Compute); var og = owner.Graph;
        ShaderReject("coastal-runup-foreign-source-owner", () => CoastalRunupAuthoring.SampleExpressions(owner,
            og.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), og.Constant(0f), og.Constant(slope),
            new(foreign.Graph.Constant(0f), og.Constant(wave.Gradient), og.Constant(0f)), options));
        Reject("coastal-runup-explicit-compute-stage", () => CoastalRunupAuthoring.SampleExpressions(new(RenderShaderKind.Material),
            world, gh, gg, shaderWave, options));
        Check("coastal-runup-original-foam-api-arity", typeof(WaterFoamAuthoring).GetMethods().Any(m => m.Name == "Build" && m.GetParameters().Length == 5)
            && typeof(WaterFoamAuthoring).GetMethods().Any(m => m.Name == "BuildCoast" && m.GetParameters().Length == 6),
            "Original public method arities remain alongside the explicit per-texel-flow overloads.");
        var fb = new RenderShaderBuilder(RenderShaderKind.Compute); var fg = fb.Graph;
        var donor = WaterFoamAuthoring.PerTexelDonorUv(fb, fg.Input<ShaderFloat2>("uv"), fg.Constant(new Vector2(.4f, -.2f)), fg.Constant(.1f),
            new WaterFoamOptions { Size = new(8, 4), MaximumFlowSpeed = .5f });
        fg.RegisterNative(new("coastalFlowFixture", ShaderValueType.Float4, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
            "float4(uv,0.0,1.0)", [ShaderStage.Compute], ["float32"]));
        var flowProgram = fb.Build("coastalFlowFixtureMain", fg.Call<ShaderFloat4>("coastalFlowFixture", null, ShaderValue.From(donor))).Program;
        var checkedDonor = flowProgram.NativeFunctions.Single(n => n.Name == "waterFoamDonorUv");
        Check("coastal-runup-opt-in-flow-guard", ComputeShaderAuthoring.Generate(flowProgram).Success && checkedDonor.Parameters.Length == 5
            && checkedDonor.Expression.Contains("all(abs(flow)<=maximumFlow)", StringComparison.Ordinal)
            && checkedDonor.Expression.Contains("asfloat(2143289344)", StringComparison.Ordinal),
            "The actual opt-in donor uses current per-texel velocity and an explicit component envelope; NaN/Inf/out-of-envelope values produce invalid output.");
        Reject("coastal-runup-flow-invalid-envelope", () => (new WaterFoamOptions { MaximumFlowSpeed = float.NaN }).Validate());

        var reusableGraph = new ShaderGraphBuilder();
        var reusable = new ShaderNativeFunction("coastalReusableGameFunction", ShaderValueType.Float4, ShaderSemantic.None,
            [new("v", ShaderValueType.Float4)], "v", [ShaderStage.Compute], ["float32"])
        { Source = new("<GameCoastalRecipe>", Symbol: "firstCallsite") };
        reusableGraph.EnsureNative(reusable);
        reusableGraph.EnsureNative(reusable with { Source = new("<GameCoastalRecipe>", Symbol: "secondCallsite") });
        string? RejectedNativeCode(Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { return error.Diagnostic.Code; }
            return null;
        }
        Check("coastal-runup-public-native-contract-conflict",
            RejectedNativeCode(() => reusableGraph.EnsureNative(reusable with { Expression = "v*2.0" })) == "SHADER_NATIVE_CONFLICT",
            "A game-authored reusable function cannot replace an existing name with a different explicit expression contract.");
        var reusableProgram = reusableGraph.Build("coastalReusableGameMain", reusableGraph.Call<ShaderFloat4>(reusable.Name, null,
            ShaderValue.From(reusableGraph.Constant(Vector4.One))));
        Check("coastal-runup-public-native-identical-reuse", reusableProgram.NativeFunctions.Length == 1
            && ComputeShaderAuthoring.Generate(reusableProgram).Success,
            "Two public registrations of the same game function contract keep one Native declaration, including distinct callsite provenance.");
        Check("coastal-runup-public-native-frozen-registration",
            RejectedNativeCode(() => reusableGraph.EnsureNative(reusable with { Name = "coastalReusableLateFunction" })) == "SHADER_GRAPH_FROZEN",
            "Public EnsureNative cannot register a new declaration after Build has frozen the graph.");
    }
}
