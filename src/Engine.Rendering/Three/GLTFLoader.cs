using Engine.Rendering;
using THREE = Engine.Three.THREE;
using N = System.Numerics;

namespace Engine.Three.Addons;

public sealed record GLTFAnimationClip(string name, double duration);

public sealed class GLTF
{
    public THREE.Group scene { get; }
    public IReadOnlyList<GLTFAnimationClip> animations { get; }
    public IReadOnlyList<string> diagnostics { get; }

    internal GLTF(THREE.Group scene, GLTFAnimationClip[] animations, string[] diagnostics)
        => (this.scene, this.animations, this.diagnostics) = (scene, Array.AsReadOnly(animations), Array.AsReadOnly(diagnostics));
}

/// <summary>Instantiate the default glTF hierarchy from the game's owned Cook output.</summary>
public sealed class GLTFLoader
{
    public GLTF load(string url, Action<GLTF>? onLoad = null)
    {
        string path = ThreeAssetSnapshot.AssetPath(url, nameof(GLTFLoader), ".glb", ".gltf");
        var model = THREE.LoadAddonAsset<ThreeGltfData>(path);
        var root = new THREE.Group();
        var nodes = new THREE.Object3D[model.Nodes.Length];
        var forward = model.Document?.OwnedScene;
        var geometries = forward?.Meshes.Select(mesh => new THREE.BufferGeometry(mesh)).ToArray() ?? [];
        var materials = forward?.Materials.Select(material => new THREE.MeshStandardMaterial(material, path)).ToArray() ?? [];
        var placements = Enumerable.Range(0, model.PlacementNodes.Length).ToLookup(i => model.PlacementNodes[i]);

        THREE.Mesh Mesh(int index)
        {
            var placement = forward!.Instances[index];
            return new(geometries[placement.MeshIndex], materials[placement.MaterialIndex]);
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            var definition = model.Nodes[i];
            var indices = placements[i].ToArray();
            THREE.Object3D node;
            if (indices.Length == 1 && forward!.Instances[indices[0]].World == N.Matrix4x4.Identity)
                node = Mesh(indices[0]);
            else
            {
                node = new THREE.Group();
                foreach (int index in indices)
                {
                    var mesh = Mesh(index);
                    mesh.name = definition.Name + "_" + node.children.Count;
                    SetTransform(mesh, forward!.Instances[index].World, path);
                    node.add(mesh);
                }
            }
            SetTransform(node, definition.Local, path);
            node.name = definition.Name;
            (definition.Parent < 0 ? root : nodes[definition.Parent]).add(node);
            nodes[i] = node;
        }
        var result = new GLTF(root, model.Animations, model.Diagnostics);
        onLoad?.Invoke(result);
        return result;
    }

    public Task<GLTF> loadAsync(string url)
    {
        try { return Task.FromResult(load(url)); }
        catch (RenderContractException error) { return Task.FromException<GLTF>(error); }
    }

    internal static void ValidateTransform(N.Matrix4x4 matrix, string path)
        => _ = Decompose(matrix, path);

    private static (N.Vector3 Scale, N.Quaternion Rotation, N.Vector3 Translation) Decompose(N.Matrix4x4 matrix, string path)
    {
        if (N.Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var translation))
        {
            var restored = N.Matrix4x4.CreateScale(scale) * N.Matrix4x4.CreateFromQuaternion(rotation) * N.Matrix4x4.CreateTranslation(translation);
            var input = RenderSceneDocumentJson.Matrix(matrix);
            var output = RenderSceneDocumentJson.Matrix(restored);
            if (input.Zip(output).All(pair => float.IsFinite(pair.First) &&
                Math.Abs(pair.First - pair.Second) <= 1e-5f * Math.Max(1, Math.Abs(pair.First))))
                return (scale, rotation, translation);
        }
        throw new RenderContractException("THREE_GLTF_TRANSFORM", $"GLTFLoader '{path}': a node matrix cannot be represented by position, quaternion and scale.");
    }

    private static void SetTransform(THREE.Object3D node, N.Matrix4x4 matrix, string path)
    {
        var (scale, rotation, translation) = Decompose(matrix, path);
        node.scale.set(scale);
        node.quaternion.set(rotation);
        node.position.set(translation);
    }
}
