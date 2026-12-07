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
    private const int MaximumBytes = 64 << 20;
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
        using var file = File.OpenRead(Path.Combine(authorFolder, FileName));
        if (file.Length is < 8 or > MaximumBytes) throw Invalid();
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha256) throw Invalid();
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream, Utf8);
        if (reader.ReadInt32() != 1) throw Invalid();
        int count = Count(reader, 256);
        var result = new ThreeAssetSnapshot();
        for (int i = 0; i < count; i++)
        {
            string path = reader.ReadString();
            switch (reader.ReadByte())
            {
                case 1:
                    result.Add(AssetPath(path, "GLTFLoader", ".glb", ".gltf"), ReadModel(reader));
                    break;
                case 2:
                    int samples = reader.ReadInt32();
                    string source = reader.ReadString();
                    var diffuse = ReadCube(reader);
                    var specular = ReadCube(reader);
                    result.Add(AssetPath(path, "HDRLoader", ".hdr"), EnvironmentLighting.RestoreFiltered(diffuse, specular, source, samples));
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
        writer.Write(1);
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
            }
            else if (asset is EnvironmentLighting environment)
            {
                writer.Write((byte)2);
                writer.Write(environment.Samples);
                writer.Write(environment.SourceContentSha256);
                WriteCube(writer, environment.DiffuseCube);
                WriteCube(writer, environment.SpecularCube);
            }
            else throw Invalid();
            if (stream.Length > MaximumBytes) throw Invalid();
        }
        var bytes = stream.GetBuffer().AsSpan(0, (int)stream.Length);
        using var file = File.Create(Path.Combine(authorFolder, FileName));
        file.Write(bytes);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static ThreeGltfData ReadModel(BinaryReader reader)
    {
        string json = reader.ReadString();
        var document = json.Length == 0 ? null : RenderSceneDocumentJson.Parse(json);
        var nodes = new ThreeGltfNode[Count(reader, 4096)];
        for (int i = 0; i < nodes.Length; i++)
        {
            string name = reader.ReadString();
            int parent = reader.ReadInt32();
            if (parent < -1 || parent >= i) throw Invalid();
            float R() => reader.ReadSingle();
            nodes[i] = new(name, parent, new(R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R(), R()));
        }
        var placements = new int[Count(reader, 4096)];
        if (placements.Length != (document?.OwnedScene.Instances.Length ?? 0)) throw Invalid();
        for (int i = 0; i < placements.Length; i++)
        {
            int index = reader.ReadInt32();
            if ((uint)index >= (uint)nodes.Length) throw Invalid();
            placements[i] = index;
        }
        var clips = new GLTFAnimationClip[Count(reader, 256)];
        for (int i = 0; i < clips.Length; i++)
        {
            string name = reader.ReadString();
            double duration = reader.ReadDouble();
            if (!double.IsFinite(duration) || duration < 0) throw Invalid();
            clips[i] = new(name, duration);
        }
        var diagnostics = new string[Count(reader, 4096)];
        for (int i = 0; i < diagnostics.Length; i++) diagnostics[i] = reader.ReadString();
        return new(document, nodes, placements, clips, diagnostics);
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
        if (path.Length > 256 || !path.StartsWith("assets/", StringComparison.Ordinal) ||
            path.IndexOfAny([':', '?', '#', '\0', '*', '%', '"', '<', '>', '|']) >= 0 ||
            path.Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')) ||
            !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new RenderContractException("THREE_ASSET_PATH", $"{loader} '{url}': use a game-relative {string.Join("/", extensions)} path under assets/.");
        return path;
    }

    private static RenderContractException Invalid() => new("THREE_ASSET_PACKAGE", "Invalid or oversized cooked Three asset package.");
}

internal sealed record ThreeGltfData(RenderSceneDocument? Document, ThreeGltfNode[] Nodes, int[] PlacementNodes,
    GLTFAnimationClip[] Animations, string[] Diagnostics);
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
