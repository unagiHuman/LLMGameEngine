using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Physics.Session;

/// <summary>Shared authoring boundary for explicitly selected character-controller modes.
/// Implementations retain their own numeric constraints and reject unsupported commands.</summary>
public interface IControllerSceneAuthoring
{
    RigidDynamicsWorld Physics { get; }
    EcsEntityState[] Entities { get; }
    PhysicsEntityBinding[] PhysicsBindings { get; }
    MutableJointBinding[] JointBindings { get; }
    EcsEntityState Get(EntityId entity);
    EcsEntityState Get(EcsEntityHandle handle);
    uint GetColliderId(EntityId entity);
    MutableJointHandle GetJointHandle(uint id);
    void QueueCreateBody(EcsEntityDefinition entity, BodyTopologyAddition addition);
    void QueueDestroy(EcsEntityHandle handle);
    void QueueCreatePlane(EcsEntityDefinition entity, PlaneTopologyAddition addition);
    void QueueCreateMesh(EcsEntityDefinition entity, MeshTopologyAddition addition);
    void QueueDestroyTerrain(EcsEntityHandle handle);
    void QueueEditBody(EcsEntityHandle handle, RigidPrimitiveDefinition expected, RigidPrimitiveDefinition replacement);
    void QueueCreateJoint(JointDefinition definition, EcsEntityHandle bodyA, EcsEntityHandle bodyB);
    void QueueDestroyJoint(MutableJointHandle handle);
    void ClearCommands();
}

/// <summary>Capabilities describe an explicit mode, never an automatic solver fallback.</summary>
public sealed record ControllerCapabilities(bool Walk, bool Jump, bool Steps, bool TranslationPlatforms,
    bool YawPlatforms, bool DynamicPush, bool Joints, bool SceneEditing)
{
    public static ControllerCapabilities Locomotion { get; } = new(true, true, true, true, false, false, false, true);
    public static ControllerCapabilities Integrated { get; } = new(true, true, true, true, true, true, true, true);
    public static ControllerCapabilities Dynamic { get; } = new(true, false, false, false, false, true, false, true);
    public static ControllerCapabilities Joint { get; } = new(true, false, false, false, false, true, true, true);
    public static ControllerCapabilities YawCarry { get; } = new(false, false, false, false, true, false, false, false);
}
