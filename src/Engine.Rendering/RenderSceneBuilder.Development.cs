#if SHADER_DEVELOPMENT_WORKER
namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    public sealed record DevelopmentReuse(int Meshes, int Materials, int Textures, int Instances, long ComparedBytes);

    // Repeated Setup on the same Three renderer allocates new object IDs. The
    // next private renderer starts from the first IDs again. Keep only that
    // first table across view changes, never a chain of builders or frames.
    private SortedDictionary<string, InstanceEntry>? initialDevelopmentInstances;

    /// <summary>After private Setup and Update, before the first frame, borrow only
    /// identical immutable registrations. The new builder owns its order, handles,
    /// removals, camera and all mutable state. No reference to the old builder escapes.</summary>
    public DevelopmentReuse? ReuseDevelopmentRegistrations(RenderSceneBuilder previous, bool sameOwner)
    {
        if (transactionActive || staged || retainedFrame is not null || previous.transactionActive || previous.staged ||
            ReferenceEquals(previous, this) || !Equals(deviceBudget, previous.deviceBudget) ||
            legacyBuilderValidation != previous.legacyBuilderValidation) return null;

        int geometry = 0, surface = 0, image = 0, rows = 0;
        long before = passComparedBytes;
        foreach (string id in meshes.Keys.ToArray())
        {
            if (!previous.meshes.TryGetValue(id, out var mesh) || !SameMesh(mesh, meshes[id])) continue;
            meshes[id] = mesh;
            if (previous.meshValidationReceipts.Contains(mesh)) meshValidationReceipts.Add(mesh);
            geometry++;
        }
        foreach (string id in textures.Keys.ToArray())
            if (previous.textures.TryGetValue(id, out var texture) && SameTexture(texture, textures[id]))
            {
                textures[id] = texture;
                image++;
            }
        foreach (string id in materials.Keys.ToArray())
        {
            var next = materials[id];
            if (!previous.materials.TryGetValue(id, out var old) || old.TextureId != next.TextureId ||
                old.GeneratedIdentity != next.GeneratedIdentity || !SameMaterial(old.Material, next.Material)) continue;
            materials[id] = old;
            surface++;
        }
        var source = previous.initialDevelopmentInstances ?? previous.instances;
        if (sameOwner) initialDevelopmentInstances = source;
        var current = instances;
        foreach (string id in current.Keys.ToArray())
        {
            var next = current[id];
            if (!source.TryGetValue(id, out var old) ||
                old.MeshId != next.MeshId || old.MaterialId != next.MaterialId || old.ObjectId != next.ObjectId ||
                old.CastShadow != next.CastShadow || old.ReceiveShadow != next.ReceiveShadow ||
                old.DisableFrustumCulling != next.DisableFrustumCulling || old.TransparentBatch != next.TransparentBatch ||
                !Bits(old.RenderOrder, next.RenderOrder) || !Bits(old.World, next.World) ||
                !SameInstanceValues(old, next.Color, next.Attributes, next.Batch)) continue;
            current[id] = old;
            // Matches() still checks the camera and world before using a receipt.
            if (previous.initialDevelopmentInstances is null &&
                previous.vertexValidationReceipts.TryGetValue(id, out var proof) &&
                meshes.TryGetValue(next.MeshId, out var mesh) && ReferenceEquals(mesh, proof.Mesh))
                vertexValidationReceipts[id] = proof;
            rows++;
        }
        return new(geometry, surface, image, rows, passComparedBytes - before);
    }
}
#endif
