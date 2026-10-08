using System.Security.Cryptography;
using System.Text;

namespace Engine.Physics;

public sealed partial class CapsuleControllerWorld
{
    public const string LargeContractId = "physics-controller-explicit-test1024-4096-upright-capsule-fixed-spherebox-plane-stagedstep64-pending-flat16m-limits-fullsave-v37";
    public const int MaximumLargeSnapshotBytes = RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes + 512;
    private const int LargeSnapshotHeaderBytes = 16;
    private readonly bool _largeWorldEnabled;

    public bool LargeWorldEnabled => _largeWorldEnabled;
    public RigidWorldScaleProfile? ScaleProfile => _world.ScaleProfile;
    public int BodyCapacity => _world.BodyCapacity;
    public int WorldSnapshotByteCapacity => _largeWorldEnabled ? RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes : RigidDynamicsWorld.MaximumKinematicSnapshotBytes;
    public int SnapshotByteCapacity => _largeWorldEnabled ? MaximumLargeSnapshotBytes : MaximumSnapshotBytes;

    /// <summary>Explicit larger standalone controller. Only one upright kinematic capsule
    /// and fixed Sphere/Box/Plane terrain are supported; the legacy constructor is unchanged.</summary>
    public static CapsuleControllerWorld CreateLargeWorld(RigidDynamicsWorld world, CapsuleControllerSettings settings)
        => new(world, settings, true);

    /// <summary>Validate and independently own a complete current large-controller state.</summary>
    public static CapsuleControllerWorld ResumeLarge(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        return new(RigidDynamicsWorld.Load(world.Save()), settings, state, pendingInput, true);
    }

    private static RigidWorldScaleProfile RequireLargeProfile(RigidWorldScaleProfile? profile)
        => profile is RigidWorldScaleProfile.Test1024 or RigidWorldScaleProfile.Test4096
            ? profile.Value : throw new RigidBodyException("CONTROLLER_SCALE_PROFILE");

    private void ValidateLargeTerrainProfile(RigidDynamicsWorld world, ContactBody[] bodies)
    {
        if (world.SleepConfiguration is not null || world.Meshes.Length != 0 || world.ContinuousBodies.Length != 0
            || world.ContactManifoldCcdProfile || !world.LargeStandaloneControllerPolicySupported
            || bodies.Any(b => b.State.Definition.Id != Settings.BodyId && (b.IsKinematic
                || (b.Geometry is { } geometry ? geometry.ShapeKind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box)
                    : b.State.Definition.Shape is not (RigidShape.Sphere or RigidShape.Box)))))
            throw new RigidBodyException("CONTROLLER_WORLD_PROFILE");
    }

    private static void WriteLargeControllerHeader(BinaryWriter writer, RigidWorldScaleProfile profile)
    {
        writer.Write((uint)profile); writer.Write(RigidDynamicsWorld.GetScaleLimits(profile).Bodies);
        writer.Write(RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes); writer.Write(MaximumLargeSnapshotBytes);
    }

    private static RigidWorldScaleProfile ReadLargeControllerHeader(ref ControllerReader reader)
    {
        var profile = RequireLargeProfile((RigidWorldScaleProfile)reader.UInt());
        if (reader.UInt() != RigidDynamicsWorld.GetScaleLimits(profile).Bodies
            || reader.UInt() != RigidDynamicsWorld.MaximumLargeScaleSnapshotBytes || reader.UInt() != MaximumLargeSnapshotBytes)
            throw new RigidBodyException("CONTROLLER_SCALE_LIMITS");
        return profile;
    }

    private static readonly byte[] LargeControllerFingerprintBase = SHA256.HashData(Encoding.UTF8.GetBytes(
        LargeContractId + "|" + RigidDynamicsWorld.LargeWorldScaleContractId + "|" + RigidDynamicsWorld.QueryContractId));
    private static byte[] LargeControllerFingerprint(RigidWorldScaleProfile profile)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(LargeControllerFingerprintBase); WriteLargeControllerHeader(writer, profile); writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
}

public sealed partial class RigidDynamicsWorld
{
    internal bool LargeStandaloneControllerPolicySupported => _controllerExecutionPolicy == ControllerExecutionPolicy.Legacy
        && !_controllerContactRecovery && !_jointControllerContactRecovery
        && _integratedYawRates.Length == 0 && _coupledAngularRates.Length == 0;
}
