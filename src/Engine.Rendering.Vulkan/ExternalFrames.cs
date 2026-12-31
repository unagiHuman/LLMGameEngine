using Silk.NET.Vulkan;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.XR.OpenXR")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Quest.Simulator")]

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Flush initial page uploads or release the recorder's last borrowed view before destroying the chain.
    internal void DrawExternalFrame()
    {
        Own();
        if (!RecorderOwnsWholeFrame || HasPendingGpuFrames) throw new InvalidOperationException("Expected a synchronous recorder");
        Begin();
        RecordFrameRecorder(_color, true);
        Submit();
        CompleteSynchronousFrameRecorder();
    }

    // The OpenXR runtime owns this image. Only the optional final diagnostic frame is copied to the CPU.
    internal byte[]? DrawXrEye(Image image, uint width, uint height, Format format, bool capture, bool stereo = false, XrShading shading = default)
    {
        Own();
        if (!RecorderOwnsWholeFrame || HasPendingGpuFrames || image.Handle==0)
            throw new InvalidOperationException("Invalid external eye target");
        if (stereo && !XrMultiviewEnabled) throw new InvalidOperationException("Multiview was not enabled");
        uint layers = stereo ? 2u : 1u;
        int bytes = checked((int)(width * height * 4 * layers));
        var staging = capture ? Buffer((ulong)bytes, BufferUsageFlags.TransferDstBit) : null;
        try
        {
            Begin();
            _frameRecorder!.Record(this, new ForwardRecorderFrame(_command,-1,image,width,height,format,ImageLayout.Undefined,stereo ? 3u : 0u,shading));
            _recorderSynchronousPending=true;
            if(staging!=null)
            {
                var barrier=new ImageMemoryBarrier {
                    SType=StructureType.ImageMemoryBarrier, Image=image,
                    SubresourceRange=new(ImageAspectFlags.ColorBit,0,1,0,layers),
                    SrcQueueFamilyIndex=Vk.QueueFamilyIgnored,DstQueueFamilyIndex=Vk.QueueFamilyIgnored,
                    OldLayout=ImageLayout.ColorAttachmentOptimal,NewLayout=ImageLayout.TransferSrcOptimal,
                    SrcAccessMask=AccessFlags.MemoryWriteBit,DstAccessMask=AccessFlags.TransferReadBit
                };
                _vk.CmdPipelineBarrier(_command,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,0,0,null,0,null,1,&barrier);
                var copy=new BufferImageCopy{ ImageSubresource=new(ImageAspectFlags.ColorBit,0,0,layers),ImageExtent=new(width,height,1) };
                _vk.CmdCopyImageToBuffer(_command,image,ImageLayout.TransferSrcOptimal,staging.Handle,1,&copy);
                barrier.OldLayout=ImageLayout.TransferSrcOptimal;
                barrier.NewLayout=ImageLayout.ColorAttachmentOptimal;
                barrier.SrcAccessMask=AccessFlags.TransferReadBit;
                barrier.DstAccessMask=AccessFlags.ColorAttachmentReadBit|AccessFlags.ColorAttachmentWriteBit;
                _vk.CmdPipelineBarrier(_command,PipelineStageFlags.TransferBit,PipelineStageFlags.ColorAttachmentOutputBit,0,0,null,0,null,1,&barrier);
            }
            Submit();
            CompleteSynchronousFrameRecorder();
            if(staging==null)return null;
            void* mapped=null;
            Check(_vk.MapMemory(_device,staging.Memory,0,staging.Bytes,0,ref mapped),"XR readback");
            try { return new ReadOnlySpan<byte>(mapped,bytes).ToArray(); }
            finally { _vk.UnmapMemory(_device,staging.Memory); }
        }
        finally { if(staging!=null)Free(staging); }
    }
}
