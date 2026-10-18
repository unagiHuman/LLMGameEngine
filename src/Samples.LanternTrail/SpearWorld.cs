using Engine.Rendering;
using System.Numerics;
using System.Text;

namespace Samples.LanternTrail;

// Game-owned integer millimetres, 64 Hz. Render rate never advances this model.
public readonly record struct RiverPoint(int X,int Y,int Z)
{
    public Vector3 Metres => new(X/1000f,Y/1000f,Z/1000f);
    public static RiverPoint Lerp(RiverPoint a,RiverPoint b,int n,int d) => new(a.X+(b.X-a.X)*n/d,a.Y+(b.Y-a.Y)*n/d,a.Z+(b.Z-a.Z)*n/d);
    public static RiverPoint From(Vector3 p)=>new((int)MathF.Round(p.X*1000),(int)MathF.Round(p.Y*1000),(int)MathF.Round(p.Z*1000));
}
public sealed record RiverRock(RiverPoint Center,RiverPoint Radius);
public sealed class SpearWorld
{
    public static readonly RiverPoint Hand=new(420,1350,-2750);
    public const int ReturnTicks=26,Reach=6200,SpeedPerTick=180,ThrustTicks=(Reach+SpeedPerTick-1)/SpeedPerTick;
    public static RiverFish[] StandardFish => [new(new(650,-350,-650))];
    public static RiverFish[] Population(int count)=>Enumerable.Range(0,count).Select(i=>new RiverFish(new(650+i%2*600,-350-i*35,-650-i/2*500),InitialHunger:7600-i*900,Caution:900+i*180,Seed:(uint)(71+i*43))).ToArray();
    public static RiverRock[] StandardRocks => [new(new(-350,-480,450),new(510,740,610))];
    public RiverFish[] Fish {get;}
    public RiverRock[] Rocks {get;}
    public RiverFishState[] FishStates {get;}
    public RiverHabitat Habitat {get;}
    private bool approachRaised;
    public int Goal {get;}
    public long Tick {get;private set;}
    public long LastSequence {get;private set;}
    public int Phase {get;private set;}
    public int PhaseTick {get;private set;}
    public int CaughtMask {get;private set;}
    public int LandedMask {get;private set;}
    public int Attached {get;private set;}=-1;
    public int Shots {get;private set;}
    public int Misses {get;private set;}
    public string Result {get;private set;}="ready";
    public RiverPoint Aim {get;private set;}=new(0,-350,0);
    public RiverPoint Tip {get;private set;}=new(420,1000,-2100);
    public RiverPoint End {get;private set;}
    private RiverPoint start,returnStart;
    public RiverPoint AimingOrigin {get;private set;}=Hand;
    public RiverPoint ShotOrigin {get;private set;}=Hand;
    private bool rayAim;
    public int Count => System.Numerics.BitOperations.PopCount((uint)LandedMask);
    public bool Won => Count>=Goal;
    public bool InRange
    {
        get
        {
            if(!rayAim)return Vector3.Distance(AimingOrigin.Metres,Aim.Metres)<Reach/1000f;
            var d=Aim.Metres-AimingOrigin.Metres;float t=(-.9f-AimingOrigin.Metres.Y)/d.Y;
            var bed=AimingOrigin.Metres+d*t;
            return t is >0 and <1&&MathF.Abs(bed.X)<3.15f&&bed.Z is >-3.4f and <4.9f;
        }
    }
    public SpearWorld(RiverFish[]? fish=null,RiverRock[]? rocks=null,int goal=1,uint seed=37,int[]? foodLanes=null)
    {
        Fish=fish??StandardFish;Rocks=rocks??StandardRocks;
        if(Fish.Length is <1 or >6||goal<1)throw new ArgumentException("FISH_POPULATION");
        Goal=Math.Min(goal,Fish.Length);Habitat=new(Rocks,seed,foodLanes);FishStates=Fish.Select(f=>new RiverFishState(f)).ToArray();
    }
    public void Step(QuantizedAim aim,PrimaryAction? action)
    {
        static RiverPoint Checked(QuantizedAim p) => Math.Abs((long)p.X)>20000||Math.Abs((long)p.Y)>20000||Math.Abs((long)p.Z)>20000?throw new ArgumentException("AIM_BOUNDS"):new(p.X,p.Y,p.Z);
        RiverPoint nextAim=Checked(aim);RiverPoint? click=action is {} a?Checked(a.Target):null;
        RiverPoint Origin(QuantizedAim a)=>a.Origin is {} o?Checked(new(o.X,o.Y,o.Z)):Hand;
        var nextOrigin=Origin(aim);var clickOrigin=action is {} primary?Origin(primary.Target):Hand;
        if(action is {} invalid&&invalid.Sequence<=0)throw new ArgumentException("ACTION_SEQUENCE");
        if(click is {} clicked&&Vector3.Distance(clicked.Metres,clickOrigin.Metres)<.1f)throw new ArgumentException("AIM_HAND");
        if(aim.Origin.HasValue&&Vector3.Distance(nextAim.Metres,nextOrigin.Metres)<.1f)throw new ArgumentException("AIM_ORIGIN");
        Aim=nextAim;AimingOrigin=nextOrigin;rayAim=aim.Origin.HasValue;
        Habitat.Step(Tick);
        for(int i=0;i<Fish.Length;i++)if((CaughtMask&(1<<i))==0)FishStates[i].Step(Fish[i],Habitat,Tick);
        if(action is {} press&&press.Sequence>LastSequence)
        {
            LastSequence=press.Sequence;
            if(Phase==0&&!Won)
            {
                ShotOrigin=clickOrigin;var dir=Vector3.Normalize(click!.Value.Metres-ShotOrigin.Metres);
                if(!float.IsFinite(dir.X))throw new ArgumentException("AIM_HAND");
                start=ShotOrigin;Tip=start;
                // Capture the origin and direction once. Every shot has the same mm/Tick speed.
                End=RiverPoint.From(ShotOrigin.Metres+dir*(Reach/1000f));
                Phase=1;PhaseTick=0;Attached=-1;Shots++;Result="thrust";approachRaised=false;
            }
        }
        if(Phase==1)
        {
            var previous=Tip;var next=RiverPoint.Lerp(start,End,Math.Min(++PhaseTick*SpeedPerTick,Reach),Reach);
            double first=2;int hit=-1;
            for(int i=0;i<Fish.Length;i++)if((CaughtMask&(1<<i))==0)
            {
                var f=Fish[i];var state=FishStates[i];double? t=SweepFish(previous,next,state.Previous,state.Position,state.PreviousHeading,state.Heading,f.HalfLength,f.Radius+12);
                if(t is {} v&&v<first){first=v;hit=i;}
            }
            foreach(var rock in Rocks)
            {var t=Sweep(previous,next,rock.Center,rock.Center,rock.Radius);if(t is {} v&&v<first){first=v;hit=-2;}}
            if(next.Y<=-900&&previous.Y>next.Y){double t=(-900d-previous.Y)/(next.Y-previous.Y);if(t<first){first=t;hit=-3;}}
            if(first<=1)
            {
                Tip=RiverPoint.Lerp(previous,next,(int)Math.Round(first*1000000),1000000);
                if(hit>=0){CaughtMask|=1<<hit;Attached=hit;Result="hit";}else{Misses++;Result=hit==-2?"rock":"riverbed";}
                WorldStimuli(previous,Tip);BeginReturn();
            }
            else {Tip=next;WorldStimuli(previous,Tip);if(PhaseTick==ThrustTicks){Misses++;Result="miss";BeginReturn();}}
        }
        else if(Phase==2)
        {
            Tip=RiverPoint.Lerp(returnStart,start,++PhaseTick,ReturnTicks);
            if(PhaseTick==ReturnTicks){if(Attached>=0)LandedMask|=1<<Attached;Attached=-1;Phase=0;PhaseTick=0;Result=Won?"goal":"ready";}
        }
        Tick=checked(Tick+1);
    }
    private void BeginReturn(){returnStart=Tip;Phase=2;PhaseTick=0;}
    // Relative-motion segment versus an axis-aligned ellipsoid; earliest entry, including start-inside.
    public static double? Sweep(RiverPoint a,RiverPoint b,RiverPoint center0,RiverPoint center1,RiverPoint radius)
    {
        double x=(a.X-center0.X)/(double)radius.X,y=(a.Y-center0.Y)/(double)radius.Y,z=(a.Z-center0.Z)/(double)radius.Z;
        double dx=((b.X-a.X)-(center1.X-center0.X))/(double)radius.X,dy=((b.Y-a.Y)-(center1.Y-center0.Y))/(double)radius.Y,dz=((b.Z-a.Z)-(center1.Z-center0.Z))/(double)radius.Z;
        double c=x*x+y*y+z*z-1;if(c<=0)return 0;
        double aa=dx*dx+dy*dy+dz*dz,bb=2*(x*dx+y*dy+z*dz),disc=bb*bb-4*aa*c;
        if(aa<1e-20||disc<0)return null;double t=(-bb-Math.Sqrt(disc))/(2*aa);return t>=0&&t<=1?t:null;
    }
    private void WorldStimuli(RiverPoint previous,RiverPoint next)
    {
        if(previous.Y>0&&next.Y<=0)
        {var entry=RiverPoint.Lerp(previous,next,previous.Y,previous.Y-next.Y);Habitat.Disturb(entry,10000);}
        if(!approachRaised&&FishStates.Where((_,i)=>(CaughtMask&(1<<i))==0).Any(f=>RiverMath.Distance(f.Position,next)<1100&&!Habitat.Obscured(next,f.Position)))
        {Habitat.Disturb(next,6200,splash:false);approachRaised=true;}
    }
    // Continuous point vs capsule with endpoints moving from the previous accepted orientation.
    // Distance is Lipschitz-bounded by point speed + maximum endpoint speed; advance conservatively.
    public static double? SweepFish(RiverPoint a,RiverPoint b,RiverPoint c0,RiverPoint c1,RiverPoint h0,RiverPoint h1,int halfLength,int radius)
    {
        static double[] Point(RiverPoint p)=>[p.X,p.Y,p.Z];
        double[] p0=Point(a),p1=Point(b),center0=Point(c0),center1=Point(c1),dir0=Point(h0),dir1=Point(h1);
        var e00=new double[3];var e01=new double[3];var e10=new double[3];var e11=new double[3];
        for(int k=0;k<3;k++){e00[k]=center0[k]-dir0[k]*halfLength/1024;e01[k]=center0[k]+dir0[k]*halfLength/1024;e10[k]=center1[k]-dir1[k]*halfLength/1024;e11[k]=center1[k]+dir1[k]*halfLength/1024;}
        static double Distance(double[] u,double[] v)=>Math.Sqrt(Enumerable.Range(0,3).Sum(i=>(u[i]-v[i])*(u[i]-v[i])));
        double speed=Distance(p0,p1)+Math.Max(Distance(e00,e10),Distance(e01,e11));
        double t=0;
        for(int iteration=0;iteration<256;iteration++)
        {
            double dot=0,len=0;var q=new double[3];var segment=new double[3];
            for(int k=0;k<3;k++){double e=e00[k]+(e10[k]-e00[k])*t;q[k]=p0[k]+(p1[k]-p0[k])*t-e;segment[k]=e01[k]+(e11[k]-e01[k])*t-e;dot+=q[k]*segment[k];len+=segment[k]*segment[k];}
            double u=len>0?Math.Clamp(dot/len,0,1):0;
            double gap=Math.Sqrt(Enumerable.Range(0,3).Sum(k=>(q[k]-u*segment[k])*(q[k]-u*segment[k])))-radius;
            if(gap<=.03)return t;
            if(speed<1e-12||gap>speed*(1-t))return null;
            t+=Math.Max(1e-6,.9*gap/speed);if(t>1)return null;
        }
        throw new InvalidOperationException("FISH_SWEEP_CONVERGENCE");
    }
    private string Contract
    {
        get
        {
            static string Point(RiverPoint p)=>FormattableString.Invariant($"{p.X},{p.Y},{p.Z}");
            return string.Join(';',Fish.Select(f=>Point(f.Home)+FormattableString.Invariant($":{f.InitialHunger}:{f.Caution}:{f.Seed}:{f.HalfLength}:{f.Radius}")))+"|"+string.Join(';',Rocks.Select(r=>Point(r.Center)+":"+Point(r.Radius)))+FormattableString.Invariant($"|{Goal}|{SpeedPerTick}|{Habitat.InitialSeed}|{string.Join(',',Habitat.FoodLanes)}");
        }
    }
    public byte[] Save()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        void Point(RiverPoint p){w.Write(p.X);w.Write(p.Y);w.Write(p.Z);}
        w.Write("river-spear-v3");w.Write(Contract);w.Write(Tick);w.Write(LastSequence);w.Write(approachRaised);
        foreach(int value in new[]{Phase,PhaseTick,CaughtMask,LandedMask,Attached,Shots,Misses})w.Write(value);
        foreach(var p in new[]{Aim,Tip,End,start,returnStart,AimingOrigin,ShotOrigin})Point(p);w.Write(rayAim);w.Write(Result);
        w.Write(Habitat.RandomState);w.Write(Habitat.FoodEnabled);w.Write(Habitat.NextFoodTick);w.Write(Habitat.FoodSerial);w.Write(Habitat.DisturbanceSerial);
        foreach(var f in Habitat.Food){w.Write(f.Id);w.Write(f.Age);w.Write(f.Active);Point(f.Position);Point(f.Previous);}
        foreach(var d in Habitat.Disturbances){w.Write(d.Id);w.Write(d.Age);w.Write(d.Strength);w.Write(d.Kind);Point(d.Position);}
        foreach(var p in Habitat.SurfaceDrift)Point(p);
        foreach(var f in FishStates)
        {
            foreach(var p in new[]{f.Position,f.Previous,f.Heading,f.PreviousHeading,f.SwimVelocity,f.Velocity,f.Home,f.Refuge})Point(p);
            foreach(int n in new[]{f.Hunger,f.Alert,f.Fatigue,f.TargetFood,f.ModeTicks,f.LastStimulus,f.PendingThreat,f.ReactionTick,f.ShelterTicks,f.Meals,f.HomeVersion,(int)f.Behavior})w.Write(n);
            w.Write(f.RandomState);w.Write(f.TailPhase);w.Write(f.Reason);
        }
        return stream.ToArray();
    }
    public void Restore(byte[] data)
    {
        if(data.Length>32768)throw new ArgumentException("SPEAR_SAVE_BUDGET");
        using var stream=new MemoryStream(data);using var r=new BinaryReader(stream,Encoding.UTF8);
        var next=new SpearWorld(Fish,Rocks,Goal,Habitat.InitialSeed,Habitat.FoodLanes);
        if(r.ReadString()!="river-spear-v3"||r.ReadString()!=Contract)throw new ArgumentException("SPEAR_SAVE_CONTRACT");
        RiverPoint Point(){var p=new RiverPoint(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());if(Math.Abs((long)p.X)>20000||Math.Abs((long)p.Y)>20000||Math.Abs((long)p.Z)>20000)throw new ArgumentException("SPEAR_SAVE_POINT");return p;}
        int Number(int low,int high){int n=r.ReadInt32();if(n<low||n>high)throw new ArgumentException("SPEAR_SAVE_NUMBER");return n;}
        next.Tick=r.ReadInt64();next.LastSequence=r.ReadInt64();next.approachRaised=r.ReadBoolean();next.Phase=Number(0,2);next.PhaseTick=Number(0,Math.Max(ReturnTicks,ThrustTicks));next.CaughtMask=Number(0,(1<<Fish.Length)-1);next.LandedMask=Number(0,(1<<Fish.Length)-1);next.Attached=Number(-1,Fish.Length-1);next.Shots=Number(0,100000000);next.Misses=Number(0,100000000);
        next.Aim=Point();next.Tip=Point();next.End=Point();next.start=Point();next.returnStart=Point();next.AimingOrigin=Point();next.ShotOrigin=Point();next.rayAim=r.ReadBoolean();next.Result=r.ReadString();
        next.Habitat.RandomState=r.ReadUInt32();next.Habitat.FoodEnabled=r.ReadBoolean();next.Habitat.NextFoodTick=Number(0,100001000);next.Habitat.FoodSerial=Number(0,100000000);next.Habitat.DisturbanceSerial=Number(0,100000000);
        foreach(var f in next.Habitat.Food){f.Id=Number(0,next.Habitat.FoodSerial);f.Age=Number(0,1500);f.Active=r.ReadBoolean();f.Position=Point();f.Previous=Point();}
        foreach(var d in next.Habitat.Disturbances){d.Id=Number(0,next.Habitat.DisturbanceSerial);d.Age=Number(0,151);d.Strength=Number(0,10000);d.Kind=Number(0,1);d.Position=Point();}
        for(int i=0;i<next.Habitat.SurfaceDrift.Length;i++)next.Habitat.SurfaceDrift[i]=Point();
        foreach(var f in next.FishStates)
        {
            f.Position=Point();f.Previous=Point();f.Heading=Point();f.PreviousHeading=Point();f.SwimVelocity=Point();f.Velocity=Point();f.Home=Point();f.Refuge=Point();
            f.Hunger=Number(0,10000);f.Alert=Number(0,10000);f.Fatigue=Number(0,10000);f.TargetFood=Number(0,next.Habitat.FoodSerial);f.ModeTicks=Number(0,100000000);f.LastStimulus=Number(0,next.Habitat.DisturbanceSerial);f.PendingThreat=Number(0,10000);f.ReactionTick=Number(-1,100001000);f.ShelterTicks=Number(0,100000000);f.Meals=Number(0,100000000);f.HomeVersion=Number(0,100000000);f.Behavior=(RiverBehavior)Number(0,4);f.RandomState=r.ReadUInt32();f.TailPhase=Number(0,65535);f.Reason=r.ReadString();
            if(f.Reason.Length>80||RiverMath.Length(f.Heading) is <1000 or >1048||RiverMath.Length(f.PreviousHeading) is <1000 or >1048)throw new ArgumentException("SPEAR_SAVE_FISH");
        }
        if(stream.Position!=stream.Length||next.Tick<0||next.Tick>100000000||next.LastSequence<0||(next.LandedMask&~next.CaughtMask)!=0||next.Result.Length>30||next.Phase==1&&next.PhaseTick>ThrustTicks)throw new ArgumentException("SPEAR_SAVE_STATE");
        Tick=next.Tick;LastSequence=next.LastSequence;approachRaised=next.approachRaised;Phase=next.Phase;PhaseTick=next.PhaseTick;CaughtMask=next.CaughtMask;LandedMask=next.LandedMask;Attached=next.Attached;Shots=next.Shots;Misses=next.Misses;Aim=next.Aim;Tip=next.Tip;End=next.End;start=next.start;returnStart=next.returnStart;AimingOrigin=next.AimingOrigin;ShotOrigin=next.ShotOrigin;rayAim=next.rayAim;Result=next.Result;
        Habitat.RandomState=next.Habitat.RandomState;Habitat.FoodEnabled=next.Habitat.FoodEnabled;Habitat.NextFoodTick=next.Habitat.NextFoodTick;Habitat.FoodSerial=next.Habitat.FoodSerial;Habitat.DisturbanceSerial=next.Habitat.DisturbanceSerial;
        Array.Copy(next.Habitat.Food,Habitat.Food,Habitat.Food.Length);Array.Copy(next.Habitat.Disturbances,Habitat.Disturbances,Habitat.Disturbances.Length);Array.Copy(next.Habitat.SurfaceDrift,Habitat.SurfaceDrift,Habitat.SurfaceDrift.Length);Array.Copy(next.FishStates,FishStates,FishStates.Length);
    }
}
