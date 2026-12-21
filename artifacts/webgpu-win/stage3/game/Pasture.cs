using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
#if !HERD_WASM
using Engine.Js.Game;
#endif
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

enum Formation { Herd, Bridge, Ball }
sealed class Guide(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<int> Form=t.Int("formation",(int)Formation.Herd), Cursor=t.Int("cursor");
    public readonly FastColumn<float> X=t.Float("x"), Z=t.Float("z"), Y=t.Float("y"), U=t.Float("u"), V=t.Float("v",-1),
        Speed=t.Float("speed"), RunTime=t.Float("run"), Rest=t.Float("rest",10), Bend=t.Float("bend"), Spare=t.Float("spare"),
        Yaw=t.Float("yaw"), Tilt=t.Float("tilt"), Zoom=t.Float("zoom",1), EyeX=t.Float("eyeX"),
        Clock=t.Float("clock"), Catch=t.Float("catch",3), Hidden=t.Float("hidden"), Eaten=t.Float("eaten"),
        Sheep=t.Float("sheep"), Cows=t.Float("cows"), EyeY=t.Float("eyeY"), EyeZ=t.Float("eyeZ"), Auto=t.Float("auto",1),
        Mode=t.Float("mode"), Age=t.Float("age"), Energy=t.Float("energy",8), Radius=t.Float("radius"),
        Relay=t.Float("relay"), Reach=t.Float("reach"), Span=t.Float("span"), Latch=t.Float("latch"), Pull=t.Float("pull"),
        OriginX=t.Float("ox"),OriginZ=t.Float("oz"), Heading=t.Float("heading"), Water=t.Float("water"),
        Fall=t.Float("fall"), Air=t.Float("air"), Vy=t.Float("vy"), Launch=t.Float("launch"), Drop=t.Float("drop"),
        Qx=t.Float("qx"),Qy=t.Float("qy"),Qz=t.Float("qz"),Qw=t.Float("qw",1), Angle=t.Float("roll"),
        Walk=t.Float("distance"), Last=t.Float("last"), Lock=t.Float("lock"), Burst=t.Float("burst"),
        GrassGain=t.Float("grassGain"), SheepGain=t.Float("sheepGain"), CowGain=t.Float("cowGain"),
        Rescue=t.Float("rescue"), Goal=t.Float("goal"),Over=t.Float("over"), Failure=t.Float("failure"),
        Push=t.Float("push"), Check=t.Float("checkpoint"), Impact=t.Float("impact"), Shatter=t.Float("shatter");
}

sealed class Trail(FastTableBuilder t)
{
    public const int Samples=360;
    public const float Step=.2f;
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> X=t.Float("x"),Z=t.Float("z"),U=t.Float("u"),V=t.Float("v",-1),Bend=t.Float("bend");
}

sealed class Flock(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> X=t.Float("x"),Z=t.Float("z"),Y=t.Float("y"),U=t.Float("u"),V=t.Float("v"),
        Gait=t.Float("gait"),Head=t.Float("head"),Fear=t.Float("fear"),Age=t.Float("age"),Rate=t.Float("rate"),Seed=t.Float("seed");
}

sealed partial class Pasture : IDisposable
{
    public const int Cells=120*600, Sheep=65, Animals=97, Start=30000;
    public readonly FastWorld W;
    public readonly Guide H;
    public readonly Trail T;
    public readonly Flock A;
    public readonly Sward G;
    public readonly Runners P;
    public readonly Land Land=new();
    readonly FastEntity leader,arm;
    readonly FastEntity[] nodes=new FastEntity[Trail.Samples];
    readonly byte[] initial;
    readonly int initialSize;
    public readonly int Clearing,InitialArea;
    readonly bool benchmark;
    readonly StreamFlow flow;
    public readonly RunWall Dam;
    public readonly FastColumn<float> Drift,Vx,Vz,Stride,Lead,Back,Side;
    public readonly int Limit;
    public readonly string From;
    public int Initial=>initialSize;
    public readonly bool SimLod;
    public readonly FastColumn<int> Detail,SupportId,Jump,Burial;
    public int Visits=>flow.Visits;
    public int Updates=>flow.Updates;
    public readonly FastColumn<float> WishX,WishZ;
    public int Support(int i)=>W.Current(SupportId)[i];
    public bool Measuring;
    public long GridEnd,SteerEnd,StageEnd,FeetEnd;
    public int N=>W.Count(P.Table);
    public float Get(FastColumn<float> column)=>W.Current(column)[0];
    void Put(FastColumn<float> column,float value)=>W.Set(leader,column,value);

    public Pasture(int threads,int start=Start,bool benchmark=false,string from="pasture",int limit=Count,bool simLod=true)
    {
        SimLod=simLod;From=from;Limit=limit;initialSize=start;this.benchmark=benchmark;
        var b=new FastWorldBuilder();
        J=new(b.Table("journey",1));var pilot=b.Table("pilot",1);H=new(pilot);Rig=new(b.Table("spring",1));T=new(b.Table("trail",Trail.Samples));A=new(b.Table("flock",Animals));
        var table=b.Table("runners",Count);Drift=table.Float("drift");Vx=table.Float("vx");Vz=table.Float("vz");Stride=table.Float("stride");Lead=table.Float("lead");
        WishX=table.Float("wishX");WishZ=table.Float("wishZ");Burial=table.Int("burial");Detail=table.Int("detail");SupportId=table.Int("carrier",-1);Jump=table.Int("jump");
        Back=table.Float("support");Side=table.Float("side");P=new(table);G=new(b.Table("pasture",Cells));
        flow=new(this);
        var tracks=new Tracks(this);
        b.System("pack",P.Table,new StreamFlow.Packing(flow),
            [H.X,H.Z,H.U,H.V,H.Spare,H.Bend,H.Cursor,T.X,T.Z,T.U,T.V,T.Bend,A.X,A.Z,A.Age,P.X,P.Z,Vx,Vz,Back],[]);
        b.System("steer",P.Table,new StreamFlow.Steering(flow),[H.EyeX,H.EyeZ,H.EyeY,Burial,H.RunTime,H.X,H.Z,H.U,H.V,H.Spare,H.Rest,H.Bend,H.Clock,H.Cursor,H.Speed,
            T.X,T.Z,T.U,T.V,T.Bend,A.X,A.Z,A.Age,Drift,P.X,P.Y,P.Z,P.Size,P.Dx,P.Seed,Vx,Vz,Back,WishX,WishZ,Detail,SupportId],[Vx,Vz,Lead,WishX,WishZ,Detail,Burial]);
        b.System("follow",P.Table,flow,[H.X,H.Z,H.U,H.V,H.Spare,H.Rest,H.Bend,H.Clock,H.Cursor,H.Speed,
            T.X,T.Z,T.U,T.V,T.Bend,A.X,A.Z,A.Age,Drift,P.X,P.Y,P.Z,P.Size,P.Phase,P.Seed,P.Dx,P.Pitch,Vx,Vz,Back,Jump,P.Skin,P.Rate,Stride],
            [SupportId,Jump,Drift,Stride,Back,Side,P.X,P.Y,P.Z,P.Phase,P.Dx,P.Rate,P.Size,P.Skin,P.Pitch]);
        b.System("crop",G.Table,tracks,[G.Left,P.X,P.Z],[G.Left]);
        b.System("flee",A.Table,new Escape(this,tracks),[P.X,P.Z,A.X,A.Z,A.U,A.V,A.Head,A.Fear,A.Gait,A.Age,A.Seed,H.Clock],
            [A.X,A.Z,A.Y,A.U,A.V,A.Head,A.Fear,A.Gait,A.Age,A.Rate]);
        Dam=new(b);W=b.Build(threads);Dam.Seed(W);
        journey=W.Create(J.Table);leader=W.Create(H.Table);arm=W.Create(Rig.Table);
        float z0=from switch{"river"=>-116,"meadow"=>-188,"gorge"=>-271,_=>start>40000?68:99};
        float x0=from=="river" && start<60000?-18:0;
        Put(H.X,x0);Put(H.Radius,RadiusFor(start));Put(H.Check,z0<=-200?2:z0<0?1:0);
        Put(H.Z,z0);Put(H.Y,Land.Y(x0,z0));
        for(int j=0;j<nodes.Length;j++){
            nodes[j]=W.Create(T.Table);W.Set(nodes[j],T.X,x0);W.Set(nodes[j],T.Z,Min(129,z0+((nodes.Length-j)%nodes.Length)*Trail.Step*(from=="meadow"?.45f:1)));
        }
        for(int i=0;i<Cells;i++){
            var e=W.Create(G.Table);float x=i%120-59.5f,z=i/120-469.5f;
            W.Set(e,G.X,x);W.Set(e,G.Z,z);W.Set(e,G.Y,Land.Y(x,z));
        }
        Escape.Seed(this);
        Add(start);
        // Settle the starting footprint before the first input. The pilot clock stays at zero.
        Refresh();W.Step();
        // The group starts on a cropped patch. Pay only for new turf.
        for(int i=0;i<Cells;i++)if(W.Current(G.Left)[i]==0){Clearing+=Worth(i);InitialArea++;}
        Camera(true);initial=Save();
        // First-use JIT, worker pages and the river lookup are outside the play clock.
        _=River.Data;
        Step(new(0,-1,World:true));
        for(int i=0;i<8;i++)Step(new(0,-1,World:true,Ball:true));
        Step(default);
        Load(initial);
    }
    void Add(int n)
    {
        int previous=N;
        for(int i=previous;i<n;i++){
            var e=W.Create(P.Table);float seed=Noise(i+713);
            W.Set(e,P.Seed,seed);W.Set(e,P.Phase,Noise(i+27313));
            W.Set(e,P.Family,flow.Family(i,seed));
            if(previous>0)flow.Recruit(e,i,previous);
        }
    }
    public static float Wrap(float a){
        while(a>Pi)a-=2*Pi;
        while(a< -Pi)a+=2*Pi;
        return a;
    }
    public static float Bearing(float x,float z){
        float a=Abs(x),b=Abs(z),r=Min(a,b)/Max(.00001f,Max(a,b));
        float angle=r*(Pi*.25f+(.2447f+.0663f*r)*(1-r));
        if(a>b)angle=Pi*.5f-angle;
        if(z>0)angle=Pi-angle;
        return x<0?-angle:angle;
    }
    public bool Respawning {get;private set;}
    public long SetupEnd,SimulationEnd;
    public void Step(Command input,bool measure=false)
    {
        Measuring=measure;
        if(!Advance(ref input))return;
        float oldMode=Get(H.Mode),oldAir=Get(H.Air),oldLatch=Get(H.Latch);
        Respawning=input.Retry && (Get(H.Failure)>0 || Get(H.Over)>0);
        if(Respawning){Retry();Cut=true;Notice(0,0);}
        if(Get(H.Over)>0)return;
        if(input.Hide){
            bool show=Get(H.Hidden)!=0;
            Put(H.Hidden,show?0:1);W.Set(arm,Rig.Help,Get(H.Clock)+8);
        }
        if(Get(H.Hidden)==0 && Get(H.Clock)>=Get(Rig.Help))Put(H.Hidden,-1);
        float basis=input.World?0:Get(H.Yaw)+input.Pan*Get(H.Zoom);
        W.Set(arm,Rig.KeysX,input.X);W.Set(arm,Rig.KeysZ,input.Z);
        float x=Get(H.X),z=Get(H.Z),u=Get(H.U),v=Get(H.V);
        float ax=Cos(basis)*input.X-Sin(basis)*input.Z,az=Sin(basis)*input.X+Cos(basis)*input.Z;
        if(!Skills(input,ref x,ref z,ref u,ref v,ax,az)){
        float mag=Sqrt(ax*ax+az*az),run=mag>0?Min(4,Get(H.RunTime)+Dt):0;
        float target=mag>0?(5.5f+run*.375f)/mag:0;
        if(Page==Chapter.Finish)target=5;
        float speed=Get(H.Speed),du=target*ax-speed*u,dv=target*az-speed*v;
        float accel=Min(1,1.85f/Max(.001f,Sqrt(du*du+dv*dv)));
        float nx=x+Dt*(speed*u+accel*du),nz=z+Dt*(speed*v+accel*dv);
        Land.Resolve(ref nx,ref nz,.48f);
        Dam.Block(ref nx,ref nz,x,z,.85f,false,this);
        if(Land.Void(nz)){
            // The unbound front can spill over the lip, never walk across air.
            nz=mag==0?z:z> -360?Max(-343,nz):Min(-379,nz);
        }
        float dx=nx-x,dz=nz-z,d=Sqrt(dx*dx+dz*dz);
        float xu=d>.0001f?dx/d:u,xv=d>.0001f?dz/d:v;
        float turn=.84f*Get(H.Bend)+.16f*Clamp(6*(u*xv-v*xu),-1,1);
        float excess=Get(H.Spare)+d;
        if(excess>=Trail.Step){
            int j=(W.Current(H.Cursor)[0]+1)%nodes.Length;
            excess-=Trail.Step;W.Set(leader,H.Cursor,j);
            var e=nodes[j];W.Set(e,T.X,nx-xu*excess);W.Set(e,T.Z,nz-xv*excess);
            W.Set(e,T.U,xu);W.Set(e,T.V,xv);W.Set(e,T.Bend,turn);
        }
        Put(H.Rest,d<.01f?Min(10,Get(H.Rest)+Dt):Get(H.Rest)>2.5f?0:Max(0,Get(H.Rest)-.017f));
        Put(H.X,nx);Put(H.Y,Land.Y(nx,nz));Put(H.Z,nz);Put(H.U,xu);Put(H.V,xv);
        Put(H.Speed,d*Hz);Put(H.RunTime,run);Put(H.Bend,turn);Put(H.Spare,excess);
        }
        Aim(input);
        Put(H.Clock,Get(H.Clock)+Dt);
        Refresh();Dam.Step();
        if(measure)SetupEnd=System.Diagnostics.Stopwatch.GetTimestamp();
        W.Step();
        if(measure)SimulationEnd=System.Diagnostics.Stopwatch.GetTimestamp();
        if(Page==Chapter.Run)Tally();
        UpdateJourney(oldMode,oldAir,oldLatch);
        Camera(Respawning);Footfalls();
        Respawning=false;
    }

    public FastRenderBridge Render(){
        var l=FastInterpolation.Linear;var c=FastInterpolation.Current;
        return new(W,[
            new FastRenderKind(0,"runners",P.Table,new FastRenderPose(P.X,P.Y,P.Z)){
                Attributes=[new("fur",[P.Phase,P.Size,P.Seed,P.Skin],[FastInterpolation.Cyclic(1),l,c,l]),
                    new("heading",[P.Dx,P.Family,P.Rate,P.Pitch],[FastInterpolation.Cyclic(TwoPi),c,l,l]),
                    new("stride",[Stride,Lead,Side,Back],[l,l,FastInterpolation.Cyclic(TwoPi),c])]},
            new FastRenderKind(1,"pasture",G.Table,new FastRenderPose(G.X,G.Y,G.Z)){
                Attributes=[new("field",[G.Left,G.Y,G.X,G.Z],[l,c,c,c])]},
            new FastRenderKind(2,"flock",A.Table,new FastRenderPose(A.X,A.Y,A.Z)){
                Attributes=[new("motion",[A.U,A.V,A.Gait,A.Head],[l,l,l,l]),new("life",[A.Age,A.Seed,A.Rate,A.Fear],[l,c,l,l])]},
            new FastRenderKind(3,"pilot",H.Table,new FastRenderPose(H.X,H.Y,H.Z)){
                Attributes=[new("camera",[H.Yaw,H.Tilt,H.Zoom,H.Auto],[FastInterpolation.Cyclic(TwoPi),l,l,c]),new("play",[H.Clock,H.Speed,H.Catch,H.Hidden],[l,l,l,c]),
                    new("skill",[H.Mode,H.Age,H.Energy,H.Radius],[c,l,l,l]),
                    new("river",[H.Span,H.Reach,H.Latch,H.Pull],[l,l,l,l]),
                    new("launch",[H.Air,H.Burst,H.U,H.V],[l,l,c,c]),
                    new("basePoint",[H.OriginX,H.OriginZ,H.Heading,H.Shatter],[c,c,c,c]),
                    new("eye",[H.EyeX,H.EyeY,H.EyeZ,H.Auto],[l,l,l,l])]},Dam.Kind,J.Kind
        ],[new FastRequest("driveRun","fffffiii"){Min=-32,Max=32}]);
    }
#if !HERD_WASM
    public static int Play(Options o){
        if(o.Output!=null)return RunAudit.Run(o);
        using var game=new Pasture(o.Threads,o.Start,false,o.From,o.Count,o.SimLod);
        using var tape=new Tape(o);
        if(tape.Title)game.Title();
        bool live=!o.Auto && o.Replay==null && o.From=="pasture" && o.Start==Start,frozen=false;
        int best=live?PersonalBest.Read():0;
        using var bridge=game.Render();
        bridge.WriteThreads=int.Min(4,o.Threads);
        var requests=new List<FastRequestValue>(64);
        Command cmd=default;
        return JsGame.Run(o.Host.ToArray(),new JsGameOptions{
            Title="モルモットの大移動　牧草地",Width=1920,Height=1080,TicksPerSecond=Hz,
            Setup=ctx=>{
                bridge.Rebuild();ctx.ExposeEcs(bridge);ctx.SetGlobal("migrationBest",best.ToString());
                ctx.SetGlobal("pigDimensions",FormattableString.Invariant($"{Width},{Height},{Length}"));
                ctx.SetGlobal("runQuality",o.Low?"low":"normal");ctx.SetGlobal("riverData",River.Data);ctx.SetGlobal("followPig",o.Follow.ToString());ctx.SetGlobal("pigProfile",Profile.Encode());ctx.SetGlobal("pigCapacity","100000");
                ctx.SetGlobal("valleyMode","1");ctx.SetGlobal("runMode","1");ctx.SetGlobal("outcrops",game.Land.Encode());
            },
            Tick=ctx=>{
                requests.Clear();bridge.TakeRequests(game.W.Tick,requests);
                cmd=new(cmd.X,cmd.Z,Drag:cmd.Drag,Bridge:cmd.Bridge,Ball:cmd.Ball);
                foreach(var r in requests)cmd=new(r.Float(0),r.Float(1),cmd.Pan+r.Float(2),cmd.Pitch+r.Float(3),
                    cmd.Zoom+r.Float(4),r.Int(5)!=0,cmd.Reset||r.Int(6)!=0,cmd.Hide^((r.Int(7)&1)!=0),false,(r.Int(7)&2)!=0,(r.Int(7)&4)!=0,cmd.Retry||(r.Int(7)&8)!=0,cmd.Toggle^((r.Int(7)&16)!=0),cmd.Sensitivity+.1f*((r.Int(7)>>6&1)-(r.Int(7)>>5&1)),cmd.Enter||(r.Int(7)&128)!=0,cmd.Pause^((r.Int(7)&256)!=0),cmd.Blur||(r.Int(7)&512)!=0);
                cmd=tape.Next(game,cmd);
            },
            Step=ctx=>{game.Step(cmd);bridge.Snapshot();},AfterStep=ctx=>{
                bridge.Sync();frozen=game.Frozen;
                if(live && game.Page==Chapter.Results && game.N>best)PersonalBest.Save(best=game.N);
            },
            BeforeFrame=(ctx,a)=>bridge.Write(frozen?1:a),StepWorkerAllocatedBytes=()=>game.W.WorkerAllocatedBytes
        });
    }
#endif
    public void Dispose()=>W.Dispose();
}
