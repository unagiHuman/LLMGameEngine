using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Engine.Rendering.Vulkan;

/// <summary>Presentation-only clip-space XY/UV triangle list. Values never return to Simulation.</summary>
public sealed record ReloadMesh(float[] XyUv)
{
    public static ReloadMesh Square(float half) => new([
        -half,-half,0,0, half,-half,1,0, half,half,1,1,
        -half,-half,0,0, half,half,1,1, -half,half,0,1]);
    public byte[] ValidatedBytes()
    {
        if (XyUv is not { Length: >= 12 and <= 16384 } || XyUv.Length % 12 != 0)
            throw new InvalidDataException($"MESH_SHAPE: Preview XY/UV mesh values={XyUv?.Length.ToString() ?? "null"}; allowed=12..16384, in groups of 12. Supply three XY/UV vertices per triangle and split large meshes.");
        byte[] bytes=new byte[XyUv.Length*4];
        for(int i=0;i<XyUv.Length;i++)
        {
            float value=XyUv[i];
            if(!float.IsFinite(value)|| (i%4<2 ? value is <-1 or >1 : value is <0 or >1))throw new InvalidDataException("MESH_BOUNDS");
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i*4,4),BitConverter.SingleToInt32Bits(value));
        }
        return bytes;
    }
}
/// <summary>Bounded opaque RGBA8 texture; nearest/clamp sampler is part of the fixed ABI.</summary>
public sealed record ReloadTexture(uint Width,uint Height,byte[] Rgba)
{
    public byte[] ValidatedHashBytes()
    {
        if(Width is <1 or >64 || Height is <1 or >64 || Rgba is null || Rgba.Length!=(long)Width*Height*4)throw new InvalidDataException("TEXTURE_SHAPE");
        for(int i=3;i<Rgba.Length;i+=4)if(Rgba[i]!=255)throw new InvalidDataException("TEXTURE_OPAQUE");
        byte[] bytes=new byte[Rgba.Length+8];BinaryPrimitives.WriteUInt32LittleEndian(bytes,Width);BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4),Height);Rgba.CopyTo(bytes,8);return bytes;
    }
}
public sealed record HotAssetHashes(string VertexSha256,string FragmentSha256,string MeshSha256,string TextureSha256);
public sealed record HotResourceCount(string Type,long Created,long Destroyed,long Live,long Peak);
public sealed record HotNativeHandle(string Role,string Type,string Handle,string AllocationBytes);
public sealed record HotResourceSnapshot(HotResourceCount[] Types,long AllocationBytes,long PeakAllocationBytes,long SubmittedSerial,long CompletedSerial,
    long RealFenceWaitCalls,long TotalLive,bool Poisoned,string? PoisonReason,HotNativeHandle[] ActiveHandles,string Scope);
public sealed record HotRetirement(string Kind,long OldLastUsedSerial,long WaitedSubmissionSerial,long CompletedSerial,string FenceResult,long LiveAfter,HotNativeHandle[] RetiredHandles);
public sealed record HotAssetExchange(bool Accepted,string Code,uint RenderEpoch,HotAssetHashes Active,HotRetirement? Retirement,double Milliseconds);

public static class ReloadAssetContent
{
    public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static byte[] ClearRgba {get;}=[5,6,10,255];
    public static ReloadTexture OddTexture()=>new(1,1,[32,96,224,255]);
    public static ReloadTexture EvenTexture()=>new(1,1,[224,64,32,255]);
}
