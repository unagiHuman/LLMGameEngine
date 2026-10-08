using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class Fixtures
{
    internal const long S = Fix64.Scale, R = S / 8, Skin = S / 4096;
    internal const uint Actor = 100, Plane = 300, Sensor = 400;
    internal static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position, long mass = S,
        PhysicsVector3 velocity = default, PhysicsVector3 momentum = default, bool stat = false)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity, angularMomentum: momentum, isStatic: stat);
    internal static ContactBody Box(uint id, PhysicsVector3 position, PhysicsVector3 velocity = default)
        => Shape(id, RigidGeometry.Box(new(R, R, R)), position, velocity: velocity);
    internal static JointDefinition Ball => new(50, JointKind.BallSocket, 1, 2,
        new(R, 0, 0), new(-R, 0, 0), default, default, default, default);
    internal static PhysicsVector3 Input(long beforeTick)
        => new(beforeTick == 0 ? S / 32 : beforeTick % 128 < 64 ? S / 128 : -S / 128, 0, 0);

    // Values independently authored from the fixed D16/J18 declared fixture.
    // This probe neither links nor invokes the G5 Probe assembly.
    internal static RigidDynamicsWorld ControllerWorld(string lane, uint seed)
    {
        if (lane is not ("D" or "J") || !Program.Seeds.Contains(seed)) throw new ArgumentException("Fixture scope.");
        long x = S / 4 + S / 128 + ((seed ^ (seed >> 16)) & 255) * 17L;
        var bodies = new List<ContactBody> {
            Shape(Actor, RigidGeometry.Capsule(R, S / 4), new(0, 3 * S / 8 + Skin, 0), stat: true),
            Shape(1, RigidGeometry.Sphere(R), new(x, R + Skin, 0)),
            Box(lane == "D" ? 2u : 3u, new(6 * S, R + Skin, 0)),
            Shape(Sensor, RigidGeometry.Box(new(R, S / 2, S / 2)), new(S / 2, 3 * S / 8 + Skin, 0), stat: true)
        };
        if (lane == "J") bodies.Add(Shape(2, RigidGeometry.Sphere(R), new(x + S / 4, R + Skin, 0), 2 * S));
        return new(bodies, [new(Plane, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
            lane == "J" ? [Ball] : [], continuousBodies: bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id),
            sleep: new(QuietTicks: 16), collision: new([new(Sensor, 1, uint.MaxValue, true)]),
            kinematicBodies: [Actor], contactManifoldCcd: true);
    }
    internal static RigidDynamicsWorld Isolated(ContactBody body, bool actor = false)
    {
        ContactBody[] bodies = actor ? [body, Shape(Actor, RigidGeometry.Capsule(R, S / 4), new(-4 * S, 3 * S / 8 + Skin, 0), stat: true)] : [body];
        return new(bodies, [new(Plane, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
            continuousBodies: [body.State.Definition.Id], sleep: new(QuietTicks: 16),
            kinematicBodies: actor ? [Actor] : [], contactManifoldCcd: true);
    }
}

internal sealed class Lane
{
    internal string Id { get; }
    internal uint Seed { get; }
    internal DynamicCapsuleControllerWorld? D { get; }
    internal JointCapsuleControllerWorld? J { get; }
    internal long Tick => D?.Tick ?? J!.Tick;
    internal bool Pending => D?.PendingInput is not null || J?.PendingInput is not null;
    internal RigidDynamicsWorld World => D?.World ?? J!.World;
    internal Lane(string id, uint seed, bool stabilized = true)
    {
        Id = id; Seed = seed; var world = Fixtures.ControllerWorld(id, seed);
        if (id == "D") D = stabilized ? DynamicCapsuleControllerWorld.CreateStabilized(world, new(Fixtures.Actor, Fixtures.Skin)) : new(world, new(Fixtures.Actor, Fixtures.Skin));
        else J = stabilized ? JointCapsuleControllerWorld.CreateStabilized(world, new(Fixtures.Actor, Fixtures.Skin)) : new(world, new(Fixtures.Actor, Fixtures.Skin));
    }
    private Lane(string id, uint seed, byte[] snapshot)
    {
        Id = id; Seed = seed;
        if (id == "D") D = DynamicCapsuleControllerWorld.Load(snapshot);
        else if (id == "J") J = JointCapsuleControllerWorld.Load(snapshot);
        else throw new InvalidDataException("Unknown saved lane.");
        if (!World.StabilizationV19Enabled || !Program.Seeds.Contains(seed)) throw new InvalidDataException("Saved mode/seed.");
    }
    internal static Lane Load(string id, uint seed, byte[] snapshot) => new(id, seed, snapshot);
    internal void Prepare()
    {
        if (Pending) return;
        SetInput(new(Fixtures.Input(Tick)));
    }
    internal void SetInput(CapsuleControllerInput input) { if (D is not null) D.SetInput(input); else J!.SetInput(input); }
    internal byte[] Save() => D?.Save() ?? J!.Save();
    internal (DynamicsStepResult Dynamics, RigidQueryHit[] Hits) Step(string directory)
    {
        Prepare();
        if (D is not null) { var r = Program.HeldStep(directory, D.Save, D.Step); return (r.Dynamics, r.StaticHits); }
        var joint = J ?? throw new InvalidOperationException("Missing Joint lane."); var j = Program.HeldStep(directory, joint.Save, joint.Step); return (j.Dynamics, j.StaticHits);
    }
}
