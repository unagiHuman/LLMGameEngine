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
public sealed record RiverFish(RiverPoint Center,int Amplitude,int Period,int Offset,int RadiusX=310,int RadiusY=130,int RadiusZ=125)
{
    private static int Wave(long t,int period) { long q=((t%period)+period)%period;return (int)(q<period/2?4*q-period:3*period-4*q); }
    public RiverPoint At(long tick)=>new(Center.X+Amplitude*Wave(tick+Offset,Period)/Period,
        Center.Y+35*Wave(tick+Offset+Period/4,Period)/Period,Center.Z+140*Wave(tick+Offset+Period/3,Period)/Period);
}
public sealed record RiverRock(RiverPoint Center,RiverPoint Radius);
public sealed class SpearWorld
{
    public static readonly RiverPoint Hand=new(420,1350,-2750);
    public const int ThrustTicks=13,ReturnTicks=26,Reach=6200;
    public static RiverFish[] StandardFish => Enumerable.Range(0,6).Select(i=>new RiverFish(new((i%2==0?-1:1)*550,-290-(i%3)*65,-1250+(i/2)*1450),850+i*105,330+i*43,i*71)).ToArray();
    public static RiverRock[] StandardRocks => [new(new(-1450,-650,-200),new(430,360,400)),new(new(1350,-650,1250),new(380,340,450)),new(new(100,-720,2450),new(550,270,350))];
    public RiverFish[] Fish {get;}
    public RiverRock[] Rocks {get;}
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
    public int Count => System.Numerics.BitOperations.PopCount((uint)LandedMask);
    public bool Won => Count>=Goal;
    public bool InRange => Vector3.Distance(Hand.Metres,Aim.Metres)<(Reach-450)/1000f;
    public SpearWorld(RiverFish[]? fish=null,RiverRock[]? rocks=null,int goal=4)
    { Fish=fish??StandardFish;Rocks=rocks??StandardRocks;Goal=Math.Min(goal,Fish.Length); }
    public void Step(QuantizedAim aim,PrimaryAction? action)
    {
        static RiverPoint Checked(QuantizedAim p) => Math.Abs((long)p.X)>20000||Math.Abs((long)p.Y)>20000||Math.Abs((long)p.Z)>20000?throw new ArgumentException("AIM_BOUNDS"):new(p.X,p.Y,p.Z);
        RiverPoint nextAim=Checked(aim);RiverPoint? click=action is {} a?Checked(a.Target):null;
        if(action is {} invalid&&invalid.Sequence<=0)throw new ArgumentException("ACTION_SEQUENCE");
        if(click is {} clicked&&Vector3.Distance(clicked.Metres,Hand.Metres)<.1f)throw new ArgumentException("AIM_HAND");
        Aim=nextAim;
        if(action is {} press&&press.Sequence>LastSequence)
        {
            LastSequence=press.Sequence;
            if(Phase==0&&!Won)
            {
                var dir=Vector3.Normalize(click!.Value.Metres-Hand.Metres);
                if(!float.IsFinite(dir.X))throw new ArgumentException("AIM_HAND");
                start=RiverPoint.From(Hand.Metres+dir*.65f);Tip=start;
                // Lock a finite straight thrust. The spear passes through the aiming plane.
                End=RiverPoint.From(Hand.Metres+dir*Math.Min(Reach/1000f,Vector3.Distance(Hand.Metres,click.Value.Metres)+.65f));
                Phase=1;PhaseTick=0;Attached=-1;Shots++;Result="thrust";
            }
        }
        if(Phase==1)
        {
            var previous=Tip;var next=RiverPoint.Lerp(start,End,++PhaseTick,ThrustTicks);
            double first=2;int hit=-1;
            for(int i=0;i<Fish.Length;i++)if((CaughtMask&(1<<i))==0)
            {
                var f=Fish[i];double? t=Sweep(previous,next,f.At(Tick),f.At(Tick+1),new(f.RadiusX+12,f.RadiusY+12,f.RadiusZ+12));
                if(t is {} v&&v<first){first=v;hit=i;}
            }
            foreach(var rock in Rocks)
            {var t=Sweep(previous,next,rock.Center,rock.Center,rock.Radius);if(t is {} v&&v<first){first=v;hit=-2;}}
            if(next.Y<=-900&&previous.Y>next.Y){double t=(-900d-previous.Y)/(next.Y-previous.Y);if(t<first){first=t;hit=-3;}}
            if(first<=1)
            {
                Tip=RiverPoint.Lerp(previous,next,(int)Math.Round(first*1000000),1000000);
                if(hit>=0){CaughtMask|=1<<hit;Attached=hit;Result="hit";}else{Misses++;Result=hit==-2?"rock":"riverbed";}
                BeginReturn();
            }
            else {Tip=next;if(PhaseTick==ThrustTicks){Misses++;Result="miss";BeginReturn();}}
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
    private string Contract
    {
        get
        {
            static string Point(RiverPoint p)=>FormattableString.Invariant($"{p.X},{p.Y},{p.Z}");
            return string.Join(';',Fish.Select(f=>Point(f.Center)+FormattableString.Invariant($":{f.Amplitude}:{f.Period}:{f.Offset}:{f.RadiusX}:{f.RadiusY}:{f.RadiusZ}")))+"|"+string.Join(';',Rocks.Select(r=>Point(r.Center)+":"+Point(r.Radius)))+FormattableString.Invariant($"|{Goal}");
        }
    }
    public byte[] Save()
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream,Encoding.UTF8,true);
        w.Write("river-spear-v1");w.Write(Contract);w.Write(Tick);w.Write(LastSequence);
        foreach(int value in new[]{Phase,PhaseTick,CaughtMask,LandedMask,Attached,Shots,Misses})w.Write(value);
        foreach(var p in new[]{Aim,Tip,End,start,returnStart}){w.Write(p.X);w.Write(p.Y);w.Write(p.Z);}w.Write(Result);return stream.ToArray();
    }
    public void Restore(byte[] data)
    {
        // Validate a private candidate completely before changing the live game.
        using var stream=new MemoryStream(data);using var r=new BinaryReader(stream,Encoding.UTF8);
        var next=new SpearWorld(Fish,Rocks,Goal);
        if(r.ReadString()!="river-spear-v1"||r.ReadString()!=Contract)throw new ArgumentException("SPEAR_SAVE_CONTRACT");
        next.Tick=r.ReadInt64();next.LastSequence=r.ReadInt64();next.Phase=r.ReadInt32();next.PhaseTick=r.ReadInt32();next.CaughtMask=r.ReadInt32();next.LandedMask=r.ReadInt32();next.Attached=r.ReadInt32();next.Shots=r.ReadInt32();next.Misses=r.ReadInt32();
        RiverPoint Point(){var p=new RiverPoint(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());if(Math.Abs((long)p.X)>20000||Math.Abs((long)p.Y)>20000||Math.Abs((long)p.Z)>20000)throw new ArgumentException("SPEAR_SAVE_POINT");return p;}
        next.Aim=Point();next.Tip=Point();next.End=Point();next.start=Point();next.returnStart=Point();next.Result=r.ReadString();
        int limit=(1<<Fish.Length)-1;
        if(stream.Position!=stream.Length||next.Tick<0||next.Tick>100000000||next.LastSequence<0||next.Phase is <0 or >2||next.PhaseTick<0||next.PhaseTick>(next.Phase==1?ThrustTicks:ReturnTicks)||next.Attached< -1||next.Attached>=Fish.Length||(next.CaughtMask&~limit)!=0||(next.LandedMask&~next.CaughtMask)!=0||next.Shots<0||next.Misses<0||next.Result.Length>30)throw new ArgumentException("SPEAR_SAVE_STATE");
        Tick=next.Tick;LastSequence=next.LastSequence;Phase=next.Phase;PhaseTick=next.PhaseTick;CaughtMask=next.CaughtMask;LandedMask=next.LandedMask;Attached=next.Attached;Shots=next.Shots;Misses=next.Misses;Aim=next.Aim;Tip=next.Tip;End=next.End;start=next.start;returnStart=next.returnStart;Result=next.Result;
    }
}
