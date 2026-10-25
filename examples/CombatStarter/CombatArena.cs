using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation.Authoring;

/// <summary>Game-owned three-domain candidate: failure in any domain leaves the accepted arena available.</summary>
internal sealed class CombatArena
{
    public static Fix64 F(string n) => Fix64.Parse(n);
    public static PhysicsVector3 P(string x, string z, string y="0.9") => new(F(x).Raw,F(y).Raw,F(z).Raw);
    public static EntityId Id(int n) => EntityId.Parse("00000000-0000-0000-0000-"+n.ToString("D12"));
    public static readonly PrimitiveSceneObject[] Objects = CreateObjects();
    public MutableRigidSession Physics { get; }
    public GameplayHealth Health { get; } = new("combat.health",80);
    public LogicWorld Logic { get; }
    public LogicActor Enemy => Logic.Resolve("enemy");
    public LogicActor Protected => Logic.Resolve("protected");
    public CombatSystem Combat { get; }
    public bool Invulnerable => Enemy.Read(Health.Invulnerable);
    public long Hp => Enemy.Read(Health.Value);
    public CombatArena()
    {
        Physics=PrimitiveScene.Create(Objects,settings:new(default)).Session;
        Logic=new LogicRecipe(Health.State).Use("health",Health.Rule).Build();Logic.Spawn("enemy","Enemy",Health.State.Create());Logic.Spawn("protected","Protected",Health.State.Create());
        Combat=new([new("bolt",CombatAttackKind.Projectile,18,F("0.15"),F("1.5"),F("0.25"),F("10"),F("1.2")),
            new("jab",CombatAttackKind.Hitbox,12,F("1.1"),F("0.18"),F("0.4"),Knockback:F("0.6"))]);
    }
    public PhysicsQueryOwner Owner(int n)=>Physics.PhysicsQueries.Owner(Id(n));
    public CombatArena Step(int source,bool fire,bool melee,bool heal)
    {
        if(Combat.Paused){Combat.Step(F("0.015625"),Physics.PhysicsQueries,Actors());return this;}
        var candidate=Restore(Save());var owner=candidate.Owner(source);var body=candidate.Physics.Physics.Bodies.Single(b=>b.State.Definition.Id==(uint)source);
        var commands=new List<CombatRequest>();
        if(fire)commands.Add(new("bolt",owner,body.State.Position+new PhysicsVector3(F("0.6").Raw,0,0),PhysicsVector3.UnitX));
        if(melee)commands.Add(new("jab",owner,body.State.Position+new PhysicsVector3(F("1.4").Raw,0,0),PhysicsVector3.UnitX));
        if(heal)candidate.Enemy.Write(candidate.Health.HealRequest,15L);
        var result=candidate.Combat.Step(F("0.015625"),candidate.Physics.PhysicsQueries,candidate.Actors(),commands);
        CombatHealthBinding[] bindings=[new(candidate.Owner(3),candidate.Enemy),new(candidate.Owner(4),candidate.Protected)];
        candidate.Logic.Step(CombatEffects.CreateDamageInput(candidate.Logic,candidate.Health,result,candidate.Physics.PhysicsQueries,bindings));
        var impulses=CombatEffects.CreateImpulses(candidate.Physics,result,bindings.Where(b=>b.Actor.Read(candidate.Health.LastDamage)>0).Select(b=>b.Owner));
        candidate.Physics.Step(impulses:impulses);return candidate;
    }
    private Combatant[] Actors()=>Physics.Physics.Bodies.Where(b=>b.State.Definition.Id<=4).Select(b=>new Combatant(Owner((int)b.State.Definition.Id),b.State.Definition.Id<=2?0:1,b.State.Position,b.State.Definition.Id>2)).ToArray();
    public byte[] Save()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write("CMBDEMO1"u8);
        foreach(var bytes in new[]{Physics.Save(),Logic.Save(),Combat.Save()}){w.Write(bytes.Length);w.Write(bytes);}w.Flush();var payload=s.ToArray();return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    public static CombatArena Restore(byte[] bytes)
    {
        if(bytes.Length<52||bytes.Length>1_048_576||!bytes.AsSpan(0,8).SequenceEqual("CMBDEMO1"u8)||!SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)))throw new Exception("COMBAT_DEMO_SNAPSHOT");
        using var r=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-32,false));r.ReadBytes(8);var parts=new List<byte[]>();
        for(int i=0;i<3;i++){int length=r.ReadInt32();if(length<1||length>1_000_000||length>r.BaseStream.Length-r.BaseStream.Position)throw new Exception("COMBAT_DEMO_SNAPSHOT");parts.Add(r.ReadBytes(length));}
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("COMBAT_DEMO_SNAPSHOT");
        var next=new CombatArena();next.Physics.Restore(parts[0]);next.Logic.Restore(parts[1]);next.Combat.Restore(parts[2]);
        if(next.Combat.Frame.Tick!=next.Physics.Tick||next.Logic.CreateInput().Tick!=next.Physics.Tick+1)throw new Exception("COMBAT_DEMO_CLOCKS");return next;
    }
    private static PrimitiveSceneObject[] CreateObjects()
    {
        PrimitiveSceneObject Body(int id,string name,PrimitiveAsset primitive,Vector4 color,PhysicsVector3 position,bool isStatic)=>new(new(Id(id),name,[]),primitive,new(name,color,0,.5f,[255,255,255,255],new string('0',64),"CombatArena"),position,mass:F("2"),isStatic:isStatic);
        return [Body(1,"source-near",PrimitiveFactory.Sphere("source-near",F("0.35")),new(.06f,.4f,.95f,1),P("-4","-1.8"),true),
            Body(2,"source-wall",PrimitiveFactory.Sphere("source-wall",F("0.35")),new(.06f,.4f,.95f,1),P("-4","1.8"),true),
            Body(3,"enemy",PrimitiveFactory.Capsule("enemy",F("0.35"),F("1.8")),new(.95f,.15f,.06f,1),P("-2.2","-1.8"),false),
            Body(4,"protected",PrimitiveFactory.Capsule("protected",F("0.35"),F("1.8")),new(.8f,.6f,.05f,1),P("3","1.8"),false),
            Body(5,"wall",PrimitiveFactory.Box("wall",F("0.25"),F("2.4"),F("2")),new(.4f,.3f,.24f,1),P("0","1.8","1.2"),true),
            Body(6,"floor",PrimitiveFactory.Plane("floor",F("15"),F("10")),new(.14f,.2f,.23f,1),default,true)];
    }
}
