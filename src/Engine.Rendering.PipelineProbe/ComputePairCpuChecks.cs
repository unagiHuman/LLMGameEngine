using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void ComputePairCpuChecks()
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var g = shader.Graph;
        var parameter = shader.Uniform("pairValue", new Vector4(2f, 3f, 4f, 5f));
        g.RegisterNative(new("pairShared", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4)], "value*value+float4(0.25,0.5,0.75,1.0)",
            [ShaderStage.Compute], ["float32"]));
        var shared = g.Call<ShaderFloat4>("pairShared", null, ShaderValue.From(parameter.Expression));
        var first = g.Add(shared, g.Constant(Vector4.One));
        var second = g.Scale(shared, g.Constant(2f));
        var definition = shader.BuildComputePair("pairWitness", new("scatteringDepth", first), new("transmittance", second));
        var program = definition.Program; var pair = program.ComputePairOutputs!;
        var generated = ComputeShaderAuthoring.Generate(program);
        Check("compute-pair-public-typed-roots", program.IrSchemaVersion == 19 && program.OutputNodeId == first.NodeId
            && pair.First == new ShaderComputeOutputNode("scatteringDepth", first.NodeId)
            && pair.Second == new ShaderComputeOutputNode("transmittance", second.NodeId),
            "Two ordered named Float4/None roots share one publicly authored Compute graph.");
        Check("compute-pair-single-shared-evaluation", generated.Success
            && program.Nodes.Count(n => n.Operation == "Native" && n.Name == "pairShared") == 1
            && PairOccurrences(generated.GeneratedSource, "pairShared(_engineN") == 1
            && generated.SourceMap.Any(m => m.NodeId == shared.NodeId),
            "The common nonlinear calculation has one graph node and one emitted call with source-map provenance.");
        Check("compute-pair-owned-manifest", generated.Manifest!.ComputePairOutputs == pair
            && generated.Manifest.BindingAbi == ComputeShaderAuthoring.BindingAbi + "-pair-v1"
            && generated.Manifest.Capabilities.Contains(ComputeShaderAuthoring.PairCapability)
            && generated.ManifestJson.Contains("\"computePairOutputs\":", StringComparison.Ordinal),
            "The package identifies both outputs and the explicit paired Compute capability.");
        var changed = definition.WithParameter(parameter, new Vector4(1f, 2f, 3f, 4f));
        Check("compute-pair-uniform-update-identity", changed.Program.IrSha256 == program.IrSha256
            && changed.Program.ComputePairOutputs == pair && changed.Uniforms["pairValue"][0] == 1f
            && definition.Uniforms["pairValue"][0] == 2f,
            "An owned uniform-value update preserves the pair recipe and the old definition.");
        var restored = ShaderProgram.ParseJson(program.CanonicalJson);
        Check("compute-pair-ir-owned-roundtrip", restored.CanonicalJson == program.CanonicalJson
            && restored.IrSha256 == program.IrSha256 && restored.ComputePairOutputs == pair,
            "IR19 roundtrips the exact ordered names, roots and dependency identity.");
        var wrapped = ComputeShaderAuthoring.Wrap(program, generated);
        Check("compute-pair-one-call-two-stores", PairOccurrences(wrapped, "=pairWitness(") == 1
            && wrapped.Contains("[[vk::binding(4,0)]] RWStructuredBuffer<uint> secondOutputValues;", StringComparison.Ordinal)
            && !wrapped.Contains("StructuredBuffer<float> auxValues;", StringComparison.Ordinal)
            && wrapped.Contains("secondOutputValues[index+3]=_engineComputeSecondBits.w;", StringComparison.Ordinal),
            "One dispatch invocation returns both vectors; existing storage slots 2 and 4 receive all eight components.");
        Check("compute-pair-all-components-finite", wrapped.Contains("!_engineSampleFinite(_engineComputeResult)||!_engineSampleFinite(_engineComputeSecondResult)", StringComparison.Ordinal)
            && wrapped.Contains("_engineComputeBits=_engineComputePairInvalid?uint4(0x7fc00000u)", StringComparison.Ordinal)
            && wrapped.Contains("_engineComputeSecondBits=_engineComputePairInvalid?uint4(0x7fc00000u)", StringComparison.Ordinal),
            "A shared monotonic node guard and both complete float4 roots poison both stores on invalid results.");
        var packed = ComputeShaderAuthoring.Generate(program, true);
        Check("compute-pair-packed-abi-order", packed.Success
            && packed.Manifest!.BindingAbi.EndsWith("-pair-v1-packed-buffer-v1", StringComparison.Ordinal)
            && ComputeShaderAuthoring.IsBindingAbi(packed.Manifest.BindingAbi)
            && ComputeShaderAuthoring.UsesPairOutputs(packed.Manifest.BindingAbi)
            && ComputeShaderAuthoring.WithoutPairOutputs(ComputeShaderAuthoring.WithoutPackedBuffers(packed.Manifest.BindingAbi)) == ComputeShaderAuthoring.BindingAbi
            && ComputeShaderAuthoring.Wrap(program, packed).Contains("uint index=(tid.y*p.outWidth+tid.x)*4;", StringComparison.Ordinal),
            "Packed input sampling remains compatible; both paired outputs keep explicit four-component storage.");
        {
            var cubeGraph = new ShaderGraphBuilder();
            var cube = cubeGraph.SampleCube(cubeGraph.TextureCube("pairCube"),
                cubeGraph.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), cubeGraph.Constant(0f));
            cubeGraph.RegisterNative(new("pairCubeViewNumeric", ShaderValueType.Float4, ShaderSemantic.None,
                [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition)],
                "float4(color.rgb+abs(eye)*0.001,color.a)", [ShaderStage.Compute], ["float32"]));
            var numeric = cubeGraph.Call<ShaderFloat4>("pairCubeViewNumeric", null, ShaderValue.From(cube), ShaderValue.From(RenderViewShader.Eye(cubeGraph)));
            var cubeProgram = cubeGraph.BuildComputePair("pairCubeView", new("first", numeric), new("second", cubeGraph.Scale(numeric, cubeGraph.Constant(2f))));
            var cubeGenerated = ComputeShaderAuthoring.Generate(cubeProgram, true);
            Check("compute-pair-cube-view-composition", cubeGenerated.Success
                && cubeGenerated.Manifest!.BindingAbi.EndsWith("-cube-v1-pair-v1-packed-buffer-v1", StringComparison.Ordinal)
                && ShaderProgram.ParseJson(cubeProgram.CanonicalJson).CanonicalJson == cubeProgram.CanonicalJson
                && ComputeShaderAuthoring.Wrap(cubeProgram, cubeGenerated).Contains("[[vk::binding(5,0)]] TextureCube<float4> sampleResource0;", StringComparison.Ordinal),
                "IR19 composes current View, HDR Cube and packed input ABI without shifting sampled slots.");
        }
        {
            var conditionalGraph = new ShaderGraphBuilder();
            var sampled = conditionalGraph.SampleWhen(conditionalGraph.StorageBuffer("pairConditionalInput"),
                conditionalGraph.Input<ShaderFloat2>("uv"), conditionalGraph.Constant(0f), conditionalGraph.Constant(false), conditionalGraph.Constant(Vector4.One));
            var conditional = conditionalGraph.BuildComputePair("pairConditional", new("first", sampled), new("second", conditionalGraph.Scale(sampled, conditionalGraph.Constant(2f))));
            var conditionalGenerated = ComputeShaderAuthoring.Generate(conditional);
            Check("compute-pair-conditional-sampling", conditionalGenerated.Success
                && ComputeShaderAuthoring.Wrap(conditional, conditionalGenerated).Contains("void _engineConditionalCoordinates(float2 uv,float lod){", StringComparison.Ordinal)
                && ShaderProgram.ParseJson(conditional.CanonicalJson).CanonicalJson == conditional.CanonicalJson,
                "IR19 retains guarded conditional sampling definitions and schema checks alongside the paired roots.");
        }

        Check("compute-pair-explicit-abi-required", !ShaderCompiler.Generate(program).Success
            && !ShaderCompiler.Generate(program, bindingAbi: ComputeShaderAuthoring.BindingAbi).Success,
            "A paired program cannot silently use a function or single-output ABI.");
        Check("compute-pair-capability-required", !ShaderCompiler.Generate(program,
            new(Capabilities: ["compute", "float32"]), ComputeShaderAuthoring.AbiFor(program)).Success,
            "An explicitly declared target without paired Compute support is rejected.");
        Reject("compute-pair-color-entrance", () => ColorShaderAuthoring.Validate(program));
        Reject("compute-pair-post-entrance", () => PostShaderAuthoring.Validate(program));
        PairRejectShader("compute-pair-single-cpu-reference", () => ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4>()));
        PairRejectShader("compute-pair-invalid-second-node", () => ShaderProgram.ParseJson(PairEdit(program.CanonicalJson,
            root => root["computePairOutputs"]!["second"]!["nodeId"] = int.MaxValue)));
        PairRejectShader("compute-pair-reordered-primary", () => ShaderProgram.ParseJson(PairEdit(program.CanonicalJson,
            root => root["computePairOutputs"]!["first"]!["nodeId"] = second.NodeId)));
        PairRejectShader("compute-pair-extra-output", () => ShaderProgram.ParseJson(PairEdit(program.CanonicalJson,
            root => root["computePairOutputs"]!["third"] = new JsonObject { ["name"] = "third", ["nodeId"] = first.NodeId })));
        PairRejectShader("compute-pair-downgraded-schema", () => ShaderProgram.ParseJson(PairEdit(program.CanonicalJson,
            root => root["schemaVersion"] = 1)));
        PairRejectShader("compute-pair-duplicate-output-names", () =>
        { var graph = new ShaderGraphBuilder(); var value = graph.Constant(Vector4.One); graph.BuildComputePair("duplicatePair", new("same", value), new("same", value)); });
        PairRejectShader("compute-pair-invalid-output-name", () =>
        { var graph = new ShaderGraphBuilder(); var value = graph.Constant(Vector4.One); graph.BuildComputePair("namedPair", new("bad-name", value), new("second", value)); });
        PairRejectShader("compute-pair-cross-graph", () =>
        { var graph = new ShaderGraphBuilder(); var other = new ShaderGraphBuilder(); graph.BuildComputePair("foreignPair", new("first", graph.Constant(Vector4.One)), new("second", other.Constant(Vector4.One))); });
        PairRejectShader("compute-pair-output-meaning", () =>
        { var graph = new ShaderGraphBuilder(); graph.BuildComputePair("meaningPair", new("first", graph.Constant(Vector4.One)), new("second", graph.Constant(Vector4.One, ShaderSemantic.LinearColor))); });
        Reject("compute-pair-builder-kind", () =>
        { var color = new RenderShaderBuilder(); var value = color.Graph.Constant(Vector4.One); color.BuildComputePair("colorPair", new("first", value), new("second", value)); });

        // Static golden literals describe the old single-output fixture. They are independent of the paired writer.
        const string legacyJson = """
            {"schemaVersion":1,"stage":"compute","entryPoint":"legacyPairWitness","outputNodeId":0,"nodes":[{"id":0,"operation":"Constant","type":"Float4","semantic":"None","arguments":[],"values":[1.25,2.5,3.75,5],"name":null}],"nativeFunctions":[]}
            """;
        const string legacySource = """
            // Generated Shader IR schema 1. Pure Compute function; the owning Pass supplies resources and parameters.
            float _engineSampleDivide(float a, float b);
            float2 _engineSampleDivide(float2 a, float2 b);
            float3 _engineSampleDivide(float3 a, float3 b);
            float4 _engineSampleDivide(float4 a, float4 b);
            float _engineComputeCheck(float v);
            float _engineComputeExp(float v);
            float2 _engineComputeCheck(float2 v);
            float2 _engineComputeExp(float2 v);
            float3 _engineComputeCheck(float3 v);
            float3 _engineComputeExp(float3 v);
            float4 _engineComputeCheck(float4 v);
            float4 _engineComputeExp(float4 v);
            float3 _engineEncodeSrgb(float3 c) { return float3(c.x<=0.0031308?c.x*12.92:1.055*pow(c.x,1.0/2.4)-0.055,c.y<=0.0031308?c.y*12.92:1.055*pow(c.y,1.0/2.4)-0.055,c.z<=0.0031308?c.z*12.92:1.055*pow(c.z,1.0/2.4)-0.055); }
            float4 legacyPairWitness()
            {
                float4 _engineN0 = _engineComputeCheck(float4(1.25,2.5,3.75,5.0));
                return _engineN0;
            }
            """;
        var oldGraph = new ShaderGraphBuilder(); var old = oldGraph.Build("legacyPairWitness", oldGraph.Constant(new Vector4(1.25f, 2.5f, 3.75f, 5f)));
        var oldGenerated = ComputeShaderAuthoring.Generate(old); string expectedSource = legacySource.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        Check("compute-pair-legacy-ir-bytes", old.CanonicalJson == legacyJson && old.ComputePairOutputs is null
            && old.IrSha256 == Hash(Encoding.UTF8.GetBytes(legacyJson)), "The previous single-output canonical IR bytes and identity remain exact.");
        Check("compute-pair-legacy-generated-source-bytes", oldGenerated.Success && oldGenerated.GeneratedSource == expectedSource
            && oldGenerated.Manifest!.SourceSha256 == Hash(Encoding.UTF8.GetBytes(expectedSource)),
            "A static pre-pair single-output source fixture retains every byte, including guarded numerical nodes.");
        string expectedCache = Hash(Encoding.UTF8.GetBytes(string.Join("\n", "engine-shader-function-v1", old.IrSha256,
            Hash(Encoding.UTF8.GetBytes(expectedSource)), "slang-2026.19", "spirv", "spirv_1_3", ComputeShaderAuthoring.BindingAbi, "compute,float32")));
        string expectedManifest = "{\"schemaVersion\":1,\"irSha256\":\"" + old.IrSha256 + "\",\"sourceSha256\":\"" + Hash(Encoding.UTF8.GetBytes(expectedSource))
            + "\",\"cacheKey\":\"" + expectedCache + "\",\"compilerId\":\"slang-2026.19\",\"backend\":\"spirv\",\"profile\":\"spirv_1_3\",\"bindingAbi\":\""
            + ComputeShaderAuthoring.BindingAbi + "\",\"entryPoint\":\"legacyPairWitness\",\"stage\":\"compute\",\"outputSemantic\":\"None\",\"parameters\":[],\"capabilities\":[\"compute\",\"float32\"]}";
        Check("compute-pair-legacy-manifest-bytes", oldGenerated.ManifestJson == expectedManifest && oldGenerated.Manifest!.ComputePairOutputs is null,
            "The previous package manifest and Cook key contain no new null field or capability.");
        Check("compute-pair-frozen-stage1-golden", Hash(Encoding.UTF8.GetBytes(old.CanonicalJson)) == "a92e181223c7267e4e843319ba324ac5866d2ed6bf1c0964e82a59d90d413253"
            && Hash(Encoding.UTF8.GetBytes(oldGenerated.GeneratedSource)) == "93f1f28b843af5ad929ec30411bc653cdfa28ccf91736803e4d2a9300ea08673"
            && Hash(Encoding.UTF8.GetBytes(oldGenerated.ManifestJson)) == "95345c4e8ca6ee892dbede495604fe3ac3cecf889e85041f64536e38a2a6d587"
            && Hash(Encoding.UTF8.GetBytes(ComputeShaderAuthoring.Wrap(old, oldGenerated))) == "92e427d5693ff28417660446565e239aab0bcd158b1860ce4f57aa9102e13745",
            "Exact old IR, generated source, manifest and wrapped source hashes come from the frozen stage1 cpu-v1 DLL (legacy-compute-golden.json).");
        Check("compute-pair-legacy-abi-rejects-pair-claim", !ShaderCompiler.Generate(old,
            bindingAbi: ComputeShaderAuthoring.BindingAbi + "-pair-v1").Success,
            "A single-output program cannot claim the slot-4 writable paired ABI.");
    }

    private static int PairOccurrences(string source, string value)
    { int count = 0, offset = 0; while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0) { count++; offset += value.Length; } return count; }
    private static string PairEdit(string json, Action<JsonNode> edit)
    { var root = JsonNode.Parse(json)!; edit(root); return root.ToJsonString(); }
    private static void PairRejectShader(string name, Action action)
    { try { action(); } catch (ShaderBuildException e) { Check(name, true, e.Diagnostic.Code); return; } throw new RenderContractException("VERIFY_REJECTION_" + name); }
}
