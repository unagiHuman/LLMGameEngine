using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static class RenderSceneAuthoringChecks
{
    /// <summary>CPU authoring checks; the caller owns build/GPU scheduling and the final report.</summary>
    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("scene-authoring-" + name, passed, detail)); if (!passed) throw new RenderContractException("SCENE_AUTHORING_VERIFY_" + name); }
        void Reject(string name, string expected, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, error.Code == expected, "Expected " + expected + "; observed " + error.Code + "."); return; }
            Check(name, false, "Invalid authoring operation was accepted.");
        }
        var binding = new ForwardBinding("scene-authoring", new string('1', 64), "{}",
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("{}"))), new string('2', 64), 0, 1, 1);
        var scene = new RenderSceneBuilder();
        var mesh = scene.CreateGeometry(ForwardGeometry.Quad("quad"));
        var texture = scene.CreateTexture("paint-map", new(1, 1, [255, 128, 64, 255]));
        var material = scene.CreateOpaqueMaterial("paint", new(.8f, .5f, .25f, 1), texture: texture);
        var camera = scene.CreateCamera("main", ForwardCamera.Patch);
        var sun = scene.CreateDirectionalLight("sun", RenderDirectionalLight.FromCamera(ForwardCamera.Patch));
        var first = scene.CreateInstance("first", mesh, material, Matrix4x4.Identity, 11);
        var second = scene.CreateInstance("second", mesh, material, Matrix4x4.CreateTranslation(.25f, 0, 0), 22);
        scene.BindMaterialProgram(material, new("paintProgram", new Dictionary<string, float[]> { ["tint"] = [.8f, .5f, .25f, 1], ["gain"] = [1] },
            new Dictionary<string, Texture2DAsset> { ["detail"] = new(1, 1, [255, 255, 255, 255], TextureColorSpace.Data) }));
        var original = scene.BuildFrame(binding, camera, sun);
        Check("typed-frame", original.InstanceCount == 2 && original.AuthoringRevision == scene.Revision && original.Binding == binding,
            "Typed handles build a validated owned frame and preserve Simulation/Build identity.");
        var inspection = scene.InspectAuthoring();
        Check("inspection-references", inspection.Elements.Single(e => e.Id == "first").References.SequenceEqual(["Geometry:quad", "Material:paint"]),
            "Authoring inspection reports actual named Scene references.");
        inspection.Elements.Single(e => e.Id == "first").References[0] = "changed";
        Check("inspection-owned", scene.InspectAuthoring().Elements.Single(e => e.Id == "first").References[0] == "Geometry:quad", "Inspection arrays are detached.");
        long revision = scene.Revision;
        var applied = scene.TryEdit(revision, edits => edits.SetMaterialColor(material, new(.2f, .7f, .4f, 1))
            .SetMaterialRoughness(material, .8f).SetMaterialMetallic(material, .25f)
            .SetTransform(first, Matrix4x4.CreateTranslation(.1f, 0, 0))
            .SetCamera(camera, ForwardCamera.Patch with { Exposure = 2 })
            .SetDirectionalLight(sun, RenderDirectionalLight.FromCamera(ForwardCamera.Patch) with { Intensity = 3 })
            .SetMaterialUniform(material, "gain", 2));
        var changed = scene.BuildFrame(binding, camera, sun).ToForwardFrameInput();
        Check("batch-single-revision", applied.Applied && scene.Revision == revision + 1 && applied.Change is { } appliedChange && appliedChange.PreviousRevision == revision &&
            appliedChange.Impact == RenderSceneChangeImpact.Values && !appliedChange.RequiresShaderCook,
            "Several value edits publish one authoring revision with no Shader Cook requirement.");
        Check("shared-material", changed.Scene.Instances.All(i => changed.Scene.Materials[i.MaterialIndex].BaseColorLinear == new Vector4(.2f, .7f, .4f, 1)) &&
            changed.Scene.Materials[0].Metallic == .25f && changed.Scene.Materials[0].Roughness == .8f,
            "Shared material edits are observed by every referencing instance.");
        Check("values-applied", changed.Scene.Instances.Single(i => i.ObjectId == 11).World.M41 == .1f &&
            changed.Scene.Camera.Exposure == 2 && changed.Scene.Camera.LightIntensity == 3 && changed.Scene.Materials[0].ProgramBinding!.Uniforms["gain"][0] == 2,
            "Transform, camera, light and owned Material Uniform edits reach the next frame.");
        Check("old-frame-isolation", original.ToForwardFrameInput().Scene.Materials[0].BaseColorLinear.X == .8f &&
            original.ToForwardFrameInput().Scene.Instances.Single(i => i.ObjectId == 11).World.M41 == 0 && original.ToForwardFrameInput().Scene.Camera.Exposure == 1,
            "Existing frames retain their old values after publication.");
        applied.Change!.Subjects[0] = "mutated";
        Check("change-owned", scene.LastChange!.Subjects.All(s => s != "mutated"), "Edit result and latest-change metadata are detached.");
        revision = scene.Revision;
        var invalid = scene.TryEdit(revision, edits => edits.SetTransform(first, Matrix4x4.CreateTranslation(.4f, 0, 0)).SetMaterialRoughness(material, -.5f));
        Check("invalid-batch-rollback", !invalid.Applied && invalid.Revision == revision && scene.Revision == revision &&
            scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Instances.Single(i => i.ObjectId == 11).World.M41 == .1f,
            "A late invalid material edit discards all earlier candidate edits.");
        Check("repair-context", invalid.Diagnostics.Single().Code == "MATERIAL_UNSUPPORTED" && invalid.Diagnostics[0].Subject == "Material:paint" &&
            invalid.Diagnostics[0].Revision == revision && invalid.Diagnostics[0].ConnectionPath.SequenceEqual(["Material:paint"]) && invalid.Diagnostics[0].Source is null,
            "Existing Code and known Scene context are reported without inventing Shader source positions.");
        bool called = false;
        var stale = scene.TryEdit(revision - 1, _ => called = true);
        Check("revision-conflict", !stale.Applied && !called && stale.Diagnostics[0].Code == "SCENE_BUILDER_REVISION_CONFLICT", "Stale edits are rejected before their callback executes.");
        var foreign = new RenderSceneBuilder().CreateOpaqueMaterial("paint", Vector4.One);
        var ownerFailure = scene.TryEdit(revision, edits => edits.SetInstanceMaterial(first, foreign));
        Check("foreign-owner", !ownerFailure.Applied && ownerFailure.Diagnostics[0].Code == "SCENE_BUILDER_HANDLE_OWNER" && ownerFailure.Diagnostics[0].Actual == "Another Scene owner",
            "Matching IDs do not authorize a handle from another Scene owner.");
        var inUse = scene.TryEdit(revision, edits => edits.Remove(material));
        Check("delete-referenced", !inUse.Applied && inUse.Diagnostics[0].Code == "SCENE_BUILDER_RESOURCE_IN_USE" &&
            inUse.Diagnostics[0].ConnectionPath.SequenceEqual(["Material:paint", "Instance:first"]), "Deletion reports an actual dependent reference and leaves the Scene intact.");
        Reject("texture-in-use", "SCENE_BUILDER_RESOURCE_IN_USE", () => scene.Remove(texture));
        Reject("geometry-in-use", "SCENE_BUILDER_RESOURCE_IN_USE", () => scene.Remove(mesh));
        Reject("uniform-type", "SCENE_BUILDER_UNIFORM_SHAPE", () => scene.SetMaterialUniform(material, "gain", Vector2.One));
        Reject("uniform-missing", "SCENE_BUILDER_UNIFORM_MISSING", () => scene.SetMaterialUniform(material, "missing", 1));
        Reject("uniform-nonfinite", "MATERIAL_UNIFORM_VALUE", () => scene.SetMaterialUniform(material, "gain", float.NaN));
        Reject("texture-capability", "SCENE_BUILDER_TEXTURE_UNSUPPORTED", () => scene.SetTexture(texture, new(1, 1, [1, 2, 3, 255], TextureColorSpace.Data)));
        Check("failed-setters-unchanged", scene.Revision == revision && scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials[0].ProgramBinding!.Uniforms["gain"][0] == 2,
            "Failed individual setters leave prior values and authoring revision unchanged.");

        string staticIdentity = scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials[0].AssetSha256;
        scene.SetMaterialUniform(material, "gain", 3);
        Check("uniform-static-identity", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials[0].AssetSha256 == staticIdentity &&
            scene.LastChange!.Impact == RenderSceneChangeImpact.Values, "Uniform-only updates preserve the material's static asset identity.");
        var replacementTexture = new Texture2DAsset(1, 1, [64, 128, 255, 255]); scene.SetTexture(texture, replacementTexture);
        Check("texture-shared-update", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials[0].BaseTexture!.ContentSha256 == replacementTexture.ContentSha256 &&
            scene.LastChange!.Impact == RenderSceneChangeImpact.Resources, "Replacing a registered map reaches materials that reference the same registration.");
        scene.SetMaterialProgramTexture(material, "detail", new(1, 1, [128, 128, 255, 255], TextureColorSpace.Data));
        Check("program-texture-update", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials[0].ProgramBinding!.Textures["detail"].Rgba[0] == 128,
            "Owned Program texture updates are independent of base-map color-space restrictions.");
        Reject("program-texture-missing", "SCENE_BUILDER_TEXTURE_BINDING_MISSING", () => scene.SetMaterialProgramTexture(material, "unknown", replacementTexture));
        var alternativeMesh = scene.CreateGeometry(ForwardGeometry.Quad("alternate"));
        var alternativeMaterial = scene.CreateOpaqueMaterial("alternate", Vector4.One);
        scene.SetInstanceGeometry(first, alternativeMesh).SetInstanceMaterial(first, alternativeMaterial).SetCastShadow(first, false);
        var substituted = scene.BuildFrame(binding, camera, sun).ToForwardFrameInput(); var objectFirst = substituted.Scene.Instances.Single(i => i.ObjectId == 11);
        Check("instance-substitution", substituted.Scene.Meshes[objectFirst.MeshIndex].Id == "alternate" && substituted.Scene.Materials[objectFirst.MaterialIndex].Id == "alternate" && !objectFirst.CastShadow &&
            substituted.Scene.Materials[substituted.Scene.Instances.Single(i => i.ObjectId == 22).MaterialIndex].Id == "paint", "Geometry/material substitution changes only the requested instance.");
        var copiedGeometry = ForwardGeometry.Quad("alternate"); scene.SetGeometry(alternativeMesh, copiedGeometry); copiedGeometry.Vertices[0].Position = Vector3.Zero;
        Check("geometry-replacement-owned", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Meshes.Single(m => m.Id == "alternate").Vertices[0].Position.X == -.5f,
            "Replacement geometry owns caller vertex/index arrays.");
        scene.Remove(second); scene.Remove(material); scene.Remove(texture); scene.Remove(mesh);
        var resurrectedMaterial = scene.CreateOpaqueMaterial("paint", Vector4.One);
        Reject("deleted-handle", "SCENE_BUILDER_HANDLE_STALE", () => scene.SetMaterialRoughness(material, .5f));
        Check("generation-renewed", resurrectedMaterial.Generation != material.Generation, "Reusing a stable ID allocates a new registration generation.");
        var recycledInstance = scene.CreateInstance("second", alternativeMesh, resurrectedMaterial, Matrix4x4.Identity, 22);
        Reject("deleted-instance-handle", "SCENE_BUILDER_HANDLE_STALE", () => scene.SetTransform(second, Matrix4x4.Identity));
        Check("object-id-reuse", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Instances.Any(i => i.ObjectId == 22) && recycledInstance.Generation != second.Generation,
            "Deleting an instance releases its object ID but does not revive its old handle.");

        RenderGeometryHandle? leaked = null;
        var failedCreation = scene.TryEdit(scene.Revision, edits => { leaked = edits.CreateGeometry(ForwardGeometry.Quad("failed-geometry")); throw new InvalidOperationException("candidate failed"); });
        var validCreation = scene.CreateGeometry(ForwardGeometry.Quad("failed-geometry"));
        Check("failed-handle-never-revived", !failedCreation.Applied && validCreation.Generation != leaked!.Generation, "Generations consumed by failed candidates are never reused.");
        Reject("failed-handle-stale", "SCENE_BUILDER_HANDLE_STALE", () => scene.SetGeometry(leaked!, ForwardGeometry.Quad("failed-geometry")));
        RenderSceneBuilder? escaped = null;
        var closed = scene.TryEdit(scene.Revision, edits => { escaped = edits; edits.SetMaterialRoughness(resurrectedMaterial, .7f); });
        Check("escaped-stage-published", closed.Applied, "The staging transaction publishes its accepted values.");
        Reject("escaped-stage-closed", "SCENE_BUILDER_EDIT_SCOPE", () => escaped!.SetMaterialRoughness(resurrectedMaterial, .9f));
        Check("escaped-stage-no-alias-write", scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials.Single(m => m.Id == "paint").Roughness == .7f,
            "A retained staging builder cannot mutate the published Scene dictionaries.");
        revision = scene.Revision;
        var scope = scene.TryEdit(revision, edits => { edits.SetMaterialRoughness(resurrectedMaterial, .8f); scene.SetCamera(camera, ForwardCamera.Patch); });
        Check("callback-scope-rollback", !scope.Applied && scope.Diagnostics[0].Code == "SCENE_BUILDER_EDIT_SCOPE" && scene.Revision == revision &&
            scene.BuildFrame(binding, camera, sun).ToForwardFrameInput().Scene.Materials.Single(m => m.Id == "paint").Roughness == .7f,
            "Editing the live owner instead of the supplied staging builder aborts the complete candidate.");
        var empty = scene.TryEdit(revision, _ => { });
        Check("empty-edit", empty.Applied && empty.Change is null && scene.Revision == revision, "An empty transaction does not invent an edit revision.");
        var nested = scene.TryEdit(revision, edits => { var refusal = edits.TryEdit(edits.Revision, _ => { }); if (refusal.Diagnostics[0].Code != "SCENE_BUILDER_EDIT_REENTRANT") throw new InvalidOperationException(); });
        Check("nested-edit-rejected", nested.Applied && nested.Change is null, "Nested transactions explicitly reject instead of opening another publication scope.");
        var capacity = new RenderSceneBuilder(); for (int i = 0; i < 128; i++) capacity.CreateGeometry(ForwardGeometry.Quad("mesh-" + i));
        long capacityRevision = capacity.Revision;
        Reject("existing-geometry-capacity", "SCENE_BUILDER_CAPACITY", () => capacity.CreateGeometry(ForwardGeometry.Quad("overflow")));
        Check("capacity-preserves-state", capacity.Revision == capacityRevision && capacity.InspectAuthoring().Elements.Length == 128, "Existing asset capacity and failed-edit atomicity remain unchanged.");
        Reject("existing-light-capability", "SCENE_BUILDER_LIGHT_CAPABILITY", () => scene.CreateDirectionalLight("second-sun", RenderDirectionalLight.FromCamera(ForwardCamera.Patch)));
        return checks.ToArray();
    }
}
