using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    // DPV6 is a lossless envelope around the complete color closure. Existing DPV2 encoding is unchanged.
    private static byte[] PackColorClosure(byte[] raw)
    {
        if(raw.Length is <=0 or >MaximumExpandedBytes)throw new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
        var compressed=new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        if(!BrotliEncoder.TryCompress(raw,compressed,out int count,quality:5,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        if(count+12>MaximumBytes&&!BrotliEncoder.TryCompress(raw,compressed,out count,quality:9,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        if(count+12>MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");
        var result=new byte[count+12];"DPV6"u8.CopyTo(result);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),raw.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),count);compressed.AsSpan(0,count).CopyTo(result.AsSpan(12));return result;
    }
    private static DevelopmentPipelinePackage LoadCompressedColor(byte[] owned)
    {
        if(owned.Length<13)throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        int length=BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(4)),count=BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(8));
        if(length is <=0 or >MaximumExpandedBytes||count!=owned.Length-12)throw new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
        var raw=new byte[length];using(var decoder=new BrotliDecoder())
        {
            var status=decoder.Decompress(owned.AsSpan(12),raw,out int consumed,out int written);
            if(status!=OperationStatus.Done||consumed!=count||written!=length)throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        }
        if(!raw.AsSpan(0,4).SequenceEqual("DPV2"u8))throw new RenderContractException("DEV_PIPELINE_VERSION");
        return LoadColor(raw,PostShaderPackage.Hash(owned));
    }
}
