using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Engine.Physics;

internal static partial class RigidShapeJointProjection
{
    internal const int MaximumCoupledJointRows = 64;
    internal const long ContactBatchResidualRaw = RigidContactWorld.SlopRaw / 2;
    private static readonly long[,] EmptyCoupledInverse = new long[0, 0];
    // One fixed contact range owns these buffers. Factor coefficients are read
    // only while the coordinator holds its workspace lease and drains the graph.
    internal sealed class CoupledSolveScratch(int count)
    {
        internal readonly long[] Forward = new long[count], Backward = new long[count], Solution = new long[count];
    }
    internal sealed class CoupledContactScratch(int rowCount, int bodyCount)
    {
        internal readonly long[] Rhs = new long[rowCount];
        internal readonly Motion[] Cancel = new Motion[bodyCount];
        internal readonly Int128[] Sums = new Int128[bodyCount * 6];
        internal readonly CoupledSolveScratch Solve = new(rowCount);
        internal ExceptionDispatchInfo? Fault;
        internal int FaultIndex;
    }
    internal readonly record struct SparseResponse(int A, int B, Motion First, Motion Second);

    private static SparseResponse SparseResponseFor(Row row, Mass[] mass)
        => new(row.A, row.B,
            new(row.LinearA * mass[row.A].Linear, mass[row.A].Angular.Transform(row.AngularA)),
            row.B < 0 ? default : new(row.LinearB * mass[row.B].Linear, mass[row.B].Angular.Transform(row.AngularB)));

    private static long DotSparse(Row row, SparseResponse response)
    {
        Int128 sum = 0;
        void Add(PhysicsVector3 a, PhysicsVector3 b)
        {
            // Match the contact preparation's original exact-zero skips.
            // Nonzero terms keep A/B, linear/angular, XYZ and checked order.
            if (a.XRaw != 0 && b.XRaw != 0) sum = checked(sum + (Int128)a.XRaw * b.XRaw);
            if (a.YRaw != 0 && b.YRaw != 0) sum = checked(sum + (Int128)a.YRaw * b.YRaw);
            if (a.ZRaw != 0 && b.ZRaw != 0) sum = checked(sum + (Int128)a.ZRaw * b.ZRaw);
        }
        void AddBody(int body, PhysicsVector3 linear, PhysicsVector3 angular)
        {
            if (body != response.A && body != response.B) return;
            var motion = body == response.A ? response.First : response.Second;
            Add(linear, motion.Linear); Add(angular, motion.Angular);
        }
        AddBody(row.A, row.LinearA, row.AngularA);
        if (row.B >= 0) AddBody(row.B, row.LinearB, row.AngularB);
        return PhysicsMath.RoundProductSum(sum);
    }

    private static Motion[] CombineSparse(SparseResponse[] responses, long[] amounts, int bodyCount,Motion[]? scratch=null,Int128[]? sumScratch=null)
    {
        var sums = sumScratch ?? new Int128[bodyCount * 6];
        if (sumScratch is not null) Array.Clear(sums);
        void Add(int body, Motion motion, long amount)
        {
            int offset = body * 6;
            sums[offset] = checked(sums[offset] + (Int128)motion.Linear.XRaw * amount);
            sums[offset + 1] = checked(sums[offset + 1] + (Int128)motion.Linear.YRaw * amount);
            sums[offset + 2] = checked(sums[offset + 2] + (Int128)motion.Linear.ZRaw * amount);
            sums[offset + 3] = checked(sums[offset + 3] + (Int128)motion.Angular.XRaw * amount);
            sums[offset + 4] = checked(sums[offset + 4] + (Int128)motion.Angular.YRaw * amount);
            sums[offset + 5] = checked(sums[offset + 5] + (Int128)motion.Angular.ZRaw * amount);
        }
        // Every component retains canonical row accumulation order. Disjoint
        // Body entries were exact zero; no approximate coefficient is dropped.
        for (int i = 0; i < responses.Length; i++)
        {
            var response = responses[i]; Add(response.A, response.First, amounts[i]);
            if (response.B >= 0) Add(response.B, response.Second, amounts[i]);
        }
        var result = scratch ?? new Motion[bodyCount];
        for (int i = 0; i < result.Length; i++)
        {
            int offset = i * 6;
            result[i] = new(new(PhysicsMath.RoundProductSum(sums[offset]), PhysicsMath.RoundProductSum(sums[offset + 1]), PhysicsMath.RoundProductSum(sums[offset + 2])),
                new(PhysicsMath.RoundProductSum(sums[offset + 3]), PhysicsMath.RoundProductSum(sums[offset + 4]), PhysicsMath.RoundProductSum(sums[offset + 5])));
        }
        return result;
    }

    private static Int128 CoupledResidualTolerance(long[] rhs)
    {
        Int128 sum = 0;
        foreach (long value in rhs) sum = checked(sum + Int128.Abs((Int128)value));
        return checked(1024 + checked(sum * InverseResidualRaw) / S);
    }

    internal sealed class CanonicalSparseMatrix
    {
        private readonly int[] _offsets, _columns;
        private readonly long[] _values;
        internal CanonicalSparseMatrix(long[,] matrix)
        {
            int rows = matrix.GetLength(0), columns = matrix.GetLength(1), count = 0;
            for (int i = 0; i < rows; i++) for (int j = 0; j < columns; j++)
                if (matrix[i, j] != 0) count++;
            _offsets = new int[rows + 1]; _columns = new int[count]; _values = new long[count];
            Reset(matrix);
        }
        internal CanonicalSparseMatrix(int rows,int columns)
        {
            _offsets = new int[rows + 1]; _columns = new int[rows * columns]; _values = new long[rows * columns];
        }
        internal void Reset(long[,] matrix)
        {
            int rows = matrix.GetLength(0), columns = matrix.GetLength(1), next = 0;
            for (int i = 0; i < rows; i++)
            {
                _offsets[i] = next;
                for (int j = 0; j < columns; j++)
                {
                    long value = matrix[i, j]; if (value == 0) continue;
                    _columns[next] = j; _values[next++] = value;
                }
            }
            _offsets[rows] = next;
        }
        internal long MultiplyRow(int row, long[] amounts)
        {
            Int128 sum = 0;
            for (int i = _offsets[row]; i < _offsets[row + 1]; i++)
            {
                long amount = amounts[_columns[i]]; if (amount == 0) continue;
                sum = checked(sum + (Int128)_values[i] * amount);
            }
            // Nonzero products keep the original canonical column order and
            // single final RNE. Exact zero additions cannot change overflow.
            return PhysicsMath.RoundProductSum(sum);
        }
    }

    private static long DotExactNonzero(Row row, Motion[] motion)
    {
        Int128 sum = 0;
        void Add(long first, long second)
        { if (first != 0 && second != 0) sum = checked(sum + (Int128)first * second); }
        void Vector(PhysicsVector3 first, PhysicsVector3 second)
        { Add(first.XRaw, second.XRaw); Add(first.YRaw, second.YRaw); Add(first.ZRaw, second.ZRaw); }
        var a = motion[row.A]; Vector(row.LinearA, a.Linear); Vector(row.AngularA, a.Angular);
        if (row.B >= 0)
        { var b = motion[row.B]; Vector(row.LinearB, b.Linear); Vector(row.AngularB, b.Angular); }
        return PhysicsMath.RoundProductSum(sum);
    }

    // Owned by one position operation. Entries retain only exact row Body
    // topology and immutable symbolic arrays, never numeric state or an owner.
    internal sealed class CoupledSymbolicMemo
    {
        private const int Capacity = 16;
        private sealed record Entry((int A, int B)[] Bodies, int[] Permutation, bool[] Pattern, SolveTraversal Traversal);
        private readonly List<Entry> _entries = new(Capacity);
        internal bool TryRead(Row[] rows, out int[] permutation, out bool[] pattern, out SolveTraversal? traversal)
        {
            foreach (var entry in _entries)
            {
                if (entry.Bodies.Length != rows.Length) continue;
                bool same = true;
                for (int i = 0; i < rows.Length; i++)
                    if (entry.Bodies[i].A != rows[i].A || entry.Bodies[i].B != rows[i].B) { same = false; break; }
                if (!same) continue;
                permutation = entry.Permutation; pattern = entry.Pattern; traversal = entry.Traversal; return true;
            }
            permutation = []; pattern = []; traversal = null; return false;
        }
        internal void Remember(Row[] rows, int[] permutation, bool[] pattern, SolveTraversal traversal)
        {
            if (_entries.Count >= Capacity) return;
            var bodies = new (int A, int B)[rows.Length];
            for (int i = 0; i < rows.Length; i++) bodies[i] = (rows[i].A, rows[i].B);
            _entries.Add(new(bodies, permutation, pattern, traversal));
        }

        // Only structurally present terms are indexed. Their canonical ascending
        // order is unchanged; numeric zero terms still skip at every solve.
        internal sealed class SolveTraversal
        {
            internal static readonly SolveTraversal Dense = new();
            internal readonly int[] ForwardOffsets = [], ForwardColumns = [], BackwardOffsets = [], BackwardRows = [];
            internal bool IsDense => ReferenceEquals(this, Dense);
            private SolveTraversal() { }
            private SolveTraversal(int rows, int count)
            {
                ForwardOffsets = new int[rows + 1]; ForwardColumns = new int[count];
                BackwardOffsets = new int[rows + 1]; BackwardRows = new int[count];
            }
            internal static SolveTraversal Create(bool[] pattern, int rows)
            {
                int count = 0;
                for (int i = 0; i < rows; i++) for (int j = 0; j < i; j++)
                    if (pattern[i * rows + j]) count++;
                // A complete triangle needs no index arrays. Even the largest
                // dense metric keeps its original direct ascending loops.
                if (count == rows * (rows - 1) / 2) return Dense;
                var traversal = new SolveTraversal(rows, count);
                int forward = 0, backward = 0;
                for (int i = 0; i < rows; i++)
                {
                    traversal.ForwardOffsets[i] = forward;
                    for (int j = 0; j < i; j++)
                        if (pattern[i * rows + j]) traversal.ForwardColumns[forward++] = j;
                    traversal.BackwardOffsets[i] = backward;
                    for (int j = i + 1; j < rows; j++)
                        if (pattern[j * rows + i]) traversal.BackwardRows[backward++] = j;
                }
                traversal.ForwardOffsets[rows] = forward; traversal.BackwardOffsets[rows] = backward;
                return traversal;
            }
        }
    }

    internal sealed class CoupledFactor
    {
        private readonly CanonicalSparseMatrix _matrix;
        private readonly long[] _lower, _diagonal;
        private int[] _permutation;
        private bool[] _pattern;
        private CoupledSymbolicMemo.SolveTraversal _solveTraversal = CoupledSymbolicMemo.SolveTraversal.Dense;
        private readonly long[]? _forward, _backward, _solution;
        internal uint SolveGeneration { get; private set; }
        private CoupledFactor(long[,] matrix, long[] lower, long[] diagonal, int[] permutation, bool[] pattern,
            CoupledSymbolicMemo.SolveTraversal traversal)
        { _matrix = new(matrix); _lower = lower; _diagonal = diagonal; _permutation = permutation; _pattern = pattern; _solveTraversal = traversal; }
        internal CoupledFactor(int count)
        {
            _matrix = new(count,count); _lower = new long[count * count]; _diagonal = new long[count];
            _permutation = []; _pattern = []; _forward = new long[count]; _backward = new long[count]; _solution = new long[count];
        }

        internal static bool TryCreate(long[,] matrix, Row[] rows, out CoupledFactor? factor, CoupledSymbolicMemo? symbolic = null,CoupledFactor? reusable=null)
        {
            // Rebuilding or rejecting a supplied factor invalidates any earlier
            // successful RHS receipt before its numeric scratch can change.
            reusable?.InvalidateSolveResult();
            factor = null;
            int n = rows.Length;
            if (n == 0 || n > MaximumCoupledJointRows) return false;
            if (reusable is not null && reusable._diagonal.Length != n) reusable = null;
            int[] permutation; bool[] pattern; CoupledSymbolicMemo.SolveTraversal? traversal = null;
            if (symbolic is null || !symbolic.TryRead(rows, out permutation, out pattern, out traversal))
            {
                var graph = new bool[n * n];
                for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++)
                {
                    var a = rows[i]; var b = rows[j];
                    bool shared = a.A == b.A || a.A == b.B || a.B >= 0 && (a.B == b.A || a.B == b.B);
                    graph[i * n + j] = graph[j * n + i] = shared;
                }
                permutation = new int[n]; var removed = new bool[n];
                for (int k = 0; k < n; k++)
                {
                    int selected = -1, lowestDegree = int.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        if (removed[i]) continue;
                        int degree = 0;
                        for (int j = 0; j < n; j++) if (!removed[j] && graph[i * n + j]) degree++;
                        // Strict improvement retains the canonical row index tie.
                        if (degree < lowestDegree) { lowestDegree = degree; selected = i; }
                    }
                    permutation[k] = selected;
                    for (int i = 0; i < n; i++)
                    {
                        if (removed[i] || !graph[selected * n + i]) continue;
                        for (int j = i + 1; j < n; j++)
                            if (!removed[j] && graph[selected * n + j]) graph[i * n + j] = graph[j * n + i] = true;
                    }
                    removed[selected] = true;
                }
                pattern = new bool[n * n];
                for (int i = 0; i < n; i++) for (int j = 0; j < i; j++)
                    pattern[i * n + j] = graph[permutation[i] * n + permutation[j]];
                traversal = CoupledSymbolicMemo.SolveTraversal.Create(pattern, n);
                symbolic?.Remember(rows, permutation, pattern, traversal);
            }
            var lower = reusable?._lower ?? new long[n * n]; var diagonal = reusable?._diagonal ?? new long[n];
            if (reusable is not null) Array.Clear(lower);
            for (int i = 0; i < n; i++)
            {
                Fix64 pivot;
                if (traversal!.IsDense)
                {
                    for (int j = 0; j < i; j++)
                    {
                        var value = Fix64.FromRaw(matrix[permutation[i], permutation[j]]);
                        for (int k = 0; k < j; k++)
                        {
                            long left = lower[i * n + k], right = lower[j * n + k];
                            if (left == 0 || right == 0) continue;
                            value -= Fix64.FromRaw(left) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(right);
                        }
                        lower[i * n + j] = (value / Fix64.FromRaw(diagonal[j])).Raw;
                    }
                    pivot = Fix64.FromRaw(matrix[permutation[i], permutation[i]]);
                    for (int k = 0; k < i; k++)
                    {
                        long value = lower[i * n + k]; if (value == 0) continue;
                        pivot -= Fix64.FromRaw(value) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(value);
                    }
                }
                else
                {
                    int rowStart = traversal.ForwardOffsets[i], rowEnd = traversal.ForwardOffsets[i + 1];
                    for (int index = rowStart; index < rowEnd; index++)
                    {
                        int j = traversal.ForwardColumns[index];
                        var value = Fix64.FromRaw(matrix[permutation[i], permutation[j]]);
                        int leftIndex = rowStart, rightIndex = traversal.ForwardOffsets[j];
                        int rightEnd = traversal.ForwardOffsets[j + 1];
                        // Only shared structural columns below j can contribute.
                        // Their ascending order, numeric-zero skips and scalar
                        // Fix64 products retain the original dense k loop.
                        while (leftIndex < index && rightIndex < rightEnd)
                        {
                            int leftColumn = traversal.ForwardColumns[leftIndex], rightColumn = traversal.ForwardColumns[rightIndex];
                            if (leftColumn < rightColumn) { leftIndex++; continue; }
                            if (rightColumn < leftColumn) { rightIndex++; continue; }
                            int k = leftColumn; leftIndex++; rightIndex++;
                            long left = lower[i * n + k], right = lower[j * n + k];
                            if (left == 0 || right == 0) continue;
                            value -= Fix64.FromRaw(left) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(right);
                        }
                        lower[i * n + j] = (value / Fix64.FromRaw(diagonal[j])).Raw;
                    }
                    pivot = Fix64.FromRaw(matrix[permutation[i], permutation[i]]);
                    for (int index = rowStart; index < rowEnd; index++)
                    {
                        int k = traversal.ForwardColumns[index];
                        long value = lower[i * n + k]; if (value == 0) continue;
                        pivot -= Fix64.FromRaw(value) * Fix64.FromRaw(diagonal[k]) * Fix64.FromRaw(value);
                    }
                }
                if (pivot.Raw <= PivotGuardRaw) return false;
                diagonal[i] = pivot.Raw;
            }
            if (reusable is null) factor = new(matrix, lower, diagonal, permutation, pattern, traversal!);
            else
            {
                reusable._matrix.Reset(matrix); reusable._permutation = permutation; reusable._pattern = pattern; reusable._solveTraversal = traversal!;
                factor = reusable;
            }
            return true;
        }

        internal bool TrySolve(long[] rhs, out long[] result)
        {
            // The factor belongs to one bounded Step (64 rows/iterations), so
            // its call count cannot approach uint wrap. Every attempt, including
            // size rejection or overflow, invalidates the prior solution first.
            InvalidateSolveResult();
            int n = _diagonal.Length; result = _solution ?? new long[n];
            if (rhs.Length != n) throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_SIZE");
            var forward = _forward ?? new long[n]; var backward = _backward ?? new long[n];
            return TrySolveCore(rhs, forward, backward, result);
        }

        internal bool TrySolveReadOnly(long[] rhs, CoupledSolveScratch scratch, out long[] result)
        {
            result = scratch.Solution;
            int n = _diagonal.Length;
            if (rhs.Length != n || scratch.Forward.Length != n || scratch.Backward.Length != n || result.Length != n)
                throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_SIZE");
            return TrySolveCore(rhs, scratch.Forward, scratch.Backward, result);
        }

        private bool TrySolveCore(long[] rhs, long[] forward, long[] backward, long[] result)
        {
            int n = _diagonal.Length;
            for (int i = 0; i < n; i++)
            {
                var value = Fix64.FromRaw(rhs[_permutation[i]]);
                if (_solveTraversal.IsDense)
                {
                    for (int j = 0; j < i; j++)
                    {
                        long lower = _lower[i * n + j]; if (lower == 0) continue;
                        value -= Fix64.FromRaw(lower) * Fix64.FromRaw(forward[j]);
                    }
                }
                else
                {
                    for (int index = _solveTraversal.ForwardOffsets[i]; index < _solveTraversal.ForwardOffsets[i + 1]; index++)
                    {
                        int j = _solveTraversal.ForwardColumns[index];
                        long lower = _lower[i * n + j]; if (lower == 0) continue;
                        value -= Fix64.FromRaw(lower) * Fix64.FromRaw(forward[j]);
                    }
                }
                forward[i] = value.Raw;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                var value = Fix64.FromRaw(forward[i]) / Fix64.FromRaw(_diagonal[i]);
                if (_solveTraversal.IsDense)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        long lower = _lower[j * n + i]; if (lower == 0) continue;
                        value -= Fix64.FromRaw(lower) * Fix64.FromRaw(backward[j]);
                    }
                }
                else
                {
                    for (int index = _solveTraversal.BackwardOffsets[i]; index < _solveTraversal.BackwardOffsets[i + 1]; index++)
                    {
                        int j = _solveTraversal.BackwardRows[index];
                        long lower = _lower[j * n + i]; if (lower == 0) continue;
                        value -= Fix64.FromRaw(lower) * Fix64.FromRaw(backward[j]);
                    }
                }
                backward[i] = value.Raw; result[_permutation[i]] = value.Raw;
            }
            Int128 tolerance = CoupledResidualTolerance(rhs);
            for (int i = 0; i < n; i++)
            {
                if (Int128.Abs((Int128)_matrix.MultiplyRow(i, result) - rhs[i]) > tolerance) return false;
            }
            return true;
        }

        internal void InvalidateSolveResult() => SolveGeneration = unchecked(SolveGeneration + 1);
    }

    internal sealed partial class Projection
    {
        private long[] SolveRows(long[] rhs)
        {
            _firstJointSolution = null;
            if (_coupledFactor is null) return Solve(_inverse, rhs);
            if (!_coupledFactor.TrySolve(rhs, out var result)) throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
            return result;
        }
        private Motion[] CombineRows(long[] amounts, int bodyCount,Motion[]? scratch=null,Int128[]? sumScratch=null)
            => _coupledResponses is null ? Combine(_responses, amounts, bodyCount,scratch) : CombineSparse(_coupledResponses, amounts, bodyCount,scratch,sumScratch);
        private void CheckCoupledNullspace(Motion[] motion, long[] rhs)
        {
            if (_coupledFactor is null) return;
            Int128 tolerance = CoupledResidualTolerance(rhs);
            foreach (var row in _rows)
                if (Int128.Abs((Int128)DotExactNonzero(row, motion)) > tolerance) throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
        }

        private (Row Row, Motion[] Motion, long Effective) ProjectContact(ContactBody[] candidate, RigidContact contact, PhysicsVector3 pointA, PhysicsVector3 pointB,Motion[]? projectedScratch=null)
            => ProjectContactCore(candidate, contact, pointA, pointB, projectedScratch, null);

        private (Row Row, Motion[] Motion, long Effective) ProjectContactCore(ContactBody[] candidate, RigidContact contact,
            PhysicsVector3 pointA, PhysicsVector3 pointB, Motion[]? projectedScratch, CoupledContactScratch? privateScratch)
        {
            if (!_indices.TryGetValue(contact.BodyA, out int ai)) throw new RigidBodyException("DYNAMICS_POSITION_BODY");
            int bi = _indices.TryGetValue(contact.BodyB, out int bodyB) ? bodyB : -1;
            var row = PointRow(ai, bi, pointA - candidate[ai].State.Position,
                bi < 0 ? default : pointB - candidate[bi].State.Position, contact.Normal, 0);
            var workspace = privateScratch is null ? _workspacePreparation?.Workspace : null;
            var free = SparseResponseFor(row, _mass);
            // Response previously assigned B after A. Retain that overwrite
            // even for an internal self-row; accepted contacts have distinct IDs.
            if (row.A == row.B) free = free with { First = free.Second };
            var rhs = privateScratch?.Rhs ?? _workspaceBuffers?.Rhs ?? new long[_rows.Length];
            for (int i = 0; i < _rows.Length; i++)
            {
                var joint = _rows[i];
                bool incident = joint.A == free.A || joint.A == free.B
                    || joint.B >= 0 && (joint.B == free.A || joint.B == free.B);
                // Overwrite every RHS slot, including unrelated rows left by
                // the preceding contact. All nonzero terms retain A/B/XYZ order.
                rhs[i] = incident ? DotSparse(joint, free) : 0;
            }
            long[] amounts;
            if (privateScratch is null) amounts = SolveRows(rhs);
            else if (_coupledFactor is null || !_coupledFactor.TrySolveReadOnly(rhs, privateScratch.Solve, out amounts))
                throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
            var cancel = CombineRows(amounts, candidate.Length,privateScratch?.Cancel ?? workspace?.Cancel,privateScratch?.Sums ?? workspace?.Sums);
            var projected = projectedScratch ?? new Motion[candidate.Length];
            for (int i = 0; i < projected.Length; i++)
            {
                var motion = i == free.A ? free.First : i == free.B ? free.Second : default;
                projected[i] = new(motion.Linear - cancel[i].Linear, motion.Angular - cancel[i].Angular);
            }
            CheckCoupledNullspace(projected, rhs);
            long effective = DotExactNonzero(row, projected);
            return (row, projected, effective);
        }

        internal void CorrectContactBatch(ContactBody[] candidate, RigidContact[] contacts,
            PhysicsVector3[] pointsA, PhysicsVector3[] pointsB, long[] depths, long[] activations)
            => CorrectContactBatchCore(candidate, contacts, pointsA, pointsB, depths, activations, null);

        internal bool CorrectContactBatchJobs(ContactBody[] candidate, RigidContact[] contacts,
            PhysicsVector3[] pointsA, PhysicsVector3[] pointsB, long[] depths, long[] activations, JobScheduler scheduler)
            => CorrectContactBatchCore(candidate, contacts, pointsA, pointsB, depths, activations, scheduler);

        private bool CorrectContactBatchCore(ContactBody[] candidate, RigidContact[] contacts,
            PhysicsVector3[] pointsA, PhysicsVector3[] pointsB, long[] depths, long[] activations, JobScheduler? scheduler)
        {
            using var workspaceUse = _workspacePreparation?.Workspace.Enter(_workspacePreparation, _workspaceGeneration);
            if (_coupledFactor is null) throw new RigidBodyException("DYNAMICS_POSITION_COUPLED_PROFILE");
            CheckIndices(candidate);
            int n = contacts.Length;
            if (pointsA.Length != n || pointsB.Length != n || depths.Length != n || activations.Length != n)
                throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_SIZE");
            if (n > MaximumCoupledJointRows) throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
            bool active = false;
            for (int i = 0; i < n; i++)
            {
                if (depths[i] > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
                active |= depths[i] > activations[i];
            }
            if (!active) return false;

            // All rows and responses belong to the same pre-contact pose. No
            // witness can become stale through an intermediate Apply.
            var workspace = _workspacePreparation?.Workspace;
            var buffers = workspace?.Batch(n);
            var rows = buffers?.Rows ?? new Row[n]; var responses = buffers?.Responses ?? new Motion[n][];
            var target = buffers?.Target ?? new long[n]; var metric = buffers?.Matrix ?? new long[n, n];
            bool preparedWithJobs = PrepareContactBatchJobs(candidate, contacts, pointsA, pointsB, depths, activations,
                rows, responses, target, metric, buffers, scheduler);
            if (!preparedWithJobs)
            {
                for (int i = 0; i < n; i++)
                {
                    var projected = ProjectContact(candidate, contacts[i], pointsA[i], pointsB[i],buffers?.Responses[i]);
                    rows[i] = projected.Row; responses[i] = projected.Motion;
                    target[i] = depths[i] > activations[i] ? Math.Min(PoseCapRaw, depths[i]) : 0;
                    if (projected.Effective <= PivotGuardRaw && target[i] > 0)
                        throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
                }
                for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
                    metric[i, j] = DotExactNonzero(rows[i], responses[j]);
            }
            var sparseMetric = buffers?.Sparse ?? new CanonicalSparseMatrix(metric);
            if (buffers is not null) sparseMetric.Reset(metric);

            // This contact-only inner accuracy is below the ordinary slop.
            // The factor and Joint-nullspace retain their proportional guards;
            // complete fresh nonlinear bounds remain the acceptance authority.
            var amounts = buffers?.Amounts ?? new long[n]; Int128 tolerance = ContactBatchResidualRaw;
            if (buffers is not null) Array.Clear(amounts);
            long Actual(int row) => sparseMetric.MultiplyRow(row, amounts);
            bool Certified()
            {
                for (int i = 0; i < n; i++)
                {
                    Int128 residual = (Int128)Actual(i) - target[i];
                    if (amounts[i] > 0 ? Int128.Abs(residual) > tolerance : residual < -tolerance) return false;
                }
                return true;
            }
            // Fixed canonical row order, cold lambda, and a bounded inner PGS.
            // No approximate coefficient drop or negative amount is admitted.
            for (int sweep = 0; sweep < MaximumCoupledJointRows; sweep++)
            {
                for (int i = 0; i < n; i++)
                {
                    if (metric[i, i] <= PivotGuardRaw) continue;
                    long delta = (Fix64.FromRaw(checked(target[i] - Actual(i))) / Fix64.FromRaw(metric[i, i])).Raw;
                    amounts[i] = Math.Max(0, checked(amounts[i] + delta));
                }
                if (!Certified()) continue;
                var motion = Combine(responses, amounts, candidate.Length,workspace?.Combined);
                CheckCoupledNullspace(motion, target);
                Apply(candidate, motion, _poseGuard,workspace?.Next, AngularClamps);
                return preparedWithJobs;
            }
            // No pose has changed. The caller restores the whole pre-Joint
            // iteration before its deterministic ordinary PGS fallback.
            throw new RigidBodyException("DYNAMICS_POSITION_LINEAR_RESIDUAL");
        }

    }
}
