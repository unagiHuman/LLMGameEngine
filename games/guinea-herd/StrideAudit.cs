using static Engine.Numerics.Deterministic.SoftMath;
using static GuineaHerd.Tuning;
using static GuineaHerd.Pasture;
namespace GuineaHerd;

// Inspect committed columns, including actual displacement, not desired poses.
sealed class StrideAudit
{
    sealed class Window
    {
        public int count,moving,ratios,within,riders,mismatch,pairs;
        public int planted,skids;
        public float slip;
        public float speed,velocity,square,accel,turn,phase;
        public readonly int[] angles=new int[1801],ratio=new int[301];
        public object Report(){
            float Quant(int[] hist,int total,float q,float step){
                if(total==0)return 0;
                int sum=0;for(int i=0;i<hist.Length;i++)if((sum+=hist[i])>=total*q)return i*step;
                return hist.Length*step;
            }
            float mean=velocity/int.Max(1,pairs),sd=Sqrt(Max(0,square/int.Max(1,pairs)-mean*mean));
            return new{count,moving,median=Quant(angles,moving,.5f,.1f),p95=Quant(angles,moving,.95f,.1f),
                ratios,within,low=Quant(ratio,ratios,.025f,.01f),high=Quant(ratio,ratios,.975f,.01f),accel,turn,
                meanSpeed=speed/int.Max(1,count),neighbourSd=sd,fraction=sd*count/Max(.001f,speed),phase,
                riders,mismatch,planted,skids,slip};
        }
    }
    readonly Window[] levels=[new(),new(),new()];
    readonly int[][] swaps=[new int[9],new int[9],new int[9]];
    readonly Window[] windows=[new(),new(),new(),new()];
    readonly int[] first=new int[Count*8],changes=new int[9];
    int tracked;
    public object Report(){
        int median=0,total=0;
        for(int i=0;i<9;i++){total+=changes[i];if(total*2>=tracked){median=i;break;}}
        return new{levels=levels.Select(v=>v.Report()),swaps,straight=windows[0].Report(),turn=windows[1].Report(),stop=windows[2].Report(),restart=windows[3].Report(),tracked,changes,median};
    }
    public void Observe(Pasture g,int tick,int[] bins,int[] next){
        var p=g.P;var w=g.W;var x=w.Current(p.X);var z=w.Current(p.Z);var y=w.Current(p.Y);
        var px=w.Previous(p.X);var pz=w.Previous(p.Z);
        var dx=w.Current(g.Vx);var dz=w.Current(g.Vz);var ux=w.Previous(g.Vx);var uz=w.Previous(g.Vz);
        var face=w.Current(p.Dx);var prev=w.Previous(p.Dx);var step=w.Current(g.Stride);
        var phase=w.Current(p.Phase);var last=w.Previous(p.Phase);var size=w.Current(p.Size);
        var layer=w.Current(g.Back);
        var oldStep=w.Previous(g.Stride);var oldBack=w.Previous(g.Back);
        var rate=w.Current(p.Rate);var oldRate=w.Previous(p.Rate);
        var lod=w.Current(g.Detail);
        var period=windows[tick<=320?0:tick<=480?1:tick<=576?2:3];
        Span<float> sx=stackalloc float[4],sz=stackalloc float[4];Span<int> n=stackalloc int[4];
        bool sample=tick%16==0;
        Span<float> best=stackalloc float[8];Span<int> ids=stackalloc int[8];
        for(int i=0;i<x.Length;i++){
            if(size[i]<.7f)continue;
            for(int pass=0;pass<2;pass++){
            int id=pass==0?3:lod[i];
            var a=id==3?period:levels[id];
            float ax=dx[i]-ux[i],az=dz[i]-uz[i];
            a.accel=Max(a.accel,Sqrt(ax*ax+az*az)*Hz);
            a.turn=Max(a.turn,Abs(Wrap(face[i]-prev[i]))*Hz*180/Pi);
            float u=x[i]-px[i],v=z[i]-pz[i],speed=Sqrt(u*u+v*v)*Hz;
            int j=g.Support(i);
            float da=phase[i]-last[i];if(da<-.5f)da++;
            if(j>=0){u-=x[j]-px[j];v-=z[j]-pz[j];}
            float d=Sqrt(u*u+v*v);
            if(layer[i]>0){
                a.riders++;if((d>.05f*Dt)!=(da*step[i]>.05f*Dt))a.mismatch++;
            }
            if(d>.05f*Dt){
                float ratio=da*step[i]/d;
                a.ratios++;a.ratio[int.Clamp((int)(ratio*100+.5f),0,300)]++;
                if(ratio>=.85f && ratio<=1.15f)a.within++;
            }
            // World horizontal travel of the rear right contact, on flat stance.
            if(layer[i]==0 && oldBack[i]==0 && speed>5.3f && oldStep[i]*oldRate[i]>5.3f &&
               phase[i]<.158f && phase[i]>=last[i]){
                float now=(.079f-phase[i])*step[i]-.073f*size[i];
                float was=(.079f-last[i])*oldStep[i]-.073f*size[i];
                float rx=u+Sin(face[i])*now-Sin(prev[i])*was;
                float rz=v-Cos(face[i])*now+Cos(prev[i])*was;
                float delta=Sqrt(rx*rx+rz*rz);
                a.planted++;a.slip=Max(a.slip,delta);if(delta>=.02f)a.skids++;
            }
            if(!sample)continue;
            n[id]++;a.count++;a.speed+=speed;
            sx[id]+=Sin(phase[i]*TwoPi);sz[id]+=Cos(phase[i]*TwoPi);
            if(speed>=1){
                float diff=Abs(Wrap(face[i]-Bearing(x[i]-px[i],z[i]-pz[i])));
                a.angles[int.Min(1800,(int)(diff*1800/Pi+.5f))]++;a.moving++;
            }
            if(pass==0 && tick is 16 or 656){
                int b=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);
                best.Fill(99);ids.Fill(-1);
                for(int row=b-482;row<=b+482;row+=482)
                for(int col=row-1;col<=row+1;col++)
                for(int l=bins[col]-1;l>=0;l=next[l]-1){
                    if(l==i || size[l]<.7f)continue;
                    float ex=x[l]-x[i],ez=z[l]-z[i],ey=y[l]-y[i],rr=ex*ex+ez*ez+ey*ey;
                    if(rr>=best[7])continue;
                    int q=7;while(q>0 && best[q-1]>rr){best[q]=best[q-1];ids[q]=ids[q-1];q--;}
                    ids[q]=l;best[q]=rr;
                }
                if(tick==16)ids.CopyTo(first.AsSpan(i*8,8));
                else if(i<g.Initial && first[i*8+7]>=0 && ids[7]>=0){
                    int kept=0;foreach(int peer in ids)if(first.AsSpan(i*8,8).Contains(peer))kept++;
                    changes[8-kept]++;swaps[lod[i]][8-kept]++;tracked++;
                }
            }
            int h=483+(int)((x[i]+60)*4)+482*(int)((z[i]+470)*4);
            int m=bins[h]-1;if(m==i)m=next[m]-1;
            if(m>=0){
                float vx=dx[m]-dx[i],vz=dz[m]-dz[i],q=Sqrt(vx*vx+vz*vz);
                a.pairs++;a.velocity+=q;a.square+=q*q;
            }
        }
        }
        for(int id=0;id<4;id++)if(n[id]>0){
            var w0=id==3?period:levels[id];
            w0.phase=Max(w0.phase,Sqrt(sx[id]*sx[id]+sz[id]*sz[id])/n[id]);
        }
    }
}
