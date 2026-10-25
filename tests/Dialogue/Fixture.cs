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
    internal static Fix64 F(string n)=>Fix64.Parse(n);
    internal static EntityId Id(int i)=>EntityId.Parse("00000000-0000-0000-0000-"+i.ToString("D12"));
    internal static DialogueScript Script()=>new("harbor","intro",[
        DialogueNode.Line("intro","案内人","あ👨‍👩‍👧‍👦e\u0301終","menu",[DialogueAction.Add("visits",1),DialogueAction.Emit("welcome",once:true)]),
        DialogueNode.Choice("menu","案内人","どうしますか？",[
            new("reward","薬を受け取る","gate",DialogueCondition.All(DialogueCondition.Int("coins",DialogueComparison.AtLeast,2),DialogueCondition.Not(DialogueCondition.Bool("claimed"))),actions:[DialogueAction.Set("claimed",DialogueValue.Bool(true)),DialogueAction.Emit("reward.potion",2,once:true)]),
            new("secret","合図を確認","secret",DialogueCondition.Event(new(new(GameplayEventCategory.Custom,"bell"))),hideWhenUnavailable:true),
            new("leave","別の道へ","decline")]),
        DialogueNode.Branch("gate",[new(DialogueCondition.Int("visits",DialogueComparison.AtLeast,1),"reward")],"decline"),
        DialogueNode.End("reward","案内人","薬を大切に。"),DialogueNode.End("secret","案内人","鐘が聞こえます。"),DialogueNode.End("decline","旅人","また今度。")
    ],[DialogueVariable.Bool("claimed"),DialogueVariable.Int("visits",0,0,20),DialogueVariable.Int("coins",0,0,100,external:true)]);
    internal static DialogueContext Context(long coins=2,GameplayEventBatch? events=null)=>new(new Dictionary<string,DialogueValue>{{"coins",DialogueValue.Int(coins)}},events);
    internal MutableRigidSession Physics {get;}
    internal GameplayScore Score {get;}=new("dialogue.reward");
    internal LogicWorld Logic {get;}
    internal LogicActor Actor=>Logic.Resolve("player");
    internal ItemInventory Bag {get;}
    internal GameplayEventEntity Owner(int i){var o=Physics.PhysicsQueries.Owner(Id(i));return new(o.Entity,o.Handle);}
    internal bool Current(GameplayEventEntity e)=>e.IsCurrent(Physics);
    internal DialogueSession New(DialogueScript? script=null,DialogueSettings? settings=null)=>new("harbor",script??Script(),Owner(1),Owner(2),settings);
    internal Fixture()
    {
        ForwardMaterial M(string id)=>new(id,Vector4.One,0,.5f,[255,255,255,255],new string('0',64),"dialogue fixture");
        PrimitiveSceneObject Body(int i)=>new(new(Id(i),"actor-"+i,[]),PrimitiveFactory.Sphere("actor-"+i,F("0.4")),M("actor-"+i),new(F(i.ToString()).Raw,F("1").Raw,0),isStatic:true);
        Physics=PrimitiveScene.Create([Body(1),Body(2)],settings:new(default)).Session;Logic=new LogicRecipe(Score.State).Use("reward",Score.Rule).Build();Logic.Spawn("player","Player",Score.State.Create());Bag=new("bag",new([new("potion",3)]),Owner(2),2);
    }
}
