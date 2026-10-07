namespace Engine.Physics;

/// <summary>Explicit test-world capacity. Numerical ranges and solver budgets are unchanged.</summary>
public enum RigidWorldScaleProfile : uint { Test256 = 1 }

public sealed partial class RigidDynamicsWorld
{
    public const string WorldScaleContractId = "physics-test256-body-input-ccd-kin256-plane16-mesh16-joint64-cache8192-collider288-pair41328-flat-fullstate-atomic-v31";
    public const int MaximumScaleSnapshotBytes = 8 * 1024 * 1024;
    private readonly RigidWorldScaleProfile? _scaleProfile;
    public RigidWorldScaleProfile? ScaleProfile => _scaleProfile;
    public bool ScaleProfileEnabled => _scaleProfile is not null;
    public int BodyCapacity => ScaleBodyCapacity(_scaleProfile);
    public int ColliderCapacity => BodyCapacity + RigidContactWorld.MaximumPlanes + MaximumMeshColliders;
    internal int CollisionPairCapacity => ScaleProfileEnabled ? 41328 : RigidCollisionConfiguration.MaximumPairs;

    internal static int ScaleBodyCapacity(RigidWorldScaleProfile? profile) => profile switch
    {
        null => RigidContactWorld.MaximumBodies,
        RigidWorldScaleProfile.Test256 => 256,
        _ => throw new RigidBodyException("WORLD_SCALE_PROFILE")
    };
}
