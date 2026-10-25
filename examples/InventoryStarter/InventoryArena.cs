using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation.Authoring;

internal sealed record InventoryActions(int Selected, bool Pickup, bool Loot, bool Return, bool Move, bool Equip, bool Unequip, bool Use, bool Attack, bool Hurt);

/// <summary>The game publishes Physics/Logic/Combat/two inventories only after the complete candidate succeeds.</summary>
internal sealed class InventoryArena
{
    public static Fix64 F(string n)=>Fix64.Parse(n);
    public static PhysicsVector3 P(string x,string z="0",string y="0.9")=>new(F(x).Raw,F(y).Raw,F(z).Raw);
    public static EntityId Id(int n)=>EntityId.Parse("00000000-0000-0000-0000-"+n.ToString("D12"));
    public static readonly ItemCatalog Items=new([new("potion",3,Healing:25),new("sword",Equipment:ItemEquipmentSlot.Weapon,AttackBonus:8),new("axe",Equipment:ItemEquipmentSlot.Weapon,AttackBonus:14),new("armor",Equipment:ItemEquipmentSlot.Armor,ArmorBonus:6),new("gem",99)]);
    public static readonly PrimitiveSceneObject[] Objects=CreateObjects();
    public MutableRigidSession Physics {get;}
    public GameplayHealth Health {get;}=new("inventory.health",100);
    public LogicWorld Logic {get;}
    public LogicActor Player=>Logic.Resolve("player");
    public LogicActor Enemy=>Logic.Resolve("enemy");
    public ItemInventory Bag {get;}
    public ItemInventory Chest {get;}
    public CombatSystem Combat {get;}
    public bool Paused {get;set;}
    public string LastAction {get;private set;}="ready";
    public IReadOnlyList<GameplayEvent> Events {get;private set;}=[];
    public long AppliedHealing {get;private set;}
    public long AppliedPlayerDamage {get;private set;}
    public long AppliedEnemyDamage {get;private set;}
    public InventoryArena()
    {
        Physics=PrimitiveScene.CreateWithCollision(Objects,new([new(4,2,uint.MaxValue,true),new(5,4,uint.MaxValue)]),settings:new(default)).Session;
        Logic=new LogicRecipe(Health.State).Use("health",Health.Rule).Build();Logic.Spawn("player","Player",Health.State.Create());Player.Write(Health.Value,55L);Logic.Spawn("enemy","Enemy",Health.State.Create());
        Bag=new("player",Items,Owner(1),6);Chest=new("chest",Items,Owner(3),6);
        Bag.Execute([InventoryCommand.Add("potion",2)],Current);Chest.Execute([InventoryCommand.Add("sword",1),InventoryCommand.Add("armor",1),InventoryCommand.Add("axe",1),InventoryCommand.Add("gem",5)],Current);
        var basis=new CombatAttackDefinition("fist",CombatAttackKind.Hitbox,10,F("1"),F("0.0625"),F("0.25"));
        Combat=new([basis,InventoryEffects.ModifyAttack(basis with{Id="sword"},new(8,0)),InventoryEffects.ModifyAttack(basis with{Id="axe"},new(14,0)),basis with{Id="enemy",Damage=18}]);
    }
    public GameplayEventEntity Owner(int n){var o=Physics.PhysicsQueries.Owner(Id(n));return new(o.Entity,o.Handle);}
    private bool Current(GameplayEventEntity e)=>e.IsCurrent(Physics);
    public InventoryArena Step(InventoryActions action)
    {
        if(Paused)return this;var next=Restore(Save());next.Events=[];next.LastAction="";var facts=new List<GameplayEvent>();InventoryPlan? use=null;
        void Execute(params InventoryCommand[] commands){var plan=next.Bag.Execute(commands,next.Current);facts.AddRange(plan.Events);next.LastAction=commands[0].Kind.ToString();}
        if(action.Loot)
        {
            int slot=Enumerable.Range(0,next.Chest.Capacity).FirstOrDefault(i=>next.Chest.Slots[i] is not null,-1);if(slot<0)throw new GameException("INVENTORY_EMPTY");
            ItemInventory.Transfer(next.Chest,next.Bag,slot,1,next.Current);next.LastAction="Chest → Bag";
            facts.Add(new(GameplayEventCategory.Custom,"inventory.transfer","loot",Source:next.Owner(3),Target:next.Owner(1)));
        }
        if(action.Return){ItemInventory.Transfer(next.Bag,next.Chest,action.Selected,1,next.Current);next.LastAction="Bag → Chest";facts.Add(new(GameplayEventCategory.Custom,"inventory.transfer","return",Source:next.Owner(1),Target:next.Owner(3)));}
        if(action.Pickup)
        {
            var hits=next.Physics.PhysicsQueries.OverlapAll(RigidQueryShape.Sphere(P("-2"),F("2")),new(RigidQueryFilter.IncludingTriggers(mask:2)));
            var pickup=hits.SingleOrDefault(h=>h.Entity==Id(4));if(pickup.Entity!=Id(4))throw new GameException("INVENTORY_PICKUP_RANGE");
            Execute(InventoryCommand.Add("potion",5));next.Physics.QueueDestroy(pickup.Handle);next.LastAction="Pickup potion ×5";
        }
        if(action.Move){int dest=Enumerable.Range(0,next.Bag.Capacity).FirstOrDefault(i=>next.Bag.Slots[i] is null,-1);if(dest<0)throw new GameException("INVENTORY_FULL");Execute(InventoryCommand.Move(action.Selected,dest,1));}
        if(action.Equip)Execute(InventoryCommand.Equip(action.Selected));
        if(action.Unequip){var stack=next.Bag.Slots[action.Selected]??throw new GameException("INVENTORY_EMPTY");var slot=Items.Get(stack.Item).Equipment??throw new GameException("INVENTORY_NOT_EQUIPMENT");Execute(InventoryCommand.Unequip(slot));}
        if(action.Use){use=next.Bag.Prepare([InventoryCommand.Use(action.Selected,next.Owner(1))],next.Current);next.LastAction="Potion";facts.AddRange(use.Events);}
        var input=use is null?next.Logic.CreateInput():InventoryEffects.CreateHealingInput(use,next.Logic,next.Health,next.Physics.PhysicsQueries,[new(next.Owner(1),next.Player)]);
        var queries=next.Physics.PhysicsQueries;var commands=new List<CombatRequest>();
        if(action.Attack){string weapon=next.Bag.Equipment.FirstOrDefault(e=>e.Slot==ItemEquipmentSlot.Weapon) is { } equipment?next.Bag.Slots[equipment.InventorySlot]!.Item:"fist";commands.Add(new(weapon,queries.Owner(Id(1)),P("0.4"),PhysicsVector3.UnitX));}
        if(action.Hurt)commands.Add(new("enemy",queries.Owner(Id(2)),P("-2"),-PhysicsVector3.UnitX));
        Combatant[] actors=[new(queries.Owner(Id(1)),0,P("-2")),new(queries.Owner(Id(2)),1,P("0.4"))];
        var combat=next.Combat.Step(F("0.015625"),queries,actors,commands);facts.AddRange(combat.Events);
        long incoming=combat.Hits.Where(h=>h.Target.Entity==Id(1)).Sum(h=>InventoryEffects.ReduceDamage(h.Damage,next.Bag.Stats));long outgoing=combat.Hits.Where(h=>h.Target.Entity==Id(2)).Sum(h=>h.Damage);
        next.Logic.Step(input.With(next.Player,next.Health.DamageRequest,incoming).With(next.Enemy,next.Health.DamageRequest,outgoing));
        if(use is not null)next.Bag.Commit(use,next.Current);next.Physics.Step();next.Events=facts;
        next.AppliedHealing=next.Player.Read(next.Health.LastHealing);next.AppliedPlayerDamage=next.Player.Read(next.Health.LastDamage);next.AppliedEnemyDamage=next.Enemy.Read(next.Health.LastDamage);return next;
    }
    public byte[] Save()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write("INVLAB01"u8);w.Write(Paused);
        foreach(var bytes in new[]{Physics.Save(),Logic.Save(),Combat.Save(),Bag.Save(),Chest.Save()}){w.Write(bytes.Length);w.Write(bytes);}w.Flush();var payload=s.ToArray();return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    public static InventoryArena Restore(byte[] bytes)
    {
        if(bytes.Length<61||bytes.Length>1_048_576||!bytes.AsSpan(0,8).SequenceEqual("INVLAB01"u8)||!SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)))throw new Exception("INVENTORY_LAB_SNAPSHOT");
        using var r=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-32,false));r.ReadBytes(8);byte pause=r.ReadByte();if(pause>1)throw new Exception("INVENTORY_LAB_SNAPSHOT");var parts=new List<byte[]>();
        for(int i=0;i<5;i++){int n=r.ReadInt32();if(n<1||n>1_000_000||n>r.BaseStream.Length-r.BaseStream.Position)throw new Exception("INVENTORY_LAB_SNAPSHOT");parts.Add(r.ReadBytes(n));}if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("INVENTORY_LAB_SNAPSHOT");
        var next=new InventoryArena();next.Physics.Restore(parts[0]);next.Logic.Restore(parts[1]);next.Combat.Restore(parts[2]);next.Bag.Restore(parts[3]);next.Chest.Restore(parts[4]);next.Paused=pause==1;
        if(next.Combat.Frame.Tick!=next.Physics.Tick||next.Logic.CreateInput().Tick!=next.Physics.Tick+1||!next.Current(next.Bag.Owner)||!next.Current(next.Chest.Owner))throw new Exception("INVENTORY_LAB_CLOCKS");return next;
    }
    private static PrimitiveSceneObject[] CreateObjects()
    {
        PrimitiveSceneObject Body(int id,string name,PrimitiveAsset shape,Vector4 color,PhysicsVector3 p)=>new(new(Id(id),name,[]),shape,new(name,color,0,.5f,[255,255,255,255],new string('0',64),"InventoryLab"),p,isStatic:true);
        return [Body(1,"player",PrimitiveFactory.Capsule("player",F("0.35"),F("1.8")),new(.08f,.45f,.95f,1),P("-2")),Body(2,"enemy",PrimitiveFactory.Capsule("enemy",F("0.35"),F("1.8")),new(.9f,.12f,.08f,1),P("0.4")),Body(3,"chest",PrimitiveFactory.Box("chest",F("1.2"),F("0.7"),F("0.8")),new(.45f,.22f,.08f,1),P("-4","1.5","0.35")),Body(4,"potion-pickup",PrimitiveFactory.Sphere("potion-pickup",F("0.3")),new(.12f,.95f,.4f,1),P("-2","1.4","0.3")),Body(5,"floor",PrimitiveFactory.Plane("floor",F("12"),F("9")),new(.16f,.22f,.27f,1),default)];
    }
}
