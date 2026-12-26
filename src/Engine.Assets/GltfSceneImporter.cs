using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

public sealed record GltfImportOptions(int? SceneIndex = null, bool IncludeSkinsAndAnimations = false)
{
    /// <summary>Opt into larger CPU skin palettes and a second set of glTF joint weights.</summary>
    public RenderBudgetPolicy? SkinDeviceBudget { get; init; }
    internal RenderBudgetPolicy? SourceBudget { get; init; }
    /// <summary>Opt into more than eight morph targets per primitive.</summary>
    public RenderBudgetPolicy? MorphDeviceBudget { get; init; }
}

public static class GltfSceneImporter
{
    public static GltfSceneAsset ImportFile(string path, GltfImportOptions? options = null, IAssetImageDecoder? imageDecoder = null)
    {
        string absolute = Path.GetFullPath(path), directory = Path.GetDirectoryName(absolute)!;
        return Import(AssetInput.ReadFile(absolute), uri => AssetInput.RelativeFile(directory, uri), options, imageDecoder);
    }
    /// <summary>Import GLB2 or glTF2 JSON. A resolver supplies only explicitly named external resources.</summary>
    public static GltfSceneAsset Import(ReadOnlySpan<byte> source, Func<string, byte[]>? resolve = null,
        GltfImportOptions? options = null, IAssetImageDecoder? imageDecoder = null)
    {
        long limit = options?.SourceBudget?.InputBytes ?? AssetInput.MaximumSourceBytes;
        if (source.Length < 2 || source.Length > limit) throw new AssetImportException("GLTF_SOURCE_BUDGET", "$");
        var owned = source.ToArray();
        try
        {
            var (json, binary) = Split(owned); using var document = AssetInput.Json(json, (int)Math.Min(limit, System.Array.MaxLength));
            var reader = new GltfReader(document.RootElement, binary, owned.Length, resolve, imageDecoder, limit);
            return reader.Read(AssetInput.Hash(owned), options ?? new());
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new AssetImportException("GLTF_SCHEMA", "$", error.Message); }
        catch (GameException error) { throw new AssetImportException("GLTF_HIERARCHY", "nodes", error.Code); }
    }
    private static (ReadOnlyMemory<byte> Json, byte[]? Binary) Split(byte[] source)
    {
        if (source.Length < 4 || !source.AsSpan(0, 4).SequenceEqual("glTF"u8)) return (source, null);
        if (source.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(4)) != 2
            || BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(8)) != source.Length) throw new AssetImportException("GLB_HEADER", "$");
        ReadOnlyMemory<byte> json = default; byte[]? binary = null; int offset = 12, ordinal = 0;
        while (offset < source.Length)
        {
            if (source.Length - offset < 8) throw new AssetImportException("GLB_CHUNK", "$");
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(offset)), type = BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(offset + 4));
            offset += 8;
            if (length % 4 != 0 || length > source.Length - offset) throw new AssetImportException("GLB_CHUNK", "$");
            if (ordinal == 0 && type != 0x4e4f534a) throw new AssetImportException("GLB_JSON_FIRST", "$");
            if (type == 0x4e4f534a)
            {
                if (!json.IsEmpty) throw new AssetImportException("GLB_CHUNK_DUPLICATE", "JSON");
                json = source.AsMemory(offset, (int)length);
            }
            else if (type == 0x004e4942)
            {
                if (binary is not null || ordinal != 1) throw new AssetImportException("GLB_CHUNK_DUPLICATE", "BIN");
                binary = source.AsSpan(offset, (int)length).ToArray();
            }
            // Unknown future chunks are skipped, as required by the GLB2 container contract.
            offset += (int)length; ordinal++;
        }
        return (json, binary);
    }
}

internal sealed partial class GltfReader(JsonElement root, byte[]? binary, int sourceBytes,
    Func<string, byte[]>? resolver, IAssetImageDecoder? imageDecoder, long sourceLimit)
{
    private long inputBytes = sourceBytes;
    private long cookedBytes;
    private readonly Dictionary<string, byte[]> resources = new(StringComparer.Ordinal);
    private readonly List<AssetDependency> dependencies = [];
    private readonly List<GltfImportDiagnostic> diagnostics = [];
    // Buffers with the same source share its bytes; only the first bufferLengths[i] belong to buffer i.
    private byte[][] buffers = [];
    private int[] bufferLengths = [];
    private JsonElement[] views = [], accessors = [];
    private GltfTextureAsset[] textures = [];
    private bool includeAnimation;
    private RenderBudgetPolicy? skinBudget;
    private long skinBytes;
    private RenderBudgetPolicy? sourceBudget;
    private int Capacity(int legacy, long bytes) => sourceBudget is null ? legacy :
        (int)Math.Min(System.Array.MaxLength, sourceLimit / bytes);
    private SceneGraph NewGraph() => sourceBudget is null ? new() : new(sourceLimit);

    internal GltfSceneAsset Read(string hash, GltfImportOptions options)
    {
        var asset = root.GetProperty("asset");
        if (Text(asset, "version") != "2.0" || asset.TryGetProperty("minVersion", out var min) && min.GetString() != "2.0")
            Fail("GLTF_VERSION", "asset");
        if (root.TryGetProperty("extensionsRequired", out var required))
        {
            foreach (var extension in required.EnumerateArray())
            {
                string? name = extension.GetString();
                if (name == BasisTextureExtension)
                    Fail("GLTF_TEXTURE_BASISU_TRANSCODER_REQUIRED", "extensionsRequired", "KHR_texture_basisu is required and cannot use an optional PNG or JPEG fallback.");
                if (name is not (TextureTransformExtension or EmissiveStrengthExtension or UnlitExtension or IorExtension or SpecularExtension or ClearcoatExtension or TransmissionExtension or VolumeExtension or SheenExtension or AnisotropyExtension or IridescenceExtension))
                    Fail("GLTF_EXTENSION_REQUIRED", "extensionsRequired", $"Unsupported required extension '{name}'. Supported: {TextureTransformExtension}, {EmissiveStrengthExtension}, {UnlitExtension}, {IorExtension}, {SpecularExtension}, {ClearcoatExtension}, {TransmissionExtension}, {VolumeExtension}, {SheenExtension}, {AnisotropyExtension}, {IridescenceExtension}.");
            }
        }
        includeAnimation = options.IncludeSkinsAndAnimations;
        sourceBudget = options.SourceBudget;
        skinBudget = options.SkinDeviceBudget;
        morphBudget = options.MorphDeviceBudget;
        if (!includeAnimation && (Array(root, "skins", 256).Length != 0 || Array(root, "animations", 256).Length != 0))
            Fail("GLTF_ANIMATION_UNSUPPORTED", "$", "Rig/clip import is the G5 stage; animated content cannot silently become static.");
        ReadBuffers(); views = Array(root, "bufferViews", Capacity(4096, 16)); accessors = Array(root, "accessors", Capacity(4096, 16));
        for (int i = 0; i < views.Length; i++) _ = View(i);
        textures = ReadTextures(); var materials = ReadMaterials();
        var (primitives, meshPrimitives) = ReadMeshes(ref materials);
        var (graph, placements, selected) = ReadHierarchy(meshPrimitives, primitives, options);
        var skins = includeAnimation ? ReadSkins(graph, placements, primitives) : [];
        var clips = includeAnimation ? ReadAnimations(meshPrimitives, primitives) : [];
        return new(hash, selected, graph, dependencies.ToArray(), primitives, materials, textures, placements, skins, clips, skinBudget, diagnostics.ToArray(), morphBudget, sourceBudget?.InputBytes);
    }
    private void ReadBuffers()
    {
        var declarations = Array(root, "buffers", Capacity(256, 16)); buffers = new byte[declarations.Length][]; bufferLengths = new int[declarations.Length];
        for (int i = 0; i < declarations.Length; i++)
        {
            int size = Integer(declarations[i], "byteLength", 1, (int)Math.Min(sourceLimit, System.Array.MaxLength));
            if (declarations[i].TryGetProperty("uri", out var uri))
            {
                byte[] data = Resource(uri.GetString()!);
                if (data.Length < size) Fail("GLTF_BUFFER_LENGTH", $"buffers[{i}]");
                buffers[i] = data;
            }
            else
            {
                if (i != 0 || binary is null || binary.Length < size || binary.Length - size > 3) Fail("GLTF_BINARY_BUFFER", $"buffers[{i}]");
                buffers[i] = binary!;
            }
            bufferLengths[i] = size;
        }
    }
    private byte[] Resource(string uri)
    {
        if (resources.TryGetValue(uri, out var cached)) return cached;
        byte[] data;
        if (uri.StartsWith("data:", StringComparison.Ordinal))
        {
            int comma = uri.IndexOf(',');
            if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.Ordinal)) throw new AssetImportException("ASSET_DATA_URI", uri[..Math.Min(uri.Length, 80)]);
            data = Convert.FromBase64String(uri[(comma + 1)..]);
        }
        else
        {
            if (resolver is null) throw new AssetImportException("ASSET_RESOLVER_MISSING", uri);
            var resolved = resolver(uri) ?? throw new AssetImportException("ASSET_RESOURCE_MISSING", uri);
            if (inputBytes + resolved.Length > sourceLimit) Fail("ASSET_SOURCE_BUDGET", uri);
            data = resolved.ToArray();
            dependencies.Add(new(uri, AssetInput.Hash(data), data.Length));
        }
        inputBytes += data.Length;
        if (inputBytes > sourceLimit) Fail("ASSET_SOURCE_BUDGET", "resources");
        resources.Add(uri, data); return data;
    }
    private (byte[] Buffer, int Offset, int Length, int Stride) View(int index)
    {
        if (index < 0 || index >= views.Length) throw new AssetImportException("GLTF_VIEW_INDEX", "bufferViews");
        var view = views[index]; int buffer = Integer(view, "buffer", 0, buffers.Length - 1), offset = OptionalInt(view, "byteOffset", 0);
        int length = Integer(view, "byteLength", 1, (int)Math.Min(sourceLimit, System.Array.MaxLength)), stride = OptionalInt(view, "byteStride", 0);
        if (offset < 0 || (long)offset + length > bufferLengths[buffer] || stride != 0 && (stride < 4 || stride > 252 || stride % 4 != 0)) Fail("GLTF_VIEW_BOUNDS", $"bufferViews[{index}]");
        return (buffers[buffer], offset, length, stride);
    }
    private static JsonElement[] Array(JsonElement element, string name, int maximum)
    {
        if (!element.TryGetProperty(name, out var array)) return [];
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > maximum) throw new AssetImportException("GLTF_ARRAY_BOUNDS", name);
        return array.EnumerateArray().ToArray();
    }
    private static string Text(JsonElement element, string name, string? fallback = null)
        => element.TryGetProperty(name, out var value) ? value.GetString() ?? throw new AssetImportException("GLTF_STRING", name)
            : fallback ?? throw new AssetImportException("GLTF_PROPERTY_MISSING", name);
    private static int Integer(JsonElement element, string name, int low, int high)
    {
        int value = element.GetProperty(name).GetInt32();
        if (value < low || value > high) throw new AssetImportException("GLTF_INTEGER_BOUNDS", name);
        return value;
    }
    private static int OptionalInt(JsonElement element, string name, int fallback) => element.TryGetProperty(name, out var value) ? value.GetInt32() : fallback;
    private static float Number(JsonElement element, string name, float fallback)
    {
        float value = element.TryGetProperty(name, out var json) ? json.GetSingle() : fallback;
        if (!float.IsFinite(value)) throw new AssetImportException("GLTF_NONFINITE", name);
        return value;
    }
    private static float[] Vector(JsonElement element, string name, int count, float[] fallback)
    {
        if (!element.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count) throw new AssetImportException("GLTF_VECTOR", name);
        var result = value.EnumerateArray().Select(v => v.GetSingle()).ToArray();
        if (result.Any(v => !float.IsFinite(v))) throw new AssetImportException("GLTF_NONFINITE", name);
        return result;
    }
    private static void Fail(string code, string path, string detail = "") => throw new AssetImportException(code, path, detail);
    private void CookedBudget(long bytes)
    {
        cookedBytes += bytes;
        if (cookedBytes > sourceLimit)
            Fail("GLTF_COOKED_BUDGET", "$", $"Decoded images and geometry need {cookedBytes} bytes, input limit {sourceLimit} bytes.");
    }

    private void SkinBudget(long bytes, string path)
    {
        if (skinBudget is null) return;
        skinBytes += bytes;
        try { skinBudget.ValidateInput(skinBytes); }
        catch (RenderContractException error) { throw new AssetImportException(error.Code, path, error.Message); }
    }
}
