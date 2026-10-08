using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // Owned by one StepCandidate only. Serial phases and each concurrent island
    // have distinct buffers; the next substep can reuse them only after all jobs
    // drained. Nothing survives a Step or participates in saved authority.
    private sealed class VelocitySolveWorkspace
    {
        internal VelocityPhaseWorkspace Serial { get; } = new();
        private readonly List<VelocityPhaseWorkspace> _islands = [];
        internal VelocityPhaseWorkspace Island(int index)
        {
            while (_islands.Count <= index) _islands.Add(new());
            return _islands[index];
        }
    }

    private sealed class VelocityPhaseWorkspace
    {
        internal RigidBodyMathPreparation? BodyMath;
        internal Fix64[] NormalMetrics { get; private set; } = [];
        internal RigidFrictionSolver.PreparedMetric[] FrictionMetrics { get; private set; } = [];
        private RigidJointSolver.VelocityPreparation?[] _jointPreparations = [];
        internal RigidJointSolver.VelocityPreparation?[]? Begin(int contactCount, int jointCount, bool prepareJoints)
        {
            if (NormalMetrics.Length < contactCount)
            {
                NormalMetrics = new Fix64[contactCount];
                FrictionMetrics = new RigidFrictionSolver.PreparedMetric[contactCount];
            }
            else
            {
                Array.Clear(NormalMetrics, 0, contactCount);
                Array.Clear(FrictionMetrics, 0, contactCount);
            }
            if (!prepareJoints) return null;
            if (_jointPreparations.Length < jointCount)
            {
                var resized = new RigidJointSolver.VelocityPreparation?[jointCount];
                _jointPreparations.CopyTo(resized, 0); _jointPreparations = resized;
            }
            for (int i = 0; i < jointCount; i++) _jointPreparations[i]?.BeginPhase();
            return _jointPreparations;
        }
    }
}
