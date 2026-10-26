using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

public enum CubeFace { PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ }

/// <summary>Vulkan cube-face convention. The returned direction has unit length; u/v span [-1,1].</summary>
public static class Cube
{
    public static Vector3 Direction(CubeFace face,float u,float v)
    {
        if(!Enum.IsDefined(face)||!float.IsFinite(u)||!float.IsFinite(v)||u is <-1 or >1||v is <-1 or >1)
            throw new RenderContractException("CUBE_COORDINATE");
        return Vector3.Normalize(RawDirection(face,u,v));
    }
    internal static Vector3 RawDirection(CubeFace face,float u,float v)=>face switch
    {
        CubeFace.PositiveX=>new(1,-v,-u),CubeFace.NegativeX=>new(-1,-v,u),
        CubeFace.PositiveY=>new(u,1,v),CubeFace.NegativeY=>new(u,-1,-v),
        CubeFace.PositiveZ=>new(u,-v,1),CubeFace.NegativeZ=>new(-u,-v,-1),
        _=>throw new RenderContractException("CUBE_FACE")
    };
    internal static (CubeFace Face,float U,float V) Project(Vector3 direction)
    {
        if(!RenderMath.Finite(direction))throw new RenderContractException("CUBE_COORDINATE");
        float x=MathF.Abs(direction.X),y=MathF.Abs(direction.Y),z=MathF.Abs(direction.Z);
        if(MathF.Max(x,MathF.Max(y,z))<=0)throw new RenderContractException("CUBE_COORDINATE");
        if(x>=y&&x>=z)return direction.X>=0?(CubeFace.PositiveX,-direction.Z/x,-direction.Y/x):(CubeFace.NegativeX,direction.Z/x,-direction.Y/x);
        if(y>=z)return direction.Y>=0?(CubeFace.PositiveY,direction.X/y,direction.Z/y):(CubeFace.NegativeY,direction.X/y,-direction.Z/y);
        return direction.Z>=0?(CubeFace.PositiveZ,direction.X/z,-direction.Y/z):(CubeFace.NegativeZ,-direction.X/z,-direction.Y/z);
    }
}

/// <summary>Deeply owned linear HDR RGBA32F cube. Face order is +X,-X,+Y,-Y,+Z,-Z; mip storage is mip-major.</summary>
public sealed class TextureCubeAsset
{
    public const int MaximumSize=64;
    private readonly float[][][] mips;
    public int Size {get;}
    public int MipCount=>mips.Length;
    public int LogicalBytes {get;}
    public string ContentSha256 {get;}
    public TextureCubeAsset(int size,float[][] faces):this(size,new[]{faces}){}
    public TextureCubeAsset(int size,float[][] faces,RenderBudgetPolicy deviceBudget):this(size,new[]{faces},deviceBudget){}
    private TextureCubeAsset(int size,float[][][] levels)
        :this(size,levels,null){}
    private TextureCubeAsset(int size,float[][][] levels,RenderBudgetPolicy? deviceBudget)
    {
        if(size<1||deviceBudget is null&&size>MaximumSize||levels.Length<1||levels.Length>1+(int)Math.Log2(size))throw new RenderContractException("CUBE_SHAPE");
        long expected=0;for(int mip=0;mip<levels.Length;mip++)expected=checked(expected+RenderSceneBudget.TextureBytes(Math.Max(1,size>>mip),Math.Max(1,size>>mip),6,16,false,deviceBudget,MaximumSize));
        if(expected>int.MaxValue)throw new RenderContractException("CUBE_SHAPE");deviceBudget?.ValidateInput(expected);
        Size=size;mips=new float[levels.Length][][];
        for(int mip=0;mip<levels.Length;mip++)
        {
            int extent=Math.Max(1,size>>mip);var faces=levels[mip];
            if(faces is null||faces.Length!=6)throw new RenderContractException("CUBE_SHAPE");
            mips[mip]=new float[6][];
            for(int face=0;face<6;face++)
            {
                var data=faces[face];if(data is null||data.Length!=extent*extent*4)throw new RenderContractException("CUBE_SHAPE");
                for(int i=0;i<data.Length;i+=4)
                    if(!float.IsFinite(data[i])||!float.IsFinite(data[i+1])||!float.IsFinite(data[i+2])||data[i]<0||data[i+1]<0||data[i+2]<0||data[i+3]!=1f)
                        throw new RenderContractException("CUBE_VALUE");
                mips[mip][face]=data.ToArray();LogicalBytes+=data.Length*sizeof(float);
            }
        }
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);Span<byte> header=stackalloc byte[16];"CUB1"u8.CopyTo(header);BinaryPrimitives.WriteInt32LittleEndian(header[4..],Size);BinaryPrimitives.WriteInt32LittleEndian(header[8..],MipCount);BinaryPrimitives.WriteInt32LittleEndian(header[12..],LogicalBytes);hash.AppendData(header);
        foreach(var faces in mips)foreach(var face in faces)hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(face.AsSpan()));ContentSha256=Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    public static TextureCubeAsset FromMips(int size,IEnumerable<IEnumerable<float[]>> mipFaces)
    {
        ArgumentNullException.ThrowIfNull(mipFaces);
        var levels=mipFaces.Take(FullMipCount(size)+1).Select(faces=>faces?.Take(7).ToArray()??throw new RenderContractException("CUBE_SHAPE")).ToArray();
        return new(size,levels);
    }
    public static TextureCubeAsset FromMips(int size,IEnumerable<IEnumerable<float[]>> mipFaces,RenderBudgetPolicy deviceBudget)
    {
        ArgumentNullException.ThrowIfNull(mipFaces);ArgumentNullException.ThrowIfNull(deviceBudget);
        RenderSceneBudget.TextureBytes(size,size,6,16,false,deviceBudget,MaximumSize);
        int count=1+(int)Math.Log2(size);
        var levels=mipFaces.Take(count+1).Select(faces=>faces?.Take(7).ToArray()??throw new RenderContractException("CUBE_SHAPE")).ToArray();
        return new(size,levels,deviceBudget);
    }
    public static int FullMipCount(int size)
    {
        if(size is <1 or >MaximumSize)throw new RenderContractException("CUBE_SHAPE");
        int count=1;while(size>1){size>>=1;count++;}return count;
    }
    public int Extent(int mip){Level(mip);return Math.Max(1,Size>>mip);}
    public float[] CopyFace(CubeFace face,int mip=0){Face(face);Level(mip);return mips[mip][(int)face].ToArray();}
    public float[] CopyFace(int face,int mip=0)=>CopyFace((CubeFace)face,mip);
    internal ReadOnlySpan<float> FacePixels(CubeFace face,int mip){Face(face);Level(mip);return mips[mip][(int)face];}
    private void Level(int mip){if(mip<0||mip>=mips.Length)throw new RenderContractException("CUBE_MIP");}
    private static void Face(CubeFace face){if(!Enum.IsDefined(face))throw new RenderContractException("CUBE_FACE");}
    /// <summary>Explicit-LOD bilinear/trilinear CPU reference; edge taps project onto the adjacent cube face.</summary>
    public Vector4 Sample(Vector3 direction,float lod=0)
    {
        var projection=Cube.Project(direction);if(!float.IsFinite(lod))throw new RenderContractException("CUBE_COORDINATE");
        lod=Math.Clamp(lod,0,MipCount-1);int low=(int)MathF.Floor(lod);
        return Vector4.Lerp(SampleLevel(projection,low),SampleLevel(projection,Math.Min(low+1,MipCount-1)),lod-low);
    }
    private Vector4 SampleLevel((CubeFace Face,float U,float V) p,int mip)
    {
        int size=Extent(mip);float px=(p.U+1)*.5f*size-.5f,py=(p.V+1)*.5f*size-.5f;
        int x=(int)MathF.Floor(px),y=(int)MathF.Floor(py);float fx=px-x,fy=py-y;
        Vector4 Tap(int tx,int ty)
        {
            var face=p.Face;
            if(tx<0||tx>=size||ty<0||ty>=size)
            {
                var adjacent=Cube.Project(Cube.RawDirection(face,(tx+.5f)*2/size-1,(ty+.5f)*2/size-1));face=adjacent.Face;
                tx=Math.Clamp((int)MathF.Floor((adjacent.U+1)*.5f*size),0,size-1);ty=Math.Clamp((int)MathF.Floor((adjacent.V+1)*.5f*size),0,size-1);
            }
            var data=mips[mip][(int)face];int i=(ty*size+tx)*4;return new(data[i],data[i+1],data[i+2],data[i+3]);
        }
        return Vector4.Lerp(Vector4.Lerp(Tap(x,y),Tap(x+1,y),fx),Vector4.Lerp(Tap(x,y+1),Tap(x+1,y+1),fx),fy);
    }
}

/// <summary>CUB1 preserves every authored float bit in every mip and face; no regeneration occurs on decode.</summary>
public static class CubePayload
{
    public const int MaximumBytes=1024*1024;
    public static byte[] Encode(TextureCubeAsset cube)
    {
        ArgumentNullException.ThrowIfNull(cube);if(16L+cube.LogicalBytes>MaximumBytes)throw new RenderContractException("CUBE_PAYLOAD_SIZE");
        var bytes=new byte[16+cube.LogicalBytes];"CUB1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4),cube.Size);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),cube.MipCount);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12),cube.LogicalBytes);
        int offset=16;for(int mip=0;mip<cube.MipCount;mip++)for(int face=0;face<6;face++)foreach(float value in cube.FacePixels((CubeFace)face,mip))
        {BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset),BitConverter.SingleToInt32Bits(value));offset+=4;}
        return bytes;
    }
    public static TextureCubeAsset Decode(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length<16||bytes.Length>MaximumBytes||!bytes[..4].SequenceEqual("CUB1"u8))throw new RenderContractException("CUBE_PAYLOAD");
        int size=BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]),count=BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]),logical=BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
        if(size is <1 or >TextureCubeAsset.MaximumSize||count<1||count>TextureCubeAsset.FullMipCount(size)||logical!=bytes.Length-16)throw new RenderContractException("CUBE_PAYLOAD");
        int expected=0;for(int mip=0;mip<count;mip++){int extent=Math.Max(1,size>>mip);expected+=extent*extent*6*16;}
        if(logical!=expected)throw new RenderContractException("CUBE_PAYLOAD");
        var levels=new float[count][][];int offset=16;
        for(int mip=0;mip<count;mip++)
        {
            int length=Math.Max(1,size>>mip);length=length*length*4;levels[mip]=new float[6][];
            for(int face=0;face<6;face++){var data=new float[length];for(int i=0;i<length;i++){data[i]=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]));offset+=4;}levels[mip][face]=data;}
        }
        return TextureCubeAsset.FromMips(size,levels);
    }
}
