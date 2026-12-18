namespace Engine.Physics;

/// <summary>First actual constructor/profile rejection. Code and Message equal the throwing API's diagnostics.
/// This is authoring preflight, not a promise that a future force or contact cannot exceed runtime limits.</summary>
public sealed record RigidProfileValidation(bool IsValid, string? Code, string? Message);

public sealed partial class RigidDynamicsWorld
{
    private string ProfileDescription =>
        $"manifold={ContactManifoldCcdProfile}; stabilizationV19={_stabilizationV19Enabled}; continuousBodies=[{string.Join(',', _continuousBodies)}]; kinematic={KinematicProfile}; pendingKinematicTargets={_pendingKinematicTargets.Length}; sleep={_sleepSettings is not null}; meshes={_meshes.Length}; advancedJoints={_jointTypesProfileEnabled}; execution={_controllerExecutionPolicy}; bodies=[{string.Join(',', _bodies.Select(b => b.State.Definition.Id + ":" + (b.Geometry?.ShapeKind.ToString() ?? b.State.Definition.Shape.ToString())))}]";

    /// <summary>Validate one body's shape, pose, mass and angular speed with the same production checks as World construction.
    /// 2026-12-18: authored angular speed above 16 rad/s is rejected at entry
    /// (RIGID_ANGULAR_SPEED). Solver and integration results are limited to 16 rad/s.
    /// Static body velocity/momentum restrictions also apply.</summary>
    public static RigidProfileValidation ValidateBody(ContactBody body)
    {
        try { RigidContactSolver.Validate(body); return new(true, null, null); }
        catch (RigidBodyException e) { return new(false, e.Code, e.Message); }
    }

    /// <summary>Preflight the exact World constructor and optional v19/body-state-change contracts without adopting a world,
    /// stepping simulation, changing inputs or relaxing limits. Returns the first production diagnostic.
    /// v19 requires manifold CCD, zero restitution, no meshes and dynamic Sphere/Box/Capsule.
    /// Body-state changes require the discrete primitive legacy profile; see the diagnostic for active combinations.</summary>
    public static RigidProfileValidation ValidateConfiguration(IEnumerable<ContactBody> bodies,
        IEnumerable<RigidPlane>? planes = null, DynamicsSettings settings = default,
        IEnumerable<JointDefinition>? joints = null, IEnumerable<uint>? continuousBodies = null,
        SleepSettings? sleep = null, IEnumerable<RigidStaticMeshCollider>? meshes = null,
        RigidCollisionConfiguration? collision = null, IEnumerable<uint>? kinematicBodies = null,
        bool contactManifoldCcd = false, IEnumerable<ColliderMaterialBinding>? materials = null,
        bool jointTypes = false, RigidWorldScaleProfile? scaleProfile = null,
        bool stabilizationV19 = false, bool requireBodyStateChanges = false)
    {
        try
        {
            var candidate = new RigidDynamicsWorld(bodies, planes, settings, joints, continuousBodies, sleep,
                meshes, collision, kinematicBodies, contactManifoldCcd, materials, jointTypes, scaleProfile);
            if (stabilizationV19)
            {
                candidate._stabilizationV19Enabled = true;
                candidate.ValidateStabilizationV19Profile();
            }
            if (requireBodyStateChanges) candidate.ValidateBodyStateChangeProfile();
            return new(true, null, null);
        }
        catch (RigidBodyException e) { return new(false, e.Code, e.Message); }
    }
}
