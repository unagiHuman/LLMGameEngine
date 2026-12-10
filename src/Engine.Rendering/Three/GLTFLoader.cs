using Engine.Rendering;
using THREE = Engine.Three.THREE;
using N = System.Numerics;

namespace Engine.Three.Addons;

public sealed record GLTFAnimationClip(string name, double duration);

public sealed class GLTF
{
    public THREE.Group scene { get; }
    /// <summary>Clips for THREE.AnimationMixer. Tracks name the nodes (bones) under scene.</summary>
    public IReadOnlyList<THREE.AnimationClip> animations { get; }
    public IReadOnlyList<string> diagnostics { get; }

    internal GLTF(THREE.Group scene, THREE.AnimationClip[] animations, string[] diagnostics)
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
        var joints = model.Skins.SelectMany(skin => skin.Joints).ToHashSet();
        foreach (var (meshIndex, vertices) in model.SkinVertices)
            geometries[meshIndex].AttachImportedSkin(vertices);
        var skinned = new List<(THREE.SkinnedMesh Mesh, int Skin)>();

        THREE.Mesh Mesh(int index)
        {
            var placement = forward!.Instances[index];
            if (model.PlacementSkins.Length != 0 && model.PlacementSkins[index] is >= 0 and var skin)
            {
                var mesh = new THREE.SkinnedMesh(geometries[placement.MeshIndex], materials[placement.MaterialIndex]);
                skinned.Add((mesh, skin));
                return mesh;
            }
            return new(geometries[placement.MeshIndex], materials[placement.MaterialIndex]);
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            var definition = model.Nodes[i];
            var indices = placements[i].ToArray();
            THREE.Object3D node;
            if (indices.Length == 1 && forward!.Instances[indices[0]].World == N.Matrix4x4.Identity && !joints.Contains(i))
                node = Mesh(indices[0]);
            else
            {
                node = joints.Contains(i) ? new THREE.Bone() : new THREE.Group();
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
        UniqueAnimatedNames(model, nodes);
        root.updateMatrixWorld();
        foreach (var (mesh, skin) in skinned)
        {
            var definition = model.Skins[skin];
            var bones = definition.Joints.Select(joint => (THREE.Bone)nodes[joint]).ToArray();
            var inverses = definition.InverseBind.Select(matrix => new THREE.Matrix4().set(matrix)).ToArray();
            // glTF places skinned vertices by the joints alone: an identity bind matrix ignores the mesh node's own transform.
            mesh.bind(new THREE.Skeleton(bones, inverses), new THREE.Matrix4());
        }
        var clips = model.Animations.Select((clip, index) => Clip(clip, index < model.Tracks.Length ? model.Tracks[index] : [], nodes)).ToArray();
        var result = new GLTF(root, clips, model.Diagnostics);
        onLoad?.Invoke(result);
        return result;
    }

    private static THREE.AnimationClip Clip(GLTFAnimationClip clip, ThreeGltfTrack[] keys, THREE.Object3D[] nodes)
    {
        var tracks = new List<THREE.KeyframeTrack>();
        foreach (var key in keys)
        {
            string name = nodes[key.Node].name;
            var times = key.Times.Select(time => (double)time).ToArray();
            var values = key.Values.Select(value => (double)value).ToArray();
            int interpolation = key.Step ? THREE.InterpolateDiscrete : THREE.InterpolateLinear;
            tracks.Add(key.Path switch
            {
                0 => new THREE.VectorKeyframeTrack(name + ".position", times, values, interpolation),
                1 => new THREE.QuaternionKeyframeTrack(name + ".quaternion", times, values, interpolation),
                _ => new THREE.VectorKeyframeTrack(name + ".scale", times, values, interpolation)
            });
        }
        return new THREE.AnimationClip(clip.name, clip.duration, tracks);
    }

    /// <summary>Tracks find nodes by name, so animated nodes get unique names (an empty or repeated name gains a suffix).</summary>
    private static void UniqueAnimatedNames(ThreeGltfData model, THREE.Object3D[] nodes)
    {
        var animated = model.Tracks.SelectMany(clip => clip.Select(track => track.Node)).ToHashSet();
        if (animated.Count == 0) return;
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Length; i++)
        {
            string name = nodes[i].name;
            if (animated.Contains(i) && (name.Length == 0 || used.Contains(name)))
            {
                string stem = name.Length == 0 ? "node" : name;
                int suffix = i;
                do name = stem + "_" + suffix++; while (used.Contains(name) || nodes.Any(node => node.name == name));
                nodes[i].name = name;
            }
            used.Add(name);
        }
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
