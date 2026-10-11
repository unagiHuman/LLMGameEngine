using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Showcase.CommonRendering;

/// <summary>Focused CPU checks for uncooked common Material definitions, Scene bindings and pre-raster field ownership.</summary>
internal static class MaterialDocumentProbe
{
    public static List<(string, bool)> Run()
    {
        var checks = new List<(string, bool)>(); const string profile = RenderTargetSupport.RenderAuthoringWebGpuProfile;
        var plan = ViewMaterialRecipe.BuildPlan(); var document = ViewMaterialRecipe.BuildScene();
        var restoredPlan = RenderAuthoringPlanJson.Parse(plan.CanonicalJson); var restored = RenderSceneDocumentJson.Parse(document.CanonicalJson);
        var binding = document.ToForwardScene().Materials.Single(m => m.Id == "linear").ProgramBinding!;
        var fragment = plan.InspectMaterialPrograms().Single().Fragment;
        checks.Add(("material-plan-schema3-ir-and-fields-roundtrip", plan.JsonSchemaVersion == 3 && restoredPlan.CanonicalJson == plan.CanonicalJson && restoredPlan.Sha256 == plan.Sha256
            && restoredPlan.InspectMaterialPrograms().Single().Fragment.IrSha256 == fragment.IrSha256 && restoredPlan.InspectMaterialInputs().Single().ResourceId == ViewMaterialRecipe.FieldResource));
        checks.Add(("material-scene-schema2-binding-roundtrip", document.JsonSchemaVersion == 2 && restored.CanonicalJson == document.CanonicalJson && restored.Sha256 == document.Sha256
            && restored.ToForwardScene().Materials.Single(m => m.Id == "linear").ProgramBinding!.ContentSha256 == binding.ContentSha256));
        checks.Add(("material-field-prepass-excludes-depth-post-diagnostics", plan.InspectMaterialPrepassIds().SequenceEqual(new[] { "material-field-update" })
            && plan.InspectPasses().Where(p => p.Id.StartsWith("view-", StringComparison.Ordinal)).Any(p => p.Program is { } program && RenderViewInputs.RequiresImplicitDepth(program))));
        checks.Add(("material-srgb-data-textures-and-generated-mips-preserved", binding.Textures["albedo"].ColorSpace == TextureColorSpace.Srgb && binding.Textures["gainMap"].ColorSpace == TextureColorSpace.Data
            && binding.Textures.Values.All(t => t.MipCount > 1) && restored.ToForwardScene().Materials.Single(m => m.Id == "linear").ProgramBinding!.Textures["gainMap"].ContentSha256 == binding.Textures["gainMap"].ContentSha256));
        var userValues = new Dictionary<string, float[]> { ["tint"] = [.65f, .8f, .45f] };
        var owned = new MaterialProgramBinding(binding.ProgramId, userValues, binding.Textures).WithFields(binding.Fields); userValues["tint"][0] = 99;
        var returned = owned.Uniforms["tint"]; returned[1] = 99;
        checks.Add(("material-uniform-values-owned-and-inspection-copied", owned.Uniforms["tint"].SequenceEqual(binding.Uniforms["tint"]) && owned.ContentSha256 == binding.ContentSha256));
        var edited = owned.WithUniforms(new Dictionary<string, float[]> { ["tint"] = [.3f, .8f, .45f] });
        checks.Add(("material-uniform-update-keeps-static-resource-identity", edited.ContentSha256 != owned.ContentSha256 && edited.StaticContentSha256 == owned.StaticContentSha256
            && edited.Fields["illumination"] == owned.Fields["illumination"] && edited.Textures["albedo"].ContentSha256 == owned.Textures["albedo"].ContentSha256));
        checks.Add(("material-windows-common-source-supported", document.Check(plan, "windows").CanExecute));
        checks.Add(("material-webgpu-common-source-supported", document.Check(plan, "webgpu", profile).CanExecute));
        using var packet = JsonDocument.Parse(document.ToWebGpuPacketJson(plan)); var packetRoot = packet.RootElement; string body = packetRoot.GetProperty("sceneCanonicalJson").GetString()!;
        var packetBinding = packetRoot.GetProperty("scene").GetProperty("materials").EnumerateArray().Single(m => m.GetProperty("id").GetString() == "linear").GetProperty("program");
        var uniformBytes = packetBinding.GetProperty("uniformDataBase64").GetBytesFromBase64();
        float At(int slot, int component) => BitConverter.Int32BitsToSingle(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(uniformBytes.AsSpan(slot * 16 + component * 4, 4)));
        checks.Add(("material-packet3-exact-body-hash", packetRoot.GetProperty("schemaVersion").GetInt32() == 3 && packetRoot.GetProperty("scene").GetRawText() == body
            && packetRoot.GetProperty("sceneSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)))));
        checks.Add(("material-packet-uniform-field-layout-matches-windows", uniformBytes.SequenceEqual(MaterialShaderAuthoring.UniformData(fragment, binding)) && uniformBytes.Length == 384
            && At(0, 0) == ViewMaterialRecipe.Tint.X && At(16, 0) == binding.Textures["albedo"].MipCount && At(17, 0) == binding.Textures["gainMap"].MipCount
            && At(20, 0) == 4 && At(20, 1) == 3 && At(20, 2) == 1 && At(20, 3) == 0 && packetBinding.GetProperty("fields")[0].GetProperty("resource").GetString() == ViewMaterialRecipe.FieldResource));
        var oldBuilder = new RenderAuthoringBuilder(); var oldPlan = oldBuilder.Build(oldBuilder.ToneMap("tone", oldBuilder.SceneColor));
        checks.Add(("material-addition-preserves-old-plan-and-scene-schemas", oldPlan.JsonSchemaVersion == 1 && RenderAuthoringPlanJson.Parse(oldPlan.CanonicalJson).CanonicalJson == oldPlan.CanonicalJson
            && SceneRecipe.Build().JsonSchemaVersion == 1 && JsonDocument.Parse(SceneRecipe.Build().ToWebGpuPacketJson()).RootElement.GetProperty("schemaVersion").GetInt32() == 2));
        checks.Add(("material-undefined-program-rejected-before-cook", Has(document.Check(oldPlan, "webgpu", profile), "TARGET_SCENE_MATERIAL_PROGRAM_MISSING")));
        var wrongField = WithBinding(document, binding.WithFields(new Dictionary<string, RenderMaterialFieldBinding> { ["illumination"] = new("other-field", 4, 3) }));
        checks.Add(("material-field-owner-metadata-mismatch-rejected", Has(wrongField.Check(plan, "webgpu", profile), "TARGET_SCENE_MATERIAL_FIELD_MISMATCH")));
        var wrongValues = WithBinding(document, binding.WithUniforms(new Dictionary<string, float[]>()));
        checks.Add(("material-uniform-shape-mismatch-rejected", Has(wrongValues.Check(plan, "windows"), "MATERIAL_UNIFORM_BINDING")));
        var wrongMeaning = new MaterialProgramBinding(binding.ProgramId, binding.Uniforms, new Dictionary<string, Texture2DAsset>
        { ["albedo"] = new(1, 1, [128,128,128,255], TextureColorSpace.Data), ["gainMap"] = binding.Textures["gainMap"] }).WithFields(binding.Fields);
        checks.Add(("material-texture-meaning-mismatch-rejected", Has(WithBinding(document, wrongMeaning).Check(plan, "webgpu", profile), "MATERIAL_TEXTURE_COLOR_SPACE")));
        var altered = JsonNode.Parse(document.CanonicalJson)!; altered["materials"]!.AsArray().Single(m => m!["id"]!.GetValue<string>() == "linear")!["programBinding"]!["contentSha256"] = new string('0', 64);
        checks.Add(("material-source-binding-hash-tamper-rejected", Rejected(() => RenderSceneDocumentJson.Parse(altered.ToJsonString()), "SCENE_DOCUMENT_MATERIAL_BINDING_HASH")));
        checks.Add(("material-nonidentity-vertex-profile-rejected", new RenderAuthoringMaterialProgram("stretch", fragment, MaterialShaderAuthoring.Vertex("stretch")).CheckWebGpu().Any(d => d.Code == "TARGET_MATERIAL_VERTEX_UNSUPPORTED")));
        checks.Add(("material-field-depth-cycle-rejected-before-cook", Rejected(() => FieldPlan(depth: true), "AUTHORING_MATERIAL_FIELD_SCENE_DEPENDENCY")));
        checks.Add(("material-field-implicit-compute-input-rejected-before-cook", Rejected(() => FieldPlan(implicitDepth: true), "COMPUTE_SHADER_PARAMETER")));
        checks.Add(("material-field-camera-only-view-allowed", FieldPlan(cameraOnly: true).InspectMaterialPrepassIds().SequenceEqual(new[] { "field" })));
        var singular = document.ToForwardScene() with { Camera = document.ToForwardScene().Camera with { ViewProjection = new Matrix4x4() } };
        checks.Add(("view-source-camera-inversion-rejected-only-when-used", Has(RenderSceneDocument.FromScene(singular).Check(plan, "windows"), "COLOR_VIEW_CAMERA")
            && RenderSceneDocument.FromScene(singular with { Materials = SceneRecipe.Build().ToForwardScene().Materials }).Check(oldPlan, "windows").CanExecute));
        var libraryArray = plan.InspectMaterialPrograms(); libraryArray[0] = libraryArray[0] with { Id = "callerEdit" };
        checks.Add(("material-program-inspection-array-owned", plan.InspectMaterialPrograms().Single().Id == ViewMaterialRecipe.ProgramId));
        return checks;
    }

    private static RenderSceneDocument WithBinding(RenderSceneDocument source, MaterialProgramBinding binding)
    { var scene = source.ToForwardScene(); int index = Array.FindIndex(scene.Materials, m => m.Id == "linear"); scene.Materials[index] = scene.Materials[index] with { ProgramBinding = binding }; return RenderSceneDocument.FromScene(scene); }
    private static bool Has(RenderTargetCheckResult check, string code) => !check.CanExecute && check.Diagnostics.Any(d => d.Code == code);
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
    private static RenderAuthoringPlan FieldPlan(bool depth = false, bool implicitDepth = false, bool cameraOnly = false)
    {
        var b = new RenderAuthoringBuilder(); b.MaterialProgram(ViewMaterialRecipe.ProgramId, ViewMaterialRecipe.MaterialFragment());
        var output = b.StorageBuffer("material-field", new(4, 3)); var g = new ShaderGraphBuilder(); var value = g.Constant(Vector4.One);
        Dictionary<string, RenderAuthoringSample>? samples = null;
        if (depth) { value = g.Compose(g.Broadcast(g.SampleDepth(g.Depth2D("depthWitness"), g.Input<ShaderFloat2>("uv"))), g.Constant(1f)); samples = new() { ["depthWitness"] = RenderAuthoringSample.Depth() }; }
        if (implicitDepth) value = g.Compose(g.Broadcast(g.Input<ShaderFloat>(RenderViewInputs.ViewDepthInput)), g.Constant(1f));
        if (cameraOnly)
        {
            g.RegisterNative(new("cameraWitness", ShaderValueType.Float4, ShaderSemantic.None, [new("eye", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "float4(abs(eye),1)", [ShaderStage.Compute], ["float32"]));
            value = g.Call<ShaderFloat4>("cameraWitness", null, ShaderValue.From(RenderViewShader.Eye(g)));
        }
        b.Compute("field", g.Build("commonFieldWitness", value), output, samples: samples); b.MaterialField(ViewMaterialRecipe.ProgramId, "illumination", output);
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }
}
