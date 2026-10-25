using System.Numerics;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation.Authoring;

internal sealed class Fixture
{
    internal static Fix64 F(string n) => Fix64.Parse(n);
    internal static EntityId Id(int i) => EntityId.Parse("00000000-0000-0000-0000-" + i.ToString("D12"));
    internal static ItemCatalog Catalog() => new([new("potion", 3, Healing:25), new("sword", Equipment:ItemEquipmentSlot.Weapon, AttackBonus:8), new("axe", Equipment:ItemEquipmentSlot.Weapon, AttackBonus:14), new("armor", Equipment:ItemEquipmentSlot.Armor, ArmorBonus:6), new("gem", 99)]);
    internal MutableRigidSession Session { get; }
    internal GameplayHealth Health { get; } = new("inventory.health", 100, 70);
    internal LogicWorld Logic { get; }
    internal LogicActor Actor => Logic.Resolve("actor");
    internal GameplayEventEntity Owner(int i = 1) { var o = Session.PhysicsQueries.Owner(Id(i)); return new(o.Entity, o.Handle); }
    internal ItemInventory Bag(string name = "bag", int capacity = 6, int owner = 1) => new(name, Catalog(), Owner(owner), capacity);
    internal InventoryHealthBinding[] Bindings() => [new(Owner(1), Actor)];
    internal Fixture()
    {
        ForwardMaterial Material(string n) => new(n, Vector4.One, 0, .5f, [255,255,255,255], new string('0',64), "inventory fixture");
        PrimitiveSceneObject Body(int n, string x) => new(new(Id(n),"actor-"+n,[]),PrimitiveFactory.Sphere("actor-"+n,F("0.4")),Material("actor-"+n),new(F(x).Raw,F("1").Raw,0),isStatic:true);
        Session = PrimitiveScene.Create([Body(1,"0"),Body(2,"1.5")],settings:new(default)).Session;
        Logic = new LogicRecipe(Health.State).Use("health",Health.Rule).Build(); Logic.Spawn("actor","Actor",Health.State.Create());
    }
    internal bool Current(GameplayEventEntity e) => e.IsCurrent(Session);
}
