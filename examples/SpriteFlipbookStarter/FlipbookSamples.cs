using System.Numerics;
using Engine.Assets;
using Engine.Rendering;

internal static class FlipbookSamples
{
    public static readonly Vector3[] MarkerColors=[Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,new(1,1,0)];
    public static SpriteAtlas Atlas()
    {
        var pixels=new byte[128*32*4];int[] stride=[0,3,0,-3],bob=[0,-1,0,1];
        void Rect(int frame,int x,int y,int w,int h,byte r,byte g,byte b)
        {for(int py=Math.Max(0,y);py<Math.Min(32,y+h);py++)for(int px=Math.Max(0,x);px<Math.Min(32,x+w);px++){int at=(py*128+frame*32+px)*4;pixels[at]=r;pixels[at+1]=g;pixels[at+2]=b;pixels[at+3]=255;}}
        for(int frame=0;frame<4;frame++)
        {
            int offset=bob[frame],phase=stride[frame];var marker=MarkerColors[frame];Rect(frame,0,0,4,4,(byte)(marker.X*255),(byte)(marker.Y*255),(byte)(marker.Z*255));
            Rect(frame,9,5+offset,14,9,30,200,235);Rect(frame,11,8+offset,3,3,255,255,255);Rect(frame,18,8+offset,3,3,255,255,255);
            Rect(frame,11,15+offset,10,9,25,145,215);Rect(frame,6+phase,16+offset,4,8,45,205,225);Rect(frame,22-phase,16+offset,4,8,45,205,225);
            Rect(frame,10+phase,24+offset,5,6-offset,20,85,150);Rect(frame,18-phase,24+offset,5,6-offset,20,85,150);
        }
        var texture=new Texture2DAsset(128,32,pixels);return new(texture,Enumerable.Range(0,4).Select(i=>new SpriteFrameDefinition("walk"+i,new(i*32,0,32,32),new(.5f,0),16)));
    }
    public static SpriteFlipbookClip Variable(SpriteAtlas atlas)=>new("walk-variable",[new(atlas.Get("walk0"),.125),new(atlas.Get("walk1"),.25),new(atlas.Get("walk2"),.125),new(atlas.Get("walk3"),.5)]);
    public static SpriteFlipbookClip Uniform(SpriteAtlas atlas)=>SpriteFlipbookClip.Uniform("walk-uniform",atlas,Enumerable.Range(0,4).Select(i=>"walk"+i),8);
}
