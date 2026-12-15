using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Immutable relative glTF deltas, in target order and vertex order.</summary>
public sealed class GltfMorphTargets
{
    public const int DefaultMaximumTargets = RenderGpuMorph.DefaultMaximumTargets;
    public const int BudgetedMaximumTargets = RenderGpuMorph.BudgetedMaximumTargets;

    public ReadOnlyCollection<string> Names { get; }
    public ReadOnlyCollection<float> MeshWeights { get; }
    /// <summary>Three vectors per vertex per target: position, normal, tangent.</summary>
    public IReadOnlyList<Vector4> Deltas => Binding.Deltas;
    public IReadOnlyDictionary<string, int> Dictionary { get; }
    internal RenderGpuMorph Binding { get; }

    internal GltfMorphTargets(string[] names, float[] weights, Vector4[] deltas, int vertices, RenderBudgetPolicy? budget)
    {
        Names = Array.AsReadOnly(names);
        MeshWeights = Array.AsReadOnly(weights);
        Dictionary = new ReadOnlyDictionary<string, int>(names.Select((name, index) => (name, index))
            .ToDictionary(item => item.name, item => item.index, StringComparer.Ordinal));
        Binding = new RenderGpuMorph(vertices, deltas, weights, budget);
    }
}

internal sealed partial class GltfReader
{
    private RenderBudgetPolicy? morphBudget;
    private long morphBytes;

    private GltfMorphTargets? ReadMorphTargets(JsonElement mesh, JsonElement primitive, int vertices,
        bool hasNormals, bool hasTangents, string path)
    {
        int limit = morphBudget is null ? GltfMorphTargets.DefaultMaximumTargets : Capacity(GltfMorphTargets.BudgetedMaximumTargets, vertices * 48L);
        if (primitive.TryGetProperty("targets", out var declaration) &&
            (declaration.ValueKind != JsonValueKind.Array || declaration.GetArrayLength() > limit))
            Fail("GLTF_MORPH_TARGET_COUNT", path, $"At most {limit} targets are allowed.");
        var targets = Array(primitive, "targets", limit);
        if (targets.Length == 0)
        {
            if (primitive.TryGetProperty("targets", out _) || mesh.TryGetProperty("weights", out _))
                Fail("GLTF_MORPH_TARGET_COUNT", path);
            return null;
        }
        if (!hasNormals) Fail("GLTF_MORPH_BASE_NORMAL_REQUIRED", path);
        long bytes = checked(vertices * 48L * targets.Length + 4L * ((targets.Length + 3) & ~3));
        CookedBudget(bytes);
        morphBytes += bytes;
        try { (morphBudget ?? RenderBudgetPolicy.Compatibility).ValidateInput(morphBytes); }
        catch (RenderContractException error) { throw new AssetImportException(error.Code, path, error.Message); }

        var names = Enumerable.Range(0, targets.Length)
            .Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (mesh.TryGetProperty("extras", out var extras) && extras.ValueKind == JsonValueKind.Object &&
            extras.TryGetProperty("targetNames", out var targetNames))
        {
            if (targetNames.ValueKind != JsonValueKind.Array || targetNames.GetArrayLength() != targets.Length)
                Fail("GLTF_MORPH_TARGET_NAMES", path);
            names = targetNames.EnumerateArray().Select(value => value.GetString() ?? "").ToArray();
            if (names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                Fail("GLTF_MORPH_TARGET_NAMES", path);
        }
        var weights = ReadMorphWeights(mesh, new float[targets.Length], path);
        var deltas = new Vector4[checked(vertices * 3 * targets.Length)];
        for (int target = 0; target < targets.Length; target++)
        {
            var attributes = targets[target];
            if (!attributes.EnumerateObject().Any()) Fail("GLTF_MORPH_TARGET_EMPTY", path);
            foreach (var attribute in attributes.EnumerateObject())
            {
                int channel = attribute.Name switch
                {
                    "POSITION" => 0,
                    "NORMAL" => 1,
                    "TANGENT" when hasTangents => 2,
                    _ => throw new AssetImportException("GLTF_MORPH_ATTRIBUTE", path + "." + attribute.Name)
                };
                var data = Accessor(attribute.Value.GetInt32(), 3, vertices);
                if (data.Count != vertices || data.ComponentType != 5126 || data.Normalized)
                    Fail("GLTF_MORPH_ACCESSOR", path + "." + attribute.Name);
                for (int vertex = 0; vertex < vertices; vertex++)
                    deltas[(target * vertices + vertex) * 3 + channel] = new(
                        (float)data.Values[vertex * 3], (float)data.Values[vertex * 3 + 1],
                        (float)data.Values[vertex * 3 + 2], 0);
            }
        }
        return new(names, weights.ToArray(), deltas, vertices, morphBudget);
    }

    private static IReadOnlyList<float> ReadMorphWeights(JsonElement element, IReadOnlyList<float> fallback, string path)
    {
        if (!element.TryGetProperty("weights", out var weights)) return fallback;
        if (fallback.Count == 0 || weights.ValueKind != JsonValueKind.Array || weights.GetArrayLength() != fallback.Count)
            Fail("GLTF_MORPH_WEIGHTS", path);
        var values = weights.EnumerateArray().Select(value => value.GetSingle()).ToArray();
        if (values.Any(value => !float.IsFinite(value))) Fail("GLTF_MORPH_WEIGHTS", path);
        return System.Array.AsReadOnly(values);
    }

    private static IReadOnlyList<float> NodeMorphWeights(JsonElement node, int[][] meshes,
        GltfPrimitiveAsset[] primitives, string path)
    {
        var fallback = node.TryGetProperty("mesh", out _)
            ? primitives[meshes[Integer(node, "mesh", 0, meshes.Length - 1)][0]].MorphTargets?.MeshWeights
            : null;
        return ReadMorphWeights(node, (IReadOnlyList<float>?)fallback ?? System.Array.Empty<float>(), path);
    }
}

