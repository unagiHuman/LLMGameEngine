using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

readonly record struct Shape(float Mode,float Age,float X,float Y,float Z,float U,float V,float R,
    float Span,float Reach,float Latch,float Pull,float Ox,float Oz,float Air,
    float Qx,float Qy,float Qz,float Qw,float Burst,float Shatter,float Time,int Count);

sealed partial class StreamFlow
{
    readonly record struct Strand(float A,float B,float C,float Ring,float Ax,float Ay,float Az);
    readonly Strand[] strands=new Strand[Count];
    void InitStrands(){
        for(int i=0;i<Count;i++){
            int j=i%208,k=j%26,l=j/26;
            float y=2*Noise(i+93171)-1,a=Noise(i+310121)*TwoPi;
            a+=(Noise(i+821)-.5f)*.084f;
            y=Clamp(y+(Noise(i+1182)-.5f)*.039f,-1,1);
            float r=Sqrt(1-y*y);
            strands[i]=new((k-12.5f+.56f*(l%2)+.51f*(Noise(93+i)-.5f))/26,
                (l+.4f+.52f*(Noise(512+i)-.5f))/8,
                (i/208+.51f*(k%2)+.48f*(Noise(i+7)-.5f))*.19f,
                Noise(i+3201),r*Cos(a),y,r*Sin(a));
        }
    }
    static float Ease(float f){f=Clamp(f,0,1);return f*f*(3-2*f);}
    // Normalised overlap of the next wave with the remaining material.
    static float Blend(float t,float duration){
        float now=Ease(t/duration),prev=Ease((t-Dt)/duration);
        return now>=.99999f?1:(now-prev)/Max(.000001f,1-prev);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    void ShapeStep(in FastChunk c,Shape a){
        var p=g.P;var fromX=c.Read(p.X);var fromY=c.Read(p.Y);var fromZ=c.Read(p.Z);
        var x=c.Write(p.X);var y=c.Write(p.Y);var z=c.Write(p.Z);var skin=c.Write(p.Skin);
        var dir=c.Write(p.Dx);var tilt=c.Write(p.Pitch);var scales=c.Write(p.Size);var gait=c.Write(p.Phase);
        var rate=c.Write(p.Rate);var drift=c.Write(g.Drift);var seeds=c.Read(p.Seed);
        var before=c.Read(p.Phase);var steps=c.Write(g.Stride);
        c.Write(g.Back).Clear();c.Write(g.Side).Clear();
        int shell=(int)(520*a.R*a.R);
        float bearing=Pasture.Bearing(a.U,a.V),baseY=g.Land.Y(a.Ox,a.Oz);
        float endY=g.Land.Y(a.Ox+a.Span*a.U,a.Oz+a.Span*a.V);
        if(Land.Void(a.Oz+a.Span*a.V))endY=baseY;
        bool island=a.Mode==1 && a.Latch>0 && a.Oz>=-130 && a.Count>=16000 &&
            Land.Island(a.Ox+a.Span*a.U,a.Oz+a.Span*a.V);
        int lead=Pasture.FrontRank(a.Count);
        for(int j=0;j<c.Count;j++){
            int i=c.Start+j;var b=strands[i];float seed=seeds[i],roll=b.Ring-.5f;
            bool feet=false;float px,py,pz,angle,pitch,size=Adult(seed),blend=1,light;
            drift[j]=0;
            // Only skip sealed cores. The first peel and the incoming queue stay live.
            bool core=a.Mode==2 ? i>=shell*3 && a.Age>.86f && a.Shatter==0 :
                a.Age>.72f && a.Pull==0 && i<g.WaitingFrom && b.C>3 && b.C<a.Span-3 &&
                Abs(b.A)<.30f && b.B>.36f && b.B<.57f && b.C>a.Span*.62f;
            if(core && g.SimLod && !Due(i,a.Time,2) && c.Read(p.Skin)[i]==0){
                x[j]=fromX[i];z[j]=fromZ[i];y[j]=fromY[i];skin[j]=0;gait[j]=before[i];
                dir[j]=c.Read(p.Dx)[i];tilt[j]=c.Read(p.Pitch)[i];scales[j]=c.Read(p.Size)[i];
                steps[j]=c.Read(g.Stride)[i];rate[j]=0;continue;
            }
            if(a.Mode==2){
                // Rotate every material point by the same accumulated rolling quaternion.
                float tx=2*(a.Qy*b.Az-a.Qz*b.Ay),ty=2*(a.Qz*b.Ax-a.Qx*b.Az),tz=2*(a.Qx*b.Ay-a.Qy*b.Ax);
                float u=b.Ax+a.Qw*tx+a.Qy*tz-a.Qz*ty,v=b.Ay+a.Qw*ty+a.Qz*tx-a.Qx*tz,w=b.Az+a.Qw*tz+a.Qx*ty-a.Qy*tx;
                int layer=i/shell;
                float ridge=.078f*Wave(4*b.Ax+7*b.Az+2*Wave(b.Ay*4.8f))+
                    .058f*Wave(11*b.Ay+13*b.Ax-7*b.Az)*Wave(b.Ax*17+b.Az*9)+.096f*Max(0,seed*12-11);
                float radius=a.R-.07f+.14f*roll+ridge-.112f*Min(2,layer);
                if(layer>=3)radius*=Sqrt(Max(0,1-(i-shell*3f)/Max(1,a.Count-shell*3)));
                px=a.X+radius*u;pz=a.Z+radius*w;py=a.Y+a.R-.13f+radius*v;
                angle=Pasture.Bearing(u,w)+roll*3.6f;pitch=v*(seed-.5f)*2.2f;
                size*=1.15f;light=layer>=3?0:1.23f-layer*.27f+.45f*v+.13f*u+1.7f*ridge;
                if(a.Air==0){
                    float contact=Clamp((-v-.78f)*5,0,1);
                    py=Max(g.Land.Y(px,pz),py);size*=1-.24f*contact;
                    if(i%331==0 && layer<2 && v<-.74f){
                        float back=contact*.9f*a.R;px-=a.U*back;pz-=a.V*back;
                        py=Max(g.Land.Y(px,pz),py-.45f*contact);
                    }
                }
                if(a.Shatter>0){
                    float s=a.Shatter;
                    px+=b.Ax*9*s;pz=Max(-383.8f,pz+b.Az*7*s);
                    py+=s*(7*b.Ay-13*s);
                    if(b.Ring<.68f && s>.44f+seed*.83f){drift[j]=-10;g.Casualties[i]=c.Entity(p.Table,i);}
                    else if(b.Ring>=.68f){pz-=s*3;py+=(-21-py)*Ease(s*.78f);}
                }
                if(a.Age<.82f){
                    float t=a.Age-.09f*seed;
                    blend=Blend(t,.72f);
                    float swirl=Sin(Pi*Clamp(t/.72f,0,1))*Dt*5.8f;
                    float dx=fromX[i]-a.X,dz=fromZ[i]-a.Z;
                    px=fromX[i]+(px-fromX[i])*blend+swirl*dz;
                    pz=fromZ[i]+(pz-fromZ[i])*blend-swirl*dx;
                    float ground=g.Land.Y(Clamp(px,-59,59),Clamp(pz,-469,129));
                    float rise=Blend(t-.23f-.18f*(v+1),.47f-.18f*(v+1));
                    py=Max(ground,fromY[i]+(py-fromY[i])*rise);
                    feet=rise==0;
                    light=Max(light,1-Ease((t-.54f)*6));
                }
            }else{
                // Couple adjacent layers at the peel front so each rider keeps a foothold.
                if(i%52>=26){var mate=strands[i-26];b=b with {C=mate.C,A=mate.A+.005f,B=mate.B+.104f};roll=mate.Ring-.5f;}
                float s=a.Span-b.C;
                float release=Clamp(a.Pull*(a.Span+6)-Max(0,s),0,6);
                float across=b.A,top=b.B;
                bool cable=s>=0 && release==0;feet=!cable;
                if(!cable){
                    float order=Clamp(-s/Max(1,a.Count*.19f/208-a.Span),0,1);
                    float flow=Max(0,a.Latch-.11f)*12.8f;
                    float progress=a.Pull*(a.Span+6);
                    if(s>=0)s+=release*(1+b.C/6);
                    else {
                        float run=Min(32,a.Count*.00054f);
                        float lag=order*run;
                        lag+=Ease(order*4)*(.54f*Wave(12*across)+1.31f*Wave(22*across+order*4)+1.32f*across*across);
                        s=flow-lag+roll*.086f;
                    }
                    // The last runners drive the peeling edge, then fan out on shore.
                    if(a.Pull>0)s=Max(s,progress-6+1.28f*across);
                    if(s>a.Span){
                        float landing=Land.Island(a.Ox+a.Span*a.U,a.Oz+a.Span*a.V)?4.7f:9;
                        s=Min(s,a.Span+landing*(1-.78f*order-.76f*across*across)+.38f*roll+.54f*Wave(14*across));
                    }
                }
                if(island && i>=lead){
                    // A second, braided queue occupies the span from the island back to shore.
                    float rank=(float)(i-lead)/Max(1,a.Count-lead);
                    float limit=a.Span+.45f-rank*(a.Span+1.4f)+.4f*Wave(10*across)*rank;
                    s=Min(s,limit);
                    feet=s<limit-.01f;
                }
                if(s<0 && Land.Island(a.Ox,a.Oz)){
                    float back=-s;
                    s=-2.34f*(1-1/(1+back*.72f));
                    across*=1+.56f*Ease(back*.45f);
                }
                float t=Clamp(s/Max(.2f,a.Span),0,1),sag=4*t*(1-t);
                float lockBulge=Ease(a.Latch*3.2f)*t*t;
                float width=5-3.4f*t+1.85f*lockBulge;
                float cross=across*width;
                if(s<0 || s>a.Span){
                    if(s>a.Span)s=a.Span+(s-a.Span)*.92f;
                    float extra=Max(-s,s-a.Span);
                    cross=across*Min(15,width+extra*(s>0?1.88f:.81f));
                    cross+=Ease(extra*.32f)*(1.16f*Wave(.45f*s+across*4)+.47f*Wave(across*8-.65f*s));
                }
                float wave=Wave(2.4f*s+4*across-a.Time*6);
                cross+=.14f*wave+.07f*roll+.19f*Wave(s*1.54f+5*across+a.Time*2);
                s+=.069f*Wave(15*across+a.Time*5)+.04f*roll;
                float bend=sag*(.08f+1.17f*Ease(a.Span*.065f));
                if(a.Pull==0 && a.Latch==0 && a.Span>=a.Reach-.05f)cross+=t*t*.16f*Sin(41*a.Time);
                px=a.Ox+s*a.U-cross*a.V+bend;pz=a.Oz+s*a.V+cross*a.U;
                float floor=g.Land.Y(Clamp(px,-59,59),Clamp(pz,-469,129));
                float thickness=1.22f-.79f*t+.56f*lockBulge;
                float deck=baseY+(endY-baseY)*t;
                bool water=Land.Water(px,pz);
                float bottom=water?deck-.39f*sag*Ease(Min(-pz-130,158+pz)):floor;
                if(Abs(px+18)<7.3f && pz< -129 && pz> -158)bottom=deck-.36f*sag;
                if(Land.Void(pz))bottom=baseY-.85f*sag;
                else if(!water && s>0 && s<a.Span)bottom=Max(bottom,g.Land.RockTop(px,pz));
                if(cable){
                    py=bottom+top*thickness*(1-.55f*across*across+.16f*wave+.089f*roll);
                }else{
                    float f=Ease(Min(s+3,a.Span+3-s)*.333f);
                    float rise=Ease((a.Latch*7+Abs(a.Span-b.C))*.86f);
                    py=bottom+top*thickness+(thickness*f+top*.56f-top*thickness)*rise+.052f*wave;
                    float swell=Ease(Max(-s,s-a.Span)*.35f);
                    py+=swell*top*(.29f+.21f*Wave(14*across+s*.51f+a.Time*2)+.12f*wave)*(1-3*across*across);
                    if(release>0)py-=thickness*f*(1-Ease(release*.5f));
                }
                // Keep the rear on its existing tracks until the intake reaches it.
                if(s<0 && !Land.Island(a.Ox,a.Oz)){
                    float queue=Ease((-s-1)*.28f)*(1-Ease(a.Latch*1.23f));
                    float dx=px-fromX[i],dz=pz-fromZ[i];
                    float walk=Min(1,Dt*(2.8f+seed+3.5f*Ease(a.Latch*2))/Max(.001f,Sqrt(dx*dx+dz*dz)));
                    px+=queue*(walk-1)*dx;pz+=queue*(walk-1)*dz;
                    float terrain=g.Land.Y(px,pz);
                    float slope=Ease((-s-.12f)*1.6f);
                    py+=slope*(terrain+.165f*top-py);
                }
                float wobble=.33f*Wave(i*1.8f+a.Time*5);
                angle=bearing+roll*1.54f+wobble;pitch=.34f*wave+roll*.5f;
                light=.52f+.82f*top+.17f*wave;size*=1.09f;
                blend=Blend(a.Age,.59f);
                if(i>=g.WaitingFrom){
                    float rank=(float)(i-g.WaitingFrom)/Max(1,a.Count-g.WaitingFrom);
                    blend=Blend(a.Latch-.66f*rank,.84f+rank*.84f);
                    feet=blend>0;
                    if(!feet){angle=c.Read(p.Dx)[i];pitch=c.Read(p.Pitch)[i];}
                }
                if(blend<1){
                    px=fromX[i]+(px-fromX[i])*blend;py=fromY[i]+(py-fromY[i])*blend;pz=fromZ[i]+(pz-fromZ[i])*blend;
                }
            }
            // On a broken span the leading strand is caught by the current.
            if(a.Mode==1 && a.Pull<0 && a.Span+14*Dt>=a.Reach-.001f && i<a.Reach*31 && Land.Water(px,pz)){
                drift[j]=10;g.Casualties[i]=c.Entity(p.Table,i);
            }
            x[j]=Clamp(px,-59.8f,59.8f);y[j]=py;z[j]=Clamp(pz,-469.8f,129.8f);
            dir[j]=WrapAngle(angle);tilt[j]=pitch;scales[j]=size;skin[j]=core?0:light;
            float speed=0;
            if(feet){
                float dx=x[j]-fromX[i],dz=z[j]-fromZ[i];
                speed=Sqrt(dx*dx+dz*dz)*Hz;
                if(speed>.15f)dir[j]=WrapAngle(Pasture.Bearing(dx,dz));
            }
            float step=StepLength(speed,seed);
            steps[j]=step;
            rate[j]=speed/step;float phase=before[i]+rate[j]*Dt;gait[j]=phase-(int)phase;
        }
    }
    static float WrapAngle(float a)=>a<0?a+TwoPi:a>=TwoPi?a-TwoPi:a;

    void Hazard(in FastChunk c,int i,ref float x,ref float y,ref float z,ref float angle,ref float d){
        var p=g.P;float prev=c.Read(g.Drift)[i];
        if(prev<0 || Land.Void(z)){
            d=Min(0,prev)-Dt;
            if(prev<0){x=c.Read(p.X)[i];z=c.Read(p.Z)[i]-.042f;y=c.Read(p.Y)[i]+Max(-.238f,d*9.81f*Dt);}
            angle+=d*6;
            if(d< -2.7f){d=-10;g.Casualties[i]=c.Entity(p.Table,i);}
        }else if(Land.Water(x,z)){
            d=prev+Dt;
            // One quarter of each cohort is swept away per second of exposure.
            float seed=c.Read(p.Seed)[i],cycle=1-seed;
            bool lose=cycle<.25f*d;var flow=River.Read(c.Read(p.X)[i],c.Read(p.Z)[i]);
            if(lose){
                x=c.Read(p.X)[i]+Dt*flow.U;z=c.Read(p.Z)[i]+Dt*flow.V;angle+=d*11;
                if(d-cycle*4>.68f){d=10;g.Casualties[i]=c.Entity(p.Table,i);}
            }else{x+=Dt*flow.U;z+=Dt*flow.V;angle+=.6f*Sin(d*8+i);}
            x=Clamp(x,-59.8f,59.8f);
            // Running with the current cannot add two full strides.
            float ox=c.Read(p.X)[i],oz=c.Read(p.Z)[i];
            float dx=x-ox,dz=z-oz,dd=dx*dx+dz*dz;
            if(dd>.0361f){
                float k=.19f/Sqrt(dd);
                x=ox+k*dx;z=oz+k*dz;
            }
            float lastY=c.Read(p.Y)[i];
            y=Clamp(flow.Y+.046f+.048f*Sin(8*d+i),lastY-.15f,lastY+.15f);
        }
        // Approach the lip from below before stepping out. A lateral current
        // can otherwise move the swimmer ashore and back in the same tick.
        if(prev>=0 && !Land.Water(x,z) && !Land.Void(z) && (prev>0 || d>0)){
            float oldY=c.Read(p.Y)[i],floor=g.Land.Y(x,z);
            if(oldY+.15f<floor){
                x=c.Read(p.X)[i];z=c.Read(p.Z)[i];y=oldY+.15f;
                d=prev;
            }else{
                y=Clamp(y,oldY-.15f,oldY+.15f);
                d=0;
            }
            if(d==0)y=Max(y,g.Land.Y(x,z));
        }
    }
}
