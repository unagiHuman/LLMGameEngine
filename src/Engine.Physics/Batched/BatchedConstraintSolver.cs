using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;

namespace Engine.Physics.Batched;

/// <summary>
/// Scalar typed contact/Ball/Hinge batches. Preparation owns geometry, lookup and division;
/// repeated sweeps read only numerical bodies and prepared local rows.
/// </summary>
internal sealed partial class BatchedConstraintSolver
{
    private const long S = Fix64.Scale, MaximumImpulse = 512 * S;
    private const int JointLanes = 7, StateVersion = 1;
    // Truncated Q32 cos(pi/8), sin(pi/8). Each octagon vertex lies inside the Coulomb disk.
    private const long OctagonCos = 3_968_032_377, OctagonSin = 1_643_612_826;
    private readonly Dictionary<uint, int> _indices;
    private readonly HashSet<uint> _planeIds;
    private readonly JointDefinition[] _joints;
    private readonly BatchedContactSolveMode _contactSolveMode;
    private readonly long[] _jointImpulses;
    private readonly ScalarRow[] _ballRows, _hingeRows;
    private readonly Dictionary<ContactKey, int> _warmIndex = new();
    private ContactRow[] _contacts = [];
    private WarmContact[] _warm = [], _nextWarm = [];
    private int _warmCount, _ballCount, _hingeCount;
    private long _frictionRaw;
    private BatchedConstraintSchedule _schedule;
    internal int ContactCount { get; private set; }
    private int ContactGroupCount => _contactSolveMode == BatchedContactSolveMode.SurfaceManifolds ? ContactManifoldCount : ContactCount;
    internal int ConstraintCount => ContactGroupCount + _joints.Length;
    internal int RowCount => checked((_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds
        ? ContactCount + 3 * _surfaceFrictionCount : 3 * ContactCount) + _ballCount + _hingeCount);

    private readonly record struct ContactKey(uint BodyA, uint BodyB, uint ChildA, uint ChildB, ulong FeatureId);
    private readonly record struct WarmContact(ContactKey Key, PhysicsVector3 Normal,
        PhysicsVector3 LocalA, PhysicsVector3 LocalB, long NormalImpulse, PhysicsVector3 TangentImpulse);
    private readonly record struct ScalarRow(int A, int B, PhysicsVector3 LinearA, PhysicsVector3 LinearB,
        PhysicsVector3 AngularA, PhysicsVector3 AngularB, PhysicsVector3 ResponseA, PhysicsVector3 ResponseB,
        long InverseEffectiveMass, long TargetVelocity, long Softness, long Minimum, long Maximum, int ImpulseSlot = -1);
    private struct ContactRow
    {
        internal ScalarRow Normal, X, Y;
        internal PhysicsVector3 TangentX, TangentY;
        internal long NormalImpulse, XImpulse, YImpulse;
        internal bool FrictionEnabled;
        internal PhysicsVector3 OffsetA, OffsetB;
    }

    internal BatchedConstraintSolver(Dictionary<uint, int> indices, JointDefinition[] joints, uint[] planeIds,
        BatchedContactSolveMode contactSolveMode)
    {
        _indices = new(indices); _planeIds = new(planeIds); _joints = (JointDefinition[])joints.Clone();
        _contactSolveMode = contactSolveMode;
        _jointImpulses = new long[checked(joints.Length * JointLanes)];
        int balls = 0, hinges = 0;
        foreach (var joint in joints)
        {
            if (joint.MotorEnabled || joint.Advanced is not null || joint.Kind is not (JointKind.BallSocket or JointKind.Hinge))
                throw new RigidBodyException("BATCHED_JOINT_UNSUPPORTED");
            if (joint.Kind == JointKind.BallSocket) balls++; else hinges++;
        }
        _ballRows = new ScalarRow[checked(balls * 3)]; _hingeRows = new ScalarRow[checked(hinges * JointLanes)];
    }

    internal void ResetFrom(BatchedConstraintSolver accepted)
    {
        if (ReferenceEquals(this, accepted) || !_joints.AsSpan().SequenceEqual(accepted._joints)
            || _indices.Count != accepted._indices.Count || !_planeIds.SetEquals(accepted._planeIds)
            || _contactSolveMode != accepted._contactSolveMode)
            throw new RigidBodyException("BATCHED_SOLVER_OWNER");
        foreach (var pair in _indices)
            if (!accepted._indices.TryGetValue(pair.Key, out int slot) || slot != pair.Value)
                throw new RigidBodyException("BATCHED_SOLVER_TOPOLOGY");
        EnsureCapacity(accepted._warmCount);
        Array.Copy(accepted._warm, _warm, accepted._warmCount); _warmCount = accepted._warmCount;
        accepted._jointImpulses.CopyTo(_jointImpulses, 0); _frictionRaw = accepted._frictionRaw;
        ContactCount = _ballCount = _hingeCount = 0; _warmIndex.Clear();
        ResetSurfaceFrom(accepted);
    }

    internal void ClearWarmState()
    {
        _warmCount = _surfaceWarmCount = 0;
        Array.Clear(_jointImpulses);
    }

    private void EnsureCapacity(int count)
    {
        if (count > BatchedRigidWorld.MaximumContacts) throw new RigidBodyException("BATCHED_CONTACT_COUNT");
        if (_contacts.Length >= count) return;
        int capacity = Math.Min(BatchedRigidWorld.MaximumContacts, Math.Max(count, Math.Max(16, _contacts.Length * 2)));
        Array.Resize(ref _contacts, capacity); Array.Resize(ref _warm, capacity); Array.Resize(ref _nextWarm, capacity);
    }

    internal void Prepare(BatchedBodyStore store, ReadOnlySpan<RigidContact> contacts, BatchedSolverSettings settings, long hRaw,
        BatchedManifoldContact[]? manifold = null)
    {
        settings.Validate();
        if (settings.ContactSolveMode != _contactSolveMode) throw new RigidBodyException("BATCHED_SOLVER_OWNER");
        if (hRaw != S / (64 * settings.Substeps)) throw new RigidBodyException("BATCHED_STEP_SIZE");
        if (manifold is not null && manifold.Length != contacts.Length) throw new RigidBodyException("BATCHED_MANIFOLD_GEOMETRY");
        EnsureCapacity(contacts.Length);
        BeginLocalFramePreparation(store.Count); _warmIndex.Clear();
        for (int i = 0; i < _warmCount; i++) _warmIndex.Add(_warm[i].Key, i);
        ContactCount = _ballCount = _hingeCount = 0; _frictionRaw = settings.FrictionRaw;
        ContactKey previous = default;
        for (int i = 0; i < contacts.Length; i++)
        {
            var contact = contacts[i]; var key = Key(contact);
            CheckKey(key);
            if (i != 0 && Compare(previous, key) >= 0) throw new RigidBodyException("BATCHED_CONTACT_ORDER");
            previous = key;
            int a = _indices[contact.BodyA], b = _indices.TryGetValue(contact.BodyB, out int slot) ? slot : -1;
            CheckNormal(contact.Normal); DynamicsMath.Bound(contact.Point, 1040 * S);
            if (contact.PenetrationRaw < 0 || contact.PenetrationRaw > 32 * S) throw new RigidBodyException("BATCHED_CONTACT_GEOMETRY");
            var ra = manifold is null ? contact.Point - store.Position[a] : manifold[i].OffsetA;
            var rb = manifold is null ? (b < 0 ? default : contact.Point - store.Position[b]) : manifold[i].OffsetB;
            bool separated = manifold is not null && manifold[i].SignedSeparationRaw > 0;
            var localA = TransformToLocalFrame(store, a, ra);
            var localB = b < 0 ? contact.Point : TransformToLocalFrame(store, b, rb);
            bool surface = _contactSolveMode == BatchedContactSolveMode.SurfaceManifolds;
            var (x, y) = surface ? (default(PhysicsVector3), default(PhysicsVector3)) : RigidFrictionSolver.Tangents(contact.Normal);
            long target = separated ? -(Fix64.FromRaw(manifold![i].SignedSeparationRaw) / Fix64.FromRaw(hRaw)).Raw
                : Recovery(Math.Max(0, contact.PenetrationRaw - RigidContactWorld.SlopRaw), settings, hRaw);
            var normal = PointRow(store, a, b, ra, rb, contact.Normal, target, settings.SoftnessRaw, 0, MaximumImpulse);
            if (!separated && settings.RestitutionRaw != 0)
            {
                long incoming = Velocity(store, normal);
                if (incoming < -S / 8)
                    normal = normal with { TargetVelocity = Math.Max(target,
                        (Fix64.FromRaw(-incoming) * Fix64.FromRaw(settings.RestitutionRaw)).Raw) };
            }
            long normalImpulse = 0, xImpulse = 0, yImpulse = 0;
            if (!separated && _warmIndex.TryGetValue(key, out int oldIndex))
            {
                var old = _warm[oldIndex];
                if (PhysicsVector3.Dot(old.Normal, contact.Normal).Raw >= 99 * S / 100
                    && (old.LocalA - localA).LengthRaw() <= S / 32 && (old.LocalB - localB).LengthRaw() <= S / 32)
                {
                    normalImpulse = old.NormalImpulse;
                    if (!surface)
                    {
                        xImpulse = PhysicsVector3.Dot(old.TangentImpulse, x).Raw;
                        yImpulse = PhysicsVector3.Dot(old.TangentImpulse, y).Raw;
                        ClampOctagon(ref xImpulse, ref yImpulse, FrictionRadius(normalImpulse));
                    }
                }
            }
            _contacts[i] = new()
            {
                Normal = normal,
                X = surface ? default : PointRow(store, a, b, ra, rb, x, 0, settings.SoftnessRaw, -2 * MaximumImpulse, 2 * MaximumImpulse),
                Y = surface ? default : PointRow(store, a, b, ra, rb, y, 0, settings.SoftnessRaw, -2 * MaximumImpulse, 2 * MaximumImpulse),
                TangentX = x, TangentY = y, NormalImpulse = normalImpulse, XImpulse = xImpulse, YImpulse = yImpulse,
                FrictionEnabled = !separated, OffsetA = ra, OffsetB = rb
            };
            _nextWarm[i] = new(key, contact.Normal, localA, localB, normalImpulse, default);
        }
        for (int i = 0; i < _joints.Length; i++) PrepareJoint(store, _joints[i], i * JointLanes, settings, hRaw);
        (_warm, _nextWarm) = (_nextWarm, _warm); _warmCount = contacts.Length; ContactCount = contacts.Length;
        PrepareSurfaces(store, settings);
        PrepareJointBlocks(store, settings);
        _schedule = settings.ConstraintSchedule;
        PrepareSchedule(store, settings);
    }

    private static long Recovery(long distance, BatchedSolverSettings settings, long hRaw)
    {
        long speed = ((Fix64.FromRaw(distance) * Fix64.FromRaw(settings.CorrectionFractionRaw)) / Fix64.FromRaw(hRaw)).Raw;
        return Math.Clamp(speed, -settings.MaximumRecoverySpeedRaw, settings.MaximumRecoverySpeedRaw);
    }

    private static ScalarRow PointRow(BatchedBodyStore store, int a, int b, PhysicsVector3 ra, PhysicsVector3 rb,
        PhysicsVector3 axis, long target, long softness, long minimum, long maximum, int impulseSlot = -1)
        => MakeRow(store, a, b, -axis, axis, -PhysicsVector3.Cross(ra, axis), PhysicsVector3.Cross(rb, axis),
            target, softness, minimum, maximum, impulseSlot);

    private static ScalarRow PointRow(BatchedBodyStore store, int a, int b, PhysicsVector3 ra, PhysicsVector3 rb,
        PhysicsVector3 axis, long target, long softness, long minimum, long maximum, out long diagonal)
        => MakeRow(store, a, b, -axis, axis, -PhysicsVector3.Cross(ra, axis), PhysicsVector3.Cross(rb, axis),
            target, softness, minimum, maximum, -1, out diagonal);

    private static ScalarRow MakeRow(BatchedBodyStore store, int a, int b, PhysicsVector3 linearA, PhysicsVector3 linearB,
        PhysicsVector3 angularA, PhysicsVector3 angularB, long target, long softness, long minimum, long maximum, int impulseSlot)
        => MakeRow(store, a, b, linearA, linearB, angularA, angularB, target, softness, minimum, maximum, impulseSlot, out _);

    private static ScalarRow MakeRow(BatchedBodyStore store, int a, int b, PhysicsVector3 linearA, PhysicsVector3 linearB,
        PhysicsVector3 angularA, PhysicsVector3 angularB, long target, long softness, long minimum, long maximum, int impulseSlot,
        out long diagonal)
    {
        var responseA = store.Response(a, angularA); var responseB = store.Response(b, angularB);
        var k = (a < 0 ? Fix64.Zero : store.InverseMass[a] * PhysicsVector3.Dot(linearA, linearA))
            + (b < 0 ? Fix64.Zero : store.InverseMass[b] * PhysicsVector3.Dot(linearB, linearB))
            + PhysicsVector3.Dot(angularA, responseA) + PhysicsVector3.Dot(angularB, responseB);
        if (k.Raw <= 0) throw new RigidBodyException("BATCHED_EFFECTIVE_MASS");
        long inverse = (Fix64.One / (k + Fix64.FromRaw(softness))).Raw;
        diagonal = k.Raw;
        return new(a, b, linearA, linearB, angularA, angularB, responseA, responseB, inverse, target, softness, minimum, maximum, impulseSlot);
    }

    private void PrepareJoint(BatchedBodyStore store, JointDefinition joint, int lane, BatchedSolverSettings settings, long hRaw)
    {
        if (joint.MotorEnabled) throw new RigidBodyException("BATCHED_JOINT_UNSUPPORTED");
        int a = _indices[joint.BodyA], b = _indices[joint.BodyB];
        var ra = store.Orientation[a].Rotate(joint.LocalAnchorA); var rb = store.Orientation[b].Rotate(joint.LocalAnchorB);
        var error = store.Position[b] + rb - store.Position[a] - ra;
        var rows = joint.Kind == JointKind.BallSocket ? _ballRows : _hingeRows;
        int first = joint.Kind == JointKind.BallSocket ? _ballCount : _hingeCount;
        rows[first] = PointRow(store, a, b, ra, rb, PhysicsVector3.UnitX, -Recovery(error.XRaw, settings, hRaw), settings.SoftnessRaw, -MaximumImpulse, MaximumImpulse, lane);
        rows[first + 1] = PointRow(store, a, b, ra, rb, PhysicsVector3.UnitY, -Recovery(error.YRaw, settings, hRaw), settings.SoftnessRaw, -MaximumImpulse, MaximumImpulse, lane + 1);
        rows[first + 2] = PointRow(store, a, b, ra, rb, PhysicsVector3.UnitZ, -Recovery(error.ZRaw, settings, hRaw), settings.SoftnessRaw, -MaximumImpulse, MaximumImpulse, lane + 2);
        if (joint.Kind == JointKind.BallSocket)
        {
            _ballCount += 3; Array.Clear(_jointImpulses, lane + 3, 4); return;
        }
        _hingeCount += 3;
        var axisA = DynamicsMath.Unit(store.Orientation[a].Rotate(joint.LocalAxisA));
        var axisB = DynamicsMath.Unit(store.Orientation[b].Rotate(joint.LocalAxisB));
        var tangent = store.Orientation[a].Rotate(joint.LocalReferenceA);
        tangent = DynamicsMath.Unit(tangent - axisA * PhysicsVector3.Dot(tangent, axisA));
        var bitangent = DynamicsMath.Unit(PhysicsVector3.Cross(axisA, tangent));
        var alignment = PhysicsVector3.Cross(axisA, axisB);
        // Opposing axes otherwise have a zero cross product. Pick the authored reference deterministically.
        if (alignment.LengthRaw() < S / 4096 && PhysicsVector3.Dot(axisA, axisB).Raw < 0)
            alignment = tangent * Fix64.FromRaw(RigidJointSolver.PiRaw);
        _hingeRows[_hingeCount++] = AngularRow(store, a, b, tangent, -Recovery(PhysicsVector3.Dot(alignment, tangent).Raw, settings, hRaw), settings.SoftnessRaw, false, lane + 3);
        _hingeRows[_hingeCount++] = AngularRow(store, a, b, bitangent, -Recovery(PhysicsVector3.Dot(alignment, bitangent).Raw, settings, hRaw), settings.SoftnessRaw, false, lane + 4);
        _jointImpulses[lane + 5] = Math.Clamp(_jointImpulses[lane + 5], -MaximumImpulse, MaximumImpulse);
        if (!joint.LimitEnabled || joint.LowerAngleRaw == -RigidJointSolver.PiRaw && joint.UpperAngleRaw == RigidJointSolver.PiRaw)
        {
            _jointImpulses[lane + 5] = _jointImpulses[lane + 6] = 0; return;
        }
        long angle = RigidJointSolver.Evaluate(joint, store.Adapter[a], store.Adapter[b]).AngleRaw;
        if (joint.LowerAngleRaw == joint.UpperAngleRaw)
        {
            _hingeRows[_hingeCount++] = AngularRow(store, a, b, axisA, Recovery(WrapAngle((Int128)joint.LowerAngleRaw - angle), settings, hRaw), settings.SoftnessRaw, false, lane + 5);
            _jointImpulses[lane + 6] = 0; return;
        }
        long lowerGap = joint.LowerAngleRaw - angle, upperGap = angle - joint.UpperAngleRaw;
        bool lower = true, upper = true;
        if (angle < joint.LowerAngleRaw || angle > joint.UpperAngleRaw)
        {
            long lowerError = WrapAngle((Int128)joint.LowerAngleRaw - angle);
            long upperError = WrapAngle((Int128)angle - joint.UpperAngleRaw);
            lower = Math.Abs(lowerError) <= Math.Abs(upperError); upper = !lower;
            lowerGap = lowerError; upperGap = upperError;
        }
        if (lower)
        {
            _jointImpulses[lane + 5] = Math.Max(0, _jointImpulses[lane + 5]);
            _hingeRows[_hingeCount++] = AngularRow(store, a, b, axisA, LimitTarget(lowerGap, settings, hRaw), settings.SoftnessRaw, true, lane + 5);
        }
        else _jointImpulses[lane + 5] = 0;
        if (upper)
        {
            _jointImpulses[lane + 6] = Math.Max(0, _jointImpulses[lane + 6]);
            _hingeRows[_hingeCount++] = AngularRow(store, a, b, -axisA, LimitTarget(upperGap, settings, hRaw), settings.SoftnessRaw, true, lane + 6);
        }
        else _jointImpulses[lane + 6] = 0;
    }

    private static long LimitTarget(long gap, BatchedSolverSettings settings, long hRaw) => gap > 0
        ? Recovery(gap, settings, hRaw) : (Fix64.FromRaw(gap) / Fix64.FromRaw(hRaw)).Raw;
    private static long WrapAngle(Int128 value)
    {
        long pi = RigidJointSolver.PiRaw, circle = 2 * pi;
        value %= circle; if (value > pi) value -= circle; else if (value < -pi) value += circle;
        return checked((long)value);
    }
    private static ScalarRow AngularRow(BatchedBodyStore store, int a, int b, PhysicsVector3 axis,
        long target, long softness, bool unilateral, int impulseSlot)
        => MakeRow(store, a, b, default, default, -axis, axis, target, softness,
            unilateral ? 0 : -MaximumImpulse, MaximumImpulse, impulseSlot);

    internal void WarmStart(BatchedBodyStore store)
    {
        for (int i = 0; i < ContactCount; i++)
        {
            ref var contact = ref _contacts[i];
            Apply(store, contact.Normal, contact.NormalImpulse); Apply(store, contact.X, contact.XImpulse); Apply(store, contact.Y, contact.YImpulse);
        }
        WarmSurfaces(store);
        WarmRows(store, _ballRows, _ballCount); WarmRows(store, _hingeRows, _hingeCount);
    }
    private void WarmRows(BatchedBodyStore store, ScalarRow[] rows, int count)
    { for (int i = 0; i < count; i++) Apply(store, rows[i], _jointImpulses[rows[i].ImpulseSlot]); }

    internal void Solve(BatchedBodyStore store, int iterations, JobScheduler? scheduler = null)
    {
        if (iterations is < 1 or > 32) throw new RigidBodyException("BATCHED_ITERATIONS");
        if (_schedule == BatchedConstraintSchedule.Colored) SolveScheduled(store, iterations, scheduler);
        else SolveCanonical(store, iterations);
        FinishWarmState();
    }

    private void SolveCanonical(BatchedBodyStore store, int iterations)
    {
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            for (int i = 0; i < ContactGroupCount; i++) SolveContactGroup(store, i);
            for (int i = 0; i < BallBlockCount; i++) SolveBallBlock(store, i);
            for (int i = 0; i < HingeBlockCount; i++) SolveHingeBlock(store, i);
        }
    }

    private void SolveContactGroup(BatchedBodyStore store, int index)
    {
        if (_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds) SolveSurface(store, index);
        else SolveContact(store, index);
    }

    private void SolveContact(BatchedBodyStore store, int i)
    {
                ref var contact = ref _contacts[i];
                SolveRow(store, contact.Normal, ref contact.NormalImpulse, 0, MaximumImpulse);
                long radius = contact.FrictionEnabled ? FrictionRadius(contact.NormalImpulse) : 0;
                long x = contact.XImpulse, y = contact.YImpulse;
                ClampOctagon(ref x, ref y, radius, out long side, out long diagonal);
                Apply(store, contact.X, checked(x - contact.XImpulse)); contact.XImpulse = x;
                Apply(store, contact.Y, checked(y - contact.YImpulse)); contact.YImpulse = y;
                long boundX = Math.Min(side, diagonal - Math.Abs(contact.YImpulse));
                SolveRow(store, contact.X, ref contact.XImpulse, -boundX, boundX);
                long boundY = Math.Min(side, diagonal - Math.Abs(contact.XImpulse));
                SolveRow(store, contact.Y, ref contact.YImpulse, -boundY, boundY);
    }

    private void FinishWarmState()
    {
        for (int i = 0; i < ContactCount; i++)
        {
            ref var contact = ref _contacts[i];
            _warm[i] = _warm[i] with { NormalImpulse = contact.NormalImpulse,
                TangentImpulse = contact.TangentX * Fix64.FromRaw(contact.XImpulse) + contact.TangentY * Fix64.FromRaw(contact.YImpulse) };
        }
        FinishSurfaceWarmState();
    }
    private void SolveRows(BatchedBodyStore store, ScalarRow[] rows, int count)
    {
        for (int i = 0; i < count; i++)
        { ref readonly var row = ref rows[i]; SolveRow(store, row, ref _jointImpulses[row.ImpulseSlot], row.Minimum, row.Maximum); }
    }
    private static long Velocity(BatchedBodyStore store, in ScalarRow row)
    {
        var result = row.A < 0 ? Fix64.Zero : PhysicsVector3.Dot(row.LinearA, store.Velocity[row.A]) + PhysicsVector3.Dot(row.AngularA, store.Omega[row.A]);
        if (row.B >= 0) result += PhysicsVector3.Dot(row.LinearB, store.Velocity[row.B]) + PhysicsVector3.Dot(row.AngularB, store.Omega[row.B]);
        return result.Raw;
    }
    private static void SolveRow(BatchedBodyStore store, in ScalarRow row, ref long impulse, long minimum, long maximum)
    {
        var residual = Fix64.FromRaw(row.TargetVelocity) - Fix64.FromRaw(Velocity(store, row)) - Fix64.FromRaw(row.Softness) * Fix64.FromRaw(impulse);
        long delta = (Fix64.FromRaw(row.InverseEffectiveMass) * residual).Raw;
        long next = Math.Clamp(checked(impulse + delta), minimum, maximum);
        Apply(store, row, checked(next - impulse)); impulse = next;
    }
    private static void Apply(BatchedBodyStore store, in ScalarRow row, long delta)
    {
        store.Apply(row.A, row.LinearA, row.AngularA, row.ResponseA, delta);
        store.Apply(row.B, row.LinearB, row.AngularB, row.ResponseB, delta);
    }
    private long FrictionRadius(long normalImpulse) => (Fix64.FromRaw(normalImpulse) * Fix64.FromRaw(_frictionRaw)).Raw;
    private static void OctagonBounds(long radius, out long side, out long diagonal)
    {
        side = checked((long)((Int128)radius * OctagonCos >> 32));
        long corner = checked((long)((Int128)radius * OctagonSin >> 32)); diagonal = checked(side + corner);
    }
    private static void ClampOctagon(ref long x, ref long y, long radius)
        => ClampOctagon(ref x, ref y, radius, out _, out _);
    private static void ClampOctagon(ref long x, ref long y, long radius, out long side, out long diagonal)
    {
        // These bounds remain valid while the two tangent impulses are applied.
        OctagonBounds(radius, out side, out diagonal);
        y = Math.Clamp(y, -side, side); long limit = Math.Min(side, diagonal - Math.Abs(y)); x = Math.Clamp(x, -limit, limit);
    }

    internal void WriteState(BinaryWriter writer)
    {
        writer.Write(_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds ? 2 : StateVersion);
        writer.Write(_warmCount); writer.Write(_joints.Length); writer.Write(JointLanes);
        for (int i = 0; i < _warmCount; i++)
        {
            var warm = _warm[i]; var key = warm.Key;
            writer.Write(key.BodyA); writer.Write(key.BodyB); writer.Write(key.ChildA); writer.Write(key.ChildB); writer.Write(key.FeatureId);
            WriteVector(writer, warm.Normal); WriteVector(writer, warm.LocalA); WriteVector(writer, warm.LocalB);
            writer.Write(warm.NormalImpulse); WriteVector(writer, warm.TangentImpulse);
        }
        for (int i = 0; i < _joints.Length; i++)
        {
            writer.Write(_joints[i].Id);
            for (int lane = 0; lane < JointLanes; lane++) writer.Write(_jointImpulses[i * JointLanes + lane]);
        }
        WriteSurfaceState(writer);
    }

    internal void ReadState(BinaryReader reader)
    {
        if (reader.ReadInt32() != (_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds ? 2 : StateVersion))
            throw new RigidBodyException("BATCHED_WARM_VERSION");
        int count = reader.ReadInt32(), joints = reader.ReadInt32(), lanes = reader.ReadInt32();
        if (count < 0 || count > BatchedRigidWorld.MaximumContacts || joints != _joints.Length || lanes != JointLanes)
            throw new RigidBodyException("BATCHED_WARM_COUNT");
        if (reader.BaseStream.CanSeek && (long)count * 128 + (long)joints * 60 > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new RigidBodyException("BATCHED_WARM_COUNT");
        var warm = new WarmContact[count]; var impulses = new long[_jointImpulses.Length]; ContactKey previous = default;
        for (int i = 0; i < count; i++)
        {
            var key = new ContactKey(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt64());
            CheckKey(key); if (i != 0 && Compare(previous, key) >= 0) throw new RigidBodyException("BATCHED_WARM_ORDER"); previous = key;
            var normal = ReadVector(reader); var localA = ReadVector(reader); var localB = ReadVector(reader);
            long normalImpulse = reader.ReadInt64(); var tangent = ReadVector(reader);
            CheckNormal(normal); DynamicsMath.Bound(localA, 1040 * S); DynamicsMath.Bound(localB, 1040 * S);
            if (normalImpulse < 0 || normalImpulse > MaximumImpulse) throw new RigidBodyException("BATCHED_WARM_IMPULSE");
            DynamicsMath.Bound(tangent, 2 * MaximumImpulse);
            long radius = 2 * normalImpulse, tolerance = checked((long)((Int128)radius * 256 >> 32) + 64);
            if (Math.Abs(PhysicsVector3.Dot(normal, tangent).Raw) > tolerance || tangent.LengthRaw() > radius + tolerance
                || normalImpulse == 0 && tangent != default) throw new RigidBodyException("BATCHED_WARM_FRICTION");
            if (_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds && tangent != default)
                throw new RigidBodyException("BATCHED_WARM_FRICTION");
            warm[i] = new(key, normal, localA, localB, normalImpulse, tangent);
        }
        for (int i = 0; i < joints; i++)
        {
            var joint = _joints[i]; if (reader.ReadUInt32() != joint.Id) throw new RigidBodyException("BATCHED_WARM_JOINT_ID");
            for (int lane = 0; lane < JointLanes; lane++)
            {
                long impulse = reader.ReadInt64();
                bool unused = joint.Kind == JointKind.BallSocket && lane >= 3 || lane >= 5 && (!joint.LimitEnabled
                    || joint.LowerAngleRaw == -RigidJointSolver.PiRaw && joint.UpperAngleRaw == RigidJointSolver.PiRaw)
                    || lane == 6 && joint.LowerAngleRaw == joint.UpperAngleRaw;
                if (impulse < -MaximumImpulse || impulse > MaximumImpulse || unused && impulse != 0
                    || lane >= 5 && joint.LimitEnabled && joint.LowerAngleRaw != joint.UpperAngleRaw && impulse < 0)
                    throw new RigidBodyException("BATCHED_WARM_JOINT_IMPULSE");
                impulses[i * JointLanes + lane] = impulse;
            }
        }
        EnsureCapacity(count); Array.Copy(warm, _warm, count); impulses.CopyTo(_jointImpulses, 0);
        _warmCount = count; ContactCount = _ballCount = _hingeCount = 0; _warmIndex.Clear();
        ReadSurfaceState(reader);
    }
    private void CheckKey(ContactKey key)
    {
        if (!_indices.ContainsKey(key.BodyA) || key.BodyA == key.BodyB || key.ChildA != 0 || key.ChildB != 0
            || (_indices.ContainsKey(key.BodyB) ? key.BodyA >= key.BodyB : !_planeIds.Contains(key.BodyB)))
            throw new RigidBodyException("BATCHED_WARM_PAIR");
    }
    private static void CheckNormal(PhysicsVector3 normal)
    {
        DynamicsMath.Bound(normal, S + 64);
        if (Int128.Abs((Int128)PhysicsVector3.Dot(normal, normal).Raw - S) > 64) throw new RigidBodyException("BATCHED_WARM_NORMAL");
    }
    private static int Compare(ContactKey a, ContactKey b)
    {
        int result = a.BodyA.CompareTo(b.BodyA); if (result != 0) return result;
        result = a.BodyB.CompareTo(b.BodyB); if (result != 0) return result;
        result = a.ChildA.CompareTo(b.ChildA); if (result != 0) return result;
        result = a.ChildB.CompareTo(b.ChildB); return result != 0 ? result : a.FeatureId.CompareTo(b.FeatureId);
    }
    private static ContactKey Key(RigidContact contact) => new(contact.BodyA, contact.BodyB, contact.ChildA, contact.ChildB, contact.FeatureId);
    private static void WriteVector(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static PhysicsVector3 ReadVector(BinaryReader reader) => new(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
}
