using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ShaderProgram SamplingCpuProgram(bool reverseResources = false)
    {
        var b = new ShaderGraphBuilder();
        ShaderSampled2D texture, buffer, depth;
        if (reverseResources) { depth = b.Depth2D("sceneDepth"); buffer = b.ColorBuffer("sceneColor"); texture = b.Texture2D("detail"); }
        else { texture = b.Texture2D("detail"); buffer = b.ColorBuffer("sceneColor"); depth = b.Depth2D("sceneDepth"); }
        var uv = b.Input<ShaderFloat2>("uv"); var lod = b.Uniform<ShaderFloat>("lod");
        var sampled = b.Sample(texture, uv, lod, new("Game/Sampling.cs", 12, Symbol: "SampleDetail"));
        var color = b.Sample(buffer, uv, b.Constant(0f));
        var deviceDepth = b.SampleDepth(depth, uv);
        return b.Build("sampleColor", b.Add(b.Scale(sampled, deviceDepth), b.Scale(color, b.Constant(.25f))));
    }

    private static void SamplingShaderCpuChecks()
    {
        void Rejected(string name, string code, Action action)
        {
            try { action(); }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == code, "Expected " + code + "; actual " + error.Diagnostic.Code); return; }
            catch (RenderContractException error) { Check(name, error.Code == code, "Expected " + code + "; actual " + error.Code); return; }
            throw new RenderContractException("VERIFY_REJECTION_" + name);
        }
        var legacyBuilder = new ShaderGraphBuilder();
        var legacy = legacyBuilder.Build("legacy", legacyBuilder.Constant(new Vector4(.25f, .5f, .75f, 1), ShaderSemantic.LinearColor));
        const string legacyJson = """{"schemaVersion":1,"stage":"compute","entryPoint":"legacy","outputNodeId":0,"nodes":[{"id":0,"operation":"Constant","type":"Float4","semantic":"LinearColor","arguments":[],"values":[0.25,0.5,0.75,1],"name":null}],"nativeFunctions":[]}""";
        Check("sampling-legacy-schema1-bytes", legacy.CanonicalJson == legacyJson && legacy.IrSchemaVersion == 1 && legacy.Resources.Length == 0,
            "Resource-free Compute canonical bytes and schema remain exactly the previous contract.");
        var graphicsBuilder = new ShaderGraphBuilder();
        var graphics = graphicsBuilder.Build("legacy", graphicsBuilder.Constant(new Vector4(.25f, .5f, .75f, 1), ShaderSemantic.LinearColor), ShaderStage.Fragment);
        Check("sampling-legacy-schema2-bytes", graphics.CanonicalJson == legacyJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":2").Replace("\"stage\":\"compute\"", "\"stage\":\"fragment\"") &&
            graphics.IrSchemaVersion == 2 && graphics.Resources.Length == 0, "Resource-free graphics retain the previous schema2 shape and bytes.");
        var legacyGenerated = ShaderCompiler.Generate(legacy);
        Check("sampling-legacy-generation", legacyGenerated.Success && !legacyGenerated.GeneratedSource.Contains("_engineSample_", StringComparison.Ordinal) &&
            legacyGenerated.SourceMap.Length == legacy.Nodes.Length && legacyGenerated.Manifest!.Capabilities.SequenceEqual(["compute", "float32"]),
            "No prototype or sampling capability is added to existing pure programs.");

        var program = SamplingCpuProgram(); var generated = ShaderCompiler.Generate(program, bindingAbi: ShaderGraphBuilder.SampledBindingAbi);
        var parsed = ShaderProgram.ParseJson(program.CanonicalJson);
        Check("sampling-schema3-resources", program.IrSchemaVersion == 3 && program.Resources.Select(r => r.Name).SequenceEqual(["detail", "sceneColor", "sceneDepth"]) &&
            program.Resources.Select(r => (r.Kind, r.Type, r.Semantic)).SequenceEqual([
                ("texture2D", ShaderValueType.Float4, ShaderSemantic.LinearColor), ("colorBuffer", ShaderValueType.Float4, ShaderSemantic.LinearColor),
                ("depth2D", ShaderValueType.Float, ShaderSemantic.None)]) && program.Parameters.Select(p => p.Name).SequenceEqual(["uv", "lod"]),
            "Resources are explicit canonical declarations and never become numeric function parameters.");
        Check("sampling-canonical-resource-order", SamplingCpuProgram(true).CanonicalJson == program.CanonicalJson,
            "Resource registration order does not change slots, canonical IR bytes or the IR hash.");
        Check("sampling-ir-roundtrip", parsed.CanonicalJson == program.CanonicalJson && parsed.IrSha256 == program.IrSha256 &&
            ShaderCompiler.Generate(parsed, bindingAbi: ShaderGraphBuilder.SampledBindingAbi).GeneratedSource == generated.GeneratedSource,
            "Schema3 parse validates and reconstructs the same sample operations and resource helper lowering.");
        var exportedResources = program.Resources; exportedResources[0] = exportedResources[0] with { Name = "mutated" };
        var exportedNodes = program.Nodes; exportedNodes.First(n => n.Operation == "Sample2D").Arguments[0] = 999;
        Check("sampling-public-isolation", program.Resources[0].Name == "detail" && program.CanonicalJson == parsed.CanonicalJson &&
            ShaderCompiler.Generate(program, bindingAbi: ShaderGraphBuilder.SampledBindingAbi).GeneratedSource == generated.GeneratedSource,
            "Public resource arrays and sample-node arrays cannot mutate the owned program.");
        Check("sampling-helper-lowering", generated.Success && generated.GeneratedSource.Contains("float4 _engineSample_detail(float2 uv, float lod);", StringComparison.Ordinal) &&
            generated.GeneratedSource.Contains("float _engineSample_sceneDepth(float2 uv, float lod);", StringComparison.Ordinal) &&
            generated.GeneratedSource.Contains("_engineSample_detail(_engineN0, _engineN1)", StringComparison.Ordinal) &&
            !generated.GeneratedSource.Contains("Texture2D<", StringComparison.Ordinal),
            "The compiler emits explicit helper prototypes/calls while the owning ABI supplies actual resources.");
        var sampleNode = program.Nodes.First(n => n.Operation == "Sample2D" && n.Name == "detail");
        var mapped = generated.SourceMap.Last(m => m.NodeId == sampleNode.Id);
        Check("sampling-source-map", mapped.Source.File == "Game/Sampling.cs" && mapped.Source.Symbol == "SampleDetail" &&
            generated.GeneratedSource.Split('\n')[mapped.GeneratedLineStart - 1].Contains("_engineSample_detail", StringComparison.Ordinal) &&
            generated.CompilerDiagnostic("fixture", mapped.GeneratedLineStart).NodeId == sampleNode.Id,
            "Prototype offsets retain correct generated-line-to-authored-sample diagnostics.");
        var arguments = new Dictionary<string, Vector4> { ["uv"] = new(.25f, .75f, 0, 0), ["lod"] = new(1.25f, 0, 0, 0) };
        var calls = new List<(string Name, Vector2 Uv, float Lod)>();
        var result = ShaderEvaluator.Evaluate(program, arguments, (name, uv, lod) =>
        {
            calls.Add((name, uv, lod));
            return name switch { "detail" => new(.2f, .4f, .8f, 1), "sceneColor" => new(1, .5f, .25f, 1), "sceneDepth" => new(.5f, 0, 0, 0), _ => throw new InvalidOperationException() };
        });
        Check("sampling-reference-resolver", calls.SequenceEqual([
            ("detail", new Vector2(.25f, .75f), 1.25f), ("sceneColor", new Vector2(.25f, .75f), 0f), ("sceneDepth", new Vector2(.25f, .75f), 0f)]) &&
            Vector4.Distance(result, new(.35f, .325f, .4625f, .75f)) < 1e-6f,
            "Trusted callback receives named UV/explicit LOD, including depth LOD0; existing expression math consumes typed results.");
        Rejected("sampling-reference-requires-resolver", "SHADER_REFERENCE_RESOURCE", () => ShaderEvaluator.Evaluate(program, arguments));
        Rejected("sampling-reference-result-finite", "SHADER_REFERENCE_NONFINITE", () => ShaderEvaluator.Evaluate(program, arguments, (_, _, _) => new(float.NaN, 0, 0, 1)));
        bool called = false;
        var nonfinite = new ShaderGraphBuilder(); var nonfiniteTexture = nonfinite.Texture2D("detail");
        var invalidUv = nonfinite.Divide(nonfinite.Constant(Vector2.One), nonfinite.Constant(Vector2.Zero));
        var invalidProgram = nonfinite.Build("badUv", nonfinite.Sample(nonfiniteTexture, invalidUv, nonfinite.Constant(0f)));
        Rejected("sampling-derived-uv-finite", "SHADER_REFERENCE_NONFINITE", () => ShaderEvaluator.Evaluate(invalidProgram, new Dictionary<string, Vector4>(), (_, _, _) => { called = true; return Vector4.One; }));
        Check("sampling-invalid-uv-before-resolver", !called, "Nonfinite derived UV is rejected before invoking a resource reference or any integer coordinate conversion.");
        var invalidLodBuilder = new ShaderGraphBuilder(); var invalidLodTexture = invalidLodBuilder.Texture2D("detail");
        var invalidLod = invalidLodBuilder.Divide(invalidLodBuilder.Constant(1f), invalidLodBuilder.Constant(0f));
        var invalidLodProgram = invalidLodBuilder.Build("badLod", invalidLodBuilder.Sample(invalidLodTexture, invalidLodBuilder.Constant(Vector2.Zero), invalidLod));
        Rejected("sampling-derived-lod-finite", "SHADER_REFERENCE_NONFINITE", () => ShaderEvaluator.Evaluate(invalidLodProgram, new Dictionary<string, Vector4>(), (_, _, _) => Vector4.One));

        var owner = new ShaderGraphBuilder(); var foreign = new ShaderGraphBuilder(); var foreignTexture = foreign.Texture2D("detail");
        var localTexture = owner.Texture2D("detail"); var localUv = owner.Constant(Vector2.Zero); var localLod = owner.Constant(0f);
        Rejected("sampling-resource-owner", "SHADER_RESOURCE_OWNER", () => owner.Sample(foreignTexture, localUv, localLod));
        Rejected("sampling-coordinate-owner", "SHADER_GRAPH_OWNER", () => owner.Sample(localTexture, foreign.Constant(Vector2.Zero), localLod));
        Rejected("sampling-depth-color-type", "SHADER_RESOURCE_TYPE", () => owner.SampleDepth(localTexture, localUv));
        Rejected("sampling-depth-generic-type", "SHADER_RESOURCE_TYPE", () => owner.Sample(owner.Depth2D("depth"), localUv, localLod));
        Rejected("sampling-resource-symbol-duplicate", "SHADER_SYMBOL_DUPLICATE", () => owner.Uniform<ShaderFloat4>("detail"));
        Rejected("sampling-resource-semantic-texture", "SHADER_RESOURCE_DECLARATION", () => new ShaderGraphBuilder().Texture2D("detail", ShaderSemantic.SrgbColor));
        Rejected("sampling-resource-semantic-buffer", "SHADER_RESOURCE_DECLARATION", () => new ShaderGraphBuilder().ColorBuffer("color", ShaderSemantic.None));
        var dataBuilder = new ShaderGraphBuilder(); var dataTexture = dataBuilder.Texture2D("data", ShaderSemantic.None);
        var dataProgram = dataBuilder.Build("dataSample", dataBuilder.Sample(dataTexture, dataBuilder.Constant(Vector2.Zero), dataBuilder.Constant(0f)));
        var encodedBuilder = new ShaderGraphBuilder(); var encodedBuffer = encodedBuilder.ColorBuffer("color", ShaderSemantic.SrgbColor);
        var encodedSample = encodedBuilder.Sample(encodedBuffer, encodedBuilder.Constant(Vector2.Zero), encodedBuilder.Constant(0f));
        var encodedProgram = encodedBuilder.Build("encodedSample", encodedSample);
        Check("sampling-data-and-encoded-meaning", dataProgram.OutputSemantic == ShaderSemantic.None && encodedProgram.OutputSemantic == ShaderSemantic.SrgbColor,
            "Data texture values and already encoded color-buffer values preserve their declared meaning.");
        Rejected("sampling-encoded-arithmetic", "SHADER_COLOR_SPACE", () => { var b = new ShaderGraphBuilder(); var h = b.ColorBuffer("encoded", ShaderSemantic.SrgbColor); var v = b.Sample(h, b.Constant(Vector2.Zero), b.Constant(0f)); b.Add(v, v); });
        var bounded = new ShaderGraphBuilder(); for (int i = 0; i < 8; i++) bounded.Texture2D("texture" + i);
        Rejected("sampling-resource-capacity", "SHADER_RESOURCE_BOUNDS", () => bounded.Depth2D("ninth"));
        Rejected("sampling-graphics-stage", "SHADER_SAMPLE_STAGE", () => { var b = new ShaderGraphBuilder(); var h = b.Texture2D("detail"); b.Build("graphics", b.Sample(h, b.Constant(Vector2.Zero), b.Constant(0f)), ShaderStage.Fragment); });
        Rejected("sampling-old-post-resource-reject", "POST_RESOURCE_UNSUPPORTED", () => PostShaderAuthoring.Validate(program));
        Rejected("sampling-old-material-resource-reject", "MATERIAL_RESOURCE_UNSUPPORTED", () => MaterialShaderAuthoring.Validate(program, MaterialShaderAuthoring.Vertex()));
        var wrongAbi = ShaderCompiler.Generate(program);
        Check("sampling-abi-gate", !wrongAbi.Success && wrongAbi.Diagnostics.Single().Code == "SHADER_SAMPLE_ABI", "Pure function and old resource ABI generation cannot silently lower sampling.");
        var missingCapability = ShaderCompiler.Generate(program, new(Capabilities: ["compute", "float32"]), ShaderGraphBuilder.SampledBindingAbi);
        Check("sampling-capability-gate", !missingCapability.Success && missingCapability.Diagnostics.Single().Code == "SHADER_CAPABILITY_REQUIRED",
            "An explicitly selected profile must declare explicit-LOD sampled2D support.");

        JsonNode Changed() => JsonNode.Parse(program.CanonicalJson)!;
        var changed = Changed(); changed["resources"]![0]!["kind"] = "textureCube";
        Rejected("sampling-ir-resource-kind", "SHADER_RESOURCE_DECLARATION", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["resources"]![0]!["name"] = "uv";
        Rejected("sampling-ir-symbol-collision", "SHADER_SYMBOL_DUPLICATE", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["resources"]![1]!["name"] = "detail";
        Rejected("sampling-ir-resource-duplicate", "SHADER_SYMBOL_DUPLICATE", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["nodes"]![sampleNode.Id]!["name"] = "missing";
        Rejected("sampling-ir-resource-missing", "SHADER_RESOURCE_UNDEFINED", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["nodes"]![sampleNode.Id]!["type"] = "Float"; changed["nodes"]![sampleNode.Id]!["semantic"] = "None";
        Rejected("sampling-ir-result-type", "SHADER_RESOURCE_TYPE", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        var depthSample = program.Nodes.Single(n => n.Operation == "Sample2D" && n.Name == "sceneDepth");
        changed = Changed(); changed["nodes"]![depthSample.Arguments[1]]!["values"]![0] = 1;
        Rejected("sampling-ir-depth-lod", "SHADER_DEPTH_LOD", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["resources"] = new JsonArray();
        Rejected("sampling-ir-empty-schema3", "SHADER_ASSET_BOUNDS", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["schemaVersion"] = 1;
        Rejected("sampling-ir-schema1-resource-field", "SHADER_ASSET_FIELD", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["stage"] = "fragment";
        Rejected("sampling-ir-schema3-stage", "SHADER_STAGE_UNSUPPORTED", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        changed = Changed(); changed["schemaVersion"] = 1; changed.AsObject().Remove("resources");
        Rejected("sampling-ir-undeclared-in-schema1", "SHADER_RESOURCE_UNDEFINED", () => ShaderProgram.ParseJson(changed.ToJsonString()));
        Rejected("sampling-ir-duplicate-json-field", "SHADER_ASSET_DUPLICATE", () => ShaderProgram.ParseJson(program.CanonicalJson.Insert(1, "\"resources\":[],")));
    }
}
