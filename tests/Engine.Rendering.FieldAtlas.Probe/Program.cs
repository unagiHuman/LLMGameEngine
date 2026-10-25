using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 1) return 2;
var checks = new List<FieldAtlasCase>();
void Check(string name, bool passed, string detail = "") => checks.Add(new(name, passed, detail));
void Reject(string name, string expected, Action action)
{
    string? code = null;
    try { action(); } catch (RenderContractException ex) { code = ex.Code; }
    catch (ShaderBuildException ex) { code = ex.Diagnostic.Code; }
    Check(name, code == expected, "expected=" + expected + "; actual=" + code);
}
static bool Close(Vector2 a, Vector2 b) => Vector2.Distance(a, b) < .00001f;
try
{
    var x = new RenderFieldAxis(new(-9, 0), new(-1, 3), new(2, 10), new(8, 17));
    var y = RenderFieldAxis.Uniform(-3, 5, 9);
    var density = new RenderFieldChannel<ShaderFloat>("density", 0);
    var velocity = new RenderFieldChannel<ShaderFloat2>("velocity", 2, 3);
    var rgba = new RenderFieldChannel<ShaderFloat4>("rgba", 0, 1, 2, 3);
    var state = new RenderFieldSlot("state", density, rgba);
    var motion = new RenderFieldSlot("motion", velocity);
    var extra = new RenderFieldSlot("extra", rgba);
    var domain = new RenderFieldDomain2D(x, y);
    var layout = new RenderFieldLayout(domain, [state, motion, extra]);
    Check("piecewise-knots", x.ToSample(-1) == 3 && x.ToSample(2) == 10 && x.ToWorld(10) == 2);
    Check("clamp-world-boundary", x.ToSample(-100) == 0 && x.ToSample(100) == 17 && y.ToWorld(-1) == -3);
    Check("declared-byte-accounting", layout.Width == 18 && layout.SliceHeight == 9 && layout.Height == 27 && layout.LogicalBytes == 18 * 27 * 16);
    var mutableKnots = x.Knots; mutableKnots[0] = new(100, 0);
    Check("axis-array-independent", x.Minimum == -9);
    var mutableSlots = layout.Slots; mutableSlots[0] = extra;
    Check("slot-array-independent", ReferenceEquals(layout.Slot("state"), state));
    Reject("reject-axis-order", "FIELD_AXIS_KNOTS", () => _ = new RenderFieldAxis(new(1, 0), new(0, 2)));
    Reject("reject-axis-nonfinite", "FIELD_AXIS_KNOTS", () => _ = new RenderFieldAxis(new(float.NaN, 0), new(1, 2)));
    Reject("reject-axis-index-origin", "FIELD_AXIS_KNOTS", () => _ = new RenderFieldAxis(new(0, 1), new(1, 2)));
    Reject("reject-nonfinite-coordinate", "FIELD_COORDINATE_FINITE", () => x.ToSample(float.PositiveInfinity));
    Reject("reject-channel-width", "FIELD_CHANNEL_CONTRACT", () => _ = new RenderFieldChannel<ShaderFloat2>("bad", 0));
    Reject("reject-channel-index", "FIELD_CHANNEL_CONTRACT", () => _ = new RenderFieldChannel<ShaderFloat>("bad", 4));
    Reject("reject-duplicate-slot", "FIELD_LAYOUT_CONTRACT", () => _ = new RenderFieldLayout(domain, [state, state]));
    Reject("reject-foreign-slot", "FIELD_SLOT_OWNER", () => layout.SlotIndex(new("state", density)));
    Reject("reject-channel-type", "FIELD_CHANNEL_TYPE_OR_NAME", () => state.Channel<ShaderFloat2>("density"));
    foreach (var stage in new[] { ShaderStage.Compute, ShaderStage.Fragment })
    {
        var g = new ShaderGraphBuilder(); var p = g.Input<ShaderFloat2>("point");
        var uv = RenderFieldCoordinates.WorldToUv(g, layout, motion, p);
        var result = g.Vector4(g.Component(uv, 0), g.Component(uv, 1), g.Constant(0f), g.Constant(1f));
        var program = g.Build("fieldCoordinates", result, stage);
        bool same = true;
        foreach (var point in new[] { new Vector2(-100, -100), new(-9, -3), new(-1, .25f), new(1, 3), new(8, 5), new(100) })
        {
            var actual = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["point"] = new(point, 0, 0) });
            same &= Close(new(actual.X, actual.Y), layout.WorldToUv(motion, point));
        }
        Check("cpu-gpu-expression-coordinate-parity-" + stage, same);
        Check("coordinate-native-resource-zero-" + stage, program.NativeFunctions.Length == 0 && program.Resources.Length == 0);
    }
    {
        var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
        var point = RenderFieldCoordinates.WorldFromAtlasUv(g, layout, uv);
        var output = g.Vector4(g.Component(point, 0), g.Component(point, 1), g.Constant(0f), g.Constant(1f));
        var program = g.Build("atlasWorldPoint", output);
        bool same = true;
        for (int slot = 0; slot < 3; slot++)
        {
            var address = new Vector2((7 + .5f) / layout.Width, (4 + .5f + slot * layout.SliceHeight) / layout.Height);
            var value = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["uv"] = new(address, 0, 0) });
            same &= Close(new(value.X, value.Y), domain.ToWorld(new(7, 4)));
        }
        Check("all-slices-decode-same-world-node", same);
    }
    var resources = new ColorPipelineBuilder();
    var extent = RenderBufferExtent.LayeredRows(layout.Width, layout.SliceHeight, layout.SlotCount);
    var current = resources.StorageBuffer("field", extent);
    var history = resources.NumericHistory("field", extent);
    foreach (var kind in new[] { RenderShaderKind.Compute, RenderShaderKind.Material })
    {
        var b = new RenderShaderBuilder(kind); var g = b.Graph;
        var field = RenderFieldBinding.BindCurrent(b, layout, current);
        Check("explicit-sampler-reuse-" + kind, ReferenceEquals(field, RenderFieldBinding.BindCurrent(b, layout, current)));
        string coordinateName = kind == RenderShaderKind.Material ? "uv" : "point";
        var p = g.Input<ShaderFloat2>(coordinateName);
        var at = field.At(p);
        var sample = at.Sample(state); var c = sample.Read(density);
        var vv = at.Sample(motion).Read(velocity);
        Check("first-slot-expression-shared-" + kind, at.Uv(state).NodeId == at.FirstSlotUv.NodeId);
        Reject("reject-channel-owner-" + kind, "FIELD_CHANNEL_OWNER", () => sample.Read(new RenderFieldChannel<ShaderFloat>("density", 0)));
        ShaderProgram program;
        var inputs = new Dictionary<string, Vector4> { [coordinateName] = Vector4.Zero };
        Vector4 Sampler(string _, Vector2 uv, float lod) => new(10, 20, 30, 40);
        if (kind == RenderShaderKind.Material)
        {
            var color = g.Compose(g.Scale(g.Constant(Vector3.One, ShaderSemantic.LinearColor), c), g.Constant(1f));
            program = g.BuildSurface("readField", new(color, g.Divide(g.Component(vv, 0), g.Constant(100f)),
                g.Divide(g.Component(vv, 1), g.Constant(100f)), g.Constant(Vector3.Zero, ShaderSemantic.LinearColor),
                g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal)));
            MaterialShaderAuthoring.Validate(program, MaterialShaderAuthoring.Vertex());
            var value = ShaderEvaluator.EvaluateSurface(program, inputs, Sampler);
            Check("typed-channel-read-" + kind, value.BaseColor == new Vector4(10, 10, 10, 1)
                && MathF.Abs(value.Metallic - .3f) < .00001f && MathF.Abs(value.Roughness - .4f) < .00001f);
        }
        else
        {
            program = g.Build("readField", g.Vector4(c, g.Component(vv, 0), g.Component(vv, 1), g.Constant(1f)));
            var value = ShaderEvaluator.Evaluate(program, inputs, Sampler);
            Check("typed-channel-read-" + kind, value == new Vector4(10, 30, 40, 1));
        }
        Check("sample-one-resource-native-zero-" + kind, program.Resources.Length == 1 && program.NativeFunctions.Length == 0);
    }
    {
        ShaderProgram DeclareReads(bool share)
        {
            var b = new RenderShaderBuilder(); var g = b.Graph;
            var field = RenderFieldBinding.BindCurrent(b, layout, current);
            var point = g.Input<ShaderFloat2>("point"); var at = share ? field.At(point) : null;
            RenderFieldShaderSample Read(RenderFieldSlot slot) => at is null ? field.Sample(slot, point) : at.Sample(slot);
            var a = Read(state).Read(density); var m = Read(motion).Read(velocity); var e = Read(extra).Read(rgba);
            return g.Build("sharedFieldReads", g.Vector4(a, g.Component(m, 0), g.Component(m, 1), g.Component(e, 3)));
        }
        var shared = DeclareReads(true); var separate = DeclareReads(false);
        var sharedCost = ShaderAuthoringInspection.InspectCost(shared);
        var separateCost = ShaderAuthoringInspection.InspectCost(separate);
        Check("explicit-point-sharing-reduces-authored-nodes", sharedCost.AuthoredNodes < separateCost.AuthoredNodes,
            "shared=" + sharedCost.AuthoredNodes + "; separate=" + separateCost.AuthoredNodes);
        var parameters = new Dictionary<string, Vector4> { ["point"] = new(1, 2, 0, 0) };
        Vector4 Sampler(string _, Vector2 uv, float lod) => new(uv.X, uv.Y, lod, 1);
        Check("shared-point-preserves-numeric-reads", Vector4.Distance(
            ShaderEvaluator.Evaluate(shared, parameters, Sampler), ShaderEvaluator.Evaluate(separate, parameters, Sampler)) < .00001f);
    }
    {
        var b = new RenderShaderBuilder(); var field = RenderFieldBinding.BindHistory(b, layout, history);
        Check("numeric-history-role", field.IsHistory && field.ResourceId == history.ResourceId && field.Filter == TextureFilter.Nearest);
        Reject("cross-resource-owner", "FIELD_RESOURCE_OWNER", () => RenderFieldBinding.BindCurrent(b, layout, new ColorPipelineBuilder().StorageBuffer("other", extent), "other"));
        Reject("binding-name-conflict", "FIELD_BINDING_CONFLICT", () => RenderFieldBinding.BindCurrent(b, layout, current, "fieldPrevious"));
    }
    Reject("reject-material-history", "FIELD_HISTORY_MATERIAL_UNSUPPORTED", () => RenderFieldBinding.BindHistory(new(RenderShaderKind.Material), layout, history));
    Reject("reject-colour-history", "FIELD_NUMERIC_HISTORY_REQUIRED", () => RenderFieldBinding.BindHistory(new(), layout, resources.History("colour")));
    Reject("reject-buffer-extent", "FIELD_BUFFER_LAYOUT", () => RenderFieldBinding.BindCurrent(new(), layout, resources.StorageBuffer("wrong", new(8, 8))));
    Reject("reject-buffer-format", "FIELD_BUFFER_FORMAT_OR_USAGE", () => RenderFieldBinding.BindCurrent(new(), layout, resources.StorageBuffer("packed", extent, format: RenderBufferFormat.R32Float)));
    Reject("reject-material-transient", "FIELD_MATERIAL_RETAINED_REQUIRED", () => RenderFieldBinding.BindCurrent(new(RenderShaderKind.Material), layout,
        resources.StorageBuffer("transient", extent, lifetime: RenderResourceLifetime.FrameTransient)));
    {
        var b = new RenderShaderBuilder(); var field = RenderFieldBinding.BindCurrent(b, layout, current);
        Reject("reject-expression-owner", "FIELD_COORDINATE_OWNER_OR_SEMANTIC", () => field.Sample(state, new ShaderGraphBuilder().Constant(Vector2.Zero)));
        Reject("reject-world-semantic", "FIELD_WORLD_POSITION_REQUIRED", () => field.SampleWorldXZ(state, b.Graph.Constant(Vector3.Zero)));
    }
    var minUv = layout.WorldToUv(motion, new(-100)); var maxUv = layout.WorldToUv(motion, new(100));
    Check("slice-border-stays-between-source-centres", minUv.Y * layout.Height - .5f > layout.SliceHeight
        && maxUv.Y * layout.Height - .5f < 2 * layout.SliceHeight - 1);
    var example = FieldAtlasMinimalExample.Declare(new());
    Check("minimal-example-builds", example.Consumer.Program.NativeFunctions.Length == 0 && example.Consumer.Program.Resources.Length == 1);
}
catch (Exception ex) { Check("unexpected-exception", false, ex.ToString()); }
var report = new FieldAtlasReport("field-atlas-focused-cpu", checks.All(c => c.Passed), checks,
    "CPU declaration/ownership/typed IR evaluator checks only. No GPU, target capability or visual-quality certification.");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
File.WriteAllText(args[0], JsonSerializer.Serialize(report, FieldAtlasJsonContext.Default.FieldAtlasReport));
Console.WriteLine($"field-atlas-focused-cpu: {checks.Count(c => c.Passed)}/{checks.Count}; passed={report.Passed}");
return report.Passed ? 0 : 1;

internal sealed record FieldAtlasCase(string Name, bool Passed, string Detail);
internal sealed record FieldAtlasReport(string Probe, bool Passed, List<FieldAtlasCase> Checks, string Scope);
[JsonSerializable(typeof(FieldAtlasReport))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class FieldAtlasJsonContext : JsonSerializerContext { }
