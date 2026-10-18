using Engine.Rendering;
namespace Samples.LanternTrail;
// Deterministic gravel albedo with prefiltered mip levels; no high-frequency shader grid.
internal static class RiverBed
{
    internal static readonly Texture2DAsset Texture=Build();
    private static float Hash(int x,int y,int seed)
    {uint h=unchecked((uint)(x*374761393+y*668265263+seed*1442695041));h=(h^(h>>13))*1274126177;return (h^(h>>16))/4294967295f;}
    private static Texture2DAsset Build()
    {
        const int size=256;var bytes=new byte[size*size*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            float px=x/256f*32,py=y/256f*42,best=10,second=10;int sx=0,sy=0;
            int ix=(int)px,iy=(int)py;
            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
            {int cx=ix+dx,cy=iy+dy;float a=px-cx-Hash(cx,cy,1),offsetY=py-cy-Hash(cx,cy,2),d=a*a+offsetY*offsetY;
                if(d<best){second=best;best=d;sx=cx;sy=cy;}else second=Math.Min(second,d);}
            float shade=(.52f+.48f*Math.Clamp((second-best)*7,0,1))*(.89f+.11f*Hash(x,y,3));
            float variation=Hash(sx,sy,4),warm=Hash(sx,sy,5);
            float r=(.26f+variation*.39f+warm*.12f)*shade,g=(.25f+variation*.37f+warm*.035f)*shade,b=(.23f+variation*.34f-warm*.07f)*shade;
            int i=(y*size+x)*4;bytes[i]=(byte)(r*255);bytes[i+1]=(byte)(g*255);bytes[i+2]=(byte)(b*255);bytes[i+3]=255;
        }
        return new(size,size,bytes,filter:TextureFilter.Linear,generateMips:true);
    }
}
