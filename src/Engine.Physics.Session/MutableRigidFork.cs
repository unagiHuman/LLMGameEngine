using Engine.Simulation;

namespace Engine.Physics.Session;

public sealed partial class MutableRigidSession
{
    /// <summary>Creates an independent owner with the same accepted state, full
    /// handles and pending FIFO. Immutable component values may be shared.</summary>
    public MutableRigidSession Fork()
    {
        Outside();
        return new(this);
    }

    // Only Fork can enter with an accepted Session. The external constructor
    // and snapshot Load retain their complete validation paths.
    private MutableRigidSession(MutableRigidSession accepted)
    {
        _ecs = accepted._ecs.Fork();
        _physics = accepted._physics.Fork();
        _fixedBindings = (PhysicsEntityBinding[])accepted._fixedBindings.Clone();
        _lineage = (byte[])accepted._lineage.Clone();
        _jointTopology = accepted._jointTopology;
        _authoringTopology = accepted._authoringTopology;
        _editableController = accepted._editableController;
        _scaleLimits = accepted._scaleLimits;
        _jointLifetimes = new Dictionary<uint, ulong>(accepted._jointLifetimes);
        _nextJointGeneration = accepted._nextJointGeneration;
        _pending = new Command[accepted._pending.Length];
        for (int i = 0; i < _pending.Length; i++)
        {
            var command = accepted._pending[i];
            var entity = command.Ecs.Entity;
            var ecsCommand = command.Ecs with
            {
                Entity = entity is null ? null : new EcsEntityDefinition(entity.Id, entity.Name, entity.Components)
            };
            _pending[i] = command with
            {
                Ecs = ecsCommand,
                Body = command.Body is null ? null : (byte[])command.Body.Clone()
            };
        }
    }
}
