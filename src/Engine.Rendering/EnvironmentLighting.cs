using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Owned CPU-baked diffuse irradiance/pi and GGX-prefiltered radiance. BRDF integration is a separate shader contract.</summary>
public sealed partial class EnvironmentLighting
{
    public const int MaximumSamples=256;
    public TextureCubeAsset DiffuseCube {get;}
    public TextureCubeAsset SpecularCube {get;}
    public string SourceContentSha256 {get;}
    public int Samples {get;}
    public string ContentSha256 {get;}
    internal bool UsesPerceptualSpecularLod { get; }
    private EnvironmentLighting(TextureCubeAsset source,TextureCubeAsset diffuse,TextureCubeAsset specular,int samples)
        :this(diffuse,specular,source.ContentSha256,samples){}
    private EnvironmentLighting(TextureCubeAsset diffuse,TextureCubeAsset specular,string sourceContentSha256,int samples,
        bool usesPerceptualSpecularLod = false)
    {
        DiffuseCube=diffuse;SpecularCube=specular;SourceContentSha256=sourceContentSha256;Samples=samples;
        UsesPerceptualSpecularLod = usesPerceptualSpecularLod;
        string version = usesPerceptualSpecularLod ? FilteredVersion : "environment-bake-v1";
        ContentSha256=ShaderTypes.Hash(version+"\n"+sourceContentSha256+"\n"+diffuse.ContentSha256+"\n"+specular.ContentSha256+"\n"+samples.ToString(CultureInfo.InvariantCulture));
    }
    /// <summary>Restore owned baked Cubes without convolution. The source hash is a creation receipt; it does not prove a current source or the original integral.</summary>
    public static EnvironmentLighting FromBaked(TextureCubeAsset diffuse,TextureCubeAsset specular,string sourceContentSha256,int samples)
    {
        ArgumentNullException.ThrowIfNull(diffuse);ArgumentNullException.ThrowIfNull(specular);
        if(diffuse.Size is <1 or >16||diffuse.MipCount!=1||specular.MipCount!=TextureCubeAsset.FullMipCount(specular.Size)
            ||samples is <1 or >MaximumSamples)throw new RenderContractException("ENVIRONMENT_BAKED_BOUNDS");
        if(sourceContentSha256 is not {Length:64}||!sourceContentSha256.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new RenderContractException("ENVIRONMENT_BAKED_SOURCE_HASH");
        return new(diffuse,specular,sourceContentSha256,samples);
    }
    /// <summary>Bounded rendering creation job using fixed Hammersley samples, cosine convolution, and GGX importance sampling.</summary>
    public static EnvironmentLighting Bake(TextureCubeAsset source,int diffuseSize=4,int specularSize=16,int samples=64)
    {
        ArgumentNullException.ThrowIfNull(source);
        if(diffuseSize is <1 or >16||specularSize is <1 or >TextureCubeAsset.MaximumSize||samples is <1 or >MaximumSamples)
            throw new RenderContractException("ENVIRONMENT_BAKE_BOUNDS");
        var diffuse=TextureCubeAsset.FromMips(diffuseSize,new[]{Faces(diffuseSize,n=>ConvolveRadiance(source,n,false,0,samples))});
        int mipCount=TextureCubeAsset.FullMipCount(specularSize);var levels=new float[mipCount][][];
        for(int mip=0;mip<mipCount;mip++)
        {
            int extent=Math.Max(1,specularSize>>mip);float roughness=mipCount==1?0:(float)mip/(mipCount-1);
            if(mip==0&&specularSize==source.Size)levels[mip]=Enumerable.Range(0,6).Select(f=>source.CopyFace(f)).ToArray();
            else levels[mip]=Faces(extent,n=>mip==0?source.Sample(n):ConvolveRadiance(source,n,true,roughness,samples));
        }
        return new(source,diffuse,TextureCubeAsset.FromMips(specularSize,levels),samples);
    }
    // Both synchronous Bake and the sliced creation session use the same sample order and double accumulators.
    internal static Vector4 ConvolveRadiance(TextureCubeAsset source,Vector3 n,bool specular,float roughness,int samples)
    {
        Vector3 up=MathF.Abs(n.Z)<.999f?Vector3.UnitZ:Vector3.UnitX;
        Vector3 tangent=Vector3.Normalize(Vector3.Cross(up,n)),bitangent=Vector3.Cross(n,tangent);
        double r=0,g=0,b=0,total=0;
        for(uint i=0;i<(uint)samples;i++)
        {
            float u=(float)i/samples,v=RadicalInverse(i),phi=2*MathF.PI*u;
            float z,radius;
            if(specular){float alpha=roughness*roughness,alphaSquared=alpha*alpha;z=MathF.Sqrt((1-v)/(1+(alphaSquared-1)*v));radius=MathF.Sqrt(MathF.Max(0,1-z*z));}
            else{radius=MathF.Sqrt(v);z=MathF.Sqrt(1-v);}
            Vector3 h=Vector3.Normalize(tangent*(radius*MathF.Cos(phi))+bitangent*(radius*MathF.Sin(phi))+n*z);
            Vector3 direction=specular?Vector3.Normalize(2*Vector3.Dot(n,h)*h-n):h;
            float weight=specular?MathF.Max(0,Vector3.Dot(n,direction)):1;
            if(weight<=0)continue;
            var color=source.Sample(direction);r+=(double)color.X*weight;g+=(double)color.Y*weight;b+=(double)color.Z*weight;total+=weight;
        }
        if(total<=0)throw new RenderContractException("ENVIRONMENT_BAKE_VALUE");
        return new(Finite(r/total),Finite(g/total),Finite(b/total),1);
    }
    private static float[][] Faces(int size,Func<Vector3,Vector4> shade)
    {
        var faces=new float[6][];
        for(int face=0;face<6;face++)
        {
            var data=new float[size*size*4];faces[face]=data;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
            {
                var n=Cube.Direction((CubeFace)face,(x+.5f)*2/size-1,(y+.5f)*2/size-1);var color=shade(n);int index=(y*size+x)*4;
                data[index]=color.X;data[index+1]=color.Y;data[index+2]=color.Z;data[index+3]=1;
            }
        }
        return faces;
    }
    private static float Finite(double value){float result=(float)value;if(!float.IsFinite(result)||result<0)throw new RenderContractException("ENVIRONMENT_BAKE_VALUE");return result;}
    internal static float RadicalInverse(uint bits)
    {
        bits=(bits<<16)|(bits>>16);bits=((bits&0x55555555)<<1)|((bits&0xAAAAAAAA)>>1);
        bits=((bits&0x33333333)<<2)|((bits&0xCCCCCCCC)>>2);bits=((bits&0x0F0F0F0F)<<4)|((bits&0xF0F0F0F0)>>4);
        bits=((bits&0x00FF00FF)<<8)|((bits&0xFF00FF00)>>8);return bits*2.3283064365386963e-10f;
    }
}
