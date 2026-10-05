using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Engine.Development;

/// <summary>Separate bounded binary protocol; legacy 4MiB JSONL is unchanged.</summary>
public static class DevelopmentWire
{
    public const int MaximumMetadataBytes=512*1024,MaximumImageBytes=256*256*4,MaximumWireBytes=66*1024*1024;
    public static void Write(Stream stream,DevelopmentPacket packet)
    {
        Validate(packet);var header=new byte[24];"DPDEV002"u8.CopyTo(header);BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8),packet.Kind);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12),packet.Metadata.Length);BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16),packet.State.Length);BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20),packet.Image.Length);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var bytes in new[]{header,packet.Metadata,packet.State,packet.Image}){hash.AppendData(bytes);stream.Write(bytes);}
        stream.Write(hash.GetHashAndReset());stream.Flush();
    }
    public static DevelopmentPacket? Read(Stream stream)
    {
        var header=new byte[24];int first=stream.ReadByte();if(first<0)return null;header[0]=(byte)first;stream.ReadExactly(header.AsSpan(1));
        if(!header.AsSpan(0,8).SequenceEqual("DPDEV002"u8))throw new DevelopmentException("DEVELOPMENT_WIRE_MAGIC");
        uint kind=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));int meta=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12)),state=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16)),image=BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20));
        Lengths(kind,meta,state,image);var metadata=new byte[meta];var saved=new byte[state];var rgba=new byte[image];var expected=new byte[32];
        stream.ReadExactly(metadata);stream.ReadExactly(saved);stream.ReadExactly(rgba);stream.ReadExactly(expected);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);foreach(var bytes in new[]{header,metadata,saved,rgba})hash.AppendData(bytes);
        if(!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(),expected))throw new DevelopmentException("DEVELOPMENT_WIRE_HASH");
        var result=new DevelopmentPacket(kind,metadata,saved,rgba);Validate(result);return result;
    }
    private static void Lengths(uint kind,int metadata,int state,int image)
    {
        if(kind is not(1 or 2)||metadata is <1 or >MaximumMetadataBytes||state is <0 or >DevelopmentFormat.MaximumCheckpointBytes||image is not(0 or MaximumImageBytes)||(long)metadata+state+image+56>MaximumWireBytes||kind==1&&image!=0)throw new DevelopmentException("DEVELOPMENT_WIRE_SIZE");
    }
    private static void Validate(DevelopmentPacket p){Lengths(p.Kind,p.Metadata.Length,p.State.Length,p.Image.Length);DevelopmentFormat.StrictJson(p.Metadata,MaximumMetadataBytes);}
}
