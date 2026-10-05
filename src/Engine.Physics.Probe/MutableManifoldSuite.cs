using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Physics;

internal static partial class Program
{
    private static RigidDynamicsWorld MutableManifoldWorld(long height, bool plane, bool ball, bool enabled = true)
    {
        var box = ShapeBody(2, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(2 * S, height, 0), mass: S);
        var bodies = new List<ContactBody> { box };
        PhysicsVector3 anchorPosition = plane ? new(-2 * S, -S / 8, 0) : new(0, -S / 8, 0);
        if (!plane || ball)
            bodies.Add(ShapeBody(100, RigidGeometry.Box(plane ? new(S / 8, S / 8, S / 8) : new(4 * S, S / 8, 4 * S)),
                anchorPosition, mass: S, isStatic: true));
        if (ball) bodies.Add(ShapeBody(1, RigidGeometry.Sphere(S / 8), new(-2 * S, S, 0), mass: S));
        var joint = new JointDefinition(7, JointKind.BallSocket, 100, 1,
            new PhysicsVector3(-2 * S, S, 0) - anchorPosition, default, default, default, default, default);
        RigidPlane[] planes = plane ? [new(300, PhysicsVector3.UnitY, 0)] : [];
        JointDefinition[] joints = ball ? [joint] : [];
        uint[] continuous = ball ? [1, 2] : [2];
        return new(bodies, planes, new(new(0, -8 * S, 0), 0, S / 2, true), joints, continuous,
            contactManifoldCcd: enabled);
    }

    private static bool MutableManifoldResultsEqual(DynamicsStepResult a, DynamicsStepResult b)
        => a.WarmContactCount == b.WarmContactCount && a.ContinuousImpactCount == b.ContinuousImpactCount
            && a.DiscardedJointWarmStartCount == b.DiscardedJointWarmStartCount
            && a.DiscardedContactWarmStartCount == b.DiscardedContactWarmStartCount
            && a.Events.SequenceEqual(b.Events) && a.TriggerEvents.SequenceEqual(b.TriggerEvents);

    private static string MutableManifoldDynamics(DynamicsStepResult result)
        => I(result.WarmContactCount) + "," + I(result.ContinuousImpactCount) + "," + I(result.DiscardedJointWarmStartCount)
            + "," + I(result.DiscardedContactWarmStartCount) + "|" + string.Join(';', result.Events.Select(e =>
                I(e.Substep) + ":" + C(e.Contact) + ":" + e.Contact.ChildA + "," + e.Contact.ChildB + ":"
                + I(e.NormalImpulseRaw) + ":" + V(e.TangentImpulse) + ":" + (e.Continuous ? "1" : "0")
                + ":" + (e.ProximityBand ? "1" : "0"))) + "|" + MutableTriggerText(result.TriggerEvents);

    private static bool MutableManifoldVectorNearZero(PhysicsVector3 value)
        => Int128.Abs(value.XRaw) <= S / 65536 && Int128.Abs(value.YRaw) <= S / 65536 && Int128.Abs(value.ZRaw) <= S / 65536;

    private static ContactBody MutableManifoldRead(RigidDynamicsWorld world, uint id)
    {
        foreach (var body in world.Bodies) if (body.State.Definition.Id == id) return body;
        if (!world.Planes.Any(p => p.Id == id)) throw new InvalidOperationException("manifold-fixture-unknown-collider");
        return ShapeBody(id, RigidGeometry.Sphere(S / 8), isStatic: true);
    }

    private static RigidContact[] MutableManifoldFloorSupports(ContactBody box, uint floorId)
    {
        var result = new List<RigidContact>(); ulong feature = 1;
        foreach (long x in new[] { -S / 8, S / 8 }) foreach (long z in new[] { -S / 8, S / 8 })
            result.Add(new(2, floorId, feature++, box.State.Position + box.State.Orientation.Rotate(new(x, -S / 8, z)),
                new(0, -S, 0), 0));
        return result.ToArray();
    }

    private static long MutableManifoldNormalVelocity(RigidDynamicsWorld world, RigidContact contact)
    {
        var a = MutableManifoldRead(world, contact.BodyA); var b = MutableManifoldRead(world, contact.BodyB);
        var va = a.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(a), contact.Point - a.State.Position);
        var vb = b.State.Velocity + PhysicsVector3.Cross(RigidContactSolver.AngularVelocity(b), contact.Point - b.State.Position);
        return PhysicsVector3.Dot(vb - va, contact.Normal).Raw;
    }

    private static void MutableManifoldFall(string name, long height, bool plane, bool ball)
    {
        var world = MutableManifoldWorld(height, plane, ball);
        RigidDynamicsWorld? resumed = null; bool firstImpact = false; long lowest = height, maximumOmega = 0;
        for (int tick = 1; tick <= 128; tick++)
        {
            var result = world.Step();
            var box = world.Bodies.Single(b => b.State.Definition.Id == 2);
            lowest = Math.Min(lowest, box.State.Position.YRaw);
            maximumOmega = Math.Max(maximumOmega, RigidContactSolver.AngularVelocity(box).LengthRaw());
            if (!firstImpact && result.Events.Any(e => e.Continuous && (e.Contact.BodyA == 2 || e.Contact.BodyB == 2)))
            {
                firstImpact = true;
                Check(name + "-first-impact-com-velocity-zero", MutableManifoldVectorNearZero(box.State.Velocity));
                Check(name + "-first-impact-independent-zero-spin", RigidContactSolver.AngularVelocity(box).LengthRaw() <= S / 65536);
                // Use the authored box's four lower vertices, independently of
                // the discrete collector's smaller skin or the CCD row basis.
                var face = MutableManifoldFloorSupports(box, plane ? 300u : 100u);
                Check(name + "-first-impact-independent-four-support-gaps", face.All(c =>
                    Int128.Abs(c.Point.YRaw) <= RigidShapeSweep.ContactBandRaw + 4));
                Check(name + "-first-impact-independent-four-normal-inequalities", face.All(c =>
                    MutableManifoldNormalVelocity(world, c) >= -S / 65536));
                Payload.Add("manifold-first-impact\t" + name + "\t" + I(world.Tick) + "\t" + V(box.State.Velocity)
                    + "\t" + V(RigidContactSolver.AngularVelocity(box)) + "\t" + ShapeContacts(face));
            }
            var saved = world.Save();
            Payload.Add("manifold-world\t" + name + "\t" + I(world.Tick) + "\t" + Convert.ToBase64String(saved)
                + "\t" + MutableManifoldDynamics(result));
            if (resumed is not null)
            {
                var replayed = resumed.Step();
                Check(name + "-resume-entire-save-" + tick, saved.AsSpan().SequenceEqual(resumed.Save()));
                Check(name + "-resume-entire-events-" + tick, MutableManifoldResultsEqual(result, replayed));
            }
            if (tick == 16)
            {
                resumed = RigidDynamicsWorld.Load(saved);
                Check(name + "-tick16-canonical-load", saved.AsSpan().SequenceEqual(resumed.Save()) && resumed.ContactManifoldCcdProfile);
            }
        }
        var finalBox = world.Bodies.Single(b => b.State.Definition.Id == 2);
        Check(name + "-continuous-impact-observed", firstImpact);
        Check(name + "-128tick-zero-spin-oracle", maximumOmega <= S / 65536 && MutableManifoldVectorNearZero(finalBox.State.Velocity));
        Check(name + "-128tick-floor-height", lowest >= S / 8 - RigidContactWorld.SlopRaw
            && Int128.Abs((Int128)finalBox.State.Position.YRaw - S / 8) <= 2 * RigidContactWorld.SlopRaw);
        Check(name + "-128tick-owned-joint-profile", world.Tick == 128 && world.ContactManifoldCcdProfile && world.Joints.Length == (ball ? 1 : 0));
    }

    private static byte[] MutableManifoldWrapNested(byte[] headerSource, byte[] nested)
    {
        var result = new byte[checked(48 + nested.Length + 32)];
        headerSource.AsSpan(0, 44).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(44), nested.Length); nested.CopyTo(result, 48);
        SHA256.HashData(result.AsSpan(0, result.Length - 32), result.AsSpan(result.Length - 32)); return result;
    }

    private static void MutableManifoldProfileChecks()
    {
        var legacy = MutableManifoldWorld(S / 2, false, true, false); var legacyBytes = legacy.Save();
        var defaults = new RigidDynamicsWorld(legacy.Bodies, legacy.Planes, legacy.Settings, legacy.Joints, legacy.ContinuousBodies);
        Check("manifold-default-off-old-entire-save", !legacy.ContactManifoldCcdProfile && !defaults.ContactManifoldCcdProfile
            && defaults.Save().AsSpan().SequenceEqual(legacyBytes));
        var world = legacy.WithContactManifoldCcd(); var wrapped = world.Save();
        int nestedLength = BinaryPrimitives.ReadInt32LittleEndian(wrapped.AsSpan(44));
        Check("manifold-outer-wrapper-exact-legacy-inner", wrapped.AsSpan(0, 8).SequenceEqual("PHYPAT13"u8)
            && wrapped.AsSpan(48, nestedLength).SequenceEqual(legacyBytes) && legacy.Save().AsSpan().SequenceEqual(legacyBytes));
        Check("manifold-constructor-and-conversion-identical", MutableManifoldWorld(S / 2, false, true).Save().AsSpan().SequenceEqual(wrapped));
        Check("manifold-conversion-idempotent-owned", world.WithContactManifoldCcd().Save().AsSpan().SequenceEqual(wrapped));
        var added = world.WithBodyChanges([new(ShapeBody(3, RigidGeometry.Sphere(S / 8), new(8 * S, 2 * S, 0), mass: S), true)], []).World;
        var removedBody = added.WithBodyChanges([], [3]).World;
        var removedJoint = removedBody.WithJointChanges([], [7]).World;
        var restoredJoint = removedJoint.WithJointChanges(world.Joints, []).World;
        Check("manifold-topology-flag-add-remove-body-joint", new[] { world, added, removedBody, removedJoint, restoredJoint }
            .All(w => w.ContactManifoldCcdProfile && w.Save().AsSpan(0, 8).SequenceEqual("PHYPAT13"u8)));
        Check("manifold-empty-topology-all-bytes", world.WithBodyChanges([], []).World.Save().AsSpan().SequenceEqual(wrapped)
            && world.WithJointChanges([], []).World.Save().AsSpan().SequenceEqual(wrapped));
        var damaged = (byte[])wrapped.Clone(); damaged[^1] ^= 1;
        MutableWorldReject("manifold-wrapper-bad-sha", world, () => RigidDynamicsWorld.Load(damaged), "CCD_MANIFOLD_SNAPSHOT_HASH");
        var nestedWrapper = MutableManifoldWrapNested(wrapped, wrapped);
        MutableWorldReject("manifold-rehashed-double-wrapper", world, () => RigidDynamicsWorld.Load(nestedWrapper), "CCD_MANIFOLD_SNAPSHOT_NESTED");
        MutableWorldReject("manifold-restore-enabled-to-old-held", world, () => world.Restore(legacyBytes), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        MutableWorldReject("manifold-restore-old-to-enabled-held", legacy, () => legacy.Restore(wrapped), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var clone = RigidDynamicsWorld.Load(wrapped); clone.Restore(wrapped); _ = clone.Step();
        Check("manifold-clone-step-original-entire-save-held", world.Save().AsSpan().SequenceEqual(wrapped) && legacy.Save().AsSpan().SequenceEqual(legacyBytes));
        var session = MutableJointFixture(); var oldSession = MutableJointFixture(false);
        Check("manifold-session-v13-auto-optin-v12-off", session.Physics.ContactManifoldCcdProfile && !oldSession.Physics.ContactManifoldCcdProfile);
        Payload.Add("manifold-session-v13\t" + Convert.ToHexStringLower(SHA256.HashData(session.Save())) + "\t" + Convert.ToBase64String(session.Save()));
        Payload.Add("manifold-session-v12\t" + Convert.ToHexStringLower(SHA256.HashData(oldSession.Save())) + "\t" + Convert.ToBase64String(oldSession.Save()));
    }

    private static RigidDynamicsWorld MutableManifoldInitialFaceWorld(long gap, bool plane, bool enabled)
    {
        var box = ShapeBody(2, RigidGeometry.Box(new(S / 8, S / 8, S / 8)),
            new(2 * S, S / 8 + gap, 0), mass: S, velocity: new(-632406, 347, -630914));
        var omega = new PhysicsVector3(-5049792, 0, 5056704);
        // The authored orientation is identity, so public body inertia maps the
        // desired world omega into world angular momentum without an inverse.
        box = box with { State = box.State with { AngularMomentum = RigidShapeMassProperties.BodyInertia(box).Transform(omega) } };
        var floorPosition = plane ? new PhysicsVector3(-2 * S, -S / 8, 0) : new(0, -S / 8, 0);
        var floor = ShapeBody(100, RigidGeometry.Box(plane ? new(S / 8, S / 8, S / 8) : new(4 * S, S / 8, 4 * S)),
            floorPosition, mass: S, isStatic: true);
        var actor = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(-2 * S, S, 0), mass: S);
        var ball = new JointDefinition(7, JointKind.BallSocket, 100, 1,
            actor.State.Position - floorPosition, default, default, default, default, default);
        // Keep the numeric state untouched before Drift: no gravity, friction,
        // or initial discrete contact for the shallow positive gap (>64 raw).
        return new([actor, box, floor], plane ? [new(300, PhysicsVector3.UnitY, 0)] : [],
            new(default, 0, 0, false), [ball], [1, 2], contactManifoldCcd: enabled);
    }

    private static RigidContact[] MutableManifoldInitialFaceWitnesses(ContactBody box, uint floorId)
        => MutableManifoldFloorSupports(box, floorId).Select(c => c with
        {
            // The floor witness is the vertical projection onto y=0. SAT uses
            // the midpoint of these two witnesses, independently of GJK.
            Point = new(c.Point.XRaw, c.Point.YRaw / 2, c.Point.ZRaw)
        }).ToArray();

    private static void MutableManifoldInitialFaceChecks(bool plane)
    {
        string name = "manifold-initial-face-" + (plane ? "plane" : "boxfloor");
        const long gap = 256;
        var world = MutableManifoldInitialFaceWorld(gap, plane, true);
        var box = MutableManifoldRead(world, 2); uint floorId = plane ? 300u : 100u;
        var omega = RigidContactSolver.AngularVelocity(box);
        Check(name + "-public-mass-inertia-exact-omega", box.State.Definition.MassRaw == S
            && omega == new PhysicsVector3(-5049792, 0, 5056704));
        var beforeFace = MutableManifoldInitialFaceWitnesses(box, floorId);
        var normals = beforeFace.Select(c => MutableManifoldNormalVelocity(world, c)).ToArray();
        // For this identity box, independently: vy + wz*x - wx*z. The common
        // point's y offset has no effect on the Y component of omega cross r.
        var analytic = beforeFace.Select(c => checked(347L + 5056704L * ((c.Point.XRaw - box.State.Position.XRaw) > 0 ? 1 : -1) / 8
            + 5049792L * (c.Point.ZRaw > 0 ? 1 : -1) / 8)).ToArray();
        Check(name + "-independent-corner-normal-velocity", normals.SequenceEqual(analytic));
        Check(name + "-single-separating-witness-cannot-hide-closing-face", normals.Any(v => v >= -S / 65536)
            && normals.Any(v => v < -S / 65536));
        Check(name + "-shallow-full-support-gap-outside-discrete-skin", MutableManifoldFloorSupports(box, floorId)
            .All(c => c.Point.YRaw == gap && c.Point.YRaw > RigidCollision.ContactMarginRaw
                && c.Point.YRaw < RigidShapeSweep.ContactBandRaw - RigidShapeSweep.DistanceGuardRaw));
        Check(name + "-no-prior-discrete-contact", !world.Contacts.Any(c => c.BodyA == 2 || c.BodyB == 2));
        var initial = world.Save(); var resumed = RigidDynamicsWorld.Load(initial);
        var result = world.Step(); var replayed = resumed.Step();
        var firstEvents = result.Events.Where(e => e.Continuous && e.Substep == 0
            && e.Contact.BodyA == 2 && e.Contact.BodyB == floorId).ToArray();
        Check(name + "-fraction0-response-at-authored-pose", result.ContinuousImpactCount > 0 && firstEvents.Length != 0
            && firstEvents.All(e => beforeFace.Any(c => c.Point == e.Contact.Point && c.Normal == e.Contact.Normal))
            && firstEvents.Any(e => e.NormalImpulseRaw > 0));
        var after = MutableManifoldRead(world, 2);
        var afterFace = MutableManifoldFloorSupports(after, floorId);
        Check(name + "-independent-all-four-normal-residuals", afterFace.Length == 4
            && afterFace.All(c => MutableManifoldNormalVelocity(world, c) >= -S / 65536));
        Check(name + "-same-save-resume-all-bytes-events", world.Save().AsSpan().SequenceEqual(resumed.Save())
            && MutableManifoldResultsEqual(result, replayed));
        Check(name + "-bounded-angular-speed", RigidContactSolver.AngularVelocity(after).LengthRaw() <= 16 * S);
        Payload.Add("manifold-initial-face\t" + name + "\t" + string.Join(',', normals.Select(I))
            + "\t" + Convert.ToBase64String(initial) + "\t" + Convert.ToBase64String(world.Save())
            + "\t" + MutableManifoldDynamics(result) + "\t" + V(RigidContactSolver.AngularVelocity(after)));

        var deep = MutableManifoldInitialFaceWorld(-RigidShapeSweep.ContactBandRaw + RigidShapeSweep.DistanceGuardRaw - 1, plane, true);
        var deepSupport = MutableManifoldFloorSupports(MutableManifoldRead(deep, 2), floorId);
        Check(name + "-deep-full-support-exceeds3072", deepSupport.All(c => c.Point.YRaw == -3073));
        // World.Step includes discrete velocity solving before CCD. This is a
        // complete-world refusal test, not a direct call to the private initial
        // SAT gate; the observed guard is retained in the canonical payload.
        var deepBytes = deep.Save();
        Check(name + "-deep-authoring-save-canonical", RigidDynamicsWorld.Load(deepBytes).Save().AsSpan().SequenceEqual(deepBytes));
        string deepCode = MutableSessionCode(() => deep.Step());
        Check(name + "-deep-band-world-rejected", deepCode != "none");
        Check(name + "-deep-band-entire-world-held", deep.Tick == 0 && deep.Save().AsSpan().SequenceEqual(deepBytes));
        Payload.Add("manifold-initial-face-deep\t" + name + "\t" + deepCode + "\t" + Convert.ToBase64String(deepBytes));

        var legacy = MutableManifoldInitialFaceWorld(gap, plane, false); var legacyBytes = legacy.Save();
        var defaults = new RigidDynamicsWorld(legacy.Bodies, legacy.Planes, legacy.Settings, legacy.Joints, legacy.ContinuousBodies);
        Check(name + "-old-profile-default-codec-all-bytes", !legacy.ContactManifoldCcdProfile
            && !defaults.ContactManifoldCcdProfile && !legacyBytes.AsSpan(0, 8).SequenceEqual("PHYPAT13"u8)
            && defaults.Save().AsSpan().SequenceEqual(legacyBytes)
            && RigidDynamicsWorld.Load(legacyBytes).Save().AsSpan().SequenceEqual(legacyBytes));
        MutableWorldReject(name + "-old-profile-proximity-guard", legacy, () => legacy.Step(), "SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY");
    }

    private static void MutableManifoldCcdSuite()
    {
        MutableManifoldProfileChecks();
        MutableManifoldInitialFaceChecks(false); MutableManifoldInitialFaceChecks(true);
        foreach (long height in new[] { S / 2, 2 * S }) foreach (bool plane in new[] { false, true }) foreach (bool ball in new[] { false, true })
            MutableManifoldFall("manifold-" + (height == S / 2 ? "half" : "two") + "-" + (plane ? "plane" : "boxfloor")
                + "-" + (ball ? "unrelated-ball" : "joint0"), height, plane, ball);
    }
}
