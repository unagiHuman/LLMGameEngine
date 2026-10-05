using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    // Existing independent physics budget, fixed before executing this suite.
    // Target poses, pending command bytes, and command-free stop are exact.
    private const long KinematicOracleRaw = 4096;
    private static KinematicTarget KinematicCommand(RigidDynamicsWorld world, uint id, PhysicsVector3 delta)
    {
        var state = world.Bodies.Single(b => b.State.Definition.Id == id).State;
        return new(id, state.Position + delta, state.Orientation);
    }
    private static void KinematicRecord(string name, RigidDynamicsWorld world, DynamicsStepResult step)
    {
        var bytes = world.Save();
        Payload.Add("kinematic\t" + name + "\t" + world.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes)
            + "\t" + string.Join(';', world.Bodies.Select(b => $"{b.State.Definition.Id},{b.IsKinematic},{V(b.State.Position)},{V(b.State.Velocity)},{V(b.State.AngularMomentum)},{Q(b.State.Orientation)}"))
            + "\t" + string.Join(';', step.Events.Select(e => $"{e.Substep},{ShapeContacts([e.Contact])},{e.NormalImpulseRaw},{V(e.TangentImpulse)},{e.Continuous},{e.ProximityBand}"))
            + "\t" + string.Join(';', step.TriggerEvents.Select(e => $"{e.Tick},{e.Pair.ColliderA},{e.Pair.ColliderB},{(uint)e.Kind}")));
    }
    private static void KinematicBudgets(string name, RigidDynamicsWorld world)
    {
        var bytes = world.Save();
        Check(name + "-full-profile", bytes.AsSpan(0, 8).SequenceEqual("PHYKIN08"u8));
        Check(name + "-self-save", bytes.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(bytes).Save()));
        Check(name + "-contacts-joints", world.Contacts.All(c => c.PenetrationRaw <= S / 2048)
            && world.JointDiagnostics.All(j => j.AnchorErrorRaw <= S / 1024 && j.AxisErrorRaw <= S / 1024));
        Check(name + "-body-bounds", world.Bodies.All(b => b.State.AngularMomentum == default || RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
    }
    private static void KinematicReject(string name, RigidDynamicsWorld world, Action action, string? expected = null)
    {
        byte[] before = world.Save(); string code = "none", message = "none";
        try { action(); } catch (RigidBodyException e) { code = e.Code; message = e.Message; }
        Payload.Add("kinematic-reject\t" + name + "\t" + code + "\t" + message.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"));
        Check(name + "-reject", code != "none" && (expected is null || code == expected));
        Check(name + "-all-state-and-pending-atomic", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void KinematicCtorReject(string name, Func<RigidDynamicsWorld> create)
    {
        string code = "none"; try { _ = create(); } catch (RigidBodyException e) { code = e.Code; }
        Payload.Add("kinematic-authoring-reject\t" + name + "\t" + code); Check(name, code != "none");
    }
    private static RigidDynamicsWorld KinematicResumeFixture(bool reverse = false)
    {
        var sphere = RigidGeometry.Sphere(S / 8);
        ContactBody[] bodies = [ShapeBody(1, sphere, new(0, S / 4, 0), S), ShapeBody(2, sphere, new(4 * S, S / 8, 0), S),
            ShapeBody(3, sphere, new(3 * S, S, 0), S), ShapeBody(100, RigidGeometry.Box(new(S, S / 8, S)), isStatic: true), ShapeBody(101, sphere, new(3 * S, S, 0), isStatic: true)];
        var joint = new JointDefinition(7, JointKind.BallSocket, 3, 101, default, default, default, default, default, default);
        return new(reverse ? bodies.Reverse() : bodies, [new(300, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true), [joint], [3], new(QuietTicks: 16),
            kinematicBodies: reverse ? [101, 100] : [100, 101]);
    }
    private static void KinematicQueueResume(RigidDynamicsWorld world, bool reverse = false)
    {
        KinematicTarget[] targets = [KinematicCommand(world, 100, new(world.Tick % 16 < 8 ? S / 64 : -S / 64, 0, 0)),
            KinematicCommand(world, 101, new(world.Tick % 32 < 16 ? S / 128 : -S / 128, 0, 0))];
        world.SetKinematicTargets(reverse ? targets.Reverse() : targets);
    }
    private static DynamicsStepResult KinematicAdvance(RigidDynamicsWorld world)
    {
        if (world.PendingKinematicTargets.Length == 0) KinematicQueueResume(world);
        var step = world.Step(); KinematicRecord("resume", world, step); return step;
    }
    private static void ResumeKinematic(string snapshot, string output)
    {
        var world = RigidDynamicsWorld.Load(File.ReadAllBytes(snapshot));
        for (int i = 0; i < 128; i++) KinematicAdvance(world);
        File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save()); Check("new-process-kinematic-suffix-completed", true);
    }
    private static void KinematicSuite(string output)
    {
        KinematicMotionCases(); KinematicNormalImpact(); KinematicPlatformFriction(); KinematicWakeCases(); KinematicJointCase(); KinematicInputCases(); KinematicContinuationCases();
        var world = KinematicResumeFixture(); var reordered = KinematicResumeFixture(true);
        for (int i = 0; i < 40; i++)
        {
            KinematicQueueResume(world); KinematicQueueResume(reordered, true);
            var a = world.Step(); var b = reordered.Step();
            Check("kinematic-resume-author-order-" + i, world.Save().AsSpan().SequenceEqual(reordered.Save()) && a.Events.SequenceEqual(b.Events) && a.TriggerEvents.SequenceEqual(b.TriggerEvents));
            KinematicBudgets("kinematic-resume-prelude-" + i, world); KinematicRecord("prelude", world, a);
        }
        KinematicQueueResume(world); var pending = world.PendingKinematicTargets;
        Check("kinematic-resume-complete-setup", pending.Length == 2 && world.JointStates.Any(s => s.LinearImpulse != default)
            && world.ContactCache.Any(c => c.NormalImpulseRaw > 0) && world.SleepStates.Single(s => s.BodyId == 2).IsSleeping);
        byte[] checkpoint = world.Save(); var replay = RigidDynamicsWorld.Load(checkpoint);
        Check("kinematic-snapshot-pending-owned", replay.PendingKinematicTargets.SequenceEqual(pending) && replay.KinematicBodies.SequenceEqual(new uint[] { 100, 101 }));
        var fresh = KinematicResumeFixture(); fresh.Restore(checkpoint);
        Check("kinematic-restore-allows-changing-kin-position", fresh.Save().AsSpan().SequenceEqual(checkpoint));
        File.WriteAllBytes(Path.Combine(output, "kinematic-resume-snapshot.bin"), checkpoint); int start = Payload.Count;
        for (int i = 0; i < 128; i++)
        {
            var step = KinematicAdvance(world);
            if (replay.PendingKinematicTargets.Length == 0) KinematicQueueResume(replay);
            var other = replay.Step();
            Check("kinematic-pending-replay-all-state-" + i, world.Save().AsSpan().SequenceEqual(replay.Save()) && step.Events.SequenceEqual(other.Events) && step.TriggerEvents.SequenceEqual(other.TriggerEvents));
            KinematicBudgets("kinematic-pending-replay-" + i, world);
        }
        File.WriteAllText(Path.Combine(output, "kinematic-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "kinematic-resume-final.bin"), world.Save());
        var corrupt = (byte[])checkpoint.Clone(); corrupt[60] ^= 1;
        KinematicReject("kinematic-snapshot-hash", world, () => world.Restore(corrupt));
        var foreignBodies = KinematicResumeFixture().Bodies.Select(b => new ContactBody(b.State, b.IsStatic, b.Geometry));
        var foreign = new RigidDynamicsWorld(foreignBodies, world.Planes, world.Settings, world.Joints, world.ContinuousBodies, world.SleepConfiguration, kinematicBodies: [100]);
        KinematicReject("kinematic-snapshot-foreign-ids", world, () => world.Restore(foreign.Save()));
    }
    private static void KinematicMotionCases()
    {
        var sphere = RigidGeometry.Sphere(S / 8);
        var compound = RigidGeometry.Compound([new(9, sphere, new(-S / 4, 0, 0), PhysicsQuaternion.Identity, S), new(27, sphere, new(S / 4, 0, 0), PhysicsQuaternion.Identity, S)]);
        RigidGeometry[] geometries = [sphere, RigidGeometry.Box(new(S / 4, S / 8, S / 4)), RigidGeometry.Capsule(S / 8, S / 2), RigidGeometry.Capsule(S / 8, 0), compound];
        for (int i = 0; i < geometries.Length; i++)
        {
            var body = ShapeBody(100, geometries[i], new(0, S, 0), isStatic: true); var world = new RigidDynamicsWorld([body], kinematicBodies: [100]);
            var target = KinematicCommand(world, 100, new(S / 16, -S / 32, S / 64)); world.SetKinematicTargets([target]); var bytes = world.Save();
            var rays = world.Raycast(new(-S, S, 0), PhysicsVector3.UnitX, 2 * S); _ = world.Overlap(ShapeBody(1, sphere, body.State.Position)); _ = world.ShapeCast(ShapeBody(1, sphere, new(-S, S, 0)), new(S / 8, 0, 0));
            Check("kinematic-query-preserves-pending-" + i, bytes.AsSpan().SequenceEqual(world.Save())); RecordQuery("kinematic-" + i, world, rays);
            var result = world.Step(); var moved = world.Bodies.Single();
            Check("kinematic-target-exact-" + i, moved.IsKinematic && moved.IsStatic && moved.State.Position == target.Position && moved.State.Orientation == body.State.Orientation
                && moved.State.Velocity == new PhysicsVector3(4 * S, -2 * S, S) && moved.State.AngularMomentum == default && world.PendingKinematicTargets.Length == 0);
            KinematicBudgets("kinematic-motion-" + i, world); KinematicRecord("motion-" + i, world, result);
            var next = world.Step(); Check("kinematic-uncommanded-stop-" + i, world.Bodies.Single().State.Position == target.Position && world.Bodies.Single().State.Velocity == default && world.Bodies.Single().State.Orientation == body.State.Orientation);
            KinematicBudgets("kinematic-stop-" + i, world); KinematicRecord("stop-" + i, world, next);
        }
        foreach (long raw in new[] { -3L, -2L, -1L, 1L, 2L, 3L })
        {
            var world = new RigidDynamicsWorld([ShapeBody(100, sphere, isStatic: true)], kinematicBodies: [100]);
            var target = KinematicCommand(world, 100, new(raw, -raw, raw)); world.SetKinematicTargets([target]); var step = world.Step();
            Check("kinematic-small-raw-exact-endpoint-" + raw, world.Bodies.Single().State.Position == target.Position
                && world.Bodies.Single().State.Velocity == new PhysicsVector3(raw * 64, -raw * 64, raw * 64));
            KinematicBudgets("kinematic-small-raw-" + raw, world); KinematicRecord("small-raw-" + raw, world, step);
        }
        // Prescribed bodies cross stationary plane/finite-mesh surfaces without
        // a response constraint; both surfaces remain queryable.
        var cross = new RigidDynamicsWorld([ShapeBody(100, sphere, new(0, S / 16, 0), isStatic: true)], [new(200, PhysicsVector3.UnitY, 0)],
            meshes: [new(300, MeshFloor(), default)], kinematicBodies: [100]);
        var command = KinematicCommand(cross, 100, new(0, -S / 8, 0)); cross.SetKinematicTargets([command]); var crossed = cross.Step();
        Check("kinematic-static-surfaces-do-not-block", cross.Bodies.Single().State.Position == command.Position && crossed.Events.Length == 0 && crossed.ContinuousImpactCount == 0 && cross.ContactCache.Length == 0);
        Check("kinematic-static-surfaces-query", cross.Overlap(ShapeBody(1, sphere, default), new(1, uint.MaxValue, 100)).Select(h => h.TargetId).Distinct().Order().SequenceEqual(new uint[] { 200, 300 }));
        KinematicBudgets("kinematic-static-pass", cross); KinematicRecord("static-pass", cross, crossed);
    }
    private static void KinematicNormalImpact()
    {
        foreach (long restitution in new[] { 0L, S / 2 })
        {
            var geometry = RigidGeometry.Sphere(S / 8);
            var world = new RigidDynamicsWorld([ShapeBody(1, geometry, new(5 * S / 16, S, 0), S), ShapeBody(100, geometry, new(0, S, 0), isStatic: true)],
                settings: new(default, restitution, 0, true), kinematicBodies: [100]);
            var command = KinematicCommand(world, 100, new(S / 8, 0, 0)); world.SetKinematicTargets([command]); var step = world.Step(); var dynamic = world.Bodies.Single(b => b.State.Definition.Id == 1).State;
            long expectedVelocity = restitution == 0 ? 8 * S : 12 * S, expectedPosition = restitution == 0 ? 3 * S / 8 : 13 * S / 32;
            long impulse = step.Events.Where(e => e.Continuous).Sum(e => e.NormalImpulseRaw);
            Payload.Add("kinematic-normal-diagnostic\t" + restitution + "\t" + V(dynamic.Position) + "\t" + V(dynamic.Velocity) + "\t" + impulse);
            Check("kinematic-normal-impact-" + restitution, step.ContinuousImpactCount > 0 && Near(dynamic.Position, new(expectedPosition, S, 0), KinematicOracleRaw)
                && Near(dynamic.Velocity, new(expectedVelocity, 0, 0), KinematicOracleRaw) && Near(dynamic.AngularMomentum, default, KinematicOracleRaw)
                && Math.Abs(impulse - expectedVelocity) <= KinematicOracleRaw && world.Bodies.Single(b => b.State.Definition.Id == 100).State.Position == command.Position);
            KinematicBudgets("kinematic-normal-" + restitution, world); KinematicRecord("normal-" + restitution, world, step);
        }
    }
    private static void KinematicPlatformFriction()
    {
        foreach (long friction in new[] { 0L, S / 2 })
        {
            var world = new RigidDynamicsWorld([ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, S / 4, 0), S), ShapeBody(100, RigidGeometry.Box(new(S, S / 8, S)), isStatic: true)],
                settings: new(new(0, -8 * S, 0), 0, friction, true), kinematicBodies: [100]);
            world.SetKinematicTargets([KinematicCommand(world, 100, new(S / 16, 0, 0))]); var step = world.Step(); var dynamic = world.Bodies.Single(b => b.State.Definition.Id == 1).State;
            long normal = step.Events.Sum(e => e.NormalImpulseRaw); var tangent = step.Events.Aggregate(default(PhysicsVector3), (sum, e) => sum + e.TangentImpulse);
            long vx = friction == 0 ? 0 : S / 16, lz = friction == 0 ? 0 : S / 128;
            Payload.Add("kinematic-platform-diagnostic\t" + friction + "\t" + V(dynamic.Velocity) + "\t" + V(dynamic.AngularMomentum) + "\t" + normal + "\t" + V(tangent));
            Check("kinematic-platform-saturated-friction-" + friction, Math.Abs(normal - S / 8) <= KinematicOracleRaw
                && Near(dynamic.Velocity, new(vx, 0, 0), KinematicOracleRaw) && Near(dynamic.AngularMomentum, new(0, 0, lz), KinematicOracleRaw));
            Check("kinematic-platform-no-response-mass-" + friction, world.Bodies.Single(b => b.State.Definition.Id == 100).State.Position == new PhysicsVector3(S / 16, 0, 0)
                && world.Bodies.Single(b => b.State.Definition.Id == 100).State.Velocity == new PhysicsVector3(4 * S, 0, 0));
            KinematicBudgets("kinematic-platform-" + friction, world); KinematicRecord("platform-" + friction, world, step);
        }
    }
    private static void KinematicWakeCases()
    {
        var sphere = RigidGeometry.Sphere(S / 8);
        for (int mode = -1; mode < 3; mode++)
        {
            RigidCollisionConfiguration? config = mode == -1 ? null : mode == 0 ? new([new(100, 1, uint.MaxValue, true)]) : mode == 1 ? new([new(100, 2, 2)]) : new(disabledPairs: [new(1, 100)]);
            var world = new RigidDynamicsWorld([ShapeBody(1, sphere, new(S / 4, S, 0), S), ShapeBody(100, sphere, new(0, S, 0), isStatic: true)],
                sleep: new(QuietTicks: 2), collision: config, kinematicBodies: [100]);
            _ = world.Step(); _ = world.Step(); Check("kinematic-touching-wake-setup-" + mode, world.SleepStates.Single(s => s.BodyId == 1).IsSleeping);
            var prior = world.Bodies.Single(b => b.State.Definition.Id == 1).State; world.SetKinematicTargets([KinematicCommand(world, 100, new(S / 64, 0, 0))]); var step = world.Step();
            if (mode == -1) Check("kinematic-touching-command-wakes", !world.SleepStates.Single(s => s.BodyId == 1).IsSleeping && world.Bodies.Single(b => b.State.Definition.Id == 1).State.Velocity.XRaw > 0 && step.Events.Length > 0);
            else Check("kinematic-filtered-does-not-wake-" + mode, world.SleepStates.Single(s => s.BodyId == 1).IsSleeping
                && world.Bodies.Single(b => b.State.Definition.Id == 1).State == prior && step.Events.Length == 0 && step.ContinuousImpactCount == 0);
            if (mode == 0) Check("kinematic-trigger-stay-observation", step.TriggerEvents.Any(e => e.Pair == new TriggerPair(1, 100) && e.Kind == TriggerEventKind.Stay));
            KinematicBudgets("kinematic-touching-wake-" + mode, world); KinematicRecord("wake-" + mode, world, step);
        }
        var target = new RigidDynamicsWorld([ShapeBody(1, sphere, new(5 * S / 16, S, 0), S), ShapeBody(100, sphere, new(0, S, 0), isStatic: true)],
            continuousBodies: [1], sleep: new(QuietTicks: 2), kinematicBodies: [100]);
        _ = target.Step(); _ = target.Step(); Check("kinematic-ccd-sleep-target-setup", target.SleepStates.Single(s => s.BodyId == 1).IsSleeping);
        target.SetKinematicTargets([KinematicCommand(target, 100, new(S / 8, 0, 0))]); var impact = target.Step();
        Check("kinematic-ccd-moving-body-wakes-target", impact.ContinuousImpactCount > 0 && !target.SleepStates.Single(s => s.BodyId == 1).IsSleeping
            && Near(target.Bodies.Single(b => b.State.Definition.Id == 1).State.Velocity, new(8 * S, 0, 0), KinematicOracleRaw));
        KinematicBudgets("kinematic-ccd-wake", target); KinematicRecord("ccd-wake", target, impact);
    }
    private static void KinematicJointCase()
    {
        var sphere = RigidGeometry.Sphere(S / 8); var joint = new JointDefinition(7, JointKind.BallSocket, 1, 100, default, default, default, default, default, default);
        var world = new RigidDynamicsWorld([ShapeBody(1, sphere, new(0, S, 0), S), ShapeBody(100, sphere, new(0, S, 0), isStatic: true)], joints: [joint], kinematicBodies: [100]);
        var command = KinematicCommand(world, 100, new(S / 64, 0, 0)); world.SetKinematicTargets([command]); var step = world.Step();
        Check("kinematic-ball-anchor-prescribed-velocity", Near(world.Bodies.Single(b => b.State.Definition.Id == 1).State.Position, command.Position, KinematicOracleRaw)
            && Near(world.Bodies.Single(b => b.State.Definition.Id == 1).State.Velocity, PhysicsVector3.UnitX, KinematicOracleRaw)
            && world.Bodies.Single(b => b.State.Definition.Id == 100).State.Position == command.Position);
        KinematicBudgets("kinematic-ball", world); KinematicRecord("ball", world, step);
        var stopped = world.Step(); Check("kinematic-ball-stops-uncommanded", world.Bodies.Single(b => b.State.Definition.Id == 100).State.Velocity == default
            && Near(world.Bodies.Single(b => b.State.Definition.Id == 1).State.Velocity, default, KinematicOracleRaw)); KinematicRecord("ball-stop", world, stopped);
    }
    private static void KinematicInputCases()
    {
        var sphere = RigidGeometry.Sphere(S / 8); var body = ShapeBody(100, sphere, isStatic: true); var world = new RigidDynamicsWorld([body], kinematicBodies: [100]);
        uint[] ids = world.KinematicBodies; ids[0] = 99; Check("kinematic-ids-public-owned", world.KinematicBodies.SequenceEqual(new uint[] { 100 }));
        KinematicTarget[] input = [KinematicCommand(world, 100, new(S / 16, 0, 0))]; var desired = input[0]; world.SetKinematicTargets(input); input[0] = new(999, default, PhysicsQuaternion.Identity);
        var exposed = world.PendingKinematicTargets; exposed[0] = default; Check("kinematic-pending-input-and-public-owned", world.PendingKinematicTargets.SequenceEqual(new[] { desired }));
        KinematicReject("kinematic-unknown-target", world, () => world.SetKinematicTargets([new(999, default, PhysicsQuaternion.Identity)]));
        KinematicReject("kinematic-duplicate-target", world, () => world.SetKinematicTargets([desired, desired]));
        KinematicReject("kinematic-target-translation-bound", world, () => world.SetKinematicTargets([new(100, new(S / 8 + 1, 0, 0), body.State.Orientation)]));
        KinematicReject("kinematic-target-coordinate-bound", world, () => world.SetKinematicTargets([new(100, new(1024 * S + 1, 0, 0), body.State.Orientation)]));
        KinematicReject("kinematic-target-fixed-orientation", world, () => world.SetKinematicTargets([desired with { Orientation = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize() }]));
        byte[] pending = world.Save();
        _ = world.ShapeCast(world.Bodies.Single(), new(1, 0, 0), new(1, uint.MaxValue, 100));
        Check("kinematic-query-authored-flag-preserves-pending", pending.AsSpan().SequenceEqual(world.Save()));
        KinematicSnapshotMutations(world, pending);
        var replay = RigidDynamicsWorld.Load(pending); _ = world.Step(); _ = replay.Step();
        Check("kinematic-pending-single-consume-replay", world.Save().AsSpan().SequenceEqual(replay.Save()) && world.PendingKinematicTargets.Length == 0 && world.Bodies.Single().State.Position == desired.Position);
        var source = ShapeBody(100, sphere, isStatic: true); var changedQ = source with { State = source.State with { Orientation = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize() } };
        var fixedQ = new RigidDynamicsWorld([changedQ], kinematicBodies: [100]); KinematicReject("kinematic-restore-fixed-q-topology", world, () => world.Restore(fixedQ.Save()));
        KinematicCtorReject("kinematic-authoring-unknown-id", () => new([body], kinematicBodies: [999]));
        KinematicCtorReject("kinematic-authoring-duplicate-id", () => new([body], kinematicBodies: [100, 100]));
        KinematicCtorReject("kinematic-authoring-dynamic-body", () => new([body with { IsStatic = false }], kinematicBodies: [100]));
        var legacy = new ContactBody(new(new(100, RigidShape.Sphere, S, new(S / 8, 0, 0)), default, default, PhysicsQuaternion.Identity, default), true);
        KinematicCtorReject("kinematic-authoring-geometry-required", () => new([legacy], kinematicBodies: [100]));
        KinematicCtorReject("kinematic-authoring-angular-momentum", () => new([body with { State = body.State with { AngularMomentum = PhysicsVector3.UnitZ } }], kinematicBodies: [100]));
        var normNine = new PhysicsQuaternion(0, 0, 3037000503, 3037000503);
        Check("kinematic-authoring-orientation-negative-specific", normNine.SquaredNormRaw() == S + 9);
        KinematicCtorReject("kinematic-authoring-orientation-norm9", () => new([body with { State = body.State with { Orientation = normNine } }], kinematicBodies: [100]));
        var late = new RigidDynamicsWorld([ShapeBody(1, sphere, new(1024 * S - S / 1024, 4 * S, 0), S, velocity: new(S / 4, 0, 0)), body], kinematicBodies: [100]);
        var lateTarget = KinematicCommand(late, 100, new(S / 16, 0, 0)); late.SetKinematicTargets([lateTarget]);
        KinematicReject("kinematic-after-motion-late-step-failure", late, () => late.Step()); Check("kinematic-after-failure-pending-retained", late.PendingKinematicTargets.SequenceEqual(new[] { lateTarget }));
        world.SetKinematicTargets([]); Check("kinematic-empty-batch-replaces-pending", world.PendingKinematicTargets.Length == 0);
    }
    private static void KinematicSnapshotMutations(RigidDynamicsWorld world, byte[] baseline)
    {
        // This independent parse is deliberately limited to the known one-Sphere,
        // no-Activity/Mesh/Collision fixture. The nested shape layout is unchanged.
        int count = BinaryPrimitives.ReadInt32LittleEndian(baseline.AsSpan(44)), pending = BinaryPrimitives.ReadInt32LittleEndian(baseline.AsSpan(48));
        int length = BinaryPrimitives.ReadInt32LittleEndian(baseline.AsSpan(52)), nested = 56 + count * 36 + pending * 60;
        Check("kinematic-corruption-layout", count == 1 && pending == 1 && length == 319 && nested + length + 32 == baseline.Length
            && baseline.AsSpan(nested, 8).SequenceEqual("PHYSHAP2"u8) && baseline.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(baseline).Save()));
        void Reject(string name, Action<byte[], int> change, string? code = null)
        {
            var bytes = (byte[])baseline.Clone(); change(bytes, nested);
            SHA256.HashData(bytes.AsSpan(nested, length - 32)).CopyTo(bytes.AsSpan(nested + length - 32, 32));
            SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32, 32));
            KinematicReject("kinematic-rehashed-" + name, world, () => world.Restore(bytes), code);
            string loadCode = "none"; try { _ = RigidDynamicsWorld.Load(bytes); } catch (RigidBodyException e) { loadCode = e.Code; }
            Check("kinematic-rehashed-" + name + "-load", loadCode != "none" && (code is null || loadCode == code));
        }
        Reject("fingerprint", (b, _) => b[12] ^= 1, "KINEMATIC_SNAPSHOT_FORMAT");
        Reject("id", (b, _) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(56), 101));
        Reject("static-flag", (b, n) => b[n + 109 + 144] = 0, "KINEMATIC_SNAPSHOT_BODY");
        Reject("fixed-q", (b, n) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(n + 109 + 88), 1), "KINEMATIC_SNAPSHOT_BODY");
        Reject("velocity-multiple", (b, n) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(n + 109 + 64), 1), "KINEMATIC_VELOCITY");
        Reject("velocity-bound", (b, n) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(n + 109 + 64), 8 * S + 64), "KINEMATIC_VELOCITY");
        Reject("pending-range", (b, _) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(56 + 36 + 4), S / 8 + 1), "KINEMATIC_TARGET_DISTANCE");
        Reject("pending-fixed-q", (b, _) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(56 + 36 + 28), 1), "KINEMATIC_ROTATION_UNSUPPORTED");
        Reject("count", (b, _) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(44), 0), "KINEMATIC_SNAPSHOT_LENGTH");
        Reject("recursive-envelope", (b, n) => "PHYKIN08"u8.CopyTo(b.AsSpan(n, 8)), "KINEMATIC_SNAPSHOT_NESTED");
    }
}
