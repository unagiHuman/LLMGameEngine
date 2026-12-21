using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Pasture;

namespace GuineaHerd;

// Shared metre grid. Two triangles per square, split from NW to SE.
sealed class Land
{
    public static int Cell(float x,float z)=>(int)(x+60)+120*(int)(z+470);
    readonly float[] height=new float[121*601];
    readonly record struct Obstacle(float X,float Z,float Radius,int Kind);
    readonly List<Obstacle> obstacles=[];
    readonly int[] lookup=new int[Cells];
    public Land(){
        for(int i=0;i<height.Length;i++){
            int x=i%121-60,z=i/121-470;
            float d=-z;
            height[i]=d>=384?-21+Max(0,4-.002f*(x*x+(d-464)*(d-464))):
                d>=330?-11.144f+(d-330)*.268f:
                d>=278?-(d-278)*.21430769f:
                d>=158?Min(1,Min((d-158)*.08f,Abs(d-237)*.05f))*1.65f:
                d>=130?0:Min(1,(130-d)*.09f)*(.68f*Sin(.069f*x+.05f*z)+.5f*Cos(.091f*z-.034f*x)+.21f*Sin(.151f*x-.112f*z));
        }
        void Add(float x,float z,float r,int kind){
            obstacles.Add(new(x,z,r,kind));
            for(int i=0;i<Cells;i++){
                float a=i%120-59.5f-x,b=i/120-469.5f-z;
                if(a*a+b*b<(r+2)*(r+2))lookup[i]=obstacles.Count;
            }
        }
        Add(-33,-198,3,0);Add(32,-253,3,0);Add(34,-193,1.6f,1);Add(-26,-264,1.6f,1);
        Add(0,-464,2.2f,1);Add(-36,-414,2,0);Add(26,-439,2.8f,0);
        Add(-13,83,2.3f,0);Add(21,64,3.2f,0);Add(-32,49,3,0);
        Add(7,12,2.7f,0);Add(36,-15,3.6f,0);Add(-8,-49,2.1f,0);Add(22,-89,3,0);Add(-41,-106,3.4f,0);
        foreach(var (x,z) in new (int,int)[]{(16,87),(-39,72),(42,33),(-22,-25),(46,-67),(-18,-101)})
            Add(x,z,1.55f,1);
        foreach(var (x,z) in new (int,int)[]{(29,99),(-26,24),(24,-38),(-37,-67),(6,-117)})
            Add(x,z,5,2);
    }
    public string Encode()=>string.Join("|",obstacles.ConvertAll(o=>FormattableString.Invariant($"{o.X},{o.Z},{o.Radius},{o.Kind}")));
    public static float IslandHalf(float x){
        float t=Clamp((x+25)/14,0,1);
        return 3.2f*Sqrt(Min(1,5*t))*(1-t*t*t*Sqrt(Sqrt(t)));
    }
    public static bool Island(float x,float z)=>Abs(x+18)<7 && Abs(z+143)<IslandHalf(x);
    public static bool Water(float x,float z)=>z< -130 && z> -158 && !Island(x,z);
    public static bool Void(float z)=>z< -338 && z> -384;
    public static bool Grass(float z)=>z>=-130 || z<=-158 && !Void(z) && Abs(z+237)>1;
    public float Y(float x,float z){
        if(Void(z))return z> -361?-9:-21;
        float a=Clamp(x+60,0,119.999f),b=Clamp(z+470,0,599.999f);int ix=(int)a,iz=(int)b;
        int i=ix+iz*121;a-=ix;b-=iz;
        return a>b?height[i]*(1-a)+height[i+1]*(a-b)+height[i+122]*b:
            height[i]*(1-b)+height[i+121]*(b-a)+height[i+122]*a;
    }
    public bool Obstructed(float x,float y,float z,bool arm=false){
        if(Abs(x)>59.6f || z< -469.6f || z>129.6f || y<Y(x,z)+.4f)return true;
        int id=lookup[Cell(x,z)];if(id==0)return false;
        var o=obstacles[id-1];if(arm && o.Kind!=0)return false;
        float u=x-o.X,v=z-o.Z;
        float r=o.Radius+.4f,h=o.Kind==1?7:o.Radius*1.4f;
        if(o.Kind==2){u-=Clamp(u,-5,5);h=1.24f;r=.53f;}
        return u*u+v*v<r*r && y<Y(o.X,o.Z)+h+.4f;
    }
    public float RockTop(float x,float z){
        if(Abs(x)>=60 || z<=-470 || z>=130)return -90;
        int index=lookup[Cell(x,z)];if(index==0)return -90;
        var o=obstacles[index-1];if(o.Kind!=0)return -90;
        float dx=x-o.X,dz=z-o.Z;
        return Y(o.X,o.Z)+1.33f*o.Radius*Clamp((o.Radius+1.8f-Sqrt(dx*dx+dz*dz))*.63f,0,1);
    }
    public void Resolve(ref float x,ref float z,float skin){
        x=Clamp(x,skin-60,60-skin);z=Clamp(z,skin-470,130-skin);
        int k=lookup[Cell(x,z)];if(k==0)return;
        var o=obstacles[k-1];float dx=x-o.X,dz=z-o.Z,r=o.Radius+skin;
        if(o.Kind==2){dx-=Clamp(dx,-5,5);r=.13f+skin;}
        float dd=dx*dx+dz*dz;
        if(dd>=r*r)return;
        if(dd<.0000001f){z+=r;return;}
        float f=r/Sqrt(dd)-1;x+=dx*f;z+=dz*f;
    }
}

sealed class Tracks(Pasture game): IFastSystem
{
    public readonly int[] First=new int[Cells],Next=new int[Count];
    public void Prepare(in FastSystemContext c){
        if(game.Measuring)game.FeetEnd=System.Diagnostics.Stopwatch.GetTimestamp();
        Array.Clear(First);
        var x=c.Read(game.P.X);var z=c.Read(game.P.Z);
        for(int i=0;i<x.Length;i++){if(!Land.Grass(z[i]) || game.Flying)continue;int j=Land.Cell(x[i],z[i]);Next[i]=First[j];First[j]=i+1;}
    }
    public void Run(in FastChunk c){
        var old=c.Read(game.G.Left);var a=c.Write(game.G.Left);
        for(int k=0;k<c.Count;k++)a[k]=First[k+c.Start]!=0?0:old[k+c.Start];
    }
}

sealed class Escape(Pasture game,Tracks tracks): IFastSystem
{
    public static float Duration(int i)=>i<Sheep?.78f:1.06f;
    public static void Seed(Pasture game){
        var a=game.A;var w=game.W;
        (int x,int z)[] centres=[(0,89),(10,54),(-16,25),(-38,-9),(15,-37),(33,-62),(-20,-77),(0,-107),(43,71),
            (-5,69),(42,39),(-5,3),(0,-36),(25,-61),(-35,-94),(14,-116)];
        for(int i=0;i<Animals;i++){
            var e=w.Create(a.Table);
            bool calf=i>=Sheep;
            int local=calf?i-Sheep:i;
            bool high=local>=(calf?14:45);
            int group=(local-(calf?14:45))/(calf?2:5);
            var (x,z)=high?(calf?(group%3-1)*21:(group%2==0?-13:14),calf?-180-group*16:-186-group*31):centres[calf?9+local/2:i/5];
            if(high && group==0)(x,z)=calf?(-43,-188):(-43,-207);
            if(high && group==1)(x,z)=calf?(42,-205):(39,-217);
            float angle=Noise(i+2471)*6.28f,r=calf?3:3.8f,arc=calf?3.14f*i:1.257f*i;
            float px=x+r*Cos(arc)+Noise(17+i),pz=z+r*Sin(arc)+Noise(107+i);
            if(i==0){px=.6f;pz=91;}
            game.Land.Resolve(ref px,ref pz,1);
            w.Set(e,a.X,px);w.Set(e,a.Z,pz);w.Set(e,a.Y,game.Land.Y(px,pz));
            w.Set(e,a.Seed,Noise(i+425));w.Set(e,a.U,Sin(angle));w.Set(e,a.V,Cos(angle));
        }
    }
    public void Run(in FastChunk c){
        var a=game.A;var x=c.Read(a.X);var z=c.Read(a.Z);
        var px=c.Read(game.P.X);var pz=c.Read(game.P.Z);
        float t=c.Read(game.H.Clock)[0];
        for(int k=0;k<c.Count;k++){
            int i=k+c.Start;bool cow=i>=Sheep;
            float sx=x[i],sz=z[i],u=c.Read(a.U)[i],v=c.Read(a.V)[i],seed=c.Read(a.Seed)[i];
            float age=c.Read(a.Age)[i],fear=c.Read(a.Fear)[i],speed=0;
            if(age>0)age=Min(6,age+Dt);
            else{
                float best=144,dx=0,dz=0;
                int col=(int)(sx+60),row=(int)(sz+470);
                for(int j=int.Max(0,row-12);j<=int.Min(599,row+12);j++)
                for(int l=int.Max(0,col-12);l<=int.Min(119,col+12);l++){
                    int h=tracks.First[j*120+l]-1;
                    if(h<0)continue;
                    float fx=sx-px[h],fz=sz-pz[h],d=fx*fx+fz*fz;
                    if(d<best){best=d;dx=fx;dz=fz;}
                    if(d>4)continue;
                    for(int m=tracks.Next[h]-1;m>=0;m=tracks.Next[m]-1){
                        fx=sx-px[m];fz=sz-pz[m];d=fx*fx+fz*fz;
                        if(d<best){best=d;dx=fx;dz=fz;}
                    }
                }
                if(game.Rolling){
                    float dxBall=sx-game.BallX,dzBall=sz-game.BallZ;
                    if(dxBall*dxBall+dzBall*dzBall<game.Rad*game.Rad)best=0;
                }
                if(best<(cow?.75f:.26f))age=Dt;
                fear=Clamp(fear+(best<108?.088f:-.005f),0,1);
                float inv=1/Max(.02f,Sqrt(best)),side=cow?(seed>.5f?.91f:-.91f):.18f*Sin(t+seed*8);
                float tx=(dx+dz*side)*inv,tz=(dz-dx*side)*inv;
                for(int j=cow?Sheep:0;j<(cow?Animals:Sheep);j++){
                    if(j==i || c.Read(a.Age)[j]>0)continue;
                    float ax=x[j]-sx,az=z[j]-sz,d=ax*ax+az*az;
                    if(d>81)continue;
                    float pull=d<(cow?5:1.7f)?-1.6f/Max(.15f,d):cow?0:.044f;
                    tx+=pull*ax;tz+=pull*az;
                }
                float ease=cow?.053f:.132f;
                u+=(tx-u)*ease*fear;v+=(tz-v)*ease*fear;
                float norm=Sqrt(u*u+v*v);if(norm>.001f){u/=norm;v/=norm;}
                speed=(cow?2.35f:3.85f)*fear+.11f*Max(0,Sin(t*1.65f+seed*26));
                sx+=u*speed*Dt;sz+=v*speed*Dt;game.Land.Resolve(ref sx,ref sz,cow?1.16f:.65f);
                sz=z[i]>-130?Max(-128,sz):Clamp(sz,-335,-160);
                if(Abs(sz+237)<1.5f)sz=z[i]>-237?-235.5f:-238.5f;
            }
            c.Write(a.X)[k]=sx;c.Write(a.Y)[k]=game.Land.Y(sx,sz);c.Write(a.Z)[k]=sz;
            c.Write(a.U)[k]=u;c.Write(a.V)[k]=v;c.Write(a.Fear)[k]=fear;c.Write(a.Rate)[k]=speed;
            c.Write(a.Gait)[k]=c.Read(a.Gait)[i]+speed*Dt*(cow?4.1f:6.5f);
            c.Write(a.Age)[k]=age;
            float head=c.Read(a.Head)[i];
            c.Write(a.Head)[k]=head+.14f*(Max(fear,Clamp(Sin(t*1.5f+seed*13)*1.65f,0,1))-head);
        }
    }
}
