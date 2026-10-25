using System.Numerics;
using System.Text.Json.Nodes;
public static class MiniGameEntry {public static IMiniGame Create()=>new Collect();}
public sealed class Collect:GameBase
{
    private double x,z;private int elapsed;private readonly bool[] coins=new bool[10];
    public override string Title=>"Coin Trail";
    public override string Help=>"WASD: move | collect 10 gold coins within 30s | R: restart";
    public override string Status=>$"Coins {Score}/10 | Time {Math.Max(0,30-elapsed/64.0):F1}s";
    public override Vector3 Target=>new((float)x,0,0);
    public override Vector3 Eye=>new((float)x+3,7,-8);
    protected override void Update(int mx,int mz,bool edge,bool primary)
    {
        x=Math.Clamp(x+mx*2.0/64,-2,12);z=Math.Clamp(z+mz*2.0/64,-2,2);elapsed++;
        for(int i=0;i<10;i++)if(!coins[i]&&(x-i-1)*(x-i-1)+z*z<=.16){coins[i]=true;Score++;}
        Won=Score==10;Lost=!Won&&elapsed>=1920;
    }
    protected override void ResetGame(){x=z=0;elapsed=0;Array.Clear(coins);}
    protected override void Extra(JsonObject s){s["collected"]=Score;s["remainingSeconds"]=Math.Max(0,30-elapsed/64.0);}
    protected override void Write(BinaryWriter w){w.Write(x);w.Write(z);w.Write(elapsed);foreach(bool c in coins)w.Write(c);}
    protected override void Read(BinaryReader r){x=r.ReadDouble();z=r.ReadDouble();elapsed=r.ReadInt32();for(int i=0;i<10;i++)coins[i]=r.ReadBoolean();}
    public override IEnumerable<Shape> Shapes()
    {
        yield return Box(5,-.1f,0,14,.2f,4,Floor);
        for(int i=0;i<10;i++)if(!coins[i])yield return Ball(i+1,.35f,0,.16f,Gold);
        yield return Ball((float)x,.35f,(float)z,.35f,Blue);
    }
}
