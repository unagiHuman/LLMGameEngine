using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;

/// <summary>Focused host-side checks for the new owned Scene export. They do not compile or execute shaders.</summary>
internal static class SceneDocumentProbe
{
    public static List<(string, bool)> Run(ForwardScene scene, RenderAuthoringPlan plan)
    {
        const string profile = RenderTargetSupport.RenderAuthoringWebGpuProfile;
        var checks = new List<(string, bool)>();
        var document = RenderSceneDocument.FromScene(scene, new(.055f, .095f, .14f, 1));
        var restored = RenderSceneDocumentJson.Parse(document.CanonicalJson);
        checks.Add(("scene-typed-json-roundtrip-exact", document.CanonicalJson == restored.CanonicalJson && document.Sha256 == restored.Sha256));
        var forward = restored.ToForwardScene(); forward.Validate();
        checks.Add(("scene-windows-values-preserved", scene.Camera == forward.Camera && scene.Instances.SequenceEqual(forward.Instances)
            && scene.Meshes.Zip(forward.Meshes).All(p => p.First.Id == p.Second.Id && p.First.Vertices.SequenceEqual(p.Second.Vertices) && p.First.Indices.SequenceEqual(p.Second.Indices))
            && scene.Materials.Zip(forward.Materials).All(p => p.First.Id == p.Second.Id && p.First.BaseColorLinear == p.Second.BaseColorLinear && p.First.Metallic == p.Second.Metallic && p.First.Roughness == p.Second.Roughness && p.First.BaseColorSrgbRgba.SequenceEqual(p.Second.BaseColorSrgbRgba) && p.First.BaseTexture?.ContentSha256 == p.Second.BaseTexture?.ContentSha256)));
        var caller = Copy(scene); var owned = RenderSceneDocument.FromScene(caller); string canonical = owned.CanonicalJson;
        caller.Meshes[0].Vertices[0].Position.X += .123f; caller.Meshes[0].Indices[0] = caller.Meshes[0].Indices[1]; caller.Materials[0].BaseColorSrgbRgba[0] ^= 255;
        caller.Instances[0] = caller.Instances[0] with { World = Matrix4x4.CreateTranslation(9, 9, 9) };
        checks.Add(("scene-caller-arrays-privately-owned", owned.CanonicalJson == canonical && RenderSceneDocument.FromScene(owned.ToForwardScene()).CanonicalJson == canonical));
        var returned = document.ToForwardScene(); returned.Meshes[0].Vertices[0].Position.X += .321f; returned.Materials[0].BaseColorSrgbRgba[0] ^= 255; returned.Instances[0] = returned.Instances[0] with { World = Matrix4x4.Identity };
        checks.Add(("scene-returned-arrays-do-not-mutate-owner", RenderSceneDocument.FromScene(document.ToForwardScene(), document.ClearColor, document.ShadowEnabled).CanonicalJson == document.CanonicalJson));
        byte[] pixels = [128, 64, 32, 255, 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255];
        var texture = new Texture2DAsset(2, 2, pixels, filter: TextureFilter.Linear, address: TextureAddress.Repeat, generateMips: true); string textureHash = texture.ContentSha256;
        pixels[0] = 0; var copiedMip = texture.CopyMip(0); copiedMip[0] = 255;
        var textureScene = Copy(scene); textureScene.Materials[0] = textureScene.Materials[0] with { BaseTexture = texture };
        var textureDocument = RenderSceneDocument.FromScene(textureScene); var textureRestored = RenderSceneDocumentJson.Parse(textureDocument.CanonicalJson).ToForwardScene().Materials[0].BaseTexture!;
        checks.Add(("scene-texture-pixels-and-mips-privately-owned", texture.Rgba[0] == 128 && texture.ContentSha256 == textureHash && textureRestored.ContentSha256 == textureHash && textureRestored.MipCount == 2 && textureRestored.CopyMip(1).SequenceEqual(texture.CopyMip(1))));
        using var packet = JsonDocument.Parse(document.ToWebGpuPacketJson()); var root = packet.RootElement; string body = root.GetProperty("sceneCanonicalJson").GetString()!;
        using var bodyDocument = JsonDocument.Parse(body);
        checks.Add(("scene-packet-body-sha256-and-envelope", root.GetProperty("schemaVersion").GetInt32() == 2 && root.GetProperty("sceneSha256").GetString() == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body))) && root.GetProperty("scene").GetRawText() == bodyDocument.RootElement.GetRawText()));
        var frame = root.GetProperty("scene").GetProperty("frame"); var uniform = frame.GetProperty("uniform").EnumerateArray().Select(v => v.GetSingle()).ToArray();
        var instancePackets = frame.GetProperty("instances").EnumerateArray().ToArray(); bool abi = uniform.Length == 52 && uniform[48] == 0 && uniform[35] == scene.Camera.Exposure && uniform[43] == scene.Camera.LightIntensity && uniform[47] == scene.Camera.Ambient;
        for (int i = 0; i < instancePackets.Length; i++)
        {
            var values = instancePackets[i].GetProperty("values").EnumerateArray().Select(v => v.GetSingle()).ToArray(); var instance = scene.Instances[i]; var material = scene.Materials[instance.MaterialIndex];
            Matrix4x4.Invert(instance.World, out var inverse); var normal = Matrix4x4.Transpose(inverse);
            abi &= values.Length == 40 && values.Take(16).SequenceEqual(Matrix(instance.World)) && values.Skip(16).Take(12).SequenceEqual(new[] { normal.M11, normal.M12, normal.M13, 0, normal.M21, normal.M22, normal.M23, 0, normal.M31, normal.M32, normal.M33, 0 })
                && values[28] == material.BaseColorLinear.X && values[32] == material.Metallic && values[33] == material.Roughness && values[36] == 0 && instancePackets[i].GetProperty("objectId").GetUInt32() == instance.ObjectId
                && instancePackets[i].GetProperty("materialId").GetString() == material.Id && instancePackets[i].GetProperty("meshId").GetString() == scene.Meshes[instance.MeshIndex].Id;
        }
        checks.Add(("scene-browser-abi-matches-windows-world-normal-material", abi));
        checks.Add(("scene-windows-target-still-supported", document.Check(plan, "windows").CanExecute));
        checks.Add(("scene-webgpu-profile-supported", document.Check(plan, "webgpu", profile).CanExecute));
        checks.Add(("scene-webgpu-explicit-profile-required", !document.Check("webgpu").CanExecute));
        checks.Add(("scene-webgpu-enabled-shadow-rejected", Has(RenderSceneDocument.FromScene(scene, shadowEnabled: true).Check(plan, "webgpu", profile), "TARGET_SCENE_SHADOW_UNSUPPORTED")));
        var jitter = scene with { Camera = scene.Camera with { JitterPixels = new(.25f, -.25f) } };
        checks.Add(("scene-webgpu-jitter-rejected-windows-retained", Has(RenderSceneDocument.FromScene(jitter).Check(plan, "webgpu", profile), "TARGET_SCENE_CAMERA_JITTER_UNSUPPORTED") && RenderSceneDocument.FromScene(jitter).Check(plan, "windows").CanExecute));
        var custom = Copy(scene); custom.Materials[0] = custom.Materials[0] with { ProgramBinding = new MaterialProgramBinding("unimplementedProgram") };
        checks.Add(("scene-webgpu-undefined-material-rejected-before-cook", Has(RenderSceneDocument.Check(custom, "webgpu", profile), "TARGET_SCENE_MATERIAL_PROGRAM_MISSING") && RenderSceneDocument.FromScene(custom).JsonSchemaVersion == 2));
        var blend = Copy(scene); blend.Materials[0] = blend.Materials[0] with { Blend = ForwardMaterialBlend.Additive }; blend = blend with { Instances = blend.Instances.Select(i => i with { CastShadow = false }).ToArray() };
        checks.Add(("scene-webgpu-additive-rejected-windows-retained", Has(RenderSceneDocument.FromScene(blend).Check(plan, "webgpu", profile), "TARGET_SCENE_BLEND_UNSUPPORTED") && RenderSceneDocument.FromScene(blend).Check(plan, "windows").CanExecute));
        string? generatedMesh = plan.InspectGeometryInputs().FirstOrDefault()?.MeshId;
        if (generatedMesh is not null)
        {
            var transformed = Copy(scene); int index = Array.FindIndex(transformed.Instances, i => transformed.Meshes[i.MeshIndex].Id == generatedMesh);
            transformed.Instances[index] = transformed.Instances[index] with { World = Matrix4x4.CreateScale(2) };
            checks.Add(("scene-generated-nonrigid-world-rejected", Has(RenderSceneDocument.FromScene(transformed).Check(plan, "webgpu", profile), "TARGET_SCENE_GEOMETRY_RIGID_WORLD_REQUIRED")));
            var mismatched = Copy(scene); int mesh = Array.FindIndex(mismatched.Meshes, m => m.Id == generatedMesh); mismatched.Meshes[mesh] = mismatched.Meshes[mesh] with { Vertices = [..mismatched.Meshes[mesh].Vertices, mismatched.Meshes[mesh].Vertices[0]] };
            checks.Add(("scene-generated-vertex-count-rejected", Has(RenderSceneDocument.FromScene(mismatched).Check(plan, "webgpu", profile), "TARGET_SCENE_GEOMETRY_VERTEX_COUNT")));
        }
        string unknown = document.CanonicalJson.Replace("\"format\":", "\"unknownField\":true,\"format\":", StringComparison.Ordinal);
        checks.Add(("scene-source-unknown-fields-rejected", Rejected(() => RenderSceneDocumentJson.Parse(unknown), "SCENE_DOCUMENT_FIELDS")));
        string duplicate = document.CanonicalJson.Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1", StringComparison.Ordinal);
        checks.Add(("scene-source-duplicate-fields-rejected", Rejected(() => RenderSceneDocumentJson.Parse(duplicate), "SCENE_DOCUMENT_FIELDS")));
        var hashNode = JsonNode.Parse(textureDocument.CanonicalJson)!; hashNode["materials"]![0]!["baseTexture"]!["contentSha256"] = new string('0', 64);
        checks.Add(("scene-source-texture-hash-rejected", Rejected(() => RenderSceneDocumentJson.Parse(hashNode.ToJsonString()), "SCENE_DOCUMENT_TEXTURE_HASH")));
        var mipNode = JsonNode.Parse(textureDocument.CanonicalJson)!; mipNode["materials"]![0]!["baseTexture"]!["mips"]![1] = Convert.ToBase64String(new byte[] { 0, 0, 0, 255 });
        checks.Add(("scene-source-explicit-mip-bytes-rejected", Rejected(() => RenderSceneDocumentJson.Parse(mipNode.ToJsonString()), "SCENE_DOCUMENT_TEXTURE_MIP")));
        var boundsNode = JsonNode.Parse(textureDocument.CanonicalJson)!; boundsNode["materials"]![0]!["baseTexture"]!["width"] = 1025;
        checks.Add(("scene-source-texture-bounds-rejected", Rejected(() => RenderSceneDocumentJson.Parse(boundsNode.ToJsonString()), "TEXTURE_SHAPE")));
        return checks;
    }

    private static bool Has(RenderTargetCheckResult result, string code) => !result.CanExecute && result.Diagnostics.Any(d => d.Code == code);
    private static bool Rejected(Action action, string code) { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
    private static ForwardScene Copy(ForwardScene scene) => scene with { Meshes = scene.Meshes.Select(m => m with { Vertices = m.Vertices.ToArray(), Indices = m.Indices.ToArray() }).ToArray(), Materials = scene.Materials.Select(m => m with { BaseColorSrgbRgba = m.BaseColorSrgbRgba.ToArray() }).ToArray(), Instances = scene.Instances.ToArray() };
    private static float[] Matrix(Matrix4x4 m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
}
