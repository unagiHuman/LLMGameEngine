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
    public Wall(FastWorldBuilder builder){
        var mat=new SoftMaterial(.73f,.21f);
        Physics=new SoftWorld(new SoftWorldSettings{SleepSpeed=.108f,SleepTime=.28f,LinearSlop=.002f,Substeps=5,MaxLinearSpeed=8,MaxAngularSpeed=26},
            [new SoftPlane(1,SoftVector3.UnitY,0,mat),new SoftPlane(2,new(1,0,0),-12,mat),new SoftPlane(3,new(-1,0,0),-12,mat)]);
        List<Rock> list=[];
        float y=0;
        for(int row=0;row<5;row++){
            float h=row switch {0=>.31f,1=>.29f,2=>.27f,3=>.246f,_=>.205f};
            // Alternate headers at each end. Three open joints beneath bridging stones.
            float left=-11.98f;
            for(int j=1;j<=48+row%2;j++){
                int k=list.Count;
                float right=j==48+row%2?11.98f:-12+j*.5f-.25f*(row%2)+.088f*(Noise(935+k)-.5f);
                float lo=left,hi=right;
                if(row==2){
                    for(int slit=-1;slit<=1;slit++){
                        if(Abs(lo-slit)<.08f)lo=slit+.121f;
                        if(Abs(hi-slit)<.08f)hi=slit-.121f;
                    }
                }
                left=right;
                float height=row==4?h+.10f*(Noise(877+k)-.5f):h;
                var half=new SoftVector3((hi-lo-.007f)*.5f,height*.5f,.22f-.012f*row+.02f*(Noise(k+92)-.5f));
                var pos=new SoftVector3((lo+hi)*.5f,y+half.Y,.035f*(Noise(k+170)-.5f));
                uint id=(uint)(10+k);
                list.Add(new(id,half,pos,(int)(Noise(913+k)*12)));
                Physics.AddBody(SoftBodyDefinition.Box(id,half,80*half.X*half.Y*half.Z,mat) with {FilterMask=3},SoftBodyState.At(pos));
            }
            y+=h;
        }
        Stones=list.ToArray();poses=new SoftPose[Stones.Length];
        Physics.AddBody(SoftBodyDefinition.StaticBox(Prop,new(4.2f,.54f,.04f),mat) with {FilterGroup=1,FilterMask=1},
            SoftBodyState.At(new(0,.54f,.302f)));
        for(int i=0;i<96;i++)Physics.Step();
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
            11=>(int)c.Name,12=>c.Tick,13=>c.Other,_=>Pressure};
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
            float goal=When(Signal.Arrival)==0?Free(x,t):Min(Free(x,t),-.266f+.091f*Smooth((Pressure-.67f)*3)*Smooth(1-Abs(x)*.28f));
            if(burst>0){
                if(Tick-burst==36)Physics.SetCollision(id,2,4,false);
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
                for(int k=0;k<6;k++){
                    float threshold=.16f+k*.136f;
                    if(old<threshold && Pressure>=threshold){
                        var r=Stones[218+(k%2==0?1:-1)*(k+1)];
                        Physics.ApplyLinearImpulse(r.Id,new(.12f*(k-3),.24f,.98f+.08f*k));
                    }
                }
                if(Pressure<1)continue;
                Physics.RemoveBody(Prop);
                // The wedged keystones unload off-centre as the bottom row slips.
                foreach(var r in Stones){
                    if(r.Start.Y<.5f || Abs(r.Start.X)>3.42f)continue;
                    var pos=Physics.GetPose(r.Id).Position;
                    if(Abs(pos.Z)>.31f)continue;
                    float mass=80*r.Radii.X*r.Radii.Y*r.Radii.Z;
                    float force=1.1f+2.2f*Noise((int)r.Id+52);
                    Physics.ApplyImpulseAtPoint(r.Id,new(.38f*pos.X*mass,force*.68f*mass,force*mass),
                        new(pos.X+.035f,pos.Y+.031f,pos.Z-.024f));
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
        Array.Clear(roof);Array.Clear(barrier);
        int shifted=0;
        for(int i=0;i<Stones.Length;i++){
            var r=Stones[i];var p=poses[i]=Physics.GetPose(r.Id);
            var v=p.Position;var h=Extent(p.Rotation,r.Radii);
            if(Abs(r.Start.X)<4 && Abs(v.Z)>.36f)shifted++;
            int left=X(v.X-h.X-.11f),right=X(v.X+h.X+.11f);
            int start=int.Max(0,Z(v.Z-h.Z-.15f)),end=int.Min(H-1,Z(v.Z+h.Z+.15f));
            for(int j=left;j<=right;j++){
                if(Abs(v.Z)<.36f)barrier[j]=Max(barrier[j],v.Y+h.Y);
                for(int row=start;row<=end;row++){
                    int k=row*W+j;roof[k]=Max(roof[k],v.Y+h.Y);
                }
            }
        }
        Opening=Min(8,shifted*.1f);
        int release=When(Signal.Breach);
        float age=release==0?0:(Tick-release)*Dt;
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
            float leading=Max(nose,Origin+2.48f+Lip(x)*Smooth(age-.64f));
            leading=Min(leading,nose+Max(0,age-.63f)*3.92f);
            // Outlying shoulders creep across the surviving courses later.
            float roll=Min(leading,-.27f+Max(0,age-1.1f-.15f*bank)*2.2f);
            leading=roll+(leading-roll)*clear;
            front[j]=Min(nose,-.27f)+(leading-Min(nose,-.27f))*Max(clear,climb)-.145f;
        }
        // Keep the leading edge coherent if an isolated stone rolls back.
        if(age>0){
            for(int j=1;j<W;j++)front[j]=Min(front[j],front[j-1]+.72f);
            for(int j=W-2;j>=0;j--)front[j]=Min(front[j],front[j+1]+.72f);
        }
        // Ramp up and down the remnants rather than snapping onto a box.
        for(int k=W;k<roof.Length;k++)roof[k]=Max(roof[k],roof[k-W]-.145f);
        for(int k=roof.Length-W-1;k>=0;k--)roof[k]=Max(roof[k],roof[k+W]-.145f);
    }

    // Three runners from the second tier scramble through the open joints
    // and duck back under the arch before its supporting stones move.
    public void Peep(int slit,ref float x,ref float y,ref float z,ref float turn,ref float pitch,ref float skin){
        if(PressStart==0 || Pressure>=1)return;
        float f=Pressure-.052f*Abs(slit);
        float reach=Smooth((f-.015f)*5.5f)*(1-Smooth((Pressure-.8f)*5));
        float look=Sin(Tick*.084f+slit*2);
        x+=(slit+.017f*look-x)*reach;
        y+=(.607f+.016f*Abs(look)-y)*reach;
        z+=(.222f+.023f*look-z)*Smooth((f-.20f)*7)*(1-Smooth((Pressure-.68f)*8));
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
            int k=Z(z)*W+X(x);
            float floor=roof[k]*Smooth((z+1.62f)*.92f)*Smooth((end+.41f)*20);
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
        return file.ToArray();
    }
    public void Load(FastWorld world,byte[] bytes){
        using var b=new BinaryReader(new MemoryStream(bytes));
        world.Load(b.ReadBytes(b.ReadInt32()));Physics=SoftWorld.Load(b.ReadBytes(b.ReadInt32()));
        Tick=b.ReadInt32();PressStart=b.ReadInt32();Pressure=b.ReadSingle();EventCount=b.ReadInt32();
        for(int i=0;i<EventCount;i++)Events[i]=new((Signal)b.ReadInt32(),b.ReadInt32(),b.ReadUInt32());
        Scan();
    }
}
