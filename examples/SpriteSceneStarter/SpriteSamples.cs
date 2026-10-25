using Engine.Assets;
using Engine.Rendering;

internal static class SpriteSamples
{
    public static SpriteAtlas Create(TextureFilter filter=TextureFilter.Nearest)
    {
        const int width=128,height=32;var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            int cell=x/32,u=x%32,at=(y*width+x)*4;byte r=0,g=0,b=0,a=255;
            if(cell==0){if(y<16){r=u<16?(byte)255:(byte)0;g=u>=16?(byte)255:(byte)0;}else{b=u<16?(byte)255:(byte)0;r=g=u>=16?(byte)255:(byte)0;}}
            if(cell==1){r=255;g=185;b=20;int dx=2*u-31,dy=2*y-31;if(dx*dx+dy*dy>29*29||u>=13&&u<=18&&y>=13&&y<=18)a=0;}
            if(cell==2){r=255;a=128;}if(cell==3){b=255;a=128;}
            pixels[at]=r;pixels[at+1]=g;pixels[at+2]=b;pixels[at+3]=a;
        }
        var texture=new Texture2DAsset(width,height,pixels,TextureColorSpace.Srgb,filter);
        return new(texture,[new("quad",new(0,0,32,32),PixelsPerUnit:16),new("coin",new(32,0,32,32),PixelsPerUnit:16),
            new("red",new(64,0,32,32),PixelsPerUnit:16),new("blue",new(96,0,32,32),PixelsPerUnit:16)]);
    }
}
