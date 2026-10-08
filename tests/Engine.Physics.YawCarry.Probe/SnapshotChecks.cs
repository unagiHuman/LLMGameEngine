using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Physics;

namespace Engine.Physics.YawCarry.Probe;

internal static partial class Program
{
    private sealed record SnapshotLayout(int PendingQ, int PlanQ, int NestedCount, int NestedStart, int NestedLength);
    private static SnapshotLayout Layout(byte[] bytes)
    {
        Check("snapshot-known-header-and-version", bytes.AsSpan(0, 8).SequenceEqual("YAWCTL17"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8, 4)) == 17);
        int at = 232; byte pending = bytes[at++];
        if (pending > 1) throw new InvalidDataException("Producer pending flag is malformed.");
        int pendingQ = pending == 1 ? at : -1; if (pending == 1) at += 36;
        byte plan = bytes[at++]; if (plan > 1) throw new InvalidDataException("Producer plan flag is malformed.");
        int planQ = plan == 1 ? at : -1; if (plan == 1) at += 76;
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at, 4));
        Check("snapshot-complete-known-nested-length", count > 0 && bytes.Length == at + 4 + count + 32);
        return new(pendingQ, planQ, at, at + 4, count);
    }
    private static byte[] Seal(byte[] candidate)
    {
        SHA256.HashData(candidate.AsSpan(0, candidate.Length - 32)).CopyTo(candidate, candidate.Length - 32);
        return candidate;
    }
    private static byte[] RawChange(byte[] source, int offset, long value)
    {
        var candidate = source.ToArray(); BinaryPrimitives.WriteInt64LittleEndian(candidate.AsSpan(offset, 8), value); return Seal(candidate);
    }
    private static byte[] IntChange(byte[] source, int offset, int value)
    {
        var candidate = source.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(offset, 4), value); return Seal(candidate);
    }
    private static byte[] ByteChange(byte[] source, int offset, byte value)
    { var candidate = source.ToArray(); candidate[offset] = value; return Seal(candidate); }
    private static byte[] ReplaceNested(byte[] source, byte[] nested)
    {
        var layout = Layout(source); var candidate = new byte[layout.NestedStart + nested.Length + 32];
        source.AsSpan(0, layout.NestedStart).CopyTo(candidate);
        BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(layout.NestedCount, 4), nested.Length);
        nested.CopyTo(candidate, layout.NestedStart); return Seal(candidate);
    }
    private static byte[] WithPending(byte[] source, YawBoxCarryTarget target)
    {
        if (source[232] != 0) throw new InvalidDataException("Fixture already has a pending target.");
        var candidate = new byte[source.Length + 36]; source.AsSpan(0, 233).CopyTo(candidate); candidate[232] = 1;
        long[] q = [target.Orientation.XRaw, target.Orientation.YRaw, target.Orientation.ZRaw, target.Orientation.WRaw];
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteInt64LittleEndian(candidate.AsSpan(233 + i * 8, 8), q[i]);
        BinaryPrimitives.WriteInt32LittleEndian(candidate.AsSpan(265, 4), target.DurationTicks);
        source.AsSpan(233, source.Length - 233 - 32).CopyTo(candidate.AsSpan(269)); return Seal(candidate);
    }
    private static void RehashedRefusal(string name, YawBoxCarryWorld owner, byte[] candidate, params string[] codes)
    {
        File.WriteAllBytes(Path.Combine(output, name + ".candidate.bin"), candidate);
        Check(name + "-real-rehashed-input", SHA256.HashData(candidate.AsSpan(0, candidate.Length - 32)).AsSpan()
            .SequenceEqual(candidate.AsSpan(candidate.Length - 32)));
        Reject(name + "-load", () => YawBoxCarryWorld.Load(candidate), codes);
        RejectHeld(name + "-restore", owner, () => owner.Restore(candidate), codes);
    }
    private static void Snapshot()
    {
        var owner = Owner("snapshot-idle"); byte[] idle = owner.Save(); var idleLayout = Layout(idle);
        Check("snapshot-fixed-idle-overhead", idleLayout.PendingQ == -1 && idleLayout.PlanQ == -1
            && idleLayout.NestedCount == 234 && idleLayout.NestedStart == 238 && idle.Length == 270 + idleLayout.NestedLength);
        RehashedRefusal("snapshot-ground-id", owner, IntChange(idle, 124, 0), "YAW_STATE_POSE");
        RehashedRefusal("snapshot-ground-normal", owner, RawChange(idle, 136, S - 1), "YAW_STATE_POSE");
        RehashedRefusal("snapshot-actor-position", owner, RawChange(idle, 184, owner.State.ActorPosition.XRaw + 1), "YAW_STATE_POSE");
        RehashedRefusal("snapshot-idle-carry", owner, RawChange(idle, 208, 1), "YAW_STATE_CARRY");
        RehashedRefusal("snapshot-negative-tick", owner, RawChange(idle, 116, -1), "YAW_STATE_TICK");
        RehashedRefusal("snapshot-scene-digest", owner, ByteChange(idle, 44, (byte)(idle[44] ^ 1)), "YAW_SCENE_IDENTITY");
        RehashedRefusal("snapshot-anchor-identity", owner, RawChange(idle, 84, S + 1), "YAW_SCENE_IDENTITY");
        RehashedRefusal("snapshot-anchor-y", owner, RawChange(idle, 92, 1), "YAW_ANCHOR_BOUNDS");
        RehashedRefusal("snapshot-skin-identity", owner, RawChange(idle, 108, Skin + 1), "YAW_SCENE_IDENTITY");
        RehashedRefusal("snapshot-settings-skin", owner, RawChange(idle, 108, 0), "YAW_SETTINGS");
        RehashedRefusal("snapshot-settings-owner", owner, IntChange(idle, 76, 0), "YAW_SETTINGS");
        RehashedRefusal("snapshot-pending-flag", owner, ByteChange(idle, 232, 2), "YAW_SNAPSHOT_FLAG");
        RehashedRefusal("snapshot-plan-flag", owner, ByteChange(idle, 233, 2), "YAW_SNAPSHOT_FLAG");
        RehashedRefusal("snapshot-nested-length", owner, IntChange(idle, idleLayout.NestedCount, idleLayout.NestedLength + 1), "YAW_SNAPSHOT_LENGTH");
        RehashedRefusal("snapshot-nested-magic", owner, ByteChange(idle, idleLayout.NestedStart, 0), "YAW_SNAPSHOT_NESTED");
        RehashedRefusal("snapshot-magic", owner, ByteChange(idle, 0, 0), "YAW_SNAPSHOT_FORMAT");
        RehashedRefusal("snapshot-version", owner, IntChange(idle, 8, 16), "YAW_SNAPSHOT_FORMAT");
        RehashedRefusal("snapshot-fingerprint", owner, ByteChange(idle, 12, (byte)(idle[12] ^ 1)), "YAW_SNAPSHOT_FORMAT");
        var badHash = idle.ToArray(); badHash[^1] ^= 1;
        File.WriteAllBytes(Path.Combine(output, "snapshot-unsealed.candidate.bin"), badHash);
        RejectHeld("snapshot-unsealed", owner, () => owner.Restore(badHash), "YAW_SNAPSHOT_HASH");
        RejectHeld("snapshot-truncated", owner, () => owner.Restore(idle.AsSpan(0, 200)), "YAW_SNAPSHOT_LENGTH");

        var movedFloor = owner.QueryWorld.Bodies.Select(b => b.State.Definition.Id == FloorId
            ? b with { State = b.State with { Position = b.State.Position + new PhysicsVector3(1, 0, 0) } } : b);
        var movedWorld = new RigidDynamicsWorld(movedFloor, settings: owner.QueryWorld.Settings);
        RehashedRefusal("snapshot-floor-com-identity", owner, ReplaceNested(idle, movedWorld.Save()), "YAW_SCENE_IDENTITY");
        var nonYaw = owner.QueryWorld.Bodies.Select(b => b.State.Definition.Id == FloorId
            ? b with { State = b.State with { Orientation = new(0, 0, 0, S + 5) } } : b);
        var invalidYawWorld = new RigidDynamicsWorld(nonYaw, settings: owner.QueryWorld.Settings);
        RehashedRefusal("snapshot-rehashed-nested-norm", owner, ReplaceNested(idle, invalidYawWorld.Save()), "YAW_ORIENTATION");
        RehashedRefusal("snapshot-pending-carry-budget", owner, WithPending(idle, new(Quarter, 1)), "YAW_CARRY_BOUNDS");

        owner.SetTarget(new(Quarter, 64)); byte[] pending = owner.Save(); var pendingLayout = Layout(pending);
        Check("snapshot-fixed-pending-layout", pendingLayout.PendingQ == 233 && pendingLayout.PlanQ == -1 && pendingLayout.NestedCount == 270);
        RehashedRefusal("snapshot-pending-duration", owner, IntChange(pending, pendingLayout.PendingQ + 32, 0), "YAW_TARGET_DURATION");
        RehashedRefusal("snapshot-pending-norm", owner, RawChange(pending, pendingLayout.PendingQ + 24, S), "YAW_ORIENTATION");
        var reversed = RawChange(pending, pendingLayout.PendingQ + 8, -Quarter.YRaw);
        reversed = RawChange(reversed, pendingLayout.PendingQ + 24, -Quarter.WRaw);
        RehashedRefusal("snapshot-pending-canonical-sign", owner, reversed, "YAW_ORIENTATION_CANONICAL");
        Equal("snapshot-pending-complete-canonical", pending, YawBoxCarryWorld.Load(pending).Save());
        Advance("snapshot-mid-first-tick", owner); byte[] mid = owner.Save(); var midLayout = Layout(mid);
        Check("snapshot-fixed-mid-layout", midLayout.PendingQ == -1 && midLayout.PlanQ == 234 && midLayout.NestedCount == 310);
        RehashedRefusal("snapshot-mid-carry", owner, RawChange(mid, 208, owner.State.Carry.XRaw + 1), "YAW_PLAN_STATE");
        RehashedRefusal("snapshot-mid-epoch-negative", owner, RawChange(mid, midLayout.PlanQ + 64, -1), "YAW_PLAN_TICK");
        RehashedRefusal("snapshot-mid-epoch-future", owner, RawChange(mid, midLayout.PlanQ + 64, owner.Tick), "YAW_PLAN_TICK");
        RehashedRefusal("snapshot-mid-epoch-overflow", owner, RawChange(mid, midLayout.PlanQ + 64, long.MaxValue), "YAW_PLAN_TICK");
        RehashedRefusal("snapshot-mid-duration", owner, IntChange(mid, midLayout.PlanQ + 72, 0), "YAW_TARGET_DURATION");
        var changedSource = RawChange(mid, midLayout.PlanQ + 8, Quarter.YRaw);
        changedSource = RawChange(changedSource, midLayout.PlanQ + 24, Quarter.WRaw);
        RehashedRefusal("snapshot-mid-plan-source", owner, changedSource, "YAW_PLAN_STATE");
        RehashedRefusal("snapshot-mid-illegal-pending", owner, WithPending(mid, new(ReverseQuarter, 64)), "YAW_TARGET_BUSY");
        Equal("snapshot-mid-complete-canonical", mid, YawBoxCarryWorld.Load(mid).Save());
        byte[] beforeClear = owner.Save(); owner.ClearTarget();
        Equal("snapshot-clear-active-plan-is-true-noop", beforeClear, owner.Save());

        var anchor = new PhysicsVector3(S, 0, 0); long y = Position(PhysicsQuaternion.Identity, anchor, default).YRaw;
        var trap = Shape(ObstacleId, RigidGeometry.Sphere(Radius), new(3 * S / 4, y, -3 * S / 4));
        var obstructed = Owner("snapshot-arc-certificate", obstacles: [trap]);
        RehashedRefusal("snapshot-rehashed-full-orbit-certificate", obstructed, WithPending(obstructed.Save(), new(Quarter, 64)), "YAW_ORBIT_ACTOR");

        // A valid idle Tick is independent of query-world Tick. This public
        // rehashed envelope exercises 64-bit epochs without billions of Steps.
        var late = YawBoxCarryWorld.Load(RawChange(idle, 116, (1L << 33) + 7));
        Equal("snapshot-valid-long-idle-tick-canonical", late.Save(), YawBoxCarryWorld.Load(late.Save()).Save());
        late.SetTarget(new(Quarter, 64)); using (var trace = new RawTrace(output, "snapshot-long-epoch"))
            for (int k = 1; k <= 64; k++) Advance("snapshot-long-epoch-" + k, late, trace);
        Check("snapshot-long-epoch-no-truncation", late.Plan is { } p && p.StartedTick == (1L << 33) + 7
            && late.Tick == (1L << 33) + 71 && late.State.FloorOrientation == Quarter);
        var exhausted = YawBoxCarryWorld.Load(RawChange(idle, 116, long.MaxValue));
        RejectHeld("snapshot-max-tick-step", exhausted, () => exhausted.Step(), "YAW_STATE_TICK");
        RejectHeld("snapshot-max-tick-target", exhausted, () => exhausted.SetTarget(new(Quarter, 64)), "YAW_PLAN_TICK");
    }
}
