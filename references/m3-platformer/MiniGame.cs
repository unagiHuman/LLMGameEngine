using System.Numerics;
using System.Text.Json.Nodes;
public static class MiniGameEntry {public static IMiniGame Create()=>new Platformer();}
public sealed class Platformer:GameBase
{
    private double x,y,z,vy;private int elapsed,retries;private int support=0;
    public override string Title=>"Moving Islands";
    public override string Help=>"WASD: move | Space: jump | cross to green island | R: restart";
    public override string Status=>$"Retries {retries} | Distance {z:F1}/12m";
    public override Vector3 Target=>new((float)x,(float)y,(float)z+2);
    public override Vector3 Eye=>new((float)x+4,(float)y+5,(float)z-7);
    private double Offset(int i,int t)=>i is >0 and <4?.25*Math.Sin(2*Math.PI*(t/64.0)/4):0;
    protected override void Update(int mx,int mz,bool edge,bool primary)
    {
        if(support>=0)x+=Offset(support,elapsed+1)-Offset(support,elapsed);
        elapsed++;
        if(edge&&support>=0){vy=4.8;support=-1;}
        x+=mx*3.0/64;z+=mz*3.0/64;
        double before=y;vy-=9.6/64;y+=vy/64;support=-1;
        if(vy<=0&&before>=0&&y<=0)
            for(int i=0;i<5;i++)
                if(Math.Abs(z-i*3)<=1&&Math.Abs(x-Offset(i,elapsed))<=1){y=vy=0;support=i;break;}
        if(y< -3){x=y=z=vy=0;support=0;retries++;}
        if(support==4&&z>=11&&Math.Abs(x)<=1){Won=true;Score=1;}
    }
    protected override void ResetGame(){x=y=z=vy=0;elapsed=retries=0;support=0;}
    protected override void Extra(JsonObject s){s["retries"]=retries;s["positionZ"]=z;}
    protected override void Write(BinaryWriter w){w.Write(x);w.Write(y);w.Write(z);w.Write(vy);w.Write(elapsed);w.Write(retries);w.Write(support);}
    protected override void Read(BinaryReader r){x=r.ReadDouble();y=r.ReadDouble();z=r.ReadDouble();vy=r.ReadDouble();elapsed=r.ReadInt32();retries=r.ReadInt32();support=r.ReadInt32();}
    public override IEnumerable<Shape> Shapes()
    {
        for(int i=0;i<5;i++)yield return Box((float)Offset(i,elapsed),-.15f,i*3,2,.3f,2,i==4?Green:Floor);
        yield return Ball((float)x,(float)y+.3f,(float)z,.3f,Blue);
    }
}
