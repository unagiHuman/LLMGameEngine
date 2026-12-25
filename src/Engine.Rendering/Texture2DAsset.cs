using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

public enum TextureColorSpace { Srgb, Data }
public enum TextureFilter { Nearest, Linear }
public enum TextureAddress { Clamp, Repeat }

/// <summary>Owned RGBA8 Texture2D. Mip generation and sampling are rendering operations, never simulation arithmetic.</summary>
public sealed partial class Texture2DAsset
{
    private readonly byte[][] mips;
    public int Width { get; }
    public int Height { get; }
    public TextureColorSpace ColorSpace { get; }
    public TextureSampler Sampler { get; }
    public bool HasLegacySampler => Sampler.TryGetLegacy(out _, out _);
    public TextureFilter Filter => Sampler.TryGetLegacy(out var filter, out _) ? filter : throw new RenderContractException("TEXTURE_SAMPLER_DESCRIPTOR_REQUIRED");
    public TextureAddress Address => Sampler.TryGetLegacy(out _, out var address) ? address : throw new RenderContractException("TEXTURE_SAMPLER_DESCRIPTOR_REQUIRED");
    public int MipCount => mips.Length;
    public int LogicalBytes { get; }
    public string ContentSha256 { get; }
    public bool Opaque { get; }
    public byte[] Rgba => CopyMip(0);
    public bool GenerateMips => MipCount>1;
    public Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace=TextureColorSpace.Srgb,
        TextureFilter filter=TextureFilter.Nearest,TextureAddress address=TextureAddress.Clamp,bool generateMips=false)
        :this(width,height,rgba,colorSpace,TextureSampler.Legacy(filter,address,generateMips)) {}
    public Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace,TextureSampler sampler)
        :this(width,height,rgba,colorSpace,sampler,null){}
    public Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace,TextureSampler sampler,RenderBudgetPolicy? deviceBudget)
        : this(width, height, rgba, colorSpace, sampler, deviceBudget, takeOwnership: false) { }
    internal Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace,TextureSampler sampler,
        RenderBudgetPolicy? deviceBudget, bool takeOwnership)
    {
        RenderSceneBudget.TextureBytes(width,height,1,4,sampler.MipFilter!=TextureMipFilter.None,deviceBudget,1024);
        if(rgba is null||rgba.LongLength!=(long)width*height*4||!Enum.IsDefined(colorSpace))throw new RenderContractException("TEXTURE_SHAPE");
        sampler.Validate(); if(width==1&&height==1)sampler=sampler with{MipFilter=TextureMipFilter.None};
        Width=width;Height=height;ColorSpace=colorSpace;Sampler=sampler;
        bool generateMips=sampler.MipFilter!=TextureMipFilter.None;
        var levels=new List<byte[]>{takeOwnership ? rgba : rgba.ToArray()};int w=width,h=height;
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
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);Span<byte> header=stackalloc byte[40];
        int headerBytes=HasLegacySampler?24:sampler.Anisotropy==1?36:40;
        BinaryPrimitives.WriteInt32LittleEndian(header,HasLegacySampler?2:sampler.Anisotropy==1?3:4);BinaryPrimitives.WriteInt32LittleEndian(header[4..],width);BinaryPrimitives.WriteInt32LittleEndian(header[8..],height);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..],(int)colorSpace);
        if(HasLegacySampler){BinaryPrimitives.WriteInt32LittleEndian(header[16..],(int)Filter);BinaryPrimitives.WriteInt32LittleEndian(header[20..],(int)Address);}
        else {BinaryPrimitives.WriteInt32LittleEndian(header[16..],(int)sampler.MinFilter);BinaryPrimitives.WriteInt32LittleEndian(header[20..],(int)sampler.MagFilter);
            BinaryPrimitives.WriteInt32LittleEndian(header[24..],(int)sampler.MipFilter);BinaryPrimitives.WriteInt32LittleEndian(header[28..],(int)sampler.WrapU);BinaryPrimitives.WriteInt32LittleEndian(header[32..],(int)sampler.WrapV);}
        if (sampler.Anisotropy != 1) BinaryPrimitives.WriteInt32LittleEndian(header[36..],sampler.Anisotropy);
        hash.AppendData(header[..headerBytes]);foreach(var level in mips)hash.AppendData(level);ContentSha256=Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    private static long passing;
    /// <summary>A picture that is shown for a frame or two (a film's): opaque, one level, kept without a copy, and named by a number instead of the hash of
    /// its bytes, which would take longer than drawing it.</summary>
    internal static Texture2DAsset Passing(int width,int height,byte[] rgba,TextureColorSpace colorSpace,TextureSampler sampler)=>new(width,height,rgba,colorSpace,sampler,0L);
    private Texture2DAsset(int width,int height,byte[] rgba,TextureColorSpace colorSpace,TextureSampler sampler,long _)
    {
        RenderSceneBudget.TextureBytes(width,height,1,4,false,null,1024);
        if(rgba.LongLength!=(long)width*height*4)throw new RenderContractException("TEXTURE_SHAPE");
        Width=width;Height=height;ColorSpace=colorSpace;Sampler=sampler;mips=[rgba];LogicalBytes=rgba.Length;Opaque=true;
        ContentSha256=Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("passing "+Interlocked.Increment(ref passing))));
    }
    public byte[] CopyMip(int level)
    {
        RequireRgba();
        return CopyEncodedMip(level);
    }
    internal ReadOnlySpan<byte> Mip(int level){Level(level);return mips[level];}
    public (int Width,int Height) Extent(int level){Level(level);return(Math.Max(1,Width>>level),Math.Max(1,Height>>level));}
    private void Level(int level){if(level<0||level>=mips.Length)throw new RenderContractException("TEXTURE_MIP");}
    private Vector4 Decode(ReadOnlySpan<byte> rgba)=>new(Decode(rgba[0]),Decode(rgba[1]),Decode(rgba[2]),rgba[3]/255f);
    private float Decode(byte value)=>ColorSpace==TextureColorSpace.Srgb?RenderMath.DecodeSrgb(value/255f):value/255f;
    private byte Encode(float value,bool color)=>(byte)Math.Clamp((int)MathF.Round((color&&ColorSpace==TextureColorSpace.Srgb?RenderMath.EncodeSrgb(value):value)*255),0,255);
    /// <summary>Independent explicit-LOD CPU reference. GPU derivative-selected LOD is not inferred here.</summary>
    public Vector4 Sample(Vector2 uv,float lod=0)
    {
        RequireRgba();
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||!float.IsFinite(lod))throw new RenderContractException("TEXTURE_COORDINATE");
        var filter=lod<=0?Sampler.MagFilter:Sampler.MinFilter;
        lod=Math.Clamp(lod,0,mips.Length-1);
        if(Sampler.MipFilter==TextureMipFilter.None)return SampleLevel(uv,0,filter);
        if(Sampler.MipFilter==TextureMipFilter.Nearest)return SampleLevel(uv,(int)MathF.Floor(lod+.5f),filter);
        int low=(int)lod;return Vector4.Lerp(SampleLevel(uv,low,filter),SampleLevel(uv,Math.Min(low+1,mips.Length-1),filter),lod-low);
    }
    private Vector4 SampleLevel(Vector2 uv,int level,TextureFilter filter)
    {
        static float Fold(float p,TextureWrap wrap)=>wrap==TextureWrap.Repeat?p-MathF.Floor(p):wrap==TextureWrap.MirroredRepeat?1-MathF.Abs(2*(p*.5f-MathF.Floor(p*.5f))-1):Math.Clamp(p,0,1);
        var (w,h)=Extent(level);uv=new(Fold(uv.X,Sampler.WrapU),Fold(uv.Y,Sampler.WrapV));
        int Index(int x,int y){x=Sampler.WrapU==TextureWrap.Repeat?(x%w+w)%w:Math.Clamp(x,0,w-1);y=Sampler.WrapV==TextureWrap.Repeat?(y%h+h)%h:Math.Clamp(y,0,h-1);return(y*w+x)*4;}
        if(filter==TextureFilter.Nearest)return Decode(mips[level].AsSpan(Index((int)MathF.Floor(uv.X*w),(int)MathF.Floor(uv.Y*h)),4));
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
        if (payload.Length < 4 || !(encodingVersion switch
        {
            2 => payload[..4].SequenceEqual("FTX2"u8),
            3 => payload[..4].SequenceEqual("FTX3"u8),
            4 => payload[..4].SequenceEqual("FTX4"u8),
            _ => false
        })) throw new RenderContractException("TEXTURE_PAYLOAD");
        var texture=Decode(payload);if(texture.ColorSpace!=TextureColorSpace.Srgb||!texture.Opaque)
            throw new RenderContractException("MATERIAL_TEXTURE_COLOR",
                $"Material '{material.Id}' requires an opaque sRGB base image for texture reload. Received {texture.ColorSpace} (opaque: {texture.Opaque}). " +
                MaterialProgramBinding.NamedDataTextureHint);
        return material with{BaseTexture=texture,BaseColorSrgbRgba=[255,255,255,255],AssetSha256=assetSha256,ImportTextureSha256=assetSha256};
    }
    public static byte[] Encode(Texture2DAsset texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (texture.IsBlockCompressed) throw new RenderContractException("TEXTURE_BLOCK_RELOAD_UNSUPPORTED", "Use a Scene document to replace a block-compressed texture.");
        if(!texture.HasLegacySampler)return EncodeDescriptor(texture);
        if(24L+texture.Width*texture.Height*4L>ForwardReloadPayload.MaximumPayloadBytes)
            throw new RenderContractException("RELOAD_SIZE", ReloadImageSizeDetail(texture, 24));
        var pixels=texture.CopyMip(0);var result=new byte[24+pixels.Length];"FTX2"u8.CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),texture.Width);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),texture.Height);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),(int)texture.ColorSpace);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16),(int)texture.Filter);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20),(int)texture.Address|(texture.MipCount>1?256:0));pixels.CopyTo(result,24);return result;
    }
    public static Texture2DAsset Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4 && bytes[..4].SequenceEqual("FTX4"u8)) return DecodeDescriptor(bytes, true);
        if (bytes.Length >= 4 && bytes[..4].SequenceEqual("FTX3"u8)) return DecodeDescriptor(bytes, false);
        if(bytes.Length<28||bytes.Length>ForwardReloadPayload.MaximumPayloadBytes||!bytes[..4].SequenceEqual("FTX2"u8))throw new RenderContractException("TEXTURE_PAYLOAD");
        int width=BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]),height=BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]),flags=BinaryPrimitives.ReadInt32LittleEndian(bytes[20..]);
        if((flags&~257)!=0)throw new RenderContractException("TEXTURE_PAYLOAD");
        return new(width,height,bytes[24..].ToArray(),(TextureColorSpace)BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]),(TextureFilter)BinaryPrimitives.ReadInt32LittleEndian(bytes[16..]),(TextureAddress)(flags&255),(flags&256)!=0);
    }
    private static byte[] EncodeDescriptor(Texture2DAsset texture)
    {
        bool anisotropic = texture.Sampler.Anisotropy != 1;
        int headerBytes = anisotropic ? 40 : 36;
        if(headerBytes+texture.Width*texture.Height*4L>ForwardReloadPayload.MaximumPayloadBytes)
            throw new RenderContractException("RELOAD_SIZE", ReloadImageSizeDetail(texture, headerBytes));
        var pixels=texture.Rgba;var bytes=new byte[headerBytes+pixels.Length];
        (anisotropic ? "FTX4"u8 : "FTX3"u8).CopyTo(bytes);
        int[] values=[texture.Width,texture.Height,(int)texture.ColorSpace,(int)texture.Sampler.MinFilter,(int)texture.Sampler.MagFilter,
            (int)texture.Sampler.MipFilter,(int)texture.Sampler.WrapU,(int)texture.Sampler.WrapV];
        for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4+i*4),values[i]);
        if (anisotropic) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36), texture.Sampler.Anisotropy);
        pixels.CopyTo(bytes,headerBytes);return bytes;
    }
    private static string ReloadImageSizeDetail(Texture2DAsset texture, int headerBytes)
        => $"A {texture.Width}x{texture.Height} RGBA8 image plus its header uses {headerBytes + texture.Width * texture.Height * 4L} bytes. " +
           $"Reload permits {ForwardReloadPayload.MaximumPayloadBytes} bytes. Reduce the image size or replace it through the owning declaration.";

    private static Texture2DAsset DecodeDescriptor(ReadOnlySpan<byte> bytes, bool anisotropic)
    {
        int headerBytes = anisotropic ? 40 : 36;
        if(bytes.Length<headerBytes+4||bytes.Length>ForwardReloadPayload.MaximumPayloadBytes)throw new RenderContractException("TEXTURE_PAYLOAD");
        int[] v=new int[8];for(int i=0;i<v.Length;i++)v[i]=BinaryPrimitives.ReadInt32LittleEndian(bytes[(4+i*4)..]);
        var sampler = new TextureSampler((TextureFilter)v[3], (TextureFilter)v[4], (TextureMipFilter)v[5], (TextureWrap)v[6], (TextureWrap)v[7])
        {
            Anisotropy = anisotropic ? BinaryPrimitives.ReadInt32LittleEndian(bytes[36..]) : 1
        };
        if (anisotropic && sampler.Anisotropy == 1) throw new RenderContractException("TEXTURE_PAYLOAD");
        return new(v[0],v[1],bytes[headerBytes..].ToArray(),(TextureColorSpace)v[2],sampler);
    }
}
