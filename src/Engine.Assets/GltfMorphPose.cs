using System.Globalization;
using System.Text.Json;
using Engine.Gameplay;

namespace Engine.Assets;

internal static class GltfMorphPose
{
    private const string TypeId = "gltf.morphWeights";

    internal static IReadOnlyList<float> Read(SceneNode node, IReadOnlyList<float> defaults)
    {
        var component = node.Components.SingleOrDefault(value => value.TypeId == TypeId);
        if (component is null) return defaults;
        using var json = JsonDocument.Parse(component.Json);
        var root = json.RootElement;
        if (component.Version != 1 || root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != defaults.Count)
            throw new AssetImportException("GLTF_MORPH_WEIGHTS", node.Id);
        var weights = new float[defaults.Count];
        int i = 0;
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String ||
                !float.TryParse(item.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                !float.IsFinite(value))
                throw new AssetImportException("GLTF_MORPH_WEIGHTS", node.Id);
            weights[i++] = value;
        }
        return Array.AsReadOnly(weights);
    }

    internal static SceneComponent Component(ReadOnlySpan<float> weights, string node)
    {
        var json = new string[weights.Length];
        for (int i = 0; i < weights.Length; i++)
        {
            if (!float.IsFinite(weights[i])) throw new AssetImportException("GLTF_MORPH_WEIGHTS", node);
            // SceneComponent canonicalizes JSON numbers as decimal. Preserve the full finite float domain.
            json[i] = "\"" + weights[i].ToString("R", CultureInfo.InvariantCulture) + "\"";
        }
        return new(TypeId, 1, "[" + string.Join(",", json) + "]");
    }

    internal static SceneComponent[] Components(SceneNode node, IReadOnlyDictionary<string, float[]> weights) =>
        weights.TryGetValue(node.Id, out var values)
            ? [.. node.Components.Where(component => component.TypeId != TypeId), Component(values, node.Id)]
            : node.Components.ToArray();

    internal static void Lerp(IReadOnlyList<float> first, IReadOnlyList<float> second, float weight, float[] result)
    {
        for (int i = 0; i < result.Length; i++)
            result[i] = float.Lerp(first[i], second[i], weight);
    }
}

