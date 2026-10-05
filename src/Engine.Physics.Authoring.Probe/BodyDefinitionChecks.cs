using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.Authoring.Probe;

public static class BodyDefinitionChecks
{
    private const long S = Fix64.Scale;
    private static Action<string, byte[]>? _capture;

    public static void Run(Action<string, bool> check, Action<string, byte[]>? capture = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        _capture = capture;
        PrimitiveMatrix(check);
        MassAndFailure(check);
        ModesAndNoOp(check);
        WarmIsolation(check);
        TriggerChanges(check);
        BatchBoundaries(check);
    }

    private static RigidPrimitiveDefinition Definition(ContactBody body) => new(
        body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape,
        body.State.Definition.Dimensions, body.State.Definition.MassRaw);

    private static ContactBody Body(uint id, RigidPrimitiveDefinition definition,
        PhysicsVector3 position = default, PhysicsVector3 velocity = default,
        PhysicsVector3 momentum = default, bool isStatic = false,
        PhysicsQuaternion? orientation = null) => RigidShapeMassProperties.CreateBody(
            id, definition.MassRaw, new(definition.Kind, definition.Dimensions),
            position, velocity, orientation, momentum, isStatic);

    private static ContactBody Read(RigidDynamicsWorld world, uint id)
        => world.Bodies.Single(body => body.State.Definition.Id == id);

    private static bool SameDynamics(ContactBody before, ContactBody after)
        => before.State == (after.State with { Definition = before.State.Definition })
            && before.IsStatic == after.IsStatic && before.IsKinematic == after.IsKinematic;

    private static bool SameMetadata(RigidDynamicsWorld a, RigidDynamicsWorld b)
        => a.Tick == b.Tick && a.Settings == b.Settings
            && a.SleepConfiguration == b.SleepConfiguration
            && a.ContactManifoldCcdProfile == b.ContactManifoldCcdProfile
            && a.ContinuousBodies.SequenceEqual(b.ContinuousBodies)
            && a.KinematicBodies.SequenceEqual(b.KinematicBodies)
            && a.PendingKinematicTargets.SequenceEqual(b.PendingKinematicTargets)
            && a.Planes.SequenceEqual(b.Planes) && a.Joints.SequenceEqual(b.Joints)
            && (a.CollisionConfiguration?.Filters ?? []).SequenceEqual(b.CollisionConfiguration?.Filters ?? [])
            && (a.CollisionConfiguration?.DisabledPairs ?? []).SequenceEqual(b.CollisionConfiguration?.DisabledPairs ?? []);

    private static void Canonical(Action<string, bool> check, string name, RigidDynamicsWorld world)
    {
        byte[] bytes = world.Save();
        _capture?.Invoke(name, bytes);
        check(name + "-canonical-full-bytes", bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()));
    }

    private static void Reject(Action<string, bool> check, string name,
        RigidDynamicsWorld source, Action action, string expected)
    {
        byte[] before = source.Save();
        string? code = null;
        try { action(); }
        catch (RigidBodyException error) { code = error.Code; }
        check(name + "-diagnostic", code == expected);
        check(name + "-owner-all-bytes-held", before.AsSpan().SequenceEqual(source.Save()));
    }

    private static void PrimitiveMatrix(Action<string, bool> check)
    {
        RigidPrimitiveDefinition[] oldDefinitions = [
            new(RigidGeometryKind.Sphere, new(S / 2, 0, 0), 2 * S),
            new(RigidGeometryKind.Box, new(S / 2, 3 * S / 4, S), 2 * S),
            new(RigidGeometryKind.Capsule, new(S / 2, 3 * S / 4, 0), 2 * S)];
        RigidPrimitiveDefinition[] replacements = [
            new(RigidGeometryKind.Sphere, new(3 * S / 4, 0, 0), 4 * S),
            new(RigidGeometryKind.Box, new(3 * S / 4, S / 2, 5 * S / 4), 4 * S),
            new(RigidGeometryKind.Capsule, new(3 * S / 4, S / 2, 0), 4 * S)];
        // Exactly representable 180-degree Y rotation: nonidentity pose without
        // introducing a quaternion rounding tolerance into the diagonal oracle.
        var q = new PhysicsQuaternion(0, S, 0, 0);
        foreach (var old in oldDefinitions)
        foreach (var replacement in replacements)
        foreach (bool profile in new[] { false, true })
        {
            string name = "body-edit-" + old.Kind + "-to-" + replacement.Kind + "-profile" + profile;
            var source = new RigidDynamicsWorld([
                Body(1, old, new(2 * S + 123, 3 * S + 57, -S + 39),
                    new(S / 8 + 3, -S / 16 - 7, S / 32 + 5),
                    new(S / 64, -S / 128, S / 256), orientation: q),
                Body(100, old, new(12 * S, 0, 0), isStatic: true)],
                continuousBodies: [1], collision: new([new(1, 2, 4), new(100, 4, 2)], [new(1, 100)]),
                contactManifoldCcd: profile);
            byte[] before = source.Save();
            var result = source.WithBodyDefinitionChanges([new(1, old, replacement)]);
            var changed = Read(result.World, 1);
            check(name + "-declared-definition", Definition(changed) == replacement);
            check(name + "-raw-pose-v-L-flags", SameDynamics(Read(source, 1), changed));
            check(name + "-untouched-body", Read(source, 100) == Read(result.World, 100));
            check(name + "-metadata-CCD-filter-profile", SameMetadata(source, result.World));
            check(name + "-tick0-events-empty", result.TriggerEvents.Length == 0);
            InertiaAndOmega(check, name, changed);
            check(name + "-owner-all-bytes-held", before.AsSpan().SequenceEqual(source.Save()));
            Canonical(check, name, result.World);
            // Mutating a getter array must not alter either complete owner.
            byte[] candidateBefore = result.World.Save();
            var copy = result.World.Bodies;
            copy[0] = default;
            check(name + "-getter-owned", candidateBefore.AsSpan().SequenceEqual(result.World.Save())
                && before.AsSpan().SequenceEqual(source.Save()));
        }
        var sphere = oldDefinitions[0];
        var zeroCapsule = new RigidPrimitiveDefinition(RigidGeometryKind.Capsule, new(3 * S / 4, 0, 0), 4 * S);
        var converted = new RigidDynamicsWorld([Body(1, sphere)]).WithBodyDefinitionChanges([new(1, sphere, zeroCapsule)]);
        check("body-edit-capsule-half0-declared-capsule", Read(converted.World, 1).Geometry?.ShapeKind == RigidGeometryKind.Capsule);
        InertiaAndOmega(check, "body-edit-capsule-half0", Read(converted.World, 1));
    }

    // Independent volume integrals, rounded once after mass is applied. No
    // cached UnitInertia/UnitInverseInertia or engine division is an oracle.
    // Capsule: cylinder length 2h plus two translated solid hemispheres.
    private static PhysicsVector3 InertiaOracle(RigidPrimitiveDefinition definition)
    {
        BigInteger m = definition.MassRaw, r = definition.Dimensions.XRaw,
            h = definition.Dimensions.YRaw, z = definition.Dimensions.ZRaw;
        BigInteger ss = (BigInteger)S * S;
        if (definition.Kind == RigidGeometryKind.Sphere)
        {
            long i = Rne(2 * m * r * r, 5 * ss);
            return new(i, i, i);
        }
        if (definition.Kind == RigidGeometryKind.Box)
            return new(Rne(m * (h * h + z * z), 3 * ss),
                Rne(m * (r * r + z * z), 3 * ss), Rne(m * (r * r + h * h), 3 * ss));
        BigInteger volumeFactor = 6 * h + 4 * r;
        long axial = Rne(m * (30 * h * r * r + 16 * r * r * r), 10 * volumeFactor * ss);
        long transverse = Rne(m * (6 * h * (15 * r * r + 20 * h * h)
            + 4 * r * (24 * r * r + 45 * h * r + 60 * h * h)), 60 * volumeFactor * ss);
        return new(transverse, axial, transverse);
    }

    private static long Rne(BigInteger numerator, BigInteger denominator)
    {
        bool negative = numerator.Sign < 0;
        var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var remainder);
        if (remainder * 2 > denominator || remainder * 2 == denominator && !quotient.IsEven) quotient++;
        return checked((long)(negative ? -quotient : quotient));
    }

    private static bool Near(long a, long b, long allowance) => BigInteger.Abs((BigInteger)a - b) <= allowance;
    private static bool Near(PhysicsVector3 a, PhysicsVector3 b, long allowance)
        => Near(a.XRaw, b.XRaw, allowance) && Near(a.YRaw, b.YRaw, allowance) && Near(a.ZRaw, b.ZRaw, allowance);

    private static void InertiaAndOmega(Action<string, bool> check, string name, ContactBody body)
    {
        var expected = InertiaOracle(Definition(body));
        var actual = RigidShapeMassProperties.BodyInertia(body);
        // Unit inertia rounding followed by mass scaling costs at most mass/2
        // raw units. The tested masses are <= 16 and 16 raw units reserve both
        // roundings; this budget is not relative to the measured engine result.
        check(name + "-independent-inertia", Near(actual.M11Raw, expected.XRaw, 16)
            && Near(actual.M22Raw, expected.YRaw, 16) && Near(actual.M33Raw, expected.ZRaw, 16)
            && actual.M12Raw == 0 && actual.M13Raw == 0 && actual.M21Raw == 0
            && actual.M23Raw == 0 && actual.M31Raw == 0 && actual.M32Raw == 0);
        var l = body.State.AngularMomentum;
        var omega = new PhysicsVector3(Rne((BigInteger)l.XRaw * S, expected.XRaw),
            Rne((BigInteger)l.YRaw * S, expected.YRaw), Rne((BigInteger)l.ZRaw * S, expected.ZRaw));
        // Called only for identity / exact 180-degree diagonal rotations. For
        // these moderate dimensions and small L, reciprocal/tensor rounding is
        // below 64 raw units. High-spin refusal has a separate large-margin oracle.
        check(name + "-independent-omega", Near(RigidContactSolver.AngularVelocity(body), omega, 64));
    }

    private static void MassAndFailure(Action<string, bool> check)
    {
        var original = new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S, 0, 0), 2 * S);
        var source = new RigidDynamicsWorld([Body(1, original, momentum: new(S / 64, S / 128, 0))]);
        foreach (long mass in new[] { S, 4 * S, 8 * S })
        {
            var replacement = original with { MassRaw = mass };
            var edited = source.WithBodyDefinitionChanges([new(1, original, replacement)]).World;
            check("body-edit-mass-" + mass + "-v-L-held", SameDynamics(Read(source, 1), Read(edited, 1)));
            InertiaAndOmega(check, "body-edit-mass-" + mass, Read(edited, 1));
            Canonical(check, "body-edit-mass-" + mass, edited);
        }
        var spinDefinition = original with { Dimensions = new(S / 2, 0, 0), MassRaw = 16 * S };
        var spin = new RigidDynamicsWorld([Body(1, spinDefinition, momentum: new(4 * S, 0, 0))]);
        var smallerMass = spinDefinition with { MassRaw = S };
        long independentlyPredicted = Rne((BigInteger)4 * S * S, InertiaOracle(smallerMass).XRaw);
        check("body-edit-mass-refusal-independent-speed", independentlyPredicted > 32 * S
            && RigidContactSolver.AngularVelocity(Read(spin, 1)).XRaw < 4 * S);
        Reject(check, "body-edit-new-inertia-speed", spin,
            () => spin.WithBodyDefinitionChanges([new(1, spinDefinition, smallerMass)]), "RIGID_ANGULAR_SPEED");
        Reject(check, "body-edit-CAS-kind", source,
            () => source.WithBodyDefinitionChanges([new(1, original with { Kind = RigidGeometryKind.Capsule }, original)]), "BODY_DEFINITION_EXPECTED");
        Reject(check, "body-edit-CAS-dimensions", source,
            () => source.WithBodyDefinitionChanges([new(1, original with { Dimensions = new(S / 2, 0, 0) }, original)]), "BODY_DEFINITION_EXPECTED");
        Reject(check, "body-edit-CAS-mass-even-noop", source,
            () => source.WithBodyDefinitionChanges([new(1, original with { MassRaw = 3 * S }, original)]), "BODY_DEFINITION_EXPECTED");
        Reject(check, "body-edit-invalid-dimensions", source,
            () => source.WithBodyDefinitionChanges([new(1, original, original with { Dimensions = default })]), "SHAPE_DIMENSIONS");
        Reject(check, "body-edit-invalid-mass", source,
            () => source.WithBodyDefinitionChanges([new(1, original, original with { MassRaw = S - 1 })]), "SHAPE_BODY_DEFINITION");
        Reject(check, "body-edit-replacement-Compound", source,
            () => source.WithBodyDefinitionChanges([new(1, original, new(RigidGeometryKind.Compound, default, 2 * S))]), "BODY_DEFINITION_KIND");
        var child = RigidGeometry.Sphere(S / 8);
        var compound = RigidGeometry.Compound([
            new(1, child, new(-S, 0, 0), PhysicsQuaternion.Identity, S),
            new(2, child, new(S, 0, 0), PhysicsQuaternion.Identity, S)]);
        var compoundWorld = new RigidDynamicsWorld([RigidShapeMassProperties.CreateBody(1, 2 * S, compound, default)]);
        Reject(check, "body-edit-current-Compound", compoundWorld,
            () => compoundWorld.WithBodyDefinitionChanges([new(1, Definition(Read(compoundWorld, 1)), original)]), "BODY_DEFINITION_COMPOUND");
    }

    private static void ModesAndNoOp(Action<string, bool> check)
    {
        var definition = new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S / 2, 0, 0), 2 * S);
        var box = new RigidPrimitiveDefinition(RigidGeometryKind.Box, new(S / 2, S / 2, S / 2), 2 * S);
        var source = new RigidDynamicsWorld([Body(1, definition),
            Body(100, box, new(10 * S, 0, 0), isStatic: true),
            Body(101, box, new(20 * S, 0, 0), isStatic: true)],
            continuousBodies: [1], sleep: new(QuietTicks: 2), kinematicBodies: [100],
            collision: new([new(1, 1, uint.MaxValue), new(100, 2, uint.MaxValue)], [new(1, 101)]),
            contactManifoldCcd: true);
        for (int i = 0; i < 3; i++) source.Step();
        source.SetKinematicTargets([new(100, new(10 * S + S / 16, 0, 0), PhysicsQuaternion.Identity)]);
        check("body-edit-noop-setup-sleep-and-pending", source.SleepStates.Single(s => s.BodyId == 1).IsSleeping
            && source.PendingKinematicTargets.Length == 1);
        byte[] before = source.Save();
        foreach (var request in new[] { Array.Empty<BodyDefinitionChange>(),
            source.Bodies.Select(body => new BodyDefinitionChange(body.State.Definition.Id, Definition(body), Definition(body))).ToArray() })
        {
            var result = source.WithBodyDefinitionChanges(request);
            check("body-edit-" + (request.Length == 0 ? "empty" : "noop") + "-sleep-pending-all-bytes",
                before.AsSpan().SequenceEqual(result.World.Save()) && result.TriggerEvents.Length == 0);
        }
        var modeEdit = source.WithBodyDefinitionChanges([
            new(100, box, new(RigidGeometryKind.Capsule, new(S / 2, S / 4, 0), 3 * S)),
            new(101, box, definition)]).World;
        check("body-edit-static-and-kin-raw-flags", SameDynamics(Read(source, 100), Read(modeEdit, 100))
            && SameDynamics(Read(source, 101), Read(modeEdit, 101)) && Read(modeEdit, 100).IsKinematic
            && Read(modeEdit, 100).IsStatic && !Read(modeEdit, 101).IsKinematic && Read(modeEdit, 101).IsStatic);
        check("body-edit-static-and-kin-all-metadata-targets", SameMetadata(source, modeEdit));
        check("body-edit-actual-change-wakes-unrelated-dynamic", !modeEdit.SleepStates.Single(s => s.BodyId == 1).IsSleeping
            && modeEdit.SleepStates.Single(s => s.BodyId == 1).QuietTicks == 0);
        check("body-edit-mode-owner-all-bytes-held", before.AsSpan().SequenceEqual(source.Save()));
        Reject(check, "body-edit-sleep-pending-stale-CAS", source,
            () => source.WithBodyDefinitionChanges([new(100, box with { MassRaw = 3 * S }, box)]), "BODY_DEFINITION_EXPECTED");
        Canonical(check, "body-edit-modes", modeEdit);
        var legacy = new ContactBody(new(new(1, RigidShape.Box, 2 * S, new(8 * S, 8 * S, 8 * S)),
            new(0, 20 * S, 0), default, PhysicsQuaternion.Identity, default));
        var legacyWorld = new RigidDynamicsWorld([legacy]);
        var legacyNoop = legacyWorld.WithBodyDefinitionChanges([new(1, Definition(legacy), Definition(legacy))]).World;
        check("body-edit-null-geometry-8S-noop-all-bytes", legacyWorld.Save().AsSpan().SequenceEqual(legacyNoop.Save())
            && Read(legacyNoop, 1).Geometry is null);
    }

    private static RigidDynamicsWorld WarmWorld()
    {
        var box = new RigidPrimitiveDefinition(RigidGeometryKind.Box, new(S / 2, S / 2, S / 2), 2 * S);
        JointDefinition Motor(uint id, uint a, uint b) => new(id, JointKind.Hinge, a, b, default, default,
            PhysicsVector3.UnitZ, PhysicsVector3.UnitZ, PhysicsVector3.UnitX, PhysicsVector3.UnitX,
            -S / 8, S / 8, 2 * S, S / 8, true, true);
        var source = new RigidDynamicsWorld([
            Body(1, box, new(-4 * S, S / 2, 0), new(4 * S, 0, 0)),
            Body(2, box, new(4 * S, S / 2, 0), new(4 * S, 0, 0)),
            Body(20, box, new(20 * S, 3 * S, 0), isStatic: true),
            Body(21, box, new(20 * S, 3 * S, 0)),
            Body(30, box, new(30 * S, 3 * S, 0), isStatic: true),
            Body(31, box, new(30 * S, 3 * S, 0)),
            Body(40, new(RigidGeometryKind.Sphere, new(S / 2, 0, 0), 16 * S),
                new(40 * S, 3 * S, 0), momentum: new(4 * S, 0, 0))],
            [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
            [Motor(7, 20, 21), Motor(8, 30, 31)], sleep: new(QuietTicks: 64), contactManifoldCcd: true);
        for (int i = 0; i < 8; i++) source.Step();
        return source;
    }

    private static void WarmIsolation(Action<string, bool> check)
    {
        var source = WarmWorld();
        bool Touches(PersistentContact p, uint id) => p.BodyA == id || p.BodyB == id;
        check("body-edit-warm-setup-both-contacts-live", new uint[] { 1, 2 }.All(id => source.ContactCache.Any(p => Touches(p, id)
            && p.NormalImpulseRaw > 0 && p.TangentImpulse != default)));
        check("body-edit-warm-setup-both-joints-live", source.JointStates.All(j => j.MotorImpulseRaw != 0 && j.LinearImpulse != default));
        byte[] before = source.Save();
        BodyDefinitionChange Change(uint id) { var d = Definition(Read(source, id)); return new(id, d, d with { MassRaw = 3 * S }); }
        var requests = new[] { Change(1), Change(21), new BodyDefinitionChange(2, Definition(Read(source, 2)), Definition(Read(source, 2))) };
        var result = source.WithBodyDefinitionChanges(requests);
        var candidate = result.World;
        check("body-edit-warm-affected-contacts-cold", !candidate.ContactCache.Any(p => Touches(p, 1) || Touches(p, 21)));
        check("body-edit-warm-unrelated-and-noop-cache-exact", candidate.ContactCache.SequenceEqual(source.ContactCache.Where(p => !Touches(p, 1) && !Touches(p, 21))));
        check("body-edit-warm-affected-endpoint-only-cold", candidate.JointStates.Single(j => j.JointId == 7) == new JointState(7, default, default, 0, 0)
            && candidate.JointStates.Single(j => j.JointId == 8) == source.JointStates.Single(j => j.JointId == 8));
        check("body-edit-warm-all-body-dynamics-held", source.Bodies.All(body => SameDynamics(body, Read(candidate, body.State.Definition.Id))));
        check("body-edit-warm-joint-definitions-and-metadata-held", SameMetadata(source, candidate));
        check("body-edit-warm-actual-edit-all-dynamic-awake", candidate.SleepStates.Where(s => !Read(candidate, s.BodyId).IsStatic)
            .All(s => !s.IsSleeping && s.QuietTicks == 0));
        check("body-edit-warm-permutation-exact", candidate.Save().AsSpan().SequenceEqual(source.WithBodyDefinitionChanges(requests.Reverse()).World.Save()));
        check("body-edit-warm-noop-full-owner-bytes", before.AsSpan().SequenceEqual(source.WithBodyDefinitionChanges(
            source.Bodies.Select(body => new BodyDefinitionChange(body.State.Definition.Id, Definition(body), Definition(body)))).World.Save()));
        Reject(check, "body-edit-warm-valid-first-stale-last", source,
            () => source.WithBodyDefinitionChanges([Change(1), Change(21) with { Expected = Definition(Read(source, 21)) with { MassRaw = 4 * S } }]), "BODY_DEFINITION_EXPECTED");
        var spinDefinition = Definition(Read(source, 40));
        var unsafeMass = spinDefinition with { MassRaw = S };
        long unsafeSpeed = Rne((BigInteger)Read(source, 40).State.AngularMomentum.XRaw * S, InertiaOracle(unsafeMass).XRaw);
        check("body-edit-warm-late-angular-failure-independent-oracle", unsafeSpeed > 32 * S);
        Reject(check, "body-edit-warm-valid-first-angular-failure-last", source,
            () => source.WithBodyDefinitionChanges([Change(1), new(40, spinDefinition, unsafeMass)]), "RIGID_ANGULAR_SPEED");
        check("body-edit-warm-owner-all-bytes-held", before.AsSpan().SequenceEqual(source.Save()));
        Canonical(check, "body-edit-warm", candidate);
    }

    private static void TriggerChanges(Action<string, bool> check)
    {
        var sphere = new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S / 2, 0, 0), 2 * S);
        var source = new RigidDynamicsWorld([Body(1, sphere), Body(200, sphere, new(3 * S / 4, 0, 0), isStatic: true)],
            collision: new([new(200, 1, uint.MaxValue, true)]));
        source.Step();
        check("body-edit-trigger-setup-current-pair", source.TriggerPairs.SequenceEqual(new[] { new TriggerPair(1, 200) }));
        byte[] before = source.Save();
        var smaller = sphere with { Dimensions = new(S / 8, 0, 0) };
        var shrink = source.WithBodyDefinitionChanges([new(1, sphere, smaller)]);
        check("body-edit-trigger-shrink-exit-current-tick", shrink.World.TriggerPairs.Length == 0
            && shrink.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(source.Tick, new(1, 200), TriggerEventKind.Exit) }));
        var grow = shrink.World.WithBodyDefinitionChanges([new(1, smaller, sphere)]);
        check("body-edit-trigger-grow-enter-current-tick", grow.World.TriggerPairs.SequenceEqual(source.TriggerPairs)
            && grow.TriggerEvents.SequenceEqual(new[] { new TriggerEvent(source.Tick, new(1, 200), TriggerEventKind.Enter) }));
        var mass = source.WithBodyDefinitionChanges([new(1, sphere, sphere with { MassRaw = 3 * S })]);
        check("body-edit-trigger-unchanged-pair-no-Stay", mass.World.TriggerPairs.SequenceEqual(source.TriggerPairs) && mass.TriggerEvents.Length == 0);
        check("body-edit-trigger-owner-all-bytes-held", before.AsSpan().SequenceEqual(source.Save()));
        Canonical(check, "body-edit-trigger-shrink", shrink.World);
        Canonical(check, "body-edit-trigger-grow", grow.World);
    }

    private static IEnumerable<BodyDefinitionChange> ThrowsAfter(BodyDefinitionChange valid)
    {
        yield return valid;
        throw new InvalidOperationException("body-edit-draft-enumerator");
    }

    private static void BatchBoundaries(Action<string, bool> check)
    {
        var d = new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S / 8, 0, 0), S);
        var source = new RigidDynamicsWorld(Enumerable.Range(1, 64).Select(id => Body((uint)id, d, new(2L * id * S, 0, 0))));
        var requests = source.Bodies.Select(body => new BodyDefinitionChange(body.State.Definition.Id, d, d with { MassRaw = 2 * S })).ToArray();
        var candidate = source.WithBodyDefinitionChanges(requests).World;
        check("body-edit-64-batch-real-edits", candidate.Bodies.Length == 64 && candidate.Bodies.All(body => body.State.Definition.MassRaw == 2 * S));
        Canonical(check, "body-edit-64-batch", candidate);
        Reject(check, "body-edit-65-batch", source, () => source.WithBodyDefinitionChanges(requests.Append(requests[0])), "BODY_DEFINITION_BATCH_COUNT");
        Reject(check, "body-edit-duplicate", source, () => source.WithBodyDefinitionChanges([requests[0], requests[0]]), "BODY_DEFINITION_DUPLICATE");
        Reject(check, "body-edit-zero-id", source, () => source.WithBodyDefinitionChanges([requests[0] with { Id = 0 }]), "BODY_DEFINITION_ID");
        Reject(check, "body-edit-unknown-id", source, () => source.WithBodyDefinitionChanges([requests[0] with { Id = 100 }]), "BODY_DEFINITION_UNKNOWN");
        byte[] before = source.Save();
        bool failed = false;
        try { _ = source.WithBodyDefinitionChanges(ThrowsAfter(requests[0])); }
        catch (InvalidOperationException error) when (error.Message == "body-edit-draft-enumerator") { failed = true; }
        check("body-edit-throwing-enumeration-atomic", failed && before.AsSpan().SequenceEqual(source.Save()));
    }
}
