using System.Numerics;
using System.Text.Json.Nodes;
public static class MiniGameEntry {public static IMiniGame Create()=>new Bbq();}
public sealed class Bbq:GameBase,BbqMarker
{
    private int selected=1;private readonly int[] a=new int[3],b=new int[3],side=new int[3];private readonly bool[] done=new bool[3];
    private int Burned=>Enumerable.Range(0,3).Count(i=>a[i]>=384||b[i]>=384);
    public override string Title=>"Venison Grill";
    public override string Help=>"Click left / middle / right steak to select | Space: flip | R: restart";
    public override string Status=>$"Selected {selected+1} | Sides {a[selected]/64.0:F2}s / {b[selected]/64.0:F2}s | Cooked {Score}/3";
    public override Vector3 Target=>new(0,0,0);
    public override Vector3 Eye=>new(0,5,5);
    protected override void Update(int mx,int mz,bool edge,bool primary)
    {
        selected=mx+1;if(edge&&!done[selected])side[selected]^=1;
        for(int i=0;i<3;i++)if(!done[i])
        {
            if(side[i]==0)a[i]++;else b[i]++;
            if(a[i]>=192&&a[i]<=320&&b[i]>=192&&b[i]<=320){done[i]=true;Score++;}
        }
        Lost=Burned>0;Won=!Lost&&Score==3;
    }
    protected override void ResetGame(){selected=1;Array.Clear(a);Array.Clear(b);Array.Clear(side);Array.Clear(done);}
    protected override void Extra(JsonObject s){s["cooked"]=Score;s["burned"]=Burned;s["selected"]=selected;}
    protected override void Write(BinaryWriter w){w.Write(selected);for(int i=0;i<3;i++){w.Write(a[i]);w.Write(b[i]);w.Write(side[i]);w.Write(done[i]);}}
    protected override void Read(BinaryReader r){selected=r.ReadInt32();for(int i=0;i<3;i++){a[i]=r.ReadInt32();b[i]=r.ReadInt32();side[i]=r.ReadInt32();done[i]=r.ReadBoolean();}}
    public override IEnumerable<Shape> Shapes()
    {
        yield return Box(0,-.3f,0,4,.3f,2,Floor);
        for(int i=0;i<13;i++)yield return Box(-1.8f+i*.3f,-.1f,0,.03f,.06f,2,new(.45f,.46f,.5f,1));
        for(int i=0;i<3;i++)
        {
            float heat=(side[i]==0?b[i]:a[i])/384f;
            var color=heat>=1?new Vector4(.03f,.02f,.01f,1):Vector4.Lerp(new(.8f,.12f,.16f,1),new(.2f,.08f,.025f,1),heat);
            if(selected==i)yield return Box((i-1)*1.2f,done[i]?.5f:.02f,0,1.1f,.04f,.95f,Gold);
            yield return Box((i-1)*1.2f,done[i]?.65f:.15f,0,.95f,.2f,.8f,color);
        }
    }
}

