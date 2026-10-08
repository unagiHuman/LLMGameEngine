namespace Engine.Physics;

internal static partial class RigidShapeJointProjection
{
    private static readonly PhysicsVector3[] WorkspaceAxes = [PhysicsVector3.UnitX, PhysicsVector3.UnitY, PhysicsVector3.UnitZ];
    /// <summary>Private scratch owned by one Step and its serial position phases.</summary>
    internal sealed class CoupledWorkspace
    {
        private const int MaximumProjectionLayouts = 16, MaximumBatchLayouts = 8;
        private readonly CoupledPreparation?[] _slots = new CoupledPreparation?[2];
        private readonly Dictionary<int, CoupledBatchBuffers> _batches = new(MaximumBatchLayouts);
        private ContactBody[]? _owner;
        private int _nextSlot, _projectionLayouts;
        private bool _busy;
        internal readonly CoupledSymbolicMemo Symbolic = new();
        internal Motion[] Cancel = [], Combined = [];
        internal Int128[] Sums = [];
        internal ContactBody[] Next = [];

        internal CoupledPreparation? TryBegin(ContactBody[] candidate)
        {
            // A foreign World/candidate or a reentrant factory gets the original
            // allocation path. No shared cache or pool owns these buffers.
            if (_busy || _owner is not null && !ReferenceEquals(_owner, candidate)) return null;
            if (_owner is null)
            {
                _owner = candidate;
                Cancel = new Motion[candidate.Length];
                Combined = new Motion[candidate.Length]; Sums = new Int128[candidate.Length * 6];
                Next = new ContactBody[candidate.Length];
            }
            int slot = _nextSlot; _nextSlot ^= 1;
            var preparation = _slots[slot] ??= new CoupledPreparation(this, candidate.Length);
            preparation.Generation++;
            preparation.Indices.Clear(); preparation.Rows.Clear(); preparation.Owners.Clear();
            return preparation;
        }

        internal UseLease Enter(CoupledPreparation preparation, int generation)
        {
            if (_busy || preparation.Generation != generation)
                throw new RigidBodyException("DYNAMICS_POSITION_WORKSPACE");
            _busy = true;
            return new(this);
        }

        internal bool ReserveProjectionLayout()
        {
            if (_projectionLayouts >= MaximumProjectionLayouts) return false;
            _projectionLayouts++; return true;
        }

        internal CoupledBatchBuffers? Batch(int count)
        {
            if (_batches.TryGetValue(count, out var buffers)) return buffers;
            if (_batches.Count >= MaximumBatchLayouts) return null;
            buffers = new(count, _owner!.Length); _batches.Add(count, buffers); return buffers;
        }

        internal readonly struct UseLease(CoupledWorkspace owner) : IDisposable
        {
            public void Dispose() => owner._busy = false;
        }
    }

    internal sealed class CoupledPreparation
    {
        internal readonly CoupledWorkspace Workspace;
        internal readonly Dictionary<uint, int> Indices;
        internal readonly Mass[] Masses;
        internal readonly uint[] Ids;
        internal readonly List<Row> Rows = new(MaximumCoupledJointRows);
        internal readonly List<(uint Id, int Channel)> Owners = new(MaximumCoupledJointRows);
        private readonly Dictionary<int, CoupledProjectionBuffers> _layouts = new();
        internal int Generation;
        internal CoupledPreparation(CoupledWorkspace workspace, int bodyCount)
        {
            Workspace = workspace; Indices = new(bodyCount); Masses = new Mass[bodyCount]; Ids = new uint[bodyCount];
        }
        internal CoupledProjectionBuffers? Layout(int count)
        {
            if (count == 0) return null;
            if (_layouts.TryGetValue(count, out var layout)) return layout;
            if (!Workspace.ReserveProjectionLayout()) return null;
            layout = new(count); _layouts.Add(count, layout); return layout;
        }
    }

    internal sealed class CoupledProjectionBuffers
    {
        internal readonly Row[] Rows;
        internal readonly (uint Id, int Channel)[] Owners;
        internal readonly SparseResponse[] Responses;
        internal readonly long[,] Matrix;
        internal readonly long[] Rhs;
        internal readonly CoupledFactor Factor;
        internal CoupledProjectionBuffers(int count)
        {
            Rows = new Row[count]; Owners = new (uint, int)[count]; Responses = new SparseResponse[count];
            Matrix = new long[count, count]; Rhs = new long[count]; Factor = new(count);
        }
    }

    internal sealed class CoupledBatchBuffers
    {
        internal readonly Row[] Rows;
        internal readonly Motion[][] Responses;
        internal readonly long[] Target, Amounts;
        internal readonly long[,] Matrix;
        internal readonly CanonicalSparseMatrix Sparse;
        private CoupledContactScratch[]? _contactJobScratches;
        private readonly int _bodyCount;
        private int _contactJobRowCount = -1;
        internal CoupledBatchBuffers(int count, int bodyCount)
        {
            _bodyCount = bodyCount;
            Rows = new Row[count]; Responses = new Motion[count][];
            for (int i = 0; i < count; i++) Responses[i] = new Motion[bodyCount];
            Target = new long[count]; Amounts = new long[count]; Matrix = new long[count, count]; Sparse = new(count, count);
        }
        internal CoupledContactScratch[] ContactJobScratches(int jointRowCount)
        {
            if (_contactJobScratches is not null && _contactJobRowCount == jointRowCount) return _contactJobScratches;
            // Lazy, bounded range-private storage belongs only to this Step's
            // batch layout. A different Joint layout replaces the old scratch;
            // no numeric factor or Body reference is retained by these arrays.
            var scratches = new CoupledContactScratch[MaximumContactPreparationJobRanges];
            for (int i = 0; i < scratches.Length; i++) scratches[i] = new(jointRowCount, _bodyCount);
            _contactJobScratches = scratches; _contactJobRowCount = jointRowCount;
            return scratches;
        }
    }
}
