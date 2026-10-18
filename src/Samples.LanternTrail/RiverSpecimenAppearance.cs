using Engine.Rendering;
namespace Samples.LanternTrail;

// One guaranteed, pre-existing specimen. Authored atlas variation, never a post-capture reward roll.
public static class RiverSpecimenAppearance
{
    public static readonly Texture2DAsset ShoulderBand=Build();
    private static Texture2DAsset Build()
    {
        byte[] gold=[210,168,52];
        byte[] pixels=RiverModels.AyuTexture.Rgba; // Owned copy: original Blender atlas is retained.
        for(int y=0;y<256;y++)for(int x=0;x<512;x++)
        {
            float u=(x+.5f)/512,v=(y+.5f)/256;
            float a=.92f*MathF.Exp(-MathF.Pow((u-.275f)/.065f,4)-MathF.Pow(MathF.Cos(v*MathF.Tau)/.53f,4));
            if(a<.001f)continue;
            int at=(y*512+x)*4;
            for(int c=0;c<3;c++)pixels[at+c]=(byte)MathF.Round(pixels[at+c]*(1-a)+gold[c]*a);
        }
        return new(512,512,pixels,TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Clamp,generateMips:true);
    }
}
