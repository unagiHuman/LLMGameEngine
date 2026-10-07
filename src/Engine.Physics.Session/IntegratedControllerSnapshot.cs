using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class IntegratedControllerSession
{
    public const int MaximumSnapshotBytes = MutableRigidSession.MaximumSnapshotBytes + 32 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static byte[] Fingerprint => SHA256.HashData(Utf8.GetBytes(ContractId + "|" + IntegratedCapsuleController.ContractId + "|" + MutableRigidSession.EditableControllerContractId));
    private byte[] InitialLineage()
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        w.Write(_session.Save()); WriteSettings(w, Settings); WriteEntity(w, ControllerEntity); WriteHandle(w, _controllerHandle); w.Flush(); return SHA256.HashData(stream.ToArray());
    }
    public byte[] Save() { Outside(); return _acceptedSnapshot.ToArray(); }
    public IntegratedControllerSession Fork() { Outside(); return new(this); }
    private byte[] EncodeSnapshot()
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        w.Write("INTSES24"u8); w.Write(24u); w.Write(Fingerprint); w.Write(_lineage);
        WriteSettings(w, Settings); WriteEntity(w, ControllerEntity); WriteHandle(w, _controllerHandle); WriteState(w, _state);
        w.Write(_input is not null); if (_input is {} input) { WriteVector(w, input.Translation); w.Write(input.Jump); }
        w.Write(_motions.Length);
        foreach (var m in _motions)
        {
            WriteEntity(w, m.Entity); WriteHandle(w, m.Handle); w.Write(m.ColliderId); w.Write(m.StartTick); w.Write(m.DurationTicks);
            WriteVector(w, m.StartPosition); WriteVector(w, m.TargetPosition); WriteQuaternion(w, m.Orientation); w.Write(m.YawSpeedRaw);
        }
        w.Write(_targets.Length);
        foreach (var t in _targets) { WriteEntity(w, t.Entity); WriteHandle(w, t.Handle); WriteVector(w, t.Position); WriteQuaternion(w, t.Orientation); }
        var nested = _session.Save(); w.Write(nested.Length); w.Write(nested); w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > MaximumSnapshotBytes) throw new EcsException("INTCTL_SNAPSHOT_SIZE"); return [.. payload, .. SHA256.HashData(payload)];
    }
    public static IntegratedControllerSession Load(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); return Load(bytes.AsSpan()); }
    public static IntegratedControllerSession Load(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 500 or > MaximumSnapshotBytes) throw new EcsException("INTCTL_SNAPSHOT_SIZE");
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..^32]), bytes[^32..])) throw new EcsException("INTCTL_SNAPSHOT_HASH");
        var r = new IntegratedReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual("INTSES24"u8) || r.UInt() != 24 || !r.Bytes(32).SequenceEqual(Fingerprint)) throw new EcsException("INTCTL_SNAPSHOT_FORMAT");
        var lineage = r.Bytes(32).ToArray(); var settings = r.Settings(); var entity = r.Entity(); var handle = r.Handle(); var state = r.State();
        CapsuleControllerInput? input = r.Flag() ? new(r.Vector(), r.Flag()) : null;
        var motions = new IntegratedPlatformMotion[r.Count(MaximumPlatformMotions)];
        for (int i = 0; i < motions.Length; i++) motions[i] = new(r.Entity(), r.Handle(), r.UInt(), r.Raw(), r.Count(MaximumMotionDurationTicks), r.Vector(), r.Vector(), r.Quaternion(), r.Raw());
        var targets = new MutableControllerKinematicTarget[r.Count(MaximumPlatformMotions)];
        for (int i = 0; i < targets.Length; i++) targets[i] = new(r.Entity(), r.Handle(), r.Vector(), r.Quaternion());
        int length = r.Count(MutableRigidSession.MaximumSnapshotBytes); if (r.Remaining != length) throw new EcsException("INTCTL_SNAPSHOT_LENGTH");
        var result = new IntegratedControllerSession(MutableRigidSession.Load(r.Bytes(length)), settings, entity, handle, state, input, motions, targets, lineage);
        if (!result._acceptedSnapshot.AsSpan().SequenceEqual(bytes)) throw new EcsException("INTCTL_SNAPSHOT_CANONICAL"); return result;
    }
    public void Restore(byte[] bytes) { ArgumentNullException.ThrowIfNull(bytes); Restore(bytes.AsSpan()); }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        Outside(); _busy = true;
        try
        {
            var decoded = Load(bytes);
            if (!_lineage.AsSpan().SequenceEqual(decoded._lineage) || Settings != decoded.Settings || ControllerEntity != decoded.ControllerEntity || _controllerHandle != decoded._controllerHandle) throw new EcsException("INTCTL_RESTORE_PROFILE");
            var session = MutableRigidSession.Load(_session.Save()); session.Restore(decoded._session.Save());
            Commit(new(session, Settings, ControllerEntity, _controllerHandle, decoded._state, decoded._input, decoded._motions, decoded._targets, _lineage));
        }
        finally { _busy = false; }
    }
    private static void WriteSettings(BinaryWriter w, CapsuleControllerSettings s)
    { w.Write(s.BodyId); w.Write(s.GravityRaw); w.Write(s.SkinRaw); w.Write(s.StepHeightRaw); w.Write(s.GroundSnapRaw); w.Write(s.MinimumGroundNormalYRaw); w.Write(s.MaximumFallSpeedRaw); w.Write(s.JumpSpeedRaw); }
    private static void WriteState(BinaryWriter w, CapsuleControllerState s)
    {
        w.Write(s.Grounded); w.Write(s.GroundId); WriteVector(w, s.GroundNormal); w.Write(s.VerticalSpeedRaw); w.Write(s.Stepped); WriteVector(w, s.Carry); WriteVector(w, s.Displacement);
        w.Write(s.StepProgress is not null); if (s.StepProgress is {} p) { WriteVector(w, p.Origin); WriteVector(w, p.Target); w.Write(p.TargetId); w.Write(p.StartedTick); WriteVector(w, p.Direction); }
    }
    private static void WriteEntity(BinaryWriter w, EntityId e) => w.Write(Encoding.ASCII.GetBytes(e.ToString()));
    private static void WriteHandle(BinaryWriter w, EcsEntityHandle h) { w.Write(h.Index); w.Write(h.Generation); }
    private static void WriteVector(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private static void WriteQuaternion(BinaryWriter w, PhysicsQuaternion q) { w.Write(q.XRaw); w.Write(q.YRaw); w.Write(q.ZRaw); w.Write(q.WRaw); }
    private ref struct IntegratedReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        internal readonly int Remaining => remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count) { if (count < 0 || count > remaining.Length) throw new EcsException("INTCTL_SNAPSHOT_LENGTH"); var result = remaining[..count]; remaining = remaining[count..]; return result; }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint value = UInt(); if (value > maximum) throw new EcsException("INTCTL_SNAPSHOT_COUNT"); return (int)value; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new EcsException("INTCTL_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
        internal PhysicsQuaternion Quaternion() => new(Raw(), Raw(), Raw(), Raw());
        internal EcsEntityHandle Handle() => new(Count(EcsWorld.MaximumEntities - 1), UInt());
        internal EntityId Entity() { string text = Encoding.ASCII.GetString(Bytes(36)); if (!EntityId.TryParse(text, out var e) || !e.IsValid || e.ToString() != text) throw new EcsException("INTCTL_SNAPSHOT_ENTITY"); return e; }
        internal CapsuleControllerSettings Settings() => new(UInt(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw(), Raw());
        internal CapsuleControllerState State()
        {
            var state = new CapsuleControllerState(Flag(), UInt(), Vector(), Raw(), Flag(), Vector(), Vector());
            if (Flag()) state = state with { StepProgress = new CapsuleControllerStepProgress(Vector(), Vector(), UInt(), Raw(), Vector()) }; return state;
        }
    }
}
