using System.Numerics;
using System.Text.Json.Nodes;
public static class MiniGameEntry {public static IMiniGame Create()=>new Defense();}
public sealed class Defense:GameBase
{
    private double x,z;private int wave=1,health=3,cooldown,delay;
    private readonly List<Vector2> enemies=[];private readonly List<Vector2> bullets=[];
    public Defense(){Spawn();}
    private void Spawn(){for(int i=0;i<wave+2;i++)enemies.Add(new(0,8+i));}
    public override string Title=>"Three Wave Defense";
    public override string Help=>"WASD: move | Hold Space: fire forward | R: restart";
    public override string Status=>$"Wave {wave}/3 | Health {health}/3 | Kills {Score}/12";
    protected override void Update(int mx,int mz,bool edge,bool primary)
    {
        x=Math.Clamp(x+mx*2.0/64,-3.5,3.5);z=Math.Clamp(z+mz*2.0/64,0,15);
        if(cooldown>0)cooldown--;
        if(primary&&cooldown==0){bullets.Add(new((float)x,(float)z+.3f));cooldown=16;}
        for(int i=0;i<bullets.Count;i++)bullets[i]+=new Vector2(0,12f/64);
        for(int i=enemies.Count-1;i>=0;i--)
        {
            enemies[i]+=new Vector2(0,-1f/64);
            int hit=bullets.FindIndex(b=>Vector2.Distance(b,enemies[i])<=.4f);
            if(hit>=0){bullets.RemoveAt(hit);enemies.RemoveAt(i);Score++;continue;}
            if(Vector2.Distance(new((float)x,(float)z),enemies[i])<=.6f){enemies.RemoveAt(i);health--;if(health==0){Lost=true;break;}}
        }
        bullets.RemoveAll(b=>b.Y>18);
        if(enemies.Count==0&&!Lost)
        {
            if(wave==3){Won=Score==12;return;}
            if(++delay>=32){wave++;delay=0;Spawn();}
        }
    }
    protected override void ResetGame(){x=z=0;wave=1;health=3;cooldown=delay=0;enemies.Clear();bullets.Clear();Spawn();}
    protected override void Extra(JsonObject s){s["wave"]=wave;s["kills"]=Score;s["health"]=health;}
    protected override void Write(BinaryWriter w)
    {
        w.Write(x);w.Write(z);w.Write(wave);w.Write(health);w.Write(cooldown);w.Write(delay);
        foreach(var list in new[]{enemies,bullets}){w.Write(list.Count);foreach(var p in list){w.Write(p.X);w.Write(p.Y);}}
    }
    protected override void Read(BinaryReader r)
    {
        x=r.ReadDouble();z=r.ReadDouble();wave=r.ReadInt32();health=r.ReadInt32();cooldown=r.ReadInt32();delay=r.ReadInt32();
        foreach(var list in new[]{enemies,bullets}){list.Clear();int n=r.ReadInt32();if(n<0||n>1000)throw new Exception("SAVE_COUNT");for(int i=0;i<n;i++)list.Add(new(r.ReadSingle(),r.ReadSingle()));}
    }
    public override IEnumerable<Shape> Shapes()
    {
        yield return Box(0,-.1f,8,8,.2f,16,Floor);yield return Ball((float)x,.35f,(float)z,.35f,Blue);
        foreach(var p in enemies)yield return Box(p.X,.4f,p.Y,.55f,.8f,.55f,Red);
        foreach(var p in bullets)yield return Ball(p.X,.4f,p.Y,.1f,Gold);
    }
}
