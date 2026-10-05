using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

internal static partial class Program
{
    private static JointDefinition JcBall(uint id, uint a, uint b, PhysicsVector3 anchorA = default, PhysicsVector3 anchorB = default) =>
        new(id, JointKind.BallSocket, a, b, anchorA, anchorB, default, default, default, default);
    private static JointDefinition JcHinge(uint id, uint a, uint b, PhysicsVector3 anchorB = default,
        long lower = 0, long upper = 0, long speed = 0, long torque = 0, bool limit = false, bool motor = false) =>
        new(id, JointKind.Hinge, a, b, default, anchorB, PhysicsVector3.UnitZ, PhysicsVector3.UnitZ,
            PhysicsVector3.UnitX, PhysicsVector3.UnitX, lower, upper, speed, torque, limit, motor);
    private static long JcRational(long n, long d) => checked((long)HPRound((BigInteger)n * S, d));
    private static bool JcNear(long actual, long expected, long tolerance = 1024) => Int128.Abs((Int128)actual - expected) <= tolerance;
    private static bool JcNear(PhysicsVector3 actual, PhysicsVector3 expected, long tolerance = 1024) =>
        JcNear(actual.XRaw, expected.XRaw, tolerance) && JcNear(actual.YRaw, expected.YRaw, tolerance) && JcNear(actual.ZRaw, expected.ZRaw, tolerance);
    private static bool JcReject(Action action)
    { try { action(); return false; } catch (RigidBodyException) { return true; } catch (ArgumentException) { return true; } catch (OverflowException) { return true; } }
    private static string JcState(JointState state) => V(state.LinearImpulse) + ":" + V(state.AlignmentImpulse) + ":" + I(state.LimitImpulseRaw) + ":" + I(state.MotorImpulseRaw);
    private static PhysicsQuaternion JcAngle(long angle)
    {
        var sc = HPSinCos(HPRound((BigInteger)angle * HP, 2 * S));
        return SignedCanonical(new(0, 0, (long)HPRound(sc.Z * S, HP), (long)HPRound(sc.W * S, HP)));
    }

    private static void JointCcdSuite(string output)
    {
        JcAnalyticJoint(); JcJointValidation(); JcJointWorlds(output); JcCyclicLimits(output); JcSweeps();
    }

    private static void JcAnalyticJoint()
    {
        // Independent physical rational 3x3 block:
        // [79/120,-1/4,0; -1/4,23/15,0; 0,0,199/120].
        // Solving KJ=(1,0,0) gives J=(5520,900,0)/3409.
        var a = new ContactBody(GBody(1, RigidShape.Box, new(S, S, S)));
        var b = new ContactBody(GBody(2, RigidShape.Sphere, new(S, 0, 0), new(2 * S, S / 2, 0), mass: 5 * S, velocity: new(-S, 0, 0)));
        var definition = JcBall(1, 1, 2, new(S, S / 2, 0), new(-S, 0, 0));
        var state = new JointState(1, default, default, 0, 0);
        RigidJointSolver.SolveVelocity(definition, ref a, ref b, ref state, S / 256);
        Check("joint-analytic-coupled-linear-impulse", JcNear(state.LinearImpulse, new(JcRational(5520, 3409), JcRational(900, 3409), 0)));
        Check("joint-analytic-body-a-velocity", JcNear(a.State.Velocity, new(JcRational(-1840, 3409), JcRational(-300, 3409), 0)));
        Check("joint-analytic-body-b-velocity", JcNear(b.State.Velocity, new(JcRational(-2305, 3409), JcRational(180, 3409), 0)));
        Check("joint-analytic-anchor-angular-a", JcNear(a.State.AngularMomentum.ZRaw, JcRational(1860, 3409)));
        Check("joint-analytic-anchor-angular-b", JcNear(b.State.AngularMomentum.ZRaw, JcRational(-900, 3409)));
        var momentum = a.State.Velocity * Fix64.FromRaw(3 * S) + b.State.Velocity * Fix64.FromRaw(5 * S);
        var angular = a.State.AngularMomentum + b.State.AngularMomentum
            + PhysicsVector3.Cross(a.State.Position, a.State.Velocity * Fix64.FromRaw(3 * S))
            + PhysicsVector3.Cross(b.State.Position, b.State.Velocity * Fix64.FromRaw(5 * S));
        Check("joint-linear-momentum", JcNear(momentum, new(-5 * S, 0, 0), 4295));
        Check("joint-total-angular-momentum", JcNear(angular, new(0, 0, 5 * S / 2), 42950));
        Payload.Add("joint-analytic\tball\t" + JcState(state) + "\t" + V(a.State.Velocity) + "\t" + V(b.State.Velocity));

        var fixedBody = new ContactBody(GBody(1, RigidShape.Box, new(S, S, S)), true);
        var door = new ContactBody(GBody(2, RigidShape.Box, new(S, S, S)) with { AngularMomentum = new(2 * S, 4 * S, 6 * S) });
        var hinge = JcHinge(2, 1, 2); state = new(2, default, default, 0, 0);
        RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
        Check("hinge-removes-two-angular-axes", JcNear(door.State.AngularMomentum, new(0, 0, 6 * S)));
        Check("hinge-independent-angular-impulse", JcNear(state.AlignmentImpulse, new(-2 * S, -4 * S, 0)));
        Check("hinge-free-axis-unchanged", door.State.AngularMomentum.ZRaw == 6 * S);

        foreach (long direction in new[] { -1L, 1L })
        {
            door = new(GBody(2, RigidShape.Box, new(S, S, S))); state = new(2, default, default, 0, 0);
            hinge = JcHinge(2, 1, 2, speed: direction * 2 * S, torque: 128 * S, motor: true);
            for (int i = 0; i < 12; i++) RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
            Check("hinge-motor-torque-cap-" + direction, state.MotorImpulseRaw == direction * S / 2);
            Check("hinge-motor-analytic-speed-" + direction, JcNear(RigidContactSolver.AngularVelocity(door).ZRaw, direction * S / 4));
            door = new(GBody(2, RigidShape.Box, new(S, S, S))); state = new(2, default, default, 0, 0);
            hinge = hinge with { LimitEnabled = true, LowerAngleRaw = direction > 0 ? -S / 2 : 0, UpperAngleRaw = direction > 0 ? 0 : S / 2 };
            for (int i = 0; i < 12; i++) RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
            Check("hinge-motor-limit-conflict-" + direction, JcNear(door.State.AngularMomentum.ZRaw, 0, 64)
                && JcNear(state.LimitImpulseRaw, -direction * S / 2, 64));
            hinge = hinge with { LowerAngleRaw = 0, UpperAngleRaw = 0 };
            RigidJointSolver.ValidateState(hinge, state, fixedBody, door, S / 256);
            Payload.Add("joint-analytic\thinge-limit-" + direction + "\t" + JcState(state));
            door = new(GBody(2, RigidShape.Box, new(S, S, S))); state = new(2, default, default, 0, 0);
            for (int i = 0; i < 12; i++) RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
            Check("hinge-locked-angle-bilateral-motor-" + direction, JcNear(door.State.AngularMomentum.ZRaw, 0, 64)
                && state.MotorImpulseRaw == direction * S / 2 && JcNear(state.LimitImpulseRaw, -direction * S / 2, 64));
            RigidJointSolver.ValidateState(hinge, state, fixedBody, door, S / 256);
            var lockedState = state; var lockedMomentum = door.State.AngularMomentum;
            RigidJointSolver.WarmStart(hinge, ref fixedBody, ref door, ref state, S / 256);
            Check("hinge-locked-warm-both-limit-signs-" + direction, state.LimitImpulseRaw == lockedState.LimitImpulseRaw
                && state.MotorImpulseRaw == lockedState.MotorImpulseRaw && door.State.AngularMomentum == lockedMomentum);
            Payload.Add("joint-analytic\thinge-locked-" + direction + "\t" + JcState(state));

            // A new substep first reapplies the old warm impulse. Reversing the
            // speed target then changes the accumulated torque, rather than adding
            // the motor cap once per velocity iteration.
            door = new(GBody(2, RigidShape.Box, new(S, S, S))); state = new(2, default, default, 0, 0);
            hinge = JcHinge(2, 1, 2, speed: direction * 2 * S, torque: 128 * S, motor: true);
            for (int i = 0; i < 12; i++) RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
            hinge = hinge with { MotorSpeedRaw = -direction * 2 * S };
            for (int substep = 0; substep < 2; substep++)
            {
                RigidJointSolver.WarmStart(hinge, ref fixedBody, ref door, ref state, S / 256);
                for (int i = 0; i < 12; i++) RigidJointSolver.SolveVelocity(hinge, ref fixedBody, ref door, ref state, S / 256);
            }
            Check("hinge-warm-motor-direction-reversal-" + direction, state.MotorImpulseRaw == -direction * S / 2
                && JcNear(door.State.AngularMomentum.ZRaw, -direction * S / 2, 64));
            Payload.Add("joint-analytic\thinge-reversed-" + direction + "\t" + JcState(state));
        }
        foreach (long angle in new[] { -2 * S, -S / 2, 0L, S / 2, 2 * S })
        {
            door = new(GBody(2, RigidShape.Box, new(S, S, S), q: JcAngle(angle)));
            hinge = JcHinge(2, 1, 2);
            var diagnostics = RigidJointSolver.Evaluate(hinge, fixedBody, door);
            Check("hinge-cordic-independent-angle-" + angle, JcNear(diagnostics.AngleRaw, angle, 128));
            Payload.Add("joint-angle\t" + I(angle) + "\t" + I(diagnostics.AngleRaw));
        }
    }

    private static void JcJointValidation()
    {
        var a = new ContactBody(GBody(1, RigidShape.Box, new(S, S, S)), true);
        var b = new ContactBody(GBody(2, RigidShape.Box, new(S, S, S)));
        var hinge = JcHinge(1, 1, 2);
        Check("joint-zero-axis-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { LocalAxisA = default }, a, b)));
        Check("joint-parallel-reference-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { LocalReferenceA = PhysicsVector3.UnitZ }, a, b)));
        Check("joint-zero-id-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { Id = 0 }, a, b)));
        Check("joint-wrong-body-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { BodyB = 3 }, a, b)));
        Check("joint-inverted-limit-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { LowerAngleRaw = S, UpperAngleRaw = -S }, a, b)));
        Check("joint-motor-bounds-rejected", JcReject(() => RigidJointSolver.Validate(hinge with { MotorSpeedRaw = 8 * S + 1 }, a, b)));
        Check("joint-static-static-rejected", JcReject(() => RigidJointSolver.Validate(hinge, a, b with { IsStatic = true })));
        Check("ball-hinge-option-rejected", JcReject(() => RigidJointSolver.Validate(JcBall(1, 1, 2) with { MotorEnabled = true }, a, b)));
        Check("joint-inactive-signed-limit-state-rejected", JcReject(() => RigidJointSolver.ValidateState(
            hinge with { LimitEnabled = true, LowerAngleRaw = -S, UpperAngleRaw = S }, new(1, default, default, S, 0), a, b, S / 256)));
        Check("joint-wrong-state-id-rejected", JcReject(() => RigidJointSolver.ValidateState(hinge, new(2, default, default, 0, 0), a, b, S / 256)));
    }

    private static void JcJointWorlds(string output)
    {
        var staticBody = new ContactBody(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0)), true);
        var pendulum = new ContactBody(GBody(2, RigidShape.Sphere, new(S / 4, 0, 0), new(S, -S, 0)));
        var ball = JcBall(1, 1, 2, anchorB: new(-S, S, 0));
        var world = new RigidDynamicsWorld([staticBody, pendulum], settings: new(new(0, -8 * S, 0), 0, 0, true), joints: [ball]);
        long maximum = 0;
        for (int tick = 0; tick < 256; tick++)
        {
            world.Step(); var d = world.JointDiagnostics[0]; maximum = Math.Max(maximum, d.AnchorErrorRaw);
            Check("ball-pendulum-anchor-" + tick, d.AnchorErrorRaw <= S / 1024);
            Payload.Add("joint-tick\tpendulum\t" + tick + "\t" + Convert.ToHexString(world.Save()));
        }
        Check("ball-pendulum-warm-state-nonzero", world.JointStates[0].LinearImpulse != default);
        File.WriteAllBytes(Path.Combine(output, "joint-pendulum-final.bin"), world.Save());
        Payload.Add("joint-residual\tpendulum\t" + I(maximum));
        foreach (long direction in new[] { -1L, 1L })
        {
            var door = new ContactBody(GBody(2, RigidShape.Box, new(S, S / 8, S), new(S, 0, 0)));
            var hinge = JcHinge(1, 1, 2, new(-S, 0, 0), -S / 2, S / 2, direction * 2 * S, 16 * S, true, true)
                with { LocalAxisA = PhysicsVector3.UnitY, LocalAxisB = PhysicsVector3.UnitY };
            world = new([staticBody, door], settings: new(new(0, -8 * S, 0), 0, 0, true), joints: [hinge]);
            long anchorMaximum = 0, axisMaximum = 0;
            for (int tick = 0; tick < 256; tick++)
            {
                world.Step(); var d = world.JointDiagnostics[0]; var state = world.JointStates[0];
                anchorMaximum = Math.Max(anchorMaximum, d.AnchorErrorRaw); axisMaximum = Math.Max(axisMaximum, d.AxisErrorRaw);
                Check("hinge-door-anchor-axis-" + direction + "-" + tick, d.AnchorErrorRaw <= S / 1024 && d.AxisErrorRaw <= S / 1024);
                Check("hinge-door-limit-motor-" + direction + "-" + tick, d.AngleRaw >= -S / 2 - S / 512 && d.AngleRaw <= S / 2 + S / 512
                    && Int128.Abs((Int128)state.MotorImpulseRaw) <= 16 * S / 256 + 64);
                Payload.Add("joint-tick\tdoor-" + direction + "\t" + tick + "\t" + Convert.ToHexString(world.Save()));
            }
            Payload.Add("joint-residual\tdoor-" + direction + "\t" + I(anchorMaximum) + "," + I(axisMaximum));
            Check("hinge-door-reached-authored-limit-" + direction, JcNear(world.JointDiagnostics[0].AngleRaw, direction * S / 2, S / 512));
            var saved = world.Save(); var loaded = RigidDynamicsWorld.Load(saved);
            Check("hinge-door-complete-save-load-" + direction, saved.SequenceEqual(loaded.Save()));
        }
    }

    private static void JcSweepCheck(string name, SweepHit? hit, long fraction, PhysicsVector3? point = null)
    {
        Check("sweep-hit-" + name, hit.HasValue);
        var actual = hit!.Value;
        Check("sweep-fraction-" + name, JcNear(actual.FractionRaw, fraction, 4096));
        Check("sweep-normal-unit-" + name, JcNear(PhysicsVector3.Dot(actual.Normal, actual.Normal).Raw, S, 8));
        if (point.HasValue) Check("sweep-independent-point-" + name, JcNear(actual.Point, point.Value, 4096));
        Payload.Add("sweep\t" + name + "\t" + actual.TargetId + ":" + I(actual.FractionRaw) + ":" + V(actual.Point) + ":" + V(actual.Normal));
    }

    private static void JcCyclicLimits(string output)
    {
        const long pi = 13_493_037_705;
        var fixedBody = new ContactBody(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2)), true);
        foreach (long direction in new[] { -1L, 1L })
        {
            long lower = direction > 0 ? 0 : -pi, upper = direction > 0 ? pi : 0;
            var definition = JcHinge(1, 1, 2, lower: lower, upper: upper, speed: direction * 4 * S, torque: 128 * S, limit: true, motor: true);
            var body = new ContactBody(GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2), q: JcAngle(direction * (pi - S / 1000)))
                with { AngularMomentum = new(0, 0, direction * 2 * S) });
            var world = new RigidDynamicsWorld([fixedBody, body], joints: [definition]);
            for (int tick = 0; tick < 256; tick++)
            {
                world.Step(); var diagnostic = world.JointDiagnostics[0];
                long distance = diagnostic.AngleRaw - direction * pi;
                // Independent endpoint geometry: principal angles differing by a
                // complete circle have the same endpoint distance.
                if (distance > pi) distance -= 2 * pi;
                else if (distance < -pi) distance += 2 * pi;
                Check("hinge-pi-crossing-world-residual-" + direction + "-" + tick,
                    Math.Abs(distance) <= S / 512 && diagnostic.AnchorErrorRaw <= S / 1024 && diagnostic.AxisErrorRaw <= S / 1024);
                Check("hinge-pi-crossing-motor-cap-" + direction + "-" + tick, Int128.Abs((Int128)world.JointStates[0].MotorImpulseRaw) <= S / 2 + 64);
                Payload.Add("joint-tick\tpi-endpoint-" + direction + "\t" + tick + "\t" + Convert.ToHexString(world.Save()));
            }
            var saved = world.Save();
            Check("hinge-pi-crossing-snapshot-self-load-" + direction, saved.SequenceEqual(RigidDynamicsWorld.Load(saved).Save()));
            File.WriteAllBytes(Path.Combine(output, "joint-pi-" + direction + "-final.bin"), saved);

            // A pose on the other side of the principal branch is near the same
            // endpoint, not near the distant opposite end of the numeric interval.
            long outside = direction > 0 ? -pi + S / 1000 : pi - S / 1000;
            Check("hinge-nearest-wrapped-endpoint-" + direction,
                RigidJointSolver.LimitViolationRaw(definition, outside) == S / 1000);
            body = new(GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2), q: JcAngle(outside)));
            var state = new JointState(1, default, default, -direction * S / 10, 0);
            RigidJointSolver.ValidateState(definition, state, fixedBody, body, S / 256);
            var oppositeState = state with { LimitImpulseRaw = direction * S / 10 };
            Check("hinge-wrapped-wrong-endpoint-state-rejected-" + direction,
                JcReject(() => RigidJointSolver.ValidateState(definition, oppositeState, fixedBody, body, S / 256)));
            RigidJointSolver.WarmStart(definition, ref fixedBody, ref body, ref state, S / 256);
            Check("hinge-wrapped-correct-endpoint-warm-retained-" + direction, state.LimitImpulseRaw == -direction * S / 10);
            var locked = definition with { LowerAngleRaw = direction * pi, UpperAngleRaw = direction * pi, MotorEnabled = false };
            for (int iteration = 0; iteration < 16; iteration++) RigidJointSolver.SolvePosition(locked, ref fixedBody, ref body);
            Check("hinge-locked-pi-cyclic-position-" + direction,
                RigidJointSolver.LimitViolationRaw(locked, RigidJointSolver.Evaluate(locked, fixedBody, body).AngleRaw) <= 128);
        }
        var fullRange = JcHinge(1, 1, 2, lower: -pi, upper: pi, limit: true);
        foreach (long angle in new[] { -pi, -S, 0L, S, pi })
            Check("hinge-full-circle-no-limit-" + angle, RigidJointSolver.LimitViolationRaw(fullRange, angle) == 0);
        var freeBody = new ContactBody(GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2), q: JcAngle(pi)) with { AngularMomentum = new(0, 0, 2 * S) });
        var freeState = new JointState(1, default, default, 0, 0);
        RigidJointSolver.SolveVelocity(fullRange, ref fixedBody, ref freeBody, ref freeState, S / 256);
        Check("hinge-full-circle-free-spin", freeBody.State.AngularMomentum.ZRaw == 2 * S && freeState.LimitImpulseRaw == 0);
        Check("hinge-full-circle-stale-limit-state-rejected", JcReject(() => RigidJointSolver.ValidateState(fullRange,
            freeState with { LimitImpulseRaw = S / 10 }, fixedBody, freeBody, S / 256)));
        var narrowExcludedArc = JcHinge(1, 1, 2, lower: -pi + S / 1000, upper: pi - S / 1000, limit: true);
        freeBody = new(GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2), q: JcAngle(pi - 2 * (S / 1000)))
            with { AngularMomentum = new(0, 0, 2 * S) });
        freeState = new(1, default, default, 0, 0);
        RigidJointSolver.SolveVelocity(narrowExcludedArc, ref fixedBody, ref freeBody, ref freeState, S / 256);
        Check("hinge-predictive-no-jump-over-excluded-pi-arc", freeState.LimitImpulseRaw < 0
            && Math.Abs(RigidContactSolver.AngularVelocity(freeBody).ZRaw) <= S / 2);
        var tie = JcHinge(1, 1, 2, lower: -S / 2, upper: S / 2, limit: true);
        var tieBody = new ContactBody(GBody(2, RigidShape.Box, new(S, S, S), q: new(0, 0, S, 0)));
        RigidJointSolver.SolvePosition(tie, ref fixedBody, ref tieBody);
        Check("hinge-cyclic-endpoint-tie-lower", RigidJointSolver.Evaluate(tie, fixedBody, tieBody).AngleRaw < 0);
        Payload.Add("joint-cyclic\tlower-endpoint-tie\t" + I(RigidJointSolver.Evaluate(tie, fixedBody, tieBody).AngleRaw));
    }

    private static void JcSweeps()
    {
        var sphere = GBody(1, RigidShape.Sphere, new(S, 0, 0), new(0, 3 * S, 0));
        var plane = new RigidPlane(9, PhysicsVector3.UnitY, 0);
        JcSweepCheck("plane", RigidSweep.SphereAgainstPlane(sphere, new(0, -4 * S, 0), plane), S / 2, default(PhysicsVector3));
        Check("sweep-plane-away-miss", RigidSweep.SphereAgainstPlane(sphere, new(0, S, 0), plane) is null);
        Check("sweep-plane-tiny-displacement-miss", RigidSweep.SphereAgainstPlane(sphere, new(0, -1, 0), plane) is null);
        sphere = sphere with { Position = default };
        var target = GBody(2, RigidShape.Sphere, new(S, 0, 0), new(4 * S, 0, 0));
        JcSweepCheck("relative-spheres", RigidSweep.SphereAgainstSphere(sphere, new(4 * S, 0, 0), target, new(-2 * S, 0, 0)), JcRational(1, 3), new(JcRational(7, 3), 0, 0));
        target = target with { Position = new(3 * S, 2 * S, 0) };
        JcSweepCheck("sphere-exact-tangent", RigidSweep.SphereAgainstSphere(sphere, new(6 * S, 0, 0), target), S / 2, new(3 * S, S, 0));
        Check("sweep-sphere-clear-miss", RigidSweep.SphereAgainstSphere(sphere, new(6 * S, 0, 0), target with { Position = new(3 * S, 2 * S + S / 100, 0) }) is null);
        Check("sweep-sphere-tiny-displacement-miss", RigidSweep.SphereAgainstSphere(sphere, new(1, 0, 0), target with { Position = new(100 * S, 0, 0) }) is null);
        JcSweepCheck("initial-sphere-overlap", RigidSweep.SphereAgainstSphere(sphere, default, target with { Position = new(S, 0, 0) }), 0);

        var box = GBody(2, RigidShape.Box, new(S, S, S));
        sphere = GBody(1, RigidShape.Sphere, new(S / 2, 0, 0), new(-3 * S, 0, 0));
        JcSweepCheck("box-face", RigidSweep.SphereAgainstStaticBox(sphere, new(6 * S, 0, 0), box), S / 4, new(-S, 0, 0));
        BigInteger edgeDistance = HPSqrt(3 * HP * HP / 16), cornerDistance = HPSqrt(HP * HP / 8);
        long edgeFraction = (long)HPRound((2 * HP - edgeDistance) * S, 6 * HP);
        long cornerFraction = (long)HPRound((2 * HP - cornerDistance) * S, 6 * HP);
        JcSweepCheck("box-edge", RigidSweep.SphereAgainstStaticBox(sphere with { Position = new(-3 * S, 5 * S / 4, 0) }, new(6 * S, 0, 0), box), edgeFraction, new(-S, S, 0));
        JcSweepCheck("box-corner", RigidSweep.SphereAgainstStaticBox(sphere with { Position = new(-3 * S, 5 * S / 4, 5 * S / 4) }, new(6 * S, 0, 0), box), cornerFraction, new(-S, S, S));
        JcSweepCheck("box-edge-exact-tangent", RigidSweep.SphereAgainstStaticBox(sphere with { Position = new(-3 * S, 3 * S / 2, 0) }, new(6 * S, 0, 0), box), JcRational(1, 3), new(-S, S, 0));
        Check("sweep-expanded-aabb-corner-false-hit-rejected", RigidSweep.SphereAgainstStaticBox(sphere with { Position = new(-3 * S, R("1.4"), R("1.4")) }, new(6 * S, 0, 0), box) is null);
        Check("sweep-box-zero-displacement-miss", RigidSweep.SphereAgainstStaticBox(sphere, default, box) is null);
        JcSweepCheck("initial-box-containment", RigidSweep.SphereAgainstStaticBox(sphere with { Position = default }, default, box), 0);
        box = box with { Definition = box.Definition with { Dimensions = new(S, 2 * S, S / 2) }, Orientation = new(0, 0, R("0.6"), R("0.8")) };
        var rotatedSphere = sphere with { Position = new(R("-0.84"), R("-2.88"), 0) };
        JcSweepCheck("rotated-box-face", RigidSweep.SphereAgainstStaticBox(rotatedSphere, new(R("1.68"), R("5.76"), 0), box), S / 4, new(R("-0.28"), R("-0.96"), 0));
        Check("sweep-moving-box-authoring-rejected", JcReject(() => RigidSweep.SphereAgainstPlane(box, default, plane)));
        Check("sweep-nonstatic-target-rejected", JcReject(() => RigidSweep.SphereAgainstStaticBox(sphere, default, box with { Velocity = PhysicsVector3.UnitX })));
        Check("sweep-invalid-plane-rejected", JcReject(() => RigidSweep.SphereAgainstPlane(sphere, default, plane with { Normal = default })));
        Check("sweep-duplicate-target-id-rejected", JcReject(() => RigidSweep.SphereAgainstSphere(sphere, default, sphere)));
        Check("sweep-invalid-displacement-rejected", JcReject(() => RigidSweep.SphereAgainstPlane(sphere, new(64 * S + 1, 0, 0), plane)));
        JcSweepBands();
    }

    private static long JcBandEntry(long distanceAlongPath, long expandedRadius, long closestDistance, long displacement)
    {
        // Independent Q128 geometry: the band is a circle around the true surface.
        // Production uses a scaled integer discriminant and piecewise raw segments.
        BigInteger perpendicular = ((BigInteger)expandedRadius * expandedRadius - (BigInteger)closestDistance * closestDistance) * HP * HP;
        BigInteger distance = HPSqrt(perpendicular);
        return (long)HPRound(((BigInteger)distanceAlongPath * HP - distance) * S, (BigInteger)displacement * HP);
    }

    private static void JcSweepBands()
    {
        const long band = 4096;
        var moving = GBody(1, RigidShape.Sphere, new(S, 0, 0));
        var sphereTarget = GBody(2, RigidShape.Sphere, new(S, 0, 0));
        var box = GBody(2, RigidShape.Box, new(S, S, S));
        var plane = new RigidPlane(9, PhysicsVector3.UnitY, 0);
        JcSweepCheck("plane-one-raw-gap-true-toi-priority", RigidSweep.SphereAgainstPlane(moving with { Position = new(0, S + 1, 0) }, new(0, -2, 0), plane), S / 2);
        JcSweepCheck("sphere-one-raw-gap-true-toi-priority", RigidSweep.SphereAgainstSphere(moving, new(2, 0, 0), sphereTarget with { Position = new(2 * S + 1, 0, 0) }), S / 2);
        JcSweepCheck("box-one-raw-gap-true-toi-priority", RigidSweep.SphereAgainstStaticBox(moving with { Position = new(2 * S + 1, 0, 0) }, new(-2, 0, 0), box), S / 2);
        foreach (long gap in new[] { 100L, band })
        {
            JcSweepCheck("plane-start-band-" + gap, RigidSweep.SphereAgainstPlane(moving with { Position = new(0, S + gap, 0) }, default, plane), 0);
            JcSweepCheck("sphere-start-band-" + gap, RigidSweep.SphereAgainstSphere(moving, default, sphereTarget with { Position = new(2 * S + gap, 0, 0) }), 0);
            JcSweepCheck("box-start-band-" + gap, RigidSweep.SphereAgainstStaticBox(moving with { Position = new(2 * S + gap, 0, 0) }, default, box), 0);
            long planeFraction = (long)HPRound(((BigInteger)2 * S + gap - band) * S, 2 * S);
            JcSweepCheck("plane-finite-path-band-" + gap, RigidSweep.SphereAgainstPlane(moving with { Position = new(0, 3 * S + gap, 0) }, new(0, -2 * S, 0), plane), planeFraction);
            JcSweepCheck("sphere-near-tangent-band-" + gap, RigidSweep.SphereAgainstSphere(moving, new(6 * S, 0, 0),
                sphereTarget with { Position = new(3 * S, 2 * S + gap, 0) }), JcBandEntry(3 * S, 2 * S + band, 2 * S + gap, 6 * S));
            JcSweepCheck("box-edge-near-tangent-band-" + gap, RigidSweep.SphereAgainstStaticBox(moving with { Position = new(-3 * S, 2 * S + gap, 0) },
                new(6 * S, 0, 0), box), JcBandEntry(2 * S, S + band, S + gap, 6 * S));
        }
        long outside = band + 1;
        Check("sweep-plane-4097-start-miss", RigidSweep.SphereAgainstPlane(moving with { Position = new(0, S + outside, 0) }, default, plane) is null);
        Check("sweep-sphere-4097-start-miss", RigidSweep.SphereAgainstSphere(moving, default, sphereTarget with { Position = new(2 * S + outside, 0, 0) }) is null);
        Check("sweep-box-4097-start-miss", RigidSweep.SphereAgainstStaticBox(moving with { Position = new(2 * S + outside, 0, 0) }, default, box) is null);
        Check("sweep-plane-4097-finite-path-miss", RigidSweep.SphereAgainstPlane(moving with { Position = new(0, 3 * S + outside, 0) }, new(0, -2 * S, 0), plane) is null);
        Check("sweep-sphere-4097-tangent-miss", RigidSweep.SphereAgainstSphere(moving, new(6 * S, 0, 0), sphereTarget with { Position = new(3 * S, 2 * S + outside, 0) }) is null);
        Check("sweep-box-4097-edge-tangent-miss", RigidSweep.SphereAgainstStaticBox(moving with { Position = new(-3 * S, 2 * S + outside, 0) }, new(6 * S, 0, 0), box) is null);
    }
}
