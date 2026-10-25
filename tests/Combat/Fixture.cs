using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation;
using Engine.Simulation.Authoring;

internal sealed class Fixture
{
    internal static Fix64 F(string n) => Fix64.Parse(n);
    internal static PhysicsVector3 P(string x, string z = "0") => new(F(x).Raw, F("1").Raw, F(z).Raw);
    internal static EntityId Id(int i) => EntityId.Parse("00000000-0000-0000-0000-" + i.ToString("D12"));
    internal static CombatAttackDefinition Jab => new("jab", CombatAttackKind.Hitbox, 10, F("1"), F("0.25"), F("0.5"), Knockback: F("2"));
    internal static CombatAttackDefinition Bolt => new("bolt", CombatAttackKind.Projectile, 15, F("0.125"), F("2"), F("0.25"), F("32"), F("4"));
    internal MutableRigidSession Session { get; }
    internal GameplayHealth Health { get; } = new("combat.health");
    internal LogicWorld Logic { get; }
    internal LogicActor Enemy => Logic.Resolve("enemy");
    internal LogicActor Friend => Logic.Resolve("friend");
    internal PhysicsQueryOwner Owner(int i) => Session.PhysicsQueries.Owner(Id(i));
    internal Fixture(bool wall = false, bool trigger = false, bool friendlyBlock = false, bool targetStatic = false)
    {
        ForwardMaterial M(string n) => new(n, Vector4.One, 0, .5f, [255,255,255,255], new string('0',64), "combat fixture");
        PrimitiveSceneObject Body(int id, string name, PhysicsVector3 p, bool isStatic) => new(new(Id(id), name, []), PrimitiveFactory.Sphere(name, F("0.4")), M(name), p, isStatic: isStatic);
        var objects = new List<PrimitiveSceneObject> { Body(1, "source", P("-3"), true), Body(2, "enemy", P("1"), targetStatic), Body(3, "friend", friendlyBlock ? P("-1") : P("1", "2"), false) };
        if (wall || trigger) objects.Add(new(new(Id(4), "wall", []), PrimitiveFactory.Box("wall", F("0.25"), F("3"), F("2")), M("wall"), P("-1"), isStatic:true));
        Session = PrimitiveScene.CreateWithCollision(objects, new(trigger ? [new(4,1,uint.MaxValue,true)] : []), settings:new(default)).Session;
        Logic = new LogicRecipe(Health.State).Use("health", Health.Rule).Build(); Logic.Spawn("enemy", "Enemy", Health.State.Create()); Logic.Spawn("friend", "Friend", Health.State.Create());
    }
    internal Combatant[] Actors() => Session.Physics.Bodies.Where(b => b.State.Definition.Id <= 3).Select(b => new Combatant(Owner((int)b.State.Definition.Id), b.State.Definition.Id == 2 ? 1 : 0, b.State.Position)).ToArray();
    internal CombatRequest Request(string definition, PhysicsVector3? origin = null, PhysicsVector3? direction = null) => new(definition, Owner(1), origin ?? P("-3"), direction ?? PhysicsVector3.UnitX);
    internal CombatHealthBinding[] Bindings() => [new(Owner(2), Enemy), new(Owner(3), Friend)];
    internal void Apply(CombatFrame frame)
    {
        var bindings = Bindings(); Logic.Step(CombatEffects.CreateDamageInput(Logic, Health, frame, Session.PhysicsQueries, bindings));
        Session.Step(impulses: CombatEffects.CreateImpulses(Session, frame, bindings.Where(b => b.Actor.Read(Health.LastDamage) > 0).Select(b => b.Owner)));
    }
}
