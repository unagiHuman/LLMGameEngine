using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class WaterFoamDetailApiChecks
{
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new("foam-detail-api-" + name, passed, detail));
            if (!passed) throw new RenderContractException("FOAM_DETAIL_API_VERIFY_" + name);
        }
        void Reject(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, error.Message); return; }
            catch (RenderContractException error) { Check(name, error.Code == code, error.Message); return; }
            Check(name, false, "Invalid foam detail input was accepted.");
        }
        static bool Near(float a, float b, float tolerance = .00001f) => MathF.Abs(a - b) <= tolerance;
        var texture = FoamDetailTexture.Create(128, 731); var repeat = FoamDetailTexture.Create(128, 731);
        var other = FoamDetailTexture.Create(128, 732);
        Check("deterministic-seed", texture.ContentSha256 == repeat.ContentSha256 && texture.ContentSha256 != other.ContentSha256,
            "A seed produces exact owned texels; another seed authors a different pattern without external randomness.");
        Check("data-sampler", texture.Texture.ColorSpace == TextureColorSpace.Data && texture.Texture.Filter == TextureFilter.Linear
            && texture.Texture.Address == TextureAddress.Repeat && texture.Texture.MipCount == 8 && texture.Texture.LogicalBytes == 87380,
            "The 128-square asset has eight area mips, linear/trilinear filtering and numerical Repeat samples.");
        var pixels = texture.Texture.Rgba;
        Check("cellular-detail-range", pixels.Where((_, i) => i % 4 == 0).Distinct().Count() > 100
            && pixels.Where((_, i) => i % 4 == 1).Distinct().Count() > 100
            && pixels.Where((_, i) => i % 4 == 3).All(b => b == 255)
            && texture.PatchMean is > .05f and < .9f && texture.BubbleMean is > .1f and < .9f,
            "Broad patch and bubble channels contain graded cellular detail and a finite nonzero area average.");
        var payload = texture.Save(); var restored = FoamDetailTexture.Load(payload);
        Check("owned-payload-roundtrip", payload.SequenceEqual(restored.Save()) && texture.ContentSha256 == restored.ContentSha256
            && texture.PatchMean == restored.PatchMean && texture.BubbleMean == restored.BubbleMean,
            "FTX2 restores pixels, sampler and identical area mips without retaining the procedural generator.");
        pixels[0] ^= 255; payload[^1] ^= 255;
        Check("owned-export", texture.Texture.Rgba[0] != pixels[0] && texture.Save()[^1] != payload[^1],
            "Pixel and saved exports do not expose mutable backing arrays.");
        bool periodic = true;
        foreach (float lod in new[] { 0f, 1.3f, 4.8f, 7f })
        {
            var uv = new Vector2(-.371f, .897f);
            periodic &= Vector4.Distance(texture.Texture.Sample(uv, lod), texture.Texture.Sample(uv + new Vector2(2, -3), lod)) < .0001f;
            periodic &= Vector4.Distance(texture.Texture.Sample(new(0, .37f), lod), texture.Texture.Sample(new(1, .37f), lod)) < .0001f;
        }
        Check("seamless-repeat-mips", periodic, "Repeat sampling remains periodic through fractional mips and tile boundaries.");
        var options = new WaterFoamDetailOptions(); var p = new Vector3(.34f, 1.8f, -.72f); var flow = new Vector2(.6f, -.3f);
        Check("zero-coverage-exact", WaterFoamDetailAuthoring.Evaluate(texture, p, 0, flow, 1.7f, .002f, options) == 0
            && WaterFoamDetailAuthoring.Evaluate(texture, p, 0, flow, -1.7f, 5, options) == 0,
            "Coverage is a multiplicative shape of the supplied field; it cannot create foam from zero.");
        Check("disabled-shapes-exact", WaterFoamDetailAuthoring.Evaluate(texture, p, .73f, flow, 1.7f, .002f,
            options with { BreakupStrength = 0, BubbleStrength = 0 }) == .73f,
            "Disabling both explicit strengths preserves the supplied coverage without a hidden additive source.");
        float low = 1, high = 0; bool bounded = true; int survivingHigh = 0, survivingLow = 0;
        for (int i = 0; i < 64; i++)
        {
            var position = new Vector3(i * .17f, 0, i * -.13f);
            float value = WaterFoamDetailAuthoring.Evaluate(texture, position, .8f, flow, i * .071f, .001f, options);
            low = MathF.Min(low, value); high = MathF.Max(high, value); bounded &= float.IsFinite(value) && value is >= 0 and <= .8f;
            var erosion = options with { BreakupStrength = 1, BubbleStrength = 0 };
            if (WaterFoamDetailAuthoring.Evaluate(texture, position, .8f, Vector2.Zero, 0, 0, erosion) > .04f) survivingHigh++;
            if (WaterFoamDetailAuthoring.Evaluate(texture, position, .2f, Vector2.Zero, 0, 0, erosion) > .01f) survivingLow++;
        }
        Check("bounded-spatial-breakup", bounded && high - low > .15f,
            "The owned pattern varies coverage across world positions while remaining finite and below its source envelope.");
        Check("coverage-decay-opens-holes", survivingLow < survivingHigh,
            "Reducing source coverage erodes surviving cellular islands, rather than uniformly dimming the same stationary patch. Surviving=" + survivingHigh + "/" + survivingLow);
        var xflow = Vector2.UnitX; var a = WaterFoamDetailAuthoring.Coordinates(texture, Vector3.Zero, xflow, .7f, .001f, options);
        var x = WaterFoamDetailAuthoring.Coordinates(texture, Vector3.UnitX, xflow, .7f, .001f, options);
        var z = WaterFoamDetailAuthoring.Coordinates(texture, Vector3.UnitZ, xflow, .7f, .001f, options);
        Check("directional-inverse-stretch", Near(a.Stretch, 1.8f) && Near((x.PatchUvA - a.PatchUvA).Length(), 1 / (options.PatchWorldSize * a.Stretch))
            && Near((z.PatchUvA - a.PatchUvA).Length(), 1 / options.PatchWorldSize),
            "Along-flow UV change is reduced by the declared stretch; the perpendicular world scale stays unchanged.");
        var stillA = WaterFoamDetailAuthoring.Coordinates(texture, p, Vector2.Zero, -18, .01f, options);
        var stillB = WaterFoamDetailAuthoring.Coordinates(texture, p, Vector2.Zero, 23, .01f, options);
        Check("zero-flow-world-anchor", stillA.PatchUvA == stillB.PatchUvA && stillA.PatchUvB == stillB.PatchUvB && stillA.Stretch == 1
            && Near(WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, Vector2.Zero, -18, .01f),
                WaterFoamDetailAuthoring.Evaluate(texture, new(p.X, 900, p.Z), .7f, Vector2.Zero, 23, .01f)),
            "A still field stays anchored in world X/Z with no orientation singularity or dependence on world Y.");
        float maximumResetJump = 0;
        foreach (float reset in new[] { -4f, -2f, 0f, 2f, 4f })
        {
            float before = WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, flow, reset - .00001f, .002f, options);
            float after = WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, flow, reset + .00001f, .002f, options);
            maximumResetJump = MathF.Max(maximumResetJump, MathF.Abs(after - before));
        }
        Check("staggered-reset-continuity", maximumResetJump < .001f,
            "Each donor reset occurs at zero donor weight; the other phase remains visible. Maximum sampled jump=" + maximumResetJump);
        var fine = WaterFoamDetailAuthoring.Coordinates(texture, p, flow, .7f, .0001f, options);
        var medium = WaterFoamDetailAuthoring.Coordinates(texture, p, flow, .7f, .12f, options);
        var far = WaterFoamDetailAuthoring.Coordinates(texture, p, flow, .7f, 10, options);
        Check("explicit-footprint-filter", fine.BubbleAverageBlend == 0 && medium.BubbleAverageBlend > 0 && medium.BubbleAverageBlend < 1
            && far.BubbleAverageBlend == 1 && fine.BubbleLod < medium.BubbleLod && far.PatchLod == 7 && far.BubbleLod == 7,
            "The supplied world pixel diameter selects conservative mips and resolves tiny bubbles toward their owned area average.");
        float expectedFar = .7f * (1 - options.BreakupStrength + texture.PatchMean * options.BreakupStrength)
            * (1 - options.BubbleStrength + texture.BubbleMean * options.BubbleStrength);
        Check("distant-area-average", Near(WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, flow, .7f, 10, options), expectedFar)
            && expectedFar > 0 && expectedFar < .7f,
            "Unresolved detail preserves average coverage rather than disappearing or filling a solid white band.");
        Reject("resolution-power-two", "WATER_FOAM_DETAIL_RESOLUTION", () => FoamDetailTexture.Create(96));
        Reject("resolution-bound", "WATER_FOAM_DETAIL_RESOLUTION", () => FoamDetailTexture.Create(512));
        Reject("invalid-options", "WATER_FOAM_DETAIL_OPTIONS", () => (options with { MaximumStretch = .5f }).Validate());
        Reject("invalid-time-option", "WATER_FOAM_DETAIL_OPTIONS", () => (options with { FlowPeriodSeconds = float.NaN }).Validate());
        Reject("invalid-world", "WATER_FOAM_DETAIL_INPUT", () => WaterFoamDetailAuthoring.Evaluate(texture, new(float.NaN), .7f, flow, 1, .1f));
        Reject("invalid-coverage", "WATER_FOAM_DETAIL_INPUT", () => WaterFoamDetailAuthoring.Evaluate(texture, p, 1.01f, flow, 1, .1f));
        Reject("invalid-flow", "WATER_FOAM_DETAIL_INPUT", () => WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, new(33, 0), 1, .1f));
        Reject("invalid-time", "WATER_FOAM_DETAIL_INPUT", () => WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, flow, float.PositiveInfinity, .1f));
        Reject("invalid-footprint", "WATER_FOAM_DETAIL_INPUT", () => WaterFoamDetailAuthoring.Evaluate(texture, p, .7f, flow, 1, -.1f));

        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var binding = WaterFoamDetailAuthoring.Bind(b, texture);
        var point = g.Constant(p, ShaderSemantic.WorldPosition);
        var result = binding.SampleCoverage(point, g.Constant(.7f), g.Constant(flow), g.Constant(1.7f), g.Constant(.002f));
        var result2 = binding.SampleCoverage(point, g.Constant(.8f), g.Constant(flow), g.Constant(.5f), g.Constant(.012f));
        var definition = b.Build("foamDetailFixture", g.Compose(g.Constant(Vector3.Zero), g.Lerp(result, result2, g.Constant(.5f))));
        var generated = ComputeShaderAuthoring.Generate(definition.Program);
        Check("compute-source-generation", generated.Success, string.Join(";", generated.Diagnostics.Select(d => d.Code)));
        Check("shared-ir-budget", definition.Program.NativeFunctions.Length == 4 && definition.Program.Resources.Length == 1
            && definition.Program.NativeFunctions.All(f => f.Expression.Length <= 4096 && f.Expression.Count(c => c == '(') <= 64)
            && definition.HistoryClockUniforms.Count == 0,
            "Repeated reads reuse four Native contracts and one owned Data texture without allocating a pass, History or clock.");
        Check("existing-json-roundtrip", ShaderProgram.ParseJson(definition.Program.CanonicalJson).IrSha256 == definition.Program.IrSha256,
            "The expression uses the existing strict Shader IR serialization contract.");
        Check("source-provenance", generated.SourceMap.Any(s => s.Source.File == "<WaterFoamDetailAuthoring>" && s.Source.Symbol == "waterFoamDetailCoverage"),
            "Compiler diagnostics identify the public helper instead of a sample-specific backend branch.");
        var owner = new RenderShaderBuilder(RenderShaderKind.Compute); var og = owner.Graph;
        var ob = WaterFoamDetailAuthoring.Bind(owner, texture);
        Reject("foreign-owner", "SHADER_GRAPH_OWNER", () => ob.SampleCoverage(point, og.Constant(.7f), og.Constant(flow), og.Constant(1f), og.Constant(.1f)));
        Reject("world-position-meaning", "WATER_FOAM_DETAIL_MEANING", () => ob.SampleCoverage(og.Constant(p), og.Constant(.7f), og.Constant(flow), og.Constant(1f), og.Constant(.1f)));
        Reject("constant-coverage-envelope", "WATER_FOAM_DETAIL_INPUT", () => ob.SampleCoverage(og.Constant(p, ShaderSemantic.WorldPosition), og.Constant(2f), og.Constant(flow), og.Constant(1f), og.Constant(.1f)));
        var material = new RenderShaderBuilder(RenderShaderKind.Material); var surface = material.MaterialSurface(); var mg = material.Graph;
        var materialDetail = WaterFoamDetailAuthoring.SampleCoverage(material, texture, mg.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition),
            mg.Constant(.7f), mg.Constant(flow), mg.Constant(1.7f), mg.Constant(.002f));
        var fragment = material.BuildSurface("foamDetailSurface", surface with { Roughness = materialDetail });
        var fragmentGenerated = ShaderCompiler.Generate(fragment.Program, bindingAbi: MaterialShaderAuthoring.AbiFor(fragment.Program));
        Check("material-fragment-generation", fragmentGenerated.Success && fragment.Samples.Count == 1
            && fragment.Program.Resources.Single().Semantic == ShaderSemantic.None,
            "The same typed Data helper generates on Material Fragment with its owned binding.");
        return checks.ToArray();
    }
}
