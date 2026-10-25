using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Showcase.CommonRendering;

/// <summary>Focused source contracts for Motion with scoped View color and independent Shared numerical History.</summary>
internal static class MotionHistoryDocumentProbe
{
    public static List<(string Name, bool Passed)> Run(RenderSceneDocument document, RenderAuthoringPlan plan)
    {
        var checks = new List<(string Name, bool Passed)>();
        checks.Add(("motion-history-plan-owned-json-roundtrip", plan.UsesMotion && plan.JsonSchemaVersion == 2 && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson));
        checks.Add(("motion-history-scene-keeps-legacy-source-schema", document.JsonSchemaVersion == 1 && RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson));
        checks.Add(("motion-history-common-windows-and-webgpu-support", document.Check(plan, "windows").CanExecute && document.Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute));
        var histories = plan.InspectHistories(); var view = histories.Single(h => h.Id == MotionHistoryRecipe.ViewHistory); var counter = histories.Single(h => h.Id == MotionHistoryRecipe.CounterHistory);
        checks.Add(("motion-history-distinct-scopes-and-nonzero-initial-values", histories.Length == 2 && view.ResetScope == RenderAuthoringHistoryResetScope.View && view.ColorSpace == ShaderSemantic.LinearColor
            && view.InitialColor == MotionHistoryRecipe.ViewInitial && counter.ResetScope == RenderAuthoringHistoryResetScope.Shared && counter.ColorSpace == ShaderSemantic.None
            && counter.InitialColor == new Vector4(3, 0, 0, 0) && counter.Extent == new RenderAuthoringBufferExtent(1, 1)));
        var passes = plan.InspectPasses(); var resolve = passes.Single(p => p.Id == MotionHistoryRecipe.ResolvePass); var recurrence = passes.Single(p => p.Id == MotionHistoryRecipe.CounterPass);
        checks.Add(("motion-history-clock-and-numeric-input-roles", resolve.HistoryClockUniforms.SequenceEqual(new[] { MotionHistoryRecipe.ClockUniform, MotionHistoryRecipe.RejectUniform })
            && resolve.NumericHistoryInputUniforms.Length == 0 && recurrence.NumericHistoryInputUniforms.SequenceEqual(new[] { MotionHistoryRecipe.StepUniform }) && recurrence.HistoryClockUniforms.Length == 0));
        checks.Add(("motion-history-consumer-explicit-motion-and-history-bindings", resolve.Samples["sceneMotion"].Kind == RenderMotionSampling.Kind && resolve.Samples["previousColor"].ResourceId == view.ResourceId
            && resolve.Samples["previousColor"].Filter == TextureFilter.Nearest && resolve.Samples["previousColor"].Address == TextureAddress.Clamp && RenderMotionSampling.RequiresMotion(resolve.Program!)));
        checks.Add(("motion-history-source-stores-resolved-and-numerical-values", view.SourceResourceId == resolve.Output && counter.SourceResourceId == recurrence.Output
            && plan.InspectBuffers().Select(b => b.ResourceId).Order(StringComparer.Ordinal).SequenceEqual(new[] { MotionHistoryRecipe.CounterResource, MotionHistoryRecipe.MotionResource, MotionHistoryRecipe.ResolvedResource, MotionHistoryRecipe.SampledResource }.Order(StringComparer.Ordinal))));
        recurrence.Uniforms[MotionHistoryRecipe.StepUniform][0] = 99;
        checks.Add(("motion-history-inspection-cannot-mutate-uniform-state", plan.InspectPasses().Single(p => p.Id == MotionHistoryRecipe.CounterPass).Uniforms[MotionHistoryRecipe.StepUniform][0] == 1));
        var binding = MotionHistoryRecipe.Binding(plan);
        using var packet = JsonDocument.Parse(document.ToWebGpuPacketJson(plan, binding)); var root = packet.RootElement; string body = root.GetProperty("sceneCanonicalJson").GetString()!;
        checks.Add(("motion-history-packet4-exact-hash-and-small-binding", root.GetProperty("schemaVersion").GetInt32() == 4 && root.GetProperty("scene").GetRawText() == body
            && root.GetProperty("sceneSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)))
            && root.GetProperty("scene").GetProperty("frame").GetProperty("motion").GetProperty("binding").GetProperty("buildHash").GetString() == plan.Sha256 && !body.Contains("canonicalState", StringComparison.OrdinalIgnoreCase)));
        checks.Add(("motion-history-requires-complete-valid-source-binding", Rejected(() => document.ToWebGpuPacketJson(plan), "SCENE_DOCUMENT_MOTION_BINDING_REQUIRED")
            && Rejected(() => document.ToWebGpuPacketJson(plan, binding with { StateSha256 = new string('0', 64) }), "FRAME_STATE_HASH")));
        checks.Add(("motion-history-numeric-state-cannot-use-view-scope", Rejected(() => ParseWithHistoryScope(plan, MotionHistoryRecipe.CounterHistory, "View"), "AUTHORING_NUMERIC_HISTORY_INPUT_VIEW_STATE_UNSUPPORTED")));
        checks.Add(("motion-history-color-must-be-view-scoped-with-numeric-input", Rejected(() => ParseWithHistoryScope(plan, MotionHistoryRecipe.ViewHistory, "Shared"), "AUTHORING_NUMERIC_HISTORY_INPUT_COLOR_HISTORY_UNSUPPORTED")));
        checks.Add(("motion-history-clock-and-state-input-cannot-overlap", Rejected(() => ParseWithOverlappingRole(plan), "AUTHORING_HISTORY_UNIFORM_DUPLICATE_OR_OVERLAP")));
        return checks;
    }
    private static void ParseWithHistoryScope(RenderAuthoringPlan plan, string id, string scope)
    { var json = JsonNode.Parse(plan.CanonicalJson)!; json["histories"]!.AsArray().Single(h => h!["id"]!.GetValue<string>() == id)!["resetScope"] = scope; _ = RenderAuthoringPlanJson.Parse(json.ToJsonString()); }
    private static void ParseWithOverlappingRole(RenderAuthoringPlan plan)
    { var json = JsonNode.Parse(plan.CanonicalJson)!; var pass = json["passes"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == MotionHistoryRecipe.CounterPass)!; pass["historyClocks"] = new JsonArray(MotionHistoryRecipe.StepUniform); _ = RenderAuthoringPlanJson.Parse(json.ToJsonString()); }
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
}
