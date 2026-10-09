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
        internal RigidVelocityColumns? Columns;
        internal Fix64[] NormalMetrics { get; private set; } = [];
        internal RigidFrictionSolver.PreparedMetric[] FrictionMetrics { get; private set; } = [];
        // Zero is unresolved, positive is the candidate-local index plus one,
        // and -1 keeps an entire proxy contact on the original Read/Store path.
        internal int[] ContactBodyA { get; private set; } = [];
        internal int[] ContactBodyB { get; private set; } = [];
        private RigidJointSolver.VelocityPreparation?[] _jointPreparations = [];
        internal RigidJointSolver.VelocityPreparation?[]? Begin(int contactCount, int jointCount, bool prepareJoints, bool prepareContacts)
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
            if (prepareContacts)
            {
                if (ContactBodyA.Length < contactCount)
                {
                    ContactBodyA = new int[contactCount]; ContactBodyB = new int[contactCount];
                }
                else
                {
                    Array.Clear(ContactBodyA, 0, contactCount); Array.Clear(ContactBodyB, 0, contactCount);
                }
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
