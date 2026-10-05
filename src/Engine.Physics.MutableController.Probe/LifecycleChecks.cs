using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.MutableController.Probe;

internal static partial class Program
{
    private static MutableControllerSession StageFixture()
    {
        var s = Fixture(terrain: [Body(100, RigidGeometry.Box(new(S / 2, S / 8, S)), new(S, -S / 16, 0))]);
        for (int i = 0; i < 192 && s.State.StepProgress is null; i++) { Input(s, new(S / 256, 0, 0)); s.Step(); }
        Check("stage-fixture-enters-certified-progress", s.State.StepProgress is not null && s.StepTarget!.Value.Entity == Entity(100));
        return s;
    }
    private static void StageChecks()
    {
        var s = StageFixture(); var stage = s.State.StepProgress!.Value; var witness = s.StepTarget!.Value;
        var definition = Definition(s, 100); s.QueueEditBody(witness.Handle, definition, definition); Input(s, new(S / 256, 0, 0));
        var result = s.Step();
        Check("true-noop-keeps-stage-proof", !result.TopologyChanged && s.State.StepProgress is { } kept && kept.StartedTick == stage.StartedTick && s.StepTarget == witness);
        Record("stage-noop", s);
        s = StageFixture(); stage = s.State.StepProgress!.Value; s.QueueCreate(new(Entity(900), "ordinary-entity")); Input(s, new(S / 256, 0, 0)); result = s.Step();
        Check("nonphysics-ecs-keeps-stage-proof", !result.TopologyChanged && s.State.StepProgress is { } ecsKept && ecsKept.StartedTick == stage.StartedTick);
        s = StageFixture(); s.QueueDestroy(Handle(s, 100)); Input(s, new(S / 256, 0, 0)); result = s.Step();
        Check("deleted-step-support-clears-stage", result.TopologyChanged && s.State.StepProgress is null && s.StepTarget is null && !s.State.Stepped); Record("stage-deleted", s);
        s = StageFixture(); stage = s.State.StepProgress!.Value; witness = s.StepTarget!.Value;
        var raw = s.Physics.Bodies.Single(b => b.State.Definition.Id == 100);
        s.QueueDestroy(witness.Handle); s.QueueCreateBody(new(Entity(101), "same-shape-new-owner"), new(raw)); Input(s, new(S / 256, 0, 0)); result = s.Step();
        Check("same-raw-step-new-owner-invalidates-old-proof", result.TopologyChanged && (s.State.StepProgress is null || s.State.StepProgress.Value.StartedTick != stage.StartedTick)
            && s.GetColliderId(Entity(101)) == 100 && Handle(s, 101) != witness.Handle);
        Record("stage-replaced", s);
        s = StageFixture(); definition = Definition(s, 100); s.QueueEditBody(Handle(s, 100), definition, definition with { MassRaw = 2 * S }); Input(s); result = s.Step();
        Check("support-definition-change-clears-stage", result.TopologyChanged && s.State.StepProgress is null && s.StepTarget is null); Record("stage-mass-changed", s);
    }
    private static MutableControllerSession PlatformFixture(bool system = false)
        => Fixture(false, [Body(100, RigidGeometry.Box(new(4 * S, S / 8, 4 * S)), new(0, -S / 8, 0))], [100], system);
    private static void MoveFloor(MutableControllerSession s, long delta)
    {
        var floor = s.Physics.Bodies.Single(b => b.State.Definition.Id == 100);
        s.SetKinematicTargets([new(Entity(100), Handle(s, 100), floor.State.Position + new PhysicsVector3(delta, 0, 0), PhysicsQuaternion.Identity)]);
    }
    private static void CarryChecks()
    {
        var s = PlatformFixture(); var support = s.Ground!.Value; var position = Position(s); MoveFloor(s, S / 256); Input(s); var result = s.Step();
        Check("moving-floor-exact-serial-carry", s.State.Carry == new PhysicsVector3(S / 256, 0, 0) && Position(s).XRaw == position.XRaw + S / 256
            && s.Ground == support && s.Tick == 1 && !result.TopologyChanged); Record("platform-carry", s);
        s.QueueCreatePlane(new(Entity(300), "far-wall"), new(new(300, PhysicsVector3.UnitX, -8 * S))); Input(s); result = s.Step();
        Check("topology-after-carry-retains-valid-velocity-history", result.TopologyChanged && s.State.Grounded && s.State.Displacement == default && s.State.Carry == default);
        MoveFloor(s, S / 256); Input(s, new(S / 256, 0, 0), true); var held = s.Save(); s.ClearCommands();
        Check("clear-fifo-keeps-target-and-input", s.Save().AsSpan().SequenceEqual(held) && s.PendingKinematicTargets.Length == 1 && s.PendingInput!.Value.Jump);
        s.Step(); Check("platform-jump-preserves-horizontal-carry", !s.State.Grounded && s.State.Carry.XRaw == S / 256 && s.State.VerticalSpeedRaw > 0);
        Record("platform-jump", s);
        Reject("rotating-floor-target", s, () => s.SetKinematicTargets([new(Entity(100), Handle(s, 100), new(0, -S / 8, 0), new(0, 0, S / 2, S / 2))]));
        // Removing a queued target's owner must clear the raw target and cannot rebind it to a new lifetime.
        s = PlatformFixture(); MoveFloor(s, S / 256); s.QueueDestroy(Handle(s, 100)); Input(s); s.Step();
        Check("deleted-moving-floor-does-not-carry-stale-target", s.PendingKinematicTargets.Length == 0 && s.State.Carry == default && !s.State.Grounded);
    }
    private static EcsSystemInvocation ScoreSystem(bool fail = false, MutableControllerSession? reentrant = null) => new(SystemName, context =>
    {
        var pose = context.Get(Entity(1), EcsPhysicsSession.PoseComponentId);
        long score = context.Get(Entity(1), ScoreId).Get(ScoreField).Raw;
        context.Set(Entity(1), Score(score + 1 + context.NextRandomUInt32() % 3));
        if (reentrant is not null) reentrant.QueueCreate(new(Entity(950), "reentrant"));
        if (fail) throw new EcsException("PROBE_LATE_SYSTEM_FAILURE");
        if (pose.Get(EcsPhysicsSession.PositionYField).Raw < -8 * S) throw new EcsException("PROBE_MIRROR_HEIGHT");
    });
    private static void TriggerChecks()
    {
        var s = Fixture(); var trigger = new PlaneTopologyAddition(new(300, PhysicsVector3.UnitY, S / 4), new(300, 1, uint.MaxValue, true));
        s.QueueCreatePlane(new(Entity(300), "trigger"), trigger); var result = s.Step();
        Check("controller-endpoint-trigger-enter", result.Controller.Dynamics.TriggerEvents.Any(e => e.Pair.ColliderA == 1 && e.Pair.ColliderB == 300 && e.Kind == TriggerEventKind.Enter)
            && s.State.GroundId == 200);
        var old = Handle(s, 300); s.QueueDestroyTerrain(old); s.QueueCreatePlane(new(Entity(301), "trigger-new-lifetime"), trigger); result = s.Step();
        Check("controller-structural-trigger-old-fullowner-exit", result.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Exit && e.EntityB == Entity(300) && e.HandleB == old && e.EntityA == Entity(1) && e.HandleA == s.ControllerHandle));
        Check("controller-recreated-trigger-new-enter", result.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter && e.EntityB == Entity(301) && e.HandleB == Handle(s, 301))
            && result.Controller.Dynamics.TriggerEvents.Any(e => e.Kind == TriggerEventKind.Stay && e.Pair.ColliderA == 1 && e.Pair.ColliderB == 300) && Handle(s, 301) != old);
        Cases.Add("trigger-complete-events\t" + Convert.ToBase64String(EventBytes([result]))); Record("trigger-replaced", s);
    }
    private static void FailureChecks()
    {
        var s = PlatformFixture(system: true); s.QueueAdd(s.ControllerHandle, Score(0)); s.Step([ScoreSystem()]);
        s.QueueCreatePlane(new(Entity(300), "pending-wall"), new(new(300, PhysicsVector3.UnitX, -8 * S))); MoveFloor(s, S / 256); Input(s, new(S / 256, 0, 0));
        var start = Position(s); long tick = s.Tick; ulong cursor = s.World.RngCursor;
        Reject("late-system-failure-all-state-rng-fifo-input-target-held", s, () => s.Step([ScoreSystem(fail: true)]), "PROBE_LATE_SYSTEM_FAILURE");
        Check("late-system-rng-and-clock-held", s.Tick == tick && s.World.RngCursor == cursor && Position(s) == start && s.PendingCount == 1 && s.PendingKinematicTargets.Length == 1);
        Reject("reentrant-session-edit", s, () => s.Step([ScoreSystem(reentrant: s)]), "MUTCTL_REENTRANT");
        var replay = s.Fork(); s.Step([ScoreSystem()]); replay.Step([ScoreSystem()]);
        Check("failure-retry-equals-original-fork", s.Save().AsSpan().SequenceEqual(replay.Save()) && s.Tick == tick + 1 && s.World.RngCursor == cursor + 1);
        var clone = s.Session; clone.QueueCreate(new(Entity(901), "detached")); var controller = s.Controller; controller.SetInput(new(new(S / 256, 0, 0)));
        Check("owned-getter-edits-isolated", s.PendingCount == 0 && s.PendingInput is null); Record("failure-retried", s);
        s = Fixture(); for (uint i = 0; i < 64; i++) s.QueueCreate(new(Entity(1000 + i), "fifo-" + i));
        Reject("fifo65-refusal", s, () => s.QueueCreate(new(Entity(1100), "overflow"))); s.Step(); Check("fifo64-applied-once", s.PendingCount == 0 && s.Entities.Length == 66 && s.Tick == 1);
    }
    private static byte[] Rehash(byte[] bytes) { SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32); return bytes; }
    private static byte[] ReplaceNested(byte[] outer, byte[] nested)
    {
        int index = outer.AsSpan().IndexOf("RIGSES14"u8); if (index < 4) throw new InvalidOperationException("Missing nested session");
        byte[] changed = new byte[index + nested.Length + 32]; outer.AsSpan(0, index).CopyTo(changed); BinaryPrimitives.WriteInt32LittleEndian(changed.AsSpan(index - 4), nested.Length);
        nested.CopyTo(changed, index); return Rehash(changed);
    }
    private static void SnapshotChecks()
    {
        var s = Fixture(); Input(s, jump: true); var good = s.Save();
        var bytes = (byte[])good.Clone(); bytes[80] ^= 1; Reject("snapshot-unrepaired-hash", s, () => s.Restore(bytes), "MUTCTL_SNAPSHOT_HASH");
        bytes = (byte[])good.Clone(); bytes[8] = 14; Rehash(bytes); Reject("snapshot-rehashed-version", s, () => s.Restore(bytes), "MUTCTL_SNAPSHOT_FORMAT");
        // Ground witness starts after fixed state87, input flag+25 and the ground flag.
        int ground = 76 + 44 + 60 + 87 + 1 + 25 + 1;
        foreach (int offset in new[] { ground + 35, ground + 36, ground + 44, ground + 52 })
        { bytes = (byte[])good.Clone(); bytes[offset] ^= 1; Rehash(bytes); Reject("snapshot-rehashed-ground-" + offset, s, () => s.Restore(bytes)); }
        bytes = (byte[])good.Clone(); bytes[76 + 35] ^= 1; Rehash(bytes); Reject("snapshot-rehashed-actor-owner", s, () => s.Restore(bytes));
        byte[] extra = [.. good[..^32], 0, .. new byte[32]]; Rehash(extra); Reject("snapshot-trailing-byte", s, () => s.Restore(extra));
        var nested = s.Session; nested.QueueDestroy(s.ControllerHandle); bytes = ReplaceNested(good, nested.Save()); Reject("snapshot-nested-actor-destroy-command", s, () => s.Restore(bytes), "MUTCTL_PINNED_CONTROLLER");
        nested = s.Session; nested.QueueCreateBody(new(Entity(300), "dynamic"), new(Body(300, RigidGeometry.Sphere(S / 8), new(4 * S, S, 0), false)));
        bytes = ReplaceNested(good, nested.Save()); Reject("snapshot-nested-dynamic-command", s, () => s.Restore(bytes), "MUTCTL_DYNAMIC_BODY");
        var different = Fixture(position: new(0, S, 0)); Reject("restore-other-initial-lineage", s, () => s.Restore(different.Save()), "MUTCTL_RESTORE_PROFILE");
        s.Step(); s.Restore(good); Check("restore-exact-pending-input-state", s.Save().AsSpan().SequenceEqual(good)); Record("snapshot-restored", s);
        s = PlatformFixture(); MoveFloor(s, S / 256); good = s.Save();
        Check("target-fullowner-load-canonical", MutableControllerSession.Load(good).PendingKinematicTargets.Single().Handle == Handle(s, 100));
        int nestedIndex = good.AsSpan().IndexOf("RIGSES14"u8); bytes = (byte[])good.Clone(); bytes[nestedIndex - 16] ^= 1; Rehash(bytes);
        Reject("snapshot-rehashed-target-fullhandle", s, () => s.Restore(bytes), "MUTCTL_TARGET_WITNESS");
        s = PlatformFixture(); good = s.Save(); nested = s.Session;
        var floor = nested.Physics.Bodies.Single(b => b.State.Definition.Id == 100);
        nested.SetKinematicTargets([new(100, floor.State.Position + new PhysicsVector3(S / 256, 0, 0), PhysicsQuaternion.Identity)]);
        bytes = ReplaceNested(good, nested.Save()); Reject("snapshot-nested-target-without-source-owner", s, () => s.Restore(bytes), "MUTCTL_TARGET_WITNESS");
    }
    private static void LegacyChecks()
    {
        var s = Fixture(); var controller = s.Controller;
        for (int i = 0; i < 16; i++) { controller.SetInput(new(new(S / 256, 0, 0))); controller.Step(); }
        byte[] save = controller.Save(); Check("legacy-v9-save-roundtrip", save.AsSpan(0, 8).SequenceEqual("PHYCTL09"u8) && save.AsSpan().SequenceEqual(CapsuleControllerWorld.Load(save).Save()));
        Check("resume-value-state-keeps-old-v9-bytes", save.AsSpan().SequenceEqual(CapsuleControllerWorld.Resume(controller.World, controller.Settings, controller.State, controller.PendingInput).Save()));
        var fixedSession = new PhysicsSession(controller, [new(Entity(1), 1), new(Entity(200), 200)]); save = fixedSession.Save();
        Check("legacy-fixed-v10-session-roundtrip", save.AsSpan(0, 8).SequenceEqual("PHYSES10"u8) && save.AsSpan().SequenceEqual(PhysicsSession.Load(save).Save()) && fixedSession.GroundEntity == Entity(200));
        save = s.Session.Save(); Check("legacy-rigses14-unchanged-envelope", save.AsSpan(0, 8).SequenceEqual("RIGSES14"u8) && save.AsSpan().SequenceEqual(MutableRigidSession.Load(save).Save()));
        var same = s.Controller.WithTopologyChanges(s.Physics); Check("topology-adoption-true-noop-is-byte-identical", same.Save().AsSpan().SequenceEqual(s.Controller.Save()));
        var future = s.Physics; future.Step(); Reject("topology-cross-tick-refused", s, () => s.Controller.WithTopologyChanges(future), "CONTROLLER_TOPOLOGY_TICK");
    }
}
