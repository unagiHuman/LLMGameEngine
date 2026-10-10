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
        private readonly Dictionary<int, VelocityContactBatch> _contacts = [];
        internal VelocityContactBatch Contacts(int count)
        {
            if (!_contacts.TryGetValue(count, out var batch))
            {
                batch = new(count);
                if (_contacts.Count < 16) _contacts.Add(count, batch);
            }
            // No warm/cold impulse or restitution target survives a substep.
            Array.Clear(batch.Normal); Array.Clear(batch.Tangent); Array.Clear(batch.Target);
            return batch;
        }
        internal VelocityPhaseWorkspace Island(int index)
        {
            while (_islands.Count <= index) _islands.Add(new());
            return _islands[index];
        }
    }

    private sealed class VelocityContactBatch(int count)
    {
        internal readonly long[] Normal = new long[count];
        internal readonly PhysicsVector3[] Tangent = new PhysicsVector3[count];
        internal readonly long[] Target = new long[count];
    }

    private sealed class VelocityPhaseWorkspace
    {
        internal RigidBodyMathPreparation? BodyMath;
        internal RigidVelocityColumns? Columns;
        private RigidVelocityIslandArrayPool? _islandArrays;
        internal RigidVelocityIslandArrays IslandArrays(int bodies, int contacts, int joints)
            => (_islandArrays ??= new()).Get(bodies, contacts, joints);
        internal Fix64[] NormalMetrics { get; private set; } = [];
        internal RigidFrictionSolver.PreparedMetric[] FrictionMetrics { get; private set; } = [];
        // Zero is unresolved, positive is the candidate-local index plus one,
        // and -1 keeps an entire proxy contact on the original Read/Store path.
        internal int[] ContactBodyA { get; private set; } = [];
        internal int[] ContactBodyB { get; private set; } = [];
        private RigidJointSolver.VelocityPreparation?[] _jointPreparations = [];
        // Exact dimensions retain the old Length/SequenceEqual contracts. Each
        // private phase owns its pools; all elements are refilled before use.
        private readonly Dictionary<int, (int A, int B)[]> _endpoints = [];
        private readonly Dictionary<int, bool[]> _writable = [];
        private readonly Dictionary<(int Bodies, int Contacts), VelocityIterationMemo> _iterations = [];
        internal (int A, int B)[] Endpoints(int count) => ExactArray(_endpoints, count);
        internal bool[] Writable(int count) => ExactArray(_writable, count);
        private static T[] ExactArray<T>(Dictionary<int, T[]> pool, int count)
        {
            if (pool.TryGetValue(count, out var values)) return values;
            values = new T[count];
            if (pool.Count < 16) pool.Add(count, values);
            return values;
        }
        internal VelocityIterationMemo Iterations(ContactBody[] bodies, long[] normal, PhysicsVector3[] tangent)
        {
            var dimensions = (bodies.Length, normal.Length);
            if (_iterations.TryGetValue(dimensions, out var memo)) return memo;
            memo = new(bodies, normal, tangent);
            if (_iterations.Count < 16) _iterations.Add(dimensions, memo);
            // Begin overwrites every saved body/impulse before any comparison.
            return memo;
        }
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
