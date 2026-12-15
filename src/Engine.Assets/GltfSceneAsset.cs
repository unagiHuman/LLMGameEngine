using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

public sealed record GltfTextureInfo(int TextureIndex, int TexCoord = 0, float Scale = 1)
{
    /// <summary>Optional KHR_texture_transform on the selected texture coordinates.</summary>
    public TextureUvTransform? Transform { get; init; }
}
public sealed record GltfTextureAsset(ImageAsset Image, int MagFilter = 9729, int MinFilter = 9987, int WrapS = 10497, int WrapT = 10497);

/// <summary>Core glTF metallic/roughness inputs are retained even when a selected render adapter cannot draw them.</summary>
public sealed record GltfMaterialAsset(string Name, Vector4 BaseColor, float Metallic, float Roughness,
    GltfTextureInfo? BaseColorTexture, GltfTextureInfo? MetallicRoughnessTexture, GltfTextureInfo? NormalTexture,
    GltfTextureInfo? OcclusionTexture, GltfTextureInfo? EmissiveTexture, Vector3 Emissive,
    string AlphaMode, float AlphaCutoff, bool DoubleSided, string ExtensionsJson = "{}")
{
    /// <summary>Linear emission multiplier from KHR_materials_emissive_strength, defaulting to one.</summary>
    public float EmissiveStrength { get; init; } = 1;
}

public sealed class GltfPrimitiveAsset
{
    private readonly ForwardMesh mesh;
    public int MaterialIndex { get; }
    public ForwardMesh Mesh => mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };
    private readonly ReadOnlyCollection<Vector4>? tangentsWithoutNormals;
    /// <summary>Imported tangent data. Mesh.Tangents omits it when the original normals are absent.</summary>
    public ReadOnlyCollection<Vector4> Tangents => tangentsWithoutNormals ?? Array.AsReadOnly(mesh.Tangents ?? []);
    public ReadOnlyCollection<Vector4> Colors { get; }
    internal bool HasForwardColors { get; }
    private readonly SkinVertex[] skinVertices;
    public SkinVertex[] SkinVertices => skinVertices.Select(v => v with { Joints = v.Joints.ToArray(), Weights = v.Weights.ToArray() }).ToArray();
    internal ReadOnlySpan<SkinVertex> SkinData => skinVertices;
    public GltfMorphTargets? MorphTargets { get; }
    internal GltfPrimitiveAsset(ForwardMesh mesh, int materialIndex, Vector4[] colors, SkinVertex[]? skin,
        Vector4[]? tangentsWithoutNormals, GltfMorphTargets? morphTargets)
    {
        this.mesh = mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() }; MaterialIndex = materialIndex;
        Colors = Array.AsReadOnly(colors.ToArray());
        MorphTargets = morphTargets;
        HasForwardColors = colors.Any(color => color != Vector4.One);
        this.tangentsWithoutNormals = tangentsWithoutNormals is null ? null : Array.AsReadOnly(tangentsWithoutNormals.ToArray());
        skinVertices = (skin ?? []).Select(v => v with { Joints = v.Joints.ToArray(), Weights = v.Weights.ToArray() }).ToArray();
    }
}

public sealed record GltfPrimitivePlacement(string NodeId, int PrimitiveIndex, int? SkinIndex = null)
{
    /// <summary>Node weights when supplied, otherwise the mesh defaults.</summary>
    public IReadOnlyList<float> MorphWeights { get; internal init; } = Array.Empty<float>();
}
/// <summary>A recoverable decision made by the glTF importer, including its location in the source.</summary>
public sealed record GltfImportDiagnostic(string Code, string Path, string Message);

/// <summary>Owned imported scene with the existing SceneGraph hierarchy. No source documents, streams, or native decoders survive.</summary>
public sealed partial class GltfSceneAsset
{
    private readonly string hierarchyJson;
    private readonly long? hierarchyBudget;
    private readonly RenderBudgetPolicy? skinDeviceBudget;
    internal RenderBudgetPolicy? MorphDeviceBudget { get; }
    private readonly Dictionary<string, GltfPrimitivePlacement> morphPlacements = new(StringComparer.Ordinal);
    internal GltfPrimitivePlacement MorphPlacement(string nodeId) =>
        morphPlacements.TryGetValue(nodeId, out var placement) ? placement :
            throw new AssetImportException("GLTF_MORPH_NODE", nodeId);
    internal IReadOnlyList<float>? DefaultMorphWeights(string nodeId) =>
        morphPlacements.TryGetValue(nodeId, out var placement) ? placement.MorphWeights : null;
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
    public ReadOnlyCollection<GltfImportDiagnostic> Diagnostics { get; }
    internal GltfSceneAsset(string sourceHash, int sceneIndex, SceneGraph hierarchy, AssetDependency[] dependencies,
        GltfPrimitiveAsset[] primitives, GltfMaterialAsset[] materials, GltfTextureAsset[] textures, GltfPrimitivePlacement[] placements,
        GltfSkinAsset[]? skins = null, GltfAnimationClip[]? animations = null, RenderBudgetPolicy? skinDeviceBudget = null,
        GltfImportDiagnostic[]? diagnostics = null, RenderBudgetPolicy? morphDeviceBudget = null, long? hierarchyBudget = null)
    {
        this.hierarchyBudget = hierarchyBudget;
        SourceSha256 = sourceHash; SceneIndex = sceneIndex; hierarchyJson = hierarchy.ToJson();
        this.skinDeviceBudget = skinDeviceBudget;
        MorphDeviceBudget = morphDeviceBudget;
        Dependencies = Array.AsReadOnly(dependencies.OrderBy(d => d.Uri, StringComparer.Ordinal).ToArray());
        Primitives = Array.AsReadOnly(primitives.ToArray()); Materials = Array.AsReadOnly(materials.ToArray());
        Textures = Array.AsReadOnly(textures.ToArray()); Placements = Array.AsReadOnly(placements.ToArray());
        foreach (var placement in placements)
            if (placement.MorphWeights.Count != 0) morphPlacements.TryAdd(placement.NodeId, placement);
        Skins = Array.AsReadOnly((skins ?? []).ToArray()); Animations = Array.AsReadOnly((animations ?? []).ToArray());
        Diagnostics = Array.AsReadOnly((diagnostics ?? []).ToArray());
        ContentSha256 = AssetInput.Hash(Encoding.UTF8.GetBytes("gltf-scene-v1\n" + sourceHash + "\n" + sceneIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n" + hierarchyJson + "\n"
            + string.Join('\n', Dependencies.Select(d => d.Uri + ":" + d.Sha256)) + "\n"
            + string.Join('\n', primitives.Select(p => p.Mesh.AssetSha256)) + "\n" + string.Join('\n', textures.Select(t => t.Image.PixelSha256))));
    }
    public SceneGraph CreateHierarchy() => hierarchyBudget is long bytes ? SceneGraph.FromJson(hierarchyJson, bytes) : SceneGraph.FromJson(hierarchyJson);
    public ScenePrefabAsset CreatePrefab() => ScenePrefabAsset.Capture(CreateHierarchy(), "root");
    public SceneGraph SampleAnimation(int clipIndex, double seconds)
    {
        if (clipIndex < 0 || clipIndex >= Animations.Count || !double.IsFinite(seconds)) throw new AssetImportException("GLTF_ANIMATION_SAMPLE", "clip/time");
        return Animations[clipIndex].Sample(CreateHierarchy(), seconds);
    }
}
