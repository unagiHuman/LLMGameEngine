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

internal sealed record DialogueInput(bool Talk=false,bool Next=false,string? Choice=null,long? ExpectedRevision=null,bool Cancel=false,bool Pickup=false,bool ToggleBlock=false);
/// <summary>Four-domain game candidate: narrative actions and reward/door effects publish together.</summary>
internal sealed class DialogueArena
{
    public static Fix64 F(string n)=>Fix64.Parse(n);
    public static PhysicsVector3 P(string x,string z="0",string y="0.9")=>new(F(x).Raw,F(y).Raw,F(z).Raw);
    public static EntityId Id(int n)=>EntityId.Parse("00000000-0000-0000-0000-"+n.ToString("D12"));
    public static readonly DialogueScript Story=new("harbor","intro",[
        DialogueNode.Line("intro","灯台守 ミナ","旅人さん、灯台の扉を開けるには結晶が必要です。\n近くに落ちた青い結晶を探してもらえますか？","menu",[DialogueAction.Add("visits",1)]),
        DialogueNode.Choice("menu","灯台守 ミナ","どの道を選びますか？",[
            new("deliver","結晶を渡して、薬を受け取る","route",DialogueCondition.All(DialogueCondition.Int("gems",DialogueComparison.AtLeast,1),DialogueCondition.Not(DialogueCondition.Bool("rewarded"))),actions:[DialogueAction.Set("rewarded",DialogueValue.Bool(true)),DialogueAction.Add("trust",2),DialogueAction.Emit("quest.deliver",2,once:true)]),
            new("hint","灯台までの道を聞く","hint"),new("leave","今日は見送る","leave"),
            new("secret","信頼の道を選ぶ","secret",DialogueCondition.Int("trust",DialogueComparison.AtLeast,2),hideWhenUnavailable:true)]),
        DialogueNode.Line("hint","灯台守 ミナ","道は丘の上へ続いています。\n結晶を見つけたら L で拾ってください。","menu"),
        DialogueNode.Branch("route",[new(DialogueCondition.Int("trust",DialogueComparison.AtLeast,2),"thanks")],"leave"),
        DialogueNode.Line("thanks","灯台守 ミナ","ありがとう！ 約束の薬を2つ、受け取ってください。\n信頼の道からなら、灯台の扉を開けられます。","finish"),
        DialogueNode.End("finish","灯台守 ミナ","またいつでも話しかけてください。"),
        DialogueNode.End("leave","旅人","また今度、訪ねます。"),
        DialogueNode.End("secret","灯台守 ミナ","信頼の証として、灯台の扉を開きましょう。",[DialogueAction.Emit("gate.open",once:true)])
    ],[DialogueVariable.Bool("rewarded"),DialogueVariable.Int("trust",0,0,100),DialogueVariable.Int("visits",0,0,10000),DialogueVariable.Int("gems",0,0,999,external:true)]);
    public static readonly PrimitiveSceneObject[] Objects=CreateObjects();
    public MutableRigidSession Physics {get;}
    public DialogueSession Dialogue {get;}
    public ItemInventory Bag {get;}
    public GameplayScore Gifts {get;}=new("dialogue.gifts");
    public GameplayScore Gates {get;}=new("dialogue.gates");
    public LogicWorld Logic {get;}
    public LogicActor Stats=>Logic.Resolve("stats");
    public bool BlockRewards {get;private set;}
    public IReadOnlyList<GameplayEvent> Events {get;private set;}=[];
    public DialogueArena()
    {
        Physics=PrimitiveScene.CreateWithCollision(Objects,new([new(3,2,uint.MaxValue,true),new(4,4,uint.MaxValue)]),settings:new(default)).Session;
        Dialogue=new("harbor",Story,Owner(1),Owner(2),new(24));Bag=new("traveler",new([new("gem",99),new("potion",3,Healing:25)]),Owner(2),4);
        Logic=new LogicRecipe(Gifts.State,Gates.State).Use("gifts",Gifts.Rule).Use("gates",Gates.Rule).Build();Logic.Spawn("stats","Story state",Gifts.State.Create(),Gates.State.Create());
    }
    public GameplayEventEntity Owner(int i){var o=Physics.PhysicsQueries.Owner(Id(i));return new(o.Entity,o.Handle);}
    public DialogueContext Context()=>new(new Dictionary<string,DialogueValue>{{"gems",DialogueValue.Int(Bag.Slots.Where(s=>s?.Item=="gem").Sum(s=>s!.Count))}});
    public DialogueView View()=>Dialogue.View(Context());
    private bool Current(GameplayEventEntity e)=>e.IsCurrent(Physics);
    public DialogueArena Step(DialogueInput input)
    {
        if(Dialogue.Paused)return this;var next=Restore(Save());var facts=new List<GameplayEvent>();
        if(input.ToggleBlock)next.BlockRewards=!next.BlockRewards;
        if(input.Pickup)
        {
            var hit=next.Physics.PhysicsQueries.OverlapAll(RigidQueryShape.Sphere(P("1"),F("2")),new(RigidQueryFilter.IncludingTriggers(mask:2))).SingleOrDefault(h=>h.Entity==Id(3));if(hit.Entity!=Id(3))throw new GameException("DIALOGUE_PICKUP_RANGE");
            next.Bag.Execute([InventoryCommand.Add("gem",1)],next.Current);next.Physics.QueueDestroy(hit.Handle);facts.Add(new(GameplayEventCategory.Custom,"game.pickup","gem"));
        }
        DialogueResult? result=null;
        if(input.Talk)result=next.Dialogue.Start(next.Context(),next.Current);
        else if(input.Cancel)result=next.Dialogue.Cancel();
        else if(input.Next)result=next.Dialogue.Next(next.Context(),next.Current);
        else if(input.Choice is { } choice)
        {
            if(input.ExpectedRevision!=next.Dialogue.Revision)throw new GameException("DIALOGUE_STALE_CHOICE");
            var handle=next.View().Choices.SingleOrDefault(c=>c.Handle.Id==choice)?.Handle??throw new GameException("DIALOGUE_STALE_CHOICE");result=next.Dialogue.Choose(handle,next.Context(),next.Current);
        }
        if(result is not null)facts.AddRange(result.Events);
        foreach(var fact in facts.Where(e=>e.Name=="dialogue.signal"&&e.Phase=="quest.deliver"))
        {
            if(next.BlockRewards)throw new GameException("DIALOGUE_REWARD_BLOCKED");int slot=Enumerable.Range(0,next.Bag.Capacity).FirstOrDefault(i=>next.Bag.Slots[i]?.Item=="gem",-1);if(slot<0)throw new GameException("INVENTORY_EMPTY");
            next.Bag.Execute([InventoryCommand.Remove(slot,1),InventoryCommand.Add("potion",checked((int)fact.ValueRaw))],next.Current);
        }
        var batch=new GameplayEventBatch(next.Physics.Tick+1,"harbor",facts.Select(e=>e with{SourceTick=next.Physics.Tick+1}));
        var bindings=new LogicEventBindings(next.Logic,"harbor").BindSum(new(GameplayEventCategory.Custom,"dialogue.signal","quest.deliver"),next.Stats,next.Gifts.AddRequest).BindCount(new(GameplayEventCategory.Custom,"dialogue.signal","gate.open"),next.Stats,next.Gates.AddRequest);
        next.Logic.Step(bindings.CreateInput(batch));if(next.Stats.Read(next.Gates.Applied)>0&&next.Physics.TryGetHandle(Id(5),out var door))next.Physics.QueueDestroy(door);
        next.Physics.Step();next.Dialogue.Step(F("0.1"));next.Events=facts;return next;
    }
    public byte[] Save()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);w.Write("DLGLAB01"u8);w.Write(BlockRewards);foreach(var bytes in new[]{Physics.Save(),Logic.Save(),Bag.Save(),Dialogue.Save()}){w.Write(bytes.Length);w.Write(bytes);}w.Flush();byte[] payload=s.ToArray();return [..payload,..SHA256.HashData(payload)];
    }
    public static DialogueArena Restore(byte[] bytes)
    {
        if(bytes.Length<57||bytes.Length>1_048_576||!bytes.AsSpan(0,8).SequenceEqual("DLGLAB01"u8)||!SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).AsSpan().SequenceEqual(bytes.AsSpan(bytes.Length-32)))throw new Exception("DIALOGUE_LAB_SNAPSHOT");
        using var r=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-32,false));r.ReadBytes(8);byte block=r.ReadByte();if(block>1)throw new Exception("DIALOGUE_LAB_SNAPSHOT");var parts=new List<byte[]>();for(int i=0;i<4;i++){int n=r.ReadInt32();if(n<1||n>1_000_000||n>r.BaseStream.Length-r.BaseStream.Position)throw new Exception("DIALOGUE_LAB_SNAPSHOT");parts.Add(r.ReadBytes(n));}if(r.BaseStream.Position!=r.BaseStream.Length)throw new Exception("DIALOGUE_LAB_SNAPSHOT");
        var next=new DialogueArena();next.Physics.Restore(parts[0]);next.Logic.Restore(parts[1]);next.Bag.Restore(parts[2]);next.Dialogue.Restore(parts[3]);next.BlockRewards=block!=0;
        if(next.Logic.CreateInput().Tick!=next.Physics.Tick+1||!next.Current(next.Dialogue.Speaker)||!next.Current(next.Dialogue.Listener)||!next.Current(next.Bag.Owner))throw new Exception("DIALOGUE_LAB_CLOCKS");return next;
    }
    private static PrimitiveSceneObject[] CreateObjects()
    {
        PrimitiveSceneObject Body(int id,string name,PrimitiveAsset shape,Vector4 color,PhysicsVector3 p)=>new(new(Id(id),name,[]),shape,new(name,color,0,.5f,[255,255,255,255],new string('0',64),"DialogueLab"),p,isStatic:true);
        return [Body(1,"guide",PrimitiveFactory.Capsule("guide",F("0.35"),F("1.8")),new(.95f,.58f,.08f,1),P("-1")),Body(2,"traveler",PrimitiveFactory.Capsule("traveler",F("0.35"),F("1.8")),new(.1f,.5f,.9f,1),P("1")),Body(3,"gem",PrimitiveFactory.Sphere("gem",F("0.25")),new(.12f,.9f,.95f,1),P("1","1.3","0.25")),Body(4,"floor",PrimitiveFactory.Plane("floor",F("12"),F("9")),new(.16f,.23f,.27f,1),default),Body(5,"gate",PrimitiveFactory.Box("gate",F("0.25"),F("1.8"),F("1.5")),new(.4f,.2f,.1f,1),P("3"))];
    }
}
