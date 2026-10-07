using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    public const int MaximumActivitySnapshotBytes = MaximumShapeSnapshotBytes + 2048;
    private static byte[] ActivityFingerprint => SHA256.HashData(Encoding.UTF8.GetBytes(ActivityContractId + "|" + RigidShapeSweep.ContractId + "|" + Convert.ToHexString(ShapeFingerprint) + "|" + Convert.ToHexString(Fingerprint)));
    private static byte[] JointCcdFingerprint => SHA256.HashData([..ActivityFingerprint,..Encoding.UTF8.GetBytes(JointCcdContractId)]);
    private byte[] SaveActivity()
    {
        if (_sleepSettings is not null) ValidateActivity(_bodies, _sleepStates, Tick);
        var nested = SaveBaseline();
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Encoding.UTF8, true);
        w.Write(JointCcdProfile?"PHYCCD04"u8:"PHYACT03"u8); w.Write(JointCcdProfile?4u:3u); w.Write(JointCcdProfile?JointCcdFingerprint:ActivityFingerprint); w.Write(nested.Length); w.Write(_continuousBodies.Length); w.Write(nested);
        foreach (uint id in _continuousBodies) w.Write(id);
        w.Write(_sleepSettings is null ? (byte)0 : (byte)1);
        if (_sleepSettings is { } settings)
        {
            w.Write(settings.LinearThresholdRaw); w.Write(settings.AngularThresholdRaw); w.Write(settings.QuietTicks); w.Write(_sleepStates.Length);
            foreach (var state in _sleepStates) { w.Write(state.BodyId); w.Write(state.IslandId); w.Write(state.QuietTicks); w.Write(state.IsSleeping ? (byte)1 : (byte)0); }
        }
        w.Flush(); var payload = stream.ToArray();
        if (payload.Length + 32 > (CompoundHullProfileEnabled?MaximumCompoundHullActivitySnapshotBytes:MaximumActivitySnapshotBytes)) throw new RigidBodyException("ACTIVITY_SNAPSHOT_LENGTH");
        return [.. payload, .. SHA256.HashData(payload)];
    }
    private static RigidDynamicsWorld LoadActivity(ReadOnlySpan<byte> bytes, RigidStaticMeshCollider[]? meshContext = null, RigidCollisionConfiguration? collision = null,KinematicBodyMode[]? kinematics=null)
    {
        if (bytes.Length < 85 || bytes.Length > MaximumCompoundHullActivitySnapshotBytes) throw new RigidBodyException("ACTIVITY_SNAPSHOT_LENGTH");
        if (!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..])) throw new RigidBodyException("ACTIVITY_SNAPSHOT_HASH");
        var r = new DynamicsReader(bytes[..^32]);
        var magic=r.Bytes(8);bool jointCcd=magic.SequenceEqual("PHYCCD04"u8);
        if (!jointCcd&&!magic.SequenceEqual("PHYACT03"u8) || r.UInt() != (jointCcd?4u:3u) || !r.Bytes(32).SequenceEqual(jointCcd?JointCcdFingerprint:ActivityFingerprint)) throw new RigidBodyException("ACTIVITY_SNAPSHOT_FORMAT");
        int length = r.Count(MaximumCompoundHullSnapshotBytes), count = r.Count(64); var nestedBytes = r.Bytes(length);
        bool compoundHull=IsCompoundHullSnapshot(nestedBytes);
        if(bytes.Length>(compoundHull?MaximumCompoundHullActivitySnapshotBytes:MaximumActivitySnapshotBytes)
            ||length>(compoundHull?MaximumCompoundHullSnapshotBytes:MaximumShapeSnapshotBytes))throw new RigidBodyException("ACTIVITY_SNAPSHOT_LENGTH");
        if (nestedBytes.Length < 8 || nestedBytes[..8].SequenceEqual("PHYACT03"u8)||nestedBytes[..8].SequenceEqual("PHYCCD04"u8)) throw new RigidBodyException("ACTIVITY_SNAPSHOT_NESTED");
        var nested = LoadCore(nestedBytes, meshContext, collision,kinematics); var continuous = new uint[count]; uint previous = 0;
        for (int i = 0; i < count; i++) { continuous[i] = r.UInt(); if (continuous[i] <= previous) throw new RigidBodyException("ACTIVITY_SNAPSHOT_ORDER"); previous = continuous[i]; }
        // Legacy nested formats already own their CCD list; a shape v2 nested payload cannot.
        if (!nestedBytes[..8].SequenceEqual("PHYSHAP2"u8) && !nestedBytes[..8].SequenceEqual("PHYCVX29"u8) && !nestedBytes[..8].SequenceEqual("PHYCVX30"u8)
            && !continuous.SequenceEqual(nested._continuousBodies)) throw new RigidBodyException("ACTIVITY_SNAPSHOT_CCD");
        SleepSettings? settings = null; BodySleepState[] states = [];
        if (r.Flag())
        {
            settings = new(r.Raw(), r.Raw(), r.UInt()); int bodyCount = r.Count(64); states = new BodySleepState[bodyCount];
            for (int i = 0; i < bodyCount; i++) states[i] = new(r.UInt(), r.UInt(), r.UInt(), r.Flag());
        }
        if (r.Remaining != 0) throw new RigidBodyException("ACTIVITY_SNAPSHOT_FORMAT");
        var world = new RigidDynamicsWorld(nested._bodies, nested._planes, nested._settings, nested._joints, continuous, settings, meshContext, collision,kinematics?.Select(m=>m.Id));
        if (!world.ExtendedProfile || world.JointCcdProfile!=jointCcd) throw new RigidBodyException("ACTIVITY_SNAPSHOT_PROFILE");
        world._cache = nested._cache; world._jointStates = nested._jointStates; world.Tick = nested.Tick; world._sleepStates = states;
        world.ValidateState(world._bodies, world._cache, world._jointStates); world.ValidateActivity(world._bodies, states, world.Tick);
        if (!world.SaveWithoutMesh().AsSpan().SequenceEqual(bytes)) throw new RigidBodyException("ACTIVITY_SNAPSHOT_CANONICAL");
        return world;
    }
}
