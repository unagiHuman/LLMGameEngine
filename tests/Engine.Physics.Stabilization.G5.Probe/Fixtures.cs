// OUTER preparation only. No build or numerical run has validated these fixtures.
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.G5.Probe;

internal sealed record DynamicsCapture(string Role, RigidDynamicsWorld World, DynamicsStepResult Result, RigidQueryHit[] StaticHits);
internal sealed record NumericFrame(string Lane, uint Seed, long Tick, byte[] Snapshot,
    DynamicsCapture[] Dynamics, YawBoxCarryWorld? Yaw, YawBoxCarryStepResult? YawResult);

internal sealed class NumericLane
{
    internal const long S = Fix64.Scale, Skin = S / 4096, Radius = S / 8;
    internal const uint ActorId = 100, PlaneId = 300, SensorId = 400;
    internal string Id { get; }
    internal uint Seed { get; }
    internal long Tick { get; private set; }
    internal RigidDynamicsWorld? Free { get; private set; }
    internal RigidDynamicsWorld? Support { get; private set; }
    internal DynamicCapsuleControllerWorld? Dynamic { get; private set; }
    internal JointCapsuleControllerWorld? Joint { get; private set; }
    internal YawBoxCarryWorld? Yaw { get; private set; }
    internal byte[]? RefusedAuthorityBefore { get; private set; }
    internal byte[]? RefusedAuthorityAfter { get; private set; }
    internal string? RefusedAuthorityRole { get; private set; }
    internal int PlannedTicks => Id is "R" or "Y17" ? 8192 : 4096;
    internal uint QuietBoxId => Id == "D16" ? 2u : Id == "J18" ? 3u : 13u;

    private NumericLane(string id, uint seed) { Id = id; Seed = seed; }
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position,
        long mass = S, PhysicsVector3 velocity = default, bool isStatic = false, PhysicsQuaternion? q = null)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity, q, isStatic: isStatic);
    private static JointDefinition Ball(uint id, uint a, uint b) => new(id, JointKind.BallSocket, a, b,
        new(Radius, 0, 0), new(-Radius, 0, 0), default, default, default, default);
    internal static PhysicsVector3 InitialFreePosition(uint id) => new(((long)id - 2) * 8 * S, 4 * S, 0);
    internal static PhysicsVector3 InitialFreeVelocity(uint id, uint seed)
    {
        // Every component is an exact multiple of 256 raw, so all four S/256
        // integrations per Tick have an independently representable integer increment.
        long jitter = ((seed >> (checked((int)id) * 3)) & 15) * 256L;
        return new(id == 2 ? -S / 256 - jitter : S / 256 + jitter, 0,
            id == 3 ? -S / 512 : S / 512);
    }
    internal static NumericLane Create(string id, uint seed)
    {
        var lane = new NumericLane(id, seed);
        if (id == "R")
        {
            lane.Free = new([
                Shape(1, RigidGeometry.Sphere(Radius), InitialFreePosition(1), S, InitialFreeVelocity(1, seed)),
                Shape(2, RigidGeometry.Box(new(Radius, Radius, Radius)), InitialFreePosition(2), 2 * S, InitialFreeVelocity(2, seed)),
                Shape(3, RigidGeometry.Capsule(Radius, Radius), InitialFreePosition(3), 3 * S, InitialFreeVelocity(3, seed))
            ], settings: new(default, 0, 0, true));
            long jitter = ((seed ^ (seed >> 16)) & 255) * 17L;
            lane.Support = new([
                Shape(11, RigidGeometry.Sphere(Radius), new(4 * S + jitter, Radius + Skin, 0)),
                Shape(12, RigidGeometry.Sphere(Radius), new(4 * S + jitter + S / 4, Radius + Skin, 0), 2 * S),
                Shape(13, RigidGeometry.Box(new(Radius, Radius, Radius)), new(-4 * S, Radius + Skin, 0))
            ], [new(PlaneId, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
                [Ball(50, 11, 12)], continuousBodies: [11, 12, 13], sleep: new(QuietTicks: 16), contactManifoldCcd: true);
            lane.Support = lane.Support!.WithStabilizationV19();
        }
        else if (id is "D16" or "J18")
        {
            long x = S / 4 + S / 128 + ((seed ^ (seed >> 16)) & 255) * 17L;
            var bodies = new List<ContactBody> {
                Shape(ActorId, RigidGeometry.Capsule(Radius, S / 4), new(0, 3 * S / 8 + Skin, 0), isStatic: true),
                Shape(1, RigidGeometry.Sphere(Radius), new(x, Radius + Skin, 0)),
                Shape(lane.QuietBoxId, RigidGeometry.Box(new(Radius, Radius, Radius)), new(6 * S, Radius + Skin, 0)),
                Shape(SensorId, RigidGeometry.Box(new(Radius, S / 2, S / 2)), new(S / 2, 3 * S / 8 + Skin, 0), isStatic: true)
            };
            if (id == "J18") bodies.Add(Shape(2, RigidGeometry.Sphere(Radius), new(x + S / 4, Radius + Skin, 0), 2 * S));
            var world = new RigidDynamicsWorld(bodies, [new(PlaneId, PhysicsVector3.UnitY, 0)],
                new(new(0, -8 * S, 0), 0, S / 2, true), id == "J18" ? [Ball(50, 1, 2)] : [],
                continuousBodies: bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id),
                sleep: new(QuietTicks: 16), collision: new([new(SensorId, 1, uint.MaxValue, true)]),
                kinematicBodies: [ActorId], contactManifoldCcd: true);
            if (id == "D16") lane.Dynamic = DynamicCapsuleControllerWorld.CreateStabilized(world, new(ActorId, Skin));
            else lane.Joint = JointCapsuleControllerWorld.CreateStabilized(world, new(ActorId, Skin));
        }
        else if (id == "Y17")
        {
            var anchor = YawAnchor(seed);
            var world = new RigidDynamicsWorld([
                Shape(ActorId, RigidGeometry.Capsule(Radius, S / 4), Oracle.YawPosition(PhysicsQuaternion.Identity, anchor), isStatic: true),
                Shape(PlaneId, RigidGeometry.Box(new(2 * S, Radius, 2 * S)), default, isStatic: true)
            ], settings: new(default, 0, 0, true));
            lane.Yaw = new(world, new(ActorId, PlaneId, anchor, Skin));
        }
        else throw new ArgumentOutOfRangeException(nameof(id));
        return lane;
    }
    internal static PhysicsVector3 YawAnchor(uint seed) => new(S / 2 + (seed & 255) * 17L, 0, -S / 3 + ((seed >> 8) & 255) * 11L);
    internal static PhysicsQuaternion YawTarget(long segment, uint seed) => (segment % 6) switch
    {
        0 => new(0, 3037000500, 0, 3037000500),
        1 or 2 => new(0, S + 3, 0, 0),
        3 => new(0, -3037000500, 0, 3037000500),
        4 => PhysicsQuaternion.Identity,
        _ => Oracle.NormalizeYaw(S / 3 + (seed & 15) * 256L, 7 * S / 8)
    };
    internal static PhysicsVector3 ControllerInput(long preStepTick)
        => new(preStepTick == 0 ? S / 32 : preStepTick % 128 < 64 ? S / 128 : -S / 128, 0, 0);
    internal void PrepareNext()
    {
        if (Dynamic is { } d && d.PendingInput is null) d.SetInput(new(ControllerInput(Tick)));
        if (Joint is { } j && j.PendingInput is null) j.SetInput(new(ControllerInput(Tick)));
        if (Yaw is { } y && y.PendingTarget is null && (y.Plan is null || y.Tick == y.Plan.Value.StartedTick + y.Plan.Value.DurationTicks))
            y.SetTarget(new(YawTarget(Tick / 64, Seed), 64));
    }
    internal NumericFrame Advance(PerformanceLog? performance)
    {
        RefusedAuthorityBefore = null; RefusedAuthorityAfter = null; RefusedAuthorityRole = null;
        PrepareNext(); var captures = new List<DynamicsCapture>(); YawBoxCarryStepResult? yawResult = null;
        if (Free is { } free && Tick < 4096)
            captures.Add(new("free", free, GuardedCall("R-free", () => free.Save(), () => free.Step(), performance), []));
        if (Support is { } support)
            captures.Add(new("support", support, GuardedCall("R-support", () => support.Save(), () => support.Step(), performance), []));
        if (Dynamic is { } d)
        {
            var result = GuardedCall(Id, () => d.Save(), () => d.Step(), performance);
            captures.Add(new(Id, d.World, result.Dynamics, result.StaticHits));
        }
        if (Joint is { } j)
        {
            var result = GuardedCall(Id, () => j.Save(), () => j.Step(), performance);
            captures.Add(new(Id, j.World, result.Dynamics, result.StaticHits));
        }
        if (Yaw is { } y) yawResult = GuardedCall(Id, () => y.Save(), () => y.Step(), performance);
        Tick++;
        if (Free is { } f && f.Tick != Math.Min(Tick, 4096) || Support is { } s && s.Tick != Tick
            || Dynamic is { } dd && dd.Tick != Tick || Joint is { } jj && jj.Tick != Tick || Yaw is { } yy && yy.Tick != Tick)
            throw new InvalidDataException("Authority Tick mismatch.");
        return new(Id, Seed, Tick, Save(), captures.ToArray(), Yaw, yawResult);
    }
    private T GuardedCall<T>(string role, Func<byte[]> save, Func<T> step, PerformanceLog? performance)
    {
        byte[] before = save();
        try { return PerformanceLog.Call(Id, Seed, Tick + 1, role, step, performance); }
        catch
        {
            RefusedAuthorityRole = role; RefusedAuthorityBefore = before; RefusedAuthorityAfter = save(); throw;
        }
    }
    internal byte[] Save() => CheckpointCodec.Encode(Id, Seed, Tick, Id switch {
        "R" => [Free!.Save(), Support!.Save()], "D16" => [Dynamic!.Save()], "J18" => [Joint!.Save()], "Y17" => [Yaw!.Save()],
        _ => throw new InvalidDataException("Unknown lane.") });
    internal static NumericLane Load(byte[] bytes)
    {
        var value = CheckpointCodec.Decode(bytes); var lane = new NumericLane(value.Lane, value.Seed) { Tick = value.Tick };
        if (!Program.Seeds.Contains(value.Seed) || !Program.Lanes.Contains(value.Lane, StringComparer.Ordinal)
            || value.Tick < 0 || value.Tick > lane.PlannedTicks) throw new InvalidDataException("Checkpoint scope.");
        if (value.Lane == "R")
        {
            if (value.Authorities.Length != 2) throw new InvalidDataException("R authority count.");
            lane.Free = RigidDynamicsWorld.Load(value.Authorities[0]); lane.Support = RigidDynamicsWorld.Load(value.Authorities[1]);
            if (lane.Free.Tick != Math.Min(value.Tick, 4096) || lane.Support.Tick != value.Tick) throw new InvalidDataException("R authority clocks.");
        }
        else
        {
            if (value.Authorities.Length != 1) throw new InvalidDataException("Authority count.");
            switch (value.Lane)
            {
                case "D16": lane.Dynamic = DynamicCapsuleControllerWorld.Load(value.Authorities[0]); break;
                case "J18": lane.Joint = JointCapsuleControllerWorld.Load(value.Authorities[0]); break;
                case "Y17": lane.Yaw = YawBoxCarryWorld.Load(value.Authorities[0]); break;
            }
            long clock = lane.Dynamic?.Tick ?? lane.Joint?.Tick ?? lane.Yaw!.Tick;
            if (clock != value.Tick) throw new InvalidDataException("Owned authority clock.");
        }
        if (!lane.Save().AsSpan().SequenceEqual(bytes)) throw new InvalidDataException("Complete checkpoint is not canonical.");
        return lane;
    }
    internal void InvalidInputMustHold()
    {
        byte[] before = Save(); string? code = null;
        try
        {
            if (Dynamic is { } d) d.SetInput(new(default, true));
            else if (Joint is { } j) j.SetInput(new(default, true));
            else if (Yaw is { } y) y.SetTarget(new(PhysicsQuaternion.Identity, 0));
            else Free!.Step(impulses: [new(uint.MaxValue, new(S, 0, 0), default)]);
        }
        catch (RigidBodyException error) { code = error.Code; }
        string expected = Id switch { "D16" => "DYNCTL_JUMP_UNSUPPORTED", "J18" => "JNTCTL_JUMP_UNSUPPORTED",
            "Y17" => "YAW_TARGET_DURATION", _ => "DYNAMICS_UNKNOWN_BODY" };
        if (code != expected || !before.AsSpan().SequenceEqual(Save())) throw new InvalidDataException("Named refusal/full atomicity: " + code);
    }
}
