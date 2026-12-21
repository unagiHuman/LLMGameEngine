using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Pasture;
namespace GuineaHerd;

sealed class RunAudit
{
    readonly List<object> shots=[],flight=[],pages=[];
    Chapter page=Chapter.Run;
    float paused;int selected=-1;int moving32,firstMoving;
    object? score;
    int riverIn,riverOut;
    readonly List<float>[] times=[[],[],[]];
    StrideAudit? strides;
    int startMode,prevMode,prevFlight,prevLatch,prevBurst;
    int bridges,balls,unsupported,contacts;
    float rolled,lastAngle,rollError,flightError,launchSpeed,launchY,launchZ,launchVy,launchV;
    float maxHeight;
    readonly List<int> framesOut=[];
    readonly int[] bins=new int[482*2402],next=new int[Count];
    readonly float[] floor=new float[Count];
    float beforeX,beforeZ;
    int bad,below,outside,deep,samples,balance,first=-1,turn=-1,reversed=-1;
    float step,gap,peak,landedGap,eyeDistance=100;int airborne,insideEye;int gapTick,stepTick;
    readonly List<object> diary=[];
    readonly string? frames=Environment.GetEnvironmentVariable("GUINEA_RUN_FRAMES");
    void Observe(Pasture g,int tick){
        var w=g.W;var p=g.P;var h=g.H;var a=g.A;
        var x=w.Current(p.X);var z=w.Current(p.Z);var y=w.Current(p.Y);
        var px=w.Previous(p.X);var pz=w.Previous(p.Z);var py=w.Previous(p.Y);
        var size=w.Current(p.Size);var dir=w.Current(p.Dx);
        if(tick>0){
            float actual=g.Initial+g.Get(h.GrassGain)+g.Get(h.SheepGain)+g.Get(h.CowGain)+g.Get(h.Rescue)-g.Get(h.Water)-g.Get(h.Fall);
            if(g.N!=actual)balance++;
        }
        if(tick==384){beforeX=g.Get(h.U);beforeZ=g.Get(h.V);}
        if(tick>384 && turn<0 && beforeX*g.Get(h.U)+beforeZ*g.Get(h.V)<.9962f)turn=tick-384;
        if(tick>1280 && reversed<0 && g.Get(h.V)>.99f && g.Get(h.Speed)>=5.4f)reversed=tick-1280;
        var age=w.Current(a.Age);
        for(int i=0;i<Animals;i++){
            if(i<Sheep && first<0 && age[i]>0)first=tick;
            float ax=w.Current(a.X)[i],az=w.Current(a.Z)[i],ay=w.Current(a.Y)[i];
            if(!IsFinite(ax+az+ay+age[i]))bad++;
            if(Abs(ax)>60 || az< -470 || az>130)outside++;
            if(ay<g.Land.Y(ax,az))below++;
        }
        int mode=(int)g.Get(h.Mode);float air=g.Get(h.Air),latch=g.Get(h.Latch),burst=g.Get(h.Burst);
        bool sample=tick%16==0 && mode==0 && burst==0 && g.Get(h.Z)>-120;
        if(sample)Array.Clear(bins);
        float ex=g.Get(h.EyeX),ey=g.Get(h.EyeY),ez=g.Get(h.EyeZ),highest=0;
        for(int i=0;i<g.N;i++){
            if(!IsFinite(x[i]+y[i]+z[i]+size[i]+dir[i]))bad++;
            if(Abs(x[i])>59.86f || z[i]< -469.86f || z[i]>129.86f)outside++;
            floor[i]=g.Land.Y(x[i],z[i]);
            if(y[i]<floor[i]-.001f && !Land.Water(x[i],z[i]) && !Land.Void(z[i]) && w.Current(g.Drift)[i]==0 && g.Get(h.Mode)==0 && g.Get(h.Burst)==0)below++;
            if(mode==0 && burst==0 && size[i]>=.7f){
                float cx=x[i]-ex,cz=z[i]-ez,cy=y[i]+.06f-ey;
                float d=cx*cx+cy*cy+cz*cz;
                if(d<eyeDistance)eyeDistance=d;
                if(d<.25f)insideEye++;
            }
            highest=Max(highest,y[i]-floor[i]);
            if(mode==0 && burst==0 && tick>0 && (tick==1 || g.Get(h.Clock)>Dt)){
                float dx=x[i]-px[i],dy=y[i]-py[i],dz=z[i]-pz[i];
                float distance=Sqrt(dx*dx+dy*dy+dz*dz);if(distance>step){step=distance;stepTick=tick;}
            }
            if(sample){
                int b=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);
                next[i]=bins[b];bins[b]=i+1;
            }
        }
        peak=Max(peak,highest);
        if(sample){
            var ax=w.Current(a.X);var az=w.Current(a.Z);
            for(int i=0;i<g.N;i++){
                if(size[i]<.7f)continue;
                int b=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);
                float support=y[i]-floor[i],u=Sin(dir[i]),v=-Cos(dir[i]);
                bool hit=false;
                for(int l=b-482;l<=b+482;l+=482)
                for(int k=l-1;k<=l+1;k++)
                for(int j=bins[k]-1;j>=0;j=next[j]-1){
                    if(i==j)continue;
                    float dx=x[j]-x[i],dz=z[j]-z[i],dy=y[j]-y[i];
                    if(Abs(dx)>.25f || Abs(dz)>.25f || Abs(dy)>.39f)continue;
                    float across=dx*v-dz*u,along=dx*u+dz*v;
                    if(dy<-.04f && Abs(across)<.11f && Abs(along)<.21f)support=Min(support,-dy-.12f*size[j]);
                    float radius=.25f*(size[i]+size[j]);
                    float du=across/Width,dv=along/Length,dh=dy/Height+.5f*(size[j]-size[i]);
                    if(du*du+dv*dv+dh*dh<radius*radius && size[j]>=.7f)hit=true;
                }
                if(hit)deep++;
                samples++;if(w.Current(g.Jump)[i]!=0)airborne++;
                if(support>landedGap || support>gap){
                    for(int j=0;j<Animals;j++)if(age[j]>0 && age[j]<Escape.Duration(j)){
                        float dx=ax[j]-x[i],dz=az[j]-z[i];
                        if(dx*dx+dz*dz<(j<Sheep?1.2f:2.72f))support=0;
                    }
                    if(w.Current(g.Jump)[i]==0){
                        if(support>landedGap){
                            landedGap=support;
                            if(support>.08f)Console.WriteLine($"standing gap {support} tick={tick} i={i} x={x[i]} y={y[i]} z={z[i]} carrier={g.Support(i)} change={y[i]-py[i]} back={w.Current(g.Back)[i]}");
                        }
                    }
                    if(support>gap){
                        gap=support;gapTick=tick;
                        if(gap>.107f && i>0)Console.WriteLine($"gap {gap} tick={tick} i={i} x={x[i]} y={y[i]} z={z[i]} prev={x[i-1]},{y[i-1]},{z[i-1]}");
                    }
                }
            }
        }
        if(tick>0)strides?.Observe(g,tick,bins,next);
        int elapsed=tick-startMode;
        bool snap=tick==0 || tick==192 || tick==384 || first>=0 && tick==first+26 || tick==2560 || tick==2635 || tick==3584;
        if(g.Page!=page || g.Get(g.J.Pause)!=paused || g.Cut || tick==0){
            page=g.Page;paused=g.Get(g.J.Pause);snap=true;
            pages.Add(new{tick,page=page.ToString(),paused,g.Cut,time=g.Get(h.Clock),g.N});
            if(page is Chapter.Results or Chapter.Lost)score=new{tick,g.N,area=g.Get(g.J.Area),sheep=g.Get(h.Sheep),cows=g.Get(h.Cows),time=g.Get(g.J.Seconds),water=g.Get(h.Water),fall=g.Get(h.Fall)};
        }
        if(g.Get(h.Z)<=-118 && riverIn==0)riverIn=tick;
        if(g.Get(h.Z)<=-158 && riverOut==0)riverOut=tick;
        if(tick==1 || tick==32){
            int moved=0;
            for(int i=0;i<g.Initial && i<g.N;i++)if(Abs(g.W.Current(g.Vx)[i])+Abs(g.W.Current(g.Vz)[i])>.01f)moved++;
            if(tick==1)firstMoving=moved;else moving32=moved;
        }
        if((g.Page==Chapter.Results && g.Get(g.J.Time)==3) || tick==64 && g.Page==Chapter.Title ||
            selected!=(int)g.Get(g.J.Hint) || mode==2 && elapsed==200)snap=true;
        selected=(int)g.Get(g.J.Hint);
        if(strides!=null)snap=tick==130 || tick==274 || tick>=144 && tick<=256 && tick%16==0 || tick>=192 && tick<=199;
        if(mode!=prevMode){
            startMode=tick;elapsed=0;if(mode==1)bridges++;if(mode==2)balls++;
            shots.Add(new{tick,mode,z=g.Get(h.Z)});snap=true;
        }
        if(mode==1){
            if(bridges==1 && (elapsed%10==0 && elapsed<80 || elapsed==92 || elapsed==134 || elapsed==170 || elapsed==194))snap=true;
            if(latch>0 && prevLatch==0){shots.Add(new{tick,span=g.Get(h.Span),x=g.Get(h.X),z=g.Get(h.Z)});snap=true;}
            if(g.Get(h.Age)>.59f && tick%4==0)Supports(g);
        }
        if(mode==2){
            if(elapsed%7==0 && elapsed<=49 || elapsed==139 || elapsed==298)snap=true;
            if(air==0){
                if(elapsed==0)rolled=lastAngle=0;
                float spin=g.Get(h.Angle);rolled+=(spin-lastAngle)*g.Get(h.Radius);lastAngle=spin;
                rollError=Max(rollError,Abs(g.Get(h.Walk)-rolled));
            }
            if(air>0 && prevFlight==0){
                launchY=g.Get(h.Y);launchZ=g.Get(h.Z);launchVy=g.Get(h.Vy);launchSpeed=g.Get(h.Speed);launchV=g.Get(h.V);
                shots.Add(new{tick,launchSpeed,launchY,launchZ,launchVy,launchV});snap=true;
            }
            if(air>0 && ((int)(air*Hz) is 20 or 64 or 105 or 145 or 176))snap=true;
        }
        if(prevFlight>0 && air==0){
            float seconds=(launchVy+Sqrt(Max(0,launchVy*launchVy+19.62f*(launchY-g.Get(h.Y)))))/9.81f;
            float predicted=-launchV*launchSpeed*seconds,actual=launchZ-g.Get(h.Z);
            flightError=Max(flightError,Abs(predicted-actual));flight.Add(new{tick,seconds,predicted,actual});snap=true;
        }
        if(burst>0 && prevMode==2)prevBurst=tick;
        if(prevBurst>0 && (tick-prevBurst is 7 or 22 or 45 or 70))snap=true;
        prevMode=mode;prevFlight=air>0?1:0;prevLatch=latch>0?1:0;
        maxHeight=Max(maxHeight,g.Get(h.Y));
        if(tick%64==0 || tick%8==0 && tick>=384 && tick<=440)diary.Add(new {tick,x=g.Get(h.X),z=g.Get(h.Z),u=g.Get(h.U),v=g.Get(h.V),speed=g.Get(h.Speed),highest,mode,water=g.Get(h.Water),fall=g.Get(h.Fall),g.N,grass=g.Get(h.Eaten),sheep=g.Get(h.Sheep),cows=g.Get(h.Cows)});
        if(frames==null)return;
        if(tick==0)File.WriteAllText(Path.Combine(frames,"current.txt"),River.Data);
        if(tick==0)File.WriteAllText(Path.Combine(frames,"land.txt"),g.Land.Encode());
        if(!snap)return;
        framesOut.Add(tick);
        using var file=File.Create(Path.Combine(frames,$"tick{tick}.bin"));
        file.Write(BitConverter.GetBytes(g.N));
        foreach(var col in new[]{p.X,p.Y,p.Z,p.Phase,p.Size,p.Seed,p.Skin,p.Dx,p.Family,p.Rate,p.Pitch,g.Stride,g.Lead,g.Side,g.Back,
            g.G.X,g.G.Y,g.G.Z,g.G.Left,g.G.Y,g.G.X,g.G.Z,
            a.X,a.Y,a.Z,a.U,a.V,a.Gait,a.Head,a.Age,a.Seed,a.Rate,a.Fear,
            h.X,h.Y,h.Z,h.Yaw,h.Tilt,h.Zoom,h.Auto,h.Clock,h.Speed,h.Catch,h.Hidden,h.Mode,h.Age,h.Energy,h.Radius,h.Span,h.Reach,h.Latch,h.Pull,
            h.Air,h.Burst,h.U,h.V,h.OriginX,h.OriginZ,h.Heading,h.Shatter,h.EyeX,h.EyeY,h.EyeZ,h.Auto}.Concat(g.Dam.Col).Concat(g.J.Columns))
            file.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(w.Current(col)));
    }
    // Distance from a suspended body to the nearest neighbouring body.
    void Supports(Pasture g){
        var x=g.W.Current(g.P.X);var y=g.W.Current(g.P.Y);var z=g.W.Current(g.P.Z);
        Array.Clear(bins);
        for(int i=0;i<x.Length;i++){int b=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);next[i]=bins[b];bins[b]=i+1;}
        for(int i=0;i<x.Length;i++){
            if(!Land.Water(x[i],z[i]) && !Land.Void(z[i]) && y[i]-g.Land.Y(x[i],z[i])<=.2f)continue;
            int b=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);bool found=false;
            for(int l=b-964;l<=b+964 && !found;l+=482)
            for(int k=l-2;k<=l+2 && !found;k++)
            for(int j=bins[k]-1;j>=0;j=next[j]-1){
                if(i==j)continue;
                float dx=x[j]-x[i],dy=y[j]-y[i],dz=z[j]-z[i];
                if(dx*dx+dy*dy+dz*dz<=.32f*.32f){found=true;break;}
            }
            contacts++;if(!found){if(unsupported<8)Console.WriteLine($"unsupported {g.Get(g.H.Clock)} {i} {x[i]} {y[i]} {z[i]}");unsupported++;}
        }
    }
    static string Hash(Pasture g)=>Convert.ToHexString(SHA256.HashData(g.Save()));
    static object Stats(List<float> list){
        list.Sort();int n=list.Count;
        return new{n,median=n==0?0:list[n/2],p95=n==0?0:list[(int)(n*.95)],max=n==0?0:list[^1]};
    }
    public static int Run(Options o){
        Pasture Create()=>new(o.Threads,o.Start,false,o.From,o.Count,o.SimLod);
        using var g=Create();using var tape=new Tape(o);
        if(tape.Title)g.Title();
        using var bridge=g.Render();bridge.Rebuild();
        var camera=o.CameraTest!=null?new CameraAudit():null;
        camera?.Read(g,0,default);
        string[] sections=["grid","steer","prepare","feet","other","straight","turn","stop","restart","tour","graze","fail","play","feast","lost"];
        var segments=sections.Select(_=>new List<float>()).ToArray();
        void Cost(string name,float ms){
            segments[Array.IndexOf(sections,name)].Add(ms);
        }
        long visits=0,updates=0;var tiers=new long[3];var changes=new List<float>();var changed=new bool[Count];int changedCount=0;
        var a=new RunAudit();var inputs=new List<Command>();var hashes=new List<string>();
        var saves=new List<(int tick,byte[] state)>();var resumed=new List<object>();
        if(tape.Route=="stride")a.strides=new();
        int end=(tape.Route=="stride"?12:tape.Route=="graze"?40:tape.Route=="lost"?30:tape.Route=="feast"?220:135)*Hz;
        if(a.frames!=null)Directory.CreateDirectory(a.frames);
        a.Observe(g,0);bool bridgeSaved=false,ballSaved=false;int finish=0;
        var h=g.H;
        var longest=new List<(float ms,int tick,int mode,float age,float air,float burst,int gc,float setup,float simulation,float tally)>();
        using var audio=a.frames==null?null:new BinaryWriter(File.Create(Path.Combine(a.frames,"sound.bin")));
        var soundCols=g.J.Columns;
        bool again=false;
        for(int i=1;i<=end && !tape.Ended;i++){
            Command cmd=tape.Next(g,default);inputs.Add(cmd);
            int gc=GC.CollectionCount(0);long t=Stopwatch.GetTimestamp();g.Step(cmd,true);
            float cost=(Stopwatch.GetTimestamp()-t)*1000f/Stopwatch.Frequency;
            int m=(int)g.Get(h.Mode);a.times[m].Add(cost);
            camera?.Read(g,i,cmd);
            if(audio!=null){
                audio.Write((float)g.N);audio.Write(g.Get(h.Clock));audio.Write(g.Get(h.Z));audio.Write(g.Get(h.Speed));
                audio.Write((float)m);audio.Write(g.Get(h.Air));audio.Write(g.Get(h.Latch));audio.Write(g.Get(h.Burst));
                foreach(var col in soundCols)audio.Write(g.Get(col));
            }
            if(m==0 && !g.Frozen && !g.Cut){
                float Millis(long from,long to)=>(to-from)*1000f/Stopwatch.Frequency;
                visits+=g.Visits;updates+=g.Updates;
                Cost("grid",Millis(g.SetupEnd,g.GridEnd));Cost("steer",Millis(g.GridEnd,g.SteerEnd));
                Cost("prepare",Millis(g.SteerEnd,g.StageEnd));Cost("feet",Millis(g.StageEnd,g.FeetEnd));
                Cost("other",cost-Millis(g.SetupEnd,g.FeetEnd));
                Cost(tape.Route=="stride"?(i<=320?"straight":i<=480?"turn":i<=576?"stop":"restart"):tape.Route,cost);
                var now=g.W.Current(g.Detail);var prev=g.W.Previous(g.Detail);
                for(int j=0;j<g.N;j++){
                    tiers[now[j]]++;
                    if(i>1 && !changed[j] && now[j]!=prev[j]){changed[j]=true;changedCount++;}
                }
            }
            if(i%64==0){
                changes.Add(changedCount/(float)int.Max(1,g.N));changedCount=0;Array.Clear(changed);
            }
            if(longest.Count<10 || longest[^1].ms<cost){
                float setup=(g.SetupEnd-t)*1000f/Stopwatch.Frequency;
                float simulation=(g.SimulationEnd-g.SetupEnd)*1000f/Stopwatch.Frequency;
                longest.Add((cost,i,m,g.Get(h.Age),g.Get(h.Air),g.Get(h.Burst),GC.CollectionCount(0)-gc,setup,simulation,cost-setup-simulation));
                longest.Sort((a,b)=>b.ms.CompareTo(a.ms));
                if(longest.Count>10)longest.RemoveAt(10);
            }
            if(i%128==1){bridge.Snapshot();bridge.Sync();bridge.Write(.5f);}
            a.Observe(g,i);
            if(i%256==0)hashes.Add(Hash(g));
            if(o.Resume && (tape.Route=="play" && i==199 || i==183 && tape.Route=="stride" || m==1 && !bridgeSaved && g.Get(h.Span)>6 || m==2 && !ballSaved && g.Get(h.Air)>.66f || tape.Route=="graze" && i==1251)){
                saves.Add((i,g.Save()));bridgeSaved|=m==1;ballSaved|=m==2;
            }
            if(i%256==0)Console.WriteLine($"{i} z={g.Get(h.Z):F2} x={g.Get(h.X):F2} mode={m} n={g.N} losses={g.Get(h.Water)}/{g.Get(h.Fall)} wall={g.Dam.Hits}");
            if(tape.Route=="play"){
                if(a.score!=null && g.Page==Chapter.Title){again=true;break;}
            }else if(g.Page is Chapter.Lost or Chapter.Results || tape.Route=="fail" && g.Get(h.Fall)>0){
                if(++finish>=(tape.Route=="fail"?64:200))break;
            }
        }
        string final=Hash(g);hashes.Add(final);bool ok=true;
        foreach(var s in saves){
            using var copy=Create();copy.Load(s.state);
            // A return to the title erases the run. Compare before each reset too.
            int checkpoints=0,firstMismatch=0;
            for(int i=s.tick;i<inputs.Count;i++){
                copy.Step(inputs[i]);
                if((i+1)%256!=0)continue;
                checkpoints++;
                if(Hash(copy)!=hashes[i/256] && firstMismatch==0)firstMismatch=i+1;
            }
            string hash=Hash(copy);resumed.Add(new{s.tick,hash,checkpoints,firstMismatch});ok&=hash==final && firstMismatch==0;
        }
        if(camera!=null)camera.Save(o.CameraTest!);
        var results=new{a.score,a.pages,again,a.riverIn,a.riverOut,a.firstMoving,a.moving32,simLod=o.SimLod,visits,updates,tiers,changes,segments=sections.Select((name,i)=>new{name,ms=Stats(segments[i])}),threads=o.Threads,ticks=inputs.Count,tape.Route,hashes,resumed,match=ok,start=o.Start,g.N,
            grass=g.Get(h.GrassGain),sheep=g.Get(h.SheepGain),cow=g.Get(h.CowGain),water=g.Get(h.Water),fall=g.Get(h.Fall),rescue=g.Get(h.Rescue),
            goal=g.Get(h.Goal),over=g.Get(h.Over),wallHits=g.Dam.Hits,a.balance,a.outside,a.below,a.bad,a.peak,a.step,a.stepTick,eyeDistance=Sqrt(a.eyeDistance),a.insideEye,a.landedGap,a.airborne,a.gap,a.gapTick,a.deep,a.samples,
            longest=longest.Select(v=>new{v.ms,v.tick,v.mode,v.age,v.air,v.burst,v.gc,v.setup,v.simulation,v.tally}),stride=a.strides?.Report(),deepFraction=a.deep/(float)int.Max(1,a.samples),a.first,a.turn,a.reversed,a.contacts,a.unsupported,a.rollError,a.flightError,a.flight,
            herd=Stats(a.times[0]),bridge=Stats(a.times[1]),ball=Stats(a.times[2]),a.shots,a.framesOut,a.diary};
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.Output!))!);
#if !HERD_WASM
        File.WriteAllText(o.Output!,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
#endif
        bool complete=tape.Route switch {
            "play"=>again && a.unsupported==0,
            "lost"=>g.Page==Chapter.Lost,
            "tour" or "feast"=>g.Get(h.Goal)>0 && a.unsupported==0 && a.rollError<.002f && a.flightError<.36f,
            "fail"=>g.Get(h.Fall)>0 && (o.From is "meadow" or "gorge" || g.Get(h.Water)>0),
            _=>true
        };
        return ok && a.bad+a.balance+a.outside+a.below==0 && complete ?0:1;
    }
}
