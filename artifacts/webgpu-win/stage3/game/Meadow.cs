using static GuineaHerd.Tuning;
using static Engine.Numerics.Deterministic.SoftMath;

namespace GuineaHerd;

readonly record struct Home(float X,float Z,float Dx,float Dz)
{
    public float D2 => X*X+Z*Z;

    public static float Patch(float x,float z,int seed)
    {
        x+=256; z+=256;
        int ix=(int)x, iz=(int)z, k=ix+1021*iz+seed;
        float a=x-ix, b=z-iz;
        return (1-b)*((1-a)*Noise(k)+a*Noise(k+1))+b*((1-a)*Noise(k+1021)+a*Noise(k+1022));
    }

    // Sample a single pasture. Sorting only after placement keeps the coat shuffle
    // local to the nearest animals without reserving a border around them.
    public static Home[] Place(int count,Grid grid)
    {
        var homes=new Home[count];
        float r=Min(Edge-.5f,Radius(count));
        for(int n=0,draw=1;n<count;draw+=5)
        {
            if(draw>2000L*count) throw new ArgumentException("群れを配置できる面積を超えました");
            float x=r*(2*Noise(draw)-1), z=r*(2*Noise(draw+1)-1);
            float edge=r*(.52f+.41f*Patch(6*x/r,6*z/r,700001)+.07f*Patch(.57f*x,.57f*z,61010)+.06f*Noise(draw+4));
            if(x*x+z*z>edge*edge) continue;
            float density=Patch(.64f*x,.64f*z,800003);
            if(Noise(draw+2)>Clamp(2*density-.59f,.015f,1)) continue;
            int cell=Grid.CellAt(x,z);
            float gap=.269f+.082f*Noise(draw+3);
            bool clear=true;
            for(int row=cell-2*Grid.Side;row<=cell+2*Grid.Side && clear;row+=Grid.Side)
            for(int a=row-2;a<=row+2 && clear;a++)
            for(int link=grid.Heads[a];link!=0;link=grid.Next[link-1])
            {
                var other=homes[link-1];
                float u=x-other.X, v=z-other.Z;
                if(u*u+v*v<gap*gap) { clear=false; break; }
            }
            if(!clear) continue;
            float angle=9*(Patch(.36f*x,.36f*z,910001)-.5f)+3.8f*(Noise(draw+4)-.5f);
            SinCos(angle,out float dx,out float dz);
            homes[n]=new(x,z,dx,dz);
            grid.Next[n]=grid.Heads[cell]; grid.Heads[cell]=++n;
        }
        Array.Sort(homes,(a,b)=>a.D2.CompareTo(b.D2));
        return homes;
    }
}
