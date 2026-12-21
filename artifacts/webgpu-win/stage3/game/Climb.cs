using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;

namespace GuineaHerd;

// Immutable support chains in giant-local coordinates. Arrival deadlines flow
// down the tree, so lower neighbours take their places before the climber.
sealed class Climb
{
    readonly int[] parent, foot, depth, arrival;
    readonly Spot[] spots;

    public Climb(Positions shape)
    {
        spots=shape.Spots;
        int n=spots.Length;
        parent=new int[n]; foot=new int[n]; depth=new int[n]; arrival=new int[n];
        var order=new int[n];
        var next=new int[n];
        var bins=new int[1024*512]; Array.Fill(bins,-1);
        static int Bin(Spot s) => (int)((s.X+100)*2.5f)+1024*(int)((s.Z+100)*2.5f);
        for(int i=0;i<n;i++) order[i]=i;
        Array.Sort(order,(a,b)=>spots[a].Y.CompareTo(spots[b].Y));
        foreach(int i in order)
        {
            var s=spots[i];
            int key=Bin(s), below=-1;
            float best=float.MaxValue;
            if(s.Y>.23f)
            for(int r=key-1024;r<=key+1024;r+=1024)
            for(int k=r-1;k<=r+1;k++)
            {
                int h=bins[k];
                for(int j=h;j>=0;j=next[j])
                {
                    var p=spots[j];
                    float y=s.Y-p.Y;
                    if(y<.024f) continue;
                    if(y>.4f) break;
                    float x=s.X-p.X,z=s.Z-p.Z, lateral=x*x+z*z;
                    if(lateral+y*y>.16f) continue;
                    float cost=(y<.085f ? 1 : 0)+lateral+2*(y-.24f)*(y-.24f)+.24f*Abs(s.Depth-p.Depth);
                    if(s.Depth>2*shape.Layer) cost+=.047f*Noise(i*107+j);
                    if(cost<best) { best=cost; below=j; }
                }
            }
            next[i]=bins[key];
            bins[key]=i;
            parent[i]=below;
            foot[i]=below<0?i:foot[below];
            depth[i]=below<0?0:depth[below]+1;
            float height=s.Y/shape.Size;
            float late=Noise(i+31571);
            float group=Home.Patch(s.X/shape.Size,s.Z/shape.Size,73217);
            arrival[i]=int.Min(GatherTicks-1,37+(int)(19*height+19*group+late*(59-10*height)));
        }
        for(int k=n-1;k>=0;k--)
        {
            int j=order[k], b=parent[j];
            if(b>=0) arrival[b]=int.Min(arrival[b],arrival[j]-(1+(depth[j]&1)));
        }
    }

    public int Finish(int j)=>arrival[j];

    public void Approach(int i,int j,Grid grid,float x,float y,float z,
        out float px,out float py,out float pz,out float lockWeight,out float turn, out bool running)
    {
        var f=grid.Now;
        int left=arrival[j]-f.Age;
        float pace=1.07f+.36f*Noise(i+33701);
        float runEnd=arrival[j]-pace*(depth[j]+1);
        float dist=Sqrt(x*x+z*z);
        float reaction=32*Clamp(.67f*Noise(i+153217)+.39f*dist/Radius(spots.Length)-.025f,0,1);
        float start=Min(reaction,Max(0,runEnd-18));
        turn=f.Age<=start+4 ? Clamp(f.Age-start,0,1) : -1;
        running=turn<0 && f.Age<runEnd-1;
        float bend=2*Noise(i+97416)-1;
        if(f.Age<runEnd)
        {
            grid.Target(spots[foot[j]],out float tx,out _,out float tz);
            float u=Clamp((f.Age-start-4)/Max(1,runEnd-start-4),0,1);
            float t=u*u*(3-2*u), arch=4*t*(1-t);
            float sway=bend*Abs(bend)*.32f;
            if(Noise(i+130001)<.38f)
            {
                SinCos(TwoPi*t,out float wave,out _);
                sway=.16f*bend*wave;
            }
            float a=f.X+x,b=f.Z+z;
            px=Bound(a+(tx-a)*t-(tz-b)*sway*arch);
            pz=Bound(b+(tz-b)*t+(tx-a)*sway*arch);
            // Low, intermittent bounds while running over the ground.
            float cycle=5*u+Noise(i+229);
            float hop=Max(0,1-3*Abs(cycle-(int)cycle-.5f));
            py=y*Max(0,1-f.Age*.125f)+arch*hop*(.03f+.175f*Noise(i+541));
            lockWeight=0;
            return;
        }
        float steps=left/pace;
        int whole=int.Min(depth[j],(int)steps);
        int top=j;
        for(int k=0;k<whole;k++) top=parent[top];
        var hi=spots[top];
        grid.Pose(hi,out float hx,out float hy,out float hz);
        float lx=hx, ly=0, lz=hz;
        if (parent[top]>=0) grid.Pose(spots[parent[top]],out lx,out ly,out lz);
        float q=Clamp(steps-whole,0,1), hopArc=4*q*(1-q);
        float lateral=(.065f*hopArc+.097f*Min(1,steps))*bend;
        lx=hx+(lx-hx)*q+lateral; lz=hz+(lz-hz)*q-lateral;
        px=Bound(f.X+lx*f.Dz+lz*f.Dx);
        pz=Bound(f.Z-lx*f.Dx+lz*f.Dz);
        py=hy+(ly-hy)*q+.032f*hopArc;
        lockWeight=.96f*Clamp(1-left/13f,0,1);
    }
}
