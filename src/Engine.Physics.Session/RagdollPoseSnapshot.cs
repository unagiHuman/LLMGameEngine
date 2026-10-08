using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Session;

public sealed partial class RagdollPoseBridge
{
    private static readonly byte[] SnapshotFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(
        ContractId + "|" + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Fix64.ContractId));
    private static readonly byte[] SharedSnapshotFingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(
        SharedWorldContractId + "|" + PhysicsQuaternion.ContractId + "|" + PhysicsMath.ContractId + "|" + Fix64.ContractId));

    /// <summary>Complete owned state, including prototype, numeric warm world, mapping and recovery frames.</summary>
    public byte[] Save()
    {
        ValidateComplete(); var prototype = _prototypeSnapshot; var physics = _physics.Save();
        if (_largeSharedWorldEnabled && (prototype.Length > PhysicsSnapshotByteCapacity || physics.Length > PhysicsSnapshotByteCapacity))
            throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(_largeSharedWorldEnabled ? "RAGSHR37"u8 : _sharedWorldEnabled ? "RAGSHR01"u8 : "RAGPOSE1"u8);
        writer.Write(_largeSharedWorldEnabled ? 37u : 1u);
        writer.Write(_largeSharedWorldEnabled ? LargeSharedFingerprint(ScaleProfile!.Value) : _sharedWorldEnabled ? SharedSnapshotFingerprint : SnapshotFingerprint);
        if (_largeSharedWorldEnabled) WriteLargeSharedHeader(writer, ScaleProfile!.Value);
        writer.Write(InstanceId); writer.Write(SimulationGeneration); writer.Write((uint)Mode); writer.Write(_recoveryWeight);
        writer.Write(_bindings.Length); writer.Write(_animation.Length); writer.Write(_recoverySource.Length); writer.Write(_recoveryTarget.Length);
        writer.Write(prototype.Length); writer.Write(physics.Length);
        foreach (var binding in _bindings)
        {
            writer.Write(binding.BoneId); writer.Write(binding.ParentBoneId); writer.Write(binding.BodyId); WritePose(writer, binding.BodyLocalBonePose);
        }
        foreach (var states in new[] { _animation, _recoverySource, _recoveryTarget }) foreach (var state in states)
        {
            writer.Write(state.BoneId); WritePose(writer, state.WorldPose); WriteVector(writer, state.WorldLinearVelocity); WriteVector(writer, state.WorldAngularVelocity);
        }
        writer.Write(prototype); writer.Write(physics); writer.Flush(); var payload = stream.ToArray();
        if ((long)payload.Length + 32 > SnapshotByteCapacity) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
        return [.. payload, .. SHA256.HashData(payload)];
    }

    public static RagdollPoseBridge Load(ReadOnlySpan<byte> bytes)
    {
        bool large = bytes.Length >= 8 && bytes[..8].SequenceEqual("RAGSHR37"u8);
        if (bytes.Length < 128 + (large ? LargeSharedSnapshotHeaderBytes : 0)
            || bytes.Length > (large ? MaximumLargeSharedSnapshotBytes : MaximumSnapshotBytes)) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("RAGDOLL_SNAPSHOT_HASH");
        try
        {
            var reader = new RagdollSnapshotReader(bytes[..^32]);
            var magic = reader.Bytes(8); bool shared = large || magic.SequenceEqual("RAGSHR01"u8);
            if ((!shared && !magic.SequenceEqual("RAGPOSE1"u8)) || reader.UInt() != (large ? 37u : 1u))
                throw new RigidBodyException("RAGDOLL_SNAPSHOT_FORMAT");
            var fingerprint = reader.Bytes(32); RigidWorldScaleProfile? profile = null;
            if (large)
            {
                profile = ReadLargeSharedHeader(ref reader);
                if (!fingerprint.SequenceEqual(LargeSharedFingerprint(profile.Value))) throw new RigidBodyException("RAGDOLL_SNAPSHOT_FORMAT");
            }
            else if (!fingerprint.SequenceEqual(shared ? SharedSnapshotFingerprint : SnapshotFingerprint))
                throw new RigidBodyException("RAGDOLL_SNAPSHOT_FORMAT");
            uint instance = reader.UInt(); ulong generation = reader.ULong(); var mode = (RagdollPoseMode)reader.UInt(); long weight = reader.Long();
            int bindingCount = reader.Count(MaximumBones), animationCount = reader.Count(MaximumBones);
            int sourceCount = reader.Count(MaximumBones), targetCount = reader.Count(MaximumBones);
            int childCapacity = large ? MaximumLargeSharedPhysicsSnapshotBytes : MaximumSnapshotBytes;
            int prototypeLength = reader.Count(childCapacity), physicsLength = reader.Count(childCapacity);
            long required = checked(68L * bindingCount + 108L * (animationCount + sourceCount + targetCount) + prototypeLength + physicsLength);
            if (reader.Remaining != required) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
            var bindings = new RagdollBoneBinding[bindingCount];
            for (int i = 0; i < bindings.Length; i++) bindings[i] = new(reader.UInt(), reader.UInt(), reader.UInt(), reader.Pose());
            var animation = reader.States(animationCount); var source = reader.States(sourceCount); var target = reader.States(targetCount);
            var prototype = RigidDynamicsWorld.Load(reader.Bytes(prototypeLength)); var physics = RigidDynamicsWorld.Load(reader.Bytes(physicsLength));
            if (large && (prototype.ScaleProfile != profile || physics.ScaleProfile != profile))
                throw new RigidBodyException("RAGDOLL_SCALE_PROFILE");
            if (reader.Remaining != 0) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
            var result = new RagdollPoseBridge(prototype, bindings, instance, shared, large)
            {
                _physics = physics, _animation = animation, _recoverySource = source, _recoveryTarget = target,
                _recoveryWeight = weight, Mode = mode, SimulationGeneration = generation
            };
            result.ValidateComplete();
            if (!result.Save().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("RAGDOLL_SNAPSHOT_CANONICAL");
            return result;
        }
        catch (OverflowException) { throw new RigidBodyException("RAGDOLL_SNAPSHOT_RANGE"); }
        catch (ArgumentException) { throw new RigidBodyException("RAGDOLL_SNAPSHOT_FORMAT"); }
    }

    /// <summary>Restores this same instance/mapping/prototype identity after complete validation. Failure keeps every old byte.</summary>
    public void Restore(ReadOnlySpan<byte> bytes)
    {
        var candidate = Load(bytes);
        if (candidate.InstanceId != InstanceId || candidate._sharedWorldEnabled != _sharedWorldEnabled
            || candidate._largeSharedWorldEnabled != _largeSharedWorldEnabled || !candidate._bindings.SequenceEqual(_bindings)
            || !candidate._prototypeSnapshot.AsSpan().SequenceEqual(_prototypeSnapshot))
            throw new RigidBodyException("RAGDOLL_RESTORE_IDENTITY");
        _physics = candidate._physics; _animation = candidate._animation; _recoverySource = candidate._recoverySource;
        _recoveryTarget = candidate._recoveryTarget; _recoveryWeight = candidate._recoveryWeight;
        Mode = candidate.Mode; SimulationGeneration = candidate.SimulationGeneration;
    }

    private static void WriteVector(BinaryWriter writer, PhysicsVector3 value)
    { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WritePose(BinaryWriter writer, FixedBonePose pose)
    {
        WriteVector(writer, pose.Position); writer.Write(pose.Orientation.XRaw); writer.Write(pose.Orientation.YRaw);
        writer.Write(pose.Orientation.ZRaw); writer.Write(pose.Orientation.WRaw);
    }
    private ref struct RagdollSnapshotReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _offset;
        internal readonly int Remaining => _data.Length - _offset;
        internal ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > Remaining) throw new RigidBodyException("RAGDOLL_SNAPSHOT_SIZE");
            var value = _data.Slice(_offset, count); _offset += count; return value;
        }
        internal uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        internal ulong ULong() => BinaryPrimitives.ReadUInt64LittleEndian(Bytes(8));
        internal long Long() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        internal int Count(int maximum)
        { uint count = UInt(); if (count > maximum) throw new RigidBodyException("RAGDOLL_SNAPSHOT_COUNT"); return (int)count; }
        internal PhysicsVector3 Vector() => new(Long(), Long(), Long());
        internal FixedBonePose Pose() => new(Vector(), new(Long(), Long(), Long(), Long()));
        internal FixedBoneState[] States(int count)
        {
            var states = new FixedBoneState[count];
            for (int i = 0; i < count; i++) states[i] = new(UInt(), Pose(), Vector(), Vector()); return states;
        }
    }
}
