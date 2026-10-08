using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class CapsuleControllerWorld
{
    public const int MaximumSnapshotBytes = RigidDynamicsWorld.MaximumKinematicSnapshotBytes + 512;
    private static byte[] ControllerFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ContractId + "|" + RigidDynamicsWorld.KinematicContractId + "|" + RigidDynamicsWorld.QueryContractId));
    public byte[] Save()
    {
        ValidateProfile(_world); ValidateState(); var nested = _world.Save();
        if (_largeWorldEnabled && nested.Length > WorldSnapshotByteCapacity) throw new RigidBodyException("CONTROLLER_SNAPSHOT_LENGTH");
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(_largeWorldEnabled ? "PHYCTL37"u8 : "PHYCTL09"u8); w.Write(_largeWorldEnabled ? 37u : 9u);
        w.Write(_largeWorldEnabled ? LargeControllerFingerprint(ScaleProfile!.Value) : ControllerFingerprint);
        if (_largeWorldEnabled) WriteLargeControllerHeader(w, ScaleProfile!.Value);
        w.Write(Settings.BodyId); w.Write(Settings.GravityRaw); w.Write(Settings.SkinRaw); w.Write(Settings.StepHeightRaw);
        w.Write(Settings.GroundSnapRaw); w.Write(Settings.MinimumGroundNormalYRaw); w.Write(Settings.MaximumFallSpeedRaw); w.Write(Settings.JumpSpeedRaw);
        w.Write(_state.Grounded ? (byte)1 : (byte)0); w.Write(_state.GroundId); WriteControllerVector(w, _state.GroundNormal);
        w.Write(_state.VerticalSpeedRaw); w.Write(_state.Stepped ? (byte)1 : (byte)0); WriteControllerVector(w, _state.Carry); WriteControllerVector(w, _state.Displacement);
        w.Write(_pendingInput is null ? (byte)0 : (byte)1);
        if (_pendingInput is { } input) { WriteControllerVector(w, input.Translation); w.Write(input.Jump ? (byte)1 : (byte)0); }
        w.Write(_state.StepProgress is null ? (byte)0 : (byte)1);
        if (_state.StepProgress is { } progress)
        {
            WriteControllerVector(w, progress.Origin); WriteControllerVector(w, progress.Target);
            w.Write(progress.TargetId); w.Write(progress.StartedTick); WriteControllerVector(w, progress.Direction);
        }
        w.Write(nested.Length); w.Write(nested); w.Flush(); var payload = stream.ToArray();
        if ((long)payload.Length + 32 > SnapshotByteCapacity) throw new RigidBodyException("CONTROLLER_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static void WriteControllerVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    public static CapsuleControllerWorld Load(ReadOnlySpan<byte> bytes)
    {
        // 196 fixed bytes + smallest one-capsule PHYKIN08 (443) + outer SHA32.
        // The explicit large path adds its 16-byte header and has a flat child:
        // 212 fixed bytes + smallest one-capsule PHYSCL37 (390) + outer SHA32.
        bool large = bytes.Length >= 8 && bytes[..8].SequenceEqual("PHYCTL37"u8);
        if (bytes.Length < (large ? 196 + LargeSnapshotHeaderBytes + 390 + 32 : 671)
            || bytes.Length > (large ? MaximumLargeSnapshotBytes : MaximumSnapshotBytes))
            throw new RigidBodyException("CONTROLLER_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("CONTROLLER_SNAPSHOT_HASH");
        var r = new ControllerReader(bytes[..^32]);
        if (!r.Bytes(8).SequenceEqual(large ? "PHYCTL37"u8 : "PHYCTL09"u8) || r.UInt() != (large ? 37u : 9u))
            throw new RigidBodyException("CONTROLLER_SNAPSHOT_FORMAT");
        var fingerprint = r.Bytes(32); RigidWorldScaleProfile? profile = null;
        if (large)
        {
            profile = ReadLargeControllerHeader(ref r);
            if (!fingerprint.SequenceEqual(LargeControllerFingerprint(profile.Value))) throw new RigidBodyException("CONTROLLER_SNAPSHOT_FORMAT");
        }
        else if (!fingerprint.SequenceEqual(ControllerFingerprint)) throw new RigidBodyException("CONTROLLER_SNAPSHOT_FORMAT");
        var settings = new CapsuleControllerSettings(r.UInt(), r.Raw(), r.Raw(), r.Raw(), r.Raw(), r.Raw(), r.Raw(), r.Raw());
        var state = new CapsuleControllerState(r.Flag(), r.UInt(), r.Vector(), r.Raw(), r.Flag(), r.Vector(), r.Vector());
        CapsuleControllerInput? input = r.Flag() ? new CapsuleControllerInput(r.Vector(), r.Flag()) : null;
        if (r.Flag()) state = state with { StepProgress = new CapsuleControllerStepProgress(r.Vector(), r.Vector(), r.UInt(), r.Raw(), r.Vector()) };
        int count = r.Count(large ? RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes : RigidDynamicsWorld.MaximumKinematicSnapshotBytes);
        if (r.Remaining != count) throw new RigidBodyException("CONTROLLER_SNAPSHOT_LENGTH");
        var nested = r.Bytes(count);
        if (nested.Length >= 8 && (nested[..8].SequenceEqual("PHYCTL09"u8) || large && nested[..8].SequenceEqual("PHYCTL37"u8)))
            throw new RigidBodyException("CONTROLLER_SNAPSHOT_NESTED");
        if (large && (nested.Length < 8 || !nested[..8].SequenceEqual("PHYSCL37"u8))) throw new RigidBodyException("CONTROLLER_SCALE_PROFILE");
        var world = RigidDynamicsWorld.Load(nested);
        if (large && world.ScaleProfile != profile) throw new RigidBodyException("CONTROLLER_SCALE_PROFILE");
        var controller = new CapsuleControllerWorld(world, settings, state, input, large);
        if (!controller.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("CONTROLLER_SNAPSHOT_CANONICAL");
        return controller;
    }
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (Settings != candidate.Settings || _largeWorldEnabled != candidate._largeWorldEnabled
            || _largeWorldEnabled && ScaleProfile != candidate.ScaleProfile) throw new RigidBodyException("CONTROLLER_RESTORE_TOPOLOGY");
        // Reuse the complete world topology comparison on an independent copy.
        var topology = RigidDynamicsWorld.Load(_world.Save()); topology.Restore(candidate._world.Save());
        _world = candidate._world; _state = candidate._state; _pendingInput = candidate._pendingInput;
    }
    private ref struct ControllerReader(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal readonly int Remaining => _remaining.Length;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _remaining.Length) throw new RigidBodyException("CONTROLLER_SNAPSHOT_FORMAT");
            var result = _remaining[..count]; _remaining = _remaining[count..]; return result;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal long Raw() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum) { uint count = UInt(); if (count > maximum) throw new RigidBodyException("CONTROLLER_SNAPSHOT_LENGTH"); return (int)count; }
        internal bool Flag() => Bytes(1)[0] switch { 0 => false, 1 => true, _ => throw new RigidBodyException("CONTROLLER_SNAPSHOT_FLAG") };
        internal PhysicsVector3 Vector() => new(Raw(), Raw(), Raw());
    }
}
