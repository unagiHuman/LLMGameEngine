using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidJointSolver
{
    internal sealed partial class VelocityPreparation
    {
        private GaussianSolvePreparation _pointSolve, _planeSolve;
        internal PhysicsVector3 SolvePoint(PhysicsMatrix3 metric, PhysicsVector3 right) => _pointSolve.Solve(metric, right);
    }

    // One fixed metric of one private velocity phase. The first successful Solve
    // records the original scalar left-hand elimination, rather than an inverse.
    // Later RHS values replay the same swap/divide/subtract order and rounding.
    // Failed first solves never publish a preparation; no step/owner shares it.
    private struct GaussianSolvePreparation
    {
        private struct Stage
        {
            internal int Pivot;
            internal Fix64 Divisor, FirstFactor, SecondFactor;
        }
        private Stage _first, _second, _third;
        private bool _ready;
        internal void Reset() => _ready = false;
        internal PhysicsVector3 Solve(PhysicsMatrix3 matrix, PhysicsVector3 right)
        {
            if (!_ready) return SolveAndPrepare(matrix, right);
            Span<Fix64> values = stackalloc Fix64[] { Fix64.FromRaw(right.XRaw), Fix64.FromRaw(right.YRaw), Fix64.FromRaw(right.ZRaw) };
            for (int column = 0; column < 3; column++)
            {
                var stage = column == 0 ? _first : column == 1 ? _second : _third;
                if (stage.Pivot != column) (values[column], values[stage.Pivot]) = (values[stage.Pivot], values[column]);
                values[column] /= stage.Divisor;
                int other = 0;
                for (int row = 0; row < 3; row++) if (row != column)
                {
                    var factor = other++ == 0 ? stage.FirstFactor : stage.SecondFactor;
                    if (factor.Raw != 0) values[row] -= factor * values[column];
                }
            }
            return new(values[0].Raw, values[1].Raw, values[2].Raw);
        }

        private PhysicsVector3 SolveAndPrepare(PhysicsMatrix3 matrix, PhysicsVector3 right)
        {
            Span<Fix64> m = stackalloc Fix64[]
            {
                Fix64.FromRaw(matrix.M11Raw), Fix64.FromRaw(matrix.M12Raw), Fix64.FromRaw(matrix.M13Raw), Fix64.FromRaw(right.XRaw),
                Fix64.FromRaw(matrix.M21Raw), Fix64.FromRaw(matrix.M22Raw), Fix64.FromRaw(matrix.M23Raw), Fix64.FromRaw(right.YRaw),
                Fix64.FromRaw(matrix.M31Raw), Fix64.FromRaw(matrix.M32Raw), Fix64.FromRaw(matrix.M33Raw), Fix64.FromRaw(right.ZRaw)
            };
            GaussianSolvePreparation prepared = default;
            for (int column = 0; column < 3; column++)
            {
                int pivot = column;
                for (int row = column + 1; row < 3; row++) if (Abs(m[row * 4 + column].Raw) > Abs(m[pivot * 4 + column].Raw)) pivot = row;
                if (m[pivot * 4 + column].Raw == 0) throw new RigidBodyException("JOINT_EFFECTIVE_MASS");
                if (pivot != column) for (int j = column; j < 4; j++) (m[column * 4 + j], m[pivot * 4 + j]) = (m[pivot * 4 + j], m[column * 4 + j]);
                var stage = new Stage { Pivot = pivot, Divisor = m[column * 4 + column] };
                m[column * 4 + column] = Fix64.One;
                for (int j = column + 1; j < 4; j++) m[column * 4 + j] /= stage.Divisor;
                int other = 0;
                for (int row = 0; row < 3; row++) if (row != column)
                {
                    var factor = m[row * 4 + column];
                    if (other++ == 0) stage.FirstFactor = factor; else stage.SecondFactor = factor;
                    if (factor.Raw == 0) continue;
                    m[row * 4 + column] = Fix64.Zero;
                    for (int j = column + 1; j < 4; j++) m[row * 4 + j] -= factor * m[column * 4 + j];
                }
                if (column == 0) prepared._first = stage;
                else if (column == 1) prepared._second = stage;
                else prepared._third = stage;
            }
            var result = new PhysicsVector3(m[3].Raw, m[7].Raw, m[11].Raw);
            prepared._ready = true; this = prepared;
            return result;
        }
    }
}
