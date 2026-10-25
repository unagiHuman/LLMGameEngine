using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;

internal static class PhysicsFixture
{
    internal static EntityId Id(int id) => EntityId.Parse("00000000-0000-0000-0000-" + id.ToString("D12", System.Globalization.CultureInfo.InvariantCulture));
    internal static PhysicsVector3 P(int x, int y = 0, int z = 0) => new(x * Fix64.Scale, y * Fix64.Scale, z * Fix64.Scale);
    internal static ContactBody Mover(bool inside = false) => PrimitivePhysics.CreateBody(PrimitiveFactory.Sphere("mover", Fix64.Parse("0.25")), 1, Fix64.FromInt64(1), P(inside ? 0 : -2), velocity: inside ? default : P(4));
    internal static MutableRigidSession Sensor(bool inside = false)
    {
        var sensor = PrimitivePhysics.CreateBody(PrimitiveFactory.Box("sensor", Fix64.FromInt64(1), Fix64.FromInt64(2), Fix64.FromInt64(2)), 2, Fix64.FromInt64(1), default, isStatic: true);
        var physics = new RigidDynamicsWorld([Mover(inside), sensor], settings: new(default), collision: new([new(2, 1, uint.MaxValue, true)]));
        return new(physics, [new(Id(1), 1), new(Id(2), 2)]);
    }
    internal static MutableRigidSession Contact()
    {
        var body = PrimitivePhysics.CreateBody(PrimitiveFactory.Sphere("mover", Fix64.Parse("0.5")), 1, Fix64.FromInt64(1), P(0, 1), velocity: P(0, -4));
        var physics = new RigidDynamicsWorld([body], [new(2, P(0, 1), 0)], settings: new(default));
        return new(physics, [new(Id(1), 1), new(Id(2), 2)]);
    }
}
