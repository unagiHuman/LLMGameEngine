using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    private RetainedFrame? retainedFrame;
    private Dictionary<(RenderSceneElementKind? Kind, string Id), RenderSceneChangeImpact>? retainedChanges;
    private (RenderSceneElementKind? Kind, string Id) retainedSubject;
    private bool ValidatesRetainedCandidate => retainedFrame is not null && !staged && !transactionActive;
    private readonly bool verifyRetainedFrame =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_FULL_VALIDATION") == "1";

    private readonly record struct RetainedFrameOptions(string CameraId, string? LightId, string Profile, bool Shadows,
        bool Instanced, bool AuthorOrder);

    private sealed class RetainedFrame(RenderSceneFrame frame, RetainedFrameOptions options, bool canPatch,
        RetainedFrame? previous)
    {
        internal RenderSceneFrame Frame { get; } = frame;
        internal RetainedFrameOptions Options { get; } = options;
        internal bool CanPatch { get; } = canPatch;
        internal Dictionary<string, int> Meshes { get; } = previous?.Meshes ??
            frame.OwnedScene.Meshes.Select((mesh, index) => (mesh.Id, index)).ToDictionary(p => p.Id, p => p.index, StringComparer.Ordinal);
        internal Dictionary<string, int> Rows { get; } = previous?.Rows ??
            frame.OwnedScene.Instances.Select((row, index) => (row.SourceEntityId, index)).ToDictionary(p => p.SourceEntityId, p => p.index, StringComparer.Ordinal);
        internal ILookup<int, int> MeshUsers => Frame.OwnedScene.RetainedVersion!.Layout.MeshUsers;
    }

    /// <summary>Build one immutable frame from this owner. Reuse the validated scene until an edit changes it.
    /// Use TryEdit for a group of changes that must be accepted together.</summary>
    public RenderSceneFrame BuildRetainedFrame(ForwardBinding binding, string cameraId, string? lightId = null,
        string profile = "Desktop", bool shadowEnabled = true, bool instanced = true, bool authorOrder = false)
    {
        ReleasePresentationRows();
        ArgumentNullException.ThrowIfNull(binding);
        var options = new RetainedFrameOptions(cameraId, lightId, profile, shadowEnabled, instanced, authorOrder);
        if (retainedFrame is { } previous && previous.Options == options && !legacyBuilderValidation)
        {
            if (previous.Frame.AuthoringRevision == Revision) return Verify(previous.Frame.WithRetainedBinding(binding));
            if (TryPatchRetainedFrame(previous, binding) is { } patched) return patched;
        }

        var frame = BuildFrameCore(binding, cameraId, lightId, profile, shadowEnabled, instanced, null, authorOrder);
        if (legacyBuilderValidation) return frame;
        // Clipping can introduce new rows and meshes. LOD can reference a second mesh.
        // Their existing full validation keeps the original diagnostics when the graph changes.
        bool canPatch = sceneClippingPlanes is null && materials.Values.All(m => m.Material.ClippingPlanes is null) &&
            frame.OwnedScene.Instances.All(row => row.LodCrossfade is null && !row.GpuGrassWind && row.RetainedShadow is null);
        var rows = frame.OwnedScene.Instances;
        var published = frame.WithRetainedRevision(frame.OwnedScene, binding, Revision,
            lastChange?.Impact ?? RenderSceneChangeImpact.None, new(new object(), null, new(rows), rows, [], []));
        retainedFrame = new(published, options, canPatch, null);
        (retainedChanges ??= []).Clear();
        return Verify(published);
    }

    private sealed class PatchScratch
    {
        internal readonly List<int> Meshes = [];
        internal readonly HashSet<int> Rows = [];
        internal readonly HashSet<string> Materials = new(StringComparer.Ordinal);
    }

    private PatchScratch? patchScratch;

    private RenderSceneFrame? TryPatchRetainedFrame(RetainedFrame previous, ForwardBinding binding)
    {
        if (retainedChanges is not { Count: > 0 } changes) return null;
        if (changes.Keys.All(key => key.Kind is RenderSceneElementKind.Camera or RenderSceneElementKind.DirectionalLight))
        {
            var options = previous.Options;
            var camera = ResolveFrameCamera(options.CameraId, options.LightId);
            var current = previous.Frame;
            if (!ReferenceEquals(camera, current.Camera)) current = current.WithCamera(camera);
            return PublishRetainedPatch(current, current.OwnedScene, binding, previous, [], []);
        }
        if (!previous.CanPatch || changes.Any(edit => (edit.Value & RenderSceneChangeImpact.Topology) != 0 ||
            edit.Key.Kind is not (RenderSceneElementKind.Geometry or RenderSceneElementKind.Instance or
                RenderSceneElementKind.Material or RenderSceneElementKind.Texture))) return null;

        using var diagnostic = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.BuilderFrame);
        var oldScene = previous.Frame.OwnedScene;
        ForwardMesh[]? meshArray = null;
        ForwardMaterial[]? materialArray = null;
        ForwardInstance[]? rows = null;
        Dictionary<uint, IReadOnlyList<ForwardInstanceAttribute>>? attributeRows = null;
        var scratch = patchScratch ??= new();
        var changedMeshes = scratch.Meshes;
        var changedRows = scratch.Rows;
        var changedMaterials = scratch.Materials;
        changedMeshes.Clear();
        changedRows.Clear();
        changedMaterials.Clear();
        foreach (var (key, _) in changes)
        {
            if (key.Kind == RenderSceneElementKind.Geometry)
            {
                int index = previous.Meshes[key.Id];
                var replacement = meshes[key.Id];
                foreach (int row in previous.MeshUsers[index])
                {
                    if (oldScene.Instances[row].RetainedGeometry is not null) return null;
                    changedRows.Add(row);
                }
                (meshArray ??= (ForwardMesh[])oldScene.Meshes.Clone())[index] = replacement;
                changedMeshes.Add(index);
            }
            else if (key.Kind == RenderSceneElementKind.Instance)
            {
                int index = previous.Rows[key.Id];
                var old = oldScene.Instances[index];
                var edit = ValueRows[key.Id];
                if (edit.CastShadow != old.CastShadow) return null;
                // Only an attribute payload may bypass row resolution. In particular,
                // a matrix and an attribute can change together on the same row.
                if (batchValueSource is not null && batchScratch!.AttributesOnly && rows is null && SameBatchLayout(old, edit) &&
                    (attributeRows?.Count ?? oldScene.RetainedVersion!.AttributeRows?.Count ?? 0) < Math.Max(64, oldScene.Instances.Length / 8))
                {
                    attributeRows ??= oldScene.RetainedVersion!.AttributeRows is { } prior ? new(prior) : [];
                    attributeRows[old.ObjectId] = edit.Attributes!;
                }
                else
                {
                    if (rows is null)
                    {
                        rows = oldScene.CopyRows();
                        if (attributeRows is not null)
                            foreach (var (id, attributes) in attributeRows)
                            {
                                int slot = oldScene.RetainedVersion!.Layout.Objects[id];
                                rows[slot] = rows[slot] with { OwnedInstanceAttributes = attributes };
                            }
                        attributeRows = null;
                    }
                    // A registration change is topological and takes the full path above.
                    // Keep this incarnation's identity without adding each pose to the weak table.
                    rows[index] = CreateFrameInstance(key.Id, edit, old.MeshIndex, old.MaterialIndex, old.MotionIdentity);
                }
                changedRows.Add(index);
            }
            else if (key.Kind == RenderSceneElementKind.Material)
                changedMaterials.Add(key.Id);
            else
            {
                foreach (var (id, entry) in materials)
                    if (entry.TextureId == key.Id) changedMaterials.Add(id);
            }
        }
        foreach (string id in changedMaterials)
        {
            int index = Array.FindIndex(oldScene.Materials, material => material.Id == id);
            if (index < 0) return null;
            var replacement = ResolveFrameMaterial(materials[id]);
            var prior = oldScene.Materials[index];
            if (replacement.Blend != prior.Blend || replacement.ClippingPlanes is not null ||
                replacement.AuthorOrderedPremultiplied != prior.AuthorOrderedPremultiplied)
                return null;
            (materialArray ??= (ForwardMaterial[])oldScene.Materials.Clone())[index] = replacement;
        }
        var scene = oldScene with { Meshes = meshArray ?? oldScene.Meshes, Instances = rows ?? oldScene.Instances,
            Materials = materialArray ?? oldScene.Materials };
        if (rows is not null && deviceBudget is not null)
            RenderSceneBudget.CachePatchedInstanceBytes(oldScene.Instances, rows, changedRows);
        if (materialArray is not null)
        {
            RenderSceneBudget.Validate(scene);
            scene.ValidateMaterials();
        }
        // Test the new row's derived matrices against the bounds certified on
        // the same private mesh. Uncertain bounds still require a vertex scan.
        bool ProvePose(ForwardInstance instance, Matrix4x4 clip, Matrix4x4 lightClip, Matrix4x4 normal) =>
            !verifyRetainedFrame && instance.LodCrossfade is null && instance.RetainedGeometry is null &&
            ReferenceEquals(oldScene.Meshes[instance.MeshIndex], scene.Meshes[instance.MeshIndex]) &&
            ConservativeMeshProof.Proves(scene.Meshes[instance.MeshIndex], instance.World, scene.Camera, clip, lightClip, normal);
        Func<ForwardInstance, Matrix4x4, Matrix4x4, Matrix4x4, bool> provePose = ProvePose;
        var orderedRows = changedRows.ToArray();
        Array.Sort(orderedRows);
        foreach (int index in orderedRows)
        {
            var row = scene.Instances[index];
            // SetThreeBatchValues already validated attribute payloads. These checks use the invariant row fields.
            var mesh = scene.Meshes[row.MeshIndex];
            // Neither a row-value edit nor an in-place geometry replacement can change
            // the count or order of premultiplied instances.
            int premultiplied = 0;
            scene.ValidateInstanceMaterial(row, ref premultiplied);
            Matrix4x4.Invert(row.World, out var inverse);
            ForwardScene.ValidateInstanceVertices(row, mesh, null, scene.Camera, inverse, proveBounds: provePose);
        }
        if (deviceBudget is not null)
            deviceBudget.ValidateInput(checked(RenderSceneBudget.OwnedInputBytes(scene) + previous.Frame.OwnedUiBytes));

        return PublishRetainedPatch(previous.Frame, scene, binding, previous, changedMeshes.ToArray(), orderedRows, attributeRows);
    }

    private static bool SameBatchLayout(ForwardInstance row, InstanceEntry edit)
    {
        if (row.InstanceColor is not { } a || edit.Color is not { } b ||
            BitConverter.SingleToInt32Bits(a.X) != BitConverter.SingleToInt32Bits(b.X) ||
            BitConverter.SingleToInt32Bits(a.Y) != BitConverter.SingleToInt32Bits(b.Y) ||
            BitConverter.SingleToInt32Bits(a.Z) != BitConverter.SingleToInt32Bits(b.Z) ||
            row.InstanceAttributes is not { } before || edit.Attributes is not { } after ||
            before.Count != after.Count) return false;
        for (int i = 0; i < before.Count; i++)
            if (before[i].Name != after[i].Name || before[i].Type != after[i].Type) return false;
        return true;
    }

    private RenderSceneFrame PublishRetainedPatch(RenderSceneFrame source, ForwardScene scene, ForwardBinding binding,
        RetainedFrame previous, int[] changedMeshes, int[] changedRows, Dictionary<uint, IReadOnlyList<ForwardInstanceAttribute>>? attributeRows = null)
    {
        var changes = retainedChanges!;
        var previousVersion = previous.Frame.OwnedScene.RetainedVersion!;
        var version = new RetainedSceneVersion(new object(), previousVersion.Identity, previousVersion.Layout, scene.Instances,
            changedMeshes, changedRows, attributeRows ??
                (ReferenceEquals(scene.Instances, previousVersion.LayoutRows) ? previousVersion.AttributeRows : null));
        var frame = source.WithRetainedRevision(scene, binding, Revision,
            changes.Values.Aggregate(RenderSceneChangeImpact.None, (mask, value) => mask | value), version);
        Verify(frame);
        retainedFrame = new(frame, previous.Options, previous.CanPatch, previous);
        changes.Clear();
        return frame;
    }

    private RenderSceneFrame Verify(RenderSceneFrame frame)
    {
        if (verifyRetainedFrame)
        {
            var input = frame.BorrowForRendering().Input;
            ForwardFrameValidation.Validate(input with { Scene = input.Scene.WithoutRetainedVersion() });
        }
        return frame;
    }

    private void ValidateRetainedTransform(string id, Matrix4x4 world)
    {
        if (staged || retainedFrame is not { CanPatch: true } previous || retainedChanges?.Count != 0 ||
            !previous.Rows.TryGetValue(id, out int index)) return;
        var scene = previous.Frame.OwnedScene;
        var row = scene.Instances[index] with { World = world };
        int count = 0;
        scene.ValidateInstanceMaterial(row, ref count);
        Matrix4x4.Invert(world, out var inverse);
        ForwardScene.ValidateInstanceVertices(row, scene.Meshes[row.MeshIndex], null, scene.Camera, inverse);
    }

    private void ValidateRetainedGeometry(string id, ForwardMesh mesh)
    {
        if (staged || retainedFrame is not { CanPatch: true } previous || retainedChanges?.Count != 0 ||
            !previous.Meshes.TryGetValue(id, out int index)) return;
        var scene = previous.Frame.OwnedScene;
        foreach (int user in previous.MeshUsers[index])
        {
            var row = scene.Instances[user];
            Matrix4x4.Invert(row.World, out var inverse);
            // A retained row's normal is still valid with new geometry. Validate any supplied set bounds too.
            ForwardScene.ValidateInstanceVertices(row, mesh, null, scene.Camera, inverse);
        }
        foreach (var entry in retainedSets.Values)
            if (entry.Set.MeshId == id) entry.Set.CheckGeometry(mesh);
        if (deviceBudget is not null)
        {
            long bytes = checked(RenderSceneBudget.OwnedInputBytes(scene) + previous.Frame.OwnedUiBytes
                - RenderSceneBudget.MeshInputBytes(scene.Meshes[index]) + RenderSceneBudget.MeshInputBytes(mesh));
            deviceBudget.ValidateInput(bytes);
        }
    }

    private void ValidateRetainedCandidate(RenderSceneBuilder candidate, long revision)
    {
        if (retainedFrame is not { } previous) return;
        candidate.Revision = revision;
        if (candidate.batchValueSource is not null)
        {
            // A partial set of registrations can never stand in for a full rebuild.
            if (candidate.TryPatchRetainedFrame(previous, previous.Frame.Binding) is null)
                throw new RenderContractException("SCENE_BUILDER_EDIT_SCOPE");
            return;
        }
        var options = previous.Options;
        candidate.BuildRetainedFrame(previous.Frame.Binding, options.CameraId, options.LightId,
            options.Profile, options.Shadows, options.Instanced, options.AuthorOrder);
    }
}
