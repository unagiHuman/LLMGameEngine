using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

// Focused memo boundaries. The parent owns Build, execution and report output.
internal static class ContactInertiaChecks
{
    private const long S = Fix64.Scale;

    internal static IReadOnlyList<string> Run()
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        static bool Refused(Action action, string code)
        {
            try { action(); return false; }
            catch (RigidBodyException e) when (e.Code == code) { return true; }
        }
        static bool ArithmeticRefused<T>(Action action) where T : ArithmeticException
        {
            try { action(); return false; }
            catch (T) { return true; }
        }

        var box = RigidGeometry.Box(new(S / 2, S / 4, 3 * S / 4));
        var offset = new PhysicsVector3(S / 2, S / 4, 0);
        var compound = RigidGeometry.Compound([
            new(1, box, offset, PhysicsQuaternion.Identity, S),
            new(2, box, -offset, PhysicsQuaternion.Identity, S)]);
        Check(compound.UnitInverseInertia.M12Raw != 0, "inertia-memo-nondiagonal-compound-input");

        long[] masses = [S, S + 1, 5 * S / 3, 16 * S, 2 * S + 123, S, S + 1];
        foreach (var geometry in new[] { box, compound })
        {
            bool exact = true;
            for (int repeat = 0; repeat < 3; repeat++)
            foreach (long mass in masses)
            {
                var body = RigidShapeMassProperties.CreateBody(1, mass, geometry, default);
                var expected = DivideTensor(geometry.UnitInverseInertia, mass);
                exact &= RigidShapeMassProperties.BodyInverseInertia(body) == expected;
                exact &= RigidShapeMassProperties.BodyInverseInertia(body) == expected;
            }
            Check(exact, "inertia-memo-alternating-shared-masses-" + geometry.ShapeKind);
        }

        var shared = RigidShapeMassProperties.CreateBody(1, S, compound, default);
        var momentum = new PhysicsVector3(S / 64, -S / 128, S / 256);
        var turn = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize();
        var initial = shared with { State = shared.State with { AngularMomentum = momentum } };
        var rotated = initial with { State = initial.State with { Orientation = turn } };
        var initialExpected = WorldInverse(compound, S, PhysicsQuaternion.Identity, momentum);
        var rotatedExpected = WorldInverse(compound, S, turn, momentum);
        Check(initialExpected != rotatedExpected
            && RigidContactSolver.WorldInverseInertia(initial, momentum) == initialExpected
            && RigidContactSolver.WorldInverseInertia(rotated, momentum) == rotatedExpected
            && RigidContactSolver.AngularVelocity(rotated) == rotatedExpected,
            "inertia-memo-current-orientation-three-rounded-transforms");

        PhysicsQuaternion[] orientations = [PhysicsQuaternion.Identity, turn,
            new(0, 3037000500, 0, 3037000500), new(0, 0, 0, S + 32), -turn];
        bool matrixExact = true;
        for (int repeat = 0; repeat < 3; repeat++)
        foreach (var orientation in orientations)
        {
            var body = shared with { State = shared.State with { Orientation = orientation } };
            var expected = WorldInverse(compound, S, orientation, momentum);
            matrixExact &= RigidContactSolver.WorldInverseInertia(body, momentum) == expected;
            matrixExact &= RigidContactSolver.WorldInverseInertia(body, momentum) == expected;
        }
        Check(matrixExact, "orientation-memo-exact-raw-key-three-rounded-transforms-and-inclusive-norm-boundary");

        static bool MatrixOrientationRefused(Action action)
        {
            try { action(); return false; }
            catch (ArgumentOutOfRangeException) { return true; }
        }
        Check(MatrixOrientationRefused(() => _ = RigidContactSolver.WorldInverseInertia(
                shared with { State = shared.State with { Orientation = new(0, 0, 0, S + 33) } }, momentum))
            && MatrixOrientationRefused(() => _ = RigidContactSolver.WorldInverseInertia(
                shared with { State = shared.State with { Orientation = PhysicsQuaternion.Zero } }, momentum))
            && ArithmeticRefused<OverflowException>(() => _ = RigidContactSolver.WorldInverseInertia(
                shared with { State = shared.State with { Orientation = new(long.MaxValue, 0, 0, long.MaxValue) } }, momentum))
            && RigidContactSolver.WorldInverseInertia(rotated, momentum) == rotatedExpected,
            "orientation-memo-failed-matrix-keeps-following-valid-result");

        var plain = RigidShapeMassProperties.CreateBody(1, S, box, default);
        var staticProxy = RigidShapeMassProperties.CreateBody(90, S, RigidGeometry.Sphere(S / 4),
            new(0, -2 * S, 0), isStatic: true);
        var contact = new RigidContact(1, 90, 0, default, PhysicsVector3.UnitY, 0);
        void Validate(ContactBody body) => _ = RigidContactSolver.NormalEffectiveMass(body, staticProxy, contact);
        _ = RigidShapeMassProperties.BodyInverseInertia(plain);
        var definition = plain.State.Definition;
        bool definitionsRefused = true;
        foreach (var replacement in new[] {
            definition with { Id = 0 }, definition with { MassRaw = S - 1 },
            definition with { MassRaw = 16 * S + 1 }, definition with { Shape = RigidShape.Sphere },
            definition with { Dimensions = default } })
            definitionsRefused &= Refused(() => Validate(plain with { State = plain.State with { Definition = replacement } }), "SHAPE_BODY_DEFINITION");
        Check(definitionsRefused, "inertia-memo-warm-hit-keeps-all-definition-checks");

        Check(Refused(() => Validate(plain with { State = plain.State with { Velocity = new(33 * S, 0, 0) } }), "DYNAMICS_BOUNDS")
            && Refused(() => Validate(plain with { State = plain.State with { AngularMomentum = new(4097 * S, 0, 0) } }), "DYNAMICS_BOUNDS")
            && Refused(() => Validate(plain with { State = plain.State with { Orientation = PhysicsQuaternion.Zero } }), "RIGID_ORIENTATION")
            && Refused(() => Validate(plain with { State = plain.State with { Orientation = -PhysicsQuaternion.Identity } }), "RIGID_ORIENTATION"),
            "inertia-memo-warm-hit-keeps-state-and-canonical-orientation-checks");

        var excessive = plain with { State = plain.State with {
            AngularMomentum = RigidShapeMassProperties.BodyInertia(plain).Transform(new(17 * S, 0, 0)) } };
        Check(Refused(() => Validate(excessive), "RIGID_ANGULAR_SPEED")
            && Refused(() => Validate(excessive with { IsStatic = true }), "RIGID_ANGULAR_SPEED"),
            "inertia-memo-angular-speed-check-including-static-authoring-retained");

        Check(ArithmeticRefused<DivideByZeroException>(() => _ = RigidShapeMassProperties.BodyInverseInertia(
                plain with { State = plain.State with { Definition = definition with { MassRaw = 0 } } }))
            && ArithmeticRefused<OverflowException>(() => _ = RigidShapeMassProperties.BodyInverseInertia(
                plain with { State = plain.State with { Definition = definition with { MassRaw = 1 } } }))
            && RigidShapeMassProperties.BodyInverseInertia(plain) == DivideTensor(box.UnitInverseInertia, S),
            "inertia-memo-failed-calculation-keeps-following-valid-result");

        var slipping = plain with { State = plain.State with {
            Velocity = new(S / 3, 0, -S / 5), AngularMomentum = momentum } };
        var noImpulse = RigidFrictionSolver.ResolveMaterialImpact(slipping, staticProxy, contact, new(0, 0));
        Check(noImpulse.NormalImpulseRaw == 0 && noImpulse.TangentImpulse == default
            && noImpulse.BodyA == slipping && noImpulse.BodyB == staticProxy,
            "zero-impulse-contact-preserves-complete-dynamic-and-static-state");

        var world = new RigidDynamicsWorld([plain]);
        var saved = world.Save();
        int hash = box.GetHashCode();
        foreach (long mass in masses)
            _ = RigidShapeMassProperties.BodyInverseInertia(plain with { State = plain.State with { Definition = definition with { MassRaw = mass } } });
        foreach (var orientation in orientations)
            _ = RigidContactSolver.WorldInverseInertia(plain with { State = plain.State with { Orientation = orientation } }, momentum);
        Check(box.GetHashCode() == hash && box.Equals(RigidGeometry.Box(box.Dimensions))
            && world.Save().AsSpan().SequenceEqual(saved), "inertia-memo-derived-entry-not-in-equality-hash-or-save");

        // Geometry can be shared by independent owners on different threads.
        // Alternate masses so a torn (mass,tensor) publication would be observable.
        int incorrect = 0;
        Parallel.For(0, 128, i =>
        {
            long mass = masses[i % masses.Length];
            var body = shared with { State = shared.State with { Definition = shared.State.Definition with { MassRaw = mass } } };
            var expected = DivideTensor(compound.UnitInverseInertia, mass);
            if (RigidShapeMassProperties.BodyInverseInertia(body) != expected) Interlocked.Increment(ref incorrect);
        });
        Check(incorrect == 0, "inertia-memo-concurrent-shared-geometry-exact-mass-key");
        incorrect = 0;
        Parallel.For(0, 128, i =>
        {
            var orientation = orientations[i % orientations.Length];
            var body = shared with { State = shared.State with { Orientation = orientation } };
            var expected = WorldInverse(compound, S, orientation, momentum);
            if (RigidContactSolver.WorldInverseInertia(body, momentum) != expected) Interlocked.Increment(ref incorrect);
        });
        Check(incorrect == 0, "orientation-memo-concurrent-shared-geometry-complete-raw-key");
        return checks;
    }

    // Independent rational nearest-even scalar division of the immutable unit tensor.
    private static long DivideRaw(long value, long divisor)
    {
        BigInteger numerator = (BigInteger)value * S;
        var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), divisor, out var remainder);
        if (2 * remainder > divisor || 2 * remainder == divisor && !quotient.IsEven) quotient++;
        return checked((long)(numerator.Sign < 0 ? -quotient : quotient));
    }

    private static PhysicsMatrix3 DivideTensor(PhysicsMatrix3 value, long mass) => new(
        DivideRaw(value.M11Raw, mass), DivideRaw(value.M12Raw, mass), DivideRaw(value.M13Raw, mass),
        DivideRaw(value.M21Raw, mass), DivideRaw(value.M22Raw, mass), DivideRaw(value.M23Raw, mass),
        DivideRaw(value.M31Raw, mass), DivideRaw(value.M32Raw, mass), DivideRaw(value.M33Raw, mass));

    private static PhysicsVector3 WorldInverse(RigidGeometry geometry, long mass, PhysicsQuaternion orientation, PhysicsVector3 vector)
    {
        var rotation = orientation.ToMatrix3();
        return Transform(rotation, Transform(DivideTensor(geometry.UnitInverseInertia, mass), Transform(rotation.Transpose(), vector)));
    }

    private static PhysicsVector3 Transform(PhysicsMatrix3 matrix, PhysicsVector3 vector)
    {
        long Dot(long x, long y, long z)
        {
            BigInteger numerator = (BigInteger)x * vector.XRaw + (BigInteger)y * vector.YRaw + (BigInteger)z * vector.ZRaw;
            var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), S, out var remainder);
            if (2 * remainder > S || 2 * remainder == S && !quotient.IsEven) quotient++;
            return checked((long)(numerator.Sign < 0 ? -quotient : quotient));
        }
        return new(Dot(matrix.M11Raw, matrix.M12Raw, matrix.M13Raw),
            Dot(matrix.M21Raw, matrix.M22Raw, matrix.M23Raw), Dot(matrix.M31Raw, matrix.M32Raw, matrix.M33Raw));
    }
}
