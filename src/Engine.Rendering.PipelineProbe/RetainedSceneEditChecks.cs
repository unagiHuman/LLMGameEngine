using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void RetainedSceneEditChecks()
    {
        var binding = SceneBuilderBinding(new string('0', 64));
        var scene = new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("mesh"))
            .AddOpaqueMaterial("material", Vector4.One)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstances("copies", "mesh", "material", [Matrix4x4.Identity, Matrix4x4.Identity], 100, castShadow: false)
            .AddRetainedInstances(new("static", "mesh", "material", [Matrix4x4.Identity], 200, castShadow: false));
        var initial = scene.BuildRetainedFrame(binding, "main", shadowEnabled: false);
        Check("retained-frame-same-revision", ReferenceEquals(initial, scene.BuildRetainedFrame(binding, "main", shadowEnabled: false)),
            "An unchanged scene returns the same immutable frame for the same binding.");

        var owner = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("mesh"));
        Expect("retained-frame-foreign-handle", "SCENE_BUILDER_HANDLE_OWNER", () =>
            scene.SetGeometry(owner.GetGeometry("mesh"), ForwardGeometry.Quad("mesh")));
        Expect("retained-frame-range-rejection", "INSTANCE_INVALID", () =>
            scene.SetInstanceTransforms("copies", 0, [Matrix4x4.CreateTranslation(1, 0, 0), default]));
        Expect("retained-frame-range-missing", "SCENE_BUILDER_REFERENCE", () =>
            scene.SetInstanceTransforms("copies", 1, [Matrix4x4.Identity, Matrix4x4.Identity]));
        Expect("retained-frame-set-overlap", "SCENE_BUILDER_OBJECT_ID", () =>
            scene.ReplaceRetainedInstances(new("static", "mesh", "material", [Matrix4x4.Identity], 100, castShadow: false)));
        Check("retained-frame-rejection-preserved", ReferenceEquals(initial, scene.BuildRetainedFrame(binding, "main", shadowEnabled: false)),
            "Rejected edits preserve the last accepted frame and its revision.");

        scene.SetInstanceTransforms("copies", 1, [Matrix4x4.CreateTranslation(.25f, 0, 0)]);
        var moved = scene.BuildRetainedFrame(binding, "main", shadowEnabled: false);
        var before = initial.ToForwardFrameInput();
        var after = moved.ToForwardFrameInput();
        ForwardFrameValidation.Validate(after);
        Check("retained-frame-range-value", before.Scene.Instances[1].World == Matrix4x4.Identity &&
            after.Scene.Instances[0].World == Matrix4x4.Identity && after.Scene.Instances[1].World.M41 == .25f &&
            before.Scene.Instances.Select(row => row.ObjectId).SequenceEqual(after.Scene.Instances.Select(row => row.ObjectId)),
            "Only the requested row moves and both immutable frames keep the same object order.");

        scene.SetMaterialRoughness(scene.GetMaterial("material"), .7f);
        scene.ReplaceRetainedInstances(new("static", "mesh", "material",
            [Matrix4x4.CreateTranslation(-.25f, 0, 0)], 200, castShadow: false));
        var updated = scene.BuildRetainedFrame(binding with { Tick = 1 }, "main", shadowEnabled: false).ToForwardFrameInput();
        ForwardFrameValidation.Validate(updated);
        Check("retained-frame-material-and-set", updated.Scene.Materials[0].Roughness == .7f &&
            updated.Scene.Instances[2].World.M41 == -.25f && updated.Binding.Tick == 1,
            "A material, a retained collection and the binding can change independently.");

        var batch = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("mesh"))
            .AddOpaqueMaterial("material", Vector4.One).AddCamera("main", ForwardCamera.Patch)
            .AddInstances("rows", "mesh", "material", [Matrix4x4.Identity, Matrix4x4.Identity], 1);
        var original = batch.BuildRetainedFrame(binding, "main");
        var revision = batch.Revision;
        var rejected = batch.TryEdit(revision, edit =>
        {
            edit.SetThreeBatchValues("rows/0000000000", Vector3.Zero, []);
            edit.SetThreeBatchValues("rows/0000000001", Vector3.One,
                [new("phase", ShaderValueType.Float, new(float.NaN, 0, 0, 0))]);
        }, batchValuesOnly: true);
        Check("retained-batch-reject", !rejected.Applied && rejected.Diagnostics[0].Code == "INSTANCE_ATTRIBUTE_VALUE" &&
            batch.Revision == revision && ReferenceEquals(original, batch.BuildRetainedFrame(binding, "main")),
            "A rejected second row publishes neither the first edit nor a frame revision.");
        var applied = batch.TryEdit(revision, edit => edit.SetThreeBatchValues("rows/0000000001", Vector3.One,
            [new("phase", ShaderValueType.Float, new(.5f, 0, 0, 0))]), batchValuesOnly: true);
        var changed = batch.BuildRetainedFrame(binding, "main").ToForwardFrameInput();
        ForwardFrameValidation.Validate(changed);
        Check("retained-batch-values", applied.Applied && batch.Revision == revision + 1 &&
            changed.Scene.Instances[0].InstanceColor == original.ToForwardFrameInput().Scene.Instances[0].InstanceColor &&
            changed.Scene.Instances[1].InstanceAttributes![0].Value.X == .5f &&
            original.ToForwardFrameInput().Scene.Instances[1].InstanceAttributes is null,
            "A subsequent batch edit keeps the other registrations and the original snapshot intact.");

        static void Expect(string test, string code, Action edit)
        {
            try { edit(); }
            catch (RenderContractException error)
            {
                Check(test, error.Code == code, error.Code);
                return;
            }
            Check(test, false, $"Expected {code} at the edit boundary.");
        }
    }
}
