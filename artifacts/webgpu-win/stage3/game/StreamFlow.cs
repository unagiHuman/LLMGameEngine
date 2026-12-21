using Engine.Simulation.Fast;
using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Pasture;

namespace GuineaHerd;

// Store distance along the centreline, never world-space lanes. A tuft is a
// small stack of bodies. On a switchback the older flow supports the new one.
sealed partial class StreamFlow : IFastSystem
{
    readonly Pasture g;
    readonly record struct Tuft(int First,int Layers,float Across,float Depth,float Phase);
    readonly record struct Spine(float X,float Z,float U,float V,float Turn);
    readonly record struct Patch(float X,float Z,float U,float V);
    readonly Spine[] spine=new Spine[Trail.Samples];
    readonly Tuft[] tufts;

    readonly int[] victims=new int[Cells];
    readonly int[] parent=new int[Count];
    readonly float[] bands=new float[Count],offset=new float[Count];
    public float Family(int i,float seed)=>Noise(i+185)<.48f?bands[i]:(int)(seed*41)%4;
    public StreamFlow(Pasture game){
        g=game;InitStrands();
        var groups=new List<Tuft>();
        int[] prior=new int[110];
        for(int row=0,n=0;n<Count;row++){
            float depth=row*.238f;
            for(int lane=0;lane<110 && n<Count;lane++){
                float a=(lane-54.5f)*.156f+.076f*(Noise(657+n)-.5f);
                float wave=Sin(a*1.23f+.49f*depth+1.18f*Sin(.62f*depth))+.53f*Cos(a*2.31f-.47f*depth);
                float side=Abs(a)/8.4f;
                float d=depth+.18f*Sin(a*2.35f)+.098f*(Noise(n+217)-.5f)+
                    (.85f*side+.48f*(1-Cos(a*1.86f)))*Max(0,1-depth*.135f);
                float height=(3.42f+3.95f*Max(0,1-depth*.48f)*Max(0,1-side*side*2.2f)+1.28f*Clamp((depth-22)*.14f,0,1)+wave*1.29f-1.58f*side*side*side*side);
                int layers=int.Min(Count-n,int.Max(1,(int)(height+Noise(n+172))));
                groups.Add(new(n,layers,a,d,1.33f*a+.41f*d));
                float family=wave>.88f?1:wave<-.46f?3:wave<.55f?0:2;
                int first=n;
                for(int j=0;j<layers;j++,n++){parent[n]=prior[lane];bands[n]=family;offset[n]=Noise(n+5573)-.5f;}
                prior[lane]=first;
            }
        }
        tufts=groups.ToArray();
    }

    public void Recruit(FastEntity e,int i,int count){
        // Start just beyond the back of the same bundle, even on the inside of a bend.
        int j=i;
        while(j>=count)j=parent[j];
        var w=g.W;var p=g.P;
        if(g.shape.Mode!=0 || g.WaitingFrom<Count){
            // The last link of the relay is still on the first bank. The
            // walking parent may already be halfway across the second span.
            if(g.WaitingFrom<count)j=count-1;
            // Join at an existing back. The ground can be far below a crossing.
            w.Set(e,p.X,w.Current(p.X)[j]);w.Set(e,p.Y,w.Current(p.Y)[j]+.072f);w.Set(e,p.Z,w.Current(p.Z)[j]);
            w.Set(e,p.Dx,w.Current(p.Dx)[j]);w.Set(e,p.Size,.001f);
            return;
        }
        float u=w.Current(p.Dx)[j],x=w.Current(p.X)[j]-.48f*Sin(u),z=w.Current(p.Z)[j]+.48f*Cos(u);
        g.Land.Resolve(ref x,ref z,.25f);
        if(g.shape.Z< -158 && g.shape.Pull>=1)z=Min(z,-158.36f);
        w.Set(e,p.X,x);w.Set(e,p.Y,g.Land.Y(x,z));w.Set(e,p.Z,z);w.Set(e,p.Dx,u);w.Set(e,p.Size,.001f);
    }

    // Sample the low frequency steering field once per group.
    static readonly float[] sine=Enumerable.Range(0,8192).Select(i=>Sin(i*(TwoPi/8192))).ToArray();
    static float Wave(float angle)=>sine[(int)(angle*(8192/TwoPi))&8191];
    void Targets(in FastSystemContext c){
        if(g.shape.Mode!=0)return;
        var h=g.H;var t=g.T;var a=g.A;
        var xs=c.Read(t.X);var zs=c.Read(t.Z);var us=c.Read(t.U);var vs=c.Read(t.V);var curve=c.Read(t.Bend);
        int j=c.Read(h.Cursor)[0];float spare=c.Read(h.Spare)[0]/Trail.Step;
        spine[0]=new(c.Read(h.X)[0],c.Read(h.Z)[0],c.Read(h.U)[0],c.Read(h.V)[0],c.Read(h.Bend)[0]);
        for(int k=1;k<spine.Length;k++){
            int b=(j+Trail.Samples-1)%Trail.Samples;
            spine[k]=new(xs[b]+(xs[j]-xs[b])*spare,zs[b]+(zs[j]-zs[b])*spare,
                us[b]+(us[j]-us[b])*spare,vs[b]+(vs[j]-vs[b])*spare,curve[b]+(curve[j]-curve[b])*spare);
            j=b;
        }
        Array.Clear(victims);
        var ax=c.Read(a.X);var az=c.Read(a.Z);var age=c.Read(a.Age);
        for(int i=0;i<Animals;i++)if(age[i]>0 && age[i]<Escape.Duration(i)){
            int cell=Land.Cell(ax[i],az[i]);
            for(int r=-2;r<=2;r++)for(int l=-2;l<=2;l++){
                int v=cell+120*r+l;if(v>=0 && v<Cells)victims[v]=i+1;
            }
        }
    }
    Patch Target(int i,float time,float rest){
            float stop=Min(rest*2.1f,1)*Clamp(1.55f-rest*.62f,0,1);
            static float Pulse(float a)=>Wave(a);
            var q=tufts[i];
            // Let the rear fan out when a long column doubles back.
            float side=q.Across*(1.18f+.68f*Clamp((q.Depth-18)*.068f,0,1));
            // Compression travels from the nose back to the last ridge.
            float squeeze=stop*Clamp(1.4f+rest*2-q.Depth*.029f,0,1);
            float length=Max(0,q.Depth*(1-.024f*squeeze)+1.45f*Min(1,q.Depth*.058f)+.16f*Pulse(time*2.6f+q.Phase)
                +squeeze*.44f*Pulse(.91f*q.Depth+.51f*side));
            // Short, overtaking lobes. Compress each wave towards its nose.
            float nose=Max(0,1-length*.065f);
            float lobe=Pulse(1.77f*side+.66f*Pulse(side*1.17f+time*2.36f)+time*1.34f);
            length+=nose*(-.6f-1.29f*lobe-.57f*Pulse(side*2.64f-time*2.47f));
            length+=.23f*Pulse(.83f*side+time*1.86f+length*.57f);
            float tip=Min(0,length);length=Max(0,length);
            float along=Min(spine.Length-24,length/Trail.Step);
            int k=(int)along;float r=along-k;
            var p=spine[k];var b=spine[k+1];
            var front=spine[int.Max(0,k-17)];var back=spine[k+18];
            float tx=front.X-back.X,tz=front.Z-back.Z;
            float m=Sqrt(tx*tx+tz*tz);
            if(m<1.6f){tx=p.U;tz=p.V;m=Max(.1f,Sqrt(tx*tx+tz*tz));}
            float turn=Clamp((front.U*back.V-front.V*back.U)*.65f,-1,1);
            float crest=Pulse(time*2.16f-.72f*length+.63f*side);
            float lateral=.18f*Pulse(side*.71f+length*.97f-time*1.3f)+side*(1+.028f*crest+.045f*Min(rest*.5f,1)-.025f*squeeze)+.34f*Pulse(.65f*length-time*1.86f)
                +turn*1.29f*Abs(side)*.12f;
            float x=p.X-p.U*tip+r*(b.X-p.X)-tz/m*lateral,z=p.Z-p.V*tip+r*(b.Z-p.Z)+tx/m*lateral;
            g.Land.Resolve(ref x,ref z,.24f);
            return new(x,z,p.U,p.V);
    }
}
