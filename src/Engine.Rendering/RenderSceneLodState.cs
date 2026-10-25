using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Rendering;

/// <summary>Caller-owned, single-threaded LOD history. A failed Apply or Restore retains the accepted state.</summary>
public sealed class RenderSceneLodState
{
    private sealed record Entry(uint ObjectId, string? Incarnation, string Definition, int Level);
    private Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public int Count => entries.Count;
    public void Clear() => entries.Clear();

    public ForwardScene Apply(ForwardScene scene, IEnumerable<RenderSceneLodGroup> groups)
    {
        var owned = Validate(scene, groups);
        var next = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var instances = scene.Instances.ToArray();
        var indices = scene.Meshes.Select((m, i) => (m.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        foreach (var group in owned)
        {
            int index = Array.FindIndex(instances, i => i.SourceEntityId == group.InstanceId);
            var instance = instances[index];
            bool retained = entries.TryGetValue(group.InstanceId, out var previous)
                && previous.ObjectId == instance.ObjectId && previous.Incarnation == instance.MotionIdentity && previous.Definition == group.Definition;
            int level = retained ? group.SelectLevel(scene.Camera.Eye, instance.World, previous!.Level) : group.SelectLevel(scene.Camera.Eye, instance.World);
            next.Add(group.InstanceId, new(instance.ObjectId, instance.MotionIdentity, group.Definition, level));
            instances[index] = instance with { MeshIndex = indices[group.Mesh(level)] };
        }
        var candidate = scene with { Instances = instances }; candidate.Validate();
        entries = next; // Removed groups are pruned, reused instances and changed definitions start statelessly.
        return candidate;
    }

    /// <summary>Deterministic versioned bytes, sorted by instance ID. Contains no process-specific incarnation.</summary>
    public byte[] Save()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Utf8, true))
        {
            writer.Write("LODSTA01"u8); writer.Write(entries.Count);
            foreach (var pair in entries.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                byte[] name = Utf8.GetBytes(pair.Key); writer.Write(name.Length); writer.Write(name);
                writer.Write(pair.Value.ObjectId); writer.Write(pair.Value.Level); writer.Write(Convert.FromHexString(pair.Value.Definition));
            }
        }
        byte[] body = stream.ToArray(); stream.Write(SHA256.HashData(body)); return stream.ToArray();
    }

    /// <summary>Explicitly rebinds saved semantic IDs to a validated current scene. The complete group set must match.</summary>
    public void Restore(ReadOnlySpan<byte> bytes, ForwardScene scene, IEnumerable<RenderSceneLodGroup> groups)
    {
        var owned = Validate(scene, groups);
        if (bytes.Length is < 44 or > 68 * 1024 * 1024 || !bytes[..8].SequenceEqual("LODSTA01"u8)
            || !SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw InvalidSave();
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]);
        if (count != owned.Length) throw InvalidSave();
        var declarations = owned.ToDictionary(g => g.InstanceId, StringComparer.Ordinal);
        var next = new Dictionary<string, Entry>(StringComparer.Ordinal); int position = 12;
        for (int i = 0; i < count; i++)
        {
            if (position > bytes.Length - 36) throw InvalidSave();
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes[position..]); position += 4;
            if (length is < 1 or > 16384 || position > bytes.Length - 32 - 40 - length) throw InvalidSave();
            string name;
            try { name = Utf8.GetString(bytes.Slice(position, length)); } catch (DecoderFallbackException) { throw InvalidSave(); }
            position += length;
            uint objectId = BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]); position += 4;
            int level = BinaryPrimitives.ReadInt32LittleEndian(bytes[position..]); position += 4;
            string definition = Convert.ToHexStringLower(bytes.Slice(position, 32)); position += 32;
            if (!declarations.TryGetValue(name, out var group) || definition != group.Definition || (uint)level >= group.MeshIds.Length) throw InvalidSave();
            var instance = scene.Instances.Single(item => item.SourceEntityId == name);
            if (objectId != instance.ObjectId || !next.TryAdd(name, new(objectId, instance.MotionIdentity, definition, level))) throw InvalidSave();
        }
        if (position != bytes.Length - 32) throw InvalidSave();
        entries = next;
    }

    private static RenderContractException InvalidSave() => new("SCENE_LOD_SAVE");
    internal static RenderSceneLodGroup[] Validate(ForwardScene scene, IEnumerable<RenderSceneLodGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(groups); scene.Validate();
        var owned = groups.Take(4097).ToArray();
        if (owned.Length > 4096 || owned.Any(g => g is null) || owned.Select(g => g.InstanceId).Distinct(StringComparer.Ordinal).Count() != owned.Length)
            throw new RenderContractException("SCENE_LOD_GROUPS");
        var meshIds = scene.Meshes.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var group in owned)
            if (scene.Instances.Count(i => i.SourceEntityId == group.InstanceId) != 1 || group.MeshIds.Any(id => !meshIds.Contains(id)))
                throw new RenderContractException("SCENE_LOD_REFERENCE");
        return owned;
    }
}
