using System.Numerics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class OceanShaderComponentChecks
{
    private static readonly ShaderSourceSpan Source = new("<ocean-component-input>");
    public static int Main(string[] args)
    {
        if (args.Length != 1 || File.Exists(args[0])) return 2;
        var checks = new List<string>(); string? failure = null; int? catalogBytes = null;
        void Check(bool success, string name) { if (!success) throw new InvalidOperationException(name); checks.Add(name); }
        bool Reject(Action action, string code)
        {
            try { action(); return false; }
            catch (RenderContractException e) { return e.Code == code; }
            catch (ShaderBuildException e) { return e.Diagnostic.Code == code; }
        }
        try
        {
            foreach (float ground in new[] { -.7f, -2f, 0f, .4f })
            {
                var g = new ShaderGraphBuilder(); var input = EnvelopeInput(g, ground);
                var value = OceanShaderComponents.CreateDepthEnvelope(2f).Compose(g, input);
                var program = g.Build("envelope", Numeric(g, value));
                var legacyGraph = new ShaderGraphBuilder(); var legacyInput = EnvelopeInput(legacyGraph, ground);
                var legacy = legacyGraph.Build("envelope", Numeric(legacyGraph, LegacyEnvelope(legacyGraph, legacyInput, 2f)));
                Check(Arithmetic(program) == Arithmetic(legacy) && ComputeShaderAuthoring.Generate(program).GeneratedSource == ComputeShaderAuthoring.Generate(legacy).GeneratedSource,
                    "depth envelope retains the legacy operations, float bits, argument IDs and generated Source at ground=" + ground);
                double s = Math.Clamp(-(double)ground / 2, 0, 1), envelope = s * s * (3 - 2 * s), derivative = -3 * s * (1 - s);
                var expected = new Vector4((float)(envelope * .15), (float)(envelope * .4 + .15 * derivative * -.2), (float)(envelope * -.3 + .15 * derivative * .05), 1);
                Check(Vector4.Distance(ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4>()), expected) < 1e-6f,
                    "depth envelope agrees with an independent double product-rule reference at ground=" + ground);
                Check(program.NativeFunctions.Length == 0 && program.Resources.Length == 0 && g.InspectComponents().Single().SampleCalls == 0,
                    "depth envelope adds no Native or sampled resource at ground=" + ground);
            }
            foreach (bool normalize in new[] { false, true }) foreach (bool upward in new[] { false, true })
            {
                var g = new ShaderGraphBuilder(); var input = NormalInput(g);
                var value = OceanShaderComponents.CreateResidualNormal(normalize, upward).Compose(g, input);
                var program = g.Build("normal", Numeric(g, value));
                var legacyGraph = new ShaderGraphBuilder(); var legacyInput = NormalInput(legacyGraph);
                var legacy = legacyGraph.Build("normal", Numeric(legacyGraph, LegacyNormal(legacyGraph, legacyInput, normalize, upward)));
                Check(Arithmetic(program) == Arithmetic(legacy) && ComputeShaderAuthoring.Generate(program).GeneratedSource == ComputeShaderAuthoring.Generate(legacy).GeneratedSource,
                    "residual Normal retains legacy source structure for normalize=" + normalize + ",upward=" + upward);
                var basis = new Vector3(.3f, -.8f, -.2f); if (normalize) basis = Vector3.Normalize(basis);
                float y = upward ? MathF.Max(basis.Y, 0) : basis.Y;
                var expected = Vector3.Normalize(basis - new Vector3(-.4f, 0, .25f) * y);
                var actual = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4>());
                Check(Vector3.Distance(new(actual.X, actual.Y, actual.Z), expected) < 1e-6f,
                    "negative-Y Normal distinguishes signed and upward-only policies for normalize=" + normalize + ",upward=" + upward);
            }
            foreach (var shape in new[] { OceanFoamCoverageShape.Squared, OceanFoamCoverageShape.Boosted })
            {
                var component = OceanShaderComponents.CreateCoverageCore(shape); var g = new ShaderGraphBuilder(); var q = g.Constant(.6f, Source);
                var result = component.Compose(g, q); var sum = g.Add(result.Value, result.Value);
                Check(g.InspectComponents().Length == 1 && g.InspectComponents()[0].OutputNodeIds.Length == 2, "coverage exposes and retains both output roots for " + shape);
                var program = g.Build("coverage", Pair(g, result));
                var legacyGraph = new ShaderGraphBuilder(); var legacyResult = LegacyCoverage(legacyGraph, legacyGraph.Constant(.6f, Source), shape);
                _ = legacyGraph.Add(legacyResult.Value, legacyResult.Value);
                var legacy = legacyGraph.Build("coverage", Pair(legacyGraph, legacyResult));
                Check(Arithmetic(program) == Arithmetic(legacy) && ComputeShaderAuthoring.Generate(program).GeneratedSource == ComputeShaderAuthoring.Generate(legacy).GeneratedSource,
                    "coverage response preserves legacy Value and Derivative declarations for " + shape);
                var actual = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4>());
                float expectedValue = shape == OceanFoamCoverageShape.Squared ? .36f : .6f * (1.8f - .8f * .6f);
                float expectedDerivative = shape == OceanFoamCoverageShape.Squared ? 1.2f : 1.8f - 1.6f * .6f;
                Check(MathF.Abs(actual.X - expectedValue) < 1e-6f && MathF.Abs(actual.Y - expectedDerivative) < 1e-6f,
                    "coverage response has the expected independent value and derivative for " + shape);
                Check(program.Nodes.Single(n => n.Id == sum.NodeId).Arguments.SequenceEqual(new[] { result.Value.NodeId, result.Value.NodeId }), "returned coverage is explicitly reusable for " + shape);
                var anotherGraph = new ShaderGraphBuilder(); var another = component.Compose(anotherGraph, anotherGraph.Constant(.6f, Source));
                Check(another.Value.Type == ShaderValueType.Float && anotherGraph.InspectComponents().Length == 1, "same coverage component definition is reusable across owners for " + shape);
            }
            var opticalGraph = new ShaderGraphBuilder(); var opticalInput = OpticalInput(opticalGraph);
            var optical = OceanShaderComponents.CreateOpticalMicroSurface().Compose(opticalGraph, opticalInput);
            var opticalProgram = opticalGraph.Build("optical", Numeric(opticalGraph, optical.Position));
            var oldOpticalGraph = new ShaderGraphBuilder(); var oldOptical = LegacyOptical(oldOpticalGraph, OpticalInput(oldOpticalGraph));
            var oldOpticalProgram = oldOpticalGraph.Build("optical", Numeric(oldOpticalGraph, oldOptical.Position));
            Check(Arithmetic(opticalProgram) == Arithmetic(oldOpticalProgram) && optical.Normal.NodeId == oldOptical.Normal.NodeId
                && ComputeShaderAuthoring.Generate(opticalProgram).GeneratedSource == ComputeShaderAuthoring.Generate(oldOpticalProgram).GeneratedSource,
                "optical virtual surface keeps legacy point-first signed-Ny arithmetic and both output identities");
            Check(ShaderEvaluator.Evaluate(opticalProgram, new Dictionary<string, Vector4>()) == new Vector4(2, .65f, 3, 1), "optical virtual surface adds residual world-Y height to represented position");
            var exchangeGraph = new ShaderGraphBuilder(); var exchangeQ = exchangeGraph.Constant(.6f, Source);
            var squared = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared).Compose(exchangeGraph, exchangeQ);
            var boosted = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Boosted).Compose(exchangeGraph, exchangeQ);
            var exchanged = exchangeGraph.Build("exchange", Pair(exchangeGraph, new(squared.Value, boosted.Value)));
            var exchange = ShaderEvaluator.Evaluate(exchanged, new Dictionary<string, Vector4>());
            Check(exchange.Y > exchange.X && exchangeGraph.InspectComponents().Length == 2, "same typed coverage ports permit an explicit component exchange without shared hidden state");

            Check(Reject(() => OceanShaderComponents.CreateDepthEnvelope(float.NaN), "OCEAN_COMPONENT_DEPTH")
                && Reject(() => OceanShaderComponents.CreateDepthEnvelope(0), "OCEAN_COMPONENT_DEPTH"), "nonfinite or nonpositive host depth is rejected before Shader construction");
            Check(Reject(() => OceanShaderComponents.CreateDepthEnvelope(float.Epsilon), "OCEAN_COMPONENT_DEPTH_COEFFICIENT"), "positive depth whose baked float32 coefficient overflows is specifically rejected");
            Check(Reject(() => OceanShaderComponents.CreateCoverageCore((OceanFoamCoverageShape)99), "OCEAN_COMPONENT_COVERAGE_SHAPE"), "unknown static coverage policy is rejected");
            var negativeGraph = new ShaderGraphBuilder(); var valid = NormalInput(negativeGraph);
            Check(Reject(() => OceanShaderComponents.CreateResidualNormal().Compose(negativeGraph, valid with { BaseNormal = negativeGraph.Constant(Vector3.UnitY, ShaderSemantic.WorldPosition) }), "SHADER_COMPONENT_PORT_TYPE"),
                "world position cannot satisfy the world Normal port");
            Check(OceanShaderComponents.CreateResidualNormal().Compose(negativeGraph, valid).Semantic == ShaderSemantic.WorldNormal, "input meaning rejection retains the otherwise usable candidate");
            var wrongPositionGraph = new ShaderGraphBuilder(); var validOptical = OpticalInput(wrongPositionGraph);
            Check(Reject(() => OceanShaderComponents.CreateOpticalMicroSurface().Compose(wrongPositionGraph, validOptical with { Position = wrongPositionGraph.Constant(Vector3.One) }), "SHADER_COMPONENT_PORT_TYPE"),
                "untagged numeric vector cannot satisfy the world Position port");
            Check(Reject(() => OceanShaderComponents.CreateResidualNormal().Compose(new ShaderGraphBuilder(), valid), "SHADER_GRAPH_OWNER"), "another builder cannot consume the Normal input owner");
            var stageGraph = new ShaderGraphBuilder(); var staged = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared).Compose(stageGraph, stageGraph.Constant(.5f));
            Check(Reject(() => stageGraph.Build("badStage", Pair(stageGraph, staged), (ShaderStage)99), "SHADER_COMPONENT_STAGE"), "undeclared unknown Stage is rejected by the component contract");
            foreach (var stage in new[] { ShaderStage.Compute, ShaderStage.Vertex, ShaderStage.Fragment })
            {
                var arithmeticGraph = new ShaderGraphBuilder(); var arithmeticCoverage = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared).Compose(arithmeticGraph, arithmeticGraph.Constant(.5f));
                Check(arithmeticGraph.Build("arithmeticStage", Pair(arithmeticGraph, arithmeticCoverage), stage).Stage == stage,
                    "pure arithmetic declares " + stage + " support; this is not real Target certification");
            }
            string catalog = RenderingAuthoringCatalog.Write(); catalogBytes = Encoding.UTF8.GetByteCount(catalog);
            using var catalogJson = JsonDocument.Parse(catalog);
            Check(catalogBytes < 32768 && catalogJson.RootElement.GetProperty("apiVersion").GetString() == "render-authoring-v88",
                "current v88 default Catalog summary remains below the unchanged 32KiB bound");
            using var waterJson = JsonDocument.Parse(RenderingAuthoringCatalog.Write("pipeline.numeric-buffer"));
            var water = waterJson.RootElement.GetProperty("entries")[0];
            string publicApi = string.Join(";", water.GetProperty("publicApi").EnumerateArray().Select(e => e.GetString()));
            Check(water.GetProperty("publicApiComplete").GetBoolean()
                && new[] { "CreateDepthEnvelope", "CreateCoverageCore", "CreateResidualNormal", "CreateOpticalMicroSurface" }.All(publicApi.Contains)
                && water.GetProperty("documentation").EnumerateArray().Any(e => e.GetString() == "spec/ocean-shader-components-v1.md"),
                "complete selected water contract exposes all four factories and their public specification");
        }
        catch (Exception error) { failure = error.ToString(); }
        using var file = File.Create(args[0]); using var writer = new Utf8JsonWriter(file);
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
        writer.WriteString("scope", "New public ocean components only; SourceSpan-excluded arithmetic structure and generated Source comparisons, CPU numeric references, explicit options/owner/semantic/Stage rejection; no canonical-IR identity, GPU, performance or old-suite claim.");
        writer.WriteNumber("count", checks.Count); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        if (catalogBytes is { } bytes) writer.WriteNumber("catalogUtf8Bytes", bytes); else writer.WriteNull("catalogUtf8Bytes");
        if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure); writer.WriteEndObject(); writer.Flush();
        Console.WriteLine("Ocean Shader component checks: " + checks.Count + "; " + (failure is null ? "passed" : failure)); return failure is null ? 0 : 1;
    }
    private static OceanDepthEnvelopeInput EnvelopeInput(ShaderGraphBuilder g, float ground)
        => new(g.Constant(new Vector3(.15f, .4f, -.3f), source: Source), g.Constant(ground, Source), g.Constant(new Vector3(-.2f, 0, .05f), source: Source));
    private static OceanResidualNormalInput NormalInput(ShaderGraphBuilder g)
        => new(g.Constant(new Vector3(.3f, -.8f, -.2f), ShaderSemantic.WorldNormal, Source), g.Constant(new Vector3(.15f, -.4f, .25f), source: Source));
    private static OceanOpticalMicroSurfaceInput OpticalInput(ShaderGraphBuilder g)
    { var point = g.Constant(new Vector3(2, .5f, 3), ShaderSemantic.WorldPosition, Source); var normal = NormalInput(g); return new(point, normal.BaseNormal, normal.ResidualHeightGradient); }
    private static ShaderExpr<ShaderFloat4> Numeric(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> value)
        => g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Dot(value, g.Constant(Vector3.UnitX))),
            g.Scale(g.Constant(Vector3.UnitY), g.Dot(value, g.Constant(Vector3.UnitY)))), g.Scale(g.Constant(Vector3.UnitZ), g.Dot(value, g.Constant(Vector3.UnitZ)))), g.Constant(1f));
    private static ShaderExpr<ShaderFloat4> Pair(ShaderGraphBuilder g, OceanFoamCoverageResult value)
        => g.Compose(g.Add(g.Scale(g.Constant(Vector3.UnitX), value.Value), g.Scale(g.Constant(Vector3.UnitY), value.Derivative)), g.Constant(1f));
    private static string Arithmetic(ShaderProgram p) => p.Stage + ":" + p.OutputNodeId + ":" + p.OutputSemantic + ";" + string.Join(";", p.Nodes.Select(n => n.Id + ":" + n.Operation + ":" + n.Type + ":" + n.Semantic + ":" + n.Name
        + ":" + string.Join(",", n.Arguments) + ":" + string.Join(",", n.Values.Select(v => BitConverter.SingleToInt32Bits(v).ToString("X8", CultureInfo.InvariantCulture)))))
        + ";Native=" + p.NativeFunctions.Length + ";Resources=" + p.Resources.Length;

    // Legacy expression bodies copied from the relevant Tidal C# authoring helpers before extraction.
    // These compare declared arithmetic, not source bytes or a canonical IR hash; numerical checks above are separate.
    private static ShaderExpr<ShaderFloat3> LegacyEnvelope(ShaderGraphBuilder g, OceanDepthEnvelopeInput i, float depth)
    {
        var s = g.Saturate(g.Scale(i.GroundHeight, g.Constant(-1f / depth))); var oneMinus = g.Subtract(g.Constant(1f), s);
        var envelope = g.Multiply(g.Multiply(s, s), g.Subtract(g.Constant(3f), g.Multiply(g.Constant(2f), s)));
        var derivative = g.Multiply(g.Multiply(s, oneMinus), g.Constant(-6f / depth));
        var height = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitX)); var sx = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitY)); var sz = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitZ));
        var ax = g.Multiply(derivative, g.Dot(i.GroundGradient, g.Constant(Vector3.UnitX))); var az = g.Multiply(derivative, g.Dot(i.GroundGradient, g.Constant(Vector3.UnitZ)));
        var h = g.Multiply(envelope, height); var x = g.Add(g.Multiply(envelope, sx), g.Multiply(height, ax)); var z = g.Add(g.Multiply(envelope, sz), g.Multiply(height, az));
        return g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), h), g.Scale(g.Constant(Vector3.UnitY), x)), g.Scale(g.Constant(Vector3.UnitZ), z));
    }
    private static ShaderExpr<ShaderFloat3> LegacyNormal(ShaderGraphBuilder g, OceanResidualNormalInput i, bool normalize, bool upward)
    {
        var p = i.ResidualHeightGradient; var n = i.BaseNormal;
        var slope = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal), g.Dot(p, g.Constant(Vector3.UnitY))), g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Dot(p, g.Constant(Vector3.UnitZ))));
        var basis = normalize ? g.Scale(n, g.Pow(g.Max(g.Dot(n, n), g.Constant(1e-12f)), g.Constant(-.5f))) : n;
        var combined = g.Subtract(basis, g.Scale(slope, upward ? g.Max(g.Dot(basis, g.Constant(Vector3.UnitY)), g.Constant(0f)) : g.Dot(basis, g.Constant(Vector3.UnitY))));
        return g.Scale(combined, g.Pow(g.Max(g.Dot(combined, combined), g.Constant(1e-12f)), g.Constant(-.5f)));
    }
    private static OceanFoamCoverageResult LegacyCoverage(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> q, OceanFoamCoverageShape shape)
        => shape == OceanFoamCoverageShape.Boosted ? new(g.Multiply(q, g.Subtract(g.Constant(1.8f), g.Scale(q, g.Constant(.8f)))), g.Subtract(g.Constant(1.8f), g.Scale(q, g.Constant(1.6f)))) : new(g.Multiply(q, q), g.Scale(q, g.Constant(2f)));
    private static ShaderOceanRenderedSurfaceSample LegacyOptical(ShaderGraphBuilder g, OceanOpticalMicroSurfaceInput i)
    {
        var r = i.ResidualHeightGradient;
        var p = g.Add(i.Position, g.Scale(g.Constant(Vector3.UnitY), g.Dot(r, g.Constant(Vector3.UnitX))));
        var slope = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal), g.Dot(r, g.Constant(Vector3.UnitY))), g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Dot(r, g.Constant(Vector3.UnitZ))));
        var combined = g.Subtract(i.Normal, g.Scale(slope, g.Dot(i.Normal, g.Constant(Vector3.UnitY))));
        return new(p, g.Scale(combined, g.Pow(g.Max(g.Dot(combined, combined), g.Constant(1e-12f)), g.Constant(-.5f))));
    }
}
