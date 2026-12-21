using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

// All lag, braking and obstruction history is part of the checkpoint.
sealed class Arm(FastTableBuilder t)
{
    public readonly FastTable Table=t.Handle;
    public readonly FastColumn<float> X=t.Float("focusX"),Y=t.Float("focusY"),Z=t.Float("focusZ"),
        PitchBias=t.Float("pitchBias"),Help=t.Float("help",8),Manual=t.Float("manualLength"),Requested=t.Float("requested"),Lift=t.Float("lift"),AnchorX=t.Float("anchorX"),AnchorY=t.Float("anchorY"),AnchorZ=t.Float("anchorZ"),
        OffsetX=t.Float("offsetX"),OffsetZ=t.Float("offsetZ"),
        Dx=t.Float("lagX"),Dy=t.Float("lagY"),Dz=t.Float("lagZ"), KeysX=t.Float("keyX"),KeysZ=t.Float("keyZ"),Release=t.Float("release",3),
        Wait=t.Float("offCourse"),Sign=t.Float("sweep"),Last=t.Float("lastSweep"),Stopped=t.Float("still",5),
        Omega=t.Float("yawRate"),Length=t.Float("arm"),From=t.Float("prevArm"),
        Time=t.Float("armTime"),Kind=t.Float("armKind"),Clearance=t.Float("clearance",20),Hold=t.Float("hold");
}

sealed partial class Pasture
{
    public readonly Arm Rig;
    public const float FieldOfView=58;
    void Aim(Command cmd){
        var r=Rig;
        if(cmd.Toggle)Put(H.Auto,1-Get(H.Auto));
        float gain=Clamp(Get(H.Zoom)+cmd.Sensitivity,.25f,2.5f);
        Put(H.Zoom,gain);
        if(cmd.Zoom!=0)W.Set(arm,r.Manual,Clamp(NormalLength()+cmd.Zoom,4.5f,14));
        Put(H.Tilt,Clamp(Get(H.Tilt)+cmd.Pitch*gain,-.29f,.67f));
        float yaw=Get(H.Yaw)+cmd.Pan*gain;
        bool manual=cmd.Drag || cmd.Pan!=0 || cmd.Pitch!=0;
        float release=manual?0:Min(3,Get(r.Release)+Dt);
        W.Set(arm,r.Release,release);
        const float deg=Pi/180,accel=29.8f*deg;
        float error=Wrap(Bearing(Get(H.U),Get(H.V))-yaw),dir=error>0?1:-1;
        bool able=!manual && Get(H.Auto)>0 && Get(H.Mode)==0 && Get(H.Burst)==0;
        float wait=able && Abs(error)>35*deg && Get(H.Speed)>.3f ? (Get(r.Wait)*dir>0?Get(r.Wait):0)+dir*Dt : 0;
        float sign=Get(r.Sign),stopped=Get(r.Stopped),speed=Get(r.Omega);
        if(manual){sign=speed=0;stopped=0;}
        if(sign==0 && Abs(wait)>=1 && (dir==Get(r.Last) || stopped>=4))sign=dir;
        if(sign!=0){
            float left=error*sign-10*deg;
            float goal=able && left>0?Min(17.98f*deg,Sqrt(2*accel*left+accel*accel*Dt*Dt)-accel*Dt):0;
            speed+=Clamp(goal-speed,-accel*Dt,accel*Dt);
            if(speed<.00002f){speed=0;sign=0;}
            else{yaw+=sign*speed*Dt;W.Set(arm,r.Last,sign);stopped=0;}
        }
        W.Set(arm,r.Stopped,speed==0?Min(5,stopped+Dt):0);W.Set(arm,r.Sign,sign);W.Set(arm,r.Omega,speed);W.Set(arm,r.Wait,wait);
        Put(H.Yaw,Wrap(yaw));
    }
    float Spring(FastColumn<float> pos,FastColumn<float> velocity,float goal,bool start,bool up=false){
        // Exact critical damping. (1+w*t)*exp(-w*t) = .5 at the half-time.
        float w=up?4.19587f:11.18898f,e=up?.93654f:.83960f;
        float d=Get(pos)-goal,v=Get(velocity),k=(v+w*d)*Dt;
        float delta=(d+k)*e;
        if(start || delta*d<=0){W.Set(arm,velocity,0);return goal;}
        W.Set(arm,velocity,(v-w*k)*e);
        return goal+delta;
    }
    float NormalLength()=>Get(Rig.Manual)>0?Get(Rig.Manual):5.5f+1.5f*Clamp((N-30000)/70000f,0,1);
    void Camera(bool start=false){
        var r=Rig;
        float x=Get(H.X),z=Get(H.Z),y=Get(H.Y),u=Get(H.U),v=Get(H.V);
        int kind=Flying?3:(int)Get(H.Mode);
        if(kind==0 && N>0){
            var xs=W.Current(P.X);var zs=W.Current(P.Z);
            float a=0,b=0;int n=0;
            for(int i=0;i<int.Min(2304,N);i+=13){a+=xs[i]-x;b+=zs[i]-z;n++;}
            float px=a/n,pz=b/n;
            float weight=Clamp((px*u+pz*v+2)*.17f,0,1);
            x+=Clamp(px,-2,2);z+=Clamp(pz,-2,2);
            // When the tail is ahead of the pilot, follow its nearest occupied ranks.
            float ahead=Sin(Get(H.Yaw))*u-Cos(Get(H.Yaw))*v;
            if(ahead<.4f || Get(H.Speed)<.1f || weight>.5f){
                float tx=0,tz=0;int samples=0;
                for(int i=0;i<int.Min(N,18000);i+=83){tx+=xs[i];tz+=zs[i];samples++;}
                float f=Max(Clamp(.4f-ahead,0,1),Clamp(Get(H.Rest)*1.6f,0,1));
                x+=Clamp(tx/samples-x,-6,6)*f;z+=Clamp(tz/samples-z,-6,6)*f;
            }
        }
        float length=kind switch{1=>13,2=>Max(9,5.25f*Get(H.Radius)),3=>15,_=>NormalLength()};
        bool changed=kind!=Get(r.Kind) || kind==0 && Get(r.Manual)!=Get(r.Requested);
        W.Set(arm,r.Requested,Get(r.Manual));
        float time=start?1:changed?0:Min(1,Get(r.Time)+Dt/1.25f);
        if(start || changed)W.Set(arm,r.From,start?length:Get(r.Length));
        length=Get(r.From)+(length-Get(r.From))*time*time*(3-2*time);
        W.Set(arm,r.Time,time);W.Set(arm,r.Kind,kind);W.Set(arm,r.Length,length);
        float bias=Get(r.PitchBias);
        float target=(kind==1?4:0)*Pi/180;
        bias+=Clamp((target-bias)*.056f,-.08f*Dt,.08f*Dt);
        Put(H.Tilt,Get(H.Tilt)+bias-Get(r.PitchBias));W.Set(arm,r.PitchBias,bias);
        if(kind==1)y+=Land.Island(Get(H.OriginX),Get(H.OriginZ))?3.55f:2.05f;
        if(kind>=2){
            y+=Get(H.Radius)-.13f;
        }
        // Filter the local look-ahead before constraining the spring lag.
        // Switching to the ball or reversing must not teleport the target
        // across the two-metre lag limit in a single tick.
        float ox=x-Get(H.X)+2*u,oz=z-Get(H.Z)+2*v;
        if(!start){
            float ax=ox-Get(r.OffsetX),az=oz-Get(r.OffsetZ);
            float gain=Min(.085f,.085f/Max(.001f,Sqrt(ax*ax+az*az)));
            ox=Get(r.OffsetX)+gain*ax;oz=Get(r.OffsetZ)+gain*az;
        }
        W.Set(arm,r.OffsetX,ox);W.Set(arm,r.OffsetZ,oz);
        x=Get(H.X)+ox;z=Get(H.Z)+oz;if(kind<2)y+=.5f;
        if(kind==0 && z< -390)y+=1.36f*Clamp((-z-390)*.05f,0,1)*Clamp((z+445)*.06f,0,1);
        float fx=Spring(r.X,r.Dx,x,start),fz=Spring(r.Z,r.Dz,z,start),fy=Spring(r.Y,r.Dy,y,start,true);
        float dx=fx-x,dz=fz-z,m=Max(1,.5f*Sqrt(dx*dx+dz*dz));
        fx=x+dx/m;fz=z+dz/m;
        W.Set(arm,r.X,fx);W.Set(arm,r.Z,fz);W.Set(arm,r.Y,fy);
        float yaw=Get(H.Yaw),pitch=Get(H.Tilt)+Pi/15;
        if(kind==2){
            // Track the smooth ramp, not each step of the ball surface.
            fy=y+.92f*Get(H.Radius);
            W.Set(arm,r.Y,fy);W.Set(arm,r.Dy,0);
        }
        if(kind==3){
            // Blend from a restrained rise to a ball-relative rig before descent.
            float f=Clamp((7-Get(H.Vy))*.1f,0,1);
            fy=y-.6f*(1-f*f*(3-2*f))*(Get(H.Y)-Get(H.Drop));
            W.Set(arm,r.Y,fy);W.Set(arm,r.Dy,0);
        }
        float ex=-Sin(yaw)*Cos(pitch),ez=Cos(yaw)*Cos(pitch),ey=Sin(pitch);
        float safe=length;
        for(int j=0;j<=8;j++){
            float ahead=j*.03125f*Get(H.Speed);
            for(float d=.5f;d<=safe;d+=.2f){
                float px=fx+u*ahead+ex*d,pz=fz+v*ahead+ez*d,py=fy+ey*d;
                if(!Land.Obstructed(px,py,pz,true))continue;
                // The furthest prediction starts the contraction. Reach the
                // contact length only when the obstruction reaches this frame.
                float f=j*.125f;
                safe=Min(safe,Max(.4f,d-.2f)+(length-Max(.4f,d-.2f))*f*f*(3-2*f));break;
            }
        }
        float limit=Get(r.Clearance),hold=Max(0,Get(r.Hold)-Dt);
        if(safe<length){
            hold=.23f;
            limit=Min(limit,length);
            limit+=Clamp(safe-limit,-length*Dt/.25f,length*Dt/1.1f);
        }
        else if(hold==0)limit=Min(20,limit+Dt*length/1.1f);
        W.Set(arm,r.Hold,hold);W.Set(arm,r.Clearance,limit);
        length=Min(length,limit);
        float cx=fx+ex*length,cy=fy+ey*length,cz=fz+ez*length;
        float rise=0,clearY=-100;
        float bx=Get(H.EyeX)+(Get(H.X)-Get(r.AnchorX));
        float by=Get(H.EyeY)+(Get(H.Y)-Get(r.AnchorY));
        float bz=Get(H.EyeZ)+(Get(H.Z)-Get(r.AnchorZ));
        if(kind==0){
            // Look into the bend before a boulder shortens the horizontal arm.
            // The eye still needs headroom over the local ground and the pile.
            float ux=Get(H.Speed)*u,uz=Get(H.Speed)*v;
            for(int j=0;j<=6;j++){
                float ahead=j*.1f,px=cx+ux*ahead,pz=cz+uz*ahead;
                float floor=Land.Y(px,pz);
                float danger=Clamp(Land.RockTop(px,pz)-floor,0,1);
                rise=Max(rise,floor+1.6f+1.05f*danger-cy-.41f*ahead);
            }
            // On sharp bends the rate-limited eye can still be several metres
            // behind the requested arm. Check that path in the same pass.
            float ux0=cx-bx,uy0=cy+Get(r.Lift)-by,uz0=cz-bz;
            float k=Min(1,5.99f*Dt/Max(.00001f,Sqrt(ux0*ux0+uy0*uy0+uz0*uz0)));
            float px0=bx+ux0*k,pz0=bz+uz0*k,py0=by+uy0*k;
            var xs=W.Current(P.X);var zs=W.Current(P.Z);var ys=W.Current(P.Y);
            for(int i=0;i<xs.Length;i++){
                float ax=xs[i]-cx,az=zs[i]-cz;
                float d=ax*ax+az*az;
                float rx=xs[i]-px0,rz=zs[i]-pz0;
                if(rx*rx+rz*rz<.3481f){
                    float head=ys[i]+.06f;
                    float ry=head-py0;
                    if(ry*ry+rx*rx+rz*rz<.3481f)clearY=Max(clearY,head+.62f);
                }
                if(d<9)rise=Max(rise,(ys[i]+1.04f-cy)*Min(1,(9-d)*.18f));
            }
        }
        float lift=Get(r.Lift);
        lift+=(rise-lift)*(rise>lift?.024f:.012f);
        W.Set(arm,r.Lift,lift);cy+=lift;
        if(Page==Chapter.Finish || Page==Chapter.Results){
            float approach=Page==Chapter.Results?1:Clamp(Get(J.Time)*.85f,0,1);
            float q=approach*approach*(3-2*approach);
            cx=bx+(Get(H.EyeX)-bx)*q;cz=bz+(Get(H.EyeZ)-bz)*q;
            cy=by+(Get(H.EyeY)-by)*q+.018f*(1-q);
        }
        // Limit the whole relative velocity, including spring and obstacle recovery.
        if(!start){
            float ax=cx-bx,ay=cy-by,az=cz-bz;
            float f=Min(1,(kind>=2?9.99f:5.99f)*Dt/Max(.00001f,Sqrt(ax*ax+ay*ay+az*az)));
            cx=bx+ax*f;cy=by+ay*f;cz=bz+az*f;
            if(cy<clearY){
                // Reserve vertical travel first when a retreating arm would
                // cut into the backs. Keep the same 3-D velocity limit.
                float step=5.99f*Dt;
                float up=Min(.055f,clearY-by);
                float ratio=Min(f,Sqrt((step*step-up*up)/Max(.00001f,ax*ax+az*az)));
                W.Set(arm,r.Lift,lift+by+up-cy);
                cx=bx+ax*ratio;cy=by+up;cz=bz+az*ratio;
            }
        }
        W.Set(arm,r.AnchorX,Get(H.X));W.Set(arm,r.AnchorY,Get(H.Y));W.Set(arm,r.AnchorZ,Get(H.Z));
        Put(H.EyeX,cx);Put(H.EyeY,cy);Put(H.EyeZ,cz);
    }
}
