using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Engine.Gameplay;

/// <summary>Versioned authoring data. Runtime ECS/physics binding is explicit; opaque strings in JSON are not node references.</summary>
public sealed class SceneComponent
{
    public const int MaximumPayloadUtf8Bytes = 8192;
    public string TypeId { get; }
    public int Version { get; }
    public string Json { get; }
    public ReadOnlyDictionary<string, string> References { get; }
    internal int OwnedUtf8Bytes { get; }
    public SceneComponent(string typeId, int version, string json, IReadOnlyDictionary<string, string>? references = null)
    {
        SceneGraph.ValidateId(typeId);
        if (version < 1) throw new GameException("SCENE_COMPONENT_VERSION");
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaximumPayloadUtf8Bytes) throw new GameException("SCENE_COMPONENT_BYTES");
        var owned = new Dictionary<string, string>(StringComparer.Ordinal);
        if (references is not null)
            foreach (var pair in references.Take(65))
            {
                SceneGraph.ValidateId(pair.Key); SceneGraph.ValidateId(pair.Value);
                if (!owned.TryAdd(pair.Key, pair.Value)) throw new GameException("SCENE_REFERENCE_DUPLICATE");
                if (owned.Count > 64) throw new GameException("SCENE_REFERENCE_CAPACITY");
            }
        TypeId = typeId; Version = version; Json = AssetCache.CanonicalSettings(json);
        References = new(owned);
        OwnedUtf8Bytes = Encoding.UTF8.GetByteCount(TypeId) + Encoding.UTF8.GetByteCount(Json)
            + owned.Sum(p => Encoding.UTF8.GetByteCount(p.Key) + Encoding.UTF8.GetByteCount(p.Value));
    }
    public static SceneComponent From<T>(string typeId, int version, T value, JsonTypeInfo<T> typeInfo,
        IReadOnlyDictionary<string, string>? references = null)
        => new(typeId, version, JsonSerializer.Serialize(value, typeInfo), references);
    public T Read<T>(JsonTypeInfo<T> typeInfo) => JsonSerializer.Deserialize(Json, typeInfo)
        ?? throw new GameException("SCENE_COMPONENT_VALUE");
    internal SceneComponent Remap(IReadOnlyDictionary<string, string> map)
        => new(TypeId, Version, Json, References.ToDictionary(p => p.Key,
            p => map.TryGetValue(p.Value, out var id) ? id : throw new GameException("PREFAB_EXTERNAL_REFERENCE"), StringComparer.Ordinal));
}
