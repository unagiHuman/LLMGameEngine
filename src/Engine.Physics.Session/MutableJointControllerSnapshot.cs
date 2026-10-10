using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableJointControllerSession
{
    public const int MaximumSnapshotBytes = MutableRigidSession.MaximumSnapshotBytes + 4096;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + DefinitionContractId + "|"
        + MutableRigidSession.AuthoringContractId + "|" + MutableRigidSession.JointContractId + "|"
        + JointCapsuleControllerWorld.ContractId + "|" + JointCapsuleControllerWorld.ExecutionContractId + "|" + EcsWorld.ContractId));
    public byte[] Save() { Outside(); return (byte[])_acceptedSnapshot.Clone(); }
    private byte[] EncodeSnapshot()
    {
        var nested = _session.Save();
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("MUTJNT18"u8); writer.Write(18u); writer.Write(Fingerprint); writer.Write(_lineage);
        WriteEntity(writer, ControllerEntity); WriteHandle(writer, _controllerHandle); WriteSettings(writer, Settings);
        writer.Write(_state.GroundId); WriteVector(writer, _state.GroundNormal); WriteVector(writer, _state.Displacement);
        writer.Write(_input is null ? (byte)0 : (byte)1);
        if (_input is { } input) { WriteVector(writer, input.Translation); writer.Write(input.Jump ? (byte)1 : (byte)0); }
        WriteSupport(writer, _ground); writer.Write(nested.Length); writer.Write(nested); writer.Flush();
        var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("MUTJNT_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    public static MutableJointControllerSession Load(byte[] bytes)
    { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static MutableJointControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        // 305 fixed outer bytes including SHA32; nested RIGSES14 supplies its
        // own complete minimum/maximum rules. Input adds exactly 25 bytes.
        if (bytes.Length < 305 || bytes.Length > MaximumSnapshotBytes) throw new EcsException("MUTJNT_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))
            throw new EcsException("MUTJNT_SNAPSHOT_HASH");
        var reader = new JointSessionReader(bytes[..^32]);
        if (!reader.Bytes(8).SequenceEqual("MUTJNT18"u8) || reader.UInt() != 18
            || !reader.Bytes(32).SequenceEqual(Fingerprint)) throw new EcsException("MUTJNT_SNAPSHOT_FORMAT");
        var lineage = reader.Bytes(32).ToArray(); var entity = reader.Entity(); var handle = reader.Handle();
        var settings = new JointCapsuleControllerSettings(reader.UInt(), reader.Raw());
        var state = new JointCapsuleControllerState(reader.UInt(), reader.Vector(), reader.Vector());
        CapsuleControllerInput? input = reader.Flag() ? new CapsuleControllerInput(reader.Vector(), reader.Flag()) : null;
        var ground = reader.Support(); int count = reader.Count(MutableRigidSession.MaximumSnapshotBytes);
        if (reader.Remaining != count) throw new EcsException("MUTJNT_SNAPSHOT_LENGTH");
        var nested = reader.Bytes(count);
        if (nested.Length < 12 || !nested[..8].SequenceEqual("RIGSES14"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(nested[8..]) != 14) throw new EcsException("MUTJNT_SESSION_PROFILE");
        var result = new MutableJointControllerSession(MutableRigidSession.Load(nested), settings, entity, handle,
            state, input, ground, lineage);
        if (!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("MUTJNT_SNAPSHOT_CANONICAL");
        return result;
    }
    public MutableJointControllerSession Fork() { Outside(); return Load(Save()); }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var candidate = Load(bytes);
            if (Settings != candidate.Settings || ControllerEntity != candidate.ControllerEntity
                || _controllerHandle != candidate._controllerHandle || !_lineage.AsSpan().SequenceEqual(candidate._lineage))
                throw new EcsException("MUTJNT_RESTORE_PROFILE");
            ValidateRestoreFixedContracts(candidate);
            ValidateRestoreJointLifetimes(candidate);
            var session = MutableRigidSession.Load(_session.Save()); session.Restore(candidate._session.Save());
            var accepted = new MutableJointControllerSession(session, Settings, ControllerEntity, _controllerHandle,
                candidate._state, candidate._input, candidate._ground, _lineage);
            Commit(accepted);
        }
        finally { _busy = false; }
    }
    private void ValidateRestoreFixedContracts(MutableJointControllerSession candidate)
    {
        // RIGSES14 generally permits terrain and pinned body definition edits.
        // This narrower Controller profile must not inherit those permissions.
        var current = _session.Physics; var restored = candidate._session.Physics;
        if (!current.Planes.SequenceEqual(restored.Planes) || !current.Meshes.SequenceEqual(restored.Meshes))
            throw new EcsException("MUTJNT_RESTORE_FIXED_TERRAIN");
        var actor = current.Bodies.Single(b => b.State.Definition.Id == Settings.BodyId);
        var restoredActor = restored.Bodies.Single(b => b.State.Definition.Id == Settings.BodyId);
        if (actor.State.Definition != restoredActor.State.Definition || actor.IsStatic != restoredActor.IsStatic
            || actor.IsKinematic != restoredActor.IsKinematic || !Equals(actor.Geometry, restoredActor.Geometry))
            throw new EcsException("MUTJNT_RESTORE_ACTOR_DEFINITION");
        var fixedIds = current.Planes.Select(p => p.Id).Concat(current.Meshes.Select(m => m.Id)).ToArray();
        var currentBindings = _session.PhysicsBindings.ToDictionary(b => b.ColliderId);
        var currentBindingsByEntity = _session.PhysicsBindings.ToDictionary(b => b.EntityId);
        var restoredBindings = candidate._session.PhysicsBindings.ToDictionary(b => b.ColliderId);
        var restoredBindingsByEntity = candidate._session.PhysicsBindings.ToDictionary(b => b.EntityId);
        foreach (uint id in fixedIds)
        {
            var a = currentBindings[id]; var b = restoredBindings[id];
            if (a.EntityId != b.EntityId || _session.Get(a.EntityId).Handle != candidate._session.Get(b.EntityId).Handle)
                throw new EcsException("MUTJNT_RESTORE_TERRAIN_OWNER");
        }
        var protectedIds = fixedIds.Append(Settings.BodyId).ToHashSet();
        var currentBodies = current.Bodies.ToDictionary(b => b.State.Definition.Id);
        var restoredBodies = restored.Bodies.ToDictionary(b => b.State.Definition.Id);
        foreach (var body in current.Bodies.Where(b => b.State.Definition.Id != Settings.BodyId))
        {
            uint id = body.State.Definition.Id; var owner = currentBindings[id];
            var handle = _session.Get(owner.EntityId).Handle;
            // A removed Body or a different-generation recreation is a legal
            // topology difference. A still-live entity cannot silently change
            // its protected binding/kind/definition/mode through general Restore.
            if (!candidate._session.TryGetHandle(owner.EntityId, out var restoredHandle) || restoredHandle != handle)
                continue;
            if (!restoredBindingsByEntity.TryGetValue(owner.EntityId, out var restoredOwner)
                || restoredOwner.ColliderId != id || !restoredBodies.TryGetValue(id, out var restoredBody))
                throw new EcsException("MUTJNT_RESTORE_BODY_OWNER_KIND");
            if (body.State.Definition != restoredBody.State.Definition || body.IsStatic != restoredBody.IsStatic
                || body.IsKinematic != restoredBody.IsKinematic || !Equals(body.Geometry, restoredBody.Geometry))
                throw new EcsException("MUTJNT_RESTORE_BODY_DEFINITION");
            if (body.IsStatic && !body.IsKinematic && (body.State.Position != restoredBody.State.Position
                || body.State.Orientation != restoredBody.State.Orientation))
                throw new EcsException("MUTJNT_RESTORE_STATIC_BODY_POSE");
            protectedIds.Add(id);
        }
        foreach (var body in restored.Bodies.Where(b => b.State.Definition.Id != Settings.BodyId))
        {
            uint id = body.State.Definition.Id; var owner = restoredBindings[id];
            var handle = candidate._session.Get(owner.EntityId).Handle;
            // The converse is equally protected: legal Body creation cannot
            // add a physics binding to an already-live nonphysics UUID/handle.
            if (!_session.TryGetHandle(owner.EntityId, out var currentHandle) || currentHandle != handle)
                continue;
            if (!currentBindingsByEntity.TryGetValue(owner.EntityId, out var currentOwner)
                || currentOwner.ColliderId != id || !currentBodies.ContainsKey(id))
                throw new EcsException("MUTJNT_RESTORE_BODY_OWNER_KIND");
        }
        foreach (uint id in protectedIds.Order())
        {
            if (Metadata(current, id) != Metadata(restored, id)) throw new EcsException("MUTJNT_RESTORE_FIXED_FILTER");
        }
        var currentPairs = (current.CollisionConfiguration?.DisabledPairs ?? [])
            .Where(p => protectedIds.Contains(p.ColliderA) && protectedIds.Contains(p.ColliderB));
        var restoredPairs = (restored.CollisionConfiguration?.DisabledPairs ?? [])
            .Where(p => protectedIds.Contains(p.ColliderA) && protectedIds.Contains(p.ColliderB));
        if (!currentPairs.SequenceEqual(restoredPairs)) throw new EcsException("MUTJNT_RESTORE_PROTECTED_PAIR");
        // Pairs involving at least one removed/recreated Body lifetime may
        // legitimately differ after the existing Body metadata cleanup.
        static ColliderCollisionFilter Metadata(RigidDynamicsWorld physics, uint collider)
            => physics.CollisionConfiguration?.Filters.FirstOrDefault(f => f.Id == collider) is { Id: not 0 } filter
                ? filter : new(collider, 1, uint.MaxValue);
    }
    private static void WriteEntity(BinaryWriter writer, EntityId entity) => writer.Write(Encoding.ASCII.GetBytes(entity.ToString()));
    private void ValidateRestoreJointLifetimes(MutableJointControllerSession candidate)
    {
        var restored = candidate._session.JointBindings.ToDictionary(j => j.Handle.Id);
        foreach (var joint in _session.JointBindings)
        {
            // Removed or different-generation Joint lifetimes are legitimate
            // FIFO topology changes. Same-lifetime definition/owners are fixed.
            if (!restored.TryGetValue(joint.Handle.Id, out var other) || joint.Handle != other.Handle) continue;
            if (joint.Definition != other.Definition || joint.EntityA != other.EntityA
                || joint.HandleA != other.HandleA || joint.EntityB != other.EntityB || joint.HandleB != other.HandleB)
                throw new EcsException("MUTJNT_RESTORE_JOINT_LIFETIME");
        }
    }
    private static void WriteHandle(BinaryWriter writer, EcsEntityHandle handle) { writer.Write(handle.Index); writer.Write(handle.Generation); }
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WriteSettings(BinaryWriter writer, JointCapsuleControllerSettings settings)
    { writer.Write(settings.BodyId); writer.Write(settings.SkinRaw); }
    private static void WriteSupport(BinaryWriter writer, MutableJointControllerSupport owner)
    {
        WriteEntity(writer, owner.Entity); WriteHandle(writer, owner.Handle); writer.Write(owner.ColliderId);
        writer.Write((uint)owner.Kind); writer.Write(Convert.FromHexString(owner.DefinitionSha256));
    }
    private ref struct JointSessionReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new EcsException("MUTJNT_SNAPSHOT_LENGTH");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum)
        { uint value = UInt(); if (value > maximum) throw new EcsException("MUTJNT_SNAPSHOT_LENGTH"); return (int)value; }
        internal bool Flag() => Bytes(1)[0] switch
        { 0 => false, 1 => true, _ => throw new EcsException("MUTJNT_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal EntityId Entity()
        {
            var encoded = Bytes(36); string text = Encoding.ASCII.GetString(encoded);
            if (!EntityId.TryParse(text, out var entity) || !entity.IsValid || entity.ToString() != text
                || !encoded.SequenceEqual(Encoding.ASCII.GetBytes(text))) throw new EcsException("MUTJNT_SNAPSHOT_ENTITY");
            return entity;
        }
        internal EcsEntityHandle Handle()
        {
            var handle = new EcsEntityHandle(Count(EcsWorld.MaximumEntities - 1), UInt());
            if (handle.Generation == 0) throw new EcsException("MUTJNT_SNAPSHOT_HANDLE"); return handle;
        }
        internal MutableJointControllerSupport Support()
        {
            var entity = Entity(); var handle = Handle(); uint collider = UInt(); var kind = (PhysicsEntityColliderKind)UInt();
            if (collider == 0 || kind != PhysicsEntityColliderKind.Plane) throw new EcsException("MUTJNT_SUPPORT_WITNESS");
            return new(entity, handle, collider, kind, Convert.ToHexString(Bytes(32)).ToLowerInvariant());
        }
    }
}
