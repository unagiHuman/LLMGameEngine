using System.Numerics;
using Engine.Three;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    internal bool preparingPresentation;
    private RetainedFrame?[]? poseSlots;
    private int poseIndex;
    private RetainedSceneVersion? presentationChange;

    private RenderSceneChange? DescribePresentationChange()
    {
        if (presentationChange is not { } version) return null;
        var indices = version.RowChanges;
        var subjects = new string[indices.Length];
        for (int i = 0; i < indices.Length; i++) subjects[i] = "Instance:" + version.LayoutRows[indices[i]].SourceEntityId;
        Array.Sort(subjects, StringComparer.Ordinal);
        return new(Revision - 1, Revision, RenderSceneChangeImpact.Values, subjects, false);
    }

    internal void ReleasePresentationRows()
    {
        poseSlots = null;
        lastChange ??= DescribePresentationChange();
        presentationChange = null;
    }

    private RetainedFrame NextPoseSlot(RetainedFrame previous, ReadOnlySpan<int> changes)
    {
        var scene = previous.Frame.OwnedScene;
        var prior = scene.RetainedVersion!;
        poseSlots ??= new RetainedFrame?[3];
        var slot = poseSlots[poseIndex];
        if (slot is not null && ReferenceEquals(slot.Frame.OwnedScene.RetainedVersion!.Layout, prior.Layout))
        {
            slot.Frame.OwnedScene.RetainedVersion!.SetPresentationDelta(prior.Identity, changes);
            return slot;
        }
        var rows = new ForwardInstance[scene.Instances.Length];
        for (int i = 0; i < rows.Length; i++) rows[i] = scene.Instances[i] with { };
        if (deviceBudget is not null) RenderSceneBudget.CacheTransformBytes(scene.Instances, rows);
        var version = new RetainedSceneVersion(new object(), prior.Identity, prior.Layout, rows, [], new int[rows.Length],
            prior.AttributeRows) { TransformsOnly = true };
        version.SetPresentationDelta(prior.Identity, changes);
        var frame = previous.Frame.WithRetainedRevision(scene with { Instances = rows }, previous.Frame.Binding,
            Revision, RenderSceneChangeImpact.Values, version);
        return poseSlots[poseIndex] = new(frame, previous.Options, true, previous);
    }

    internal RenderSceneFrame PresentationBasis(ForwardBinding binding, bool shadows, bool ordered)
    {
        if (retainedFrame is { } current && current.Frame.AuthoringRevision == Revision &&
            current.Options == new RetainedFrameOptions("main", null, "Desktop", shadows, true, ordered) &&
            !legacyBuilderValidation && !verifyRetainedFrame) return current.Frame;
        // The persistent builder must never store the rotating tick binding.
        return BuildRetainedFrame(binding with { }, "main", shadowEnabled: shadows, authorOrder: ordered);
    }
}

/// <summary>Game-three synchronous host scratch. Use one owner per window. Submit each borrowed
/// frame directly before the next update. Only the last two submissions may remain outstanding.
/// Use ordinary Update, SceneViews and BuildRetainedFrame for public snapshots, replay or queues.</summary>
public sealed class ThreePresentation
{
    internal sealed class Slot
    {
        internal ForwardCamera?[] Cameras = [];
        internal THREE.ThreeDraw?[] Draws = [];
        internal RenderViews? Views;
        internal object? Plan;
        internal ForwardBinding? Binding;
        // Animation ticks and window submissions need not be one-to-one. A slot
        // can encounter any of the three independent pose revisions.
        internal readonly System.Runtime.CompilerServices.ConditionalWeakTable<RenderSceneFrame, RenderSceneFrame> Frames = new();
        internal ForwardCamera? Main;
        internal RenderViews? Attached;
        internal bool Prepass;
    }

    private readonly Slot[] slots = [new(), new(), new()];
    private int index;
    private Slot? current;
    private RenderSceneBuilder? pending;
    public RenderViews? Views => current?.Views;
    public bool Ready => pending is not null;

    public void Cancel()
    {
        if (pending is null) return;
        pending.ReleasePresentationRows();
        slots[index] = new();
        pending = null;
    }

    public ForwardCamera Update(THREE.WebGLRenderer renderer, RenderSceneBuilder builder, double milliseconds,
        Action<string, string, THREE.ThreeUniformValue> setUniform)
    {
        Cancel();
        pending = builder;
        current = slots[index];
        builder.preparingPresentation = true;
        try { return renderer.UpdatePresentation(current, builder, milliseconds, setUniform); }
        catch { Cancel(); throw; }
        finally { builder.preparingPresentation = false; }
    }

    public RenderSceneFrame Build(RenderSceneBuilder builder, ForwardCamera camera, string identity,
        string emptyHash, int tick, bool shadows, bool ordered, bool prepass)
    {
        if (pending != builder || current is not { } slot)
            throw new InvalidOperationException("A presentation frame needs an update from the same builder.");
        if (slot.Binding is not { } binding || binding.BuildHash != identity || binding.StateSha256 != emptyHash)
        {
            binding = slot.Binding = new("skeleton", identity, "{}", emptyHash, identity, tick, 1, 1);
            ForwardFrameValidation.ValidateBinding(binding);
            slot.Frames.Clear();
        }
        binding.SetPresentationTick(tick);
        var basis = builder.PresentationBasis(binding, shadows, ordered);
        camera.Validate();
        if (basis.Camera != camera) ValidatePose(basis.OwnedScene, camera);
        if (!ReferenceEquals(slot.Attached, slot.Views) || !ReferenceEquals(slot.Main, camera) || slot.Prepass != prepass)
        {
            slot.Frames.Clear();
            slot.Main = camera;
            slot.Attached = slot.Views;
            slot.Prepass = prepass;
        }
        if (!slot.Frames.TryGetValue(basis, out var frame))
        {
            frame = basis.WithPresentationPose(camera, binding).WithViews(slot.Views);
            if (prepass) frame = frame.WithDepthPrepass(true, threeScene: true);
            slot.Frames.Add(basis, frame);
        }
        frame.AdvancePresentation(basis.AuthoringRevision);
        pending = null;
        index = (index + 1) % slots.Length;
        return frame;
    }

    private static void ValidatePose(ForwardScene scene, ForwardCamera camera)
    {
        foreach (var row in scene.Instances)
        {
            Matrix4x4 inverse = default;
            if (row.RetainedGeometry is null && RenderInstanceDiagnostics.TransformReason(row.World, out inverse) is not null)
                throw new RenderContractException("INSTANCE_INVALID");
            var mesh = scene.Meshes[row.MeshIndex];
            var clip = row.World * camera.ViewProjection;
            var light = row.World * camera.LightViewProjection;
            if (row.RetainedGeometry is null && row.LodCrossfade is null && row.RetainedShadow is null && RenderMath.Finite(clip) && RenderMath.Finite(light) &&
                ConservativeMeshProof.Proves(mesh, row.World, camera, clip, light, Matrix4x4.Transpose(inverse))) continue;
            ForwardScene.ValidateInstanceVertices(row, mesh,
                row.LodCrossfade is { } fade ? scene.Meshes[fade.PreviousMeshIndex] : null, camera, inverse);
            if (row.RetainedShadow is { } shadow && shadow.MeshIndex != row.MeshIndex)
                ForwardScene.ValidateInstanceVertices(row, scene.Meshes[shadow.MeshIndex], null, camera, inverse);
        }
    }
}
