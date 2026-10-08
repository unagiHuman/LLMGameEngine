using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>Fresh swept Sphere indices built in the last successful Tick. Not saved.</summary>
    public long LastRawSphereCcdIndexBuildCount { get; private set; }
    /// <summary>Actual swept Sphere queries in the last successful Tick. Not saved.</summary>
    public long LastRawSphereCcdQueryCount { get; private set; }
    /// <summary>Merged Sphere/Box candidate IDs before self/filter guards, in the last successful Tick. Not saved.</summary>
    public long LastRawSphereCcdCandidateCount { get; private set; }
    /// <summary>Body Sphere/Box Sweep calls on the candidate route in the last successful Tick. Plane calls are excluded. Not saved.</summary>
    public long LastRawSphereCcdNarrowPhaseCount { get; private set; }

    private long _rawSphereCcdIndexBuildCount, _rawSphereCcdQueryCount;
    private long _rawSphereCcdCandidateCount, _rawSphereCcdNarrowPhaseCount;

    private void ResetRawSphereCcdCounters()
    {
        _rawSphereCcdIndexBuildCount = _rawSphereCcdQueryCount = 0;
        _rawSphereCcdCandidateCount = _rawSphereCcdNarrowPhaseCount = 0;
    }
    private void PublishRawSphereCcdCounters()
    {
        LastRawSphereCcdIndexBuildCount = _rawSphereCcdIndexBuildCount;
        LastRawSphereCcdQueryCount = _rawSphereCcdQueryCount;
        LastRawSphereCcdCandidateCount = _rawSphereCcdCandidateCount;
        LastRawSphereCcdNarrowPhaseCount = _rawSphereCcdNarrowPhaseCount;
    }

    private bool RawSphereCcdCandidateProfile(ContactBody[] candidate)
    {
        if (RigidSolverPreparationPolicy.Legacy || _continuousBodies.Length == 0
            || _scaleProfile is not RigidWorldScaleProfile.Test1024 and not RigidWorldScaleProfile.Test4096
            || _joints.Length != 0 || _jointStates.Length != 0 || _meshes.Length != 0
            || _kinematicBodies.Length != 0 || _pendingKinematicTargets.Length != 0
            || ContactManifoldCcdProfile || _stabilizationV19Enabled || _jointTypesProfileEnabled
            || _discreteJointPosition64Enabled || _convergedJointPosition64Enabled || _coupledJointPosition64Enabled
            || _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy || _controllerContactRecovery
            || _jointControllerContactRecovery || _integratedYawRates.Length != 0 || _coupledAngularRates.Length != 0)
            return false;
        foreach (var body in candidate)
            if (body.Geometry is not null || body.IsKinematic || body.KinematicYawRateRaw != 0
                || body.KinematicAngularVelocity != default || body.CoupledControllerContext
                || body.State.Definition.Shape is not RigidShape.Sphere and not RigidShape.Box)
                return false;
        return true;
    }
}

// An impact-round-local index, never an accepted pose/velocity receipt. All raw
// current states have passed the original strict validation before Drift; raw
// velocity/impact Apply and PoseDrift preserve that success after every write.
// |v_i| <= 32*S and 0 <= duration <= S/256 give |delta_i| <= S/8. Endpoint
// arithmetic plus the maximum raw radius (8*S) is safe even when a FUTURE pose
// exceeds the authoring position limit. Only the old PoseDrift validates it.
internal sealed class RigidRawSphereCcdCandidates
{
    private readonly RigidSpatialIndex _sphereIndex;
    private readonly uint[] _boxIds;
    private readonly Fix64 _time;

    internal RigidRawSphereCcdCandidates(ContactBody[] bodies, long durationRaw)
    {
        _time = Fix64.FromRaw(durationRaw);
        var spheres = bodies.Where(body => body.State.Definition.Shape == RigidShape.Sphere).ToArray();
        _boxIds = bodies.Where(body => body.State.Definition.Shape == RigidShape.Box)
            .Select(body => body.State.Definition.Id).Order().ToArray();
        // Its ordinary witness omits velocity, so this index must be NEW at
        // every impact round. It is never Sync'ed with another round or Tick.
        _sphereIndex = new RigidSpatialIndex(body => SweptBounds(body, _time));
        _sphereIndex.Sync(spheres);
    }

    internal PhysicsAabb BoundsFor(uint id) => _sphereIndex.BoundsFor(id);

    internal uint[] QueryTargets(ContactBody moving)
    {
        // EnteringRoot uses a floored sqrt: an accepted numerator <= a*S
        // implies the true entering root is <= 1. Thus every old true-radius or
        // radius+4096 band hit has closed overlap of these complete path boxes.
        // All Box IDs remain, preserving old validation/rejection even far away.
        var spheres = _sphereIndex.Query(SweptBounds(moving, _time, RigidSweep.ContactBandRaw));
        if (_boxIds.Length == 0) return spheres;
        var merged = new uint[spheres.Length + _boxIds.Length];
        int sphere = 0, box = 0, next = 0;
        while (sphere < spheres.Length && box < _boxIds.Length)
            merged[next++] = spheres[sphere] < _boxIds[box] ? spheres[sphere++] : _boxIds[box++];
        while (sphere < spheres.Length) merged[next++] = spheres[sphere++];
        while (box < _boxIds.Length) merged[next++] = _boxIds[box++];
        return merged;
    }

    private static PhysicsAabb SweptBounds(ContactBody body, Fix64 time, long expansion = 0)
    {
        var start = body.State.Position;
        var delta = body.IsStatic ? default : body.State.Velocity * time;
        var end = start + delta;
        long radius = body.State.Definition.Dimensions.XRaw + expansion;
        return new(new(Math.Min(start.XRaw, end.XRaw) - radius,
                Math.Min(start.YRaw, end.YRaw) - radius, Math.Min(start.ZRaw, end.ZRaw) - radius),
            new(Math.Max(start.XRaw, end.XRaw) + radius,
                Math.Max(start.YRaw, end.YRaw) + radius, Math.Max(start.ZRaw, end.ZRaw) + radius));
    }
}
