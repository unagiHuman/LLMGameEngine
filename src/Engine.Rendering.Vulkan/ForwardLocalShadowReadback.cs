using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _localShadowReadbackEnabled =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_DEPTH_READBACK") == "1";

    /// <summary>Read up to 4 MiB of native D32 or D16 bytes from a completed Forward light-shadow layer.
    /// Enable ENGINE_GPU_PROFILE_SHADOW_DEPTH_READBACK before creating the renderer.</summary>
    public byte[] ReadLocalShadowDepthRegion(int layer, int x, int y, int width, int height)
    {
        Own();
        if (!_localShadowReadbackEnabled || !_pipelineFrameAvailable || _gpuFrames.Count != 0 ||
            _activeLocalShadows is not { Image: { } image } target)
            throw new RenderContractException("FORWARD_SHADOW_READBACK_UNAVAILABLE");
        if (layer < 0 || layer >= target.Layers.Length || x < 0 || y < 0 || width <= 0 || height <= 0 ||
            (long)x + width > target.Layers[layer].Depth.LastDrawnSize.Width || (long)y + height > target.Layers[layer].Depth.LastDrawnSize.Height)
            throw new RenderContractException("FORWARD_SHADOW_READBACK_REGION");
        long bytes = (long)width * height * DepthBytes;
        if (bytes > 4 * 1024 * 1024) throw new RenderContractException("FORWARD_SHADOW_READBACK_BYTES");

        Wait();
        var readback = Buffer((ulong)bytes, BufferUsageFlags.TransferDstBit);
        try
        {
            const PipelineStageFlags readers = PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
            const PipelineStageFlags writers = PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
            Begin();
            Transition(image, ImageLayout.DepthStencilReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
                readers | writers, PipelineStageFlags.TransferBit,
                AccessFlags.ShaderReadBit | AccessFlags.DepthStencilAttachmentWriteBit, AccessFlags.TransferReadBit);
            var region = new BufferImageCopy
            {
                ImageSubresource = new(ImageAspectFlags.DepthBit, 0, (uint)layer, 1),
                ImageOffset = new(x, y, 0),
                ImageExtent = new((uint)width, (uint)height, 1)
            };
            _vk.CmdCopyImageToBuffer(_command, image.Handle, ImageLayout.TransferSrcOptimal, readback.Handle, 1, in region);
            Transition(image, ImageLayout.TransferSrcOptimal, ImageLayout.DepthStencilReadOnlyOptimal,
                PipelineStageFlags.TransferBit, readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
            var host = new BufferMemoryBarrier
            {
                SType = StructureType.BufferMemoryBarrier, Buffer = readback.Handle, Size = (ulong)bytes,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit
            };
            _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit,
                0, 0, null, 1, in host, 0, null);
            Submit();
            return ReadPipelineBuffer(readback, (int)bytes);
        }
        finally { if (!_poisoned) Free(readback); }
    }
}
