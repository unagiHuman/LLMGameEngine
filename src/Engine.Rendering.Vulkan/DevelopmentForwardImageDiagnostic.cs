#if SHADER_DEVELOPMENT_WORKER
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Read the completed Forward HDR attachment without drawing another frame.</summary>
    public float[] ReadDevelopmentForwardHdr()
    {
        Own();
        if (!_pipelineFrameAvailable || IsDeferred || UsesOpaqueDepthPhase || _activeSceneReadColor || _activeSceneReadDepth
            || _pipelineGraph?.Passes.SelectMany(p=>p.Accesses).LastOrDefault(a=>a.ResourceId=="color")?.Access!="compute-sampled-read")
            throw new RenderContractException("SHADER_DEV_FORWARD_HDR_UNAVAILABLE");
        int bytesPerPixel = _color.Format switch
        {
            Format.R32G32B32A32Sfloat => 16,
            Format.R16G16B16A16Sfloat => 8,
            _ => throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"HDR readback cannot decode {_color.Format}.")
        };
        ulong bytes=checked((ulong)_color.Width*_color.Height*(uint)bytesPerPixel);
        Wait();var staging=EnsureTensorReadback(bytes);Begin();
        Transition(_color,ImageLayout.ShaderReadOnlyOptimal,ImageLayout.TransferSrcOptimal,
            PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,
            AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.TransferReadBit);
        var copy=new BufferImageCopy{ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,1),ImageExtent=new(_color.Width,_color.Height,1)};
        _vk.CmdCopyImageToBuffer(_command,_color.Handle,ImageLayout.TransferSrcOptimal,staging.Handle,1,in copy);
        Transition(_color,ImageLayout.TransferSrcOptimal,ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit,PipelineStageFlags.AllCommandsBit,AccessFlags.TransferReadBit,AccessFlags.MemoryReadBit);
        var mapped=new BufferMemoryBarrier{SType=StructureType.BufferMemoryBarrier,SrcAccessMask=AccessFlags.TransferWriteBit,
            DstAccessMask=AccessFlags.HostReadBit,SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,
            Buffer=staging.Handle,Size=bytes};
        _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,0,0,null,1,in mapped,0,null);
        Submit();
        byte[] data = ReadPipelineBuffer(staging, checked((int)bytes));
        if (bytesPerPixel == 16) return MemoryMarshal.Cast<byte, float>(data).ToArray();
        var halves = MemoryMarshal.Cast<byte, Half>(data);
        var floats = new float[halves.Length];
        for (int i = 0; i < floats.Length; i++) floats[i] = (float)halves[i];
        return floats;
    }
}
#endif
