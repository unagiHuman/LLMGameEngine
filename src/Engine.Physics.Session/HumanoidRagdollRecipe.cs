using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Session;

public enum HumanoidRagdollBone : uint
{
    Pelvis = 1, Chest, Head,
    LeftUpperArm, LeftLowerArm, LeftHand,
    RightUpperArm, RightLowerArm, RightHand,
    LeftUpperLeg, LeftLowerLeg, LeftFoot,
    RightUpperLeg, RightLowerLeg, RightFoot
}

/// <summary>
/// An inspectable, immutable 15-body / 14-joint test mannequin in a T pose.
/// Its height is about 2.25m: the current minimum primitive radius is 1/8m.
/// Masses total 63kg; adjacent pairs are disabled and other self collisions remain enabled.
/// Feet use rounded horizontal capsules with the same 1/4m width/height and 1/2m length as their proxy bounds.
/// Four elbows/knees are limited hinges; other joints are ball sockets.
/// This recipe opts into DiscreteJointPosition64 for ordinary solving with the existing row32 fallback.
/// It does not certify CCD, stabilized/Controller projection, get-up AI or an imported rig.
/// </summary>
public sealed class HumanoidRagdollRecipe
{
    public const string ContractId = "ragdoll-humanoid15-ball10-hinge4-roundedcapsulefeet-test225cm-mass63-fixed-root-discreteposition64-row32fallback-v1";
    public const int BodyCount = 15, JointCount = 14;
    private const long S = Fix64.Scale;
    private readonly ContactBody[] _bodies;
    private readonly JointDefinition[] _joints;
    private readonly RagdollBoneBinding[] _bindings;
    public uint InstanceId { get; }
    /// <summary>The pelvis COM and pelvis bone frame, in world space.</summary>
    public FixedBonePose RootWorldPose { get; }
    public ContactBody[] Bodies => (ContactBody[])_bodies.Clone();
    public JointDefinition[] Joints => (JointDefinition[])_joints.Clone();
    public RagdollBoneBinding[] BoneBindings => (RagdollBoneBinding[])_bindings.Clone();
    public RigidCollisionConfiguration CollisionConfiguration { get; }
    public FixedBoneState[] BindWorldBoneStates => RagdollPoseBridge.Capture(_bodies, _bindings);

    private HumanoidRagdollRecipe(uint instanceId, FixedBonePose root, ContactBody[] bodies,
        JointDefinition[] joints, RagdollBoneBinding[] bindings)
    {
        InstanceId = instanceId; RootWorldPose = root; _bodies = bodies; _joints = joints; _bindings = bindings;
        CollisionConfiguration = new(disabledPairs: joints.Select(j => new DisabledCollisionPair(j.BodyA, j.BodyB)));
    }

    /// <summary>Body IDs are firstBodyId..+14; joint IDs are firstJointId..+13. No allocator is owned.</summary>
    public static HumanoidRagdollRecipe Create(uint firstBodyId, uint firstJointId,
        FixedBonePose rootWorldPose, uint instanceId = 1)
    {
        if (instanceId == 0 || firstBodyId == 0 || firstBodyId > uint.MaxValue - (BodyCount - 1)
            || firstJointId == 0 || firstJointId > uint.MaxValue - (JointCount - 1))
            throw new RigidBodyException("RAGDOLL_RECIPE_ID");
        RagdollFixedMath.ValidatePose(rootWorldPose, 1024 * S);
        var bodies = new List<ContactBody>(BodyCount); var bindings = new List<RagdollBoneBinding>(BodyCount);
        var joints = new List<JointDefinition>(JointCount);
        // This constant is the nearest Q32.32 sqrt(1/2), not a runtime float conversion.
        var leftArm = new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500);
        var rightArm = new PhysicsQuaternion(0, 0, -3_037_000_500, 3_037_000_500);
        var footRotation = new PhysicsQuaternion(3_037_000_500, 0, 0, 3_037_000_500);
        void Body(HumanoidRagdollBone bone, HumanoidRagdollBone? parent, long mass, RigidGeometry geometry,
            PhysicsVector3 center, PhysicsVector3 boneOffset, PhysicsQuaternion? localRotation = null,
            PhysicsQuaternion? boneLocalRotation = null)
        {
            var pose = RagdollFixedMath.Compose(rootWorldPose, new(center, localRotation ?? PhysicsQuaternion.Identity));
            uint id = firstBodyId + (uint)bone - 1;
            bodies.Add(RigidShapeMassProperties.CreateBody(id, mass, geometry, pose.Position, orientation: pose.Orientation));
            bindings.Add(new((uint)bone, parent is null ? 0 : (uint)parent.Value, id,
                new(boneOffset, boneLocalRotation ?? PhysicsQuaternion.Identity)));
        }
        Body(HumanoidRagdollBone.Pelvis, null, 10 * S, RigidGeometry.Box(new(S / 5, 3 * S / 20, S / 8)), default, default);
        Body(HumanoidRagdollBone.Chest, HumanoidRagdollBone.Pelvis, 14 * S,
            RigidGeometry.Capsule(S / 5, S / 10), new(0, 3 * S / 10, 0), new(0, -3 * S / 20, 0));
        Body(HumanoidRagdollBone.Head, HumanoidRagdollBone.Chest, 4 * S,
            RigidGeometry.Sphere(7 * S / 40), new(0, 3 * S / 4, 0), new(0, -7 * S / 40, 0));
        foreach (bool left in new[] { true, false })
        {
            long side = left ? -1 : 1; var rotation = left ? leftArm : rightArm;
            var upper = left ? HumanoidRagdollBone.LeftUpperArm : HumanoidRagdollBone.RightUpperArm;
            var lower = left ? HumanoidRagdollBone.LeftLowerArm : HumanoidRagdollBone.RightLowerArm;
            var hand = left ? HumanoidRagdollBone.LeftHand : HumanoidRagdollBone.RightHand;
            Body(upper, HumanoidRagdollBone.Chest, 3 * S, RigidGeometry.Capsule(S / 8, S / 8),
                new(side * 2 * S / 5, 9 * S / 20, 0), new(0, -S / 5, 0), rotation);
            Body(lower, upper, 2 * S, RigidGeometry.Capsule(S / 8, S / 10),
                new(side * 17 * S / 20, 9 * S / 20, 0), new(0, -9 * S / 40, 0), rotation);
            Body(hand, lower, S, RigidGeometry.Sphere(S / 8),
                new(side * 19 * S / 16, 9 * S / 20, 0), new(0, -S / 8, 0), rotation);
            var thigh = left ? HumanoidRagdollBone.LeftUpperLeg : HumanoidRagdollBone.RightUpperLeg;
            var calf = left ? HumanoidRagdollBone.LeftLowerLeg : HumanoidRagdollBone.RightLowerLeg;
            var foot = left ? HumanoidRagdollBone.LeftFoot : HumanoidRagdollBone.RightFoot;
            Body(thigh, HumanoidRagdollBone.Pelvis, 6 * S, RigidGeometry.Capsule(3 * S / 20, 3 * S / 20),
                new(side * 3 * S / 16, -3 * S / 8, 0), new(0, 11 * S / 40, 0));
            Body(calf, thigh, 4 * S, RigidGeometry.Capsule(S / 8, 3 * S / 20),
                new(side * 3 * S / 16, -7 * S / 8, 0), new(0, 9 * S / 40, 0));
            Body(foot, calf, 3 * S / 2, RigidGeometry.Capsule(S / 8, S / 8),
                new(side * 3 * S / 16, -6 * S / 5, S / 8), new(0, -S / 8, -S / 10), footRotation,
                footRotation.Conjugate());
        }
        bodies.Sort((a, b) => a.State.Definition.Id.CompareTo(b.State.Definition.Id));
        bindings.Sort((a, b) => a.BoneId.CompareTo(b.BoneId));
        var byBone = bindings.ToDictionary(b => b.BoneId); var byBody = bodies.ToDictionary(b => b.State.Definition.Id);
        foreach (var binding in bindings.Where(b => b.ParentBoneId != 0))
        {
            var parent = byBone[binding.ParentBoneId]; var a = byBody[parent.BodyId]; var b = byBody[binding.BodyId];
            var childBoneWorld = RagdollFixedMath.Compose(new(b.State.Position, b.State.Orientation), binding.BodyLocalBonePose);
            var anchorA = a.State.Orientation.Conjugate().Rotate(childBoneWorld.Position - a.State.Position);
            bool hinge = binding.BoneId is (uint)HumanoidRagdollBone.LeftLowerArm or (uint)HumanoidRagdollBone.RightLowerArm
                or (uint)HumanoidRagdollBone.LeftLowerLeg or (uint)HumanoidRagdollBone.RightLowerLeg;
            bool arm = binding.BoneId is (uint)HumanoidRagdollBone.LeftLowerArm or (uint)HumanoidRagdollBone.RightLowerArm;
            var axis = rootWorldPose.Orientation.Rotate(arm ? PhysicsVector3.UnitZ : PhysicsVector3.UnitX);
            var reference = rootWorldPose.Orientation.Rotate(PhysicsVector3.UnitY);
            var joint = new JointDefinition(firstJointId + (uint)joints.Count, hinge ? JointKind.Hinge : JointKind.BallSocket,
                a.State.Definition.Id, b.State.Definition.Id, anchorA, binding.BodyLocalBonePose.Position,
                hinge ? a.State.Orientation.Conjugate().Rotate(axis) : default,
                hinge ? b.State.Orientation.Conjugate().Rotate(axis) : default,
                hinge ? a.State.Orientation.Conjugate().Rotate(reference) : default,
                hinge ? b.State.Orientation.Conjugate().Rotate(reference) : default,
                LowerAngleRaw: 0, UpperAngleRaw: hinge ? 3 * RigidJointSolver.PiRaw / 4 : 0, LimitEnabled: hinge);
            RigidJointSolver.Validate(joint, a, b); joints.Add(joint);
        }
        return new(instanceId, rootWorldPose, bodies.ToArray(), joints.ToArray(), bindings.ToArray());
    }

    /// <summary>False keeps the legacy16 iteration budget; this full mannequin requires the explicit64 profile for its tested floor case.</summary>
    public RigidDynamicsWorld CreateWorld(DynamicsSettings? settings = null, IEnumerable<RigidPlane>? planes = null,
        bool discreteJointPosition64 = true)
    {
        var world = new RigidDynamicsWorld(_bodies, planes, settings ?? new(new(0, -4 * S, 0), 0, S / 2, true),
            joints: _joints, collision: CollisionConfiguration);
        return discreteJointPosition64 ? world.WithDiscreteJointPosition64() : world;
    }

    public RagdollPoseBridge CreateBridge(DynamicsSettings? settings = null, IEnumerable<RigidPlane>? planes = null,
        bool discreteJointPosition64 = true)
        => new(CreateWorld(settings, planes, discreteJointPosition64), _bindings, InstanceId);
}
