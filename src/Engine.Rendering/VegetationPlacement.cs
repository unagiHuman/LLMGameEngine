using System.Numerics;
namespace Engine.Rendering;

public sealed record VegetationPlant(uint Id,int Xmm,int Ymm,int Zmm,int HeightMm,int YawMilliradians);

/// <summary>Portable seeded jittered-grid placement on one static heightfield. No global RNG state.</summary>
public static class VegetationPlacement
{
    public static uint Hash(uint value){unchecked{value^=value>>16;value*=0x7feb352d;value^=value>>15;value*=0x846ca68b;return value^(value>>16);}}
    public static VegetationPlant[] Scatter(TerrainHeightfield terrain,uint seed,int columns,int spacingMm,int centerXmm,int centerZmm,
        int minimumHeightMm,int heightVariationMm,Func<int,int,bool>? include=null)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        if(columns is <1 or >32||spacingMm is <500 or >32000||minimumHeightMm is <100 or >30000||heightVariationMm is <0 or >10000
            ||Math.Abs((long)centerXmm)>1000000||Math.Abs((long)centerZmm)>1000000)throw new RenderContractException("VEGETATION_PLACEMENT_RANGE");
        var plants=new List<VegetationPlant>();
        for(int z=0;z<columns;z++)for(int x=0;x<columns;x++){
            uint id=(uint)(1+z*columns+x),h=Hash(seed^id),b=Hash(h);
            int px=centerXmm+(2*x+1-columns)*spacingMm/2+(int)(h%(uint)(spacingMm/2))-spacingMm/4;
            int pz=centerZmm+(2*z+1-columns)*spacingMm/2+(int)(b%(uint)(spacingMm/2))-spacingMm/4;
            if(!terrain.Contains(px,pz,500)||!terrain.Walkable(px,pz,600)||include?.Invoke(px,pz)==false)continue;
            plants.Add(new(id,px,terrain.HeightMm(px,pz),pz,minimumHeightMm+(int)(Hash(b)%(uint)(heightVariationMm+1)),(int)(Hash(b^seed)%6283)));
        }
        return plants.ToArray();
    }
    /// <summary>Root-pinned affine sway. The caller passes the exact same transform to color, shadow and rigid Motion.
    /// This first profile bends a whole plant by shear, rather than simulating articulated branches.</summary>
    public static Matrix4x4 WindTransform(VegetationPlant plant,long tick,float strength=.035f)
    {
        ArgumentNullException.ThrowIfNull(plant);
        if(plant.Id==0||plant.HeightMm is <100 or >40000||plant.YawMilliradians is <0 or >6282
            ||Math.Abs((long)plant.Xmm)>1000000||Math.Abs((long)plant.Zmm)>1000000||Math.Abs((long)plant.Ymm)>100000)
            throw new RenderContractException("VEGETATION_PLANT_RANGE");
        if(tick<0||!float.IsFinite(strength)||strength is <0 or >.1f)throw new RenderContractException("VEGETATION_WIND_RANGE");
        float phase=(tick%16384)*(MathF.Tau/16384),offset=(Hash(plant.Id)&1023)*(.006135923f);
        float sway=strength*(.65f*MathF.Sin(phase*73+offset)+.35f*MathF.Sin(phase*127+offset));
        var shear=Matrix4x4.Identity;shear.M21=sway;shear.M23=sway*.43f;
        float height=plant.HeightMm*.001f;
        return Matrix4x4.CreateScale(height)*Matrix4x4.CreateRotationY(plant.YawMilliradians*.001f)*shear
            *Matrix4x4.CreateTranslation(plant.Xmm*.001f,plant.Ymm*.001f,plant.Zmm*.001f);
    }
}
