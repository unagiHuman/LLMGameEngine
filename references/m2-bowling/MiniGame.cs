using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Rendering;
using Engine.Gameplay.Scene;
public static class MiniGameEntry {public static IMiniGame Create()=>new Bowling();}
public sealed class Bowling:GameBase
{
    private RigidDynamicsWorld world=null!;private int throws,age;private double aim;private bool flight,ended;
    private readonly bool[] down=new bool[10];
    private static PhysicsVector3 P(double x,double y,double z)=>new((long)Math.Round(x*Fix64.Scale),(long)Math.Round(y*Fix64.Scale),(long)Math.Round(z*Fix64.Scale));
    private static Fix64 F(string x)=>Fix64.Parse(x);
    public Bowling(){ResetGame();}
    private void NewBall(bool launch)
    {
        var bodies=new List<ContactBody>();
        bodies.Add(PrimitivePhysics.CreateBody(PrimitiveFactory.Sphere("ball",F("0.25")),1,Fix64.FromInt64(1),P(0,.25,0),PhysicsQuaternion.Identity,false,launch?P(8*Math.Sin(aim),0,8*Math.Cos(aim)):default));
        var old=world?.Bodies.ToDictionary(b=>b.State.Definition.Id);
        int index=0;for(int row=0;row<4;row++)for(int col=0;col<=row;col++,index++)
        {
            uint id=(uint)index+2;if(down[index])continue;
            var position=old!=null&&old.TryGetValue(id,out var body)?body.State.Position:P((col-row*.5)*.55,.4,4+row*.55);
            var orientation=old!=null&&old.TryGetValue(id,out body)?body.State.Orientation:PhysicsQuaternion.Identity;
            bodies.Add(PrimitivePhysics.CreateBody(PrimitiveFactory.Box("pin"+index,F("0.26"),F("0.8"),F("0.26")),id,Fix64.FromInt64(4),position,orientation));
        }
        world=new(bodies,[new(100,PhysicsVector3.UnitY,0)],settings:new(P(0,-9.6,0),FrictionRaw:F("0.01").Raw),sleep:new(QuietTicks:16));
    }
    public override string Title=>"Two Throw Bowling";
    public override string Help=>"A/D: aim | Space: throw | R: reset | two throws per game";
    public override string Status=>$"Pins {Score}/10 | Throws {throws}/2 | Aim {aim*180/Math.PI:F0} degrees";
    protected override void Update(int mx,int mz,bool edge,bool primary)
    {
        if(!flight&&!ended){aim=Math.Clamp(aim+mx*.005,-.35,.35);if(edge){throws++;age=0;flight=true;NewBall(true);}}
        if(!flight)return;
        world.Step();age++;
        bool swept=false;
        foreach(var b in world.Bodies.Where(b=>b.State.Definition.Id>=2&&b.State.Definition.Id<=11))
        {
            int i=(int)b.State.Definition.Id-2;
            if(!down[i]&&(b.State.Orientation.Rotate(P(0,1,0)).YRaw<Fix64.Scale*.7||b.State.Position.YRaw<Fix64.Scale*.26)){down[i]=true;Score++;swept=true;}
        }
        // A lane sweeper clears counted fallen pins; surviving rigid bodies retain their poses and velocities.
        if(swept)world=new(world.Bodies.Where(b=>b.State.Definition.Id==1||!down[(int)b.State.Definition.Id-2]),world.Planes,world.Settings,sleep:new(QuietTicks:16));
        if(age>=256){flight=false;if(throws==2){ended=true;Won=Score>0;Lost=!Won;}else NewBall(false);}
    }
    protected override void ResetGame(){world=null!;throws=age=0;aim=0;flight=ended=false;Array.Clear(down);NewBall(false);}
    protected override void Extra(JsonObject s){s["throws"]=throws;s["pinsDown"]=Score;s["ended"]=ended;}
    protected override void Write(BinaryWriter w){w.Write(throws);w.Write(age);w.Write(aim);w.Write(flight);w.Write(ended);foreach(bool b in down)w.Write(b);byte[] bytes=world.Save();w.Write(bytes.Length);w.Write(bytes);}
    protected override void Read(BinaryReader r){throws=r.ReadInt32();age=r.ReadInt32();aim=r.ReadDouble();flight=r.ReadBoolean();ended=r.ReadBoolean();for(int i=0;i<10;i++)down[i]=r.ReadBoolean();int n=r.ReadInt32();if(n<1||n>1048576)throw new Exception("SAVE_SIZE");byte[] bytes=r.ReadBytes(n);NewBall(false);world.Restore(bytes);}
    public override IEnumerable<Shape> Shapes()
    {
        yield return Box(0,-.1f,6,4,.2f,14,Floor);
        foreach(var b in world.Bodies)
        {
            var s=b.State;bool ball=s.Definition.Id==1;var q=s.Orientation;
            yield return new(new((float)(s.Position.XRaw/(double)Fix64.Scale),(float)(s.Position.YRaw/(double)Fix64.Scale),(float)(s.Position.ZRaw/(double)Fix64.Scale)),ball?new(.5f):new(.26f,.8f,.26f),ball?Blue:Gold,ball,new((float)(q.XRaw/(double)Fix64.Scale),(float)(q.YRaw/(double)Fix64.Scale),(float)(q.ZRaw/(double)Fix64.Scale),(float)(q.WRaw/(double)Fix64.Scale)));
        }
    }
}




