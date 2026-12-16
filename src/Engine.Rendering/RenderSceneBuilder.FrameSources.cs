using System.Globalization;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    // Registration entries are private immutable snapshots. Weak keys let a discarded edit or
    // a removed registration retire without a subsequent Build. Public exports still copy.
    private readonly ConditionalWeakTable<MaterialEntry, FrameMaterial> frameMaterials = new();
    private readonly ConditionalWeakTable<InstanceEntry, FrameInstance> frameInstances = new();

    private sealed class FrameMaterial
    {
        internal Texture2DAsset? Texture;
        internal ForwardMaterial? Material;
    }

    private ForwardMaterial ResolveFrameMaterial(MaterialEntry entry)
    {
        var texture = entry.TextureId is { } id ? Find(textures, id, "texture") : null;
        if (texture is null && !entry.GeneratedIdentity) return entry.Material;
        var receipt = frameMaterials.GetValue(entry, static _ => new());
        if (receipt.Material is { } prior && ReferenceEquals(receipt.Texture, texture)) return prior;
        var material = texture is null ? entry.Material : entry.Material with
        {
            BaseTexture = texture,
            BaseColorSrgbRgba = [255, 255, 255, 255],
            ImportTextureSha256 = texture.ContentSha256
        };
        if (entry.GeneratedIdentity) material = material with { AssetSha256 = MaterialHash(material) };
        receipt.Texture = texture;
        return receipt.Material = material;
    }

    private sealed class FrameInstance
    {
        internal long Generation;
        internal ForwardInstance? Instance;
    }

    private ForwardInstance ResolveFrameInstance(string id, InstanceEntry entry, int mesh, int material)
    {
        long generation = Generation(RenderSceneElementKind.Instance, id);
        var receipt = frameInstances.GetValue(entry, static _ => new());
        if (receipt.Instance is { } prior && receipt.Generation == generation &&
            prior.MeshIndex == mesh && prior.MaterialIndex == material) return prior;
        receipt.Generation = generation;
        return receipt.Instance = CreateFrameInstance(id, entry, mesh, material,
            owner.MotionId + ":" + generation.ToString(CultureInfo.InvariantCulture));
    }

    private static ForwardInstance CreateFrameInstance(string id, InstanceEntry entry, int mesh, int material, string? motionIdentity)
        => new(entry.ObjectId, mesh, material, entry.World, entry.CastShadow, id)
        {
            MotionIdentity = motionIdentity,
            InstanceColor = entry.Color,
            OwnedInstanceAttributes = entry.Attributes,
            BatchInstance = entry.Batch,
            TransparentBatch = entry.TransparentBatch,
            RenderOrder = entry.RenderOrder,
            ReceiveShadow = entry.ReceiveShadow,
            DisableFrustumCulling = entry.DisableFrustumCulling
        };
}
