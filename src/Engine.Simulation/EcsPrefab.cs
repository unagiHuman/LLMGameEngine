using System.Collections.ObjectModel;
using System.Security.Cryptography;
using Engine.Contracts;

namespace Engine.Simulation;

/// <summary>Immutable entity template bound to an existing ECS registry, without a second Component runtime.</summary>
public sealed class EcsPrefab
{
    public const int MaximumEntities = 256;
    internal readonly EcsEntityDefinition[] Definitions;
    public string RegistryFingerprint { get; }
    public EcsEntityDefinition[] Entities => Definitions.ToArray();
    internal EcsPrefab(string registryFingerprint, EcsEntityDefinition[] definitions)
    {
        RegistryFingerprint = registryFingerprint; Definitions = definitions.OrderBy(e => e.Id).ToArray();
        if (Definitions.Length is < 1 or > MaximumEntities || Definitions.Select(e => e.Id).Distinct().Count() != Definitions.Length)
            throw new EcsException("ECS_PREFAB_ENTITIES");
        var ids = Definitions.Select(e => e.Id).ToHashSet();
        foreach (var entity in Definitions)
            foreach (var component in entity.ComponentSpan)
                foreach (var field in component.FieldSpan)
                    if (field.Value.Reference is { } target && !ids.Contains(target)) throw new EcsException("ECS_PREFAB_EXTERNAL_REFERENCE");
    }
    public byte[] Save() => EcsWorld.SavePrefab(this);
    public static EcsPrefab Load(ReadOnlySpan<byte> bytes) => EcsWorld.LoadPrefab(bytes);
}

public sealed partial class EcsWorld
{
    /// <summary>Validate a reusable template with arbitrary components from this registry. References are template-local.</summary>
    public EcsPrefab DefinePrefab(IEnumerable<EcsEntityDefinition> entities)
    {
        Outside(); ArgumentNullException.ThrowIfNull(entities); _executing = true;
        try
        {
            var definitions = entities.Take(EcsPrefab.MaximumEntities + 1).ToArray();
            if (definitions.Any(e => e is null)) throw new EcsException("ECS_PREFAB_ENTITIES");
            foreach (var entity in definitions) ValidateDefinition(entity);
            var result = new EcsPrefab(RegistryFingerprint, definitions);
            _ = result.Save(); // Refuse an oversized reusable asset before returning it.
            return result;
        }
        finally { _executing = false; }
    }
    public EcsPrefab CapturePrefab(IEnumerable<EntityId> entities)
    {
        // DefinePrefab owns the enumeration guard and resolves each accepted entity on that boundary.
        ArgumentNullException.ThrowIfNull(entities);
        return DefinePrefab(Capture());
        IEnumerable<EcsEntityDefinition> Capture()
        {
            foreach (var id in entities)
            {
                var state = CaptureEntity(_state, Handle(_state, id).Index);
                yield return new(state.Id, state.Name, state.Components);
            }
        }
    }
    /// <summary>Atomically creates a complete instance and remaps self/forward/cyclic entity references.
    /// Unlike CreateEntities, the whole template is one lifetime boundary. Existing creation semantics are unchanged.</summary>
    public ReadOnlyDictionary<EntityId, EcsEntityHandle> InstantiatePrefab(EcsPrefab prefab, IReadOnlyDictionary<EntityId, EntityId> identityMap)
    {
        Outside(); ArgumentNullException.ThrowIfNull(prefab); ArgumentNullException.ThrowIfNull(identityMap); _executing = true;
        try
        {
            if (prefab.RegistryFingerprint != RegistryFingerprint) throw new EcsException("ECS_PREFAB_REGISTRY");
            var pairs = identityMap.Take(EcsPrefab.MaximumEntities + 1).ToArray();
            if (pairs.Length != prefab.Definitions.Length || pairs.Any(p => !p.Key.IsValid || !p.Value.IsValid)
                || pairs.Select(p => p.Key).Distinct().Count() != pairs.Length || pairs.Select(p => p.Value).Distinct().Count() != pairs.Length)
                throw new EcsException("ECS_PREFAB_IDENTITY_MAP");
            var map = pairs.ToDictionary(p => p.Key, p => p.Value);
            if (prefab.Definitions.Any(e => !map.ContainsKey(e.Id))) throw new EcsException("ECS_PREFAB_IDENTITY_MAP");
            var candidate = _state.Copy(); var handles = new Dictionary<EntityId, EcsEntityHandle>();
            foreach (var entity in prefab.Definitions)
            {
                var components = entity.ComponentSpan.ToArray().Select(component => new EcsComponent(component.ComponentId,
                    component.FieldSpan.ToArray().Select(field => field.Value.Reference is { } reference
                        ? field with { Value = EcsValue.FromEntity(map[reference]) } : field)));
                handles.Add(entity.Id, Create(candidate, new(map[entity.Id], entity.Name, components)));
            }
            Publish(candidate); return new(handles);
        }
        finally { _executing = false; }
    }

    // Reuse the existing bounded entity/value codec; this asset has separate magic, schema and hash.
    internal static byte[] SavePrefab(EcsPrefab prefab)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, EcsValidation.Utf8, true);
        writer.Write("ECSPRF01"u8); writer.Write(1u); writer.Write(Convert.FromHexString(prefab.RegistryFingerprint));
        writer.Write(prefab.Definitions.Length);
        foreach (var entity in prefab.Definitions)
        {
            WriteEntity(writer, entity);
            if (stream.Length + 32 > MaximumSnapshotBytes) throw new EcsException("ECS_PREFAB_SIZE");
        }
        writer.Flush(); var payload = stream.ToArray(); return [..payload, ..SHA256.HashData(payload)];
    }
    internal static EcsPrefab LoadPrefab(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 80 or > MaximumSnapshotBytes) throw new EcsException("ECS_PREFAB_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("ECS_PREFAB_HASH");
        var reader = new Reader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("ECSPRF01"u8) || reader.UInt() != 1) throw new EcsException("ECS_PREFAB_FORMAT");
        string fingerprint = Convert.ToHexStringLower(reader.Bytes(32));
        int count = reader.Count(EcsPrefab.MaximumEntities); var definitions = new EcsEntityDefinition[count];
        for (int i = 0; i < count; i++) definitions[i] = ReadEntity(ref reader);
        if (reader.Remaining != 0) throw new EcsException("ECS_PREFAB_FORMAT");
        return new(fingerprint, definitions);
    }
}
