using Engine.Contracts;

namespace Engine.Physics.Session;

public readonly record struct PhysicsEntityBinding(EntityId EntityId, uint ColliderId);
public readonly record struct PhysicsEntityControllerInput(EntityId EntityId, CapsuleControllerInput Input);
public readonly record struct PhysicsEntityKinematicTarget(EntityId EntityId, PhysicsVector3 Position, PhysicsQuaternion Orientation);
public enum PhysicsEntityColliderKind : uint { Body = 1, Plane = 2, Mesh = 3 }
public readonly record struct PhysicsEntityPose(EntityId EntityId, uint ColliderId, PhysicsEntityColliderKind Kind,
    PhysicsVector3 Position, PhysicsQuaternion Orientation, PhysicsVector3 Velocity, bool IsKinematic);
public readonly record struct PhysicsEntityTriggerEvent(long Tick, EntityId EntityA, EntityId EntityB,
    uint ColliderA, uint ColliderB, TriggerEventKind Kind);
public readonly record struct PhysicsSessionStepResult(CapsuleControllerStepResult Controller,
    PhysicsEntityPose[] Poses, PhysicsEntityTriggerEvent[] TriggerEvents);

/// <summary>Fixed entity identities over an independently owned controller and its complete world.</summary>
public sealed partial class PhysicsSession
{
    public const string ContractId = "physics-session-fixed96-entityuuid36-controller64-pending-fullsave-v10";
    public const int MaximumBindings = 96;
    private CapsuleControllerWorld _controller;
    private readonly PhysicsEntityBinding[] _bindings;
    private readonly Dictionary<EntityId, uint> _colliders;
    private readonly Dictionary<uint, EntityId> _entities;
    public PhysicsEntityBinding[] Bindings => (PhysicsEntityBinding[])_bindings.Clone();
    public CapsuleControllerWorld Controller => CapsuleControllerWorld.Load(_controller.Save());
    public EntityId ControllerEntity => GetEntity(_controller.Settings.BodyId);
    public EntityId? GroundEntity => _controller.State.Grounded ? GetEntity(_controller.State.GroundId) : null;
    public long Tick => _controller.Tick;
    public PhysicsEntityControllerInput? PendingInput => _controller.PendingInput is { } input ? new(ControllerEntity, input) : null;
    public PhysicsEntityKinematicTarget[] PendingKinematicTargets => _controller.World.PendingKinematicTargets
        .Select(t => new PhysicsEntityKinematicTarget(GetEntity(t.BodyId), t.Position, t.Orientation))
        .OrderBy(t => t.EntityId).ToArray();
    /// <summary>Current body and mesh poses in ordinal entity UUID order. Planes have no finite pose.</summary>
    public PhysicsEntityPose[] Poses => CapturePoses(_controller);

    public PhysicsSession(CapsuleControllerWorld controller, IEnumerable<PhysicsEntityBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(controller); ArgumentNullException.ThrowIfNull(bindings);
        _controller = CapsuleControllerWorld.Load(controller.Save());
        _bindings = bindings.Take(MaximumBindings + 1).OrderBy(b => b.EntityId).ToArray();
        if (_bindings.Length == 0 || _bindings.Length > MaximumBindings) throw new RigidBodyException("SESSION_BINDING_COUNT");
        _colliders = new(); _entities = new();
        var world = _controller.World;
        var known = world.Bodies.Select(b => b.State.Definition.Id).Concat(world.Planes.Select(p => p.Id)).Concat(world.Meshes.Select(m => m.Id)).ToHashSet();
        foreach (var binding in _bindings)
        {
            if (!binding.EntityId.IsValid) throw new RigidBodyException("SESSION_ENTITY_ID");
            if (binding.ColliderId == 0) throw new RigidBodyException("SESSION_COLLIDER_ID");
            if (_colliders.ContainsKey(binding.EntityId) || _entities.ContainsKey(binding.ColliderId)) throw new RigidBodyException("SESSION_BINDING_DUPLICATE");
            if (!known.Contains(binding.ColliderId)) throw new RigidBodyException("SESSION_COLLIDER_UNKNOWN");
            _colliders.Add(binding.EntityId, binding.ColliderId); _entities.Add(binding.ColliderId, binding.EntityId);
        }
        if (known.Count != _bindings.Length) throw new RigidBodyException("SESSION_BINDING_COVERAGE");
    }
    public EntityId GetEntity(uint colliderId)
        => _entities.TryGetValue(colliderId, out var entity) ? entity : throw new RigidBodyException("SESSION_COLLIDER_UNKNOWN");
    public uint GetColliderId(EntityId entityId)
    {
        if (!entityId.IsValid) throw new RigidBodyException("SESSION_ENTITY_ID");
        return _colliders.TryGetValue(entityId, out uint collider) ? collider : throw new RigidBodyException("SESSION_ENTITY_UNKNOWN");
    }
    public PhysicsEntityPose GetPose(EntityId entityId)
    {
        uint id = GetColliderId(entityId); var world = _controller.World;
        foreach (var body in world.Bodies) if (body.State.Definition.Id == id) return Pose(entityId, body);
        foreach (var mesh in world.Meshes) if (mesh.Id == id) return Pose(entityId, mesh);
        throw new RigidBodyException("SESSION_PLANE_POSE");
    }
    public void SetInput(EntityId entityId, CapsuleControllerInput input)
    {
        if (GetColliderId(entityId) != _controller.Settings.BodyId) throw new RigidBodyException("SESSION_INPUT_ENTITY");
        var candidate = CapsuleControllerWorld.Load(_controller.Save()); candidate.SetInput(input); _controller = candidate;
    }
    public void SetKinematicTargets(IEnumerable<PhysicsEntityKinematicTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets); var batch = targets.Take(65).OrderBy(t => t.EntityId).ToArray();
        if (batch.Length > 64) throw new RigidBodyException("SESSION_TARGET_COUNT");
        var modes = _controller.World.KinematicBodies.ToHashSet(); var seen = new HashSet<EntityId>(); var mapped = new KinematicTarget[batch.Length];
        for (int i = 0; i < batch.Length; i++)
        {
            var target = batch[i]; uint id = GetColliderId(target.EntityId);
            if (!seen.Add(target.EntityId)) throw new RigidBodyException("SESSION_TARGET_DUPLICATE");
            if (id == _controller.Settings.BodyId || !modes.Contains(id)) throw new RigidBodyException("SESSION_TARGET_ENTITY");
            mapped[i] = new(id, target.Position, target.Orientation);
        }
        var candidate = CapsuleControllerWorld.Load(_controller.Save()); candidate.SetKinematicTargets(mapped); _controller = candidate;
    }
    public PhysicsSessionStepResult Step()
    {
        var candidate = CapsuleControllerWorld.Load(_controller.Save()); var controllerResult = candidate.Step();
        var poses = CapturePoses(candidate);
        // Preserve the original collider ordering and A/B meaning. Entity UUID
        // order controls registration and poses, never trigger pair orientation.
        var triggers = controllerResult.Dynamics.TriggerEvents.Select(e => new PhysicsEntityTriggerEvent(e.Tick,
            GetEntity(e.Pair.ColliderA), GetEntity(e.Pair.ColliderB), e.Pair.ColliderA, e.Pair.ColliderB, e.Kind)).ToArray();
        var result = new PhysicsSessionStepResult(controllerResult, poses, triggers);
        _controller = candidate; return result;
    }
    private PhysicsEntityPose[] CapturePoses(CapsuleControllerWorld controller)
    {
        var world = controller.World; var bodies = world.Bodies.ToDictionary(b => b.State.Definition.Id); var meshes = world.Meshes.ToDictionary(m => m.Id);
        var poses = new List<PhysicsEntityPose>(bodies.Count + meshes.Count);
        foreach (var binding in _bindings)
        {
            if (bodies.TryGetValue(binding.ColliderId, out var body)) poses.Add(Pose(binding.EntityId, body));
            else if (meshes.TryGetValue(binding.ColliderId, out var mesh)) poses.Add(Pose(binding.EntityId, mesh));
        }
        return poses.ToArray();
    }
    private static PhysicsEntityPose Pose(EntityId entity, ContactBody body)
        => new(entity, body.State.Definition.Id, PhysicsEntityColliderKind.Body, body.State.Position, body.State.Orientation, body.State.Velocity, body.IsKinematic);
    private static PhysicsEntityPose Pose(EntityId entity, RigidStaticMeshCollider mesh)
        => new(entity, mesh.Id, PhysicsEntityColliderKind.Mesh, mesh.Position, PhysicsQuaternion.Identity, default, false);
}
