using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
#if !HERD_WASM
using Engine.Js.Game;
#endif
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

sealed class Runners(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> X=t.Float("x"), Y=t.Float("y"), Z=t.Float("z"),
        Dx=t.Float("dx"), Family=t.Float("family"),
        Phase=t.Float("phase"), Rate=t.Float("rate"), Pitch=t.Float("pitch"),
        Size=t.Float("size"), Seed=t.Float("seed"), Skin=t.Float("skin");
}

sealed class Sward(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> X=t.Float("x"), Y=t.Float("y"), Z=t.Float("z"),
        Left=t.Float("left",1), Press=t.Float("press"), Traffic=t.Float("traffic"), Time=t.Float("time");
}

sealed class Valley : IDisposable
{
    public const int Across=56, Exit=60;
    public readonly int Rows;
    public readonly FastWorld World;
    public readonly Runners P;
    public readonly Sward G;
    public readonly ValleyFlow Flow;
    public readonly Wall? Wall;
    public void Step(){Wall?.Step();World.Step();}
    // A smooth dogleg. Coordinates of the outside wall follow the same curve in the page.
    public static float Bend(float z)
    {
        float u=Clamp((-z-16)/80,0,1);
        return 12*u*u*(3-2*u);
    }
    public static int CellAt(float x,float z) => (int)((Exit-z)*2)*Across+(int)((x-Bend(z))*2+28);

    public Valley(Options config)
    {
        int n=config.Count;
        Rows=2*(150+(n+189)/190);
        int cells=Rows*Across;
        var b=new FastWorldBuilder();
        P=new(b.Table("runner",n)); G=new(b.Table("grass",cells));
        if(config.Wall)Wall=new(b);
        Flow=new(P,G,n,Wall);
        b.System("drift",P.Table,Flow,[P.Seed,P.Size,G.Time],[]);
        b.System("bed",P.Table,Flow.Bed,[],[]);
        b.System("join",P.Table,Flow.Join,[],[]);
        b.System("fold",P.Table,Flow.Settle,Wall==null?[P.Phase,P.Size,P.Z,G.Time]:[P.Seed,P.Phase,P.Size,P.Z,G.Time],
            [P.X,P.Y,P.Z,P.Dx,P.Pitch,P.Rate,P.Phase,P.Skin]);
        b.System("graze",G.Table,new Graze(G,P,cells),[P.X,P.Y,P.Z,G.Left,G.Press,G.Traffic,G.Time],
            [G.Left,G.Press,G.Traffic,G.Time]);
        World=b.Build(config.Threads);
        for (int i=0;i<cells;i++)
        {
            var e=World.Create(G.Table);
            float z=Exit-.25f-.5f*(i/Across);
            if(Wall!=null && z> -12 && i%Across is >4 and <51){
                float x=Abs(.5f*(i%Across)-13.75f);
                float tuft=z>.6f && (x>2.3f+.8f*Abs(z-2) || x>1.25f && z<2.6f) ? Noise(i+417) : 0;
                World.Set(e,G.Left,tuft>.61f?.72f*tuft:.022f);
            }
            World.Set(e,G.Z,z); World.Set(e,G.X,.5f*(i%Across)-13.75f+Bend(z));
        }
        Wall?.Seed(World);Flow.Seed(World,n);
        var start=World.Save();
        World.Step(); World.Load(start);
    }

    public FastRenderBridge Render()
    {
        var L=FastInterpolation.Linear; var C=FastInterpolation.Current;
        List<FastRenderKind> kinds=[
            new FastRenderKind(0,"runner",P.Table,new FastRenderPose(P.X,P.Y,P.Z)){
                Attributes=[new FastRenderAttribute("fur",[P.Phase,P.Size,P.Seed,P.Skin],[FastInterpolation.Cyclic(1),C,C,C]),
                    new FastRenderAttribute("heading",[P.Dx,P.Family,P.Rate,P.Pitch],[L,C,L,L])]},
            new FastRenderKind(1,"grass",G.Table,new FastRenderPose(G.X,G.Y,G.Z)){
                Attributes=[new FastRenderAttribute("field",[G.Left,G.Press,G.Traffic,G.Time],[L,L,L,L])]}
        ];
        if(Wall!=null)kinds.Add(Wall.Kind);
        return new(World,kinds.ToArray());
    }

#if !HERD_WASM
    public static int Run(Options config)
    {
        if(config.Output!=null) return config.Wall?WallTest.Run(config):ValleyTest.Run(config);
        using var valley=new Valley(config);
        using var bridge=valley.Render();
        bridge.WriteThreads=int.Min(4,config.Threads);
        return JsGame.Run(config.Host.ToArray(),new JsGameOptions {
            Title="草の谷", HtmlUi=false, TicksPerSecond=Hz,
            Setup=ctx=>{
                bridge.Rebuild(); ctx.ExposeEcs(bridge);
                ctx.SetGlobal("valleyMode","1");
                if(config.Wall)ctx.SetGlobal("wallMode","1");
                ctx.SetGlobal("pigDimensions",FormattableString.Invariant($"{Width},{Height},{Length}"));
                ctx.SetGlobal("pigProfile",Profile.Encode());
                ctx.SetGlobal("pigCapacity",config.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            },
            Step=ctx=>{valley.Step();bridge.Snapshot();},
            AfterStep=ctx=>bridge.Sync(), BeforeFrame=(ctx,alpha)=>bridge.Write(alpha),
            StepWorkerAllocatedBytes=()=>valley.World.WorkerAllocatedBytes
        });
    }
#endif
    public void Dispose()=>World.Dispose();
}

sealed class Graze(Sward g,Runners p,int cells) : IFastSystem
{
    readonly int[] load=new int[cells];
    readonly float[] peak=new float[cells];
    public void Prepare(in FastSystemContext c)
    {
        Array.Clear(load); Array.Clear(peak); var y=c.Read(p.Y);
        var x=c.Read(p.X); var z=c.Read(p.Z);
        for(int i=0;i<x.Length;i++){
            int cell=Valley.CellAt(x[i],z[i]);
            load[cell]++;
            peak[cell]=Max(peak[cell],y[i]);
        }
    }
    public void Run(in FastChunk c)
    {
        var old=c.Read(g.Left); var bent=c.Read(g.Press); var tracks=c.Read(g.Traffic);
        var left=c.Write(g.Left); var press=c.Write(g.Press); var traffic=c.Write(g.Traffic);
        float time=c.Read(g.Time)[0]+Dt;
        c.Write(g.Time).Fill(time);
        for(int k=0;k<c.Count;k++)
        {
            int i=c.Start+k, n=load[i];
            // The low turn bites first. The rest of the track consumes the stems.
            left[k]=Max(0,old[i]-1.08f*Dt*n);
            int behind=i+Valley.Across;
            float next=behind<cells ? Min(.73f,.37f*load[behind]) : 0;
            float force=Max(next,Min(1,.91f*n));
            press[k]=bent[i]+(force-bent[i])*(force>bent[i]?.55f:.045f);
            traffic[k]=tracks[i]+.14f*(Min(.65f,.28f*n)+.33f*peak[i]-tracks[i]);
        }
    }
}
