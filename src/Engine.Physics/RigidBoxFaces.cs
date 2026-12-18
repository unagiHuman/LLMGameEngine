using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public sealed partial class RigidDynamicsWorld
{
    /// <summary>
    /// Opt in for one serial tick of frictionless, cold, discrete primitive contacts.
    /// Four symmetric vertical contacts on a stationary-or-translating box face
    /// are solved together. Other contact sets use the ordinary point solver.
    /// No setting is persisted. Repeat this choice on each tick, including after Load.
    /// </summary>
    public DynamicsStepResult StepWithBoxFaces()
    {
        if (_settings.WarmStart || _settings.FrictionRaw != 0 || _settings.RestitutionRaw != 0 ||
            _materialProfileEnabled || _joints.Length != 0 || _continuousBodies.Length != 0 ||
            _sleepSettings is not null || _meshes.Length != 0 || KinematicProfile || ContactManifoldCcdProfile ||
            _controllerExecutionPolicy != ControllerExecutionPolicy.Legacy || _stabilizationV19Enabled ||
            _discreteJointPosition64Enabled || _convergedBoxPosition16Enabled || _jointTypesProfileEnabled ||
            _bodies.Any(body => body.Geometry is not null))
            throw new RigidBodyException("DYNAMICS_BOX_FACE_PROFILE");
        try { return StepCandidate(null, null, boxFaces: true); }
        finally { _kinematicStepMoving = null; _kinematicCcdResponders = null; }
    }

    // Prove the whole set before changing a single row. Four equal normal
    // impulses have zero net torque on each dynamic body. In particular the
    // first corner must never be applied alone, even as a private trial.
    private bool SymmetricFaces(ContactBody[] bodies, RigidContact[] contacts)
    {
        if (contacts.Length % 4 != 0) return false;
        for (int i = 0; i < contacts.Length; i += 4)
        {
            var c = contacts[i];
            if (c.Normal != PhysicsVector3.UnitY && c.Normal != -PhysicsVector3.UnitY) return false;
            long x = 0, z = 0;
            for (int j = i; j < i + 4; j++)
            {
                var row = contacts[j];
                if (row.BodyA != c.BodyA || row.BodyB != c.BodyB || row.Normal != c.Normal ||
                    row.PenetrationRaw != c.PenetrationRaw) return false;
                x = checked(x + row.Point.XRaw);
                z = checked(z + row.Point.ZRaw);
            }
            if (!Centered(Read(bodies, c.BodyA), x, z) || !Centered(Read(bodies, c.BodyB), x, z)) return false;
        }
        return true;

        static bool Centered(ContactBody body, long x, long z) => body.IsStatic ||
            body.State.Definition.Shape == RigidShape.Box && body.State.Orientation == PhysicsQuaternion.Identity &&
            body.State.AngularMomentum == default && body.State.Position.XRaw * 4 == x && body.State.Position.ZRaw * 4 == z;
    }

    private void SolveBoxFaces(ContactBody[] bodies, RigidContact[] contacts, long[] normal)
    {
        for (int pass = 0; pass < VelocityIterations; pass++)
        {
            bool changed = false;
            for (int i = 0; i < contacts.Length; i += 4)
            {
                var c = contacts[i];
                var a = Read(bodies, c.BodyA);
                var b = Read(bodies, c.BodyB);
                var inverse = RigidContactSolver.InverseMass(a) + RigidContactSolver.InverseMass(b);
                if (inverse.Raw <= 0) throw new RigidBodyException("CONTACT_EFFECTIVE_MASS");
                var closing = PhysicsVector3.Dot(a.State.Velocity - b.State.Velocity, c.Normal);
                long delta = (closing / (inverse * Fix64.FromInt64(4))).Raw;
                long next = Math.Max(0, checked(normal[i] + delta));
                if (next > 512 * S) throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
                if (next == normal[i]) continue;
                var impulse = c.Normal * Fix64.FromRaw(checked(4 * (next - normal[i])));
                var nextA = RigidContactSolver.Apply(a, -impulse, a.State.Position);
                var nextB = RigidContactSolver.Apply(b, impulse, b.State.Position);
                Store(bodies, nextA);
                Store(bodies, nextB);
                normal.AsSpan(i, 4).Fill(next);
                changed = true;
            }
            if (!changed) break;
        }
    }

    // In this translation-only set, the change in signed depth is exactly
    // the relative Y displacement along the normal. Iterate on those offsets,
    // then rebuild full geometry (including any newly touching pair).
    private bool ProjectBoxFaces(ContactBody[] bodies)
    {
        var contacts = ContactsFor(bodies);
        if (contacts.Length == 0) return true;
        if (!SymmetricFaces(bodies, contacts)) return false;
        var offsets = new long[bodies.Length];
        var rows = new (int A, int B, long Sign, Fix64 Ia, Fix64 Ib)[contacts.Length / 4];
        for (int row = 0; row < rows.Length; row++)
        {
            var c = contacts[4 * row];
            int a = _indices[c.BodyA], b = _indices.GetValueOrDefault(c.BodyB, -1);
            rows[row] = (a, b, c.Normal.YRaw / S, RigidContactSolver.InverseMass(bodies[a]),
                b < 0 ? Fix64.Zero : RigidContactSolver.InverseMass(bodies[b]));
        }
        for (int pass = 0; pass < 64; pass++)
        {
            bool moved = false;
            for (int i = 0; i < contacts.Length; i += 4)
            {
                var c = contacts[i];
                var (ai, bi, sign, ia, ib) = rows[i / 4];
                bool hasB = bi >= 0;
                long depth = c.PenetrationRaw + sign * (offsets[ai] - (hasB ? offsets[bi] : 0));
                if (depth > RigidContactWorld.MaximumOverlapRaw || c.PenetrationRaw > RigidContactWorld.MaximumOverlapRaw)
                    throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
                if (depth <= RigidContactWorld.SlopRaw) continue;
                var correction = Fix64.FromRaw(Math.Min(S / 4, (Fix64.FromRaw(depth - RigidContactWorld.SlopRaw) * Fix64.FromRaw(3 * S / 4)).Raw));
                long da = ib.Raw == 0 ? correction.Raw :
                    ia.Raw == S && ib.Raw == S ? (correction * Fix64.FromRaw(S / 2)).Raw :
                    (correction * ia / (ia + ib)).Raw;
                long db = correction.Raw - da;
                offsets[ai] -= sign * da;
                if (hasB) offsets[bi] += sign * db;
                moved |= da != 0 || db != 0;
            }
            if (!moved) break;
        }
        for (int i = 0; i < bodies.Length; i++)
        {
            if (offsets[i] == 0) continue;
            var state = bodies[i].State;
            bodies[i] = bodies[i] with { State = state with { Position = state.Position + new PhysicsVector3(0, offsets[i], 0) } };
            RigidContactSolver.Validate(bodies[i]);
        }
        return ContactsFor(bodies).All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw);
    }
}
