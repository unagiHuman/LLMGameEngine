using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;

internal static partial class Program
{
    // UUID order deliberately reverses Collider order, including Trigger A/B.
    private static EntityId SessionEntity(uint collider) => EntityId.Parse("00000000-0000-0000-0000-" + (1000 - collider).ToString("x12", CultureInfo.InvariantCulture));
    private static PhysicsEntityBinding[] SessionBindings(CapsuleControllerWorld controller)
    {
        var w = controller.World;
        return w.Bodies.Select(b => b.State.Definition.Id).Concat(w.Planes.Select(p => p.Id)).Concat(w.Meshes.Select(m => m.Id))
            .Select(id => new PhysicsEntityBinding(SessionEntity(id), id)).ToArray();
    }
    private static PhysicsSession SessionFixture(CapsuleControllerWorld? controller = null)
    { var c = controller ?? ControllerResumeFixture(); return new(c, SessionBindings(c)); }
    private static void SessionReject(string name, PhysicsSession session, Action action, string? expected = null)
    {
        byte[] before = session.Save(); string code = "none";
        try { action(); }
        catch (RigidBodyException e) { code = e.Code; }
        catch (InvalidOperationException e) when (e.Message == "fixture-enumeration") { code = e.Message; }
        Check(name + "-refused", code != "none" && (expected is null || code == expected));
        Check(name + "-full-state-pending-held", before.AsSpan().SequenceEqual(session.Save()));
        Payload.Add("session-reject\t" + name + "\t" + code);
    }
    private static void SessionRecord(string name, PhysicsSession session, PhysicsSessionStepResult step)
    {
        var bytes = session.Save();
        Payload.Add("session\t" + name + "\t" + session.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes)
            + "\t" + string.Join(';', step.Poses.Select(p => $"{p.EntityId},{p.ColliderId},{(uint)p.Kind},{V(p.Position)},{V(p.Velocity)},{p.IsKinematic}"))
            + "\t" + string.Join(';', step.TriggerEvents.Select(e => $"{e.Tick},{e.EntityA},{e.EntityB},{e.ColliderA},{e.ColliderB},{(uint)e.Kind}")));
    }
    private static void SessionBudget(string name, PhysicsSession session)
    {
        var bytes = session.Save(); Check(name + "-roundtrip", bytes.AsSpan().SequenceEqual(PhysicsSession.Load(bytes).Save()));
        ControllerBudget(name, session.Controller);
    }
    private static void SessionSuite(string output)
    {
        SessionIdentityCases(); SessionMovementCases(); SessionOwnershipCases();
        SessionResumeCases(output, false); SessionResumeCases(output, true);
    }
    private static void SessionIdentityCases()
    {
        var controller = ControllerResumeFixture(); var bindings = SessionBindings(controller); var s = SessionFixture(controller);
        var reverse = new PhysicsSession(controller, bindings.Reverse());
        Check("session-registration-order-canonical", s.Save().AsSpan().SequenceEqual(reverse.Save()) && s.Bindings.SequenceEqual(bindings.OrderBy(b => b.EntityId)));
        Check("session-entity-controller-ground", s.ControllerEntity == SessionEntity(1) && s.GroundEntity == SessionEntity(100));
        var pose = s.GetPose(SessionEntity(1));
        Check("session-independent-initial-pose", pose.Position == new PhysicsVector3(0, 5 * S / 8 + ControllerSkin, 0) && pose.Orientation == PhysicsQuaternion.Identity
            && pose.Velocity == default && pose.IsKinematic && pose.Kind == PhysicsEntityColliderKind.Body && pose.ColliderId == 1);
        Check("session-bidirectional-map", s.Bindings.All(b => s.GetEntity(b.ColliderId) == b.EntityId && s.GetColliderId(b.EntityId) == b.ColliderId));
        SessionReject("session-plane-no-invented-pose", s, () => s.GetPose(SessionEntity(200)), "SESSION_PLANE_POSE");
        SessionReject("session-unknown-entity", s, () => s.GetColliderId(SessionEntity(999)));
        SessionReject("session-unknown-collider", s, () => s.GetEntity(999));
        SessionReject("session-default-entity", s, () => new PhysicsSession(controller, [new(default, 1), .. bindings.Skip(1)]));
        SessionReject("session-duplicate-entity", s, () => new PhysicsSession(controller, bindings.Select((b, i) => i == 1 ? b with { EntityId = bindings[0].EntityId } : b)));
        SessionReject("session-duplicate-collider", s, () => new PhysicsSession(controller, bindings.Select((b, i) => i == 1 ? b with { ColliderId = bindings[0].ColliderId } : b)));
        SessionReject("session-missing-root", s, () => new PhysicsSession(controller, bindings.Skip(1)));
        SessionReject("session-foreign-root", s, () => new PhysicsSession(controller, [.. bindings, new(SessionEntity(999), 999)]));
        SessionReject("session-count-bound", s, () => new PhysicsSession(controller, Enumerable.Repeat(bindings[0], 97)));
        var mesh = RigidStaticMesh.Cook([new(1, new(-S, 0, -S), new(-S, 0, S), new(S, 0, S))], RigidMeshSidedness.FrontOnly);
        var c = ControllerFixture(meshes: [new(300, mesh, new(4 * S, S, 0))]); var finite = SessionFixture(c);
        var mp = finite.GetPose(SessionEntity(300));
        Check("session-independent-mesh-pose", mp.Kind == PhysicsEntityColliderKind.Mesh && mp.Position == new PhysicsVector3(4 * S, S, 0)
            && mp.Orientation == PhysicsQuaternion.Identity && mp.Velocity == default && !mp.IsKinematic);
        Check("session-pose-order-and-plane-exclusion", finite.Poses.Select(p => p.EntityId).SequenceEqual(new[] { SessionEntity(1), SessionEntity(300) }.Order()) && finite.GroundEntity == SessionEntity(200));
        finite.SetInput(SessionEntity(1), new(default));
        SessionReject("session-static-mesh-target", finite, () => finite.SetKinematicTargets([new(SessionEntity(300), default, PhysicsQuaternion.Identity)]));
        SessionReject("session-mesh-missing-registration", finite, () => new PhysicsSession(c, SessionBindings(c).Where(b => b.ColliderId != 300)));
        var staticBody = ShapeBody(150, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(3 * S, S, 0), isStatic: true);
        var staticSession = SessionFixture(ControllerFixture(terrain: [staticBody]));
        SessionReject("session-static-body-target", staticSession, () => staticSession.SetKinematicTargets([new(SessionEntity(150), staticBody.State.Position, PhysicsQuaternion.Identity)]));
    }
    private static void SessionMovementCases()
    {
        var direct = ControllerResumeFixture(); var s = SessionFixture(direct);
        for (int i = 0; i < 128; i++)
        {
            SessionQueue(s); ControllerQueue(direct); var mapped = s.Step(); var raw = direct.Step();
            Check("session-direct-controller-equivalence-" + i, s.Controller.Save().AsSpan().SequenceEqual(direct.Save()) && mapped.Controller.State == raw.State
                && mapped.Controller.Hits.SequenceEqual(raw.Hits) && mapped.Controller.Dynamics.Events.SequenceEqual(raw.Dynamics.Events)
                && mapped.Controller.Dynamics.WarmContactCount == raw.Dynamics.WarmContactCount
                && mapped.Controller.Dynamics.ContinuousImpactCount == raw.Dynamics.ContinuousImpactCount
                && mapped.Controller.Dynamics.DiscardedJointWarmStartCount == raw.Dynamics.DiscardedJointWarmStartCount
                && mapped.Controller.Dynamics.DiscardedContactWarmStartCount == raw.Dynamics.DiscardedContactWarmStartCount
                && mapped.Controller.Dynamics.TriggerEvents.SequenceEqual(raw.Dynamics.TriggerEvents));
            Check("session-pose-raw-equivalence-" + i, s.Poses.All(p => p.Position == direct.World.Bodies.Single(b => b.State.Definition.Id == p.ColliderId).State.Position)
                && mapped.Poses.SequenceEqual(s.Poses) && s.GroundEntity == SessionEntity(100));
            SessionBudget("session-direct-" + i, s); SessionRecord("direct", s, mapped);
        }
        var jumping = SessionFixture(ControllerFixture()); var initial = jumping.GetPose(SessionEntity(1)).Position;
        jumping.SetInput(SessionEntity(1), new(default, true)); var jump = jumping.Step();
        Check("session-jump-independent-rise", jumping.GroundEntity is null && jumping.GetPose(SessionEntity(1)).Position.YRaw > initial.YRaw && jump.Controller.State.VerticalSpeedRaw > 0);
        for (int i = 0; i < 64; i++) jumping.Step();
        Check("session-jump-independent-landing", jumping.GroundEntity == SessionEntity(200) && Int128.Abs((Int128)jumping.GetPose(SessionEntity(1)).Position.YRaw - initial.YRaw) <= ControllerOracleRaw);
        var trigger = ShapeBody(150, RigidGeometry.Box(new(S / 4, S / 2, S / 2)), new(S / 2, S / 2, 0), isStatic: true);
        var c = ControllerFixture(terrain: [trigger], collision: new([new(150, 1, uint.MaxValue, true)])); var t = SessionFixture(c); bool enter = false, exit = false;
        SessionReject("session-trigger-root-coverage", t, () => new PhysicsSession(c, SessionBindings(c).Where(b => b.ColliderId != 150)));
        for (int i = 0; i < 40; i++)
        {
            t.SetInput(SessionEntity(1), new(new(S / 32, 0, 0))); var result = t.Step();
            Check("session-trigger-map-exact-" + i, result.TriggerEvents.Length == result.Controller.Dynamics.TriggerEvents.Length
                && result.TriggerEvents.Zip(result.Controller.Dynamics.TriggerEvents).All(pair => pair.First.Tick == pair.Second.Tick
                    && pair.First.Kind == pair.Second.Kind && pair.First.ColliderA == pair.Second.Pair.ColliderA && pair.First.ColliderB == pair.Second.Pair.ColliderB
                    && pair.First.EntityA == SessionEntity(pair.Second.Pair.ColliderA) && pair.First.EntityB == SessionEntity(pair.Second.Pair.ColliderB)));
            var actorEvents = result.TriggerEvents.Where(e => e.ColliderA == 1 && e.ColliderB == 150).ToArray();
            Check("session-trigger-actor-order-" + i, actorEvents.All(e => e.EntityA == SessionEntity(1) && e.EntityB == SessionEntity(150) && e.EntityA.CompareTo(e.EntityB) > 0));
            enter |= actorEvents.Any(e => e.Kind == TriggerEventKind.Enter); exit |= actorEvents.Any(e => e.Kind == TriggerEventKind.Exit);
            SessionBudget("session-trigger-" + i, t); SessionRecord("trigger", t, result);
        }
        Check("session-trigger-independent-passage", enter && exit && t.GetPose(SessionEntity(1)).Position.XRaw == 40 * S / 32);
    }
    private static IEnumerable<PhysicsEntityKinematicTarget> SessionThrowingTargets(PhysicsEntityKinematicTarget target)
    { yield return target; throw new InvalidOperationException("fixture-enumeration"); }
    private static void SessionOwnershipCases()
    {
        var s = SessionFixture(); byte[] before = s.Save();
        var source = s.Controller; source.SetInput(new(new(S / 64, 0, 0))); source.Step();
        var poses = s.Poses; poses[0] = poses[0] with { Position = new(S, S, S) }; var table = s.Bindings; table[0] = new(SessionEntity(999), 999);
        Check("session-public-owner-copies", before.AsSpan().SequenceEqual(s.Save()));
        SessionQueue(s); before = s.Save(); var targets = s.PendingKinematicTargets; targets[0] = targets[0] with { Position = new(999 * S, 0, 0) };
        Check("session-public-pending-copy", before.AsSpan().SequenceEqual(s.Save()) && s.PendingInput?.EntityId == SessionEntity(1));
        SessionReject("session-input-wrong-entity", s, () => s.SetInput(SessionEntity(100), new(default)));
        SessionReject("session-input-invalid-vector", s, () => s.SetInput(SessionEntity(1), new(new(0, 1, 0))));
        var floor = s.GetPose(SessionEntity(100)); var target = new PhysicsEntityKinematicTarget(SessionEntity(100), floor.Position, floor.Orientation);
        SessionReject("session-controller-target-forbidden", s, () => s.SetKinematicTargets([new(SessionEntity(1), s.GetPose(SessionEntity(1)).Position, PhysicsQuaternion.Identity)]));
        SessionReject("session-plane-target-forbidden", s, () => s.SetKinematicTargets([new(SessionEntity(200), default, PhysicsQuaternion.Identity)]));
        SessionReject("session-target-duplicate", s, () => s.SetKinematicTargets([target, target]));
        SessionReject("session-target-late-invalid", s, () => s.SetKinematicTargets([target, new(SessionEntity(999), default, PhysicsQuaternion.Identity)]));
        SessionReject("session-target-enumeration-failure", s, () => s.SetKinematicTargets(SessionThrowingTargets(target)), "fixture-enumeration");
        SessionReject("session-target-numeric-budget", s, () => s.SetKinematicTargets([target with { Position = floor.Position + new PhysicsVector3(S / 8 + 1, 0, 0) }]));
        s.SetKinematicTargets([]); Check("session-target-replace-empty", s.PendingKinematicTargets.Length == 0 && s.PendingInput is not null);
        var ceiling = ShapeBody(101, RigidGeometry.Box(new(S, S / 8, S)), new(0, 9 * S / 8 + S / 64, 0), isStatic: true);
        var c = ControllerFixture(new(0, 5 * S / 8 + ControllerSkin, 0), [ShapeBody(100, RigidGeometry.Box(new(S, S / 8, S)), new(0, S / 8, 0), isStatic: true), ceiling], kinematic: [100]);
        var blocked = SessionFixture(c); blocked.SetInput(SessionEntity(1), new(new(S / 256, 0, 0)));
        blocked.SetKinematicTargets([new(SessionEntity(100), new(0, S / 8 + S / 32, 0), PhysicsQuaternion.Identity)]);
        SessionReject("session-step-carry-crush-atomic", blocked, () => blocked.Step());
        var otherMap = new PhysicsSession(s.Controller, s.Bindings.Select(b => b with { EntityId = SessionEntity(b.ColliderId + 1) }));
        SessionReject("session-restore-mapping", s, () => s.Restore(otherMap.Save()), "SESSION_RESTORE_TOPOLOGY");
        var different = ControllerFixture(new(0, 5 * S / 8 + ControllerSkin, 0), [ShapeBody(100, RigidGeometry.Box(new(S, S / 8, S)), new(0, S / 8, 0), isStatic: true)], kinematic: [100]);
        SessionReject("session-restore-geometry", s, () => s.Restore(SessionFixture(different).Save()));
        var changedSettings = new CapsuleControllerWorld(s.Controller.World, s.Controller.Settings with { JumpSpeedRaw = s.Controller.Settings.JumpSpeedRaw - S / 16 });
        SessionReject("session-restore-settings", s, () => s.Restore(SessionFixture(changedSettings).Save()));
        var two = ControllerFixture(new(0, 5 * S / 8 + ControllerSkin, 0),
            [ShapeBody(100, RigidGeometry.Box(new(S, S / 8, S)), new(0, S / 8, 0), isStatic: true),
             ShapeBody(101, RigidGeometry.Box(new(S / 2, S / 8, S / 2)), new(4 * S, S / 8, 0), isStatic: true)], kinematic: [100, 101]);
        var forward = SessionFixture(two); var reverse = SessionFixture(two);
        var batch = new[] { new PhysicsEntityKinematicTarget(SessionEntity(100), new(S / 128, S / 8, 0), PhysicsQuaternion.Identity),
            new PhysicsEntityKinematicTarget(SessionEntity(101), new(4 * S - S / 128, S / 8, 0), PhysicsQuaternion.Identity) };
        forward.SetKinematicTargets(batch); reverse.SetKinematicTargets(batch.Reverse());
        Check("session-two-targets-canonical", forward.Save().AsSpan().SequenceEqual(reverse.Save())
            && forward.PendingKinematicTargets.Select(t => t.EntityId).SequenceEqual(batch.Select(t => t.EntityId).Order()));
        before = forward.Save(); batch[0] = batch[0] with { Position = default };
        Check("session-target-source-owned", before.AsSpan().SequenceEqual(forward.Save()));
        var a = forward.Step(); var b = reverse.Step();
        Check("session-two-targets-result-equivalent", forward.Save().AsSpan().SequenceEqual(reverse.Save()) && a.Poses.SequenceEqual(b.Poses) && a.TriggerEvents.SequenceEqual(b.TriggerEvents));
        Check("session-independent-two-target-positions", forward.GetPose(SessionEntity(100)).Position == new PhysicsVector3(S / 128, S / 8, 0)
            && forward.GetPose(SessionEntity(101)).Position == new PhysicsVector3(4 * S - S / 128, S / 8, 0)
            && forward.GetPose(SessionEntity(1)).Position.XRaw == S / 128);
    }
    private static void SessionQueue(PhysicsSession s)
    {
        var floor = s.GetPose(SessionEntity(100)); bool stagedFixture = s.Bindings.Any(b => b.ColliderId == 101); long sign = s.Tick % 32 < 16 ? 1 : -1;
        s.SetKinematicTargets([new(SessionEntity(100), stagedFixture ? floor.Position : floor.Position + new PhysicsVector3(sign * S / 128, sign * S / 1024, 0), floor.Orientation)]);
        s.SetInput(SessionEntity(1), new(new(stagedFixture ? S / 256 : s.Tick % 16 < 8 ? S / 256 : -S / 256, 0, 0)));
    }
    private static PhysicsSessionStepResult SessionAdvance(PhysicsSession s)
    { if (s.PendingInput is null) SessionQueue(s); var result = s.Step(); SessionRecord("resume", s, result); return result; }
    private static void ResumeSession(string snapshot, string output)
    { var s = PhysicsSession.Load(File.ReadAllBytes(snapshot)); for (int i = 0; i < 128; i++) SessionAdvance(s); File.WriteAllBytes(Path.Combine(output, "final.bin"), s.Save()); Check("new-process-session-suffix-completed", true); }
    private static byte[] SessionRehash(byte[] bytes)
    { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static void SessionResumeCases(string output, bool stage)
    {
        var s = SessionFixture(stage ? ControllerStageActive() : ControllerResumeFixture());
        if (!stage) for (int i = 0; i < 32; i++) { SessionQueue(s); s.Step(); }
        SessionQueue(s); var checkpoint = s.Save(); string stem = stage ? "session-stage-resume" : "session-resume";
        Check(stem + "-pending-owned", s.PendingInput is not null && s.PendingKinematicTargets.Length == 1 && (stage ? s.Controller.State.StepProgress is not null : s.GroundEntity == SessionEntity(100)));
        File.WriteAllBytes(Path.Combine(output, stem + "-snapshot.bin"), checkpoint); var replay = PhysicsSession.Load(checkpoint); int start = Payload.Count;
        for (int i = 0; i < 128; i++)
        { var result = SessionAdvance(s); if (replay.PendingInput is null) SessionQueue(replay); var other = replay.Step(); Check(stem + "-full-replay-" + i, s.Save().AsSpan().SequenceEqual(replay.Save()) && result.TriggerEvents.SequenceEqual(other.TriggerEvents)); SessionBudget(stem + "-" + i, s); }
        File.WriteAllText(Path.Combine(output, stem + "-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false)); File.WriteAllBytes(Path.Combine(output, stem + "-final.bin"), s.Save());
        if (stage) Check("session-stage-independent-destination", s.Controller.State.StepProgress is null && s.GroundEntity == SessionEntity(101) && s.GetPose(SessionEntity(1)).Position.XRaw > 5 * S / 8);
        var fresh = SessionFixture(stage ? ControllerStageFixture() : ControllerResumeFixture()); fresh.Restore(checkpoint); Check(stem + "-restore-moved-kin", fresh.Save().AsSpan().SequenceEqual(checkpoint));
        var broken = (byte[])checkpoint.Clone(); broken[52] ^= 1; SessionReject(stem + "-bad-hash", s, () => s.Restore(broken));
        foreach (var count in new uint[] { 0, 97, uint.MaxValue }) { broken = (byte[])checkpoint.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(44), count); SessionRehash(broken); SessionReject(stem + "-rehashed-count-" + count, s, () => s.Restore(broken)); }
        broken = (byte[])checkpoint.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(48), uint.MaxValue); SessionRehash(broken); SessionReject(stem + "-rehashed-length", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); broken[8] = 11; SessionRehash(broken); SessionReject(stem + "-rehashed-version", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); broken[12] ^= 1; SessionRehash(broken); SessionReject(stem + "-rehashed-fingerprint", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000000").CopyTo(broken, 52); SessionRehash(broken); SessionReject(stem + "-uuid-empty", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000ABC").CopyTo(broken, 52); SessionRehash(broken); SessionReject(stem + "-uuid-uppercase", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); checkpoint.AsSpan(52, 36).CopyTo(broken.AsSpan(92, 36)); SessionRehash(broken); SessionReject(stem + "-uuid-duplicate", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); checkpoint.AsSpan(52, 40).CopyTo(broken.AsSpan(92, 40)); checkpoint.AsSpan(92, 40).CopyTo(broken.AsSpan(52, 40)); SessionRehash(broken); SessionReject(stem + "-uuid-order", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(88), 999); SessionRehash(broken); SessionReject(stem + "-foreign-collider", s, () => s.Restore(broken));
        int n = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(checkpoint.AsSpan(44))), nested = 52 + 40 * n, length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(checkpoint.AsSpan(48)));
        broken = (byte[])checkpoint.Clone(); "PHYSES10"u8.CopyTo(broken.AsSpan(nested)); SessionRehash(broken); SessionReject(stem + "-recursive-nested", s, () => s.Restore(broken));
        broken = (byte[])checkpoint.Clone(); BinaryPrimitives.WriteInt64LittleEndian(broken.AsSpan(nested + 199), 1); SHA256.HashData(broken.AsSpan(nested, length - 32)).CopyTo(broken.AsSpan(nested + length - 32)); SessionRehash(broken); SessionReject(stem + "-nested-pending-y", s, () => s.Restore(broken));
        if (stage) { broken = (byte[])checkpoint.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(nested + 265), 999); SHA256.HashData(broken.AsSpan(nested, length - 32)).CopyTo(broken.AsSpan(nested + length - 32)); SessionRehash(broken); SessionReject(stem + "-nested-stage-owner", s, () => s.Restore(broken)); }
    }
}
