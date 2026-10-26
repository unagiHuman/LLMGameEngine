using System.Runtime.CompilerServices;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

internal sealed partial class BatchedConstraintSolver
{
    [InlineArray(BatchedLocalBlock.MaximumElements)]
    private struct LocalInverse { private long _element0; }
    private struct JointBlock
    {
        internal int RowStart, RowCount;
        internal bool Prepared;
        internal LocalInverse Inverse;
    }
    private JointBlock[] _ballBlocks = [], _hingeBlocks = [];
    private bool _localBlocksEnabled;
    internal int BallBlockCount { get; private set; }
    internal int HingeBlockCount { get; private set; }
    internal int BlockFallbackCount { get; private set; }

    /// <summary>Rebuilds mapping in both modes; numerical inverse receipts are private to this phase.</summary>
    internal void PrepareJointBlocks(BatchedBodyStore store, BatchedSolverSettings settings)
    {
        BallBlockCount = HingeBlockCount = BlockFallbackCount = 0;
        _localBlocksEnabled = settings.JointSolveMode == BatchedJointSolveMode.LocalBlocks;
        if (_ballBlocks.Length != _ballRows.Length / 3) _ballBlocks = new JointBlock[_ballRows.Length / 3];
        if (_hingeBlocks.Length != _hingeRows.Length / JointLanes) _hingeBlocks = new JointBlock[_hingeRows.Length / JointLanes];
        for (int start = 0; start < _ballCount; start += 3)
        {
            CheckGroup(_ballRows, start, 3, 3);
            ref var block = ref _ballBlocks[BallBlockCount++];
            PrepareBlock(store, _ballRows, start, 3, 3, settings.SoftnessRaw, ref block);
        }
        int row = 0;
        while (row < _hingeCount)
        {
            int start = row, joint = _hingeRows[row].ImpulseSlot / JointLanes;
            do { row++; } while (row < _hingeCount && _hingeRows[row].ImpulseSlot / JointLanes == joint);
            int count = row - start;
            CheckGroup(_hingeRows, start, count, 5);
            ref var block = ref _hingeBlocks[HingeBlockCount++];
            PrepareBlock(store, _hingeRows, start, count, 5, settings.SoftnessRaw, ref block);
        }
    }

    private static void CheckGroup(ScalarRow[] rows, int start, int count, int dimension)
    {
        if (count < dimension || count > JointLanes) throw new RigidBodyException("BATCHED_BLOCK_ROWS");
        int lane = rows[start].ImpulseSlot;
        if (lane < 0 || lane % JointLanes != 0) throw new RigidBodyException("BATCHED_BLOCK_ROWS");
        for (int i = 0; i < count; i++)
        {
            ref readonly var row = ref rows[start + i];
            if (row.ImpulseSlot / JointLanes != lane / JointLanes || row.A != rows[start].A || row.B != rows[start].B
                || i < dimension && row.ImpulseSlot != lane + i)
                throw new RigidBodyException("BATCHED_BLOCK_ROWS");
        }
    }

    private void PrepareBlock(BatchedBodyStore store, ScalarRow[] rows, int start, int count, int dimension,
        long softness, ref JointBlock block)
    {
        block = default; block.RowStart = start; block.RowCount = count;
        if (!_localBlocksEnabled) return;
        Span<long> metric = stackalloc long[BatchedLocalBlock.MaximumElements];
        for (int i = 0; i < dimension; i++)
            for (int j = 0; j < dimension; j++)
                metric[i * dimension + j] = BlockMetric(store, rows[start + i], rows[start + j]);
        for (int i = 0; i < dimension; i++)
        {
            if (rows[start + i].Softness != softness) throw new RigidBodyException("BATCHED_BLOCK_SOFTNESS");
            metric[i * dimension + i] = checked(metric[i * dimension + i] + softness);
            for (int j = 0; j < i; j++)
            {
                // World response columns have independent Q32 rounding. Never silently
                // select one asymmetric half as though it were a symmetric physical metric.
                long value = BatchedLocalBlock.SymmetricAverage(metric[i * dimension + j], metric[j * dimension + i]);
                metric[i * dimension + j] = metric[j * dimension + i] = value;
            }
        }
        Span<long> inverse = block.Inverse;
        block.Prepared = BatchedLocalBlock.TryInvertSymmetric(metric[..(dimension * dimension)], dimension, inverse[..(dimension * dimension)]);
        if (!block.Prepared) BlockFallbackCount = checked(BlockFallbackCount + 1);
    }

    private static long BlockMetric(BatchedBodyStore store, in ScalarRow first, in ScalarRow second)
    {
        var linear = (first.A < 0 ? Fix64.Zero : store.InverseMass[first.A] * PhysicsVector3.Dot(first.LinearA, second.LinearA))
            + (first.B < 0 ? Fix64.Zero : store.InverseMass[first.B] * PhysicsVector3.Dot(first.LinearB, second.LinearB));
        return (linear + PhysicsVector3.Dot(first.AngularA, second.ResponseA)
            + PhysicsVector3.Dot(first.AngularB, second.ResponseB)).Raw;
    }

    internal int BallBlockRowStart(int ordinal)
    {
        CheckOrdinal(ordinal, BallBlockCount); return _ballBlocks[ordinal].RowStart;
    }
    internal int HingeBlockRowStart(int ordinal)
    {
        CheckOrdinal(ordinal, HingeBlockCount); return _hingeBlocks[ordinal].RowStart;
    }
    internal int HingeBlockRowCount(int ordinal)
    {
        CheckOrdinal(ordinal, HingeBlockCount); return _hingeBlocks[ordinal].RowCount;
    }
    private static void CheckOrdinal(int ordinal, int count)
    { if ((uint)ordinal >= (uint)count) throw new ArgumentOutOfRangeException(nameof(ordinal)); }

    internal void SolveBallBlock(BatchedBodyStore store, int ordinal)
    {
        CheckOrdinal(ordinal, BallBlockCount); SolveJointBlock(store, _ballRows, _ballBlocks[ordinal], 3);
    }
    internal void SolveHingeBlock(BatchedBodyStore store, int ordinal)
    {
        CheckOrdinal(ordinal, HingeBlockCount); SolveJointBlock(store, _hingeRows, _hingeBlocks[ordinal], 5);
    }
    private void SolveJointBlock(BatchedBodyStore store, ScalarRow[] rows, in JointBlock block, int dimension)
    {
        if (!_localBlocksEnabled || !block.Prepared)
        {
            SolveScalarGroup(store, rows, block.RowStart, block.RowCount); return;
        }
        Span<long> residual = stackalloc long[BatchedLocalBlock.MaximumDimension];
        Span<long> delta = stackalloc long[BatchedLocalBlock.MaximumDimension];
        Span<long> next = stackalloc long[BatchedLocalBlock.MaximumDimension];
        for (int i = 0; i < dimension; i++)
        {
            ref readonly var row = ref rows[block.RowStart + i];
            residual[i] = (Fix64.FromRaw(row.TargetVelocity) - Fix64.FromRaw(Velocity(store, row))
                - Fix64.FromRaw(row.Softness) * Fix64.FromRaw(_jointImpulses[row.ImpulseSlot])).Raw;
        }
        ReadOnlySpan<long> inverse = block.Inverse;
        BatchedLocalBlock.Multiply(inverse[..(dimension * dimension)], dimension, residual[..dimension], delta[..dimension]);
        // All coupled deltas use the same pre-update velocities and lambdas. Validate the
        // complete impulse update before applying any row, then scatter in canonical row order.
        for (int i = 0; i < dimension; i++)
        {
            ref readonly var row = ref rows[block.RowStart + i];
            long current = _jointImpulses[row.ImpulseSlot];
            next[i] = Math.Clamp(checked(current + delta[i]), row.Minimum, row.Maximum);
            delta[i] = checked(next[i] - current);
        }
        for (int i = 0; i < dimension; i++)
        {
            ref readonly var row = ref rows[block.RowStart + i];
            Apply(store, row, delta[i]); _jointImpulses[row.ImpulseSlot] = next[i];
        }
        // Hinge's one/two unilateral or locked limit lanes remain scalar after its 5 DOF block.
        SolveScalarGroup(store, rows, block.RowStart + dimension, block.RowCount - dimension);
    }
    private void SolveScalarGroup(BatchedBodyStore store, ScalarRow[] rows, int start, int count)
    {
        for (int i = start; i < start + count; i++)
        {
            ref readonly var row = ref rows[i];
            SolveRow(store, row, ref _jointImpulses[row.ImpulseSlot], row.Minimum, row.Maximum);
        }
    }
}
