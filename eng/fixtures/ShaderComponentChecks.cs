using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

internal static class ShaderComponentChecks
{
    private static readonly ShaderSourceSpan Origin = new("component-fixture");
    private readonly record struct Numbers(ShaderExpr<ShaderFloat> A, ShaderExpr<ShaderFloat> B);
    private readonly record struct NumberResult(ShaderExpr<ShaderFloat> Value);
    private readonly record struct SampleInput(ShaderExpr<ShaderFloat2> Uv, ShaderSampled2D Texture);
    private readonly record struct GuardedNumbers(Numbers Values, ShaderSampled2D Buffer);
    public static int Main(string[] args)
    {
        if (args.Length != 1 || Directory.Exists(args[0]) || File.Exists(args[0])) return 2;
        Directory.CreateDirectory(args[0]); var checks = new List<string>(); string? failure = null;
        void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
        bool Reject(Action action, string code)
        { try { action(); return false; } catch (ShaderBuildException error) { return error.Diagnostic.Code == code; } }
        try
        {
            var component = NumberComponent(); var g = new ShaderGraphBuilder(); var input = Inputs(g);
            NumberResult output = component.Compose(g, input);
            var receipt = g.InspectComponents().Single();
            Check(receipt.AuthoredNodes == 4 && receipt.OutputDependencyNodes == 1 && receipt.UnreachableNodes == 3 && receipt.SharedInputNodes == 2,
                "component receipts distinguish output dependencies from eager disconnected declarations");
            var reused = g.Add(output.Value, output.Value, Origin);
            var program = g.Build("componentFixture", Finish(g, reused));
            var cost = ShaderAuthoringInspection.InspectCost(program);
            Check(cost.UnreachableNodes == 3 && cost.DeclaredParameters == 2 && cost.NativeCalls == 0,
                "whole-program cost keeps disconnected expressions and all declared parameters");
            Check(ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["a"] = new(2), ["b"] = new(3) }) == new Vector4(10, 10, 10, 1),
                "returned C# expression record is reusable without another component invocation");
            Check(program.Nodes.Single(n => n.Id == reused.NodeId).Arguments.SequenceEqual(new[] { output.Value.NodeId, output.Value.NodeId }),
                "explicit output reuse references actual identical node IDs");
            receipt.OutputNodeIds[0] = -1;
            Check(g.InspectComponents()[0].OutputNodeIds[0] == output.Value.NodeId, "inspection arrays cannot mutate the graph receipt");
            var copiedPorts = component.Contract.Inputs; copiedPorts[0] = ShaderComponentPort.Value<ShaderFloat4>("other");
            Check(component.Contract.Inputs[0].Name == "A", "component contract owns port arrays");
            var otherGraph = new ShaderGraphBuilder(); var other = component.Compose(otherGraph, Inputs(otherGraph));
            var otherProgram = otherGraph.Build("plainFixture", Finish(otherGraph, other.Value));
            var plainGraph = new ShaderGraphBuilder(); var plain = Body(plainGraph, Inputs(plainGraph));
            var plainProgram = plainGraph.Build("plainFixture", Finish(plainGraph, plain.Value));
            Check(otherProgram.CanonicalJson == plainProgram.CanonicalJson && otherProgram.IrSha256 == plainProgram.IrSha256,
                "component instance composes across builders and preserves the direct helper's canonical IR");
            Check(ShaderCompiler.Generate(otherProgram).Success && ShaderCompiler.Generate(plainProgram).GeneratedSource == ShaderCompiler.Generate(otherProgram).GeneratedSource,
                "component boundary changes neither generated Shader source nor normal compilation");

            var ownerGraph = new ShaderGraphBuilder(); var own = Inputs(ownerGraph);
            Check(Reject(() => component.Compose(ownerGraph, new(own.A, Inputs(new ShaderGraphBuilder()).B)), "SHADER_GRAPH_OWNER"),
                "foreign input owner is rejected before component construction");
            Check(Reject(() => component.Compose(ownerGraph, new(default, own.B)), "SHADER_GRAPH_OWNER"), "default input has no owning graph");
            Check(component.Compose(ownerGraph, own).Value.Type == ShaderValueType.Float, "input rejection leaves the unmodified candidate usable");
            var wrongPort = new ShaderComponent<Numbers, NumberResult>(new("WrongMeaning", [new("A", ShaderValueType.Float, ShaderSemantic.WorldPosition)], [new("Value", ShaderValueType.Float)]),
                i => new([ShaderComponentValue.From("A", i.A)]), o => new([ShaderComponentValue.From("Value", o.Value)]), (builder, i) => new(i.A));
            Check(Reject(() => wrongPort.Compose(new ShaderGraphBuilder(), own), "SHADER_GRAPH_OWNER"), "owner error identifies the component boundary");
            Check(Reject(() => wrongPort.Compose(ownerGraph, own), "SHADER_COMPONENT_PORT_TYPE"), "input meaning is checked independently of its numeric width");

            var badOutputGraph = new ShaderGraphBuilder(); var badInput = Inputs(badOutputGraph);
            var foreignValue = new ShaderGraphBuilder().Constant(1f, Origin);
            var badOutput = NumberComponent((builder, i) => new(foreignValue));
            Check(Reject(() => badOutput.Compose(badOutputGraph, badInput), "SHADER_GRAPH_OWNER")
                && Reject(() => badOutputGraph.Constant(1f), "SHADER_COMPONENT_CONSTRUCTION_FAILED"),
                "foreign output rejects the factory and prevents later use of its partial graph");
            var hiddenGraph = new ShaderGraphBuilder(); var hiddenInput = Inputs(hiddenGraph); var hidden = hiddenGraph.Constant(9f, Origin);
            Check(Reject(() => NumberComponent((builder, i) => new(builder.Add(i.A, hidden))).Compose(hiddenGraph, hiddenInput), "SHADER_COMPONENT_HIDDEN_INPUT"),
                "captured undeclared expression is rejected");
            var parameterGraph = new ShaderGraphBuilder(); var parameterInput = Inputs(parameterGraph);
            Check(Reject(() => NumberComponent((builder, i) => new(builder.Uniform<ShaderFloat>("hiddenUniform"))).Compose(parameterGraph, parameterInput), "SHADER_COMPONENT_HIDDEN_PARAMETER"),
                "component cannot hide a newly declared parameter");

            var sample = SampleComponent(); var sampleGraph = new ShaderGraphBuilder();
            var uv = sampleGraph.Input<ShaderFloat2>("uv", source: Origin); var texture = sampleGraph.Texture2D("image");
            var sampled = sample.Compose(sampleGraph, new(uv, texture));
            var sampleReceipt = sampleGraph.InspectComponents().Single();
            Check(sampleReceipt.SampleCalls == 1 && sampleReceipt.Resources.SequenceEqual(new[] { "image" }), "real resource handle is validated and actual reads are reported");
            Check(sampled.Semantic == ShaderSemantic.LinearColor, "resource sample keeps explicit color meaning");
            Check(Reject(() => sample.Compose(sampleGraph, new(uv, new ShaderGraphBuilder().Texture2D("image"))), "SHADER_RESOURCE_OWNER"),
                "same-name foreign sampled resource cannot satisfy a component input");
            Check(Reject(() => sample.Compose(sampleGraph, new(uv, sampleGraph.StorageBuffer("numeric"))), "SHADER_COMPONENT_RESOURCE_TYPE"),
                "numeric buffer cannot impersonate a linear color texture port");
            var hiddenResourceGraph = new ShaderGraphBuilder(); var hiddenResourceInput = Inputs(hiddenResourceGraph);
            Check(Reject(() => NumberComponent((builder, i) => { builder.StorageBuffer("hiddenBuffer"); return new(i.A); }).Compose(hiddenResourceGraph, hiddenResourceInput), "SHADER_COMPONENT_HIDDEN_RESOURCE"),
                "unused undeclared resource remains visible and is rejected");

            var stageGraph = new ShaderGraphBuilder(); var stageOutput = NumberComponent(stages: [ShaderStage.Compute]).Compose(stageGraph, Inputs(stageGraph));
            Check(Reject(() => stageGraph.Build("wrongStage", Finish(stageGraph, stageOutput.Value), ShaderStage.Fragment), "SHADER_COMPONENT_STAGE"),
                "declared component stage is enforced at Build");
            var poisonGraph = new ShaderGraphBuilder(); var poisonInput = Inputs(poisonGraph); var guardBuffer = poisonGraph.StorageBuffer("guardBuffer");
            int divideNode = -1;
            var poison = new ShaderComponent<GuardedNumbers, NumberResult>(
                new("GuardedDivide", [ShaderComponentPort.Value<ShaderFloat>("A"), ShaderComponentPort.Value<ShaderFloat>("B")],
                    [ShaderComponentPort.Value<ShaderFloat>("Value")], [new("Guard", "storageBuffer", ShaderValueType.Float4, ShaderSemantic.None)], stages: [ShaderStage.Compute]),
                i => new([ShaderComponentValue.From("A", i.Values.A), ShaderComponentValue.From("B", i.Values.B)], [ShaderComponentResource.From("Guard", i.Buffer)]),
                o => new([ShaderComponentValue.From("Value", o.Value)]), (builder, i) =>
                {
                    builder.Sample(i.Buffer, builder.Constant(Vector2.Zero, Origin), builder.Constant(0f, Origin), Origin);
                    divideNode = builder.Divide(i.Values.A, builder.Constant(0f, Origin), Origin).NodeId;
                    return new(i.Values.A);
                });
            var poisonOutput = poison.Compose(poisonGraph, new(poisonInput, guardBuffer));
            var poisonProgram = poisonGraph.Build("eagerFixture", Finish(poisonGraph, poisonOutput.Value));
            bool failed = false; try { ShaderEvaluator.Evaluate(poisonProgram, new Dictionary<string, Vector4> { ["a"] = new(2), ["b"] = new(3) }, (_, _, _) => Vector4.Zero); }
            catch (ShaderBuildException) { failed = true; }
            Check(failed && ShaderAuthoringInspection.InspectCost(poisonProgram).UnreachableNodes > 0,
                "sampled component's disconnected division retains eager CPU failure; inspection never performs hidden pruning");
            var guardedCompute = ComputeShaderAuthoring.Generate(poisonProgram);
            Check(guardedCompute.Success && guardedCompute.GeneratedSource.Contains("float _engineN" + divideNode + " = _engineComputeCheck(_engineSampleDivide(", StringComparison.Ordinal),
                "numerical Compute emits the disconnected divide with its existing sticky guard");
            var overflowGraph = new ShaderGraphBuilder(); var overflowInput = Inputs(overflowGraph);
            var identity = NumberComponent((builder, i) => new(i.A));
            for (int i = 0; i < ShaderGraphBuilder.MaximumComponentInvocations; i++) identity.Compose(overflowGraph, overflowInput);
            Check(Reject(() => identity.Compose(overflowGraph, overflowInput), "SHADER_COMPONENT_BOUNDS"), "component receipt capacity is bounded independently of existing GPU budgets");
        }
        catch (Exception error) { failure = error.ToString(); }
        using (var stream = File.Create(Path.Combine(args[0], "checks.json")))
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteString("scope", "CPU C# component ownership, explicit ports, preserved IR/source, structural costs and retained eager failure; no GPU or performance claim.");
            writer.WriteNumber("count", checks.Count); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure); writer.WriteEndObject();
        }
        Console.WriteLine("Shader component checks: " + checks.Count + "; " + (failure is null ? "passed" : failure)); return failure is null ? 0 : 1;
    }
    private static ShaderComponent<Numbers, NumberResult> NumberComponent(Func<ShaderGraphBuilder, Numbers, NumberResult>? body = null, ShaderStage[]? stages = null)
        => new(new("AddNumbers", [ShaderComponentPort.Value<ShaderFloat>("A"), ShaderComponentPort.Value<ShaderFloat>("B")], [ShaderComponentPort.Value<ShaderFloat>("Value")], stages: stages),
            i => new([ShaderComponentValue.From("A", i.A), ShaderComponentValue.From("B", i.B)]), o => new([ShaderComponentValue.From("Value", o.Value)]), body ?? Body);
    private static NumberResult Body(ShaderGraphBuilder g, Numbers i)
    { var value = g.Add(i.A, i.B, Origin); g.Add(g.Constant(7f, Origin), g.Constant(9f, Origin), Origin); return new(value); }
    private static Numbers Inputs(ShaderGraphBuilder g) => new(g.Uniform<ShaderFloat>("a", source: Origin), g.Uniform<ShaderFloat>("b", source: Origin));
    private static ShaderExpr<ShaderFloat4> Finish(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> value)
        => g.Compose(g.Broadcast(value, Origin), g.Constant(1f, Origin), Origin);
    private static ShaderComponent<SampleInput, ShaderExpr<ShaderFloat4>> SampleComponent()
        => new(new("SampleColor", [ShaderComponentPort.Value<ShaderFloat2>("Uv")], [ShaderComponentPort.Value<ShaderFloat4>("Color", ShaderSemantic.LinearColor)],
            [new("Texture", "texture2D", ShaderValueType.Float4, ShaderSemantic.LinearColor)]),
            i => new([ShaderComponentValue.From("Uv", i.Uv)], [ShaderComponentResource.From("Texture", i.Texture)]),
            o => new([ShaderComponentValue.From("Color", o)]), (g, i) => g.Sample(i.Texture, i.Uv, g.Constant(0f, Origin), Origin));
}
