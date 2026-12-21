using Engine.Physics.SoftStep;
using Engine.Simulation.Fast;
using Engine.Js.Ecs.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
namespace GuineaHerd;

// Share the dry-stone layout. Only struck stones need active rigid bodies.
sealed class RunWall : IFastSystem
{
    const int Blocks=219;
    public const float Z=-237;
    readonly Wall.Rock[] stones;
    readonly SoftWorld[] worlds=new SoftWorld[5];
    readonly FastTable table;
    public readonly FastColumn<float>[] Col;
    readonly int[] active=new int[5];
    readonly bool[] live=new bool[Blocks*5];
    SoftWorld contact=new(new SoftWorldSettings(),[]);
    readonly SoftPose[] initial=new SoftPose[Blocks];
    static SoftWorld Local()=>new(new SoftWorldSettings{SleepTime=.28f,LinearSlop=.002f,Substeps=1,MaxLinearSpeed=8,MaxAngularSpeed=26},
        [new SoftPlane(1,SoftVector3.UnitY,0,new SoftMaterial(.73f,.21f))]);
    readonly float[] gaps=new float[120];
    readonly SoftTouchingPair[] pairs=new SoftTouchingPair[4096];
    readonly Region sensor=new(Signal.Breach,new(0,.6f,0),12);
    public int Hits;
    public RunWall(FastWorldBuilder b){
        var model=new Wall(new FastWorldBuilder(),true);
        stones=model.Stones;
        for(int i=0;i<Blocks;i++)initial[i]=model.Physics.GetPose(stones[i].Id);
        for(int i=0;i<5;i++)worlds[i]=Local();
        sensor.Place(contact);
        contact.AddBody(SoftBodyDefinition.Box(501,new(1.8f,.45f,.24f),1,SoftMaterial.Default)
            with{IsKinematic=true,FilterGroup=2,FilterMask=4},SoftBodyState.At(new(0,.51f,-4)));
        var t=b.Table("rubble",Blocks*5);table=t.Handle;
        Col=[t.Float("x"),t.Float("y"),t.Float("z"),t.Float("qx"),t.Float("qy"),t.Float("qz"),t.Float("qw"),
            t.Float("sx"),t.Float("sy"),t.Float("sz"),t.Float("type")];
        b.System("rubble",table,this,[],Array.ConvertAll(Col,static a=>(FastColumnRef)a));
    }
    public FastRenderKind Kind{
        get{var l=FastInterpolation.Linear;var c=FastInterpolation.Current;
            return new(4,"rubble",table,new FastRenderPose(Col[0],Col[1],Col[2])){
                Attributes=[new("spin",Col[3..7],[l,l,l,l]),new("block",Col[7..11],[c,c,c,c])]};
        }
    }
    public void Seed(FastWorld w){
        for(int i=0;i<Blocks*5;i++)w.Create(table);
        Array.Fill(active,-1);
    }
    public void Run(in FastChunk c){
        for(int i=0;i<c.Count;i++){
            int j=i+c.Start,k=j/Blocks;
            if(active[k]==0 || active[k]>0 && !live[j])continue;
            var s=stones[j%Blocks];var p=active[k]<0?initial[j%Blocks]:worlds[k].GetPose(s.Id);
            c.Write(Col[0])[i]=p.Position.X+(k-2)*24;c.Write(Col[1])[i]=p.Position.Y;c.Write(Col[2])[i]=Z+p.Position.Z;
            c.Write(Col[3])[i]=p.Rotation.X;c.Write(Col[4])[i]=p.Rotation.Y;c.Write(Col[5])[i]=p.Rotation.Z;c.Write(Col[6])[i]=p.Rotation.W;
            c.Write(Col[7])[i]=s.Radii.X;c.Write(Col[8])[i]=s.Radii.Y;c.Write(Col[9])[i]=s.Radii.Z;c.Write(Col[10])[i]=s.Style;
        }
    }
    public bool Closed(float x)=>gaps[int.Clamp((int)(x+60),0,119)]==0;
    public void Block(ref float nx,ref float nz,float x,float z,float r,bool ball,Pasture g){
        if(Abs(nz-Z)>r || !Closed(nx)){g.Press(0);return;}
        float sign=z>Z?1:-1;
        int k=int.Clamp((int)((nx+60)/24),0,4);float local=nx-(k-2)*24;
        var w=contact;
        if(g.Get(g.H.Push)==0){
        sensor.Anchor(w);
        w.SetPose(501,new(new(local,.51f,sign*.2f),SoftQuaternion.Identity));
        w.Step();
        uint touch=sensor.Touch(pairs.AsSpan(0,w.CopyTouchingPairs(pairs)));
        w.SetPose(501,new(new(local,.51f,-9),SoftQuaternion.Identity));
        if(touch==0){nz=Z+sign*r;return;}
        }
        float push=g.Press(ball?1:Dt*.66f);
        if(push<1){nz=Z+sign*r;return;}
        Hits++;g.Press(0);
        for(int i=0;i<120;i++)if(Abs(i-59.5f-nx)<4.5f)gaps[i]=1;
        for(int j=int.Max(k-1,0);j<=int.Min(4,k+1);j++){
            if(Abs((j-2)*24-nx)>17)continue;
            // Frozen stones stay in FastWorld. Wake a narrow band at the impact point.
            active[j]=102;
            var localWorld=worlds[j]=Local();
            for(int i=0;i<Blocks;i++){
                var stone=stones[i];int row=j*Blocks+i;
                var cols=g.W;
                float gx=cols.Current(Col[0])[row];
                if(!(live[row]=Abs(gx-nx)<5.35f))continue;
                var pos=new SoftVector3(gx-(j-2)*24,cols.Current(Col[1])[row],cols.Current(Col[2])[row]-Z);
                var rot=new SoftQuaternion(cols.Current(Col[3])[row],cols.Current(Col[4])[row],cols.Current(Col[5])[row],cols.Current(Col[6])[row]);
                var size=stone.Radii;
                localWorld.AddBody(SoftBodyDefinition.Box(stone.Id,size,80*size.X*size.Y*size.Z,new SoftMaterial(.73f,.21f)),
                    new SoftBodyState(pos,rot,default,default));
            }
            foreach(var s in stones){
                if(!live[j*Blocks+(int)s.Id-10])continue;
                var p=worlds[j].GetPose(s.Id).Position;
                float dx=p.X+(j-2)*24-nx;
                if(Abs(dx)>4.9f || Abs(p.Z)>1)continue;
                float m=80*s.Radii.X*s.Radii.Y*s.Radii.Z*(ball?1:.67f);
                worlds[j].ApplyImpulseAtPoint(s.Id,new(m*(dx*.7f+(dx>0?1:-1)),m*(1+3*Noise((int)s.Id)),-sign*m*(3.9f+Noise((int)s.Id+7))),
                    new(p.X+s.Radii.X*.15f,p.Y+s.Radii.Y*.21f,p.Z));
            }
        }
    }
    public void Step(){for(int i=0;i<5;i++)if(active[i]<0)active[i]=0;else if(active[i]>0 && --active[i]>0)worlds[i].Step();}
    public void Save(BinaryWriter b){
        b.Write(Hits);foreach(bool l in live)b.Write(l);var state=contact.Save();b.Write(state.Length);b.Write(state);foreach(float a in gaps)b.Write(a);
        for(int i=0;i<5;i++){b.Write(active[i]);var s=worlds[i].Save();b.Write(s.Length);b.Write(s);}
    }
    public void Load(BinaryReader b){
        Hits=b.ReadInt32();for(int i=0;i<live.Length;i++)live[i]=b.ReadBoolean();contact=SoftWorld.Load(b.ReadBytes(b.ReadInt32()));for(int i=0;i<120;i++)gaps[i]=b.ReadSingle();
        for(int i=0;i<5;i++){active[i]=b.ReadInt32();worlds[i]=SoftWorld.Load(b.ReadBytes(b.ReadInt32()));}
    }
}
