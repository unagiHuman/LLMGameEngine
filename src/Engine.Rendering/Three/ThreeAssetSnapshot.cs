using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Three.Addons;

namespace Engine.Three;

/// <summary>The decoded declarations owned by one author Cook or product generation.</summary>
public sealed class ThreeAssetSnapshot
{
    internal const string FileName = "three-assets.bin";
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private readonly Dictionary<string, object> assets = new(StringComparer.Ordinal);

    public bool IsEmpty => assets.Count == 0;
    public IEnumerable<string> SourcePaths => assets.Keys;
    internal void Add(string path, object value) => assets.Add(path, value);
    internal T Get<T>(string path) where T : class => assets.GetValueOrDefault(path) as T
        ?? throw new RenderContractException("THREE_ASSET_NOT_COOKED", $"'{path}': load this asset inside ThreeScene.Create() and Cook it first.");

    /// <summary>Restore the hash-bound product file produced by AuthorShaderCook.</summary>
    public static ThreeAssetSnapshot Load(string authorFolder, string sha256)
    {
        using var stream = File.OpenRead(Path.Combine(authorFolder, FileName));
        if (stream.Length < 8 || stream.Length > Array.MaxLength ||
            Convert.ToHexStringLower(SHA256.HashData(stream)) != sha256) throw Invalid();
        stream.Position = 0;
        using var reader = new BinaryReader(stream, Utf8);
        int version = reader.ReadInt32();
        if (version is not (1 or 2 or 3 or 4)) throw Invalid();
        int count = Count(reader, (int)(stream.Length - stream.Position) / 2);
        var result = new ThreeAssetSnapshot();
        for (int i = 0; i < count; i++)
        {
            string path = reader.ReadString();
            switch (reader.ReadByte())
            {
                case 1:
                    result.Add(AssetPath(path, "GLTFLoader", ".glb", ".gltf"), ReadModel(reader, Math.Min(version, 3)));
                    break;
                case 2:
                    int samples = reader.ReadInt32();
                    string source = reader.ReadString();
                    var diffuse = ReadCube(reader);
                    var specular = ReadCube(reader);
                    result.Add(AssetPath(path, "HDRLoader", ".hdr"), EnvironmentLighting.RestoreFiltered(diffuse, specular, source, samples));
                    break;
                case 3:
                    var sound = new byte[Count(reader, (int)(stream.Length - stream.Position))];
                    reader.BaseStream.ReadExactly(sound);
                    result.Add(AssetPath(path, "AudioLoader", THREE.AudioLoader.Extensions), new ThreeSoundFile(sound));
                    break;
                default: throw Invalid();
            }
        }
        if (stream.Position != stream.Length) throw Invalid();
        return result;
    }

    /// <summary>Save cooked geometry, material maps and filtered environment cubes.</summary>
    public string Save(string authorFolder)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8, leaveOpen: true);
        // Version 2 adds skins and keys. Version 3 carries budgeted scenes and morphs, version 4 sound files.
        bool animated = assets.Values.Any(asset => asset is ThreeGltfData { Skins.Length: > 0 } or ThreeGltfData { Tracks.Length: > 0 });
        bool extended = assets.Values.OfType<ThreeGltfData>().Any(model =>
            model.Document?.OwnedScene.DeviceBudget is not null || model.Morphs.Count > 0);
        bool sounds = assets.Values.Any(asset => asset is ThreeSoundFile);
        extended |= sounds;
        writer.Write(sounds ? 4 : extended ? 3 : animated ? 2 : 1);
        writer.Write(assets.Count);
        foreach (var (path, asset) in assets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.Write(path);
            if (asset is ThreeGltfData model)
            {
                writer.Write((byte)1);
                writer.Write(model.Document?.CanonicalJson ?? "");
                writer.Write(model.Nodes.Length);
                foreach (var node in model.Nodes)
                {
                    writer.Write(node.Name);
                    writer.Write(node.Parent);
                    foreach (float value in RenderSceneDocumentJson.Matrix(node.Local)) writer.Write(value);
                }
                writer.Write(model.PlacementNodes.Length);
                foreach (int index in model.PlacementNodes) writer.Write(index);
                writer.Write(model.Animations.Length);
                foreach (var clip in model.Animations)
                {
                    writer.Write(clip.name);
                    writer.Write(clip.duration);
                }
                writer.Write(model.Diagnostics.Length);
                foreach (string diagnostic in model.Diagnostics) writer.Write(diagnostic);
                if (extended || animated) WriteAnimation(writer, model);
                if (extended) WriteMorphs(writer, model);
            }
            else if (asset is EnvironmentLighting environment)
            {
                writer.Write((byte)2);
                writer.Write(environment.Samples);
                writer.Write(environment.SourceContentSha256);
                WriteCube(writer, environment.DiffuseCube);
                WriteCube(writer, environment.SpecularCube);
            }
            else if (asset is ThreeSoundFile sound)
            {
                writer.Write((byte)3);
                writer.Write(sound.Bytes.Length);
                writer.Write(sound.Bytes);
            }
            else throw Invalid();
            if (stream.Length > Array.MaxLength) throw Invalid();
        }
        var bytes = stream.GetBuffer().AsSpan(0, (int)stream.Length);
        using var file = File.Create(Path.Combine(authorFolder, FileName));
        file.Write(bytes);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static ThreeGltfData ReadModel(BinaryReader reader, int version)
    {
        string json = reader.ReadString();
        // The enclosing file's SHA-256 was verified before reading its embedded Cook policy.
        var document = json.Length == 0 ? null : version < 3 ? RenderSceneDocumentJson.Parse(json) :
            RenderSceneDocumentJson.ParseCookedModel(json);
        var nodes = new ThreeGltfNode[Records(reader, 69)];
        for (int i = 0; i < nodes.Length; i++)
        {
            string name = reader.ReadString();
            int parent = reader.ReadInt32();
            if (parent < -1 || parent >= i) throw Invalid();
            float R() => reader.ReadSingle();
            nodes[i] = new(name, parent, new(R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R()));
        }
        var placements = new int[Records(reader, 4)];
        if (placements.Length != (document?.OwnedScene.Instances.Length ?? 0)) throw Invalid();
        for (int i = 0; i < placements.Length; i++)
        {
            int index = reader.ReadInt32();
            if ((uint)index >= (uint)nodes.Length) throw Invalid();
            placements[i] = index;
        }
        var clips = new GLTFAnimationClip[Records(reader, 9)];
        for (int i = 0; i < clips.Length; i++)
        {
            string name = reader.ReadString();
            double duration = reader.ReadDouble();
            if (!double.IsFinite(duration) || duration < 0) throw Invalid();
            clips[i] = new(name, duration);
        }
        var diagnostics = new string[Records(reader, 1)];
        for (int i = 0; i < diagnostics.Length; i++) diagnostics[i] = reader.ReadString();
        var result = new ThreeGltfData(document, nodes, placements, clips, diagnostics);
        if (version >= 2) result = ReadAnimation(reader, result, version);
        return version == 3 ? ReadMorphs(reader, result) : result;
    }

    private static void WriteAnimation(BinaryWriter writer, ThreeGltfData model)
    {
        writer.Write(model.Skins.Length);
        foreach (var skin in model.Skins)
        {
            writer.Write(skin.Joints.Length);
            for (int i = 0; i < skin.Joints.Length; i++)
            {
                writer.Write(skin.Joints[i]);
                foreach (float value in RenderSceneDocumentJson.Matrix(skin.InverseBind[i])) writer.Write(value);
            }
        }
        writer.Write(model.PlacementSkins.Length);
        foreach (int skin in model.PlacementSkins) writer.Write(skin);
        writer.Write(model.SkinVertices.Count);
        foreach (var (mesh, vertices) in model.SkinVertices.OrderBy(pair => pair.Key))
        {
            writer.Write(mesh);
            writer.Write(vertices.Length);
            foreach (var vertex in vertices)
            {
                // Keep the four largest influences, as Three.js skinIndex/skinWeight hold four.
                var lanes = Enumerable.Range(0, vertex.Weights.Length).OrderByDescending(i => vertex.Weights[i]).Take(4).ToArray();
                float sum = lanes.Sum(i => vertex.Weights[i]);
                for (int k = 0; k < 4; k++) writer.Write(k < lanes.Length ? (ushort)vertex.Joints[lanes[k]] : (ushort)0);
                for (int k = 0; k < 4; k++) writer.Write(k < lanes.Length && sum > 0 ? vertex.Weights[lanes[k]] / sum : 0f);
            }
        }
        writer.Write(model.Tracks.Length);
        foreach (var clip in model.Tracks)
        {
            writer.Write(clip.Length);
            foreach (var track in clip)
            {
                writer.Write(track.Node);
                writer.Write(track.Path);
                writer.Write(track.Step);
                writer.Write(track.Times.Length);
                foreach (float time in track.Times) writer.Write(time);
                writer.Write(track.Values.Length);
                foreach (float value in track.Values) writer.Write(value);
            }
        }
    }

    private static ThreeGltfData ReadAnimation(BinaryReader reader, ThreeGltfData model, int version)
    {
        float R() => reader.ReadSingle();
        var skins = new ThreeGltfSkin[Records(reader, 4)];
        for (int s = 0; s < skins.Length; s++)
        {
            int count = Records(reader, 68);
            var joints = new int[count];
            var inverse = new Matrix4x4[count];
            for (int i = 0; i < count; i++)
            {
                joints[i] = reader.ReadInt32();
                if ((uint)joints[i] >= (uint)model.Nodes.Length) throw Invalid();
                inverse[i] = new(R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R());
            }
            skins[s] = new(joints, inverse);
        }
        var placementSkins = new int[Records(reader, 4)];
        if (placementSkins.Length != model.PlacementNodes.Length) throw Invalid();
        for (int i = 0; i < placementSkins.Length; i++)
        {
            placementSkins[i] = reader.ReadInt32();
            if (placementSkins[i] < -1 || placementSkins[i] >= skins.Length) throw Invalid();
        }
        var skinVertices = new Dictionary<int, SkinVertex[]>();
        int meshes = Records(reader, 8);
        for (int m = 0; m < meshes; m++)
        {
            int mesh = reader.ReadInt32();
            var vertices = new SkinVertex[Records(reader, 24)];
            if (model.Document is null || (uint)mesh >= (uint)model.Document.OwnedScene.Meshes.Length ||
                vertices.Length != model.Document.OwnedScene.Meshes[mesh].Vertices.Length) throw Invalid();
            for (int v = 0; v < vertices.Length; v++)
            {
                var joints = new int[4];
                var weights = new float[4];
                for (int k = 0; k < 4; k++) joints[k] = reader.ReadUInt16();
                for (int k = 0; k < 4; k++) weights[k] = reader.ReadSingle();
                vertices[v] = new(default, default, default, joints, weights);
            }
            if (!skinVertices.TryAdd(mesh, vertices)) throw Invalid();
        }
        var tracks = new ThreeGltfTrack[Records(reader, 4)][];
        for (int c = 0; c < tracks.Length; c++)
        {
            tracks[c] = new ThreeGltfTrack[Records(reader, 14)];
            for (int t = 0; t < tracks[c].Length; t++)
            {
                int node = reader.ReadInt32();
                byte path = reader.ReadByte();
                bool step = reader.ReadBoolean();
                var times = new float[Records(reader, 4)];
                for (int i = 0; i < times.Length; i++) times[i] = reader.ReadSingle();
                var values = new float[Records(reader, 4)];
                for (int i = 0; i < values.Length; i++) values[i] = reader.ReadSingle();
                if ((uint)node >= (uint)model.Nodes.Length || path > (version >= 3 ? 3 : 2) || times.Length == 0 || values.Length == 0 ||
                    values.Length % times.Length != 0 || path != 3 && values.Length / times.Length != (path == 1 ? 4 : 3)) throw Invalid();
                tracks[c][t] = new(node, path, step, times, values);
            }
        }
        return model with { Skins = skins, PlacementSkins = placementSkins, SkinVertices = skinVertices, Tracks = tracks };
    }

    // Check the minimum encoded stride before allocating even for hash-valid, truncated products.
    private static int Records(BinaryReader reader, int stride)
        => Count(reader, (int)((reader.BaseStream.Length - reader.BaseStream.Position - 4) / stride));

    private static void WriteMorphs(BinaryWriter writer, ThreeGltfData model)
    {
        writer.Write(model.Morphs.Count);
        foreach (var (index, morph) in model.Morphs.OrderBy(pair => pair.Key))
        {
            writer.Write(index);
            writer.Write(morph.Names.Length);
            foreach (var name in morph.Names) writer.Write(name);
            foreach (var v in morph.Deltas) { writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); }
        }
        foreach (var weights in model.MorphWeights)
            foreach (float value in weights) writer.Write(value);
    }

    private static ThreeGltfData ReadMorphs(BinaryReader reader, ThreeGltfData model)
    {
        int count = Records(reader, 8);
        if (count == 0) return model;
        var scene = model.Document?.OwnedScene ?? throw Invalid();
        for (int i = 0; i < count; i++)
        {
            int mesh = reader.ReadInt32();
            if ((uint)mesh >= (uint)scene.Meshes.Length || model.Morphs.ContainsKey(mesh)) throw Invalid();
            int vertices = scene.Meshes[mesh].Vertices.Length;
            int targets = Records(reader, checked(1 + vertices * 36));
            if (targets == 0) throw Invalid();
            var names = new string[targets];
            for (int t = 0; t < targets; t++) names[t] = reader.ReadString();
            var deltas = new Vector4[checked(targets * vertices * 3)];
            for (int d = 0; d < deltas.Length; d++)
            {
                deltas[d] = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), 0);
                if (!RenderMath.Finite(deltas[d])) throw Invalid();
            }
            model.Morphs.Add(mesh, new(names, deltas));
        }
        var weights = new float[scene.Instances.Length][];
        for (int i = 0; i < weights.Length; i++)
        {
            int targets = model.Morphs.GetValueOrDefault(scene.Instances[i].MeshIndex)?.Names.Length ?? 0;
            weights[i] = new float[targets];
            for (int t = 0; t < targets; t++)
                if (!float.IsFinite(weights[i][t] = reader.ReadSingle())) throw Invalid();
        }
        return model with { MorphWeights = weights };
    }

    private static int Count(BinaryReader reader, int maximum)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > maximum) throw Invalid();
        return count;
    }

    private static TextureCubeAsset ReadCube(BinaryReader reader)
    {
        int size = Count(reader, CubePayload.MaximumBytes);
        return CubePayload.Decode(reader.ReadBytes(size));
    }

    private static void WriteCube(BinaryWriter writer, TextureCubeAsset cube)
    {
        var payload = CubePayload.Encode(cube);
        writer.Write(payload.Length);
        writer.Write(payload);
    }

    internal static string AssetPath(string url, string loader, params string[] extensions)
    {
        ArgumentNullException.ThrowIfNull(url);
        string path = url.Replace('\\', '/');
        if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..]; // the same file in a browser
        if (path.Length > 256 || !path.StartsWith("assets/", StringComparison.Ordinal) ||
            path.IndexOfAny([':', '?', '#', '\0', '*', '%', '"', '<', '>', '|']) >= 0 ||
            path.Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')) ||
            !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new RenderContractException("THREE_ASSET_PATH", $"{loader} '{url}': use a game-relative {string.Join("/", extensions)} path under assets/.");
        return path;
    }

    private static RenderContractException Invalid() => new("THREE_ASSET_PACKAGE", "Invalid or oversized cooked Three asset package.");
}

/// <summary>An audio file as it is (WAV, MP3, AAC): it is decoded where it plays, at the context's rate.</summary>
internal sealed record ThreeSoundFile(byte[] Bytes);

internal sealed record ThreeGltfData(RenderSceneDocument? Document, ThreeGltfNode[] Nodes, int[] PlacementNodes,
    GLTFAnimationClip[] Animations, string[] Diagnostics)
{
    internal ThreeGltfSkin[] Skins { get; init; } = [];
    /// <summary>Skin index per placement, or -1.</summary>
    internal int[] PlacementSkins { get; init; } = [];
    /// <summary>Joint indices and weights per vertex for each skinned mesh index.</summary>
    internal Dictionary<int, SkinVertex[]> SkinVertices { get; init; } = new();
    internal Dictionary<int, ThreeGltfMorph> Morphs { get; init; } = new();
    internal float[][] MorphWeights { get; init; } = [];
    internal long AnimationBytes => Skins.Sum(skin => skin.Joints.LongLength * 68) +
        SkinVertices.Values.Sum(vertices => vertices.LongLength * 32) +
        Morphs.Values.Sum(morph => morph.Deltas.LongLength * 16) + MorphWeights.Sum(weights => weights.LongLength * 4) +
        Tracks.Sum(clip => clip.Sum(track => 4 * (track.Times.LongLength + track.Values.LongLength)));
    /// <summary>Keys per clip, in Animations order. Path: 0 translation, 1 rotation, 2 scale, 3 weights.</summary>
    internal ThreeGltfTrack[][] Tracks { get; init; } = [];
}
internal sealed record ThreeGltfMorph(string[] Names, Vector4[] Deltas);
internal sealed record ThreeGltfSkin(int[] Joints, Matrix4x4[] InverseBind);
internal sealed record ThreeGltfTrack(int Node, byte Path, bool Step, float[] Times, float[] Values);
internal readonly record struct ThreeGltfNode(string Name, int Parent, Matrix4x4 Local);

public static partial class THREE
{
    [ThreadStatic] internal static Func<string, object>? AddonAssetCooker;
    [ThreadStatic] private static ThreeAssetSnapshot? productAssets;

    internal static T LoadAddonAsset<T>(string path) where T : class
    {
        if (resourceRegistration is null)
            throw new RenderContractException("THREE_ASSET_NOT_COOKED", $"'{path}': load this asset inside ThreeScene.Create().");
        if (AddonAssetCooker is { } cook) return (T)cook(path);
        return productAssets?.Get<T>(path)
            ?? throw new RenderContractException("THREE_ASSET_NOT_COOKED", $"'{path}': the host did not supply cooked Three assets.");
    }
}
