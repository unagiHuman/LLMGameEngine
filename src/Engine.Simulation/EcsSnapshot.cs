using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Contracts;

namespace Engine.Simulation;

public sealed partial class EcsWorld
{
    private const int MaximumRegistryBytes = 1024 * 1024;
    // Only this exact accepted Storage owns the receipt. Canonical bytes stay private;
    // all public saves remain independent caller-owned arrays.
    private Storage? _snapshotStorage;
    private byte[]? _acceptedSnapshot;
    private int _acceptedSnapshotLength;
    public byte[] Save() { Outside(); return (byte[])AcceptedSnapshot().Clone(); }
    private byte[] AcceptedSnapshot()
    {
        if (ReferenceEquals(_snapshotStorage, _state) && _acceptedSnapshot is { } accepted) return accepted;
        int length = SnapshotLengthAcceptedForOwner();
        var snapshot = SaveStorage(_state);
        if (snapshot.Length != length) throw new EcsException("ECS_SNAPSHOT_SIZE");
        AcceptSnapshot(_state, snapshot); return snapshot;
    }
    private void AcceptSnapshot(Storage storage, byte[] snapshot)
    { _state = storage; _snapshotStorage = storage; _acceptedSnapshot = snapshot; _acceptedSnapshotLength = snapshot.Length; }
    private void AcceptStorage(Storage storage, int snapshotLength)
    { _state = storage; _snapshotStorage = storage; _acceptedSnapshot = null; _acceptedSnapshotLength = snapshotLength; }
    private byte[] SaveStorage(Storage storage)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, EcsValidation.Utf8, true);
        if (_scaleProfile is { } profile)
        {
            writer.Write("ECSWRL02"u8); writer.Write(2u); writer.Write(_fingerprint);
            writer.Write((uint)profile); writer.Write(EntityCapacity); writer.Write(PendingCapacity); writer.Write(SnapshotByteCapacity);
            writer.Write(_scaleFingerprint!);
        }
        else { writer.Write("ECSWRL01"u8); writer.Write(1u); writer.Write(_fingerprint); }
        writer.Write(_registryBytes.Length);
        writer.Write(storage.Tick); writer.Write(storage.Seed); writer.Write(storage.RngState); writer.Write(storage.RngCursor);
        writer.Write(storage.Generations.Count); writer.Write(storage.Pending.Count); writer.Write(_registryBytes);
        for (int index = 0; index < storage.Generations.Count; index++)
        {
            writer.Write(storage.Generations[index]); bool alive = storage.Identities.ContainsKey(index); writer.Write(alive ? (byte)1 : (byte)0);
            if (alive)
            {
                var entity = CaptureEntity(storage, index); WriteEntity(writer, new(entity.Id, entity.Name, entity.Components));
            }
        }
        writer.Write(storage.Free.Count); foreach (int index in storage.Free) writer.Write(index);
        foreach (var command in storage.Pending)
        {
            writer.Write((uint)command.Kind);
            if (command.Kind == EcsCommandKind.Create) WriteEntity(writer, command.Entity!);
            else
            {
                writer.Write(command.Handle.Index); writer.Write(command.Handle.Generation);
                if (command.Kind is EcsCommandKind.Add or EcsCommandKind.Set) WriteComponent(writer, command.Component!);
                else if (command.Kind == EcsCommandKind.Remove) WriteId(writer, command.ComponentId.ToString());
            }
        }
        writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > SnapshotByteCapacity) throw new EcsException("ECS_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static EcsWorld Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static EcsWorld Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 124 || bytes.Length > GetScaleLimits(EcsScaleProfile.Test8192).SnapshotByteCapacity)
            throw new EcsException("ECS_SNAPSHOT_SIZE");
        bool scaleFormat = bytes[..8].SequenceEqual("ECSWRL02"u8);
        // Preserve the original codec's size rejection before hash validation. Only
        // the explicit new magic can enter a larger bounded decoder.
        if (scaleFormat ? bytes.Length < 124 + ScaleSnapshotHeaderBytes : bytes.Length > MaximumSnapshotBytes)
            throw new EcsException("ECS_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("ECS_SNAPSHOT_HASH");
        var reader = new Reader(bytes[..^32]);
        var magic = reader.Bytes(8); uint version = reader.UInt();
        if (scaleFormat ? !magic.SequenceEqual("ECSWRL02"u8) || version != 2
            : !magic.SequenceEqual("ECSWRL01"u8) || version != 1) throw new EcsException("ECS_SNAPSHOT_FORMAT");
        var fingerprint = reader.Bytes(32).ToArray();
        EcsScaleProfile? scaleProfile = null; var limits = GetScaleLimits(null);
        if (scaleFormat)
        {
            scaleProfile = (EcsScaleProfile)reader.UInt(); limits = GetScaleLimits(scaleProfile);
            if (reader.UInt() != (uint)limits.EntityCapacity || reader.UInt() != (uint)limits.PendingCapacity
                || reader.UInt() != (uint)limits.SnapshotByteCapacity) throw new EcsException("ECS_SCALE_LIMITS");
            var scaleFingerprint = reader.Bytes(32);
            if (bytes.Length > limits.SnapshotByteCapacity) throw new EcsException("ECS_SNAPSHOT_SIZE");
            if (!ComputeScaleFingerprint(scaleProfile.Value, limits, fingerprint).AsSpan().SequenceEqual(scaleFingerprint))
                throw new EcsException("ECS_SCALE_FINGERPRINT");
        }
        int registryLength = reader.Count(MaximumRegistryBytes);
        long tick = reader.Long(); ulong seed = reader.ULong(), rng = reader.ULong(), cursor = reader.ULong();
        int slots = reader.Count(limits.EntityCapacity), pending = reader.Count(limits.PendingCapacity);
        var registry = reader.Bytes(registryLength);
        if (!SHA256.HashData(registry).AsSpan().SequenceEqual(fingerprint)) throw new EcsException("ECS_REGISTRY_HASH");
        var registryReader = new Reader(registry); var schemas = ReadSchemas(ref registryReader); var systems = ReadSystems(ref registryReader);
        if (registryReader.Remaining != 0) throw new EcsException("ECS_REGISTRY_LENGTH");
        var world = new EcsWorld(schemas, systems, seed, scaleProfile);
        if (!world._registryBytes.AsSpan().SequenceEqual(registry)) throw new EcsException("ECS_REGISTRY_CANONICAL");
        var storage = new Storage(seed) { Tick = tick, RngState = rng, RngCursor = cursor };
        for (int index = 0; index < slots; index++)
        {
            storage.Generations.Add(reader.UInt());
            if (reader.Flag())
            {
                var entity = ReadEntity(ref reader); world.ValidateDefinition(entity);
                if (!storage.ById.TryAdd(entity.Id, index)) throw new EcsException("ECS_ENTITY_DUPLICATE");
                storage.Identities.Add(index, new(entity.Id, entity.Name));
                foreach (var component in entity.ComponentSpan) world.SetValue(storage, index, component);
            }
        }
        int freeCount = reader.Count(limits.EntityCapacity); int previousFree = -1;
        for (int i = 0; i < freeCount; i++)
        {
            int index = reader.Count(limits.EntityCapacity - 1);
            if (index <= previousFree) throw new EcsException("ECS_ALLOCATOR_ORDER"); previousFree = index; storage.Free.Add(index);
        }
        for (int i = 0; i < pending; i++)
        {
            var kind = (EcsCommandKind)reader.UInt(); EcsCommand command;
            if (kind == EcsCommandKind.Create) command = new(kind, Entity: ReadEntity(ref reader));
            else
            {
                var handle = new EcsEntityHandle(reader.Count(limits.EntityCapacity - 1), reader.UInt());
                command = kind switch
                {
                    EcsCommandKind.Destroy => new(kind, handle),
                    EcsCommandKind.Add or EcsCommandKind.Set => new(kind, handle, Component: ReadComponent(ref reader)),
                    EcsCommandKind.Remove => new(kind, handle, ComponentId: reader.ComponentId()),
                    _ => throw new EcsException("ECS_COMMAND")
                };
            }
            world.ValidateCommandSyntax(command); storage.Pending.Add(command);
        }
        if (reader.Remaining != 0) throw new EcsException("ECS_SNAPSHOT_TRAILING");
        world.ValidateStorage(storage); var canonical = world.SaveStorage(storage);
        if (!canonical.AsSpan().SequenceEqual(bytes)) throw new EcsException("ECS_SNAPSHOT_CANONICAL");
        world.AcceptSnapshot(storage, canonical);
        return world;
    }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); var candidate = Load(bytes);
        if (_scaleProfile != candidate._scaleProfile || !_registryBytes.AsSpan().SequenceEqual(candidate._registryBytes)
            || _state.Seed != candidate._state.Seed) throw new EcsException("ECS_RESTORE_SCHEMA");
        AcceptSnapshot(candidate._state, candidate._acceptedSnapshot!);
    }
    private static byte[] SerializeRegistry(EcsComponentSchema[] schemas, EcsSystemDefinition[] systems)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, EcsValidation.Utf8, true);
        writer.Write(schemas.Length);
        foreach (var schema in schemas)
        {
            WriteId(writer, schema.Id.ToString()); WriteString(writer, schema.Name); writer.Write(schema.Version); writer.Write(schema.FieldSpan.Length);
            foreach (var field in schema.FieldSpan)
            {
                WriteId(writer, field.Id.ToString()); WriteString(writer, field.Name); writer.Write((uint)field.Kind); WriteValue(writer, field.Default);
                writer.Write(field.MinimumRaw); writer.Write(field.MaximumRaw); writer.Write(field.MaximumLength); WriteString(writer, field.Unit);
            }
        }
        writer.Write(systems.Length);
        foreach (var system in systems)
        {
            WriteString(writer, system.Name); writer.Write(system.UsesRandom ? (byte)1 : (byte)0); writer.Write(system.AllowsStructure ? (byte)1 : (byte)0);
            var reads = system.Reads; var writes = system.Writes;
            writer.Write(reads.Length); foreach (var id in reads) WriteId(writer, id.ToString());
            writer.Write(writes.Length); foreach (var id in writes) WriteId(writer, id.ToString());
        }
        writer.Flush(); var result = stream.ToArray(); if (result.Length > MaximumRegistryBytes) throw new EcsException("ECS_REGISTRY_SIZE"); return result;
    }
    private static EcsComponentSchema[] ReadSchemas(ref Reader reader)
    {
        int count = reader.Count(MaximumSchemas); if (count == 0) throw new EcsException("ECS_SCHEMA_COUNT");
        var schemas = new EcsComponentSchema[count];
        for (int i = 0; i < count; i++)
        {
            var id = reader.ComponentId(); string name = reader.String(512); int version = reader.Count(int.MaxValue), fields = reader.Count(MaximumFields);
            var values = new EcsFieldSchema[fields];
            for (int f = 0; f < fields; f++)
            {
                var fieldId = reader.FieldId(); string fieldName = reader.String(512); var kind = (EcsValueKind)reader.UInt(); var value = ReadValue(ref reader);
                long minimum = reader.Long(), maximum = reader.Long(); int length = reader.Count(MaximumStringLength); string unit = reader.String(512);
                values[f] = new(fieldId, fieldName, kind, value, minimum, maximum, length, unit);
            }
            schemas[i] = new(id, name, version, values);
        }
        return schemas;
    }
    private static EcsSystemDefinition[] ReadSystems(ref Reader reader)
    {
        int count = reader.Count(MaximumSystems); var systems = new EcsSystemDefinition[count];
        for (int i = 0; i < count; i++)
        {
            string name = reader.String(512); bool rng = reader.Flag(), structure = reader.Flag();
            int readCount = reader.Count(MaximumSchemas); var reads = new ComponentId[readCount]; for (int r = 0; r < readCount; r++) reads[r] = reader.ComponentId();
            int writeCount = reader.Count(MaximumSchemas); var writes = new ComponentId[writeCount]; for (int w = 0; w < writeCount; w++) writes[w] = reader.ComponentId();
            systems[i] = new(name, reads, writes, rng, structure);
        }
        return systems;
    }
    private static void WriteEntity(BinaryWriter writer, EcsEntityDefinition entity)
    {
        WriteId(writer, entity.Id.ToString()); WriteString(writer, entity.Name); writer.Write(entity.ComponentSpan.Length);
        foreach (var component in entity.ComponentSpan) WriteComponent(writer, component);
    }
    private static EcsEntityDefinition ReadEntity(ref Reader reader)
    {
        var id = reader.EntityId(); string name = reader.String(512); int count = reader.Count(MaximumSchemas);
        var components = new EcsComponent[count]; for (int i = 0; i < count; i++) components[i] = ReadComponent(ref reader);
        return new(id, name, components);
    }
    private static void WriteComponent(BinaryWriter writer, EcsComponent component)
    {
        WriteId(writer, component.ComponentId.ToString()); writer.Write(component.FieldSpan.Length);
        foreach (var field in component.FieldSpan) { WriteId(writer, field.FieldId.ToString()); WriteValue(writer, field.Value); }
    }
    private static EcsComponent ReadComponent(ref Reader reader)
    {
        var id = reader.ComponentId(); int count = reader.Count(MaximumFields); var fields = new EcsFieldValue[count];
        for (int i = 0; i < count; i++) fields[i] = new(reader.FieldId(), ReadValue(ref reader));
        return new(id, fields);
    }
    private static void WriteValue(BinaryWriter writer, EcsValue value)
    {
        writer.Write((uint)value.Kind);
        switch (value.Kind)
        {
            case EcsValueKind.Int64: writer.Write(value.Raw); break;
            case EcsValueKind.Boolean: writer.Write((byte)value.Raw); break;
            case EcsValueKind.EntityReference:
                writer.Write(value.Reference is null ? (byte)0 : (byte)1); if (value.Reference is { } entity) WriteId(writer, entity.ToString()); break;
            case EcsValueKind.String: WriteString(writer, value.Text!); break;
            default: throw new EcsException("ECS_VALUE_KIND");
        }
    }
    private static EcsValue ReadValue(ref Reader reader) => (EcsValueKind)reader.UInt() switch
    {
        EcsValueKind.Int64 => EcsValue.FromInt64(reader.Long()),
        EcsValueKind.Boolean => EcsValue.FromBoolean(reader.Flag()),
        EcsValueKind.EntityReference => EcsValue.FromEntity(reader.Flag() ? reader.EntityId() : null),
        EcsValueKind.String => EcsValue.FromString(reader.String(1024)),
        _ => throw new EcsException("ECS_VALUE_KIND")
    };
    private static void WriteId(BinaryWriter writer, string text) => writer.Write(System.Text.Encoding.ASCII.GetBytes(text));
    private static void WriteString(BinaryWriter writer, string text) { var bytes = EcsValidation.Utf8.GetBytes(text); writer.Write(bytes.Length); writer.Write(bytes); }
    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _remaining = data;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        { if (count < 0 || count > _remaining.Length) throw new EcsException("ECS_SNAPSHOT_LENGTH"); var result = _remaining[..count]; _remaining = _remaining[count..]; return result; }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal ulong ULong() => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint count = UInt(); if (count > maximum) throw new EcsException("ECS_SNAPSHOT_COUNT"); return (int)count; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new EcsException("ECS_SNAPSHOT_FLAG") };
        internal string String(int maximum)
        {
            var bytes = Bytes(Count(maximum));
            try { return EcsValidation.Utf8.GetString(bytes); } catch (System.Text.DecoderFallbackException) { throw new EcsException("ECS_UNICODE"); }
        }
        private string Uuid()
        { var bytes = Bytes(36); foreach (byte b in bytes) if (b > 127) throw new EcsException("ECS_SNAPSHOT_UUID"); return System.Text.Encoding.ASCII.GetString(bytes); }
        internal EntityId EntityId() => Engine.Contracts.EntityId.TryParse(Uuid(), out var id) ? id : throw new EcsException("ECS_SNAPSHOT_UUID");
        internal ComponentId ComponentId() => Engine.Contracts.ComponentId.TryParse(Uuid(), out var id) ? id : throw new EcsException("ECS_SNAPSHOT_UUID");
        internal FieldId FieldId() => Engine.Contracts.FieldId.TryParse(Uuid(), out var id) ? id : throw new EcsException("ECS_SNAPSHOT_UUID");
    }
}
