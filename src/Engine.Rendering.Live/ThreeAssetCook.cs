using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Rendering;
using Engine.Three;
using Engine.Three.Addons;

namespace Engine.Rendering.Live;

internal sealed class ThreeAssetCook : IDisposable
{
    private readonly string root;
    private readonly Func<string, object>? previous;
    private readonly Dictionary<string, object> cooked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> hashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly RenderBudgetPolicy? budget = THREE.CurrentDataBudget;
    private long inputBytes;
    private long outputBytes;
    private readonly List<RenderLiveDiagnostic> notices = [];

    internal ThreeAssetSnapshot Snapshot { get; } = new();
    internal IReadOnlyDictionary<string, string> Hashes => hashes;
    internal IReadOnlyList<RenderLiveDiagnostic> Notices => notices;

    internal ThreeAssetCook(string sceneFile)
    {
        root = Path.GetDirectoryName(Path.GetDirectoryName(sceneFile)!)!;
        previous = THREE.AddonAssetCooker;
        Engine.Assets.WebAudio.WebAudioPlayback.ConnectDecoder();
        THREE.AddonAssetCooker = Decode;
    }

    private object Decode(string relative)
    {
        if (cooked.TryGetValue(relative, out var previousValue)) return previousValue;
        bool hdr = Path.GetExtension(relative).Equals(".hdr", StringComparison.OrdinalIgnoreCase);
        try
        {
            var bytes = Read(relative);
            object value;
            if (THREE.AudioLoader.Extensions.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase))
            {
                outputBytes += bytes.Length;
                value = new ThreeSoundFile(bytes);
            }
            else if (hdr)
            {
                var image = EnvironmentImageCooker.ReadRadiance(bytes, budget ?? new RenderBudgetPolicy(inputBytes: 16L << 20));
                var light = EnvironmentLighting.Cook(image, new EnvironmentCookOptions(SpecularSize: 64, DiffuseSize: 16, Samples: 64)).Lighting;
                outputBytes += light.DiffuseCube.LogicalBytes + light.SpecularCube.LogicalBytes;
                value = light;
            }
            else
            {
                var model = GltfSceneImporter.Import(bytes, uri => ReadDependency(relative, uri), new(IncludeSkinsAndAnimations: true) {
                    SourceBudget = budget, SkinDeviceBudget = budget, MorphDeviceBudget = budget
                });
                if (THREE.CurrentLimits is { } limits)
                    foreach (var texture in model.Textures)
                        if (texture.Image.Width > limits.Texture || texture.Image.Height > limits.Texture)
                            throw new AssetImportException("IMAGE_EXTENT", relative,
                                $"{texture.Image.Width}x{texture.Image.Height}, maxImageDimension2D={limits.Texture}.");
                var result = Model(model, relative);
                outputBytes += (result.Document?.OwnedBytes ?? 0) + result.AnimationBytes;
                foreach (string message in result.Diagnostics)
                    notices.Add(new RenderLiveDiagnostic("THREE_GLTF_IMPORT_NOTICE", "warning", message, relative, 1, 1));
                value = result;
            }
            if (outputBytes > (budget?.InputBytes ?? 32L << 20))
                throw new RenderContractException("THREE_ASSET_BUDGET",
                    $"Cooked assets need {outputBytes} bytes, input limit {budget?.InputBytes ?? 32L << 20}, GPU available {budget?.NativeBytes} bytes.");
            Snapshot.Add(relative, value);
            cooked.Add(relative, value);
            return value;
        }
        catch (Exception error) when (error is AssetImportException or RenderContractException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            string code = error switch
            {
                AssetImportException import => import.Code,
                RenderContractException contract => contract.Code,
                _ => "THREE_ASSET_READ"
            };
            throw new RenderContractException(code, $"{(hdr ? "HDRLoader" : THREE.AudioLoader.Extensions.Contains(Path.GetExtension(relative), StringComparer.OrdinalIgnoreCase) ? "AudioLoader" : "GLTFLoader")} '{relative}': {error.Message}");
        }
    }

    private byte[] ReadDependency(string model, string uri)
    {
        // The glTF URI is relative to its model folder. Reject file/remote URIs,
        // traversal, and links before giving any bytes to the importer.
        string relative = Uri.UnescapeDataString(uri).Replace('\\', '/');
        if (relative.IndexOfAny([':', '?', '#', '\0', '*', '%', '"', '<', '>', '|']) >= 0 ||
            relative.Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')))
            throw new AssetImportException("ASSET_PATH_ESCAPE", uri);
        return Read(model[..(model.LastIndexOf('/') + 1)] + relative);
    }

    private byte[] Read(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new RenderContractException("THREE_ASSET_PATH", $"'{relative}' escaped the game folder.");
        for (string? entry = path; entry is not null; entry = Path.GetDirectoryName(entry))
            if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                throw new RenderContractException("THREE_ASSET_PATH", $"'{relative}' includes a redirected directory or file.");
        using var source = File.OpenRead(path);
        long maximumBytes = budget?.InputBytes ?? 64L << 20;
        if (source.Length > maximumBytes - inputBytes || source.Length > Array.MaxLength)
            throw new RenderContractException("THREE_ASSET_BUDGET",
                $"'{relative}' needs {source.Length} bytes, {maximumBytes - inputBytes} input bytes remaining, GPU available {budget?.NativeBytes} bytes.");
        var bytes = new byte[(int)source.Length];
        source.ReadExactly(bytes);
        inputBytes += bytes.Length;
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hashes.TryGetValue(relative, out var hashBefore) && hashBefore != hash)
            throw new RenderContractException("THREE_ASSET_SOURCE_CHANGED", $"'{relative}' changed during Cook.");
        hashes[relative] = hash;
        return bytes;
    }

    private ThreeGltfData Model(GltfSceneAsset model, string path)
    {
        var hierarchy = model.CreateHierarchy();
        var nodeIds = hierarchy.Subtree("root");
        var indices = new Dictionary<string, int>(StringComparer.Ordinal) { ["root"] = -1 };
        var nodes = new List<ThreeGltfNode>();
        foreach (string id in nodeIds)
        {
            if (id == "root") continue;
            var node = hierarchy.Get(id);
            GLTFLoader.ValidateTransform(node.LocalTransform, path);
            indices.Add(id, nodes.Count);
            nodes.Add(new(node.Name, indices[node.ParentId!], node.LocalTransform));
        }

        var meshes = new List<ForwardMesh>();
        var materials = new List<ForwardMaterial>();
        var geometryIndices = new Dictionary<int, int>();
        var materialIndices = new Dictionary<int, int>();
        var instances = new List<ForwardInstance>();
        var parents = new List<int>();
        var placementSkins = new List<int>();
        var morphs = new Dictionary<int, ThreeGltfMorph>();
        var skinVertices = new Dictionary<int, SkinVertex[]>();
        foreach (var at in model.Placements)
        {
            var primitive = model.Primitives[at.PrimitiveIndex];
            int meshIndex;
            var local = Matrix4x4.Identity;
            if (at.SkinIndex is not null)
            {
                // SkinnedMesh: the mesh keeps its bind-pose vertices and the loader binds the skeleton.
                meshIndex = meshes.Count;
                meshes.Add(primitive.Mesh with { Id = "mesh" + meshIndex });
                skinVertices.Add(meshIndex, primitive.SkinVertices);
            }
            else if (!geometryIndices.TryGetValue(at.PrimitiveIndex, out meshIndex))
            {
                meshIndex = meshes.Count;
                geometryIndices.Add(at.PrimitiveIndex, meshIndex);
                meshes.Add(primitive.Mesh with { Id = "mesh" + meshIndex });
            }
            if (primitive.MorphTargets is { } targets && !morphs.ContainsKey(meshIndex))
                morphs.Add(meshIndex, new(targets.Names.ToArray(), targets.Deltas.ToArray()));
            if (!materialIndices.TryGetValue(primitive.MaterialIndex, out int materialIndex))
            {
                materialIndex = materials.Count;
                materialIndices.Add(primitive.MaterialIndex, materialIndex);
                materials.Add(GltfRenderBinding.DefaultMaterial(model, primitive.MaterialIndex, "material" + materialIndex));
            }
            instances.Add(new((uint)instances.Count + 1, meshIndex, materialIndex, local, false, at.NodeId));
            parents.Add(indices[at.NodeId]);
            placementSkins.Add(at.SkinIndex ?? -1);
        }

        var diagnostics = model.Diagnostics.Select(diagnostic => $"{diagnostic.Code} at {diagnostic.Path}: {diagnostic.Message}").ToList();
        var skins = model.Skins.Select(skin => new ThreeGltfSkin(
            skin.Joints.Select(joint => indices.TryGetValue(joint, out int index) && index >= 0 ? index
                : throw new AssetImportException("THREE_GLTF_SKIN_JOINT", joint)).ToArray(),
            skin.InverseBindMatrices.ToArray())).ToArray();
        var tracks = new List<ThreeGltfTrack[]>();
        foreach (var clip in model.Animations)
        {
            var list = new List<ThreeGltfTrack>();
            foreach (var track in clip.Tracks)
            {
                if (!indices.TryGetValue(track.NodeId, out int node) || node < 0) continue;
                int size = track.Path switch
                {
                    GltfAnimationPath.Weights => track.WeightCount,
                    GltfAnimationPath.Rotation => 4,
                    _ => 3
                };
                bool cubic = track.Interpolation == GltfAnimationInterpolation.CubicSpline;
                if (cubic) diagnostics.Add($"THREE_GLTF_CUBICSPLINE_AS_LINEAR at {track.NodeId}: cubic spline keys play with linear interpolation between key values.");
                var values = new float[track.Times.Count * size];
                for (int key = 0; key < track.Times.Count; key++)
                {
                    int sample = cubic ? key * 3 + 1 : key;
                    for (int c = 0; c < size; c++)
                        values[key * size + c] = track.Path == GltfAnimationPath.Weights
                            ? track.WeightValues[sample * size + c] : track.Values[sample][c];
                }
                list.Add(new(node, (byte)track.Path, track.Interpolation == GltfAnimationInterpolation.Step, track.Times.ToArray(), values));
            }
            tracks.Add(list.ToArray());
        }
        if (nodeIds.Skip(1).Any(id => hierarchy.Get(id).Components.Any(component => component.TypeId is "gltf.camera" or "gltf.extensions")))
            diagnostics.Add("THREE_GLTF_NODE_EXTRAS: glTF cameras and node extensions are not instantiated.");
        var document = instances.Count == 0 ? null : RenderSceneDocument.FromScene(
            new(meshes.ToArray(), materials.ToArray(), instances.ToArray(), ForwardCamera.Patch) { DeviceBudget = budget });
        return new(document, nodes.ToArray(), parents.ToArray(),
            model.Animations.Select(clip => new GLTFAnimationClip(clip.Name, clip.Duration)).ToArray(), diagnostics.ToArray())
        {
            Skins = skins,
            PlacementSkins = placementSkins.ToArray(),
            SkinVertices = skinVertices,
            Morphs = morphs,
            MorphWeights = morphs.Count == 0 ? [] : model.Placements.Select(at => at.MorphWeights.ToArray()).ToArray(),
            Tracks = tracks.ToArray()
        };
    }

    public void Dispose() => THREE.AddonAssetCooker = previous;
}
