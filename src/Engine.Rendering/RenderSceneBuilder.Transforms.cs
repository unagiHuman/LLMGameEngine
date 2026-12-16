using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    private ForwardInstance[]? pendingWorlds;
    private TransformScratch? transformScratch;

    internal readonly record struct WorldEdit(string Id, uint ObjectId, int Slot);

    private sealed class TransformScratch(RetainedSceneLayout layout, int count)
    {
        internal readonly RetainedSceneLayout Layout = layout;
        internal readonly Matrix4x4[] Worlds = new Matrix4x4[count];
        internal readonly ulong[] Bits = new ulong[(count + 63) / 64];
        internal readonly int[] Indices = new int[count];
        internal int[] Published = [];
        internal string[] Subjects = [];

        internal void ResolveOrder(ForwardInstance[] rows, int length, bool presentation)
        {
            int n = 0;
            for (int word = 0; word < Bits.Length; ++word)
                for (ulong bits = Bits[word]; bits != 0; bits &= bits - 1)
                    Indices[n++] = (word << 6) + BitOperations.TrailingZeroCount(bits);
            if (n != length) throw new InvalidOperationException("Duplicate transform row.");
            if (presentation) return;
            var indices = Indices.AsSpan(0, n);
            if (indices.SequenceEqual(Published)) return;
            var subjects = new string[n];
            for (int i = 0; i < n; ++i) subjects[i] = "Instance:" + rows[indices[i]].SourceEntityId;
            Array.Sort(subjects, StringComparer.Ordinal);
            Subjects = subjects;
            Published = indices.ToArray();
        }
    }

    // No callback and no writes to the accepted owner until every replacement has passed.
    // Unproved inputs (including failures) take TryEdit for the original diagnostic context.
    internal bool TrySetWorlds(ReadOnlySpan<WorldEdit> edits, ReadOnlySpan<Matrix4x4> worlds)
    {
        if (!ValidatesRetainedCandidate || verifyRetainedFrame || stagingClosed || retainedSets.Count != 0 ||
            retainedFrame is not { CanPatch: true } previous || retainedChanges is not { Count: 0 } ||
            Revision > long.MaxValue - edits.Length || previous.Frame.AuthoringRevision != Revision) return false;
        using var diagnostic = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.BuilderFrame);
        var scene = previous.Frame.OwnedScene;
        var prior = scene.RetainedVersion!;
        var layout = prior.Layout;
        if (transformScratch is not { } scratch || !ReferenceEquals(scratch.Layout, layout))
            scratch = transformScratch = new(layout, scene.Instances.Length);
        Array.Clear(scratch.Bits);
        int count = 0;
        foreach (ref readonly var edit in edits)
        {
            if (!layout.Objects.TryGetValue(edit.ObjectId, out int index)) return false;
            var row = scene.Instances[index];
            if (row.SourceEntityId != edit.Id || row.RetainedGeometry is not null || row.BatchInstance) return false;
            ref readonly var world = ref worlds[edit.Slot];
            if (row.World == world && Bits(row.World, world)) continue;
            ref ulong bits = ref scratch.Bits[index >> 6];
            ulong mask = 1UL << (index & 63);
            if ((bits & mask) != 0) return false;
            bits |= mask;
            scratch.Worlds[index] = world;
            ++count;
        }
        if (count == 0) return true;
        scratch.ResolveOrder(scene.Instances, count, preparingPresentation);
        // These rows can only feed synchronous presentation. Leave a full immutable
        // owner behind when a normal build, transaction or fork takes a reference.
        var slot = preparingPresentation ? NextPoseSlot(previous, scratch.Indices.AsSpan(0, count)) : null;
        var rows = slot?.Frame.OwnedScene.Instances ?? (ForwardInstance[])scene.Instances.Clone();
        if (slot is not null)
            for (int i = 0; i < rows.Length; i++) rows[i].SetPresentationWorld(scene.Instances[i].World);
        foreach (int index in scratch.Indices.AsSpan(0, count))
        {
            var world = scratch.Worlds[index];
            if (RenderInstanceDiagnostics.TransformReason(world, out var inverse) is not null) return false;
            if (slot is null) rows[index] = rows[index] with { World = world };
            else rows[index].SetPresentationWorld(world);
            var row = rows[index];
            var mesh = scene.Meshes[row.MeshIndex];
            if (scene.Materials[row.MaterialIndex].Blend != ForwardMaterialBlend.Opaque) return false;
            var clip = world * scene.Camera.ViewProjection;
            var light = world * scene.Camera.LightViewProjection;
            if (!RenderMath.Finite(clip) || !RenderMath.Finite(light) ||
                !ConservativeMeshProof.Proves(mesh, world, scene.Camera, clip, light, Matrix4x4.Transpose(inverse)))
                return false;
        }
        if (slot is not null)
        {
            slot.Frame.AdvancePresentation(++Revision);
            retainedFrame = slot;
            pendingWorlds = rows;
            poseIndex = (poseIndex + 1) % 3;
            lastChange = null;
            presentationChange = slot.Frame.OwnedScene.RetainedVersion;
            return true;
        }
        if (deviceBudget is not null) RenderSceneBudget.CacheTransformBytes(scene.Instances, rows);
        var version = new RetainedSceneVersion(new object(), prior.Identity, layout, rows, [], scratch.Published, prior.AttributeRows)
            { TransformsOnly = true };
        var change = new RenderSceneChange(Revision, Revision + 1, RenderSceneChangeImpact.Values, scratch.Subjects, false);
        var next = previous.Frame.WithRetainedRevision(scene with { Instances = rows }, previous.Frame.Binding,
            change.Revision, change.Impact, version);
        retainedFrame = new(next, previous.Options, previous.CanPatch, previous);
        pendingWorlds = rows;
        lastChange = change;
        Revision = change.Revision;
        return true;
    }
}
