using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

internal static class TargetBudgetProbe
{
    public static IEnumerable<(string, bool)> Run(RenderAuthoringPlan plan, RenderSceneDocument? scene)
    {
        var graph = new ShaderGraphBuilder();
        var source = new ShaderSourceSpan("TargetBudgetProbe.cs", 14, 1, "MixedResources");
        var uv = graph.Input<ShaderFloat2>("uv", source: source);
        var value = graph.Constant(Vector4.Zero, ShaderSemantic.LinearColor);
        for (int i = 0; i < 4; i++)
            value = graph.Add(value, graph.Sample(graph.ColorBuffer("layer" + i), uv, graph.Constant(0f)));
        var motion = RenderMotionShader.Sample(graph, graph.Motion2D("sceneMotion"), uv);
        value = graph.Scale(value, graph.Select(motion.Valid, graph.Constant(1f), graph.Constant(0f)));
        var program = graph.Build("mixedBudget", value);
        var report = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("mixed", "shader", [], program)]), "webgpu");
        var budget = report.StorageBufferBudgets.Single();
        yield return ("budget-counts-motion-table-and-excludes-texture", budget.DeclaredBindings == 9
            && budget.WrapperBindings == 4 && budget.NamedResources.Length == 4 && budget.MotionTableBindings == 1
            && budget.Stage == "compute" && budget.Limit == 8);
        yield return ("budget-rejection-keeps-source-and-numeric-actual", report.Diagnostics.Any(d =>
            d.Code == "TARGET_STORAGE_BUFFER_LIMIT" && d.Subject == "pass:mixed" && d.Actual == "9" && d.Source?.File == source.File));
        budget.NamedResources[0] = "changed";
        yield return ("budget-report-owns-resource-names", report.StorageBufferBudgets[0].NamedResources[0] != "changed");
        var caller = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("caller", "compute", [], program, 12)]), "webgpu");
        yield return ("budget-preserves-caller-lower-bound", caller.StorageBufferBudgets.Single().DeclaredBindings == 12
            && caller.Diagnostics.Any(d => d.Code == "TARGET_STORAGE_BUFFER_LIMIT" && d.Actual == "12"));
        var windows = RenderTargetSupport.Check(new RenderTargetCheckRequest([new("mixed", "shader", [], program)]), "windows");
        yield return ("budget-does-not-impose-web-limit-on-windows", windows.StorageBufferBudgets.Single().Limit is null
            && windows.Diagnostics.All(d => d.Code != "TARGET_STORAGE_BUFFER_LIMIT"));
        using var json = JsonDocument.Parse(RenderTargetSupportJson.Write(report));
        yield return ("budget-json-before-compiler", json.RootElement.GetProperty("storageBufferBudgets")[0].GetProperty("declaredBindings").GetInt32() == 9
            && json.RootElement.GetProperty("scope").GetString()!.Contains("no-compiler-invocation", StringComparison.Ordinal));
        if (scene is not null)
        {
            var coverage = RenderTargetSupport.Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile);
            var withScene = scene.Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile);
            yield return ("scene-check-retains-pass-budgets", withScene.StorageBufferBudgets.Length > 0
                && RenderTargetSupportJson.Write(withScene).Contains("storageBufferBudgets", StringComparison.Ordinal)
                && withScene.StorageBufferBudgets.Select(b => b.DeclaredBindings).SequenceEqual(coverage.StorageBufferBudgets.Select(b => b.DeclaredBindings)));
        }
    }
}
