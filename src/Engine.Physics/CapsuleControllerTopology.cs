namespace Engine.Physics;

public sealed partial class CapsuleControllerWorld
{
    public const string TopologyContractId = "controller-sametick-ownedworld-reprobe-clearsstep-keepshistory-pending-v15";

    /// <summary>Materialize an owned controller from an already complete current state.
    /// This validates Ground, step proof, velocity and pending input; it does not repair a snapshot.</summary>
    public static CapsuleControllerWorld Resume(RigidDynamicsWorld world, CapsuleControllerSettings settings,
        CapsuleControllerState state, CapsuleControllerInput? pendingInput = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        return new(RigidDynamicsWorld.Load(world.Save()), settings, state, pendingInput);
    }

    /// <summary>Apply a same-tick authoring boundary on an independent world.
    /// Effective changes discard the previous step certificate and probe the current
    /// support. Historical displacement/carry and pending input remain owned.</summary>
    public CapsuleControllerWorld WithTopologyChanges(RigidDynamicsWorld world, bool forceReprobe = false)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (world.Tick != Tick) throw new RigidBodyException("CONTROLLER_TOPOLOGY_TICK");
        if (world.Settings != _world.Settings) throw new RigidBodyException("CONTROLLER_TOPOLOGY_SETTINGS");
        if (_largeWorldEnabled && world.ScaleProfile != _world.ScaleProfile) throw new RigidBodyException("CONTROLLER_TOPOLOGY_PROFILE");
        var bytes = world.Save();
        // Exact numeric contents are required. A forced lifetime boundary must
        // still discard the step certificate even when all numeric bytes match.
        if (!forceReprobe && bytes.AsSpan().SequenceEqual(_world.Save()))
            return new(this);
        var candidate = RigidDynamicsWorld.Load(bytes); ValidateProfile(candidate);
        var query = QueryView(candidate); var body = Controller(candidate); ValidateClearance(query, body);
        var support = ProbeGround(query, body);
        var state = _state with
        {
            Grounded = support is not null,
            GroundId = support?.TargetId ?? 0,
            GroundNormal = support?.Normal ?? default,
            VerticalSpeedRaw = support is not null ? 0 : _state.VerticalSpeedRaw,
            Stepped = false,
            StepProgress = null
        };
        return new(candidate, Settings, state, _pendingInput, _largeWorldEnabled);
    }
}
