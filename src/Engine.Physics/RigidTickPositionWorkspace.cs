namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    // One Step owns this workspace. It is never retained by a World, included
    // in a snapshot, or shared with simultaneous position jobs.
    private sealed class TickPositionWorkspace(int bodyCount)
    {
        private RigidShapeJointProjection.CoupledWorkspace? _coupled;
        internal RigidShapeJointProjection.CoupledWorkspace Coupled => _coupled ??= new();
        private ContactBody[]? _rollback;
        private ContactBody[]? _originals;
        private readonly Dictionary<int, ContactBatch> _batches = new();
        private PositionIterationMemo? _iterations;
        private PositionWitnessMemo? _witnesses;
        internal PositionWavePlan? WavePlan;
        private PositionWitnessMemo[] _groupWitnesses = [];
        internal void BeginWavePhase()
        {
            WavePlan = null;
            // Keep capacity for this Tick, never a previous phase's proof.
            foreach (var memo in _groupWitnesses) memo.ResetPhase();
        }
        internal PositionWitnessMemo[] GroupWitnesses(RigidContact[][] groups)
        {
            if (_groupWitnesses.Length < groups.Length)
            {
                var expanded = new PositionWitnessMemo[groups.Length];
                Array.Copy(_groupWitnesses, expanded, _groupWitnesses.Length);
                for (int row = _groupWitnesses.Length; row < expanded.Length; row++) expanded[row] = new();
                _groupWitnesses = expanded;
            }
            // A new geometry plan also invalidates all of its row witnesses.
            // All jobs of the preceding plan have already completed here.
            foreach (var memo in _groupWitnesses) memo.ResetPhase();
            for (int row = 0; row < groups.Length; row++) _groupWitnesses[row].BeginGeometry(groups[row]);
            return _groupWitnesses;
        }

        internal PositionWitnessMemo BeginPositionWitnesses()
        {
            _witnesses ??= new PositionWitnessMemo();
            _witnesses.ResetPhase();
            return _witnesses;
        }

        internal ContactBody[] Rollback(ContactBody[] bodies)
        {
            _rollback ??= new ContactBody[bodyCount];
            Array.Copy(bodies, _rollback, bodyCount);
            return _rollback;
        }

        internal ContactBody[] Originals(ContactBody[] bodies)
        {
            _originals ??= new ContactBody[bodyCount];
            Array.Copy(bodies, _originals, bodyCount);
            return _originals;
        }

        internal PositionIterationMemo BeginIterations()
        {
            _iterations ??= new PositionIterationMemo(bodyCount);
            _iterations.Reset();
            return _iterations;
        }

        internal ContactBatch Batch(int count)
        {
            if (_batches.TryGetValue(count, out var batch)) return batch;
            batch = new ContactBatch(count);
            // Bound retained dimensions; a miss beyond the limit uses an
            // ordinary operation-local allocation with identical arithmetic.
            if (_batches.Count < 16) _batches.Add(count, batch);
            return batch;
        }
    }

    private sealed class ContactBatch(int count)
    {
        internal readonly RigidContact[] Contacts = new RigidContact[count];
        internal readonly PhysicsVector3[] PointsA = new PhysicsVector3[count];
        internal readonly PhysicsVector3[] PointsB = new PhysicsVector3[count];
        internal readonly long[] Depths = new long[count];
        internal readonly long[] Activations = new long[count];
    }
}
