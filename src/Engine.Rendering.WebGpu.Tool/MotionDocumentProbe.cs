using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Showcase.CommonRendering;

/// <summary>Focused CPU checks for common Motion intent and owned packet metadata. No shader cook or GPU execution.</summary>
internal static class MotionDocumentProbe
{
    public static List<(string Name, bool Passed)> Run(RenderSceneDocument document, RenderAuthoringPlan plan)
    {
        var checks = new List<(string Name, bool Passed)>(); var scene = document.ToForwardScene(); var binding = MotionRecipe.Binding(plan);
        checks.Add(("motion-common-plan-json-roundtrip-exact", plan.UsesMotion && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).CanonicalJson == plan.CanonicalJson));
        checks.Add(("motion-scene-json-keeps-incarnation-and-legacy-schema", document.JsonSchemaVersion == 1 && RenderSceneDocumentJson.Parse(document.CanonicalJson).CanonicalJson == document.CanonicalJson));
        checks.Add(("motion-common-source-target-checks", document.Check(plan, "windows").CanExecute && document.Check(plan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute));
        checks.Add(("motion-export-requires-explicit-binding", Rejected(() => document.ToWebGpuPacketJson(plan), "SCENE_DOCUMENT_MOTION_BINDING_REQUIRED")));
        using var packet = JsonDocument.Parse(document.ToWebGpuPacketJson(plan, binding)); var root = packet.RootElement;
        string body = root.GetProperty("sceneCanonicalJson").GetString()!; var frame = root.GetProperty("scene").GetProperty("frame"); var metadata = frame.GetProperty("motion");
        checks.Add(("motion-packet4-exact-body-hash", root.GetProperty("schemaVersion").GetInt32() == 4 && root.GetProperty("scene").GetRawText() == body
            && root.GetProperty("sceneSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)))));
        checks.Add(("motion-packet-small-binding-and-instance-incarnation", metadata.GetProperty("binding").EnumerateObject().Select(p => p.Name).SequenceEqual(new[] { "runId", "buildHash", "assetHash", "tick", "simEpoch", "renderEpoch" })
            && metadata.GetProperty("binding").GetProperty("buildHash").GetString() == plan.Sha256 && !body.Contains("canonicalState", StringComparison.OrdinalIgnoreCase)
            && frame.GetProperty("instances").EnumerateArray().Zip(scene.Instances).All(p => p.First.GetProperty("sourceEntityId").GetString() == p.Second.SourceEntityId && p.First.GetProperty("motionIdentity").GetString() == p.Second.MotionIdentity)));
        checks.Add(("motion-invalid-full-binding-rejected", Rejected(() => document.ToWebGpuPacketJson(plan, binding with { StateSha256 = new string('0', 64) }), "FRAME_STATE_HASH")));
        var noIdentity = scene.Instances.ToArray(); noIdentity[0] = noIdentity[0] with { MotionIdentity = null };
        checks.Add(("motion-missing-incarnation-before-cook", Has(RenderSceneDocument.Check(scene with { Instances = noIdentity }, plan, "windows"), "MOTION_IDENTITY_REQUIRED")));
        noIdentity[0] = noIdentity[0] with { MotionIdentity = new string('x', 257) };
        checks.Add(("motion-incarnation-length-bounded", Has(RenderSceneDocument.Check(scene with { Instances = noIdentity }, plan, "windows"), "MOTION_IDENTITY")));
        var jittered = scene with { Camera = CameraJitter.ApplyPixels(scene.Camera, new(.25f, -.5f), 121, 81) };
        using var jitterPacket = JsonDocument.Parse(RenderSceneDocument.FromScene(jittered).ToWebGpuPacketJson(plan, binding));
        var jitterFrame = jitterPacket.RootElement.GetProperty("scene").GetProperty("frame");
        checks.Add(("motion-jitter-metadata-does-not-reapply-projection", jitterFrame.GetProperty("uniform")[12].GetSingle() == jittered.Camera.ViewProjection.M41
            && jitterFrame.GetProperty("motion").GetProperty("jitterPixels")[0].GetSingle() == .25f && jitterFrame.GetProperty("motion").GetProperty("jitterPixels")[1].GetSingle() == -.5f));

        var previous = new ForwardFrameInput(binding, scene, "Desktop", false, false, []);
        var current = previous with { Scene = MotionRecipe.MovedScene(scene) }; var table = RenderMotionTable.Create(current, previous, 121, 81);
        var cold = RenderMotionTable.Create(current, null, 121, 81); var cut = RenderMotionTable.Create(current with { TemporalResetReason = "camera-cut" }, previous, 121, 81);
        checks.Add(("motion-cold-and-cut-zero-reprojection", !cold.Valid && !cut.Valid && !cold.Sample(new(.5f), .3f, 1).Valid && !cut.PreviousIncidentDirectionAtUv(new(.5f)).Valid));
        checks.Add(("motion-same-tick-camera-and-rigid-movement-valid", table.Valid && table.MatchedObjects == 2 && table.Sample(new(.5f), .3f, 0x12345678).Valid));
        var expectedCurrent = RenderViewInputs.Create(current.Scene.Camera).Sample(RenderViewInputs.TexelUv(new(.5f), 121, 81), .3f);
        Matrix4x4.Invert(current.Scene.Instances[1].World, out var inverse); var oldWorld = Vector3.Transform(expectedCurrent.WorldPosition, inverse * previous.Scene.Instances[1].World);
        var expected = RenderViewInputs.Create(previous.Scene.Camera).Project(oldWorld); var actual = table.Sample(new(.5f), .3f, 0x12345678);
        checks.Add(("motion-table-independent-rigid-coordinate-oracle", actual.Valid == expected.Valid && Vector2.Distance(actual.PreviousUv, expected.Uv) < 1e-6f && MathF.Abs(actual.PreviousDeviceDepth - expected.DeviceDepth) < 1e-6f));
        var incarnation = current.Scene.Instances.ToArray(); incarnation[1] = incarnation[1] with { MotionIdentity = "motion-right:2" };
        var reused = RenderMotionTable.Create(current with { Scene = current.Scene with { Instances = incarnation } }, previous, 121, 81);
        checks.Add(("motion-reused-objectid-invalid-only-that-object", reused.Valid && reused.MatchedObjects == 1 && !reused.Sample(new(.5f), .3f, 0x12345678).Valid));
        var generatedOld = RenderMotionFrame.Capture(previous, ownedMeshHashes: new Dictionary<string, string> { ["left"] = "fixed-left", ["right"] = "generated-frame-1" });
        var generatedNew = RenderMotionFrame.Capture(current, ownedMeshHashes: new Dictionary<string, string> { ["left"] = "fixed-left", ["right"] = "generated-frame-2" });
        var generated = RenderMotionTable.Create(generatedNew, generatedOld, 121, 81);
        checks.Add(("motion-generated-correspondence-conservatively-invalid", generated.Valid && generated.MatchedObjects == 1 && !generated.Sample(new(.5f), .3f, 0x12345678).Valid));
        var rewindPrevious = previous with { Binding = binding with { Tick = 1 } };
        checks.Add(("motion-rewind-and-epoch-change-cut-baseline", !RenderMotionTable.Create(current, rewindPrevious, 121, 81).Valid
            && !RenderMotionTable.Create(current with { Binding = binding with { SimEpoch = 2 } }, previous, 121, 81).Valid));
        var ray = table.PreviousIncidentDirectionAtUv(new(.5f)); var exported = table.Export(); exported[35] = 0;
        checks.Add(("motion-previous-orthographic-ray-and-owned-table", ray.Valid && ray.IncidentDirection == RenderViewInputs.Create(previous.Scene.Camera).Forward && table.Export()[35] == 1
            && !table.PreviousIncidentDirectionAtUv(new(-.01f, .5f)).Valid));
        var altered = JsonNode.Parse(plan.CanonicalJson)!; altered["passes"]![0]!["samples"]!["sceneMotion"]!["filter"] = "Linear";
        checks.Add(("motion-nearest-clamp-plan-contract", Rejected(() => RenderAuthoringPlanJson.Parse(altered.ToJsonString()), "AUTHORING_SAMPLE_KIND")));
        checks.Add(("motion-geometry-preraster-cycle-rejected", Rejected(GeometryPrepass, "AUTHORING_GEOMETRY_MOTION_PREPASS_UNSUPPORTED")));
        checks.Add(("motion-material-field-preraster-cycle-rejected", Rejected(MaterialPrepass, "AUTHORING_MATERIAL_FIELD_MOTION_PREPASS_UNSUPPORTED")));
        var withHistory = HistoryPlan();
        checks.Add(("motion-history-supported-on-both-executors", document.Check(withHistory, "windows").CanExecute
            && document.Check(withHistory, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute));
        return checks;
    }

    private static bool Has(RenderTargetCheckResult result, string code) => !result.CanExecute && result.Diagnostics.Any(d => d.Code == code);
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
    private static ShaderProgram PrepassProgram()
    { var g = new ShaderGraphBuilder(); return g.Build("motionForbiddenPrepass", g.SampleMotion(g.Motion2D("sceneMotion"), g.Input<ShaderFloat2>("uv"))); }
    private static RenderAuthoringPlan HistoryPlan()
    {
        var b = new RenderAuthoringBuilder(); var history = b.History("motion-history"); var buffer = b.StorageBuffer("motion-history-observation", RenderAuthoringBufferExtent.Render);
        b.Compute("motion-history-observation", PrepassProgram(), buffer, samples: new Dictionary<string, RenderAuthoringSample> { ["sceneMotion"] = RenderAuthoringSample.Motion() });
        b.StoreHistory(history, b.SceneColor); return b.Build(b.ToneMap("tone", b.SceneColor));
    }
    private static void GeometryPrepass()
    {
        var b = new RenderAuthoringBuilder(); var output = b.StorageBuffer("vertices", new(8, 1), RenderAuthoringBufferUsage.All | RenderAuthoringBufferUsage.VertexRead);
        b.Compute("motion-prepass", PrepassProgram(), output, samples: new Dictionary<string, RenderAuthoringSample> { ["sceneMotion"] = RenderAuthoringSample.Motion() });
        b.GeometryVertices("right", output, new(new(-1), new(1))); b.Build(b.ToneMap("tone", b.SceneColor));
    }
    private static void MaterialPrepass()
    {
        var b = new RenderAuthoringBuilder(); var field = b.StorageBuffer("field", new(2, 2));
        b.Compute("motion-prepass", PrepassProgram(), field, samples: new Dictionary<string, RenderAuthoringSample> { ["sceneMotion"] = RenderAuthoringSample.Motion() });
        var g = new ShaderGraphBuilder(); var sampled = g.Sample(g.StorageBuffer("field"), g.Input<ShaderFloat2>("uv"), g.Constant(0f));
        g.RegisterNative(new("motionFieldRgb", ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("field", ShaderValueType.Float4)], "field.xyz", [ShaderStage.Fragment], ["float32"]));
        var emitted = g.Call<ShaderFloat3>("motionFieldRgb", null, ShaderValue.From(sampled));
        var fragment = g.BuildSurface("motionFieldSurface", new(g.Constant(Vector4.One, ShaderSemantic.LinearColor), g.Constant(.2f), g.Constant(.55f), emitted, g.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));
        b.MaterialProgram("fieldProgram", fragment); b.MaterialField("fieldProgram", "field", field); b.Build(b.ToneMap("tone", b.SceneColor));
    }
}
