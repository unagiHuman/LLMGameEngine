using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Registers imported geometry/materials once; all instances share the existing renderer resources.</summary>
public sealed class GltfRenderBinding : IDisposable
{
    private readonly RenderSceneBuilder builder;
    private readonly GltfSceneAsset asset;
    private readonly Dictionary<int, RenderGeometryHandle> geometry;
    private readonly Dictionary<int, RenderMaterialHandle> materials;
    private readonly Dictionary<int, ForwardMesh> ownedMeshes;
    private readonly Dictionary<int, ForwardMaterial> ownedMaterials;
    private int activeInstances;
    private bool disposed;
    private GltfRenderBinding(GltfSceneAsset asset, RenderSceneBuilder builder, Dictionary<int, RenderGeometryHandle> geometry,
        Dictionary<int, RenderMaterialHandle> materials, Dictionary<int, ForwardMesh> ownedMeshes, Dictionary<int, ForwardMaterial> ownedMaterials)
    { this.asset = asset; this.builder = builder; this.geometry = geometry; this.materials = materials; this.ownedMeshes = ownedMeshes; this.ownedMaterials = ownedMaterials; }

    public static GltfRenderBinding Register(GltfSceneAsset asset, RenderSceneBuilder builder, string assetId,
        Func<GltfMaterialAsset, string, ForwardMaterial>? materialFactory = null)
    {
        ArgumentNullException.ThrowIfNull(asset); ArgumentNullException.ThrowIfNull(builder);
        if (asset.Placements.Any(p => p.MorphWeights.Count != 0))
            throw new AssetImportException("GLTF_MORPH_BINDING_REQUIRED", "meshes", "Use GltfAnimatedInstance.");
        if (asset.Placements.Any(p => p.SkinIndex is not null)) throw new AssetImportException("GLTF_ANIMATED_BINDING_REQUIRED", "skins");
        if (string.IsNullOrWhiteSpace(assetId)) throw new AssetImportException("GLTF_BINDING_ID", "assetId");
        var geometry = new Dictionary<int, RenderGeometryHandle>(); var materials = new Dictionary<int, RenderMaterialHandle>();
        int[] used = asset.Placements.Select(p => p.PrimitiveIndex).Distinct().Order().ToArray();
        var meshes = used.ToDictionary(i => i, i => asset.Primitives[i].Mesh with { Id = assetId + "/mesh/" + i });
        int[] usedMaterials = used.Select(i => asset.Primitives[i].MaterialIndex).Distinct().Order().ToArray();
        var materialValues = usedMaterials.ToDictionary(i => i, i => materialFactory is null
            ? DefaultMaterial(asset, i, assetId + "/material/" + i)
            : materialFactory(asset.Materials[i], assetId + "/material/" + i));
        foreach (var pair in materialValues)
            if (pair.Value.Id != assetId + "/material/" + pair.Key) throw new AssetImportException("GLTF_BINDING_MATERIAL_ID", "materialFactory");
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            foreach (int i in used) geometry.Add(i, candidate.CreateGeometry(meshes[i]));
            foreach (int i in usedMaterials) materials.Add(i, candidate.CreateMaterial(materialValues[i]));
        }));
        return new(asset, builder, geometry, materials, meshes, materialValues.ToDictionary(p => p.Key,
            p => p.Value with { BaseColorSrgbRgba = p.Value.BaseColorSrgbRgba.ToArray() }));
    }
    public GltfRenderInstance Instantiate(string instanceId, Matrix4x4? placement = null, uint firstObjectId = 1)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var hierarchy = new SceneGraph(); var instance = asset.CreatePrefab().Instantiate(hierarchy, instanceId, placement);
        var draws = new List<(RenderInstanceHandle Handle, string NodeId)>();
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            for (int i = 0; i < asset.Placements.Count; i++)
            {
                var at = asset.Placements[i]; var primitive = asset.Primitives[at.PrimitiveIndex]; string node = instance.NodeIds[at.NodeId];
                ValidateWorld(at.PrimitiveIndex, hierarchy.Get(node).WorldTransform);
                var handle = candidate.CreateInstance(instanceId + "/draw/" + i, geometry[at.PrimitiveIndex], materials[primitive.MaterialIndex],
                    hierarchy.Get(node).WorldTransform, checked(firstObjectId + (uint)i), ownedMaterials[primitive.MaterialIndex].Blend == ForwardMaterialBlend.Opaque);
                draws.Add((handle, node));
            }
        }));
        activeInstances++;
        return new(hierarchy, instance, () => Require(builder.TryEdit(builder.Revision, candidate =>
        {
            for (int i = 0; i < draws.Count; i++)
            {
                var world = hierarchy.Get(draws[i].NodeId).WorldTransform;
                ValidateWorld(asset.Placements[i].PrimitiveIndex, world); candidate.SetTransform(draws[i].Handle, world);
            }
        })), () =>
        {
            Require(builder.TryEdit(builder.Revision, candidate => { foreach (var draw in draws) candidate.Remove(draw.Handle); }));
            activeInstances--;
        });
    }
    public void Dispose()
    {
        if (disposed) return;
        if (activeInstances != 0) throw new AssetImportException("GLTF_BINDING_IN_USE", "instances", "Dispose instances before unregistering shared resources.");
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            foreach (var material in materials.Values) candidate.Remove(material);
            foreach (var mesh in geometry.Values) candidate.Remove(mesh);
        }));
        disposed = true;
    }
    private static void Require(RenderSceneEditResult result)
    {
        if (!result.Applied) throw new AssetImportException("GLTF_BINDING_REJECTED", "Scene",
            string.Join("; ", result.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    }
    private void ValidateWorld(int primitiveIndex, Matrix4x4 world)
    {
        var material = ownedMaterials[asset.Primitives[primitiveIndex].MaterialIndex];
        // Camera-independent vertex/normal checks precede publication. The caller's actual
        // camera/projection is still validated by the existing BuildFrame boundary.
        new ForwardScene([ownedMeshes[primitiveIndex]], [material],
            [new(1, 0, 0, world, material.Blend == ForwardMaterialBlend.Opaque, "gltf-world-validation")], ForwardCamera.Patch).Validate();
    }
    internal static ForwardMaterial DefaultMaterial(GltfSceneAsset asset, int index, string id)
    {
        var material = asset.Materials[index]; string path = $"materials[{index}]";
        bool unlit = false;
        ForwardDielectricSpecular? dielectric = null;
        ForwardClearcoat? clearcoat = null;
        ForwardTransmission? transmission = null;
        ForwardSheen? sheen = null;
        ForwardAnisotropy? anisotropy = null;
        ForwardIridescence? film = null;
        if (material.ExtensionsJson != "{}")
        {
            using var extensions = JsonDocument.Parse(material.ExtensionsJson);
            foreach (var extension in extensions.RootElement.EnumerateObject())
            {
                if (extension.NameEquals(GltfReader.UnlitExtension)) unlit = true;
                else if (extension.Name is not (GltfReader.EmissiveStrengthExtension or GltfReader.IorExtension or GltfReader.SpecularExtension or GltfReader.ClearcoatExtension
                    or GltfReader.TransmissionExtension or GltfReader.VolumeExtension or GltfReader.SheenExtension or GltfReader.AnisotropyExtension or GltfReader.IridescenceExtension))
                    throw new AssetImportException("GLTF_FORWARD_MATERIAL_CAPABILITY", path,
                        $"Unsupported material extension '{extension.Name}'. Supply an explicit materialFactory for the retained inputs.");
            }
            if (!unlit)
            {
                dielectric = GltfReader.ReadDielectricSpecular(extensions.RootElement, path, Map, asset.Textures.Count);
                clearcoat = GltfReader.ReadClearcoat(extensions.RootElement, path, Map, asset.Textures.Count);
                transmission = GltfReader.ReadTransmission(extensions.RootElement, path, Map, asset.Textures.Count);
                sheen = GltfReader.ReadSheen(extensions.RootElement, path, Map, asset.Textures.Count);
                anisotropy = GltfReader.ReadAnisotropy(extensions.RootElement, path, Map, asset.Textures.Count);
                film = GltfReader.ReadIridescence(extensions.RootElement, path, Map, asset.Textures.Count);
            }
        }

        bool opaque = material.AlphaMode == "OPAQUE", mask = material.AlphaMode == "MASK";
        var color = material.BaseColor;
        if (opaque) color.W = 1;
        if (mask && material.AlphaCutoff > 1) color.W = 0;
        var texture = Image(material.BaseColorTexture, "baseColor", TextureColorSpace.Srgb, ignoreAlpha: opaque);
        bool mapped = unlit || dielectric is not null || clearcoat is not null || transmission is not null || sheen is not null || anisotropy is not null || film is not null || !opaque || material.BaseColorTexture?.Transform is not null || material.NormalTexture is not null
            || material.MetallicRoughnessTexture is not null || material.OcclusionTexture is not null
            || material.EmissiveTexture is not null || material.Emissive != Vector3.Zero;
        ForwardPbrMaps? maps = unlit ? new() { Unlit = true, BaseTransform = material.BaseColorTexture?.Transform } : mapped ? new()
        {
            DielectricSpecular = dielectric,
            Clearcoat = clearcoat,
            Transmission = transmission,
            Sheen = sheen,
            Anisotropy = anisotropy,
            Iridescence = film,
            BaseTransform = material.BaseColorTexture?.Transform,
            Normal = Map(material.NormalTexture, "normal", TextureColorSpace.Data),
            NormalScale = new(material.NormalTexture?.Scale ?? 1),
            MetallicRoughness = Map(material.MetallicRoughnessTexture, "metallicRoughness", TextureColorSpace.Data),
            Occlusion = Map(material.OcclusionTexture, "occlusion", TextureColorSpace.Data),
            OcclusionStrength = material.OcclusionTexture?.Scale ?? 1,
            Emission = Map(material.EmissiveTexture, "emissive", TextureColorSpace.Srgb),
            EmissionColorLinear = material.Emissive,
            EmissionStrength = material.EmissiveStrength
        } : null;
        return new(id, color, material.Metallic, Math.Max(.045f, material.Roughness), [255, 255, 255, 255],
            asset.ContentSha256, "GltfRenderBinding." + path)
        {
            RasterState = new() { Side = material.DoubleSided ? ForwardSide.Double : ForwardSide.Front },
            BaseTexture = texture, PbrMaps = maps, ImportSourceSha256 = asset.SourceSha256,
            ImportTextureSha256 = texture?.ContentSha256, ImportAdapter = unlit ? "gltf-unlit-forward-v1" : mapped ? "gltf-pbr-forward-v2" : "gltf-static-forward-v1",
            AlphaCutoff = mask ? Math.Min(1, material.AlphaCutoff) : null,
            VertexColors = asset.Placements.Any(placement =>
                asset.Primitives[placement.PrimitiveIndex] is var primitive && primitive.MaterialIndex == index && primitive.HasForwardColors),
            Blend = material.AlphaMode == "BLEND" ? ForwardMaterialBlend.AlphaBlend : ForwardMaterialBlend.Opaque
        };

        Texture2DAsset? Image(GltfTextureInfo? info, string slot, TextureColorSpace colorSpace, bool ignoreAlpha = false)
        {
            if (info is null) return null;
            if (info.TexCoord != 0) throw new AssetImportException("GLTF_FORWARD_TEXCOORD", path,
                $"Map '{slot}' selects TEXCOORD_{info.TexCoord}. The default Forward adapter supports TEXCOORD_0.");
            var value = asset.Textures[info.TextureIndex];
            return value.Image.ToTexture(GltfTextureSampling.Sampler(value), colorSpace, ignoreAlpha);
        }

        ForwardMaterialMap? Map(GltfTextureInfo? info, string slot, TextureColorSpace space) =>
            Image(info, slot, space) is { } image ? new(image, info!.Transform) : null;
    }
}

/// <summary>Editable hierarchy plus explicit render synchronization. No float state is written into Physics/ECS.</summary>
public sealed class GltfRenderInstance : IDisposable
{
    private readonly Action synchronize, remove;
    private bool disposed;
    public SceneGraph Hierarchy { get; }
    public ScenePrefabInstance Identity { get; }
    internal GltfRenderInstance(SceneGraph hierarchy, ScenePrefabInstance identity, Action synchronize, Action remove)
    { Hierarchy = hierarchy; Identity = identity; this.synchronize = synchronize; this.remove = remove; }
    public void UpdateTransforms() { ObjectDisposedException.ThrowIf(disposed, this); synchronize(); }
    public void Dispose() { if (disposed) return; remove(); disposed = true; }
}
