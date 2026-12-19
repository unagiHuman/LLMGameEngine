using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Views of one interrupted target have distinct camera uniforms and may
    // publish different resolved images. Their raster samples stay in place.
    private readonly record struct ThreeViewLayout(string Group, int Count, int Readers, bool Resume, int PreviousReaders);
    private readonly record struct ThreeViewKey(string Group, int Width, int Height, Format Format,
        SampleCountFlags Samples, int Count);

    private sealed class ThreeViewImages(ThreeViewKey key)
    {
        internal readonly ThreeViewKey Key = key;
        internal readonly NativeImage[] Images = new NativeImage[key.Count + 1];
        internal int References;
        internal ulong Bytes;
    }

    private readonly Dictionary<ThreeViewKey, ThreeViewImages> _threeViewImages = [];

    private static ThreeViewLayout ThreeLayout(RenderView2D view, RenderViews views)
    {
        if (view.AttachmentGroup is not { } group) return default;
        int previous = 0;
        if (view.Resume && view.Msaa == RenderMsaaSamples.Disabled)
        {
            RenderView2D? prior = null;
            for (int i = 0; i < views.Views.Count && views.Views[i].Id != view.Id; i++)
                if (views.Views[i].AttachmentGroup == group) prior = views.Views[i];
            previous = ReaderMask(prior ?? throw new InvalidOperationException("Missing previous attachment"), views);
        }
        return new(group, view.ColorCount, ReaderMask(view, views), view.Resume, previous);
    }

    private static int ReaderMask(RenderView2D view, RenderViews views)
    {
        int mask = 0;
        void Read(RenderViewPlane plane, int index)
        {
            if (plane == RenderViewPlane.Depth) index = view.ColorCount;
            else if ((uint)index >= view.ColorCount) throw new RenderContractException("THREE_VIEW_ATTACHMENT");
            mask |= 1 << index;
        }
        // Indexed loops: this runs for every view on every frame (ViewKey).
        for (int i = 0; i < views.MaterialInputs.Count; i++)
        {
            var input = views.MaterialInputs[i];
            if (input.ViewId == view.Id && !input.UseFallback) Read(input.Plane, input.ColorIndex);
        }
        for (int i = 0; i < views.PostInputs.Count; i++)
        {
            var input = views.PostInputs[i];
            if (input.ViewId == view.Id && !input.UseFallback) Read(input.Plane, input.ColorIndex);
        }
        return mask;
    }

    private static uint ThreeColorSlot(int index) => index == 0 ? 0 : RasterOutputBase + (uint)index - 1;

    private void CreateThreeView(RenderViewTarget target)
    {
        var key = target.Key;
        var layout = key.Attachments;
        var samples = key.Msaa == RenderMsaaSamples.Disabled ? SampleCountFlags.Count1Bit : (SampleCountFlags)key.Msaa;
        var format = ViewResolveFor(key).Color;
        int count = layout.Count;
        uint slots = ThreeColorSlot(count - 1) + 1;
        if (count is < 1 or > 4 || format == Format.Undefined || !_viewRenderPass2 ||
            count > 1 && (!_independentBlendEnabled || slots > _deviceLimits.MaxColorAttachments ||
                slots > _deviceLimits.MaxFragmentOutputAttachments))
            throw new RenderContractException("THREE_VIEW_ATTACHMENTS", $"View {key.Id} requires Vulkan 1.2 and {slots} color slots.");
        bool depthRead = (layout.Readers & (1 << count)) != 0;
        if (depthRead && samples != SampleCountFlags.Count1Bit)
        {
            var modes = new PhysicalDeviceDepthStencilResolveProperties { SType = StructureType.PhysicalDeviceDepthStencilResolveProperties };
            var properties = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &modes };
            _vk.GetPhysicalDeviceProperties2(_physical, &properties);
            if ((modes.SupportedDepthResolveModes & ResolveModeFlags.SampleZeroBit) == 0)
                throw new RenderContractException("TARGET_RENDER_VIEW_DEPTH_RESOLVE", key.Id);
        }
        var owner = new ThreeViewKey(layout.Group, key.Width, key.Height, format, samples, count);
        bool allocate = !_threeViewImages.TryGetValue(owner, out var shared);
        if (allocate) _threeViewImages.Add(owner, shared = new(owner));
        target.Shared = shared!;
        shared!.References++;
        var published = target.Published = new NativeImage?[count + 1];
        var resolve = target.Resolve = new(format, samples, depthRead, count, layout.Readers, layout.Resume, layout.PreviousReaders);
        target.Pass = MultisampleViewPass(resolve);
        ImageView* views = stackalloc ImageView[10];
        uint total = (uint)count + 1;
        for (int i = 0; i <= count; i++)
        {
            bool depth = i == count;
            var imageFormat = depth ? _depthFormat : format;
            var usage = depth ? ImageUsageFlags.DepthStencilAttachmentBit : ImageUsageFlags.ColorAttachmentBit;
            var aspect = depth ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;
            NativeImage Make(SampleCountFlags n)
            {
                var flags = n == SampleCountFlags.Count1Bit ? usage | ImageUsageFlags.SampledBit : usage;
                RequireViewImage(key, imageFormat, flags, n);
                return Image((uint)key.Width, (uint)key.Height, imageFormat, flags, aspect, samples: n,
                    memoryKind: RenderMemoryKind.AuthorTargets);
            }
            if (allocate)
            {
                shared.Images[i] = Make(samples);
                shared.Bytes += shared.Images[i].Allocation;
            }
            views[i] = shared.Images[i].AttachmentView;
            if ((layout.Readers & (1 << i)) == 0) continue;
            if (samples == SampleCountFlags.Count1Bit) published[i] = shared.Images[i];
            else
            {
                var image = published[i] = Make(SampleCountFlags.Count1Bit);
                views[total++] = image.AttachmentView;
            }
        }
        var framebuffer = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo, RenderPass = target.Pass, AttachmentCount = total,
            PAttachments = views, Width = (uint)key.Width, Height = (uint)key.Height, Layers = 1
        };
        CandidateCheck(_vk.CreateFramebuffer(_device, in framebuffer, null, out target.Framebuffer), "CreateThreeFramebuffer");
        Created();
    }

    private RenderPass CreateThreeViewPass(ViewResolve resolve)
    {
        int count = resolve.ColorCount;
        var descriptions = stackalloc AttachmentDescription2[10];
        var colors = stackalloc AttachmentReference2[6];
        var results = stackalloc AttachmentReference2[6];
        for (int i = 0; i < 6; i++) colors[i] = results[i] = MsaaColorReference(Vk.AttachmentUnused);
        uint total = (uint)count + 1;
        bool multi = resolve.Samples != SampleCountFlags.Count1Bit;
        var depth = MsaaDepthReference((uint)count);
        AttachmentReference2 depthResult = default;
        for (int i = 0; i <= count; i++)
        {
            bool isDepth = i == count;
            var layout = isDepth ? ImageLayout.DepthStencilAttachmentOptimal : ImageLayout.ColorAttachmentOptimal;
            var attachment = new AttachmentDescription2
            {
                SType = StructureType.AttachmentDescription2, Format = isDepth ? _depthFormat : resolve.Color,
                Samples = resolve.Samples, InitialLayout = resolve.Resume ? layout : ImageLayout.Undefined, FinalLayout = layout,
                LoadOp = resolve.Resume ? AttachmentLoadOp.Load : AttachmentLoadOp.Clear, StoreOp = AttachmentStoreOp.Store,
                StencilLoadOp = AttachmentLoadOp.DontCare, StencilStoreOp = AttachmentStoreOp.DontCare
            };
            if ((resolve.PreviousReaders & (1 << i)) != 0)
                attachment.InitialLayout = isDepth ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.ShaderReadOnlyOptimal;
            descriptions[i] = attachment;
            if (!isDepth) colors[ThreeColorSlot(i)] = MsaaColorReference((uint)i);
            if (!multi || (resolve.Readers & (1 << i)) == 0) continue;
            attachment.Samples = SampleCountFlags.Count1Bit;
            attachment.InitialLayout = ImageLayout.Undefined;
            attachment.LoadOp = AttachmentLoadOp.DontCare;
            descriptions[total] = attachment;
            if (isDepth) depthResult = MsaaDepthReference(total);
            else results[ThreeColorSlot(i)] = MsaaColorReference(total);
            total++;
        }
        var depthResolve = new SubpassDescriptionDepthStencilResolve
        {
            SType = StructureType.SubpassDescriptionDepthStencilResolve, DepthResolveMode = ResolveModeFlags.SampleZeroBit,
            PDepthStencilResolveAttachment = &depthResult
        };
        var subpass = new SubpassDescription2
        {
            SType = StructureType.SubpassDescription2, PipelineBindPoint = PipelineBindPoint.Graphics,
            PNext = multi && resolve.Depth ? &depthResolve : null, PDepthStencilAttachment = &depth,
            ColorAttachmentCount = ThreeColorSlot(count - 1) + 1, PColorAttachments = colors,
            PResolveAttachments = multi && (resolve.Readers & ((1 << count) - 1)) != 0 ? results : null
        };
        const PipelineStageFlags writes = PipelineStageFlags.ColorAttachmentOutputBit |
            PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit;
        const AccessFlags stores = AccessFlags.ColorAttachmentWriteBit | AccessFlags.DepthStencilAttachmentWriteBit;
        var dependency = new SubpassDependency2
        {
            SType = StructureType.SubpassDependency2, SrcSubpass = Vk.SubpassExternal, DstSubpass = 0,
            SrcStageMask = writes | PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
            SrcAccessMask = stores | AccessFlags.ShaderReadBit,
            DstStageMask = writes, DstAccessMask = stores | AccessFlags.ColorAttachmentReadBit | AccessFlags.DepthStencilAttachmentReadBit
        };
        var create = new RenderPassCreateInfo2
        {
            SType = StructureType.RenderPassCreateInfo2, AttachmentCount = total, PAttachments = descriptions,
            SubpassCount = 1, PSubpasses = &subpass, DependencyCount = 1, PDependencies = &dependency
        };
        CandidateCheck(_vk.CreateRenderPass2(_device, in create, null, out var pass), "CreateThreeViewPass");
        Created();
        _multisampleViewPasses.Add(resolve, pass);
        return pass;
    }

    private void PublishThreeView(RenderViewTarget target, PipelineStageFlags readers)
    {
        for (int i = 0; i < target.Published!.Length; i++)
        {
            if (target.Published[i] is not { } image) continue;
            bool depth = i == target.Key.Attachments.Count;
            bool singleDepth = depth && target.Key.Msaa == RenderMsaaSamples.Disabled;
            Transition(image, depth ? ImageLayout.DepthStencilAttachmentOptimal : ImageLayout.ColorAttachmentOptimal,
                depth ? ImageLayout.DepthStencilReadOnlyOptimal : ImageLayout.ShaderReadOnlyOptimal,
                singleDepth ? PipelineStageFlags.EarlyFragmentTestsBit | PipelineStageFlags.LateFragmentTestsBit : PipelineStageFlags.ColorAttachmentOutputBit,
                readers, singleDepth ? AccessFlags.DepthStencilAttachmentWriteBit : AccessFlags.ColorAttachmentWriteBit, AccessFlags.ShaderReadBit);
        }
    }

    private void ReleaseThreeView(RenderViewTarget target)
    {
        if (target.Shared is not { } shared) return;
        if (target.Key.Msaa != RenderMsaaSamples.Disabled && target.Published is { } results)
            foreach (var image in results) if (image is not null) Free(image);
        if (--shared.References == 0)
        {
            _threeViewImages.Remove(shared.Key);
            foreach (var image in shared.Images) if (image is not null) Free(image);
        }
    }

    private void ClearThreeView(ThreeAttachmentClear clear, Rect2D area)
    {
        var planes = stackalloc ClearAttachment[5];
        uint count = 0;
        for (int i = 0; i < clear.Colors.Length; i++)
            if (clear.Colors[i] is { } c)
                planes[count++] = new(ImageAspectFlags.ColorBit, ThreeColorSlot(i),
                    new ClearValue { Color = new ClearColorValue(c.X, c.Y, c.Z, c.W) });
        if (clear.Depth) planes[count++] = new(ImageAspectFlags.DepthBit, 0, new ClearValue { DepthStencil = new(1, 0) });
        var rect = new ClearRect(area, 0, 1);
        if (count != 0) _vk.CmdClearAttachments(_command, count, planes, 1, in rect);
    }
}
