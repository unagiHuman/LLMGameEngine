using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ShaderExpr<ShaderFloat4> GraphFunctionOutput(ShaderGraphBuilder g, bool inline, bool invalid = false, bool control = false)
    {
        var body = new ShaderGraphBuilder();
        var p = body.Input<ShaderFloat>("x");
        ShaderExpr<ShaderFloat> Function(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> x)
        {
            var value = graph.Add(graph.Multiply(x, x), graph.Constant(.25f));
            if (control)
            {
                var folded = graph.FoldRange(3, value, (index, accumulator) => graph.Add(accumulator, x));
                value = graph.When(graph.Less(x, graph.Constant(0f)), folded, () => graph.Add(folded, graph.Constant(2f)));
            }
            if (invalid)
            {
                var nan = graph.Sqrt(graph.Constant(-1f), new("graph-function.glsl", 17, 3, "square"));
                value = graph.Select(graph.Constant(false), nan, value);
            }
            return value;
        }
        var function = body.BuildFunction("squarePlus", Function(body, p));
        if (!inline) g.RegisterGraphFunction(function);
        var uv = g.Input<ShaderFloat2>("uv");
        var x = g.Component(uv, 0); var y = g.Component(uv, 1); var z = g.Constant(.5f);
        ShaderExpr<ShaderFloat> Apply(ShaderExpr<ShaderFloat> arg) => inline ? Function(g, arg) : g.CallGraph<ShaderFloat>("squarePlus", null, ShaderValue.From(arg));
        return g.Vector4(Apply(x), Apply(y), Apply(z), g.Constant(1f));
    }

    private static ShaderProgram GraphFunctionProgram(bool inline, bool invalid = false, bool final = false, bool control = false)
    {
        var graph = new ShaderGraphBuilder(ShaderCapacity.Standard, final ? ShaderNumericChecks.FinalOutput : ShaderNumericChecks.PerNode);
        var output = GraphFunctionOutput(graph, inline, invalid, control);
        if (final) graph.NoteGlslOutput(output);
        return graph.Build("graphFunctionProbe", output);
    }

    private static void GraphFunctionCpuChecks()
    {
        var called = GraphFunctionProgram(false); var expanded = GraphFunctionProgram(true);
        foreach (var uv in new[] { new Vector4(0,0,0,0), new Vector4(.125f,.75f,0,0), new Vector4(-2,3,0,0) })
        {
            var args = new Dictionary<string, Vector4> { ["uv"] = uv };
            Check("graph-function-cpu-" + uv.X, ShaderEvaluator.Evaluate(called, args) == ShaderEvaluator.Evaluate(expanded, args), "three typed calls equal inlined graph");
        }
        Check("graph-function-count", called.GraphFunctions.Length == 1 && called.Nodes.Count(n => n.Operation == "Call") == 3 && called.TotalNodeCount == called.Nodes.Length + called.GraphFunctions[0].Nodes.Length, "body once and each call once");
        var restored = ShaderProgram.ParseJson(called.CanonicalJson);
        Check("graph-function-roundtrip", called.IrSchemaVersion == 39 && restored.CanonicalJson == called.CanonicalJson && ShaderEvaluator.Evaluate(restored, new Dictionary<string,Vector4>{{"uv", new(.5f,.25f,0,0)}}) == ShaderEvaluator.Evaluate(called, new Dictionary<string,Vector4>{{"uv", new(.5f,.25f,0,0)}}), "schema 39 round trip");
        var generated = ShaderCompiler.Generate(called, bindingAbi: ComputeShaderAuthoring.AbiFor(called));
        Check("graph-function-slang-pernode", generated.Success && generated.GeneratedSource.Contains("float squarePlus(", StringComparison.Ordinal) && generated.GeneratedSource.Contains("_engineComputeCheck", StringComparison.Ordinal), "function body uses compute checks");
        var final = GraphFunctionProgram(false, final:true);
        var finalSource = ShaderCompiler.Generate(final, bindingAbi: ComputeShaderAuthoring.AbiFor(final));
        int start = finalSource.GeneratedSource.IndexOf("float squarePlus(", StringComparison.Ordinal);
        int end = finalSource.GeneratedSource.IndexOf("\n}", start, StringComparison.Ordinal);
        Check("graph-function-slang-final", finalSource.Success && start >= 0 && end > start && !finalSource.GeneratedSource[start..end].Contains("_engineComputeCheck", StringComparison.Ordinal), "FinalOutput body has no per-node checks");
        var finalHidden = GraphFunctionProgram(false, invalid:true, final:true);
        Check("graph-function-final-hidden-nan", ShaderEvaluator.Evaluate(finalHidden, new Dictionary<string,Vector4>{{"uv",Vector4.Zero}}) == new Vector4(.25f,.25f,.5f,1f), "FinalOutput permits a nonfinite value hidden by the final result");
        try { ShaderEvaluator.Evaluate(GraphFunctionProgram(false, invalid:true), new Dictionary<string,Vector4>{{"uv",Vector4.Zero}}); throw new Exception("nonfinite function node accepted"); }
        catch (ShaderBuildException e) { Check("graph-function-nan-source", e.Diagnostic.Code == "SHADER_REFERENCE_NONFINITE" && e.Diagnostic.Source?.File == "graph-function.glsl" && e.Diagnostic.Source.Line == 17, e.Diagnostic.Code + " " + e.Diagnostic.Source); }
        try { ShaderEvaluator.Evaluate(ShaderProgram.ParseJson(GraphFunctionProgram(false, invalid:true).CanonicalJson), new Dictionary<string,Vector4>{{"uv",Vector4.Zero}}); throw new Exception("saved nonfinite function node accepted"); }
        catch (ShaderBuildException e) { Check("graph-function-saved-nan-source", e.Diagnostic.Code == "SHADER_REFERENCE_NONFINITE" && e.Diagnostic.Source?.File == "graph-function.glsl" && e.Diagnostic.Source.Line == 17, e.Diagnostic.Code + " " + e.Diagnostic.Source); }
        var controlCalled = GraphFunctionProgram(false, control:true); var controlInline = GraphFunctionProgram(true, control:true);
        var controlArgs = new Dictionary<string,Vector4>{{"uv",new(-1f,.25f,0,0)}};
        Check("graph-function-control-cpu", ShaderEvaluator.Evaluate(controlCalled, controlArgs) == ShaderEvaluator.EvaluateFoldForTest(controlInline, controlArgs), "local Fold and When equal inlined graph");
        Check("graph-function-control-roundtrip", ShaderProgram.ParseJson(controlCalled.CanonicalJson).CanonicalJson == controlCalled.CanonicalJson, "local control scopes survive schema 39");
    }

    private static RenderColor GraphFunctionCompose(RenderAuthoringComposer c, bool inline, bool invalid = false, bool control = false, bool final = false)
    {
        var scene = c.Forward("scene", "world", "view");
        var buffer = c.Resources.StorageBuffer("graphfn", new(8, 1));
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute, ShaderCapacity.Standard, final ? ShaderNumericChecks.FinalOutput : ShaderNumericChecks.PerNode); var graph = shader.Graph;
        var output = GraphFunctionOutput(graph, inline, invalid, control);
        if (final) graph.NoteGlslOutput(output); // Exercise the existing FinalOutput scope with a hand-built graph.
        c.Compute("graphfn", buffer, shader.Build("graphFunctionProbe", output));
        var display = new RenderShaderBuilder(); var d = display.Graph;
        var sample = d.Sample(display.Buffer("data", buffer, TextureFilter.Nearest), d.Input<ShaderFloat2>("uv"), d.Constant(0f));
        return c.Color("display", scene.Color, display.Build("graphFunctionDisplay", d.Compose(VolumeFogShader.LinearRadiance(d, d.Rgb(sample)), d.Constant(1f))));
    }
}
