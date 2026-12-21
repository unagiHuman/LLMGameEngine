using Engine.Physics.SoftStep;
using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

enum Signal { Arrival, Breach, Passage, Burrow }
readonly record struct Contact(Signal Name,int Tick,uint Other);

// SoftStep doesn't emit static/kinematic sensor pairs. A free sensor is
// re-anchored at the beginning of every tick. Only the tread sees it.
readonly record struct Region(Signal Name,SoftVector3 Centre,float HalfWidth)
{
    public uint Id=>800+(uint)Name;
    public void Place(SoftWorld w)=>w.AddBody(SoftBodyDefinition.Box(Id,new(HalfWidth,.84f,.07f),1,SoftMaterial.Default)
        with {IsSensor=true,FilterGroup=4,FilterMask=2},SoftBodyState.At(Centre));
    public void Anchor(SoftWorld w){
        w.SetPose(Id,new(Centre,SoftQuaternion.Identity));w.SetVelocity(Id,default);
    }
    public uint Touch(ReadOnlySpan<SoftTouchingPair> pairs){
        foreach(var pair in pairs)if((uint)pair.Key==Id)return (uint)(pair.Key>>32);
        return 0;
    }
}

sealed class Wall : IFastSystem
{
    public readonly record struct Rock(uint Id,SoftVector3 Radii,SoftVector3 Start,int Style);
    public readonly Rock[] Stones;
    public SoftWorld Physics {get;private set;}
    const uint Prop=400,First=500;
    const int Feet=20;
    const float StepWidth=1.2f;
    readonly Region[] gates=[new(Signal.Arrival,new(0,.65f,-1),12),
        new(Signal.Breach,new(0,.65f,-.22f),2),new(Signal.Passage,new(0,.65f,2),5)];
    readonly SoftTouchingPair[] pairs=new SoftTouchingPair[4096];
    public readonly Contact[] Events=new Contact[4];
    public int EventCount,Tick;
    public float Pressure,Opening;
    public int PressStart;
    bool settled;
    public int When(Signal name){
        for(int i=0;i<EventCount;i++)if(Events[i].Name==name)return Events[i].Tick;
        return 0;
    }
    static float Smooth(float x){x=Clamp(x,0,1);return x*x*(3-2*x);}
    static float Lip(float x)=>1.06f*Cos(x*1.27f)+.32f*Cos(x*2.74f)-.067f*Abs(x);
    static float Free(float x,float t)=>-10.1f+ValleyFlow.Advance(t)+Lip(x);
    static float FootX(int j)=>(j-9.5f)*StepWidth;
    readonly float[] toe=new float[Feet];
    readonly SoftPose[] poses;
    readonly SoftVector3[] joints=new SoftVector3[3];
    readonly int[] coping=new int[5];
    readonly FastTable table;
    public readonly FastColumn<float>[] Columns;
    public FastRenderKind Kind {
        get{
            var a=Columns;var l=FastInterpolation.Linear;var c=FastInterpolation.Current;
            return new(2,"stone",table,new FastRenderPose(a[0],a[1],a[2])){
                Attributes=[new FastRenderAttribute("spin",a[3..7],[l,l,l,l]),
                    new FastRenderAttribute("block",a[7..11],[c,c,c,c]),
                    new FastRenderAttribute("cue",a[11..15],[c,c,c,c])]};
        }
    }
    public Wall(FastWorldBuilder builder,bool play=false){
        var mat=new SoftMaterial(.73f,.21f);
        Physics=new SoftWorld(new SoftWorldSettings{SleepSpeed=.108f,SleepTime=.28f,LinearSlop=.002f,Substeps=play?2:5,MaxLinearSpeed=8,MaxAngularSpeed=26},
            [new SoftPlane(1,SoftVector3.UnitY,0,mat),new SoftPlane(2,new(1,0,0),-12,mat),new SoftPlane(3,new(-1,0,0),-12,mat)]);
        List<Rock> list=[];
        // Work in short spans. A flat sill can carry a pair of smaller
        // stones, and a single broad cap can straddle their joint.
        void Lay(float l,float r,float bottom,float top){
            int i=list.Count;
            float x=(l+r)*.5f;
            float curve=Smooth((Abs(x)-2)*.25f);
            float z=curve*(.102f*Sin(.76f*x)+.042f*Sin(1.7f*x))+.042f*(Noise(i+170)-.5f);
            var half=new SoftVector3((r-l-.018f)*.5f,(top-bottom)*.5f,
                .178f+.047f*Noise(i+92)+.027f*(.53f-bottom));
            var pos=new SoftVector3(x,bottom+half.Y,z);
            uint id=(uint)(10+i);
            list.Add(new(id,half,pos,(int)(Noise(913+i)*12)));
            var yaw=SoftQuaternion.FromAxisAngle(SoftVector3.UnitY,.076f*(Noise(i+733)-.5f));
            Physics.AddBody(SoftBodyDefinition.Box(id,half,80*half.X*half.Y*half.Z,mat)
                with {FilterMask=3},new SoftBodyState(pos,yaw,default,default));
        }
        void Slot(int lane,float l,float r,float sill,float head,float width,float offset){
            float x=(l+r)*.5f+offset;
            joints[lane+1]=new(x,sill,0);
            if(sill>.52f){
                Lay(l,l+.28f,0,sill);Lay(l+.28f,r,0,.34f);Lay(l+.28f,r,.34f,sill);
            }else Lay(l,r,0,sill);
            Lay(l,x-width*.5f,sill,head);Lay(x+width*.5f,r,sill,head);
            float cap=head+(lane==0?.375f:.238f);
            Lay(l,r,head,cap);
            if(cap<1.12f){
                Lay(l,x+.084f,cap,cap+.163f);Lay(x+.084f,r,cap,cap+.259f);
            }
        }
        Slot(0,-.4f,.378f,.427f,.659f,.237f,.011f);
        Slot(-1,-1.95f,-1.288f,.645f,.833f,.174f,-.038f);
        Slot(1,2.26f,3.01f,.318f,.61f,.192f,.071f);
        Lay(-1.288f,-.873f,0,.376f);Lay(-1.288f,-.873f,.376f,.555f);
        Lay(-.873f,-.4f,0,.555f);Lay(-1.288f,-.649f,.555f,1.074f);
        Lay(-.649f,-.4f,.555f,.861f);Lay(-.649f,-.4f,.861f,1.074f);
        Lay(-1.288f,-.932f,1.074f,1.347f);Lay(-.932f,-.4f,1.074f,1.273f);
        void Stretch(float l,float r,int spans,int seed){
            float start=l;
            for(int j=0;j<spans;j++){
                int a=seed+j*19;
                float end=j==spans-1?r:l+(r-l)*(j+1)/spans+.133f*(Noise(a)-.5f);
                float mid=.5f*(start+end);
                float crown=1.19f+.129f*Sin(mid*1.56f)+.148f*(Noise(a+1)-.5f);
                float bed=crown*(.39f+.174f*Noise(a+2));
                float split=mid+.216f*(Noise(a+3)-.5f);
                void Stack(float x0,float x1,float y0,float y1,int s){
                    if(y1-y0<.414f || (y1-y0<.584f && Noise(s)<.43f))Lay(x0,x1,y0,y1);
                    else{
                        float seam=y0+.15f+(y1-y0-.30f)*Noise(s+1);
                        Lay(x0,x1,y0,seam);
                        if(x1-x0>.474f && Noise(s+2)<.53f){
                            float notch=x0+.209f;
                            Lay(x0,notch,seam,y1);Lay(notch,x1,seam,y1);
                        }else Lay(x0,x1,seam,y1);
                    }
                }
                Stack(start,split,0,bed,a+4);Stack(split,end,0,bed,a+7);
                float key=mid-.145f+.123f*(Noise(a+10)-.5f);
                float shoulder=end-.242f-.103f*Noise(a+11);
                Stack(start,key,bed,crown+.23f*(Noise(a+12)-.5f),a+13);
                Stack(key,shoulder,bed,crown,a+16);
                Stack(shoulder,end,bed,crown+.216f*(Noise(a+18)-.5f),a+21);
                start=end;
            }
        }
        Stretch(-11.97f,-1.95f,9,138);
        Stretch(.378f,2.26f,2,502);
        Stretch(3.01f,11.97f,8,804);
        Stones=list.ToArray();poses=new SoftPose[Stones.Length];
        order=new int[Stones.Length];extents=new SoftVector3[Stones.Length];
        for(int k=0;k<coping.Length;k++){
            float target=k%2==0?1.2f+.47f*k:-1.12f-.39f*k;
            float best=-100;
            for(int i=0;i<Stones.Length;i++){
                var s=Stones[i];
                float score=s.Start.Y+s.Radii.Y-Abs(s.Start.X-target);
                if(score>best){best=score;coping[k]=i;}
            }
        }
        Physics.AddBody(SoftBodyDefinition.StaticBox(Prop,new(4.2f,.54f,.04f),mat) with {FilterGroup=1,FilterMask=1},
            SoftBodyState.At(new(0,.54f,.435f)));
        for(int i=0;i<148;i++)Physics.Step();
        for(int j=0;j<Feet;j++){
            float x=FootX(j);
            float h=.16f+.16f*Noise(j+155);
            Physics.AddBody(SoftBodyDefinition.Box(First+(uint)j,new(.568f,h,.22f),1,mat)
                with{IsKinematic=true,FilterGroup=2,FilterMask=5},SoftBodyState.At(new(x,h+.037f,Free(x,0)-.22f)));
        }
        foreach(var g in gates)g.Place(Physics);
        Scan();
        var b=builder.Table("stone",Stones.Length);table=b.Handle;
        Columns=[b.Float("x"),b.Float("y"),b.Float("z"),b.Float("qx"),b.Float("qy"),b.Float("qz"),b.Float("qw"),
            b.Float("sx"),b.Float("sy"),b.Float("sz"),b.Float("style"),b.Float("name"),b.Float("tick"),b.Float("other"),b.Float("load")];
        builder.System("masonry",table,this,[],Array.ConvertAll(Columns,static c=>(FastColumnRef)c));
    }
    public void Seed(FastWorld world){
        for(int i=0;i<Stones.Length;i++){
            var e=world.Create(table);
            for(int k=0;k<Columns.Length;k++)world.Set(e,Columns[k],Value(i,k));
        }
    }
    float Value(int i,int k){
        var p=poses[i];var r=Stones[i];var c=i<EventCount?Events[i]:default;
        return k switch{0=>p.Position.X,1=>p.Position.Y,2=>p.Position.Z,3=>p.Rotation.X,4=>p.Rotation.Y,
            5=>p.Rotation.Z,6=>p.Rotation.W,7=>r.Radii.X,8=>r.Radii.Y,9=>r.Radii.Z,10=>r.Style,
            11=>(int)c.Name,12=>c.Tick,13=>c.Other,
            // The last cue is reserved for the renderer's settled flag.
            _=>i==Stones.Length-1?(settled?1:0):Pressure};
    }
    public void Run(in FastChunk c){
        for(int j=0;j<Columns.Length;j++){
            var values=c.Write(Columns[j]);
            for(int i=0;i<c.Count;i++)values[i]=Value(i+c.Start,j);
        }
    }

    public void Step(){
        Tick++;
        float t=Tick*Dt;
        int burst=When(Signal.Breach);
        foreach(var g in gates)g.Anchor(Physics);
        for(int j=0;j<Feet;j++){
            uint id=First+(uint)j;
            float x=FootX(j);
            float goal=When(Signal.Arrival)==0?Free(x,t):Min(Free(x,t),-.27f-.14f*Smooth((Abs(x)-2)*.36f)+.166f*Smooth((Pressure-.572f)*5)*Smooth(1-Abs(x)*.28f));
            if(burst>0){
                if(Tick-burst==13+j%4*3)Physics.SetCollision(id,2,4,false);
                float power=Smooth((4.75f-Abs(x))*.56f);
                float age=(Tick-burst)*Dt;
                float thrust=Max(0,age-.067f*Abs(x));
                goal+=power*(4.66f+1.28f*Lip(x))*Min(thrust,.86f)*Smooth(thrust*6);
            }
            Physics.SetVelocity(id,new(new(0,0,Clamp((goal-toe[j])*Hz,-5.5f,6)),default));
        }
        Physics.Step();
        int n=Physics.CopyTouchingPairs(pairs);
        foreach(var g in gates){
            if(When(g.Name)!=0)continue;
            uint other=g.Touch(pairs.AsSpan(0,n));if(other==0)continue;
            if(g.Name==Signal.Breach){
                if(PressStart==0)PressStart=Tick;
                float old=Pressure;
                Pressure=Min(1,old+Dt*Clamp((Free(0,t)+.4f)*.31f,.14f,1)/2.91f);
                // Loose coping stones go before the braced courses.
                for(int k=0;k<coping.Length;k++){
                    float threshold=.176f+k*.17f;
                    if(old<threshold && Pressure>=threshold){
                        var r=Stones[coping[k]];
                        float m=80*r.Radii.X*r.Radii.Y*r.Radii.Z;
                        Physics.ApplyLinearImpulse(r.Id,new(.24f*r.Start.X*m,.98f*m,(2.38f+.13f*k)*m));
                    }
                }
                if(Pressure<1)continue;
                Physics.RemoveBody(Prop);
                // The wedged keystones unload off-centre as the bottom row slips.
                foreach(var r in Stones){
                    if(Abs(r.Start.X)>3.42f)continue;
                    var pos=Physics.GetPose(r.Id).Position;
                    if(Abs(pos.Z)>.31f)continue;
                    float mass=80*r.Radii.X*r.Radii.Y*r.Radii.Z;
                    float spin=Noise((int)r.Id+138)-.5f;
                    float force=2.15f+2.43f*Noise((int)r.Id+52);
                    float lift=1.28f+1.83f*Noise((int)r.Id+90);
                    float sideways=.48f*pos.X+(pos.X>0?.62f:-.62f)+spin;
                    Physics.ApplyImpulseAtPoint(r.Id,new(sideways*mass,lift*mass,force*mass),
                        new(pos.X+.38f*spin*r.Radii.X,pos.Y+.24f*r.Radii.Y,pos.Z-.13f*r.Radii.Z));
                }
            }
            Events[EventCount++]=new(g.Name,Tick,other);
        }
        Scan();
    }
    // Swept cross section of the stones. Upper envelopes include room for
    // the snout and shoulders. Rebuild from the actual boxes, even on load.
    const int W=208,H=208;
    readonly float[] roof=new float[W*H],barrier=new float[W],front=new float[W];
    // The coarse envelope is only for load paths. Feet sample the upper
    // surface of the rotated block on a separate 6.25 cm grid.
    readonly float[] footing=new float[4*W*H];
    static bool Cut(SoftVector3 axis,float r,float x,float z,ref float low,ref float high){
        float d=x*axis.X+z*axis.Z;
        if(Abs(axis.Y)<.0001f)return Abs(d)<=r;
        float a=(-r-d)/axis.Y,b=(r-d)/axis.Y;
        low=Max(low,Min(a,b));high=Min(high,Max(a,b));
        return low<=high;
    }
    void Support(int i,int left,int right,int start,int end){
        var p=poses[i];var v=p.Position;var q=p.Rotation;var r=Stones[i].Radii;
        var a=q.Rotate(new(1,0,0));var b=q.Rotate(SoftVector3.UnitY);var c=q.Rotate(new(0,0,1));
        for(int row=start*2;row<=end*2+1;row++)
        for(int j=left*2;j<=right*2+1;j++){
            float dx=(j-207.5f)/16-v.X,dz=(row-95.5f)/16-v.Z;
            // A belly spans several sample points. Pad the bearing area
            // around the centre of a thin slab even when standing on edge.
            int k=row*W*2+j;
            float d2=dx*dx+dz*dz;
            if(d2<.0361f)footing[k]=Max(footing[k],v.Y+Min(.094f,extents[i].Y)-1.31f*d2);
            float low=-1,high=1;
            if(!Cut(a,r.X,dx,dz,ref low,ref high) || !Cut(b,r.Y,dx,dz,ref low,ref high) ||
                !Cut(c,r.Z,dx,dz,ref low,ref high))continue;
            footing[k]=Max(footing[k],v.Y+high-.019f);
        }
    }
    readonly float[] fence=new float[W];
    readonly int[] order;
    readonly SoftVector3[] extents;
    public static SoftVector3 Extent(SoftQuaternion q,SoftVector3 h){
        var a=q.Rotate(new(h.X,0,0));var b=q.Rotate(new(0,h.Y,0));var c=q.Rotate(new(0,0,h.Z));
        return new(Abs(a.X)+Abs(b.X)+Abs(c.X),Abs(a.Y)+Abs(b.Y)+Abs(c.Y),Abs(a.Z)+Abs(b.Z)+Abs(c.Z));
    }
    static int X(float x)=>(int)(104+8*x);
    static int Z(float z)=>(int)(48+8*z);
    float surge;
    public float LoadFactor {get;private set;}
    public float Origin;
    void Scan(){
        for(int j=0;j<Feet;j++)toe[j]=Physics.GetPose(First+(uint)j).Position.Z+.22f;
        int release=When(Signal.Breach);
        float age=release==0?0:(Tick-release)*Dt;
        if(release>0){
            Array.Clear(footing);Array.Clear(roof);Array.Clear(barrier);Array.Fill(fence,20);
        }
        settled=release>0;
        int shifted=0;
        for(int i=0;i<Stones.Length;i++){
            var r=Stones[i];var p=poses[i]=Physics.GetPose(r.Id);
            var v=p.Position;
            if(Abs(r.Start.X)<4 && Abs(v.Z)>.36f)shifted++;
            if(release==0)continue;
            if(settled && !Physics.GetSleepState(r.Id).Asleep)settled=false;
            extents[i]=Extent(p.Rotation,r.Radii);
            int m=i;
            while(m>0 && poses[order[m-1]].Position.Y>v.Y){order[m]=order[m-1];m--;}
            order[m]=i;
        }
        Opening=Min(8,shifted*.1f);
        // Build support from below. A thrown block bars the approach, but
        // can never become a platform for the leading layer in midair.
        float climbLimit=.21f+Smooth((age-.63f)*1.76f)*1.72f;
        if(release>0)foreach(int i in order){
            var v=poses[i].Position;var h=extents[i];
            int left=X(v.X-h.X-.036f),right=X(v.X+h.X+.036f);
            int start=int.Max(0,Z(v.Z-h.Z-.036f)),end=int.Min(H-1,Z(v.Z+h.Z+.036f));
            float top=v.Y+h.Y;
            // A resting lintel also bears over the gap between its two feet.
            bool rests=v.Y-h.Y<.044f;
            if(!rests){
                for(int row=start;row<=end && !rests;row++)
                for(int j=left;j<=right;j++)
                    if(roof[row*W+j]>=v.Y-h.Y-.026f){rests=true;break;}
            }
            if(rests)Support(i,left,right,start,end);
            for(int j=left;j<=right;j++){
                if(Abs(v.Z)<.36f)barrier[j]=Max(barrier[j],v.Y+h.Y);
                if(!rests || top>climbLimit)fence[j]=Min(fence[j],v.Z-h.Z-.19f);
                if(rests)for(int row=start;row<=end;row++){
                    int k=row*W+j;
                    roof[k]=Max(roof[k],top);
                }
            }
        }
        surge=Smooth(age*.64f);
        LoadFactor=(.26f*Smooth((Tick-PressStart)*Dt)+.74f*Pressure)*(PressStart==0?0:1)*(1-surge);
        float t=Tick*Dt;
        Origin=Min(-12.6f+ValleyFlow.Advance(t),-2.58f)+Min(age,6)*3.17f*Smooth(age*3);
        for(int j=0;j<W;j++){
            float x=(j-104)*.125f;
            float u=Clamp(x/StepWidth+9.5f,0,Feet-1);
            int l=(int)u;
            float nose=toe[l]+(toe[int.Min(l+1,Feet-1)]-toe[l])*(u-l);
            float clear=Smooth((Opening*.5f-Abs(x)+.75f)*.82f)*Smooth(1.22f-barrier[j]);
            float bank=Abs(x);
            float climb=Smooth((age-1.35f-.19f*bank-.34f*Sin(x*1.5f))*.64f);
            climb*=1-Smooth((bank-7.8f)*.47f);
            float ripple=Sin(2.14f*x+.57f*age+.78f*Sin(x-.84f*age));
            float tongue=Lip(x)+.83f*ripple+.34f*Cos(3.27f*x-.86f*age)-.17f*bank;
            float leading=Max(nose,Origin+2.48f+tongue*Smooth(age-.64f));
            leading=Min(leading,nose+Max(0,age-.63f)*3.92f);
            // Outlying shoulders creep across the surviving courses later.
            float roll=Min(leading,-.27f+Max(0,age-1.1f-.15f*bank)*2.2f);
            leading=roll+(leading-roll)*clear;
            float limit=Min(nose,-.27f)+(leading-Min(nose,-.27f))*Max(clear,climb)-.145f;
            // Removing an obstruction must not teleport a tongue forward.
            front[j]=release>0 ? Min(front[j]+6*Dt,limit) : limit;
        }
        if(release>0){
            for(int j=1;j<W-1;j++)
                front[j]=Min(front[j],Min(fence[j],Min(fence[j-1],fence[j+1])));
            float slope=.296f+.42f*Smooth((age-1.14f)*1.7f);
            for(int j=1;j<W;j++)front[j]=Min(front[j],front[j-1]+slope);
            for(int j=W-2;j>=0;j--)front[j]=Min(front[j],front[j+1]+slope);
        }
    }

    // Three runners from the second tier scramble through the open joints
    // and duck back under the arch before its supporting stones move.
    public void Peep(int slit,ref float x,ref float y,ref float z,ref float turn,ref float pitch,ref float skin){
        if(PressStart==0 || Pressure>=1)return;
        float f=Pressure-.052f*Abs(slit);
        float reach=Smooth(f*10)*(1-Smooth((Pressure-.8f)*5));
        float look=Sin(Tick*.084f+slit*2);
        var joint=joints[slit+1];
        x+=(joint.X+.017f*look-x)*reach;
        y+=(joint.Y+.008f+.009f*Abs(look)-y)*reach;
        z+=(.164f+.017f*look-z)*Smooth((f-.028f)*10)*(1-Smooth((Pressure-.65f)*7));
        turn+=(.22f*look-turn)*reach;
        pitch+=(.09f*look-pitch)*reach;
        if(reach>0)skin=1.28f;
    }

    public void Shape(float seed,ref float x,ref float y,ref float z,ref float turn,ref float pitch,ref float skin){
        if(Origin-z>39)return;
        float reach=Origin+2.5f-z;
        float weight=1-Smooth(reach/41);
        float u=x-Valley.Bend(z);
        int j=X(u);
        float end=front[j]+(front[j+1]-front[j])*(u*8+104-j);
        float squeeze=1-Smooth((reach-5)*.106f);
        float rise=LoadFactor*Smooth(1-Abs(u)*.081f);
        z+=weight*(end-Origin-2.5f)+Min(.755f,rise*1.23f)*Max(0,reach)*squeeze;
        z=Min(z,end);
        x=u+Valley.Bend(z);
        if(skin>.5f){
            turn+=.78f*(seed-.5f);
            skin=1+(skin-1)*.78f;
        }
        if(z< -6)return;
        if(z<0 && rise>0){
            float curl=rise*Smooth((z+5)*.32f);
            y*=1+curl*.27f;
            pitch+=curl*.17f;
        }
        if(z<19 && surge>0 && end>-.41f){
            int k=(int)(96+16*z)*W*2+(int)(208+16*x);
            float floor=footing[k];
            y=Max(y+.12f*floor,floor+y*.39f);
            if(skin<0 && floor>.03f)skin=-1.65f;
        }
    }

    public byte[] Save(FastWorld world){
        using var file=new MemoryStream();using var b=new BinaryWriter(file);
        var a=world.Save();var s=Physics.Save();
        b.Write(a.Length);b.Write(a);b.Write(s.Length);b.Write(s);
        b.Write(Tick);b.Write(PressStart);b.Write(Pressure);b.Write(EventCount);
        for(int i=0;i<EventCount;i++){var e=Events[i];b.Write((int)e.Name);b.Write(e.Tick);b.Write(e.Other);}
        foreach(float z in front)b.Write(z);
        return file.ToArray();
    }
    public void Load(FastWorld world,byte[] bytes){
        using var b=new BinaryReader(new MemoryStream(bytes));
        world.Load(b.ReadBytes(b.ReadInt32()));Physics=SoftWorld.Load(b.ReadBytes(b.ReadInt32()));
        Tick=b.ReadInt32();PressStart=b.ReadInt32();Pressure=b.ReadSingle();EventCount=b.ReadInt32();
        for(int i=0;i<EventCount;i++)Events[i]=new((Signal)b.ReadInt32(),b.ReadInt32(),b.ReadUInt32());
        Scan();
        for(int j=0;j<W;j++)front[j]=b.ReadSingle();
    }
}
