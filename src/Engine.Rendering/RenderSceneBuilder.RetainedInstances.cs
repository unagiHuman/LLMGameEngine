namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    private Dictionary<string, RetainedSetEntry> retainedSets = new(StringComparer.Ordinal);
    private (long Revision, ulong EndObjectId, long Rows, long Bytes)? initialRetainedRegistration;

    private sealed class RetainedSetEntry(RetainedInstanceSet set)
    {
        internal RetainedInstanceSet Set { get; } = set;
        private (int Mesh, int Material, string Motion, RetainedInstanceSet.GeometryReceipt Geometry, BoundRetainedShadowCaster? Shadow,
            ForwardInstance[] Rows)? bound;

        internal ForwardInstance[] Bind(int mesh, int material, string motion, RetainedInstanceSet.GeometryReceipt geometry,
            BoundRetainedShadowCaster? shadow)
        {
            if (bound is { } previous && previous.Mesh == mesh && previous.Material == material &&
                previous.Motion == motion && ReferenceEquals(previous.Geometry, geometry) && previous.Shadow == shadow) return previous.Rows;
            var rows = Set.Bind(mesh, material, motion, geometry, shadow);
            bound = (mesh, material, motion, geometry, shadow, rows);
            return rows;
        }
    }

    /// <summary>Register an immutable instance set. Repeat the same snapshot inside Declare to retain it;
    /// declare a new snapshot under the same ID to replace it transactionally.</summary>
    public RenderSceneBuilder AddRetainedInstances(RetainedInstanceSet set)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var measure = DevelopmentSceneSetupTiming.Measure(DevelopmentSceneSetupTiming.Stage.RetainedRegistration);
#endif
        ArgumentNullException.ThrowIfNull(set);
        if (!staged)
        {
            if (CanAppendInitialRetainedSet(set))
            {
                BeginEdit(RenderSceneElementKind.RetainedInstances, set.Id);
                Register(RenderSceneElementKind.RetainedInstances, set.Id);
                retainedSets.Add(set.Id, new(set));
                Changed(RenderSceneChangeImpact.Topology);
                var accepted = initialRetainedRegistration!.Value;
                initialRetainedRegistration = (Revision, set.EndObjectId, accepted.Rows + set.Count, accepted.Bytes + set.LogicalBytes);
                return this;
            }
            ApplyRetainedEdit(draft => draft.AddRetainedInstances(set));
            if (retainedFrame is null &&
                Environment.GetEnvironmentVariable("SKELETON_DEV_STARTUP_INPUTS") is { Length: > 0 })
                initialRetainedRegistration = (Revision, retainedSets.Values.Max(entry => entry.Set.EndObjectId),
                    retainedSets.Values.Sum(entry => (long)entry.Set.Count), retainedSets.Values.Sum(entry => entry.Set.LogicalBytes));
            return this;
        }

        const RenderSceneElementKind kind = RenderSceneElementKind.RetainedInstances;
        BeginEdit(kind, set.Id);
        bool exists = retainedSets.TryGetValue(set.Id, out var previous);
        if (declaring)
        {
            if (exists && !PreviouslyDeclared(kind, set.Id)) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
            DeclareOnce(kind, set.Id);
        }
        if (ReferenceEquals(previous?.Set, set))
        {
            if (declaring) passReused++;
            return this;
        }
        if (exists && !declaring) throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID");
        if (!exists) Register(kind, set.Id);
        retainedSets[set.Id] = new(set);
        Changed(exists ? RenderSceneChangeImpact.Topology | RenderSceneChangeImpact.Values : RenderSceneChangeImpact.Topology);
        if (declaring)
        {
            if (exists) passReplaced++;
            else passAdded++;
        }
        return this;
    }

    /// <summary>Replace an existing set at its registration position. The object IDs and references of
    /// the replacement are checked before the previous set is released.</summary>
    public RenderSceneBuilder ReplaceRetainedInstances(RetainedInstanceSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if (!staged) return ApplyRetainedEdit(candidate => candidate.ReplaceRetainedInstances(set));
        BeginEdit(RenderSceneElementKind.RetainedInstances, set.Id);
        var previous = Find(retainedSets, set.Id, "retained instance set");
        if (ReferenceEquals(previous.Set, set)) return this;
        retainedSets[set.Id] = new(set);
        Changed(RenderSceneChangeImpact.Topology | RenderSceneChangeImpact.Values);
        return this;
    }

    /// <summary>Remove a registered set. During Declare, omit it from the next declaration instead.</summary>
    public RenderSceneBuilder RemoveRetainedInstances(string id)
    {
        if (!staged) return ApplyRetainedEdit(draft => draft.RemoveRetainedInstances(id));
        BeginEdit(RenderSceneElementKind.RetainedInstances, id);
        Id(id);
        if (!retainedSets.Remove(id)) throw MissingReference("retained instance set", id);
        Unregister(RenderSceneElementKind.RetainedInstances, id);
        return this;
    }

    private RenderSceneBuilder ApplyRetainedEdit(Action<RenderSceneBuilder> edit)
    {
        var result = TryEdit(Revision, edit);
        if (!result.Applied)
        {
            var error = result.Diagnostics[0];
            throw new RenderContractException(error.Code, error.Message);
        }
        return this;
    }

    private bool CanAppendInitialRetainedSet(RetainedInstanceSet set)
    {
        // Only consecutive registrations on a private development scene can
        // reuse the last complete check. A different edit or any ambiguity
        // uses TryEdit and preserves its diagnostic and rollback behavior.
        if (retainedFrame is not null || transactionActive || stagingClosed || Revision == long.MaxValue || set.ShadowCaster is not null ||
            initialRetainedRegistration is not { } accepted || accepted.Revision != Revision ||
            set.FirstObjectId < accepted.EndObjectId || retainedSets.ContainsKey(set.Id) ||
            deviceBudget is null && instances.Count + accepted.Rows + set.Count > 4096)
            return false;
        if (!meshes.TryGetValue(set.MeshId, out var mesh) || !materials.TryGetValue(set.MaterialId, out var material) ||
            material.Material.Blend == ForwardMaterialBlend.Premultiplied ||
            set.CastShadow && material.Material.Blend != ForwardMaterialBlend.Opaque)
            return false;
        foreach (var (id, instance) in instances)
            if (set.FirstObjectId <= instance.ObjectId && instance.ObjectId < set.EndObjectId || OverlapsRetainedRow(id, set))
                return false;
        try
        {
            set.CheckGeometry(mesh, reuseMeshBounds: true);
            ValidateRegistrationBudget(0, retainedBytes: checked(accepted.Bytes + set.LogicalBytes));
            return true;
        }
        catch (Exception error) when (error is RenderContractException or OverflowException) { return false; }
    }

    private static bool OverlapsRetainedRow(string id, RetainedInstanceSet set)
    {
        int separator = id.LastIndexOf('/');
        return separator == set.Id.Length && id.Length - separator == 11 &&
            id.AsSpan(0, separator).SequenceEqual(set.Id) &&
            int.TryParse(id.AsSpan(separator + 1), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int row) && row < set.Count;
    }

    private void ValidateRetainedSets()
    {
        if (retainedSets.Count == 0) return;
        var sets = retainedSets.Values.Select(entry => entry.Set).OrderBy(set => set.FirstObjectId).ToArray();
        long count = instances.Count;
        ulong end = 0;
        foreach (var set in sets)
        {
            if (set.FirstObjectId < end)
                throw new RenderContractException("SCENE_BUILDER_OBJECT_ID", $"Retained set '{set.Id}' overlaps another retained object ID range.");
            end = set.EndObjectId;
            count += set.Count;
            if (deviceBudget is null && count > 4096) Capacity(4096, 4096);
            if (!meshes.TryGetValue(set.MeshId, out var mesh) || !materials.TryGetValue(set.MaterialId, out var material))
                throw new RenderContractException("RETAINED_INSTANCE_REFERENCE",
                    $"Retained set '{set.Id}' requires registered mesh '{set.MeshId}' and material '{set.MaterialId}'.");
            if (material.Material.Blend == ForwardMaterialBlend.Premultiplied ||
                set.CastShadow && material.Material.Blend != ForwardMaterialBlend.Opaque)
                throw new RenderContractException("RETAINED_INSTANCE_MATERIAL",
                    $"Retained set '{set.Id}' with material '{set.MaterialId}' requires Opaque when casting shadows and disallows Premultiplied.");
            set.CheckGeometry(mesh);
            if (set.ShadowCaster is { } caster &&
                (string.IsNullOrWhiteSpace(caster.MaterialId) || !materials.ContainsKey(caster.MaterialId) ||
                caster.MeshId is { } proxy && !meshes.ContainsKey(proxy)))
                throw new RenderContractException("RETAINED_SHADOW_REFERENCE",
                    $"Set '{set.Id}' requires registered shadow material '{caster.MaterialId}' and mesh '{caster.MeshId ?? set.MeshId}'.");
            if (set.ShadowCaster is { } shadow &&
                (sceneClippingPlanes is not null || material.Material.ClippingPlanes is not null ||
                materials[shadow.MaterialId].Material.ClippingPlanes is not null))
                throw new RenderContractException("RETAINED_SHADOW_CLIPPING",
                    $"Set '{set.Id}' uses a shadow caster with CPU clipping, which is unsupported.");
        }
        foreach (var (id, instance) in instances)
        {
            // Retained row names are the set ID followed by '/' and a ten-digit index.
            int separator = id.LastIndexOf('/');
            if (separator >= 0 && id.Length - separator == 11 &&
                retainedSets.TryGetValue(id[..separator], out var retained) && OverlapsRetainedRow(id, retained.Set))
                throw new RenderContractException("SCENE_BUILDER_DUPLICATE_ID", $"Instance '{id}' overlaps a retained set row.");

            int low = 0, high = sets.Length;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (sets[middle].EndObjectId <= instance.ObjectId) low = middle + 1;
                else high = middle;
            }
            if (low < sets.Length && sets[low].FirstObjectId <= instance.ObjectId)
                throw new RenderContractException("SCENE_BUILDER_OBJECT_ID",
                    $"Instance '{id}' objectId={instance.ObjectId} overlaps retained set '{sets[low].Id}'.");
        }
        ValidateRegistrationBudget(0);
    }

    private ForwardInstance[] BindRetainedSets(ForwardInstance[] ordinary, ForwardMesh[] meshArray,
        Dictionary<string, int> meshIndices, Dictionary<string, int> materialIndices, bool authorOrder)
    {
        if (retainedSets.Count == 0) return ordinary;
        ValidateRetainedSets();
        var retainedKind = RenderSceneElementKind.RetainedInstances;
        var groups = retainedSets.Select(pair =>
        {
            var entry = pair.Value;
            var set = entry.Set;
            var generation = Generation(retainedKind, pair.Key);
            int mesh = meshIndices[set.MeshId];
            BoundRetainedShadowCaster? shadow = set.ShadowCaster is { } caster
                ? new(materialIndices[caster.MaterialId], caster.MeshId is { } proxy ? meshIndices[proxy] : mesh) : null;
            string motion = owner.MotionId + ":" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (Generation: generation,
                Rows: entry.Bind(mesh, materialIndices[set.MaterialId], motion, set.CheckGeometry(meshArray[mesh]), shadow));
        });
        if (!authorOrder)
            return ordinary.Concat(groups.SelectMany(group => group.Rows)).OrderBy(row => row.SourceEntityId, StringComparer.Ordinal).ToArray();
        return ordinary.Select(row => (Generation: Generation(RenderSceneElementKind.Instance, row.SourceEntityId), Rows: new[] { row }))
            .Concat(groups).OrderBy(group => group.Generation).SelectMany(group => group.Rows).ToArray();
    }
}
