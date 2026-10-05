using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableControllerSession
{
    public const int MaximumSnapshotBytes = MutableRigidSession.MaximumSnapshotBytes + 4096;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + DefinitionContractId + "|"
        + MutableRigidSession.AuthoringContractId + "|" + CapsuleControllerWorld.ContractId + "|" + CapsuleControllerWorld.TopologyContractId));
    public byte[] Save()
    {
        Outside(); return (byte[])_acceptedSnapshot.Clone();
    }
    private byte[] EncodeSnapshot()
    {
        var nested = _session.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("MUTCTL15"u8); writer.Write(15u); writer.Write(Fingerprint); writer.Write(_lineage);
        WriteEntity(writer, ControllerEntity); WriteHandle(writer, _controllerHandle); WriteSettings(writer, Settings);
        WriteState(writer, _state); writer.Write(_input is null ? (byte)0 : (byte)1);
        if (_input is { } input) { WriteVector(writer, input.Translation); writer.Write(input.Jump ? (byte)1 : (byte)0); }
        WriteSupport(writer, _ground); WriteSupport(writer, _stepTarget);
        writer.Write(_targetOwners.Length);
        foreach (var target in _targetOwners) { WriteEntity(writer, target.Entity); WriteHandle(writer, target.Handle); writer.Write(target.ColliderId); }
        writer.Write(nested.Length); writer.Write(nested); writer.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("MUTCTL_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static MutableControllerSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static MutableControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        // 278 fixed envelope bytes + smallest RIGSES14 header/SHA124 + outer SHA32.
        if (bytes.Length < 434 || bytes.Length > MaximumSnapshotBytes) throw new EcsException("MUTCTL_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new EcsException("MUTCTL_SNAPSHOT_HASH");
        var reader = new ControllerSessionReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("MUTCTL15"u8) || reader.UInt() != 15 || !reader.Bytes(32).SequenceEqual(Fingerprint))
            throw new EcsException("MUTCTL_SNAPSHOT_FORMAT");
        var lineage = reader.Bytes(32).ToArray(); var entity = reader.Entity(); var handle = reader.Handle();
        var settings = reader.Settings(); var state = reader.State();
        CapsuleControllerInput? input = reader.Flag() ? new(reader.Vector(), reader.Flag()) : null;
        var ground = reader.Support(); var target = reader.Support();
        var targets = new TargetOwner[reader.Count(64)];
        for (int i = 0; i < targets.Length; i++) targets[i] = new(reader.Entity(), reader.Handle(), reader.UInt());
        int count = reader.Count(MutableRigidSession.MaximumSnapshotBytes);
        if (reader.Remaining != count) throw new EcsException("MUTCTL_SNAPSHOT_LENGTH");
        var nested = reader.Bytes(count);
        if (nested.Length < 12 || !nested[..8].SequenceEqual("RIGSES14"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(nested[8..]) != 14) throw new EcsException("MUTCTL_SESSION_PROFILE");
        var result = new MutableControllerSession(MutableRigidSession.Load(nested), settings, entity, handle, state, input, ground, target, targets, lineage);
        if (!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTCTL_SNAPSHOT_CANONICAL");
        return result;
    }
    public MutableControllerSession Fork() { Outside(); return new(this); }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = Load(bytes);
            if (Settings != candidate.Settings || ControllerEntity != candidate.ControllerEntity || _controllerHandle != candidate._controllerHandle
                || !_lineage.AsSpan().SequenceEqual(candidate._lineage)) throw new EcsException("MUTCTL_RESTORE_PROFILE");
            var session = MutableRigidSession.Load(_session.Save()); session.Restore(candidate._session.Save());
            var accepted = new MutableControllerSession(session, Settings, ControllerEntity, _controllerHandle, candidate._state,
                candidate._input, candidate._ground, candidate._stepTarget, candidate._targetOwners, (byte[])_lineage.Clone());
            Commit(accepted);
        }
        finally { _busy = false; }
    }
    private static void WriteEntity(BinaryWriter writer, EntityId entity) => writer.Write(Encoding.ASCII.GetBytes(entity.ToString()));
    private static void WriteHandle(BinaryWriter writer, EcsEntityHandle handle) { writer.Write(handle.Index); writer.Write(handle.Generation); }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector) { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static void WriteQuaternion(BinaryWriter writer, PhysicsQuaternion q) { writer.Write(q.XRaw); writer.Write(q.YRaw); writer.Write(q.ZRaw); writer.Write(q.WRaw); }
    private static void WriteSettings(BinaryWriter writer, CapsuleControllerSettings settings)
    {
        writer.Write(settings.BodyId); writer.Write(settings.GravityRaw); writer.Write(settings.SkinRaw); writer.Write(settings.StepHeightRaw);
        writer.Write(settings.GroundSnapRaw); writer.Write(settings.MinimumGroundNormalYRaw); writer.Write(settings.MaximumFallSpeedRaw); writer.Write(settings.JumpSpeedRaw);
    }
    private static void WriteState(BinaryWriter writer, CapsuleControllerState state)
    {
        writer.Write(state.Grounded ? (byte)1 : (byte)0); writer.Write(state.GroundId); WriteVector(writer, state.GroundNormal);
        writer.Write(state.VerticalSpeedRaw); writer.Write(state.Stepped ? (byte)1 : (byte)0); WriteVector(writer, state.Carry); WriteVector(writer, state.Displacement);
        writer.Write(state.StepProgress is null ? (byte)0 : (byte)1);
        if (state.StepProgress is { } stage)
        {
            WriteVector(writer, stage.Origin); WriteVector(writer, stage.Target); writer.Write(stage.TargetId);
            writer.Write(stage.StartedTick); WriteVector(writer, stage.Direction);
        }
    }
    private static void WriteSupport(BinaryWriter writer, MutableControllerSupport? support)
    {
        writer.Write(support is null ? (byte)0 : (byte)1);
        if (support is not { } owner) return;
        WriteEntity(writer, owner.Entity); WriteHandle(writer, owner.Handle); writer.Write(owner.ColliderId);
        writer.Write((uint)owner.Kind); writer.Write(Convert.FromHexString(owner.DefinitionSha256));
    }
    private ref struct ControllerSessionReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new EcsException("MUTCTL_SNAPSHOT_LENGTH");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint value = UInt(); if (value > maximum) throw new EcsException("MUTCTL_SNAPSHOT_LENGTH"); return (int)value; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new EcsException("MUTCTL_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal EntityId Entity()
        {
            var encoded = Bytes(36); string text = Encoding.ASCII.GetString(encoded);
            if (!EntityId.TryParse(text, out var entity) || !entity.IsValid || entity.ToString() != text
                || !encoded.SequenceEqual(Encoding.ASCII.GetBytes(text))) throw new EcsException("MUTCTL_SNAPSHOT_ENTITY");
            return entity;
        }
        internal EcsEntityHandle Handle()
        {
            var handle = new EcsEntityHandle(Count(EcsWorld.MaximumEntities - 1), UInt());
            if (handle.Generation == 0) throw new EcsException("MUTCTL_SNAPSHOT_HANDLE"); return handle;
        }
        internal CapsuleControllerSettings Settings() => new(UInt(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw());
        internal CapsuleControllerState State()
        {
            var state = new CapsuleControllerState(Flag(), UInt(), Vector(), Raw(), Flag(), Vector(), Vector());
            if (Flag()) state = state with { StepProgress = new(Vector(), Vector(), UInt(), Raw(), Vector()) }; return state;
        }
        internal MutableControllerSupport? Support()
        {
            if (!Flag()) return null;
            var entity = Entity(); var handle = Handle(); uint id = UInt(); var kind = (PhysicsEntityColliderKind)UInt();
            if (id == 0 || kind is not (PhysicsEntityColliderKind.Body or PhysicsEntityColliderKind.Plane or PhysicsEntityColliderKind.Mesh))
                throw new EcsException("MUTCTL_SUPPORT_WITNESS");
            return new(entity, handle, id, kind, Convert.ToHexString(Bytes(32)).ToLowerInvariant());
        }
    }
}
