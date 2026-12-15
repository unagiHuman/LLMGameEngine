using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void RetainedSceneEditChecks()
    {
        CheckAuthorUniformSnapshots();
        CheckThreeTransforms();
        CheckThreeMaterialColors();
        var binding = SceneBuilderBinding(new string('0', 64));
        var scene = new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("mesh"))
            .AddOpaqueMaterial("material", Vector4.One)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstances("copies", "mesh", "material", [Matrix4x4.Identity, Matrix4x4.Identity], 100, castShadow: false)
            .AddRetainedInstances(new("static", "mesh", "material", [Matrix4x4.Identity], 200, castShadow: false));
        var initial = scene.BuildRetainedFrame(binding, "main", shadowEnabled: false);
        var surface = initial.PrivateMaterials[0];
        var rebound = surface with { ProgramBinding = new MaterialProgramBinding("program") };
        var reraster = rebound with { RasterState = new() { Wireframe = true } };
        Check("material-surface-snapshot", surface.SameExceptProgramBinding(rebound) &&
            surface != rebound && surface == (rebound with { ProgramBinding = null }) &&
            !surface.SameExceptProgramBinding(reraster) && !rebound.RasterState.Wireframe &&
            !surface.SameExceptProgramBinding(rebound with { BaseColorLinear = Vector4.Zero }),
            "Binding-only versions preserve record equality, while raster and factor edits require revalidation.");
        Check("retained-frame-same-revision", ReferenceEquals(initial, scene.BuildRetainedFrame(binding, "main", shadowEnabled: false)),
            "An unchanged scene returns the same immutable frame for the same binding.");

        var owner = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("mesh"));
        ExpectRetainedFailure("retained-frame-foreign-handle", "SCENE_BUILDER_HANDLE_OWNER", () =>
            scene.SetGeometry(owner.GetGeometry("mesh"), ForwardGeometry.Quad("mesh")));
        ExpectRetainedFailure("retained-frame-range-rejection", "INSTANCE_INVALID", () =>
            scene.SetInstanceTransforms("copies", 0, [Matrix4x4.CreateTranslation(1, 0, 0), default]));
        ExpectRetainedFailure("retained-frame-range-missing", "SCENE_BUILDER_REFERENCE", () =>
            scene.SetInstanceTransforms("copies", 1, [Matrix4x4.Identity, Matrix4x4.Identity]));
        ExpectRetainedFailure("retained-frame-set-overlap", "SCENE_BUILDER_OBJECT_ID", () =>
            scene.ReplaceRetainedInstances(new("static", "mesh", "material", [Matrix4x4.Identity], 100, castShadow: false)));
        Check("retained-frame-rejection-preserved", ReferenceEquals(initial, scene.BuildRetainedFrame(binding, "main", shadowEnabled: false)),
            "Rejected edits preserve the last accepted frame and its revision.");

        scene.SetInstanceTransforms("copies", 1, [Matrix4x4.CreateTranslation(.25f, 0, 0)]);
        var moved = scene.BuildRetainedFrame(binding, "main", shadowEnabled: false);
        CheckRetainedFrameRows(initial.OwnedScene, moved.OwnedScene);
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

        var oldBatch = batch.BuildRetainedFrame(binding, "main");
        RenderSceneEditResult Patch(float phase) => batch.TryEdit(batch.Revision,
            edit => edit.SetThreeBatchValues("rows/0000000001", Vector3.One,
                [new("phase", ShaderValueType.Float, new(phase, 0, 0, 0))]), batchValuesOnly: true);
        static float Phase(RenderSceneFrame frame) =>
            frame.ToForwardFrameInput().Scene.Instances[1].InstanceAttributes![0].Value.X;
        var patch = Patch(.75f);
        var middle = batch.BuildRetainedFrame(binding, "main");
        var invalid = Patch(float.NaN);
        Check("retained-sparse-rollback", patch.Applied && !invalid.Applied &&
            ReferenceEquals(middle, batch.BuildRetainedFrame(binding, "main")) && Phase(middle) == .75f,
            "An invalid attribute update preserves the last accepted sparse version.");
        var nextPatch = Patch(1);
        var latest = batch.BuildRetainedFrame(binding, "main");
        Check("retained-sparse-versions", nextPatch.Applied && Phase(oldBatch) == .5f && Phase(middle) == .75f &&
            Phase(latest) == 1 && ReferenceEquals(oldBatch.OwnedScene.Instances, latest.OwnedScene.Instances),
            "Three snapshots share layout rows and export their own values.");
        batch.SetInstanceTransforms("rows", 0, [Matrix4x4.CreateTranslation(.25f, 0, 0)]);
        Check("retained-sparse-full-patch", Phase(batch.BuildRetainedFrame(binding, "main")) == 1 && Phase(middle) == .75f,
            "A later transform edit materializes all pending attributes and leaves the old version intact.");

        var mixed = batch.TryEdit(batch.Revision, edit =>
        {
            const string id = "rows/0000000001";
            edit.SetThreeBatchValues(id, Vector3.One, [new("phase", ShaderValueType.Float, new(.25f, 0, 0, 0))]);
            edit.SetInstanceTransforms("rows", 1, [Matrix4x4.CreateTranslation(.5f, 0, 0)]);
            edit.SetThreeRenderOrder(id, 3);
            edit.SetThreeReceiveShadow(id, false);
        }, batchValuesOnly: true);
        var mixedFrame = batch.BuildRetainedFrame(binding, "main");
        var row = mixedFrame.ToForwardFrameInput().Scene.Instances[1];
        Check("retained-mixed-row", mixed.Applied && Phase(mixedFrame) == .25f && row.World.M41 == .5f &&
            row.RenderOrder == 3 && !row.ReceiveShadow && Phase(latest) == 1,
            "Values accumulate on one private row even when the attribute layout and color are unchanged.");

        var poseOwner = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane"))
            .AddOpaqueMaterial("solid", Vector4.One).AddCamera("main", ForwardCamera.Game)
            .AddInstance("left", "plane", "solid", Matrix4x4.Identity, 1, castShadow: false)
            .AddInstance("right", "plane", "solid", Matrix4x4.Identity, 2, castShadow: false);
        var origin = poseOwner.BuildRetainedFrame(binding, "main");
        var pose = Matrix4x4.CreateRotationY(.4f) * Matrix4x4.CreateTranslation(1, 2, 3);
        var rotate = poseOwner.TryEdit(poseOwner.Revision, edit => edit.SetTransform("left", pose), batchValuesOnly: true);
        var posed = poseOwner.BuildRetainedFrame(binding, "main");
        ForwardFrameValidation.Validate(posed.ToForwardFrameInput());
        var invalidPose = poseOwner.TryEdit(poseOwner.Revision, edit =>
        {
            edit.SetTransform("left", Matrix4x4.Identity);
            edit.SetTransform("right", Matrix4x4.CreateTranslation(1e25f, 0, 0));
        }, batchValuesOnly: true);
        Check("retained-pose-bounds", rotate.Applied && !invalidPose.Applied &&
            invalidPose.Diagnostics[0].Code == "INSTANCE_NONFINITE" &&
            ReferenceEquals(posed, poseOwner.BuildRetainedFrame(binding, "main")) &&
            posed.OwnedScene.Instances[0].World == pose && origin.OwnedScene.Instances[0].World.IsIdentity,
            "A rotation matches full validation. An overflowing eye distance rejects the entire edit.");

        long oneAttribute = RenderSceneBudget.InputBytes(changed.Scene);
        var limited = new RenderSceneBuilder(new RenderBudgetPolicy(inputBytes: oneAttribute))
            .AddMesh(ForwardGeometry.Quad("mesh")).AddOpaqueMaterial("material", Vector4.One)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstances("rows", "mesh", "material", [Matrix4x4.Identity, Matrix4x4.Identity], 1);
        var first = limited.BuildRetainedFrame(binding, "main");
        RenderSceneEditResult SetAttribute(string id, bool present) => limited.TryEdit(limited.Revision,
            edit => edit.SetThreeBatchValues(id, Vector3.One,
                present ? [new("phase", ShaderValueType.Float, Vector4.Zero)] : []), batchValuesOnly: true);
        Check("retained-budget-exact", SetAttribute("rows/0000000000", true).Applied &&
            RenderSceneBudget.OwnedInputBytes(limited.BuildRetainedFrame(binding, "main").OwnedScene) == oneAttribute,
            "The first attribute fits exactly at the full scene byte count.");
        var accepted = limited.BuildRetainedFrame(binding, "main");
        var overflow = SetAttribute("rows/0000000001", true);
        Check("retained-budget-overflow", !overflow.Applied && overflow.Diagnostics[0].Code == "DEVICE_BUDGET_INPUT" &&
            ReferenceEquals(accepted, limited.BuildRetainedFrame(binding, "main")),
            "Adding another attribute exceeds the budget and leaves the accepted frame intact.");
        Check("retained-budget-shrink", SetAttribute("rows/0000000000", false).Applied &&
            RenderSceneBudget.OwnedInputBytes(limited.BuildRetainedFrame(binding, "main").OwnedScene) ==
                RenderSceneBudget.InputBytes(first.OwnedScene) &&
            SetAttribute("rows/0000000001", true).Applied &&
            RenderSceneBudget.OwnedInputBytes(accepted.OwnedScene) == oneAttribute,
            "Removing a value frees its bytes for another row and leaves the older snapshot unchanged.");

        var blends = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("mesh"))
            .AddOpaqueMaterial("a", Vector4.One).AddOpaqueMaterial("b", Vector4.One)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstance("first", "mesh", "a", Matrix4x4.Identity, 1, castShadow: false)
            .AddInstance("second", "mesh", "b", Matrix4x4.Identity, 2, castShadow: true)
            .BuildRetainedFrame(binding, "main");
        var slots = blends.PrivateMaterials;
        var alpha = slots[0] with { Blend = ForwardMaterialBlend.AlphaBlend };
        _ = blends.WithMaterials([alpha, slots[1]]);
        ExpectRetainedFailure("retained-blend-selection", "MATERIAL_ALPHA_CAST_SHADOW_UNSUPPORTED", () =>
            blends.WithMaterials([slots[0], slots[1] with { Blend = ForwardMaterialBlend.AlphaBlend }]));
        ExpectRetainedFailure("retained-blend-current-rule", "MATERIAL_ADDITIVE_CAST_SHADOW_UNSUPPORTED", () =>
            blends.WithMaterials([slots[0], slots[1] with { Blend = ForwardMaterialBlend.Additive }]));
        _ = blends.WithMaterials([alpha, slots[1]]);

        ExpectRetainedFailure("retained-blend-unordered", "MATERIAL_PREMULTIPLIED_SINGLE_INSTANCE_REQUIRED", () =>
            initial.WithMaterials([initial.PrivateMaterials[0] with { Blend = ForwardMaterialBlend.Premultiplied }]));
    }

    private static void ExpectRetainedFailure(string test, string code, Action edit)
    {
        try { edit(); }
        catch (RenderContractException error)
        {
            Check(test, error.Code == code, error.Code);
            return;
        }
        Check(test, false, $"Expected {code} at the edit boundary.");
    }

    private static void CheckAuthorUniformSnapshots()
    {
        var original = new MaterialProgramBinding("program", new Dictionary<string, float[]>
            { ["scale"] = [1], ["offset"] = [0, 2] });
        var edits = new Dictionary<string, float[]> { ["offset"] = [-0f, 3] };
        var copies = new MaterialProgramBinding.UniformCopies();
        var first = original.WithAuthorUniformChanges(edits, copies);
        var shared = original.WithAuthorUniformChanges(edits, copies);
        copies.Clear();
        var expected = new MaterialProgramBinding("program", new Dictionary<string, float[]>
            { ["scale"] = [1], ["offset"] = [-0f, 3] });
        edits["offset"][1] = 4;
        var second = first.WithAuthorUniformChanges(edits, copies);
        edits["offset"][1] = float.NaN;
        ExpectRetainedFailure("uniform-snapshot-rejected", "MATERIAL_UNIFORM_VALUE", () => second.WithAuthorUniformChanges(edits));
        second.Uniforms["offset"][1] = 5;
        Span<byte> digest = stackalloc byte[32];
        first.WriteContentDigest(digest);
        Check("uniform-snapshot-digest", Convert.ToHexStringLower(digest) == expected.ContentSha256,
            "The direct renderer digest matches the complete template including signed zero.");
        Check("uniform-snapshot-immutable", original.Uniforms["offset"][1] == 2 && first.Uniforms["offset"][1] == 3 &&
            second.Uniforms["offset"][1] == 4 && first.ContentSha256 == expected.ContentSha256 &&
            shared.ContentSha256 == first.ContentSha256 &&
            second.ContentSha256 == second.WithUniforms(second.Uniforms).ContentSha256 &&
            original.Uniforms.Keys.SequenceEqual(second.Uniforms.Keys) &&
            BitConverter.SingleToInt32Bits(first.AuthorUniformValue("offset")[0]) == int.MinValue,
            "Sparse changes preserve the full binding hash, ordering, signed zero and all prior versions.");
    }

    private static void CheckRetainedFrameRows(ForwardScene initial, ForwardScene moved)
    {
        var summary = new ForwardRenderer.RetainedFrameRows();
        Check("retained-row-initial", summary.Prepare(initial, false) && summary.Crossfades == 0 &&
            summary.ShadowlessByMaterial.Count == 0, "Initial rows are all receivers.");
        var assignments = summary.Assignments;
        Check("retained-row-pose", summary.Prepare(moved, false) && ReferenceEquals(assignments, summary.Assignments),
            "Moving a row preserves the assignment bytes.");

        // Exercise journal changes independently of edits the builder currently promotes to a rebuild.
        ForwardScene Patch(ForwardScene source, int index, ForwardInstance replacement)
        {
            var rows = source.Instances.ToArray();
            rows[index] = replacement;
            var previous = source.RetainedVersion!;
            return source with { Instances = rows, RetainedVersion = new(new object(), previous.Identity,
                previous.Layout, rows, [], [index]) };
        }
        var one = Patch(moved, 0, moved.Instances[0] with { ReceiveShadow = false, LodCrossfade = new(0, .5f) });
        var two = Patch(one, 1, one.Instances[1] with { ReceiveShadow = false });
        var last = Patch(two, 0, moved.Instances[0]);
        Check("retained-row-shadow-lod", summary.Prepare(one, false) && summary.Prepare(one, false) &&
            summary.Crossfades == 1 && summary.ShadowlessByMaterial[0] == 1 &&
            summary.Prepare(two, false) && summary.ShadowlessByMaterial[0] == 2 &&
            summary.Prepare(last, false) && summary.ShadowlessByMaterial[0] == 1 && summary.Crossfades == 0 &&
            ReferenceEquals(assignments, summary.Assignments), "Apply each change once, including removals.");
        Check("retained-row-gap", summary.Prepare(initial, false) && summary.Prepare(two, false) &&
            summary.Crossfades == 1 && summary.ShadowlessByMaterial[0] == 2 &&
            !ReferenceEquals(assignments, summary.Assignments), "A missed revision requires a fresh scan.");
        Check("retained-row-unproven", !summary.Prepare(two, true) &&
            !summary.Prepare(two with { Instances = two.Instances.ToArray() }, false) &&
            !summary.Prepare(two with { RetainedVersion = null }, false), "Only private, proven rows may use the cache.");

        using var cache = new ForwardRenderer.AppearanceRowHash();
        var instances = Enumerable.Repeat(initial.Instances[0], 2048).ToArray();
        bool Matches(byte prefix, byte suffix, object? key, bool expectHit)
        {
            using var start = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var reference = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            start.AppendData([prefix]);
            reference.AppendData([prefix]);
            using var resumed = cache.Append(start, instances, key);
            foreach (var row in instances)
            {
                reference.AppendData(BitConverter.GetBytes(row.ObjectId));
                reference.AppendData(BitConverter.GetBytes(row.MaterialIndex));
                reference.AppendData(BitConverter.GetBytes(row.CastShadow ? 1 : 0));
            }
            reference.AppendData([suffix]);
            var result = resumed ?? start;
            result.AppendData([suffix]);
            return (resumed is not null) == expectHit && result.GetHashAndReset().SequenceEqual(reference.GetHashAndReset());
        }
        Check("retained-appearance-continuation", Matches(1, 2, assignments, false) && Matches(1, 3, assignments, true)
            && Matches(4, 3, assignments, false) && Matches(4, 5, assignments, true),
            "Continue after identical prefixes, rehash after a light/material change and always include the suffix.");
        instances[1] = instances[1] with { CastShadow = true };
        Check("retained-appearance-new-rows", Matches(4, 5, summary.Assignments, false) && Matches(4, 5, null, false),
            "An assignment change and unproven rows must both use the current bytes.");
    }
}
