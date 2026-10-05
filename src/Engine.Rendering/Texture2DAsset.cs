using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

public enum TextureColorSpace { Srgb, Data }
public enum TextureFilter { Nearest, Linear }
public enum TextureAddress { Clamp, Repeat }

/// <summary>Owned RGBA8 Texture2D. Mip generation and sampling are rendering operations, never simulation arithmetic.</summary>
public sealed class Texture2DAsset
{
    private readonly byte[][] mips;
    public int Width { get; }
    public int Height { get; }
    public TextureColorSpace ColorSpace { get; }
    public TextureFilter Filter { get; }
    public TextureAddress Address { get; }
    public int MipCount => mips.Length;
    public int LogicalBytes { get; }
    public string ContentSha256 { get; }
    public bool Opaque { get; }
    public byte[] Rgba => CopyMip(0);
    public bool GenerateMips => MipCount>1;
    public Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace=TextureColorSpace.Srgb,
        TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp,bool generateMips=false)
    {
        if(width is <1 or >1024||height is <1 or >1024||rgba is null||rgba.Length!=width*height*4||!Enum.IsDefined(colorSpace)||!Enum.IsDefined(filter)||!Enum.IsDefined(address))throw new RenderContractException("TEXTURE_SHAPE");
        Width=width;Height=height;ColorSpace=colorSpace;Filter=filter;Address=address;
        var levels=new List<byte[]>{rgba.ToArray()};int w=width,h=height;
        while(generateMips&&(w>1||h>1))
        {
            int nextW=Math.Max(1,w/2),nextH=Math.Max(1,h/2);var next=new byte[nextW*nextH*4];var previous=levels[^1];
            for(int y=0;y<nextH;y++)for(int x=0;x<nextW;x++)
            {
                double left=(double)x*w/nextW,right=(double)(x+1)*w/nextW,top=(double)y*h/nextH,bottom=(double)(y+1)*h/nextH;
                Vector4 sum=Vector4.Zero;double weight=0;
                for(int sy=(int)top;sy<Math.Ceiling(bottom);sy++)for(int sx=(int)left;sx<Math.Ceiling(right);sx++)
                {double area=(Math.Min(right,sx+1)-Math.Max(left,sx))*(Math.Min(bottom,sy+1)-Math.Max(top,sy));sum+=Decode(previous.AsSpan((sy*w+sx)*4,4))*(float)area;weight+=area;}
                Vector4 average=sum/(float)weight;int index=(y*nextW+x)*4;
                next[index]=Encode(average.X,true);next[index+1]=Encode(average.Y,true);next[index+2]=Encode(average.Z,true);next[index+3]=Encode(average.W,false);
            }
            levels.Add(next);w=nextW;h=nextH;
        }
        mips=levels.ToArray();LogicalBytes=mips.Sum(level=>level.Length);Opaque=true;
        foreach(var level in mips)for(int i=3;i<level.Length;i+=4)if(level[i]!=255)Opaque=false;
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);Span<byte> header=stackalloc byte[24];
        BinaryPrimitives.WriteInt32LittleEndian(header,2);BinaryPrimitives.WriteInt32LittleEndian(header[4..],width);BinaryPrimitives.WriteInt32LittleEndian(header[8..],height);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..],(int)colorSpace);BinaryPrimitives.WriteInt32LittleEndian(header[16..],(int)filter);BinaryPrimitives.WriteInt32LittleEndian(header[20..],(int)address);
        hash.AppendData(header);foreach(var level in mips)hash.AppendData(level);ContentSha256=Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    public byte[] CopyMip(int level){Level(level);return mips[level].ToArray();}
    internal ReadOnlySpan<byte> Mip(int level){Level(level);return mips[level];}
    public (int Width,int Height) Extent(int level){Level(level);return(Math.Max(1,Width>>level),Math.Max(1,Height>>level));}
    private void Level(int level){if(level<0||level>=mips.Length)throw new RenderContractException("TEXTURE_MIP");}
    private Vector4 Decode(ReadOnlySpan<byte> rgba)=>new(Decode(rgba[0]),Decode(rgba[1]),Decode(rgba[2]),rgba[3]/255f);
    private float Decode(byte value)=>ColorSpace==TextureColorSpace.Srgb?RenderMath.DecodeSrgb(value/255f):value/255f;
    private byte Encode(float value,bool color)=>(byte)Math.Clamp((int)MathF.Round((color&&ColorSpace==TextureColorSpace.Srgb?RenderMath.EncodeSrgb(value):value)*255),0,255);
    /// <summary>Independent explicit-LOD CPU reference. GPU derivative-selected LOD is not inferred here.</summary>
    public Vector4 Sample(Vector2 uv,float lod=0)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||!float.IsFinite(lod))throw new RenderContractException("TEXTURE_COORDINATE");
        lod=Math.Clamp(lod,0,mips.Length-1);if(Filter==TextureFilter.Nearest)return SampleLevel(uv,(int)MathF.Floor(lod+.5f));
        int low=(int)lod;return Vector4.Lerp(SampleLevel(uv,low),SampleLevel(uv,Math.Min(low+1,mips.Length-1)),lod-low);
    }
    private Vector4 SampleLevel(Vector2 uv,int level)
    {
        var (w,h)=Extent(level);uv=Address==TextureAddress.Repeat?new(uv.X-MathF.Floor(uv.X),uv.Y-MathF.Floor(uv.Y)):Vector2.Clamp(uv,Vector2.Zero,Vector2.One);
        int Index(int x,int y){x=Address==TextureAddress.Repeat?(x%w+w)%w:Math.Clamp(x,0,w-1);y=Address==TextureAddress.Repeat?(y%h+h)%h:Math.Clamp(y,0,h-1);return(y*w+x)*4;}
        if(Filter==TextureFilter.Nearest)return Decode(mips[level].AsSpan(Index((int)MathF.Floor(uv.X*w),(int)MathF.Floor(uv.Y*h)),4));
        float px=uv.X*w-.5f,py=uv.Y*h-.5f;int x=(int)MathF.Floor(px),y=(int)MathF.Floor(py);
        var top=Vector4.Lerp(Decode(mips[level].AsSpan(Index(x,y),4)),Decode(mips[level].AsSpan(Index(x+1,y),4)),px-x);
        var bottom=Vector4.Lerp(Decode(mips[level].AsSpan(Index(x,y+1),4)),Decode(mips[level].AsSpan(Index(x+1,y+1),4)),px-x);
        return Vector4.Lerp(top,bottom,py-y);
    }
}

public static class ForwardTexturePayload
{
    public static ForwardMaterial Apply(ForwardMaterial material,ReadOnlySpan<byte> payload,int encodingVersion,string assetSha256)
    {
        if(encodingVersion==1){if(payload.Length!=4||payload[3]!=255)throw new RenderContractException("RELOAD_TEXTURE_UNSUPPORTED");return material with{BaseTexture=null,BaseColorSrgbRgba=payload.ToArray(),AssetSha256=assetSha256,ImportTextureSha256=assetSha256};}
        if(encodingVersion!=2)throw new RenderContractException("TEXTURE_PAYLOAD");
        var texture=Decode(payload);if(texture.ColorSpace!=TextureColorSpace.Srgb||!texture.Opaque)throw new RenderContractException("MATERIAL_TEXTURE_COLOR");
        return material with{BaseTexture=texture,BaseColorSrgbRgba=[255,255,255,255],AssetSha256=assetSha256,ImportTextureSha256=assetSha256};
    }
    public static byte[] Encode(Texture2DAsset texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if(24L+texture.Width*texture.Height*4L>ForwardReloadPayload.MaximumPayloadBytes)throw new RenderContractException("RELOAD_SIZE");
        var pixels=texture.CopyMip(0);var result=new byte[24+pixels.Length];"FTX2"u8.CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),texture.Width);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),texture.Height);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),(int)texture.ColorSpace);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16),(int)texture.Filter);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20),(int)texture.Address|(texture.MipCount>1?256:0));pixels.CopyTo(result,24);return result;
    }
    public static Texture2DAsset Decode(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<28||bytes.Length>ForwardReloadPayload.MaximumPayloadBytes||!bytes[..4].SequenceEqual("FTX2"u8))throw new RenderContractException("TEXTURE_PAYLOAD");
        int width=BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]),height=BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]),flags=BinaryPrimitives.ReadInt32LittleEndian(bytes[20..]);
        if((flags&~257)!=0)throw new RenderContractException("TEXTURE_PAYLOAD");
        return new(width,height,bytes[24..].ToArray(),(TextureColorSpace)BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]),(TextureFilter)BinaryPrimitives.ReadInt32LittleEndian(bytes[16..]),(TextureAddress)(flags&255),(flags&256)!=0);
    }
}
