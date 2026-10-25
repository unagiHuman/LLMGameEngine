using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation.Authoring;

/// <summary>Game-owned atomic candidate across director, real bodies, event-driven stats and lifetime timers.</summary>
internal sealed class WaveArena
{
    public static Fix64 F(string n)=>Fix64.Parse(n);
    public static PhysicsVector3 P(string x,string z,string y="0.35")=>new(F(x).Raw,F(y).Raw,F(z).Raw);
    public static EntityId Id(int n)=>EntityId.Parse("00000000-0000-0000-0000-"+n.ToString("D12"));
    public static readonly PrimitiveSceneObject[] Objects=CreateObjects();
    public static readonly PrimitiveAsset Small=PrimitiveFactory.Sphere("enemy-small",F("0.35")),Heavy=PrimitiveFactory.Box("enemy-heavy",F("0.7"),F("0.7"),F("0.7"));
    public MutableRigidSession Physics { get; }
    public SpawnDirector Director { get; }
    public GameplayScore Spawned { get; }=new("wave.spawned");
    public GameplayScore Completed { get; }=new("wave.completed");
    public LogicWorld Logic { get; }
    public LogicActor Stats=>Logic.Resolve("stats");
    public bool GateOpen {get;private set;}
    public bool BlockPlacement {get;private set;}
    public bool AutoDespawn {get;private set;}=true;
    public int PlacementRejected {get;private set;}
    public int Despawned {get;private set;}
    public int ColliderReuses=>uses.Values.Sum()-uses.Count;
    private readonly Dictionary<long,long> born=[];
    private readonly Dictionary<uint,int> uses=[];
    public WaveArena()
    {
        Physics=PrimitiveScene.CreateWithCollision(Objects,new([new(2,2,uint.MaxValue)]),settings:new(default)).Session;
        var gate=new GameplayEventCondition(new(GameplayEventCategory.Custom,"gate.open","active"));var heavy=new GameplayEventCondition(new(GameplayEventCategory.Custom,"heavy.allow","active"));
        Director=new("wave-lab",[
            new("arrival",[new("small",5,F("0.1"),SpawnRegion.Box(P("-5","-2.5"),P("-1","2.5")))],F("0.1")),
            new("reinforce",[new("small",4,F("0.1"),SpawnRegion.Points([P("1.5","-1.8"),P("3","-1.8"),P("4.5","-1.8"),P("1.5","1.8"),P("3","1.8"),P("4.5","1.8")])),
                new("heavy",2,F("0.2"),SpawnRegion.Box(P("1","-2.5"),P("5","2.5")),Condition:heavy)],F("0.1"),condition:gate),
            new("finale",[new("small",4,F("0.1"),SpawnRegion.Points([P("-3","3"),P("-1","3"),P("1","3"),P("3","3")]))],condition:new(new(GameplayEventCategory.Custom,"score.ready","active")))
        ],seed:66,limits:new(Alive:4,Pending:4,NewPerStep:2,PlacementAttempts:4));
        Logic=new LogicRecipe(Spawned.State,Completed.State).Use("spawned",Spawned.Rule).Use("completed",Completed.Rule).Build();Logic.Spawn("stats","Wave stats",Spawned.State.Create(),Completed.State.Create());
    }
    public WaveArena Step(bool openGate,bool toggleBlock,bool toggleAuto,bool clearOldest,bool clearAll)
    {
        var next=Restore(Save());if(openGate)next.GateOpen=true;if(toggleBlock)next.BlockPlacement=!next.BlockPlacement;if(toggleAuto)next.AutoDespawn=!next.AutoDespawn;
        if(next.Director.Paused){next.Director.Step(F("0.1"),e=>e.IsCurrent(next.Physics));return next;}
        var facts=new List<GameplayEvent>();if(next.GateOpen){facts.Add(new(GameplayEventCategory.Custom,"gate.open","active"));facts.Add(new(GameplayEventCategory.Custom,"heavy.allow","active"));}
        if(next.Stats.Read(next.Completed.Value)>=2)facts.Add(new(GameplayEventCategory.Custom,"score.ready","active"));
        next.Director.Step(F("0.1"),e=>e.IsCurrent(next.Physics),new(next.Physics.Tick+1,"wave-lab",facts),probe=>
        {
            bool free=!next.BlockPlacement&&SpawnPhysics.IsSphereFree(next.Physics.PhysicsQueries,probe,Radius(probe.Candidate),Radius,RigidQueryFilter.Solid(mask:1));
            if(!free)next.PlacementRejected++;return free;
        });
        var used=next.Physics.PhysicsBindings.Select(b=>b.ColliderId).ToHashSet();var allocated=new Dictionary<long,uint>();
        SpawnPhysics.QueuePending(next.Physics,next.Director,request=>
        {
            uint collider=Enumerable.Range(3,4).Select(n=>(uint)n).First(n=>!used.Contains(n));used.Add(collider);allocated.Add(request.Ticket,collider);
            var asset=request.Archetype=="heavy"?Heavy:Small;return new(new(request.Entity,request.Archetype+"-"+request.Ticket,[]),new(PrimitivePhysics.CreateBody(asset,collider,F("1"),request.Position),Filter:new(collider,1,uint.MaxValue)));
        });
        var current=next.Director.Live.Where(l=>l.Entity.IsCurrent(next.Physics)).OrderBy(l=>l.Request.Ticket).ToArray();var remove=current.Where((l,i)=>clearAll||clearOldest&&i==0||next.AutoDespawn&&next.Physics.Tick-next.born[l.Request.Ticket]>=18).ToArray();
        next.Physics.QueueDestroyBodies(remove.Select(l=>l.Entity.Lifetime!.Value));next.Physics.Step();SpawnPhysics.Acknowledge(next.Physics,next.Director);
        foreach(var pair in allocated){next.born.Add(pair.Key,next.Physics.Tick);next.uses[pair.Value]=next.uses.GetValueOrDefault(pair.Value)+1;}
        foreach(var lease in remove){next.born.Remove(lease.Request.Ticket);next.Despawned++;}
        var bindings=new LogicEventBindings(next.Logic,"wave-lab").BindCount(new(GameplayEventCategory.Custom,"spawn.accepted"),next.Stats,next.Spawned.AddRequest).BindCount(new(GameplayEventCategory.Custom,"wave.completed"),next.Stats,next.Completed.AddRequest);
        next.Logic.Step(bindings.CreateInput(next.Director.Frame.ToEvents("wave-lab")));return next;
    }
    public static Fix64 Radius(SpawnRequest request)=>request.Archetype=="heavy"?F("0.625"):F("0.35");
    public byte[] Save()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write("WAVELAB1"u8);foreach(var bytes in new[]{Physics.Save(),Logic.Save(),Director.Save()}){w.Write(bytes.Length);w.Write(bytes);}
        w.Write(GateOpen);w.Write(BlockPlacement);w.Write(AutoDespawn);w.Write(PlacementRejected);w.Write(Despawned);w.Write(born.Count);foreach(var p in born.OrderBy(p=>p.Key)){w.Write(p.Key);w.Write(p.Value);}w.Write(uses.Count);foreach(var p in uses.OrderBy(p=>p.Key)){w.Write(p.Key);w.Write(p.Value);}w.Flush();var payload=s.ToArray();return payload.Concat(SHA256.HashData(payload)).ToArray();
    }
    public static WaveArena Restore(byte[] bytes)
    {
        if(bytes.Length<52||bytes.Length>1_048_576||!bytes.AsSpan(0,8).SequenceEqual("WAVELAB1"u8)||!SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)))throw new Exception("WAVE_LAB_SNAPSHOT");
        using var r=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-32,false));r.ReadBytes(8);var parts=new List<byte[]>();
        for(int i=0;i<3;i++){int n=r.ReadInt32();if(n<1||n>1_000_000||n>r.BaseStream.Length-r.BaseStream.Position)throw new Exception("WAVE_LAB_SNAPSHOT");parts.Add(r.ReadBytes(n));}
        var next=new WaveArena();next.Physics.Restore(parts[0]);next.Logic.Restore(parts[1]);next.Director.Restore(parts[2]);next.GateOpen=Boolean();next.BlockPlacement=Boolean();next.AutoDespawn=Boolean();next.PlacementRejected=r.ReadInt32();next.Despawned=r.ReadInt32();int count=r.ReadInt32();
        if(count<0||count>4||next.PlacementRejected<0||next.Despawned<0)throw new Exception("WAVE_LAB_SNAPSHOT");
        for(int i=0;i<count;i++){long ticket=r.ReadInt64(),time=r.ReadInt64();if(ticket<1||time<1||time>next.Physics.Tick||!next.born.TryAdd(ticket,time))throw new Exception("WAVE_LAB_SNAPSHOT");}
        count=r.ReadInt32();if(count<0||count>4)throw new Exception("WAVE_LAB_SNAPSHOT");for(int i=0;i<count;i++){uint collider=r.ReadUInt32();int use=r.ReadInt32();if(collider<3||collider>6||use<1||!next.uses.TryAdd(collider,use))throw new Exception("WAVE_LAB_SNAPSHOT");}
        var alive=next.Director.Live.Where(l=>l.Entity.IsCurrent(next.Physics)).ToArray();
        if(r.BaseStream.Position!=r.BaseStream.Length||next.Director.Frame.Tick!=next.Physics.Tick||next.Logic.CreateInput().Tick!=next.Physics.Tick+1||next.Stats.Read(next.Spawned.Value)!=next.Director.Frame.Accepted||next.Stats.Read(next.Completed.Value)!=next.Director.Frame.Wave
            ||next.born.Count!=alive.Length||alive.Any(l=>!next.born.ContainsKey(l.Request.Ticket)))throw new Exception("WAVE_LAB_CLOCKS");return next;
        bool Boolean()=>r.ReadByte()switch{0=>false,1=>true,_=>throw new Exception("WAVE_LAB_SNAPSHOT")};
    }
    private static PrimitiveSceneObject[] CreateObjects()
    {
        PrimitiveSceneObject Item(int id,string name,PrimitiveAsset asset,Vector4 color,PhysicsVector3 position)=>new(new(Id(id),name,[]),asset,new(name,color,0,.5f,[255,255,255,255],new string('0',64),"WaveArena"),position,isStatic:true);
        return [Item(1,"obstacle",PrimitiveFactory.Box("obstacle",F("1.2"),F("1.2"),F("1.2")),new(.5f,.25f,.12f,1),P("-3","0","0.6")),Item(2,"floor",PrimitiveFactory.Plane("floor",F("14"),F("10")),new(.15f,.2f,.23f,1),default)];
    }
}
