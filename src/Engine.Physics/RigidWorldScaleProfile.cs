namespace Engine.Physics;

/// <summary>Explicit test-world capacity. Numerical ranges and solver budgets are unchanged.</summary>
public enum RigidWorldScaleProfile : uint { Test256 = 1, Test1024 = 2, Test4096 = 3 }

public readonly record struct RigidWorldScaleLimits(int Bodies, int Colliders, int Candidates,
    int Contacts, int PersistentContacts, int Triggers, int DisabledPairs, int SnapshotBytes);

public sealed partial class RigidDynamicsWorld
{
    public const string WorldScaleContractId = "physics-test256-body-input-ccd-kin256-plane16-mesh16-joint64-cache8192-collider288-pair41328-flat-fullstate-atomic-v31";
    public const int MaximumScaleSnapshotBytes = 8 * 1024 * 1024;
    public const int MaximumLargeScaleSnapshotBytes = 16 * 1024 * 1024;
    public const string LargeWorldScaleContractId = "physics-test1024-4096-colliderbodyplus32-candidate262144-contact65536-cache65536-trigger65536-disabled262144-joint64-flat16m-limits-atomic-v37";
    private readonly RigidWorldScaleProfile? _scaleProfile;
    public RigidWorldScaleProfile? ScaleProfile => _scaleProfile;
    public bool ScaleProfileEnabled => _scaleProfile is not null;
    public RigidWorldScaleLimits ScaleLimits => GetScaleLimits(_scaleProfile);
    public bool LargeScaleProfileEnabled => _scaleProfile is RigidWorldScaleProfile.Test1024 or RigidWorldScaleProfile.Test4096;
    public int BodyCapacity => ScaleLimits.Bodies;
    public int ColliderCapacity => BodyCapacity + RigidContactWorld.MaximumPlanes + MaximumMeshColliders;
    public int CandidateCapacity => ScaleLimits.Candidates;
    public int ContactCapacity => ScaleLimits.Contacts;
    public int ContactCacheCapacity => ScaleLimits.PersistentContacts;
    public int TriggerCapacity => ScaleLimits.Triggers;
    public int DisabledPairCapacity => ScaleLimits.DisabledPairs;
    public int ScaleSnapshotByteCapacity => ScaleLimits.SnapshotBytes;
    internal int CollisionPairCapacity => TriggerCapacity;

    internal static int ScaleBodyCapacity(RigidWorldScaleProfile? profile) => GetScaleLimits(profile).Bodies;
    public static RigidWorldScaleLimits GetScaleLimits(RigidWorldScaleProfile? profile) => profile switch
    {
        null => new(64, 96, 4560, MaximumCache, MaximumCache, 4560, 4560, MaximumScaleSnapshotBytes),
        RigidWorldScaleProfile.Test256 => new(256, 288, 41328, MaximumCache, MaximumCache, 41328, 41328, MaximumScaleSnapshotBytes),
        RigidWorldScaleProfile.Test1024 => new(1024, 1056, 262144, 65536, 65536, 65536, 262144, MaximumLargeScaleSnapshotBytes),
        RigidWorldScaleProfile.Test4096 => new(4096, 4128, 262144, 65536, 65536, 65536, 262144, MaximumLargeScaleSnapshotBytes),
        _ => throw new RigidBodyException("WORLD_SCALE_PROFILE")
    };
}
