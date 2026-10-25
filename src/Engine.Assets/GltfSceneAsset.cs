using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

public sealed record GltfTextureInfo(int TextureIndex, int TexCoord = 0, float Scale = 1);
public sealed record GltfTextureAsset(ImageAsset Image, int MagFilter = 9729, int MinFilter = 9987, int WrapS = 10497, int WrapT = 10497);

/// <summary>Core glTF metallic/roughness inputs are retained even when a selected render adapter cannot draw them.</summary>
public sealed record GltfMaterialAsset(string Name, Vector4 BaseColor, float Metallic, float Roughness,
    GltfTextureInfo? BaseColorTexture, GltfTextureInfo? MetallicRoughnessTexture, GltfTextureInfo? NormalTexture,
    GltfTextureInfo? OcclusionTexture, GltfTextureInfo? EmissiveTexture, Vector3 Emissive,
    string AlphaMode, float AlphaCutoff, bool DoubleSided, string ExtensionsJson = "{}");

public sealed class GltfPrimitiveAsset
{
    private readonly ForwardMesh mesh;
    public int MaterialIndex { get; }
    public ForwardMesh Mesh => mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };
    public ReadOnlyCollection<Vector4> Tangents { get; }
    public ReadOnlyCollection<Vector4> Colors { get; }
    private readonly SkinVertex[] skinVertices;
    public SkinVertex[] SkinVertices => skinVertices.Select(v => v with { Joints = v.Joints.ToArray(), Weights = v.Weights.ToArray() }).ToArray();
    internal ReadOnlySpan<SkinVertex> SkinData => skinVertices;
    internal GltfPrimitiveAsset(ForwardMesh mesh, int materialIndex, Vector4[] tangents, Vector4[] colors, SkinVertex[]? skin = null)
    {
        this.mesh = mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() }; MaterialIndex = materialIndex;
        Tangents = Array.AsReadOnly(tangents.ToArray()); Colors = Array.AsReadOnly(colors.ToArray());
        skinVertices = (skin ?? []).Select(v => v with { Joints = v.Joints.ToArray(), Weights = v.Weights.ToArray() }).ToArray();
    }
}

public sealed record GltfPrimitivePlacement(string NodeId, int PrimitiveIndex, int? SkinIndex = null);

/// <summary>Owned imported scene with the existing SceneGraph hierarchy. No source documents, streams, or native decoders survive.</summary>
public sealed partial class GltfSceneAsset
{
    private readonly string hierarchyJson;
    public string SourceSha256 { get; }
    public string ContentSha256 { get; }
    public int SceneIndex { get; }
    public ReadOnlyCollection<AssetDependency> Dependencies { get; }
    public ReadOnlyCollection<GltfPrimitiveAsset> Primitives { get; }
    public ReadOnlyCollection<GltfMaterialAsset> Materials { get; }
    public ReadOnlyCollection<GltfTextureAsset> Textures { get; }
    public ReadOnlyCollection<GltfPrimitivePlacement> Placements { get; }
    public ReadOnlyCollection<GltfSkinAsset> Skins { get; }
    public ReadOnlyCollection<GltfAnimationClip> Animations { get; }
    internal GltfSceneAsset(string sourceHash, int sceneIndex, SceneGraph hierarchy, AssetDependency[] dependencies,
        GltfPrimitiveAsset[] primitives, GltfMaterialAsset[] materials, GltfTextureAsset[] textures, GltfPrimitivePlacement[] placements,
        GltfSkinAsset[]? skins = null, GltfAnimationClip[]? animations = null)
    {
        SourceSha256 = sourceHash; SceneIndex = sceneIndex; hierarchyJson = hierarchy.ToJson();
        Dependencies = Array.AsReadOnly(dependencies.OrderBy(d => d.Uri, StringComparer.Ordinal).ToArray());
        Primitives = Array.AsReadOnly(primitives.ToArray()); Materials = Array.AsReadOnly(materials.ToArray());
        Textures = Array.AsReadOnly(textures.ToArray()); Placements = Array.AsReadOnly(placements.ToArray());
        Skins = Array.AsReadOnly((skins ?? []).ToArray()); Animations = Array.AsReadOnly((animations ?? []).ToArray());
        ContentSha256 = AssetInput.Hash(Encoding.UTF8.GetBytes("gltf-scene-v1\n" + sourceHash + "\n" + sceneIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + hierarchyJson + "\n"
            + string.Join('\n', Dependencies.Select(d => d.Uri + ":" + d.Sha256)) + "\n"
            + string.Join('\n', primitives.Select(p => p.Mesh.AssetSha256)) + "\n" + string.Join('\n', textures.Select(t => t.Image.PixelSha256))));
    }
    public SceneGraph CreateHierarchy() => SceneGraph.FromJson(hierarchyJson);
    public ScenePrefabAsset CreatePrefab() => ScenePrefabAsset.Capture(CreateHierarchy(), "root");
    public SceneGraph SampleAnimation(int clipIndex, double seconds)
    {
        if (clipIndex < 0 || clipIndex >= Animations.Count || !double.IsFinite(seconds)) throw new AssetImportException("GLTF_ANIMATION_SAMPLE", "clip/time");
        return Animations[clipIndex].Sample(CreateHierarchy(), seconds);
    }
}
