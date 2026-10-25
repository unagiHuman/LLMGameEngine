using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class ShaderComponentInspectionChecks
{
    private static readonly ShaderSourceSpan Origin = new("component-inspection-body", 17, 3, "fixture");
    private static readonly ShaderSourceSpan InputOrigin = new("component-inspection-input", 9, 2, "input");
    private readonly record struct Numbers(ShaderExpr<ShaderFloat> A, ShaderExpr<ShaderFloat> B);
    private readonly record struct SampleInput(ShaderExpr<ShaderFloat2> Uv, ShaderExpr<ShaderFloat> Lod, ShaderSampled2D Buffer);

    public static int Main(string[] args)
    {
        if (args.Length != 2 || File.Exists(args[0])) return 2;
        var checks = new List<string>(); string? failure = null;
        void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
        try
        {
            var g = new ShaderGraphBuilder(); var input = Inputs(g);
            var component = NumberComponent();
            var output = component.Compose(g, input, file: "authoring/number-component.cs", line: 123);
            var reused = g.Add(output, output, Origin); var program = g.Build("numberInspection", Finish(g, reused));
            string ir = program.CanonicalJson; string hash = program.IrSha256;
            string source = ShaderCompiler.Generate(program).GeneratedSource;
            var declaration = ShaderAuthoringInspection.InspectComponents(program).Single();
            Check(program.HasComponentAuthoringMetadata, "fresh Build identifies captured authoring metadata");
            Check(declaration.Source == new ShaderSourceSpan("authoring/number-component.cs", 123), "composition receipt records the actual caller independently of expression source");
            Check(declaration.Inputs.Select(p => p.Name).SequenceEqual(new[] { "A", "B" })
                && declaration.Inputs.All(p => p.Type == ShaderValueType.Float && p.Semantic == ShaderSemantic.None)
                && declaration.Inputs.Select(p => p.NodeId).SequenceEqual(new[] { input.A.NodeId, input.B.NodeId })
                && declaration.Inputs.All(p => p.Source == InputOrigin), "snapshot retains named typed input wiring, actual node IDs and source spans");
            Check(declaration.Outputs.Single() == new ShaderComponentValueInspection("Value", ShaderValueType.Float, ShaderSemantic.None, output.NodeId, Origin)
                && declaration.Structure.OutputNodeIds.SequenceEqual(new[] { output.NodeId }), "output port receipt references the returned expression's real node");
            Check(declaration.Structure is { Invocation: 0, ComponentId: "InspectionNumbers", AuthoredNodes: 4, OutputDependencyNodes: 1, UnreachableNodes: 3, SharedInputNodes: 2 }
                && declaration.ResourcePorts.Length == 0, "Build captures existing eager disconnected-node cost without adding a resource");
            var cost = ShaderAuthoringInspection.InspectCost(program);
            Check(cost.UnreachableNodes == 3 && cost.DeclaredParameters == 2
                && program.Nodes.Single(n => n.Id == reused.NodeId).Arguments.SequenceEqual(new[] { output.NodeId, output.NodeId }), "explicit reuse and whole-program costs remain unchanged by captured receipts");

            declaration.Inputs[0] = declaration.Inputs[0] with { Name = "mutated", NodeId = -1 };
            declaration.Outputs[0] = declaration.Outputs[0] with { NodeId = -1 };
            declaration.Structure.OutputNodeIds[0] = -1;
            declaration.Structure.Stages[0] = ShaderStage.Vertex;
            var afterMutation = ShaderAuthoringInspection.InspectComponents(program).Single();
            Check(afterMutation.Inputs[0].Name == "A" && afterMutation.Inputs[0].NodeId == input.A.NodeId
                && afterMutation.Outputs[0].NodeId == output.NodeId && afterMutation.Structure.OutputNodeIds[0] == output.NodeId
                && afterMutation.Structure.Stages.SequenceEqual(new[] { ShaderStage.Compute, ShaderStage.Fragment }), "mutating returned nested port, root and stage arrays cannot change a captured program");
            var graphCopy = g.InspectComponentDeclarations().Single(); graphCopy.Inputs[0] = graphCopy.Inputs[0] with { NodeId = -1 };
            Check(g.InspectComponentDeclarations().Single().Inputs[0].NodeId == input.A.NodeId
                && ShaderAuthoringInspection.InspectComponents(program).Single().Inputs[0].NodeId == input.A.NodeId, "builder exports and program exports are independent snapshots");
            Check(Reject(() => g.Constant(1f, Origin), "SHADER_GRAPH_FROZEN"), "authoring inspection preserves the completed builder's freeze boundary");
            Check(program.CanonicalJson == ir && program.IrSha256 == hash && ShaderCompiler.Generate(program).GeneratedSource == source,
                "inspection and attempted snapshot mutation leave canonical IR, hash and generated source unchanged");

            var direct = new ShaderGraphBuilder(); var directInput = Inputs(direct); var directOutput = NumberBody(direct, directInput);
            var directReuse = direct.Add(directOutput, directOutput, Origin);
            var directProgram = direct.Build("numberInspection", Finish(direct, directReuse));
            Check(directProgram.CanonicalJson == ir && directProgram.IrSha256 == hash
                && ShaderCompiler.Generate(directProgram).GeneratedSource == source, "captured component metadata does not enter canonical IR or generated Shader source");
            var cold = ShaderProgram.ParseJson(ir);
            Check(!cold.HasComponentAuthoringMetadata && ShaderAuthoringInspection.InspectComponents(cold).Length == 0
                && cold.CanonicalJson == ir && cold.IrSha256 == hash, "cold JSON restore explicitly lacks authoring receipts while preserving canonical program identity");
            Check(ShaderAuthoringInspection.InspectCost(cold) == cost && ShaderCompiler.Generate(cold).GeneratedSource == source,
                "cold restore retains all-root costs and generated source despite absent authoring metadata");
            var emptyGraph = new ShaderGraphBuilder(); var empty = emptyGraph.Build("noComponent", emptyGraph.Constant(Vector4.One, source: Origin));
            Check(empty.HasComponentAuthoringMetadata && ShaderAuthoringInspection.InspectComponents(empty).Length == 0,
                "fresh graph with zero components is distinguished from cold metadata absence");
            Check(ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["a"] = new(2), ["b"] = new(3) }) == new Vector4(10, 10, 10, 1),
                "inspection leaves the actual expression result intact");

            var nestedGraph = new ShaderGraphBuilder(); var nestedInput = Inputs(nestedGraph);
            var nested = NumberComponent("InspectionOuter", (builder, values) => component.Compose(builder, values, file: "nested/inner.cs", line: 32));
            var nestedOutput = nested.Compose(nestedGraph, nestedInput, file: "nested/outer.cs", line: 7);
            var nestedProgram = nestedGraph.Build("nestedInspection", Finish(nestedGraph, nestedOutput));
            var nesting = ShaderAuthoringInspection.InspectComponents(nestedProgram);
            Check(nesting.Select(r => r.Structure.Invocation).SequenceEqual(new[] { 0, 1 })
                && nesting.Select(r => r.Structure.ComponentId).SequenceEqual(new[] { "InspectionOuter", "InspectionNumbers" })
                && nesting[0].Source.Line == 7 && nesting[1].Source.Line == 32, "nested receipts retain invocation order and distinct callers instead of completion order");
            Check(nesting[0].Structure.AuthoredNodes == nesting[1].Structure.AuthoredNodes
                && ShaderAuthoringInspection.InspectCost(nestedProgram).AuthoredNodes < nesting.Sum(r => r.Structure.AuthoredNodes) + 4,
                "nested structural scopes overlap and are not reported as additive whole-program execution costs");

            var sampledGraph = new ShaderGraphBuilder();
            sampledGraph.RegisterNative(new("InspectionTwice", ShaderValueType.Float4, ShaderSemantic.None,
                [new("value", ShaderValueType.Float4)], "value * 2.0", [ShaderStage.Compute], []) { Source = Origin });
            var sampleInput = new SampleInput(sampledGraph.Input<ShaderFloat2>("uv", source: InputOrigin), sampledGraph.Constant(0f, Origin), sampledGraph.StorageBuffer("actualState"));
            var sampledOutput = SampleComponent().Compose(sampledGraph, sampleInput, file: "authoring/sample.cs", line: 81);
            var sampledProgram = sampledGraph.Build("sampleInspection", sampledOutput);
            var sampleReceipt = ShaderAuthoringInspection.InspectComponents(sampledProgram).Single();
            Check(sampleReceipt.ResourcePorts.Single() == new ShaderComponentResourceInspection("State", "actualState", "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None)
                && sampleReceipt.Structure.Resources.SequenceEqual(new[] { "actualState" }), "resource port requirement is connected to the actual owned resource name, kind, type and meaning");
            Check(sampleReceipt.Structure.SampleCalls == 2 && sampleReceipt.Structure.NativeCalls == 1
                && sampleReceipt.Structure.NativeFunctions.SequenceEqual(new[] { "InspectionTwice" }) && sampleReceipt.Structure.UnreachableNodes == 1,
                "sample and Native structural receipts include eagerly authored disconnected reads");
            sampleReceipt.ResourcePorts[0] = sampleReceipt.ResourcePorts[0] with { ResourceName = "mutated" };
            sampleReceipt.Structure.Resources[0] = "mutated"; sampleReceipt.Structure.NativeFunctions[0] = "mutated";
            var sampleAgain = ShaderAuthoringInspection.InspectComponents(sampledProgram).Single();
            Check(sampleAgain.ResourcePorts[0].ResourceName == "actualState" && sampleAgain.Structure.Resources[0] == "actualState"
                && sampleAgain.Structure.NativeFunctions[0] == "InspectionTwice", "resource-port, actual-read and Native arrays are isolated from program metadata");
            Check(!sampledProgram.CanonicalJson.Contains("InspectionSample", StringComparison.Ordinal)
                && ShaderAuthoringInspection.InspectCost(sampledProgram).DeclaredResources == 1, "diagnostic receipts add neither a resource declaration nor serialized component identity");

            var pairGraph = new ShaderGraphBuilder(); var pairInput = Inputs(pairGraph);
            var firstNumber = component.Compose(pairGraph, pairInput, file: "pair/first.cs", line: 4);
            var first = Finish(pairGraph, firstNumber); var secondNumber = pairGraph.Multiply(pairInput.A, pairInput.B, Origin);
            var second = Finish(pairGraph, secondNumber); pairGraph.Constant(77f, Origin);
            var pairProgram = pairGraph.BuildComputePair("pairInspection", new("first", first), new("second", second));
            var pairCost = ShaderAuthoringInspection.InspectCost(pairProgram);
            Check(pairProgram.HasComponentAuthoringMetadata && ShaderAuthoringInspection.InspectComponents(pairProgram).Length == 1
                && pairCost.UnreachableNodes == 4 && pairCost.OutputDependencyNodes == pairCost.AuthoredNodes - 4,
                "paired Compute inspection retains both output roots and the component receipt");
            Check(ShaderAuthoringInspection.InspectCost(ShaderProgram.ParseJson(pairProgram.CanonicalJson)) == pairCost,
                "paired Compute cold inspection preserves both-root cost while losing only authoring receipts");

            var surfaceGraph = new ShaderGraphBuilder(); var surfaceInput = Inputs(surfaceGraph);
            var roughness = component.Compose(surfaceGraph, surfaceInput, file: "surface/roughness.cs", line: 12);
            var materialSurface = new ShaderMaterialSurface(surfaceGraph.Constant(Vector4.One, ShaderSemantic.LinearColor, Origin),
                surfaceGraph.Constant(0f, Origin), roughness, surfaceGraph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Origin),
                surfaceGraph.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal, Origin)) {
                LightingRadiance = surfaceGraph.Constant(Vector3.One, ShaderSemantic.LinearColor, Origin),
                Temporal = new(surfaceGraph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition, Origin), surfaceGraph.Constant(true, Origin),
                    surfaceGraph.Constant(1f, Origin), surfaceGraph.Constant(0f, Origin)) };
            var surfaceProgram = surfaceGraph.BuildSurface(MaterialShaderAuthoring.PremultipliedTemporalEntryPoint("surfaceInspection"), materialSurface);
            var surfaceCost = ShaderAuthoringInspection.InspectCost(surfaceProgram);
            Check(surfaceProgram.HasComponentAuthoringMetadata && ShaderAuthoringInspection.InspectComponents(surfaceProgram).Single().Outputs.Single().NodeId == roughness.NodeId
                && surfaceCost.UnreachableNodes == 3 && surfaceCost.OutputDependencyNodes == surfaceCost.AuthoredNodes - 3,
                "Surface snapshot and cost retain all fields, LightingRadiance and Temporal roots");
            Check(ShaderAuthoringInspection.InspectCost(ShaderProgram.ParseJson(surfaceProgram.CanonicalJson)) == surfaceCost,
                "Surface cold inspection preserves every extra output dependency");

            using var cooker = new ShaderDevelopmentCooker(args[1], Path.Combine(Path.GetDirectoryName(args[0])!, "unused-cook"));
            var job = new RenderAuthoringJob(cooker); var capabilities = new RenderDeviceCapabilities("declared CPU fixture", "1.3", true, true, true, true, true,
                8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false);
            var accepted = job.Build(c => c.Forward("view", "scene", "camera").Color, RenderTargetProfile.WindowsLight, capabilities);
            Check(accepted.Succeeded && accepted.ShaderInspections.Length == 0 && accepted.CookCount == 0,
                "successful no-Shader authoring plan carries an explicitly empty diagnostic list without Cook");
            var definitionBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
            var values = new Numbers(definitionBuilder.Uniform("a", 2f).Expression, definitionBuilder.Uniform("b", 3f).Expression);
            var definitionNumber = component.Compose(definitionBuilder.Graph, values, file: "candidate/rejected.cs", line: 44);
            var definition = definitionBuilder.Build("rejectedCompute", Finish(definitionBuilder.Graph, definitionNumber));
            var rejected = job.Build(c => c.Color("wrong-kind", c.Forward("view", "scene", "camera").Color, definition), RenderTargetProfile.WindowsLight, capabilities);
            Check(!rejected.Succeeded && rejected.Diagnostics.Single().Code == "AUTHORING_SHADER_KIND" && rejected.CookCount == 0
                && rejected.ShaderInspections.Length == 1, "failed candidate retains supplied Shader diagnostics before wrong-kind validation without invoking Cook");
            var captured = rejected.ShaderInspections.Single();
            Check(captured.Subject == "pass:user-wrong-kind" && captured.EntryPoint == "rejectedCompute" && captured.Stage == ShaderStage.Compute
                && captured.IrSha256 == definition.Program.IrSha256 && captured.HasComponentAuthoringMetadata
                && captured.Components.Single().Source.File == "candidate/rejected.cs" && captured.Cost == ShaderAuthoringInspection.InspectCost(definition.Program),
                "rejected candidate diagnostics preserve their subject, identity, metadata availability and component wiring");
            captured.Components[0].Inputs[0] = captured.Components[0].Inputs[0] with { NodeId = -1 };
            captured.Components[0].Structure.OutputNodeIds[0] = -1;
            var capturedAgain = rejected.ShaderInspections.Single();
            Check(capturedAgain.Components[0].Inputs[0].NodeId == values.A.NodeId && capturedAgain.Components[0].Structure.OutputNodeIds[0] == definitionNumber.NodeId,
                "BuildResult deep exports cannot mutate retained failure diagnostics");
            Check(accepted.Succeeded && accepted.ShaderInspections.Length == 0 && accepted.Diagnostics.Length == 0 && cooker.CookCount == 0,
                "later rejection does not overwrite a previous successful BuildResult or claim an accepted revision");
            var resourceRejected = job.Build(c => {
                var color = c.Forward("view", "scene", "camera").Color;
                var state = c.Resources.StorageBuffer("bound-state", new(2, 2));
                var sampledBuilder = new RenderShaderBuilder(RenderShaderKind.Compute);
                sampledBuilder.Graph.RegisterNative(new("InspectionTwice", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("value", ShaderValueType.Float4)], "value * 2.0", [ShaderStage.Compute], []) { Source = Origin });
                var bound = sampledBuilder.Buffer("shaderState", state, TextureFilter.Nearest, TextureAddress.Repeat);
                var sampled = SampleComponent().Compose(sampledBuilder.Graph,
                    new(sampledBuilder.Graph.Constant(Vector2.Zero, Origin), sampledBuilder.Graph.Constant(0f, Origin), bound),
                    file: "candidate/bound-resource.cs", line: 57);
                return c.Color("bound-wrong-kind", color, sampledBuilder.Build("boundCompute", sampled));
            }, RenderTargetProfile.WindowsLight, capabilities);
            var resourceCaptured = resourceRejected.ShaderInspections.Single();
            Check(!resourceRejected.Succeeded && resourceRejected.CookCount == 0
                && resourceCaptured.Components.Single().ResourcePorts.Single().ResourceName == "shaderState"
                && resourceCaptured.Bindings.Single() == new RenderAuthoredResourceInspection("shaderState", "storageBuffer", "user-buffer-bound-state", TextureFilter.Nearest, TextureAddress.Repeat),
                "Composer diagnostics connect a component's actual Shader resource to the real producer ID, filter and address policy");
            resourceCaptured.Bindings[0] = resourceCaptured.Bindings[0] with { ResourceId = "mutated" };
            Check(resourceRejected.ShaderInspections.Single().Bindings[0].ResourceId == "user-buffer-bound-state"
                && rejected.ShaderInspections.Single().Bindings.Length == 0, "BuildResult resource-binding exports are isolated and cannot leak across candidates");
            var resourceSource = resourceRejected.ShaderInspections; resourceSource[0] = resourceSource[0] with { Subject = "mutated" };
            Check(resourceRejected.ShaderInspections.Single().Subject == "pass:user-bound-wrong-kind" && cooker.CookCount == 0,
                "mutating the top-level candidate inspection array cannot rewrite its retained subject");
        }
        catch (Exception error) { failure = error.ToString(); }
        using (var stream = File.Create(args[0]))
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteString("scope", "New CPU diagnostics: fresh/cold metadata distinction, actual typed port/resource wiring, isolated receipts, unchanged IR/source/all-root costs and retained rejected Composer diagnostics. No GPU, native-window UI, performance or general regression certification.");
            writer.WriteNumber("count", checks.Count); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure); writer.WriteEndObject();
        }
        Console.WriteLine("Shader component inspection checks: " + checks.Count + "; " + (failure is null ? "passed" : failure));
        return failure is null ? 0 : 1;
    }

    private static bool Reject(Action action, string code)
    { try { action(); return false; } catch (ShaderBuildException error) { return error.Diagnostic.Code == code; } }
    private static Numbers Inputs(ShaderGraphBuilder g) => new(g.Uniform<ShaderFloat>("a", source: InputOrigin), g.Uniform<ShaderFloat>("b", source: InputOrigin));
    private static ShaderExpr<ShaderFloat4> Finish(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> value)
        => g.Compose(g.Broadcast(value, Origin), g.Constant(1f, Origin), Origin);
    private static ShaderExpr<ShaderFloat> NumberBody(ShaderGraphBuilder g, Numbers i)
    { var result = g.Add(i.A, i.B, Origin); g.Add(g.Constant(7f, Origin), g.Constant(9f, Origin), Origin); return result; }
    private static ShaderComponent<Numbers, ShaderExpr<ShaderFloat>> NumberComponent(string id = "InspectionNumbers", Func<ShaderGraphBuilder, Numbers, ShaderExpr<ShaderFloat>>? body = null)
        => new(new(id, [ShaderComponentPort.Value<ShaderFloat>("A"), ShaderComponentPort.Value<ShaderFloat>("B")], [ShaderComponentPort.Value<ShaderFloat>("Value")], stages: [ShaderStage.Compute, ShaderStage.Fragment]),
            i => new([ShaderComponentValue.From("A", i.A), ShaderComponentValue.From("B", i.B)]),
            o => new([ShaderComponentValue.From("Value", o)]), body ?? NumberBody);
    private static ShaderComponent<SampleInput, ShaderExpr<ShaderFloat4>> SampleComponent()
        => new(new("InspectionSample", [ShaderComponentPort.Value<ShaderFloat2>("Uv"), ShaderComponentPort.Value<ShaderFloat>("Lod")],
                [ShaderComponentPort.Value<ShaderFloat4>("Value")], [new("State", "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None)], [ShaderStage.Compute]),
            i => new([ShaderComponentValue.From("Uv", i.Uv), ShaderComponentValue.From("Lod", i.Lod)], [ShaderComponentResource.From("State", i.Buffer)]),
            o => new([ShaderComponentValue.From("Value", o)]), (g, i) => {
                var sampled = g.Sample(i.Buffer, i.Uv, i.Lod, Origin);
                var result = g.Call<ShaderFloat4>("InspectionTwice", Origin, ShaderValue.From(sampled));
                g.Sample(i.Buffer, i.Uv, i.Lod, Origin); return result;
            });
}
