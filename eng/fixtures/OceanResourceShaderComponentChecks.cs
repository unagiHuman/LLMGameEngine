using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class OceanResourceShaderComponentChecks
{
    private static readonly ShaderSourceSpan Source = new("<ocean-resource-component-input>");
    public static int Main(string[] args)
    {
        if (args.Length != 1 || File.Exists(args[0])) return 2;
        var checks = new List<string>(); string? failure = null;
        void Check(bool success, string name) { if (!success) throw new InvalidOperationException(name); checks.Add(name); }
        bool Reject(Action action, string code)
        {
            try { action(); return false; }
            catch (RenderContractException e) { return e.Code == code; }
            catch (ShaderBuildException e) { return e.Diagnostic.Code == code; }
        }
        try
        {
            var atlas = FoamDetailTexture.Create(32, 731);
            var periodic = OceanResourceShaderComponents.CreatePeriodicFoamSample(.7f);
            var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
            var input = SampleInput(b, atlas); var value = periodic.Compose(g, input);
            var doubled = g.Add(value, value); var receipt = g.InspectComponents().Single();
            var program = g.Build("periodic", doubled);
            var oldBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var old = oldBuilder.Graph;
            var oldInput = SampleInput(oldBuilder, atlas);
            var oldValue = old.Sample(oldInput.Texture, old.Scale(oldInput.MaterialCoordinate, old.Constant(1f / .7f)), oldInput.Lod);
            var oldProgram = old.Build("periodic", old.Add(oldValue, oldValue));
            Check(Structure(program) == Structure(oldProgram)
                && ComputeShaderAuthoring.Generate(program).GeneratedSource == ComputeShaderAuthoring.Generate(oldProgram).GeneratedSource,
                "periodic reader preserves direct Scale/Sample node order, argument IDs, float bits, real resource and generated Source; SourceSpan excluded");
            Vector2 expectedUv = new Vector2(-.7f, .23f) * (1f / .7f); int calls = 0;
            var actual = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4>(), (name, uv, lod) =>
            {
                Check(name == "detail" && uv == expectedUv && lod == 1.5f, "CPU reference receives the supplied owned resource, tile UV and existing LOD");
                calls++; return atlas.Texture.Sample(uv, lod);
            });
            Check(actual == atlas.Texture.Sample(expectedUv, 1.5f) * 2 && calls == 1,
                "explicit return reuse samples the owned CPU atlas once; this does not certify GPU filtering");
            Check(receipt.SampleCalls == 1 && receipt.NativeCalls == 0 && receipt.Resources.SequenceEqual(new[] { "detail" })
                && program.Parameters.Length == 0 && program.NativeFunctions.Length == 0 && program.Resources.Length == 1,
                "periodic reader exposes its one real read and creates no hidden parameter, Native or resource");
            Check(program.Nodes.Single(n => n.Id == doubled.NodeId).Arguments.SequenceEqual(new[] { value.NodeId, value.NodeId }),
                "returned periodic sample can feed multiple consumers using the same node");
            var reusedBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
            var reused = periodic.Compose(reusedBuilder.Graph, SampleInput(reusedBuilder, atlas));
            Check(reused.Semantic == ShaderSemantic.None && reusedBuilder.Graph.InspectComponents().Single().SampleCalls == 1,
                "periodic definition is reusable on another owner with an explicit new input binding");

            var exchangeGraph = new ShaderGraphBuilder(); var coordinate = exchangeGraph.Constant(Vector2.Zero, source: Source); var lodValue = exchangeGraph.Constant(0f, Source);
            var firstTexture = exchangeGraph.Texture2D("first", ShaderSemantic.None); var secondTexture = exchangeGraph.Texture2D("second", ShaderSemantic.None);
            var first = periodic.Compose(exchangeGraph, new(firstTexture, coordinate, lodValue));
            var second = periodic.Compose(exchangeGraph, new(secondTexture, coordinate, lodValue));
            var exchanged = exchangeGraph.Build("exchange", exchangeGraph.Add(first, second));
            var names = new List<string>(); _ = ShaderEvaluator.Evaluate(exchanged, new Dictionary<string, Vector4>(), (name, _, _) => { names.Add(name); return Vector4.One; });
            Check(names.SequenceEqual(new[] { "first", "second" }) && exchangeGraph.InspectComponents().SelectMany(r => r.Resources).SequenceEqual(names),
                "an explicit same-contract resource exchange reads and diagnoses the chosen handles");
            Check(Reject(() => OceanResourceShaderComponents.CreatePeriodicFoamSample(0), "OCEAN_COMPONENT_TILE_SIZE")
                && Reject(() => OceanResourceShaderComponents.CreatePeriodicFoamSample(float.NaN), "OCEAN_COMPONENT_TILE_SIZE")
                && Reject(() => OceanResourceShaderComponents.CreatePeriodicFoamSample(float.Epsilon), "OCEAN_COMPONENT_TILE_COEFFICIENT"),
                "invalid static tile and overflowing reciprocal are rejected before Shader construction");
            var negative = new ShaderGraphBuilder(); var uvInput = negative.Constant(Vector2.Zero); var mip = negative.Constant(0f);
            Check(Reject(() => periodic.Compose(negative, new(negative.Texture2D("color"), uvInput, mip)), "SHADER_COMPONENT_RESOURCE_TYPE"),
                "linear color texture cannot impersonate the numerical Data texture port");
            Check(Reject(() => periodic.Compose(negative, new(negative.StorageBuffer("buffer"), uvInput, mip)), "SHADER_COMPONENT_RESOURCE_TYPE"),
                "numeric storage buffer cannot impersonate the texture2D port");
            Check(Reject(() => periodic.Compose(negative, new(new ShaderGraphBuilder().Texture2D("detail", ShaderSemantic.None), uvInput, mip)), "SHADER_RESOURCE_OWNER"),
                "same-name foreign texture is rejected before executing the reader");
            var ownedTexture = negative.Texture2D("owned", ShaderSemantic.None);
            Check(Reject(() => periodic.Compose(negative, new(ownedTexture, new ShaderGraphBuilder().Constant(Vector2.Zero), mip)), "SHADER_GRAPH_OWNER"),
                "foreign coordinate expression is rejected independently of the owned resource");
            Check(periodic.Compose(negative, new(ownedTexture, uvInput, mip)).Semantic == ShaderSemantic.None,
                "resource/input contract rejection leaves the otherwise usable candidate intact");
            var wrongStage = new ShaderGraphBuilder(); var staged = periodic.Compose(wrongStage,
                new(wrongStage.Texture2D("detail", ShaderSemantic.None), wrongStage.Constant(Vector2.Zero), wrongStage.Constant(0f)));
            Check(Reject(() => wrongStage.Build("vertex", staged, ShaderStage.Vertex), "SHADER_COMPONENT_STAGE"),
                "resource reader does not silently declare unsupported Vertex sampling");
            foreach (var stage in new[] { ShaderStage.Compute, ShaderStage.Fragment })
            {
                var stageBuilder = new RenderShaderBuilder(stage == ShaderStage.Compute ? RenderShaderKind.Compute : RenderShaderKind.Material);
                var stageOutput = periodic.Compose(stageBuilder.Graph, SampleInput(stageBuilder, atlas));
                var stageProgram = stage == ShaderStage.Compute
                    ? stageBuilder.Graph.Build("supported", stageOutput)
                    : stageBuilder.Graph.BuildSurface("supported", stageBuilder.MaterialSurface() with {
                        Roughness = stageBuilder.Graph.Dot(stageBuilder.Graph.Rgb(stageOutput), stageBuilder.Graph.Constant(Vector3.UnitX)) });
                Check(stageProgram.Stage == stage && (stage != ShaderStage.Fragment || stageProgram.SurfaceOutputs is not null),
                    "reader uses the existing " + stage + (stage == ShaderStage.Fragment ? " opaque Surface" : " numeric output") + " route; real Target certification remains separate");
            }

            var options = new WaterFoamMaterialDetailOptions { PatchWorldSize = 1.2f, BubbleWorldSize = .3f, MaximumAgeCoverageLoss = .4f };
            var materialComponent = OceanResourceShaderComponents.CreateMaterialFoamDetail(options);
            var materialBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var materialInput = MaterialInput(materialBuilder, atlas);
            var materialOutput = materialComponent.Compose(materialBuilder.Graph, materialInput);
            var materialProgram = materialBuilder.Graph.Build("material", Finish(materialBuilder.Graph, materialOutput));
            var legacyMaterialBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var legacyMaterialInput = MaterialInput(legacyMaterialBuilder, atlas);
            var legacyMaterialOutput = legacyMaterialInput.Binding.SampleMaterialCoverage(legacyMaterialInput.Material, legacyMaterialInput.MaterialFootprint, options);
            var legacyMaterialProgram = legacyMaterialBuilder.Graph.Build("material", Finish(legacyMaterialBuilder.Graph, legacyMaterialOutput));
            Check(Structure(materialProgram) == Structure(legacyMaterialProgram)
                && ComputeShaderAuthoring.Generate(materialProgram).GeneratedSource == ComputeShaderAuthoring.Generate(legacyMaterialProgram).GeneratedSource,
                "material wrapper retains all legacy arithmetic, Native bodies/signatures, guard, real binding and generated Source; SourceSpan excluded");
            var materialReceipt = materialBuilder.Graph.InspectComponents().Single();
            Check(materialReceipt.SampleCalls == 2 && materialReceipt.NativeCalls == 3 && materialReceipt.Resources.SequenceEqual(new[] { "materialDetail" })
                && materialProgram.NativeFunctions.Length == 2 && materialProgram.Resources.Length == 1 && materialProgram.Parameters.Length == 0,
                "material detail keeps two reads, three calls to two existing Native functions and one explicit resource");
            Check(materialProgram.NativeFunctions.Single(n => n.Name == "waterFoamMaterialDetailCoverage").Expression.Contains("asfloat(2143289344)", StringComparison.Ordinal)
                && materialProgram.NativeFunctions.Single(n => n.Name == "waterFoamMaterialDetailCoverage").Expression.Contains("coverage<=1.0", StringComparison.Ordinal),
                "material wrapper retains finite/range failure signaling; no guard is pruned or replaced");
            var twiceBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var twiceInput = MaterialInput(twiceBuilder, atlas);
            _ = materialComponent.Compose(twiceBuilder.Graph, twiceInput); var twiceOutput = materialComponent.Compose(twiceBuilder.Graph, twiceInput);
            var twiceProgram = twiceBuilder.Graph.Build("twice", Finish(twiceBuilder.Graph, twiceOutput));
            Check(twiceProgram.NativeFunctions.Length == 2 && twiceProgram.Resources.Length == 1 && twiceBuilder.Graph.InspectComponents().Length == 2
                && twiceProgram.Nodes.Count(n => n.Operation == "Sample2D") == 4,
                "repeated material Compose reuses declarations but retains independent reads and unused authored output");
            var anotherAtlas = FoamDetailTexture.Create(64, 924);
            var otherBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var otherInput = MaterialInput(otherBuilder, anotherAtlas);
            var otherOutput = materialComponent.Compose(otherBuilder.Graph, otherInput);
            var otherProgram = otherBuilder.Graph.Build("metadata", Finish(otherBuilder.Graph, otherOutput));
            var otherLegacyBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var otherLegacyInput = MaterialInput(otherLegacyBuilder, anotherAtlas);
            var otherLegacyOutput = otherLegacyInput.Binding.SampleMaterialCoverage(otherLegacyInput.Material, otherLegacyInput.MaterialFootprint, options);
            var otherLegacyProgram = otherLegacyBuilder.Graph.Build("metadata", Finish(otherLegacyBuilder.Graph, otherLegacyOutput));
            var metadataNodes = otherProgram.Nodes;
            var metadataCoverage = metadataNodes.Single(n => n.Operation == "Native" && n.Name == "waterFoamMaterialDetailCoverage");
            Check(Structure(otherProgram) == Structure(otherLegacyProgram)
                && metadataNodes.Where(n => n.Operation == "Native" && n.Name == "waterFoamMaterialDetailLod")
                    .All(n => metadataNodes.Single(v => v.Id == n.Arguments[2]).Values[0] == 64f)
                && metadataNodes.Single(n => n.Id == metadataCoverage.Arguments[7]).Values[3] == anotherAtlas.BubbleMean,
                "same material definition reads resolution and BubbleMean from each explicit input Binding, not a captured earlier asset");
            var foreignBindingBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var foreignInput = MaterialInput(foreignBindingBuilder, atlas);
            var currentBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var currentInput = MaterialInput(currentBuilder, atlas);
            Check(Reject(() => materialComponent.Compose(currentBuilder.Graph, currentInput with { Binding = foreignInput.Binding }), "SHADER_RESOURCE_OWNER"),
                "material Binding resource owner is checked even when its numerical values belong to the current graph");
            Check(Reject(() => OceanResourceShaderComponents.CreateMaterialFoamDetail(options with { BubbleWorldSize = 0 }), "WATER_FOAM_MATERIAL_DETAIL_OPTIONS"),
                "static material options are validated at factory creation");
            var badBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var badInput = MaterialInput(badBuilder, atlas, 1.1f);
            Check(Reject(() => materialComponent.Compose(badBuilder.Graph, badInput), "WATER_FOAM_MATERIAL_DETAIL_INPUT")
                && Reject(() => badBuilder.Graph.Build("failed", badBuilder.Graph.Constant(Vector4.One)), "SHADER_COMPONENT_CONSTRUCTION_FAILED"),
                "known invalid material range retains the legacy specific error and marks only this failed candidate unusable");
        }
        catch (Exception error) { failure = error.ToString(); }
        using var file = File.Create(args[0]); using var writer = new Utf8JsonWriter(file);
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
        writer.WriteString("scope", "Only two new resource ocean components: SourceSpan-excluded source structure and generated Source, owned CPU atlas sample reference, ports/owner/Stage/options and explicit reuse/exchange. Native expressions are compared, not executed as CLR. No GPU, performance, full Target, canonical IR identity or old-suite claim.");
        writer.WriteNumber("count", checks.Count); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure); writer.WriteEndObject(); writer.Flush();
        Console.WriteLine("Ocean resource Shader components: " + checks.Count + "; " + (failure is null ? "passed" : failure)); return failure is null ? 0 : 1;
    }
    private static OceanPeriodicFoamSampleInput SampleInput(RenderShaderBuilder b, FoamDetailTexture atlas)
        => new(b.Texture("detail", atlas.Texture), b.Graph.Constant(new Vector2(-.7f, .23f), source: Source), b.Graph.Constant(1.5f, Source));
    private static OceanMaterialFoamDetailInput MaterialInput(RenderShaderBuilder b, FoamDetailTexture atlas, float coverage = .65f)
    {
        var binding = WaterFoamDetailAuthoring.Bind(b, atlas, "materialDetail"); var g = b.Graph;
        return new(binding, new(g.Constant(coverage, Source), g.Constant(3.4f, Source), g.Constant(new Vector2(-.7f, .23f), source: Source)), g.Constant(.03f, Source));
    }
    private static ShaderExpr<ShaderFloat4> Finish(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> value)
        => g.Compose(g.Broadcast(value, Source), g.Constant(1f, Source), Source);
    private static string Structure(ShaderProgram p)
        => p.EntryPoint + ":" + p.IrSchemaVersion + ":" + p.Stage + ":" + p.OutputNodeId + ":" + p.OutputSemantic
        + ":" + p.UsesOutlinedComputeValidation + ":" + p.UsesComputeConstantProofs + ":" + string.Join(",", p.OutlinedComputeNativeFunctions)
        + ":Surface=" + p.SurfaceOutputs + ":Pair=" + p.ComputePairOutputs
        + ";Parameters=" + string.Join(";", p.Parameters.Select(v => v.Name + ":" + v.Type + ":" + v.Semantic + ":" + v.Kind))
        + ";" + string.Join(";", p.Nodes.Select(n => n.Id + ":" + n.Operation + ":" + n.Type + ":" + n.Semantic + ":" + n.Name
            + ":" + string.Join(",", n.Arguments) + ":" + string.Join(",", n.Values.Select(v => BitConverter.SingleToInt32Bits(v).ToString("X8", CultureInfo.InvariantCulture)))))
        + ";Resources=" + string.Join(";", p.Resources.Select(r => r.Name + ":" + r.Kind + ":" + r.Type + ":" + r.Semantic))
        + ";Native=" + string.Join(";", p.NativeFunctions.Select(n => n.Name + ":" + n.ReturnType + ":" + n.ReturnSemantic + ":" + n.Expression
            + ":" + string.Join(",", n.Parameters.Select(a => a.Name + ":" + a.Type + ":" + a.Semantic)) + ":" + string.Join(",", n.Stages) + ":" + string.Join(",", n.RequiredCapabilities)));
}
