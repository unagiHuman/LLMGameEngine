using Silk.NET.Vulkan;
unsafe sealed class Paint : IDisposable
{
    readonly Vk vk; readonly Device d; readonly Queue q; CommandPool pool; CommandBuffer cmd;
    static void Ok(Result r) { if (r != Result.Success) throw new Exception("vk " + r); }
    public Paint(Vk api, Device device, Queue queue, uint family)
    {
        vk = api; d = device; q = queue;
        var p = new CommandPoolCreateInfo { SType = StructureType.CommandPoolCreateInfo, QueueFamilyIndex = family, Flags = CommandPoolCreateFlags.ResetCommandBufferBit };
        Ok(vk.CreateCommandPool(d, &p, null, out pool));
        var alloc = new CommandBufferAllocateInfo { SType = StructureType.CommandBufferAllocateInfo, CommandPool = pool, CommandBufferCount = 1 };
        try { Ok(vk.AllocateCommandBuffers(d, &alloc, out cmd)); } catch { vk.DestroyCommandPool(d, pool, null); throw; }
    }
    public void Copy(Image src, ulong image, int eye, int width, int height)
    {
        var im = new Image(image); var c = cmd;
        Ok(vk.ResetCommandBuffer(c, 0));
        var b = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo };
        Ok(vk.BeginCommandBuffer(c, &b));
        var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        var barrier = new ImageMemoryBarrier
        {
            SType = StructureType.ImageMemoryBarrier,
            Image = im,
            SubresourceRange = range,
            SrcQueueFamilyIndex = uint.MaxValue,
            DstQueueFamilyIndex = uint.MaxValue,
            OldLayout = ImageLayout.Undefined,
            NewLayout = ImageLayout.TransferDstOptimal,
            DstAccessMask = AccessFlags.TransferWriteBit
        };
        vk.CmdPipelineBarrier(c, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &barrier);
        var read = barrier;
        read.Image = src; read.OldLayout = ImageLayout.ColorAttachmentOptimal; read.NewLayout = ImageLayout.TransferSrcOptimal;
        read.SrcAccessMask = AccessFlags.MemoryWriteBit; read.DstAccessMask = AccessFlags.TransferReadBit;
        vk.CmdPipelineBarrier(c, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &read);
        var layers = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1);
        var blit = new ImageBlit { SrcSubresource = layers, DstSubresource = layers };
        blit.SrcOffsets[0] = new(eye * 840, 0, 0); blit.SrcOffsets[1] = new((eye + 1) * 840, 880, 1);
        blit.DstOffsets[1] = new(width, height, 1);
        vk.CmdBlitImage(c, src, read.NewLayout, im, barrier.NewLayout, 1, &blit, Filter.Linear);
        read.OldLayout = read.NewLayout; read.NewLayout = ImageLayout.ColorAttachmentOptimal;
        read.SrcAccessMask = AccessFlags.TransferReadBit; read.DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit;
        vk.CmdPipelineBarrier(c, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit, 0, 0, null, 0, null, 1, &read);
        barrier.OldLayout = barrier.NewLayout; barrier.NewLayout = ImageLayout.ColorAttachmentOptimal;
        barrier.SrcAccessMask = AccessFlags.TransferWriteBit; barrier.DstAccessMask = AccessFlags.ColorAttachmentReadBit | AccessFlags.ColorAttachmentWriteBit;
        vk.CmdPipelineBarrier(c, PipelineStageFlags.TransferBit, PipelineStageFlags.ColorAttachmentOutputBit, 0, 0, null, 0, null, 1, &barrier);
        Ok(vk.EndCommandBuffer(c));
        var submit = new SubmitInfo { SType = StructureType.SubmitInfo, CommandBufferCount = 1, PCommandBuffers = &c };
        Ok(vk.QueueSubmit(q, 1, &submit, default)); Ok(vk.QueueWaitIdle(q));
    }
    public void Dispose() => vk.DestroyCommandPool(d, pool, null);
}
