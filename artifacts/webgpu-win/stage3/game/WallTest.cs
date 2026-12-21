using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

static class WallTest
{
    const int End=10*Hz;
    static string Hash(byte[] state)=>Convert.ToHexString(SHA256.HashData(state));
    public static int Run(Options config){
        using var v=new Valley(config);
        var a=v.Wall!;var w=v.World;var p=v.P;var g=v.G;
        var path=config.Output!;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var frames=Environment.GetEnvironmentVariable("GUINEA_WALL_FRAMES");
        bool allFrames=Environment.GetEnvironmentVariable("GUINEA_WALL_ALL")=="1";
        var hashes=new List<string>();var saves=new List<byte[]>();var progress=new List<object>();
        var elapsed=new float[End];
        var initial=a.Stones.Select(r=>a.Physics.GetPose(r.Id)).ToArray();
        int moved=0,initialSleep=0,asleep=0,fallen=0,inside=0,nonFinite=0,countDelta=0;
        long bytes=0;var allocations=new List<object>();
        float fastest=0,low=0,side=0,collapse=0;
        int worstTick=0;
        // Independent broad phase for the stone centre vs torso ellipsoid test.
        var head=new int[112*160];var next=new int[config.Count];
        for(int tick=0;tick<=End;tick++){
            if(tick>0){
                long before=GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes;
                long start=Stopwatch.GetTimestamp();
                v.Step();
                float ms=elapsed[tick-1]=(Stopwatch.GetTimestamp()-start)*1000f/Stopwatch.Frequency;
                long delta=GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes-before;
                bytes+=delta;if(delta!=0)allocations.Add(new {tick,delta});
                int burst=a.When(Signal.Breach);
                if(burst>0 && tick-burst<2*Hz && ms>collapse){collapse=ms;worstTick=tick;}
            }
            var x=w.Current(p.X);var y=w.Current(p.Y);var z=w.Current(p.Z);
            var seed=w.Current(p.Seed);var size=w.Current(p.Size);var pitch=w.Current(p.Pitch);var skin=w.Current(p.Skin);
            var dx=w.Current(p.Dx);var family=w.Current(p.Family);var rate=w.Current(p.Rate);var phase=w.Current(p.Phase);
            var left=w.Current(g.Left);var press=w.Current(g.Press);var tracks=w.Current(g.Traffic);
            countDelta=int.Max(countDelta,int.Abs(x.Length-config.Count));
            Array.Clear(head);
            float front=-99,peak=0;
            for(int i=0;i<x.Length;i++){
                if(!IsFinite(x[i]+y[i]+z[i]+seed[i]+size[i]+pitch[i]+skin[i]+dx[i]+family[i]+rate[i]+phase[i]))nonFinite++;
                front=Max(front,z[i]);
                if(z[i]<-7 || z[i]>30)continue;
                if(Abs(z[i])<2)peak=Max(peak,y[i]+Height*size[i]);
                int k=(int)(x[i]*4+56)+112*(int)(z[i]*4+32);
                next[i]=head[k];head[k]=i+1;
            }
            for(int i=0;i<left.Length;i++)if(!IsFinite(left[i]+press[i]+tracks[i]))nonFinite++;
            asleep=fallen=0;
            for(int j=0;j<a.Stones.Length;j++){
                var r=a.Stones[j];var pose=a.Physics.GetPose(r.Id);var c=pose.Position;
                var velocity=a.Physics.GetVelocity(r.Id);
                if(!IsFinite(c.X+c.Y+c.Z+pose.Rotation.LengthSquared()+velocity.Linear.LengthSquared()+velocity.Angular.LengthSquared()))nonFinite++;
                if(tick<=128 && pose!=initial[j])moved++;
                if(a.Physics.GetSleepState(r.Id).Asleep)asleep++;
                if(Abs(c.Z)>.36f || c.Y<r.Start.Y-.19f)fallen++;
                fastest=Max(fastest,Sqrt(velocity.Linear.LengthSquared()));
                var h=Wall.Extent(pose.Rotation,r.Radii);
                low=Min(low,c.Y-h.Y);side=Max(side,Abs(c.X)+h.X-12);
                if(c.Z< -6.5f || c.Z>29.5f)continue;
                int cell=(int)(c.X*4+56)+112*(int)(c.Z*4+32);
                bool hit=false;
                for(int b=cell-112;b<=cell+112;b+=112)
                for(int k=b-1;k<=b+1;k++)
                for(int i=head[k]-1;i>=0;i=next[i]-1){
                    float ex=x[i]-c.X,ez=z[i]-c.Z,ey=y[i]+.06f*size[i]-c.Y;
                    if(Abs(ex)>.15f || Abs(ez)>.15f || Abs(ey)>.15f)continue;
                    float inv=1/Sqrt(1+dx[i]*dx[i]);
                    float along=(ex*dx[i]+ez)*inv;
                    float u=(ex-dx[i]*ez)*inv/(.5f*Width);
                    float d=(along*Cos(pitch[i])+ey*Sin(pitch[i]))/(.5f*Length);
                    float e=(ey*Cos(pitch[i])-along*Sin(pitch[i]))/(.5f*Height);
                    if(u*u+d*d+e*e<size[i]*size[i])hit=true;
                }
                if(hit)inside++;
            }
            if(tick==0)initialSleep=asleep;
            if(tick%32==0)progress.Add(new {tick,front,peak,a.Pressure,a.Opening,fallen,asleep,inside});
            if(frames!=null && (tick is 0 or 128 or 192 or 224 or 256 or 288 or 320 or 352 or 368 or 384 or 400 or 416 or 448 or 512 or 544 or 640 || allFrames)){
                using var file=File.Create(Path.Combine(frames,$"tick{tick}.bin"));
                void Write(ReadOnlySpan<float> values)=>file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
                Write(x);Write(y);Write(z);Write(dx);Write(family);Write(phase);
                Write(size);Write(seed);Write(rate);Write(pitch);Write(skin);
                Write(left);Write(press);Write(tracks);
                foreach(var col in a.Columns)Write(w.Current(col));
            }
            if(config.Resume && tick is 289 or 387)saves.Add(a.Save(w));
            if(tick>0 && tick%Hz==0)hashes.Add(Hash(a.Save(w)));
        }
        // Exercise the real bridge independently of the CPU preview and step timer.
        using(var bridge=v.Render()){
            bridge.Rebuild();bridge.Snapshot();bridge.Sync();bridge.Write(.5f);
        }
        bool? match=null;
        foreach(var save in saves){
            using var copy=new Valley(config);var wall=copy.Wall!;
            wall.Load(copy.World,save);
            match=(match??true) && Hash(wall.Save(copy.World))==Hash(save);
            while(wall.Tick<End){
                copy.Step();
                if(wall.Tick%Hz==0)match&=Hash(wall.Save(copy.World))==hashes[wall.Tick/Hz-1];
            }
        }
        Array.Sort(elapsed);
        var result=new {scene="wall",count=config.Count,threads=config.Threads,hz=Hz,ticks=End,
            medianMs=elapsed[319],p95Ms=elapsed[607],maxMs=elapsed[639],collapseMaxMs=collapse,worstTick,allocatedBytes=bytes,
            countDelta,nonFinite,stones=a.Stones.Length,initialSleep,movedFirst128=moved,a.PressStart,
            events=a.Events.Take(a.EventCount).Select(e=>new {name=e.Name.ToString(),tick=e.Tick,other=e.Other}),
            fallen,fastest,asleep,sleepFraction=asleep/(float)a.Stones.Length,stoneCentreInsideTicks=inside,
            minBottom=low,maxSideOverlap=side,sha256=hashes,resumeTicks=config.Resume?new[]{289,387}:Array.Empty<int>(),resumeMatches=match,progress,allocations};
#if !HERD_WASM
        File.WriteAllText(path,JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
#endif
        return match==false || moved+inside+nonFinite+countDelta>0 || a.EventCount!=3 || initialSleep!=a.Stones.Length || fallen==0 || asleep!=a.Stones.Length || low<-.02f || side>.02f?1:0;
    }
}
