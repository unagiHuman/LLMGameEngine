using System.Buffers.Binary;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Storage-only byte planes for uint32 SPIR-V words. No instruction or floating-point transformation.</summary>
internal static class PipelineSpirvPacking
{
    internal static byte[] Pack(byte[] bytes)=>Transform(bytes,false,1048576,2097152);
    internal static byte[] Unpack(byte[] bytes)=>Transform(bytes,true,1048576,2097152);
    internal static byte[] Pack(byte[] bytes,PipelineArchiveBudget budget)=>Transform(bytes,false,budget.FileBytes,budget.WorkingBytes);
    internal static byte[] Unpack(byte[] bytes,PipelineArchiveBudget budget)=>Transform(bytes,true,budget.FileBytes,budget.WorkingBytes);
    private static byte[] Transform(byte[] bytes,bool inverse,long fileBytes,long workingBytes)
    {
        if(bytes.Length<20||bytes.Length>fileBytes||checked(2L*bytes.Length)>workingBytes||bytes.Length%4!=0)throw new RenderContractException("DEV_PIPELINE_SPIRV_ENCODING");
        var result=new byte[bytes.Length];int words=bytes.Length/4;
        for(int plane=0;plane<4;plane++)for(int word=0;word<words;word++)
            if(inverse)result[word*4+plane]=bytes[plane*words+word];else result[plane*words+word]=bytes[word*4+plane];
        if(BinaryPrimitives.ReadUInt32LittleEndian((inverse?result:bytes).AsSpan(0,4))!=0x07230203)throw new RenderContractException("DEV_PIPELINE_SPIRV_ENCODING");
        return result;
    }
}
