namespace Samples.LanternTrail;

public sealed class RiverFood
{
    public int Id,Age;
    public RiverPoint Position,Previous;
    public bool Active;
}
public sealed class RiverDisturbance
{
    public int Id,Age,Strength,Kind;
    public RiverPoint Position;
}

// Author-tuned habitat, not a fluid solver. All consumers use these same mm/Tick currents.
public sealed class RiverHabitat
{
    public RiverRock[] Rocks {get;}
    public uint InitialSeed {get;}
    public int[] FoodLanes {get;}
    public RiverFood[] Food {get;}=Enumerable.Range(0,8).Select(_=>new RiverFood()).ToArray();
    public RiverDisturbance[] Disturbances {get;}=Enumerable.Range(0,6).Select(_=>new RiverDisturbance()).ToArray();
    public RiverPoint[] SurfaceDrift {get;}=new RiverPoint[36];
    public uint RandomState {get;internal set;}
    public bool FoodEnabled {get;set;}=true;
    public int NextFoodTick {get;internal set;}=150;
    public int FoodSerial {get;internal set;}=1;
    public int DisturbanceSerial {get;internal set;}
    public RiverHabitat(RiverRock[] rocks,uint seed=37,int[]? foodLanes=null)
    {
        Rocks=rocks;InitialSeed=seed==0?37:seed;RandomState=InitialSeed;
        FoodLanes=foodLanes?.ToArray()??[850];
        if(FoodLanes.Length is <1 or >3||FoodLanes.Any(x=>Math.Abs(x)>2300))throw new ArgumentException("FOOD_LANES");
        Food[0].Active=true;Food[0].Id=1;Food[0].Position=Food[0].Previous=new(FoodLanes[0],-150,950);
        for(int i=0;i<SurfaceDrift.Length;i++)SurfaceDrift[i]=new(-2700+(i%6)*1020+((i*73)%311),0,-2350+(i/6)*1000+((i*137)%427));
    }
    internal uint NextRandom(){uint x=RandomState;x^=x<<13;x^=x>>17;x^=x<<5;return RandomState=x;}
    public RiverPoint FlowAt(RiverPoint p)
    {
        int speed=12,x=0;
        foreach(var rock in Rocks)
        {
            int dz=rock.Center.Z-p.Z,dx=p.X-rock.Center.X;
            // A bounded lee downstream of each rock; stronger flow around its shoulders.
            if(dz>0&&dz<1800&&Math.Abs(dx)<900)
            {int shelter=(1800-dz)*(900-Math.Abs(dx))/1800/90;speed=Math.Min(speed,Math.Clamp(12-shelter,3,12));}
            if(Math.Abs(dz)<750&&Math.Abs(dx)<1100)x+=Math.Sign(dx)*(1100-Math.Abs(dx))/280;
        }
        return new(x,0,-speed);
    }
    internal void Step(long tick)
    {
        if(FoodEnabled&&tick>=NextFoodTick)
        {
            var f=Food.FirstOrDefault(f=>!f.Active);
            if(f is not null){f.Id=++FoodSerial;f.Age=0;f.Active=true;f.Position=f.Previous=new(FoodLanes[(FoodSerial-1)%FoodLanes.Length]-130+(int)(NextRandom()%260),-140,2600);}
            NextFoodTick=checked((int)tick+210+(int)(NextRandom()%140));
        }
        foreach(var f in Food)if(f.Active)
        {
            f.Previous=f.Position;var v=FlowAt(f.Position);f.Age++;
            f.Position=new(f.Position.X+v.X,f.Position.Y-(f.Age%12==0?1:0),f.Position.Z+v.Z);
            if(f.Position.Z< -2900||f.Age>1200)f.Active=false;
        }
        foreach(var d in Disturbances)if(d.Strength>0)
        {var v=FlowAt(d.Position);d.Position=new(d.Position.X+v.X,d.Position.Y,d.Position.Z+v.Z);d.Age++;if(d.Age>150)d.Strength=0;}
        for(int i=0;i<SurfaceDrift.Length;i++)
        {var p=SurfaceDrift[i];var v=FlowAt(p);int z=p.Z+v.Z;SurfaceDrift[i]=new(Math.Clamp(p.X+v.X,-2900,2900),0,z< -2900?3100:z);}
    }
    public void Disturb(RiverPoint position,int strength,bool splash=true)
    {
        var d=Disturbances.OrderBy(d=>d.Strength==0?-1:d.Id).First();
        d.Id=++DisturbanceSerial;d.Age=0;d.Strength=Math.Clamp(strength,0,10000);d.Kind=splash?0:1;d.Position=new(position.X,splash?0:position.Y,position.Z);
    }
    public bool Obscured(RiverPoint from,RiverPoint to,int margin=0)
        =>Rocks.Any(r=>SpearWorld.Sweep(from,to,r.Center,r.Center,new(r.Radius.X+margin,r.Radius.Y+margin,r.Radius.Z+margin)) is {} t&&t<1);
    public int PerceivedThreat(RiverPoint fish,int caution,int lastId,out int sensedId)
    {
        int threat=0;sensedId=lastId;
        foreach(var d in Disturbances)if(d.Strength>0&&d.Id>lastId)
        {
            sensedId=Math.Max(sensedId,d.Id);long distance=RiverMath.Distance(fish,d.Position);
            if(distance>=2400)continue;
            int v=(int)(d.Strength*(2400-distance)/2400);
            if(Obscured(d.Position,fish))v/=5;
            threat=Math.Max(threat,v*caution/1000);
        }
        return Math.Clamp(threat,0,10000);
    }
}

public static class RiverMath
{
    public static int Distance(RiverPoint a,RiverPoint b)=>Length(new(a.X-b.X,a.Y-b.Y,a.Z-b.Z));
    public static int Length(RiverPoint v)=>(int)Math.Sqrt((long)v.X*v.X+(long)v.Y*v.Y+(long)v.Z*v.Z);
    public static RiverPoint Direction(RiverPoint v,int magnitude=1024)
    {int n=Length(v);return n==0?new(0,0,magnitude):new(v.X*magnitude/n,v.Y*magnitude/n,v.Z*magnitude/n);}
    public static RiverPoint Subtract(RiverPoint a,RiverPoint b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static RiverPoint Add(RiverPoint a,RiverPoint b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
}
