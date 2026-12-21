using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Pasture;
namespace GuineaHerd;

sealed partial class StreamFlow
{
    // All scratch is rebuilt from the saved columns. No neighbour reads another
    // worker's new velocity until the steering barrier has completed.
    readonly int[] cells=new int[Count];
    readonly int[] under=new int[Count];
    struct Bucket { public int First,End;public float Top; }
    readonly Bucket[] grid=new Bucket[600*3000];
    readonly float[] nextX=new float[Count],nextZ=new float[Count],tier=new float[Count];
    const int Slots=12;
    readonly record struct Neighbour(float X,float Z,float Floor,int Id);
    readonly Neighbour[] nearby=new Neighbour[Count];
    readonly int[] rank=new int[Count],contact=new int[Count*Slots],bins=new int[Count];
    readonly int[] checks=new int[Count/1024+1],updates=new int[Count/1024+1];
    public int Visits=>checks.Sum();
    public int Updates=>updates.Sum();
    int used;
    const int Row=600;
    void Grid(in FastSystemContext c){
        Targets(c);
        for(int j=0;j<used;j++){int b=cells[j];grid[b]=default;}
        used=0;
        var x=c.Read(g.P.X);var z=c.Read(g.P.Z);
        var u=c.Read(g.Vx);var v=c.Read(g.Vz);var floor=c.Read(g.Back);
        // Counting sort on predicted footfalls. Only prefix the occupied cells,
        // in deterministic first-visit order. IDs remain sorted inside a cell.
        for(int i=0;i<x.Length;i++){
            float px=x[i]+u[i]*Dt,pz=z[i]+v[i]*Dt;
            int b=(int)((pz+470)*5)*Row+(int)((px+60)*5);
            bins[i]=b;
            ref var cell=ref grid[b];rank[i]=cell.End++;if(rank[i]==0)cells[used++]=b;
            cell.Top=Max(cell.Top,floor[i]);
        }
        int sum=0;
        for(int j=0;j<used;j++){
            ref var cell=ref grid[cells[j]];cell.First=sum;sum+=cell.End;cell.End=sum;
        }
    }
    // The prefix and local rank are fixed before any worker scatters.
    public sealed class Packing(StreamFlow flow):IFastSystem
    {
        public void Prepare(in FastSystemContext c){if(flow.g.shape.Mode==0)flow.Grid(c);}
        public void Run(in FastChunk c){
            if(flow.g.shape.Mode!=0)return;
            var g=flow.g;
            var x=c.Read(g.P.X);var z=c.Read(g.P.Z);var u=c.Read(g.Vx);var v=c.Read(g.Vz);var floor=c.Read(g.Back);
            for(int i=c.Start;i<c.Start+c.Count;i++){
                int j=flow.grid[flow.bins[i]].First+flow.rank[i];
                flow.nearby[j]=new(x[i]+u[i]*Dt,z[i]+v[i]*Dt,floor[i],i);
            }
        }
    }
    public sealed class Steering(StreamFlow flow):IFastSystem
    {
        public void Prepare(in FastSystemContext c){if(flow.g.Measuring)flow.g.GridEnd=System.Diagnostics.Stopwatch.GetTimestamp();}
        public void Run(in FastChunk c)=>flow.Steer(c);
    }
    int Group(int start){
        int lo=0,hi=tufts.Length;
        while(lo+1<hi){int j=(lo+hi)/2;if(tufts[j].First<=start)lo=j;else hi=j;}
        return lo;
    }
    static float Adult(float r)=>r<.1f?.7f+1.6f*r:.9f+(r-.1f)*(.25f/.9f);
    static bool Due(int i,float time,int tier)=>(((int)(time*Hz)+(int)(unchecked((uint)i*2654435761u)>>24))&((1<<tier)-1))==0;
    static int DetailAt(float tail,Tuft q,float x,float z,int prev,in Shape a,bool priority,bool buried){
        float edge=prev==0?1.1f:.7f;
        if(priority || a.Burst>0 || q.Depth<edge || Abs(q.Across)>8.5f-edge ||
           q.Depth+edge>=tail || Abs(z-RunWall.Z)<edge+2.5f || Abs(z+144)<edge+16.5f || Abs(z+361)<edge+25.5f ||
           Abs(x)>57.5f-edge || z< -467.5f+edge || z>127.5f-edge)return 0;
        float dx=x-a.X,dz=z-a.Z,dist=dx*dx+dz*dz;
        if(buried || dist>(prev==2?441:484))return 2;
        return dist>(prev==0?196:169)?1:0;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void Steer(in FastChunk c){
        var a=g.shape;
        var vx=c.Write(g.Vx);var vz=c.Write(g.Vz);var head=c.Write(g.Lead);
        var wx=c.Write(g.WishX);var wz=c.Write(g.WishZ);var lod=c.Write(g.Detail);
        var burial=c.Write(g.Burial);var oldBurial=c.Read(g.Burial);
        if(a.Mode!=0){burial.Clear();wx.Clear();wz.Clear();lod.Clear();vx.Clear();vz.Clear();head.Clear();return;}
        var x=c.Read(g.P.X);var z=c.Read(g.P.Z);var feet=c.Read(g.Back);
        var u=c.Read(g.Vx);var v=c.Read(g.Vz);var seed=c.Read(g.P.Seed);var dir=c.Read(g.P.Dx);
        var lastX=c.Read(g.WishX);var lastZ=c.Read(g.WishZ);var prevTier=c.Read(g.Detail);
        var partner=c.Read(g.SupportId);var size=c.Read(g.P.Size);
        float speed=c.Read(g.H.Speed)[0],rest=c.Read(g.H.Rest)[0],running=c.Read(g.H.RunTime)[0];
        float tail=tufts[Group(a.Count-1)].Depth;
        float eyeX=c.Read(g.H.EyeX)[0],eyeY=c.Read(g.H.EyeY)[0],eyeZ=c.Read(g.H.EyeZ)[0];
        var ys=c.Read(g.P.Y);
        int visited=0,full=0,pairs=0;
        int lo=Group(c.Start),resolved=-1;Patch s=default;
        for(int k=0;k<c.Count;k++){
            int i=c.Start+k;if(i>=tufts[lo].First+tufts[lo].Layers)lo++;
            var q=tufts[lo];
            float r=seed[i],jitter=offset[i],time=a.Time,ox=x[i],oz=z[i],baseHeight=feet[i];
            // Both burying and uncovering must persist for 20 ticks.
            int age=oldBurial[i];
            float depth=grid[bins[i]].Top-baseHeight;
            age=age<20?(depth>.18f?age+1:0):(depth<.13f?(age>=39?0:age+1):20);
            burial[k]=age;
            float rx=ox-eyeX,rz=oz-eyeZ,dist=rx*rx+rz*rz;
            int detail=time==0 || g.Respawning || i>=g.WaitingFrom?0:DetailAt(tail,q,ox,oz,prevTier[i],a,
                size[i]<Adult(r) || victims[Land.Cell(ox,oz)]>0,age>=20);
            lod[k]=detail;
            bool refresh=!g.SimLod || detail<prevTier[i] || Due(i,time,detail) || running==Dt || rest==Dt;
            float fx=ox+u[i]*Dt,fz=oz+v[i]*Dt;
            int carrier=partner[i];
            if(!refresh && carrier>=0){
                if(carrier>=i)refresh=true;
                else{
                    float dx=fx-(x[carrier]+u[carrier]*Dt),dz=fz-(z[carrier]+v[carrier]*Dt);
                    refresh=dx*dx+dz*dz>=.0245f;
                }
            }
            float tx=lastX[i],tz=lastZ[i],ex=0,ez=0,drive=0;
            float du=u[i],dv=v[i];int count=0;
            if(refresh){
                if(resolved!=lo){s=Target(lo,a.Time,rest);resolved=lo;}
                float scout=Abs(q.Across)>7.55f && Noise(lo+170)>.95f?1.13f*q.Across*.15f:0;
                ex=s.X-s.V*scout;ez=s.Z+s.U*scout;

                if(time==0 || g.Respawning){
                    wx[k]=wz[k]=0;supportRows[i]=default;filled[i]=0;
                    // Stagger the first footprint before the first input.
                    tier[i]=(i-q.First)*.1f;under[i]=i>q.First?i-1:-1;
                    nextX[i]=Clamp(ex+.035f*jitter,-59.74f,59.74f);nextZ[i]=Clamp(ez+.05f*(r-.5f),-469.74f,129.74f);
                    vx[k]=vz[k]=head[k]=0;continue;
                }
                if(i>=g.WaitingFrom){
                    wx[k]=wz[k]=0;supportRows[i]=default;filled[i]=0;nextX[i]=x[i];nextZ[i]=z[i];
                    vx[k]=vz[k]=head[k]=0;continue;
                }

                float errorX=ex-ox,errorZ=ez-oz,dot=errorX*s.U+errorZ*s.V;
                float slip=errorZ*s.U-errorX*s.V;
                // Late runners climb through the crowd, then yield at the leading edge.
                drive=Wave(time*(1.72f+r)+jitter*81);

                float pace=1+.24f*jitter+.123f*drive+(baseHeight>.04f?.064f:-.048f);
                float stumble=Clamp((Wave(.74f*time+57*r)-.992f)*125,0,1);
                float correct=Clamp((dot-Clamp(dot,-.46f,.46f))*1.22f,-1.4f,1.4f);
                float forward=speed*pace+correct-2.64f*stumble;
                float side=Clamp(slip*2.7f,-2.7f,2.7f)+2.14f*Wave((3.21f+5.4f*r)*time+jitter*97);
                // Pick a passing side at the shoulders, before reaching the back ahead.
                int b=bins[i],first=grid[b].First,end=int.Min(first+8,grid[b].End);
                float avoid=0,push=0;full++;visited+=end-first-(rank[i]<8?1:0);
                for(int l=first;l<end;l++){
                    ref readonly var n=ref nearby[l];
                    float dx=n.X-fx,dz=n.Z-fz;
                    float across=dz*s.U-dx*s.V,along=dx*s.U+dz*s.V;
                    float force=Max(0,1-Abs(baseHeight-n.Floor)*6)*(1-Min(1,along*along*16+across*across*40));
                    push-=along*force*9;
                    avoid-=across*force*33;
                }
                forward+=Clamp(push,-.9f,.9f);
                side+=Clamp(avoid,-1.1f,1.1f);
                float delay=.25f*(.58f*r+.42f*Min(1,q.Depth*.025f));
                if(speed<.05f || running>0 && running<delay){
                    forward=rest<delay && running==0?Sqrt(du*du+dv*dv):0;side=0;
                }
                tx=s.U*forward-s.V*side;tz=s.V*forward+s.U*side;
                if(errorX*errorX+errorZ*errorZ>6.25f && speed>.05f){
                    float gain=Min(2.4f,8.1f/Sqrt(errorX*errorX+errorZ*errorZ));
                    tx=tx*.45f+gain*errorX;tz=tz*.45f+gain*errorZ;
                }
                // Anticipate the rock face instead of snapping onto its boundary.
                float probeX=ox+.16f*tx,probeZ=oz+.16f*tz;
                g.Land.Resolve(ref probeX,ref probeZ,.34f);
                tx=(probeX-ox)*6.25f;tz=(probeZ-oz)*6.25f;
                if(Abs(oz-RunWall.Z)<2.3f && g.Dam.Closed(ox)){
                    if(a.Z>RunWall.Z || oz>RunWall.Z){
                        tz=Max(tz,Min(0,(RunWall.Z+.62f-oz)*4));tx+=Clamp((a.X-ox)*.92f,-3,3);
                    }
                }
            }
            if(dist<1.96f && Abs(ys[i]+.06f-eyeY)<.88f){
                float repel=Clamp((1.38f-Sqrt(dist))*4,0,3.5f);
                tx+=rx*repel;tz+=rz*repel;
            }
            wx[k]=tx;wz[k]=tz;
            float desired=Sqrt(tx*tx+tz*tz);
            float angle=desired>.01f?Bearing(tx,tz):dir[i];
            float turn=Wrap(angle-dir[i]);
            float aim=dir[i]+Clamp(turn,-.105f,.105f);
            desired=Min(7.49f,desired);
            if(Abs(turn)>1.15f)desired=Min(.25f,desired);
            float dxv=Wave(aim)*desired-du,dzv=-Wave(aim+Pi*.5f)*desired-dv;
            float f=Min(1,(rest>0?.348f:.389f)/Max(.0001f,Sqrt(dxv*dxv+dzv*dzv)));
            du+=f*dxv;dv+=f*dzv;
            if(Abs(du)+Abs(dv)<.0002f)du=dv=0;
            float px=ox+du*Dt,pz=oz+dv*Dt;
            if(a.Burst>0){
                float t=Blend(.8f+Dt-a.Burst,.8f);
                px+=t*(ex-px);pz+=t*(ez-pz);
            }
            if(a.Pull>=1 && a.V<=0 && a.Oz> -157 && a.Oz< -110){
                if(a.Z< -158 && pz> -158.2f)pz=a.Burst>0?-158.2f-.84f*(1+drive):-158.2f;
                if(a.Z< -140 && a.Z>=-146){px=Clamp(px,-24.4f,-12);float half=Land.IslandHalf(px)-.14f;pz=Clamp(pz,-143-half,-143+half);}
            }
            if(a.Z<=-384 && a.V<0 && g.shape.Air==0){
                // Give the rear ranks room to spill sideways on a short landing.
                float fan=Clamp((a.Count-65000)*.00002857f,0,1)*Clamp((a.Z+429)*.045f,0,1);
                if(a.Burst>0)px+=Blend(.8f+Dt-a.Burst,.8f)*fan*q.Across*.82f;
                pz=Min(pz,-384.33f-fan*(.74f+.66f*drive));
            }
            if(a.Burst==0 && (a.Pull>=1 || a.Z<=-384)){
                // A recovering shore constraint must not teleport the last row.
                px=Clamp(px,ox-.112f,ox+.112f);pz=Clamp(pz,oz-.112f,oz+.112f);
            }
            // Build the contact graph once per pair, lower ID first.
            int cell=(int)((fz+470)*5+.5f)*Row+(int)((fx+60)*5+.5f);
            float hx=du,hz=dv;
            if(du==0 && dv==0){hx=Wave(dir[i]);hz=-Wave(dir[i]+Pi*.5f);}
            float mag=hx*hx+hz*hz;
            for(int h=cell-Row;h<=cell;h+=Row)
            for(int m=h-1;m<=h && count<Slots;m++){
                int first=grid[m].First,end=int.Min(first+(a.Z< -384 && a.Count>76000?12:25),grid[m].End);
                for(int j=first;j<end;j++){
                    ref readonly var n=ref nearby[j];if(n.Id>=i)break;
                    pairs++;
                    float dx=n.X-px,dz=n.Z-pz,dd=dx*dx+dz*dz,across=dx*hz-dz*hx;
                    contact[i*Slots+count]=n.Id;
                    if(dd*mag+1.44f*across*across<.0196f*mag && ++count==Slots)break;
                }
            }
            filled[i]=(byte)count;
            int start=i*Slots;
            int prev=(int)(baseHeight*(1f/.075f)+.5f);
            // Index Count is a sentinel. Pad short rows by
            // repeating the first ID. OR-ing the same bit is idempotent.
            int one=count>0?contact[start]:Count;
            supportRows[i]=new(one,count>1?contact[start+1]:one,count>2?contact[start+2]:one,prev|(count<<5));
            nextX[i]=Clamp(px,-59.74f,59.74f);nextZ[i]=Clamp(pz,-469.74f,129.74f);
            vx[k]=du;vz[k]=dv;head[k]=Clamp(.67f*turn,-.48f,.48f);
        }
        checks[c.Start/1024]=visited+pairs;updates[c.Start/1024]=full;
    }
    readonly record struct Stack(int A,int B,int C,int Info);
    readonly Stack[] supportRows=new Stack[Count];
    readonly byte[] rung=new byte[Count+1],filled=new byte[Count];
    public void Prepare(in FastSystemContext c){
        if(g.Measuring)g.SteerEnd=g.StageEnd=System.Diagnostics.Stopwatch.GetTimestamp();
        if(g.shape.Mode!=0 || g.shape.Time==0 || g.Respawning)return;
        rung[Count]=31;
        for(int i=0;i<g.shape.Count;i++){
            ref readonly var row=ref supportRows[i];
            int prev=row.Info&31;
            uint mask=(1u<<rung[row.A])|(1u<<rung[row.B])|(1u<<rung[row.C]);
            if(row.Info>=128){
                int start=i*Slots,end=start+(row.Info>>5);
                for(int j=start+3;j<end;j++)mask|=1u<<rung[contact[j]];
            }
            int lo=int.Max(0,prev-2);
            uint free=~mask;
            uint gaps=(1u|(mask<<1)|(mask<<2))&free;
            int next=(gaps&(1u<<prev))!=0?prev:lo+int.TrailingZeroCount((int)(gaps>>lo));
            if(next>prev+2)next=int.Min(prev+2,lo+int.TrailingZeroCount((int)(free>>lo)));
            rung[i]=(byte)int.Min(16,next);
        }
        if(g.Measuring)g.StageEnd=System.Diagnostics.Stopwatch.GetTimestamp();
    }
    public static float StepLength(float speed,float seed){
        float step=.16f+.09f*Clamp((speed-.35f)*.74f,0,1);
        step+=(.41f+.12f*(seed-.5f))*Clamp((speed-1.7f)/3.8f,0,1);
        return Max(step,speed*.1f);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public void Run(in FastChunk c){
        var carriers=c.Write(g.SupportId);var jump=c.Write(g.Jump);var lastJump=c.Read(g.Jump);
        var a=g.shape;if(a.Mode!=0){jump.Clear();carriers.Fill(-1);ShapeStep(c,a);return;}
        var previousY=c.Read(g.P.Y);

        var p=g.P;var x=c.Write(p.X);var y=c.Write(p.Y);var z=c.Write(p.Z);
        var angle=c.Write(p.Dx);var pitch=c.Write(p.Pitch);var rate=c.Write(p.Rate);
        var phase=c.Write(p.Phase);var size=c.Write(p.Size);var skin=c.Write(p.Skin);
        var stride=c.Write(g.Stride);var back=c.Write(g.Back);var side=c.Write(g.Side);
        var vx=c.Read(g.Vx);var vz=c.Read(g.Vz);var old=c.Read(p.Dx);var gait=c.Read(p.Phase);
        var seeds=c.Read(p.Seed);var sizes=c.Read(p.Size);var drift=c.Write(g.Drift);var prior=c.Read(g.Drift);
        var ax=c.Read(g.A.X);var az=c.Read(g.A.Z);var ages=c.Read(g.A.Age);
        var levels=c.Read(g.Back);
        int lo=Group(c.Start);
        for(int k=0;k<c.Count;k++){
            int i=k+c.Start;if(i>=tufts[lo].First+tufts[lo].Layers)lo++;
            float px=nextX[i],pz=nextZ[i],seed=seeds[i],layer;
            if(i>=g.WaitingFrom){
                x[k]=px;z[k]=pz;y[k]=c.Read(p.Y)[i];angle[k]=old[i];pitch[k]=c.Read(p.Pitch)[i];
                skin[k]=.87f+seed*.25f;size[k]=sizes[i];phase[k]=gait[i];stride[k]=.16f;
                drift[k]=back[k]=side[k]=rate[k]=0;carriers[k]=-1;jump[k]=0;
                continue;
            }
            int support;
            if(a.Time!=0 && !g.Respawning){
                int height=rung[i];layer=height*.075f;support=-1;
                int start=i*Slots,end=start+filled[i];
                if(height>0)for(int l=start;l<end;l++){
                    int j=contact[l];int d=height-rung[j];if(d==1){support=j;break;}if(d==2)support=j;
                }
                under[i]=support;
            }else{support=under[i];layer=tier[i];}
            carriers[k]=support;
            float ground=g.Land.Y(px,pz),terrain=ground;
            int victim=victims[Land.Cell(px,pz)]-1;
            if(victim>=0){
                int j=victim;float t=ages[j]/Escape.Duration(j),dx=px-ax[j],dz=pz-az[j];
                // The outer skirt lies close to the ground. Never carry
                // the full stack height beyond the animal supporting it.
                float rad=(dx*dx+dz*dz)*(j<Sheep?.83f:.37f);
                float mound=Max(0,1-rad*.99f);
                ground+=mound*mound*Min(1,Min(t*2.5f,(1-t)*3.4f))*(j<Sheep?.62f:1.05f);
            }
            float u=vx[i],v=vz[i],speed=Sqrt(u*u+v*v);
            float face=speed>.0001f?Bearing(u,v):old[i];
            float diff=layer-levels[i];
            float py=ground+layer;
            if(support>=0 && sizes[support]<.9f && rung[i]==rung[support]+2)
                py-=.076f*(.9f-sizes[support]);
            int remaining=0;
            if(a.Time>0 && !g.Respawning && a.Burst==0 && prior[i]==0){
                float delta=py-previousY[i];
                // A foot on a back lands at the contact. Keep unsupported
                // drops in flight until the lower level is reached.
                if(layer>0 && support<0 && delta<0){
                    int falling=int.Min(32,lastJump[i]+1);
                    float fall=.148f+falling*(9.81f*Dt*Dt);
                    delta=Max(delta,-fall);
                    remaining=falling;
                }
                delta=Clamp(delta,-.19f,.19f);
                py=Max(terrain,previousY[i]+delta);
                if(Abs(delta)>=.1899f)remaining=int.Max(1,remaining);
            }else remaining=0;
            jump[k]=remaining;
            if(a.Burst>0){
                float last=c.Read(p.Y)[i];
                py=Max(ground,last+(py-last)*Blend(.8f+Dt-a.Burst,.74f));
            }
            if(support>=0){u-=vx[support];v-=vz[support];}
            back[k]=layer;
            float relative=Sqrt(u*u+v*v);
            float step=StepLength(relative,seed);
            rate[k]=relative/step;stride[k]=step;
            side[k]=support<0 || relative<.025f?0:Wrap(Bearing(u,v)-face);
            float q=gait[i]+rate[k]*Dt;phase[k]=q-(int)q;
            pitch[k]=Clamp(diff*1.5f,-.2f,.2f);
            drift[k]=0;
            if(!g.Respawning && a.Burst==0 && (Land.Water(px,pz) || Land.Void(pz) || prior[i]!=0))
                Hazard(c,i,ref px,ref py,ref pz,ref face,ref drift[k]);
            x[k]=px;y[k]=py;z[k]=pz;angle[k]=WrapAngle(face);
            float target=Adult(seed);
            size[k]=a.Time==0?target:Min(target,sizes[i]+.037f);
            skin[k]=.77f+Min(.42f,layer*1.48f)+.14f*Wave(2.16f*a.Time-.72f*tufts[lo].Depth+.63f*tufts[lo].Across);
        }
    }
}
