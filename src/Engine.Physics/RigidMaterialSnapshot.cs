using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const int MaximumMaterialSnapshotBytes = MaximumStabilizationSnapshotBytes + MaximumCache * 128 + 4096;
    private static byte[] MaterialFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(MaterialContractId));
    private byte[] SaveMaterials()
    {
        ValidateState(_bodies, _cache, _jointStates); ValidateStabilizationV19Profile();
        // The old decoder checks its global cone. Store all contact cache rows
        // in this outer profile and keep the exact legacy owner cold inside.
        var inner = new RigidDynamicsWorld(this) { _materialProfileEnabled = false, _materialBindings = [], _cache = [] };
        var nested = inner.SaveWithoutMaterials();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("PHYMTL27"u8); writer.Write(27u); writer.Write(MaterialFingerprint);
        writer.Write(_materialBindings.Length); writer.Write(_cache.Length); writer.Write(nested.Length);
        foreach (var binding in _materialBindings)
        {
            writer.Write(binding.ColliderId); var material = binding.Material;
            writer.Write(material.StaticFrictionRaw); writer.Write(material.DynamicFrictionRaw); writer.Write(material.RestitutionRaw);
            writer.Write((uint)material.FrictionCombine); writer.Write((uint)material.RestitutionCombine);
        }
        foreach (var p in _cache)
        {
            writer.Write(p.BodyA); writer.Write(p.BodyB); writer.Write(p.FeatureId);
            Write(writer, p.LocalAnchorA); Write(writer, p.LocalAnchorB); Write(writer, p.Normal);
            writer.Write(p.NormalImpulseRaw); Write(writer, p.TangentImpulse); writer.Write(p.ChildA); writer.Write(p.ChildB);
        }
        writer.Write(nested); writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumMaterialSnapshotBytes) throw new RigidBodyException("MATERIAL_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadMaterials(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 88 || bytes.Length > MaximumMaterialSnapshotBytes) throw new RigidBodyException("MATERIAL_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("MATERIAL_SNAPSHOT_HASH");
        var reader = new DynamicsReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("PHYMTL27"u8) || reader.UInt() != 27 || !reader.Bytes(32).SequenceEqual(MaterialFingerprint))
            throw new RigidBodyException("MATERIAL_SNAPSHOT_FORMAT");
        int count = reader.Count(96), cacheCount = reader.Count(MaximumCache), nestedLength = reader.Count(MaximumStabilizationSnapshotBytes);
        var bindings = new ColliderMaterialBinding[count]; uint previous = 0;
        for (int i = 0; i < count; i++)
        {
            uint id = reader.UInt(); if (id <= previous) throw new RigidBodyException("MATERIAL_SNAPSHOT_ORDER"); previous = id;
            bindings[i] = new(id, new(reader.Raw(), reader.Raw(), reader.Raw(), (PhysicsMaterialCombine)reader.UInt(), (PhysicsMaterialCombine)reader.UInt()));
        }
        var cache = new PersistentContact[cacheCount];
        for (int i = 0; i < cacheCount; i++)
            cache[i] = new(reader.UInt(), reader.UInt(), (ulong)reader.Raw(), reader.Vector(), reader.Vector(), reader.Vector(), reader.Raw(), reader.Vector(), reader.UInt(), reader.UInt());
        var nested = reader.Bytes(nestedLength);
        if (nested.Length >= 8 && nested[..8].SequenceEqual("PHYSCL31"u8)) throw new RigidBodyException("WORLD_SCALE_LEGACY_NESTED");
        if (reader.Remaining != 0 || nested.Length >= 8 && (nested[..8].SequenceEqual("PHYMTL27"u8) || nested[..8].SequenceEqual("PHYJNT28"u8))) throw new RigidBodyException("MATERIAL_SNAPSHOT_NESTED");
        var world = Load(nested);
        if (world._cache.Length != 0 || !world.SaveWithoutMaterials().AsSpan().SequenceEqual(nested)) throw new RigidBodyException("MATERIAL_SNAPSHOT_CANONICAL");
        world._materialProfileEnabled = true; world._materialBindings = world.ValidateMaterialBindings(bindings);
        world.ValidateStabilizationV19Profile(); world.ValidateState(world._bodies, cache, world._jointStates);
        world._cache = cache; world.ValidateActivity(world._bodies, world._sleepStates, world.Tick);
        if (!world.SaveMaterials().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("MATERIAL_SNAPSHOT_CANONICAL");
        return world;
    }
}
