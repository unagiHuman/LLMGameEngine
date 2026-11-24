using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

public sealed partial class GltfSceneAsset
{
    private ForwardMaterial[]? declarationMaterials;
    private Matrix4x4[]? declarationWorld;

    /// <summary>Declare one instance of the model, including default glTF PBR materials, in a retained scene.
    /// Call in RenderSceneBuilder.Declare each frame. Optional animation time is absolute clip time in seconds.</summary>
    public void Declare(RenderSceneBuilder builder, string instanceId, Matrix4x4 placement, uint firstObjectId,
        int? clipIndex = null, double seconds = 0)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (string.IsNullOrWhiteSpace(instanceId) || Placements.Count == 0)
            throw new AssetImportException("GLTF_BINDING_ID", "id/placements");
        if (declarationMaterials is null)
        {
            if (Placements.Any(p => Primitives[p.PrimitiveIndex].Colors.Any(c => c != Vector4.One)))
                throw new AssetImportException("GLTF_FORWARD_VERTEX_COLOR", "meshes");
            var materials = new ForwardMaterial[Materials.Count];
            foreach (int i in Placements.Select(p => Primitives[p.PrimitiveIndex].MaterialIndex).Distinct())
                materials[i] = GltfRenderBinding.DefaultMaterial(this, i, "gltf");
            declarationMaterials = materials;
        }
        bool skinned = Placements.Any(p => p.SkinIndex is not null);
        var pose = clipIndex is { } clip ? SampleAnimation(clip, seconds) : skinned ? CreateHierarchy() : null;
        if (pose is not null) pose.SetLocalTransform("root", placement);
        if (pose is null && declarationWorld is null)
        {
            var hierarchy = CreateHierarchy();
            declarationWorld = Placements.Select(p => hierarchy.Get(p.NodeId).WorldTransform).ToArray();
        }
        var declaredMaterials = new HashSet<int>();
        var declaredMeshes = new HashSet<int>();
        for (int i = 0; i < Placements.Count; i++)
        {
            var at = Placements[i];
            var primitive = Primitives[at.PrimitiveIndex];
            int materialIndex = primitive.MaterialIndex;
            var material = declarationMaterials[materialIndex];
            string materialId = instanceId + "/material/" + materialIndex;
            if (declaredMaterials.Add(materialIndex)) builder.AddMaterial(material with { Id = materialId });
            // A separate mesh per draw allows a primitive to be used by several distinct skins.
            string meshId = instanceId + "/mesh/" + (skinned ? i : at.PrimitiveIndex);
            if (declaredMeshes.Add(skinned ? i : at.PrimitiveIndex))
            {
                var mesh = at.SkinIndex is { } skin
                    ? SkinMesh(primitive, Skins[skin], pose!)
                    : primitive.Mesh;
                builder.AddMesh(mesh with { Id = meshId });
            }
            var world = at.SkinIndex is not null ? Matrix4x4.Identity
                : pose?.Get(at.NodeId).WorldTransform ?? declarationWorld![i] * placement;
            builder.AddInstance(instanceId + "/draw/" + i, meshId, materialId, world,
                checked(firstObjectId + (uint)i), material.Blend == ForwardMaterialBlend.Opaque);
        }
    }

    internal static ForwardMesh SkinMesh(GltfPrimitiveAsset primitive, GltfSkinAsset skin, SceneGraph pose)
    {
        var mesh = primitive.Mesh;
        var transforms = skin.Joints.Select(j => pose.Get(j).WorldTransform).ToArray();
        if (mesh.Tangents is not { } tangents)
        {
            CpuSkinning.Apply(primitive.SkinData, skin.InverseBindMatrices.ToArray(), transforms, mesh.Vertices);
            return mesh;
        }
        var posedTangents = new Vector4[tangents.Length];
        CpuSkinning.Apply(primitive.SkinData, skin.InverseBindMatrices.ToArray(), transforms, mesh.Vertices, tangents, posedTangents);
        return mesh with { Tangents = posedTangents };
    }
}
