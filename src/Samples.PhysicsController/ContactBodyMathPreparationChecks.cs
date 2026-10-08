using System.Reflection;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

// Reflection enters only the private phase scope. Numeric outputs, validation
// and exception ordering are compared through the unchanged public solver API.
internal static class ContactBodyMathPreparationChecks
{
    private const long S = Fix64.Scale;

    internal static IReadOnlyList<string> Run()
    {
        var checks = new List<string>();
        void Check(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        var type = Type.GetType("Engine.Physics.RigidBodyMathPreparation, Engine.Physics", true)!;
        var begin = type.GetMethod("Begin", BindingFlags.Static | BindingFlags.NonPublic)!;
        var current = type.GetProperty("Current", BindingFlags.Static | BindingFlags.NonPublic)!;
        IDisposable Begin(ContactBody[] bodies, bool enabled = true)
            => (IDisposable)begin.Invoke(null, [bodies, enabled])!;
        object? Current() => current.GetValue(null);
        PhysicsVector3 Original(ContactBody body, PhysicsVector3 vector)
        {
            using var disabled = Begin([], false);
            return RigidContactSolver.WorldInverseInertia(body, vector);
        }
        static string Failure(Action action)
        {
            try { action(); return "success"; }
            catch (RigidBodyException e) { return e.GetType().Name + ":" + e.Code; }
            catch (Exception e) { return e.GetType().Name; }
        }
        string OriginalFailure(Action action)
        {
            using var disabled = Begin([], false);
            return Failure(action);
        }

        var box = RigidGeometry.Box(new(S / 2, S / 4, 3 * S / 4));
        var offset = new PhysicsVector3(S / 2, S / 4, 0);
        var compound = RigidGeometry.Compound([
            new(1, box, offset, PhysicsQuaternion.Identity, S),
            new(2, box, -offset, PhysicsQuaternion.Identity, S)]);
        var momentum = new PhysicsVector3(S / 64, -S / 128, S / 256);
        var body = RigidShapeMassProperties.CreateBody(1, S, compound, default, angularMomentum: momentum);
        var turn = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize();
        var sibling = RigidShapeMassProperties.CreateBody(2, 2 * S, compound, new(S, 0, 0), orientation: turn);
        var originalBody = Original(body, momentum);
        var before = Current();
        using (var scope = Begin([body, sibling]))
        {
            var outer = Current();
            Check(outer is not null && !ReferenceEquals(outer, before), "body-math-private-phase-scope-installed");
            bool exact = true;
            ContactBody[] variants = [body,
                body with { State = body.State with { AngularMomentum = new(-S / 128, S / 256, S / 64) } },
                body with { State = body.State with { Orientation = turn } },
                body with { State = body.State with { Orientation = -turn } },
                body with { State = body.State with { Orientation = new(0, 0, 0, S + 32) } },
                body with { State = body.State with { Definition = body.State.Definition with { MassRaw = S + 1 } } },
                body with { State = body.State with { Position = new(S / 128, 0, 0), Velocity = new(S / 256, 0, 0) } },
                body with { Geometry = box },
                body with { State = body.State with { Definition = body.State.Definition with { Id = 77 } } },
                sibling];
            PhysicsVector3[] vectors = [momentum, new(S / 3 + 1, -S / 7 + 3, S / 11 - 1), default];
            for (int repeat = 0; repeat < 2; repeat++)
            foreach (var candidate in variants)
            {
                var expectedOmega = Original(candidate, candidate.State.AngularMomentum);
                exact &= RigidContactSolver.AngularVelocity(candidate) == expectedOmega
                    && RigidContactSolver.AngularVelocity(candidate) == expectedOmega;
                foreach (var vector in vectors)
                    exact &= RigidContactSolver.WorldInverseInertia(candidate, vector) == Original(candidate, vector);
            }
            Check(exact, "body-math-complete-pose-definition-geometry-momentum-key-three-transform-exact");

            var invalidQ = body with { State = body.State with { Orientation = PhysicsQuaternion.Zero } };
            var zeroMass = body with { State = body.State with { Definition = body.State.Definition with { MassRaw = 0 } } };
            ContactBody[] failures = [invalidQ,
                invalidQ with { State = invalidQ.State with { Definition = zeroMass.State.Definition } },
                body with { State = body.State with { Orientation = new(0, 0, 0, S + 33) } },
                body with { State = body.State with { Orientation = new(long.MaxValue, 0, 0, long.MaxValue) } },
                zeroMass,
                body with { State = body.State with { Definition = body.State.Definition with { MassRaw = 1 } } }];
            bool sameFailures = true;
            foreach (var candidate in failures)
            {
                void Calculate() => _ = RigidContactSolver.AngularVelocity(candidate);
                string expected = OriginalFailure(Calculate);
                sameFailures &= expected != "success" && Failure(Calculate) == expected
                    && Failure(Calculate) == expected;
            }
            Check(sameFailures && RigidContactSolver.AngularVelocity(body) == originalBody,
                "body-math-invalid-orientation-inertia-order-and-failure-not-adopted");

            var overflowing = body with { Geometry = box,
                State = body.State with { AngularMomentum = new(long.MaxValue, long.MaxValue, long.MaxValue) } };
            void Overflow() => _ = RigidContactSolver.AngularVelocity(overflowing);
            Check(OriginalFailure(Overflow) == nameof(OverflowException)
                && Failure(Overflow) == nameof(OverflowException)
                && Failure(Overflow) == nameof(OverflowException)
                && RigidContactSolver.AngularVelocity(body) == originalBody,
                "body-math-transform-overflow-keeps-next-successful-omega");

            var staticBad = zeroMass with { IsStatic = true,
                State = zeroMass.State with { Orientation = PhysicsQuaternion.Zero } };
            Check(RigidContactSolver.AngularVelocity(staticBad) == default
                && RigidContactSolver.WorldInverseInertia(staticBad, new(long.MaxValue, 0, 0)) == default,
                "body-math-static-priority-keeps-original-unused-math");
            var kinematic = RigidShapeMassProperties.CreateKinematicBody(1, S, box, default);
            static ContactBody Rate(ContactBody source, string property, object value)
            {
                object boxed = source;
                typeof(ContactBody).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(boxed, value);
                return (ContactBody)boxed;
            }
            var yaw = Rate(kinematic, "KinematicYawRateRaw", S / 2);
            var angular = Rate(yaw, "KinematicAngularVelocity", new PhysicsVector3(S / 4, S / 8, 0));
            Check(RigidContactSolver.AngularVelocity(kinematic) == default
                && RigidContactSolver.AngularVelocity(yaw) == new PhysicsVector3(0, S / 2, 0)
                && RigidContactSolver.AngularVelocity(angular) == new PhysicsVector3(S / 4, S / 8, 0)
                && RigidContactSolver.WorldInverseInertia(angular, momentum) == default,
                "body-math-kinematic-explicit-angular-before-yaw-before-static-priority");

            var plainSphere = new ContactBody(new(new(1, RigidShape.Sphere, S, new(S / 2, 0, 0)),
                default, default, PhysicsQuaternion.Identity, momentum));
            var plainBox = plainSphere with { State = plainSphere.State with {
                Definition = new(1, RigidShape.Box, S, box.Dimensions), Orientation = turn } };
            Check(RigidContactSolver.AngularVelocity(plainSphere) == Original(plainSphere, momentum)
                && RigidContactSolver.AngularVelocity(plainBox) == Original(plainBox, momentum),
                "body-math-geometry-null-sphere-and-box-stay-on-original-path");

            var proxy = RigidShapeMassProperties.CreateBody(90, S, RigidGeometry.Sphere(S / 4), default, isStatic: true);
            var contact = new RigidContact(1, 90, 0, default, PhysicsVector3.UnitY, 0);
            var invalidDefinition = body with { State = body.State with {
                Definition = body.State.Definition with { Dimensions = new(S / 8, 0, 0) } } };
            void ValidateDefinition() => _ = RigidContactSolver.NormalEffectiveMass(invalidDefinition, proxy, contact);
            void ValidateState() => _ = RigidContactSolver.NormalEffectiveMass(body with { State = body.State with {
                Velocity = new(33 * S, 0, 0) } }, proxy, contact);
            Check(OriginalFailure(ValidateDefinition) == "RigidBodyException:SHAPE_BODY_DEFINITION"
                && Failure(ValidateDefinition) == "RigidBodyException:SHAPE_BODY_DEFINITION"
                && OriginalFailure(ValidateState) == "RigidBodyException:DYNAMICS_BOUNDS"
                && Failure(ValidateState) == "RigidBodyException:DYNAMICS_BOUNDS",
                "body-math-warm-pure-math-does-not-certify-body-validation");

            using (var disabled = Begin([], false))
                Check(Current() is null && RigidContactSolver.AngularVelocity(body) == originalBody,
                    "body-math-disabled-nested-phase-suspends-outer-scope");
            Check(ReferenceEquals(Current(), outer), "body-math-disabled-nested-phase-restores-outer-scope");
            using (var nested = Begin([sibling]))
                Check(Current() is not null && !ReferenceEquals(Current(), outer)
                    && RigidContactSolver.AngularVelocity(body) == originalBody,
                    "body-math-enabled-nested-phase-has-independent-roster");
            Check(ReferenceEquals(Current(), outer) && RigidContactSolver.AngularVelocity(body) == originalBody,
                "body-math-enabled-nested-phase-restores-outer-receipt");

            int wrong = 0;
            Parallel.For(0, 16, i =>
            {
                var candidate = body with { State = body.State with {
                    Definition = body.State.Definition with { MassRaw = i % 2 == 0 ? S : 2 * S },
                    Orientation = i % 2 == 0 ? PhysicsQuaternion.Identity : turn } };
                var expected = Original(candidate, momentum);
                using var workerScope = Begin([candidate]);
                if (RigidContactSolver.AngularVelocity(candidate) != expected
                    || RigidContactSolver.AngularVelocity(candidate) != expected) Interlocked.Increment(ref wrong);
            });
            Check(wrong == 0 && ReferenceEquals(Current(), outer), "body-math-workers-own-independent-scopes-with-shared-geometry");
        }
        Check(ReferenceEquals(Current(), before), "body-math-phase-dispose-restores-prior-scope");
        try
        {
            using var failedScope = Begin([body]);
            throw new InvalidOperationException("body-math-intentional-scope-failure");
        }
        catch (InvalidOperationException e) when (e.Message == "body-math-intentional-scope-failure") { }
        Check(ReferenceEquals(Current(), before), "body-math-failed-phase-restores-prior-scope");
        return checks;
    }
}
