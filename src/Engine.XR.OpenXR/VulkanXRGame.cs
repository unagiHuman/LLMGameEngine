using Engine.Rendering.Vulkan;
using Silk.NET.Vulkan;

namespace Engine.XR.OpenXR;

/// <summary>Native Vulkan game. RecordEye runs inside dynamic rendering on the acquired OpenXR image.</summary>
public abstract class VulkanXRGame : IXRMultiviewApplication
{
    int eye = -1;
    XRCamera camera, second;
    /// <summary>Opt in only with a ViewMask=3 pipeline and per-view shaders using ViewIndex.</summary>
    public virtual bool SupportsMultiview => false;
    public virtual void RecordStereo(Vk vk, Device device, CommandBuffer commands, XRCamera left, XRCamera right)
        => throw new NotSupportedException();
    void IXRMultiviewApplication.RenderStereo(XRCamera left, XRCamera right)
    {
        eye = 0;
        camera = left;
        second = right;
    }
    int frames, draws;

    public abstract void Update(XRFrame frame);
    public virtual void Blur() { }
    public virtual void Initialize(ForwardRenderer renderer) { }
    public virtual void Shutdown() { }
    public virtual void Capture(int index, int width, int height, byte[] rgba) { }
    public virtual string Status() => $"{{\"native\":true,\"frames\":{frames},\"draws\":{draws}}}";
    public abstract void RecordEye(Vk vk, Device device, CommandBuffer commands, int index, XRCamera view);
    public ForwardFrameRecorder CreateRecorder(string[] extensions) => new Recorder(this, extensions);
    void IXRGame.RenderEye(int index, XRCamera view)
    {
        eye = index;
        camera = view;
    }

    sealed unsafe class Recorder(VulkanXRGame game, string[] extensions) : ForwardFrameRecorder
    {
        ImageView imageView;
        internal override ForwardRecorderDeviceRequest DeviceRequest { get; } = new("OpenXR", true, false, false, extensions, true);
        internal override bool OwnsWholeFrame => true;
        internal override void Attach(ForwardRenderer renderer) { }
        internal override void Record(ForwardRenderer renderer, in ForwardRecorderFrame frame)
        {
            if (game.eye < 0) return;
            var vk = renderer.RecorderVk;
            var device = renderer.RecorderDevice;
            bool stereo = frame.ViewMask == 3;
            var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, stereo ? 2u : 1u);
            var ci = new ImageViewCreateInfo
            {
                SType = StructureType.ImageViewCreateInfo,
                ViewType = stereo ? ImageViewType.Type2DArray : ImageViewType.Type2D,
                Image = frame.Output,
                Format = frame.Format,
                SubresourceRange = range
            };
            var result = vk.CreateImageView(device, &ci, null, out imageView);
            if (result != Result.Success) throw new InvalidOperationException("OpenXR image view: " + result);
            var barrier = new ImageMemoryBarrier
            {
                SType = StructureType.ImageMemoryBarrier,
                Image = frame.Output,
                SubresourceRange = range,
                SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
                DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
                OldLayout = frame.OutputLayout,
                NewLayout = ImageLayout.ColorAttachmentOptimal,
                DstAccessMask = AccessFlags.ColorAttachmentWriteBit
            };
            vk.CmdPipelineBarrier(frame.Command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.ColorAttachmentOutputBit, 0, 0, null, 0, null, 1, &barrier);
            var attachment = new RenderingAttachmentInfo
            {
                SType = StructureType.RenderingAttachmentInfo,
                ImageView = imageView,
                ImageLayout = ImageLayout.ColorAttachmentOptimal,
                LoadOp = AttachmentLoadOp.Clear,
                StoreOp = AttachmentStoreOp.Store,
                ClearValue = new ClearValue(color: new ClearColorValue(.008f, .018f, .035f, 1f))
            };
            var info = new RenderingInfo
            {
                SType = StructureType.RenderingInfo,
                LayerCount = 1,
                ViewMask = frame.ViewMask,
                RenderArea = new(default, new(frame.Width, frame.Height)),
                ColorAttachmentCount = 1,
                PColorAttachments = &attachment
            };
            vk.CmdBeginRendering(frame.Command, &info);
            try
            {
                if (stereo) game.RecordStereo(vk, device, frame.Command, game.camera, game.second);
                else game.RecordEye(vk, device, frame.Command, game.eye, game.camera);
                if (game.eye == 0) game.frames++;
                game.draws += stereo ? 2 : 1;
            }
            finally { vk.CmdEndRendering(frame.Command); game.eye = -1; }
        }
        internal override void Complete(ForwardRenderer renderer, int slot)
        {
            if (imageView.Handle != 0) renderer.RecorderVk.DestroyImageView(renderer.RecorderDevice, imageView, null);
            imageView = default;
        }
        internal override void Detach(ForwardRenderer renderer) => Complete(renderer, -1);
    }
}
