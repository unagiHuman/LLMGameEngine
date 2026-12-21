using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Valley;

namespace GuineaHerd;

static class ValleyTest
{
    const int End=10*Hz, Checkpoint=397;
    static string Hash(byte[] state)=>Convert.ToHexString(SHA256.HashData(state));

    sealed class Audit(Valley valley)
    {
        readonly int[] bins=new int[401],speed=new int[2401],bite=new int[1001],gap=new int[1001];
        readonly int[] heads=new int[valley.Rows*148],next=new int[valley.World.Count(valley.P.Table)];
        readonly float[] height=new float[valley.Rows*Across];
        readonly float[] oldSkin=new float[valley.World.Count(valley.P.Table)];
        public int MinRaised=int.MaxValue,MaxRaised;
        public int Outside,Below,NonFinite,MinCount=int.MaxValue,MaxCount,ScreenTicks,Covered,Ascents,Descents;
        public float WidthM,LengthM,MaxHeight,MaxBite,MaxGap;
        public readonly List<object> Progress=[];
        public readonly List<object> Steps=[];
        static int Q(int[] hist,int pc){
            long left=((long)hist.Sum()*pc+99)/100;
            for(int i=0;i<hist.Length;i++)if((left-=hist[i])<=0)return i;
            return hist.Length-1;
        }
        static object Distribution(int[] hist,float unit,float maximum,int bias=0)=>new {samples=hist.Sum(),
            p10=(Q(hist,10)-bias)*unit,median=(Q(hist,50)-bias)*unit,p90=(Q(hist,90)-bias)*unit,p99=(Q(hist,99)-bias)*unit,max=maximum};
        public object Thickness=>Distribution(bins,.01f,MaxHeight);
        public object Speed=>Distribution(speed,.01f,topSpeed,1200);
        public object Penetration=>Distribution(bite,.001f,MaxBite);
        public object SupportGap=>Distribution(gap,.001f,MaxGap);
        float topSpeed;
        // Optional raw bridge columns for the offline views. Never part of World.Step.
        static readonly string? Frames=Environment.GetEnvironmentVariable("GUINEA_VALLEY_FRAMES");
        public void Observe(int tick)
        {
            var w=valley.World;var p=valley.P;var g=valley.G;
            int n=w.Count(p.Table);
            MinCount=int.Min(n,MinCount);MaxCount=int.Max(n,MaxCount);
            var x=w.Current(p.X);var z=w.Current(p.Z);var y=w.Current(p.Y);
            var oldZ=w.Previous(p.Z);var size=w.Current(p.Size);
            var skin=w.Current(p.Skin);var pitch=w.Current(p.Pitch);var dx=w.Current(p.Dx);
            int raised=valley.Flow.RaisedStrands(skin);
            MinRaised=int.Min(MinRaised,raised);MaxRaised=int.Max(MaxRaised,raised);
            var phase=w.Current(p.Phase);var rate=w.Current(p.Rate);var family=w.Current(p.Family);var seed=w.Current(p.Seed);
            var left=w.Current(g.Left);var press=w.Current(g.Press);var tracks=w.Current(g.Traffic);
            if(Frames!=null && (tick is 0 or 160 || tick>=288 && tick%8==0)){
                using var file=File.Create(Path.Combine(Frames,$"tick{tick}.bin"));
                void Write(ReadOnlySpan<float> values)=>file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
                Write(x);Write(y);Write(z);Write(dx);Write(family);Write(phase);
                Write(size);Write(seed);Write(rate);Write(pitch);Write(skin);
                Write(left);Write(press);Write(tracks);
            }
            float t=tick*Dt,front=-10000,tail=10000,min=100,max=-100;
            float travel=(ValleyFlow.Advance(t)-ValleyFlow.Advance(t-Dt))*Hz;
            if(tick>=5*Hz)Steps.Add(new {tick,travel,origin=ValleyFlow.Start+ValleyFlow.Advance(t),
                leftZ=valley.Flow.ShoulderZ(-1),rightZ=valley.Flow.ShoulderZ(1)});
            bool sample=tick%8==0;
            if(sample){Array.Clear(height);Array.Clear(heads);}
            for(int i=0;i<left.Length;i++)if(!IsFinite(left[i]+press[i]+tracks[i]))NonFinite++;
            for(int i=0;i<n;i++){
                float u=x[i]-Bend(z[i]);
                if(!IsFinite(u+y[i]+z[i]+pitch[i]+skin[i]+dx[i]+size[i]+phase[i]+rate[i]+family[i]+seed[i])){NonFinite++;continue;}
                if(y[i]<0)Below++;
                if(Abs(u)+.14f>12.25f || z[i]>=Exit || z[i]<=Exit-.5f*valley.Rows)Outside++;
                front=Max(front,z[i]);tail=Min(tail,z[i]);min=Min(min,u);max=Max(max,u);
                if(tick>0){
                    if(skin[i]<0 && oldSkin[i]>0)Descents++;
                    if(skin[i]>0 && oldSkin[i]<0)Ascents++;
                    if(skin[i]>.5f && oldSkin[i]>.5f){
                        float v=(z[i]-oldZ[i])*Hz-travel;
                        speed[(int)Clamp(100*v+1200.5f,0,2400)]++;topSpeed=Max(topSpeed,v);
                    }
                }
                oldSkin[i]=skin[i];
                if(!sample)continue;
                int cell=CellAt(x[i],z[i]);
                height[cell]=Max(height[cell],y[i]+Height*size[i]);
                int b=(int)((Exit-z[i])*3)*96+(int)((x[i]+14)*2.5f);
                next[i]=heads[b];heads[b]=i+1;
            }
            WidthM=Max(WidthM,max-min+Width);LengthM=Max(LengthM,front-tail+Length);
            if(tick>=160 && tick<=288){
                ScreenTicks++;
                for(int r=Exit*2+2; r<valley.Rows && Exit-.5f*r>front+.65f;r++){
                    int j=0;
                    while(j<Across && left[r*Across+j]>.999f && press[r*Across+j]<.001f)j++;
                    if(j==Across){Covered++;break;}
                }
            }
            if(!sample)return;
            float peak=0,west=0,east=0;
            for(int i=0;i<height.Length;i++){
                float h=height[i];if(h==0)continue;
                float d=ValleyFlow.Start+ValleyFlow.Advance(t)-(Exit-.25f-.5f*(i/Across));
                if(d>0 && d<48)bins[int.Min(400,(int)(100*h+.5f))]++;
                peak=Max(peak,h);
                if(d<7){
                    float u=(i%Across)*.5f-13.75f;
                    if(u< -1)west+=h;else if(u>1)east+=h;
                }
            }
            MaxHeight=Max(MaxHeight,peak);
            // One sample per animal, worst torso intrusion and closest bearing
            // under either axle. Include the hidden riders in both measures.
            for(int i=0;i<n;i++){
                int b=(int)((Exit-z[i])*3)*96+(int)((x[i]+14)*2.5f);
                float nearest=1,support=Max(0,y[i]-.083f*Abs(Sin(pitch[i])));
                for(int row=b-96;row<=b+96;row+=96)
                for(int k=row-1;k<=row+1;k++)
                for(int j=heads[k]-1;j>=0;j=next[j]-1){
                    if(i==j)continue;
                    float a=x[j]-x[i],c=z[j]-z[i],dy=y[j]-y[i];
                    if(Abs(a)>.19f || Abs(c)>.31f || Abs(dy)>.23f)continue;
                    float s=(size[i]+size[j])*.5f;
                    float du=a/Width,dv=c/Length,dh=(dy+.5f*Height*(size[j]-size[i]))/Height;
                    nearest=Min(nearest,(du*du+dv*dv+dh*dh)/(s*s));
                    if(dy<-.05f && Abs(a)<.108f && Abs(c)<.211f)
                        support=Min(support,Max(0,-dy-Height*size[j]+pitch[i]*Clamp(c,-.07f,.07f)));
                }
                float grip=Clamp((Abs(pitch[i])-.12f)/.32f,0,1);
                float extend=.05f+.077f*grip*grip*(3-2*grip);
                float bearing=Clamp((y[i]-.02f)/.08f,0,1);
                support=Max(0,support-extend*Length*size[i]*bearing*bearing*(3-2*bearing)*Cos(pitch[i]));
                float intrusion=1-Sqrt(nearest);
                bite[(int)Clamp(1000*intrusion+.5f,0,1000)]++;
                gap[(int)Clamp(1000*support+.5f,0,1000)]++;
                MaxGap=Max(MaxGap,support);MaxBite=Max(MaxBite,intrusion);
            }
            long eaten=0;
            for(int i=0;i<left.Length;i++)eaten+=(long)((1-left[i])*1048576+.5f);
            Progress.Add(new {seconds=t,frontZ=front,rearZ=tail,width=max-min+Width,peak,west,east,eatenM2=eaten/4194304f,leftM2=left.Length*.25f-eaten/4194304f});
        }
    }

    public static int Run(Options config)
    {
        string path=config.Output!;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var hashes=new List<string>(); var resumed=new List<string>();
        byte[]? checkpoint=null;
        bool? resumeMatches=null;
        long bytes=0;
        var elapsed=new float[End];
        Audit audit;
        using(var v=new Valley(config))
        {
            var w=v.World;
            audit=new(v);
            for(int i=0;i<=End;i++)
            {
                if(i>0)
                {
                    long before=GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes;
                    long start=Stopwatch.GetTimestamp();
                    w.Step();
                    elapsed[i-1]=(Stopwatch.GetTimestamp()-start)*1000f/Stopwatch.Frequency;
                    bytes+=GC.GetAllocatedBytesForCurrentThread()+w.WorkerAllocatedBytes-before;
                }
                audit.Observe(i);
                if(config.Resume && i==Checkpoint) checkpoint=w.Save();
                if(i>0 && i%Hz==0) hashes.Add(Hash(w.Save()));
            }
        }
        if(checkpoint!=null)
        {
            using var copy=new Valley(config);
            var w=copy.World; w.Load(checkpoint);
            bool same=w.Tick==Checkpoint && Hash(w.Save())==Hash(checkpoint);
            while(w.Tick<End)
            {
                w.Step();
                if(w.Tick%Hz!=0) continue;
                string hash=Hash(w.Save()); resumed.Add(hash); same&=hash==hashes[(int)w.Tick/Hz-1];
            }
            resumeMatches=same;
        }
        Array.Sort(elapsed);
        var result=new {
            scene="valley",count=config.Count,threads=config.Threads,hz=Hz,ticks=End,
            medianMs=elapsed[319],p95Ms=elapsed[607],maxMs=elapsed[639],allocatedBytes=bytes,
            countDelta=int.Max(config.Count-audit.MinCount,audit.MaxCount-config.Count),minCount=audit.MinCount,maxCount=audit.MaxCount,
            nonFinite=audit.NonFinite,outside=audit.Outside,belowGround=audit.Below,
            widthM=audit.WidthM,lengthM=audit.LengthM,thicknessM=audit.Thickness,
            surfaceRelativeMps=audit.Speed,ascents=audit.Ascents,descents=audit.Descents,
            penetrationFraction=audit.Penetration,footGapM=audit.SupportGap,
            minRaisedStrands=audit.MinRaised,maxRaisedStrands=audit.MaxRaised,
            coveredTicks=audit.Covered,screenTicks=audit.ScreenTicks,grass=audit.Progress,shoulders=audit.Steps,
            hashInterval=Hz,sha256=hashes,resumeTick=config.Resume?Checkpoint:0,resumeMatches,resumedSha256=resumed
        };
#if !HERD_WASM
        File.WriteAllText(path,JsonSerializer.Serialize(result,new JsonSerializerOptions {WriteIndented=true}));
#endif
        return resumeMatches==false || audit.MinCount!=config.Count || audit.MaxCount!=config.Count ||
            audit.Outside+audit.Below+audit.NonFinite>0 || audit.Covered!=audit.ScreenTicks ? 1:0;
    }
}
