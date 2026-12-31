using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

unsafe sealed partial class Executor
{
    XrShading shading;
    GlTexture rateImage;
    ImageView densityView;
    uint rateWidth, rateHeight;

    // A single symmetric mask covers both eyes. The color and depth attachments stay full resolution.
    public void SetXrShading(XrShading next, uint width, uint height, uint viewMask)
    {
        if (next.Kind != 0 && (canvasSamples != 1 || g.WholePasses || CanvasScaler != null))
            throw new NotSupportedException("FFR requires direct single-sample primary rendering");
        if (next.Kind == 1 && rateImage != null && rateWidth == width && rateHeight == height &&
            shading.Level == next.Level && shading.Tile.Width == next.Tile.Width) return;
        if (rateImage != null) { Destroy(rateImage); rateImage = null; }
        shading = next;
        if (next.Kind == 0) return;
        uint layers = viewMask == 3 ? 2u : 1u;
        if (next.Kind == 2)
        {
            var view = g.CreateView(next.Density, layers == 1 ? ImageViewType.Type2D : ImageViewType.Type2DArray,
                Format.R8G8Unorm, ImageAspectFlags.ColorBit, 0, 1, 0, layers);
            densityView = view;
            g.Later(() => vk.DestroyImageView(g.Device, view, null));
            return;
        }
        rateWidth = width;
        rateHeight = height;
        uint tile = next.Tile.Width;
        uint w = (width + tile - 1) / tile, h = (height + tile - 1) / tile;
        var (image, memory) = g.CreateImage(ImageType.Type2D, Format.R8Uint, w, h, 1, 1, 1,
            ImageUsageFlags.FragmentShadingRateAttachmentBitKhr | ImageUsageFlags.TransferDstBit, 0);
        rateImage = new GlTexture { Img = image, Mem = memory };
        rateImage.View = g.CreateView(image, ImageViewType.Type2D, Format.R8Uint, ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        ulong offset = g.Staging.TryAlloc(checked(w * h));
        byte* values = g.Staging.Ptr + offset;
        float radius = next.Level switch { 1 => .88f, 2 => .70f, _ => .52f };
        for (uint y = 0; y < h; y++)
        for (uint x = 0; x < w; x++)
        {
            float dx = (2 * x + 1f) * tile / width - 1, dy = (2 * y + 1f) * tile / height - 1;
            // KHR byte stores log2(width) in bits 2-3, log2(height) in bits 0-1.
            values[y * w + x] = dx * dx + dy * dy <= radius * radius ? (byte)0 : (byte)5;
        }
        var barrier = new ImageMemoryBarrier {
            SType = StructureType.ImageMemoryBarrier, Image = image,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1),
            OldLayout = ImageLayout.Undefined, NewLayout = ImageLayout.TransferDstOptimal,
            DstAccessMask = AccessFlags.TransferWriteBit
        };
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, &barrier);
        var region = new BufferImageCopy { BufferOffset = offset, ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1), ImageExtent = new(w, h, 1) };
        vk.CmdCopyBufferToImage(g.Cmd, g.Staging.Buffer, image, ImageLayout.TransferDstOptimal, 1, &region);
        barrier.OldLayout = ImageLayout.TransferDstOptimal;
        barrier.NewLayout = ImageLayout.FragmentShadingRateAttachmentOptimalKhr;
        barrier.SrcAccessMask = AccessFlags.TransferWriteBit;
        barrier.DstAccessMask = AccessFlags.FragmentShadingRateAttachmentReadBitKhr;
        vk.CmdPipelineBarrier(g.Cmd, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShadingRateAttachmentBitKhr, 0, 0, null, 0, null, 1, &barrier);
    }

    byte ShadingFor(int framebuffer) => framebuffer == 0 && DefaultColor.External ? shading.Kind : (byte)0;

    void BeginShadedRendering(RenderingInfo* info)
    {
        var rate = new RenderingFragmentShadingRateAttachmentInfoKHR();
        var density = new RenderingFragmentDensityMapAttachmentInfoEXT();
        switch (ShadingFor(drawFb))
        {
            case 1:
                rate.SType = StructureType.RenderingFragmentShadingRateAttachmentInfoKhr;
                rate.ImageView = rateImage.View;
                rate.ImageLayout = ImageLayout.FragmentShadingRateAttachmentOptimalKhr;
                rate.ShadingRateAttachmentTexelSize = shading.Tile;
                info->PNext = &rate;
                break;
            case 2:
                density.SType = StructureType.RenderingFragmentDensityMapAttachmentInfoExt;
                density.ImageView = densityView;
                density.ImageLayout = ImageLayout.FragmentDensityMapOptimalExt;
                info->PNext = &density;
                break;
        }
        vk.CmdBeginRendering(g.Cmd, info);
    }
}
