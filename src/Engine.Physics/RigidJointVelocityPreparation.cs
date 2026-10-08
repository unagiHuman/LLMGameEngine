using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidJointSolver
{
    // Owned by one ordinary velocity phase (or one private island job). Frame and
    // mass inputs stay fixed while impulses change V/L. No receipt survives the
    // phase, enters a snapshot, or replaces per-row body/definition validation.
    internal sealed partial class VelocityPreparation
    {
        private JointDefinition _definition;
        private BodyPose _a, _b;
        private Frame _frame;
        private PhysicsMatrix3 _pointMass, _planeMass;
        private long _axialMass;
        private bool _hasFrame, _hasPointMass, _hasPlaneMass, _hasAxialMass;

        private readonly record struct BodyPose(RigidBodyDefinition Definition, PhysicsVector3 Position,
            PhysicsQuaternion Orientation, bool IsStatic, RigidGeometry? Geometry)
        {
            internal static BodyPose From(ContactBody body) => new(body.State.Definition, body.State.Position,
                body.State.Orientation, body.IsStatic, body.Geometry);
            internal bool Matches(ContactBody body) => Definition == body.State.Definition
                && Position == body.State.Position && Orientation == body.State.Orientation
                && IsStatic == body.IsStatic && ReferenceEquals(Geometry, body.Geometry);
        }

        internal VelocityPreparation(JointDefinition definition, ContactBody a, ContactBody b)
        { Reset(definition, a, b); }

        internal void Reset(JointDefinition definition, ContactBody a, ContactBody b)
        { _definition = definition; _a = BodyPose.From(a); _b = BodyPose.From(b); BeginPhase(); }

        internal void BeginPhase()
        {
            _hasFrame = _hasPointMass = _hasPlaneMass = _hasAxialMass = false;
            _pointSolve.Reset(); _planeSolve.Reset();
        }

        internal bool Matches(JointDefinition definition, ContactBody a, ContactBody b)
            => _definition == definition && _a.Matches(a) && _b.Matches(b);

        internal Frame ReadFrame(JointDefinition definition, ContactBody a, ContactBody b)
        {
            if (_hasFrame) return _frame;
            var frame = MakeFrame(definition, a, b);
            _frame = frame; _hasFrame = true; return frame;
        }

        internal PhysicsMatrix3 ReadPointMass(ContactBody a, ContactBody b, Frame frame)
        {
            if (_hasPointMass) return _pointMass;
            var metric = PointMass(a, b, frame.OffsetA, frame.OffsetB);
            _pointMass = metric; _hasPointMass = true; return metric;
        }

        internal PhysicsVector3 SolvePlane(ContactBody a, ContactBody b, PhysicsVector3 t,
            PhysicsVector3 u, long rhsT, long rhsU)
        {
            var metric = _planeMass;
            if (!_hasPlaneMass)
            {
                // Preserve the original evaluation order. This is deliberately
                // lazy: the point impulse must have succeeded before this metric.
                var massT = AngularMass(a, b, t);
                long tt = Dot(t, massT);
                var massU = AngularMass(a, b, u);
                long tu = Dot(t, massU);
                long ut = Dot(u, massT), uu = Dot(u, massU);
                metric = new(tt, tu, 0, ut, uu, 0, 0, 0, S);
            }
            var result = _planeSolve.Solve(metric, new(rhsT, rhsU, 0));
            var impulse = t * Fix64.FromRaw(result.XRaw) + u * Fix64.FromRaw(result.YRaw);
            _planeMass = metric; _hasPlaneMass = true; return impulse;
        }

        internal long ReadAxialMass(ContactBody a, ContactBody b, PhysicsVector3 axis)
        {
            if (_hasAxialMass) return _axialMass;
            // Keep the axial metric after the alignment impulse and validation.
            long metric = Dot(axis, AngularMass(a, b, axis));
            if (metric > 0) { _axialMass = metric; _hasAxialMass = true; }
            return metric;
        }
    }

    internal static void SolveVelocityCandidate(JointDefinition definition, ref ContactBody a,
        ref ContactBody b, ref JointState state, long hRaw, ref VelocityPreparation? preparation)
    {
        if (RigidSolverPreparationPolicy.Legacy || AdvancedKind(definition.Kind))
        { SolveVelocityCandidate(definition, ref a, ref b, ref state, hRaw); return; }
        var selected = preparation;
        if (selected is null) selected = new(definition, a, b);
        else if (!selected.Matches(definition, a, b)) selected.Reset(definition, a, b);
        SolveVelocityCore(definition, ref a, ref b, ref state, hRaw, true, preparation: selected);
        preparation = selected;
    }
}
