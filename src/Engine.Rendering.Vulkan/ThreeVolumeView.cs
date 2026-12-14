using System.Numerics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const string VolumeBackground = "three-volume-background";
    private bool _mayResolveVolume, _recordingVolume;
    private RenderViewTarget? _volumeView;

    // Only the glass reads this resolve. The main color, object IDs, depth and
    // ordinary opaqueColor reads still come from the original single-sample pass.
    private RenderViewTarget CreateVolumeView()
    {
        var target = new RenderViewTarget(new(VolumeBackground, (int)_renderWidth, (int)_renderHeight,
            RenderViewColorFormat.Rgba16Float, false, 0, 0, false, Msaa: RenderMsaaSamples.Four));
        try
        {
            CreateMultisampleViewImages(target, null, volume: true);
            var image = target.Raster!;
            if (image.MipLevels > 1)
            {
                // Resolve directly to the first level of the sampled chain.
                var view = new ImageViewCreateInfo
                {
                    SType = StructureType.ImageViewCreateInfo, Image = image.Handle, ViewType = ImageViewType.Type2D,
                    Format = image.Format, SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1)
                };
                Check(_vk.CreateImageView(_device, in view, null, out var attachment), "CreateVolumeAttachment");
                image.AttachmentView = attachment;
                Created();
            }
            CreateMultisampleViewFramebuffer(target);
            return target;
        }
        catch
        {
            DestroyRenderViewTarget(target);
            throw;
        }
    }

    private void DestroyVolumeView()
    {
        if (_volumeView is null) return;
        DestroyRenderViewTarget(_volumeView);
        _volumeView = null;
    }

    private void RecordVolumeView(ForwardFrameInput input, ShadowTarget frame, List<ForwardInstance> instances,
        ref int draws, ref int instanceDraws)
    {
        var view = _volumeView!;
        if (input.Scene.EnvironmentBackground is not null) PrepareMultisampleViewBackground(view);
        var clear = input.Scene.Camera.ClearColor ?? new Vector4(.02f, .025f, .04f, 1);
        ClearValue* values = stackalloc ClearValue[2];
        values[0] = new() { Color = new ClearColorValue(clear.X, clear.Y, clear.Z, clear.W) };
        values[1] = new() { DepthStencil = new(1, 0) };
        var pass = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = view.Pass, Framebuffer = view.Framebuffer,
            RenderArea = new(new(0, 0), new(_renderWidth, _renderHeight)), ClearValueCount = 2, PClearValues = values
        };
        BeginRasterWork();
        int first = draws;
        _vk.CmdBeginRenderPass(_command, in pass, SubpassContents.Inline);
        Viewport(_renderWidth, _renderHeight);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, _pipelineLayout, 0, 1, in frame.Set, 0, null);
        _boundForwardShadowSets = default;
        // Use the main selection, frame and instance streams. Only the raster
        // pipeline and framebuffer differ. No UI, transparent draws or post.
        _recordingVolume = true;
        try
        {
            RecordForwardMaterials(input, frame, instances, ForwardMaterialBlend.Opaque, ref draws, ref instanceDraws);
            RecordSceneEnvironmentBackground(input.Scene, frame.Set, ref draws);
        }
        finally
        {
            _recordingVolume = false;
            _boundForwardShadowSets = default;
        }
        _vk.CmdEndRenderPass(_command);
        EndRasterWork(VolumeBackground, draws - first);
        var image = view.Raster!;
        if (image.MipLevels <= 1) return;
        Transition(image, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
            AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferWriteBit | AccessFlags.TransferReadBit);
        RecordLinearMips(image);
    }

    private void ApplyVolumeBarrier(GraphBarrier barrier)
    {
        var image = _volumeView!.Raster!;
        var before = Layout(barrier.OldLayout);
        var src = Stage(barrier.SourceStage);
        var access = Mask(barrier.SourceMask);
        if (barrier.NextAccess == "sampled-read" && image.MipLevels > 1)
        {
            // The resolve wrote level 0 and the blits wrote all remaining levels.
            before = ImageLayout.TransferDstOptimal;
            src |= PipelineStageFlags.TransferBit;
            access |= AccessFlags.TransferWriteBit | AccessFlags.TransferReadBit;
        }
        else if (barrier.NextAccess == "color-write")
        {
            // Previous frames may still be sampling the shared chain.
            src |= PipelineStageFlags.FragmentShaderBit;
        }
        var dst = Stage(barrier.DestinationStage);
        var next = Mask(barrier.DestinationMask);
        Transition(image, before, Layout(barrier.NewLayout), src, dst, access, next);
        NoteBarrier(barrier, image.Handle.Handle, 0, (uint)src, (uint)dst, (uint)access, (uint)next, "vkCmdPipelineBarrier-image");
    }
}
