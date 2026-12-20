using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

sealed partial class Pasture
{
    public static float RadiusFor(int n){
        float r=3,volume=n*.00059f;
        for(int i=0;i<6;i++)r=(2*r+volume/(r*r))/3;
        return r;
    }
    public static float ReachFor(int n)=>n<=30000?n*(16f/30000):n<60000?16+(n-30000)*(14f/30000):30+(n-60000)*.00025f;
    public readonly FastEntity[] Casualties=new FastEntity[Count];
    public bool Rolling=>shape.Mode==2 && !Flying;
    public bool Flying=>shape.Air>0;
    public float BallX=>shape.X;
    public float BallZ=>shape.Z;
    public float Rad=>shape.R;
    public Shape shape;
    // Keep enough leaders for a full second span. The rest hold the first.
    public static int FrontRank(int count)=>int.Min(100,count/320)*208;
    public int WaitingFrom{get;private set;}
    public float Press(float a){
        float p=a==0?0:Get(H.Push)+a;Put(H.Push,p);return p;
    }
    public byte[] Save(){
        using var f=new MemoryStream();using var b=new BinaryWriter(f);
        var s=W.Save();b.Write(s.Length);b.Write(s);Dam.Save(b);return f.ToArray();
    }
    public void Load(byte[] bytes){
        using var b=new BinaryReader(new MemoryStream(bytes));
        W.Load(b.ReadBytes(b.ReadInt32()));Dam.Load(b);Refresh();
    }
    void Refresh(){
        int held=(int)Get(H.Relay);
        WaitingFrom=held>0?held:Count;
        shape=new(Get(H.Mode),Get(H.Age),Get(H.X),Get(H.Y),Get(H.Z),Get(H.U),Get(H.V),Get(H.Radius),
            Get(H.Span),Get(H.Reach),Get(H.Latch),Get(H.Pull),Get(H.OriginX),Get(H.OriginZ),Get(H.Air),
            Get(H.Qx),Get(H.Qy),Get(H.Qz),Get(H.Qw),Get(H.Burst),Get(H.Shatter),Get(H.Clock),N);
    }
    void Mode(Formation m){
        W.Set(leader,H.Form,(int)m);Put(H.Mode,(int)m);Put(H.Age,0);
    }
    void ResetTail(float x,float z,float u,float v,float depth){
        W.Set(leader,H.Cursor,0);Put(H.Spare,0);
        for(int j=0;j<nodes.Length;j++){
            var e=nodes[j];float d=((nodes.Length-j)%nodes.Length)*Trail.Step*Min(1,depth/60);
            W.Set(e,T.X,Clamp(x-d*u,-59,59));W.Set(e,T.Z,Clamp(z-d*v,-469,129));
            W.Set(e,T.U,u);W.Set(e,T.V,v);W.Set(e,T.Bend,0);
        }
    }
    void Move(float x,float y,float z,float u,float v,float speed){
        Put(H.X,x);Put(H.Y,y);Put(H.Z,z);Put(H.U,u);Put(H.V,v);Put(H.Speed,speed);Put(H.Bend,0);
    }
    void Retry(){
        bool hill=Get(H.Check)>=2;
        float z=hill?-270:-114,x=hill?0:-18;
        Move(x,Land.Y(x,z),z,0,-1,0);ResetTail(x,z,0,-1,60);
        Mode(Formation.Herd);
        Put(H.Relay,0);Put(H.Over,0);Put(H.Failure,0);Put(H.Air,0);Put(H.Burst,0);Put(H.Rest,10);W.Set(arm,Rig.Omega,0);W.Set(arm,Rig.Sign,0);W.Set(arm,Rig.Wait,0);Put(H.Push,0);Put(H.Shatter,0);Put(H.Age,0);
        Put(H.Launch,0);Put(H.Pull,0);Put(H.Span,0);Put(H.Latch,0);Put(H.Impact,0);Put(H.Energy,8);Put(H.Yaw,0);Put(H.Tilt,0);W.Set(arm,Rig.PitchBias,0);W.Set(arm,Rig.Lift,0);Put(H.Lock,0);Put(H.Last,0);Put(H.RunTime,0);
        Refresh();
    }
    void Tally(){
        int water=0,fall=0;
        {
            var h=W.Current(Drift);
            for(int i=N-1;i>=0;i--)if(Abs(h[i])>=10){
                if(h[i]>0)water++;else fall++;
                W.Destroy(Casualties[i]);
            }
        }
        Put(H.Water,Get(H.Water)+water);Put(H.Fall,Get(H.Fall)+fall);
        if(water+fall>0)Put(H.Failure,1);
        int area=-InitialArea,grass=-Clearing,sheep=0,cows=0;
        var turf=W.Current(G.Left);
        for(int i=0;i<turf.Length;i++)if(turf[i]==0){grass+=Worth(i);area++;}
        Set(J.Area,area);
        int last=-1;float contact=3;var ages=W.Current(A.Age);
        for(int i=0;i<ages.Length;i++){
            if(ages[i]>0)contact=Min(contact,ages[i]);
            if(ages[i]>=Escape.Duration(i)){if(i<Sheep)sheep++;else cows++;if(ages[i]-Dt<Escape.Duration(i))last=i;}
        }
        int n=N;
        void Pay(FastColumn<float> gain,int amount){
            // Moving the checkpoint footprint must not award new recruits.
            int m=benchmark || Respawning?0:int.Min(Limit-n,amount);n+=m;Put(gain,Get(gain)+m);
        }
        Pay(H.GrassGain,grass-(int)Get(H.Eaten));int before=n;Pay(H.SheepGain,125*(sheep-(int)Get(H.Sheep)));Pay(H.CowGain,300*(cows-(int)Get(H.Cows)));
        if(last>=0 && n>before){
            Set(J.X,W.Current(A.X)[last]);Set(J.Y,W.Current(A.Y)[last]+1);Set(J.Z,W.Current(A.Z)[last]);
            Set(J.Reward,n-before+(Get(H.Clock)-Get(J.At)<.27f?Get(J.Reward):0));Set(J.At,Get(H.Clock));
        }
        Put(H.Catch,contact);Put(H.Eaten,grass);Put(H.Sheep,sheep);Put(H.Cows,cows);
        if(n>N)Add(n);
        if(n<2000 && Get(H.Over)==0)Put(H.Over,Get(H.Clock));
        if(Get(H.Z)<-245)Put(H.Check,2);
        if(Get(H.Z)<-459 && Get(H.Goal)==0 && Get(H.Mode)==0)Put(H.Goal,Get(H.Clock));
    }
    public static int Worth(int i){
        int x=i%120-60,z=i/120-470;
        bool rich=(x>=16 || x< -16 && (z> -66 || z< -187)) && z> -277;
        return rich?3:(i*73%101<42?1:0);
    }
    bool Skills(Command input,ref float x,ref float z,ref float u,ref float v,float ax,float az){
        float mode=Get(H.Mode);
        bool startE=input.Bridge && Get(H.Last)==0,startB=input.Ball && Get(H.Lock)==0;
        Put(H.Last,input.Bridge?1:0);Put(H.Lock,input.Ball?1:0);
        Put(H.Burst,Max(0,Get(H.Burst)-Dt));
        if(!input.Ball)Put(H.Energy,Min(8,Get(H.Energy)+Dt*1.6f));
        if(mode==0 && (Get(H.Burst)==0 || startE && Land.Island(x,z)) && !Land.Void(z) && !Land.Water(x,z)){
            if(startE){
                Set(J.Hint,0);Set(J.Until,0);
                Mode(Formation.Bridge);mode=1;Put(H.Burst,0);
                Put(H.OriginX,x);Put(H.OriginZ,z);Put(H.Heading,Bearing(u,v));
                Put(H.Reach,ReachFor(N));Put(H.Span,0);Put(H.Latch,0);Put(H.Pull,0);
            }else if(startB && Get(H.Energy)>.72f){
                Mode(Formation.Ball);mode=2;
                Put(H.Span,0);Put(H.Pull,0);Put(H.Angle,0);Put(H.Walk,0);Put(H.Air,0);Put(H.Shatter,0);
                Put(H.Qx,0);Put(H.Qy,0);Put(H.Qz,0);Put(H.Qw,1);
            }
        }
        if(mode==2 || mode==0 && !Land.Island(x,z))Put(H.Relay,0);
        if(mode==0)return false;
        Put(H.Age,Get(H.Age)+Dt);
        if(mode==1)Extend(input);else Roll(input,ax,az);
        return true;
    }
    void Extend(Command cmd){
        float age=Get(H.Age),span=Get(H.Span),reach=Get(H.Reach),pull=Get(H.Pull),lockTime=Get(H.Latch);
        float x=Get(H.OriginX),z=Get(H.OriginZ),a=Get(H.Heading);
        bool latched=lockTime>0;
        if(!latched && pull==0)a+=Clamp(cmd.X,-1,1)*Dt*(Pi/9);
        float u=Sin(a),v=-Cos(a);Put(H.Heading,a);
        float end=reach;bool gap=false,shore=false;
        for(float t=.1f;t<=reach;t+=.1f){
            float px=x+t*u,pz=z+t*v;
            if(Abs(px)>59 || pz< -469 || pz>129){end=Max(.1f,t-.15f);break;}
            if(Land.Void(pz) || Land.Water(px,pz))gap=true;
            else if(gap){end=Min(reach,t+.42f);shore=true;break;}
        }
        if(!latched){
            if(!cmd.Bridge || pull<0 || (span>=end && gap && !shore && age>.72f+end/12)){
                if(pull==0)Set(J.Failed,span>=end && !shore?2:1);
                pull=-1;span=Max(0,span-14*Dt);
                if(span==0){Mode(Formation.Herd);Put(H.Burst,.8f);pull=0;}
            }else{
                span=Min(end,span+12*Dt*Clamp((age-.12f)*12,0,1));
                if(span>=end && (!gap || shore))lockTime=Dt;
            }
        }else{
            lockTime+=Dt;
            if(!cmd.Bridge || pull>0)pull=Min(1,pull+Dt*13/(span+6));
        }
        float crossing=Min(span,Max(0,lockTime-.15f)*12);
        float cx=x+crossing*u,cz=z+crossing*v;
        Move(cx,Land.Y(cx,cz),cz,u,v,latched?10:0);
        Put(H.Span,span);Put(H.Latch,lockTime);Put(H.Pull,pull);
        if(pull>=1 && crossing>=span){
            Mode(Formation.Herd);Put(H.Burst,.8f);Put(H.Rest,0);
            Put(H.Relay,Land.Island(cx,cz) && z>=-130 && N>=16000?FrontRank(N):0);
            ResetTail(cx,cz,u,v,Land.Island(cx,cz)?4:Land.Water(cx-u,cz-v)?9:40);
        }
    }
    void Rotate(float angle,float u,float v){
        float sn=Sin(angle*.5f),c=Cos(angle*.5f),a=v*sn,b=-u*sn;
        float x=Get(H.Qx),y=Get(H.Qy),z=Get(H.Qz),w=Get(H.Qw);
        float nx=c*x+a*w-b*y,ny=c*y+b*x-a*z,nz=c*z+b*w+a*y,nw=c*w-a*x-b*z;
        float inv=1/Sqrt(nx*nx+ny*ny+nz*nz+nw*nw);
        Put(H.Qx,nx*inv);Put(H.Qy,ny*inv);Put(H.Qz,nz*inv);Put(H.Qw,nw*inv);
        Put(H.Angle,Get(H.Angle)+angle);
    }
    void Roll(Command cmd,float ax,float az){
        float x=Get(H.X),y=Get(H.Y),z=Get(H.Z),u=Get(H.U),v=Get(H.V),speed=Get(H.Speed);
        float age=Get(H.Age),r=RadiusFor(N),air=Get(H.Air);
        Put(H.Radius,r);
        if(cmd.Ball)Put(H.Energy,Max(0,Get(H.Energy)-Dt));
        if(air==0){
            float m=Sqrt(ax*ax+az*az),slope=z< -278 && z>=-330?-v:0;
            if(m>0){
                float a=Bearing(u,v),turn=Clamp(Wrap(Bearing(ax,az)-a),-2.14f*Dt,2.14f*Dt);
                u=Sin(a+turn);v=-Cos(a+turn);
            }
            float target=m>0?14:0;
            speed=Clamp(speed+Dt*(slope*3.35f+Clamp((target-speed)*1.8f,-(slope>0 || z< -330 && z> -338?.18f:6),age<.72f?3:7)),0,22);
            float nx=x+u*speed*Dt,nz=z+v*speed*Dt;
            Land.Resolve(ref nx,ref nz,r*.77f);
            Dam.Block(ref nx,ref nz,x,z,r*.81f,true,this);
            if(Land.Water(nx,nz)){nz=z;nx=x;speed=0;Put(H.Failure,1);}
            float dx=nx-x,dz=nz-z,h=Land.Y(nx,nz)-Land.Y(x,z);
            float ds=Sqrt(dx*dx+dz*dz+h*h);
            Rotate(ds/r,u,v);Put(H.Walk,Get(H.Walk)+ds);
            bool lip=Land.Void(nz),release=!cmd.Ball || Get(H.Energy)<=0;
            x=nx;z=nz;y=Land.Y(x,z);
            if(lip || release && age>=.72f){
                float vertical=(z< -329.8f && z> -339?-v*.258819f*speed:0);
                speed=Sqrt(Max(0,speed*speed-vertical*vertical));
                Put(H.Vy,vertical+(release?5:0));Put(H.Launch,z);Put(H.Drop,y);
                air=Dt;
            }
        }else{
            float vy=Get(H.Vy);
            if(Get(H.Shatter)==0){
                x=Clamp(x+u*speed*Dt,-59,59);z=Clamp(z+v*speed*Dt,-469,129);
                y+=vy*Dt-4.905f*Dt*Dt;vy-=9.81f*Dt;
                if(!cmd.Ball && air<.09f && Get(H.Lock)==0 && vy<6 && Get(H.Launch)<-337 && Get(H.Launch)>-339 && Get(H.Impact)==0){
                    vy+=5;Put(H.Impact,1);
                }
                if(Land.Void(z) && y< -21){
                    Put(H.Shatter,Dt);Put(H.Failure,1);speed=0;
                }
            }else{
                Put(H.Shatter,Get(H.Shatter)+Dt);vy-=9.81f*Dt;y+=vy*Dt;
            }
            Rotate(speed*Dt/r,u,v);
            air+=Dt;Put(H.Vy,vy);
            if((!Land.Void(z) && y<=Land.Y(x,z) && vy<0) || Get(H.Shatter)>1.35f){
                if(Get(H.Shatter)>0)z=-386;
                y=Land.Y(x,z);air=0;Mode(Formation.Herd);Put(H.Burst,.8f);Put(H.Rest,0);Put(H.Impact,0);
                ResetTail(x,z,u,v,Min(30,Max(1,-z-384)));
            }
        }
        Put(H.Air,air);Move(x,y,z,u,v,speed);
    }
}
