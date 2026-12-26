using Silk.NET.Core.Native;
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

/// <summary>How a page's canvas with fewer pixels than the screen is enlarged. The page draws nothing for it and gives no motion.</summary>
public enum CanvasUpscale
{
    /// <summary>Evenly, as a browser does.</summary>
    Linear,
    /// <summary>Along the edges of the picture, then sharpened: AMD FidelityFX Super Resolution 1. It looks at this one picture only,
    /// so nothing smears; what was too thin to be drawn does not come back. For finished pictures (tone mapped, sRGB), up to twice each way.</summary>
    Fsr1,
}

// Two passes into the engine output (Shaders/canvas-upscale.slang). Made when it is first needed, in the frame that needs it.
unsafe sealed class CanvasUpscaler : IDisposable {
    readonly Gpu g; readonly Vk vk; readonly float sharp;
    DescriptorSetLayout set; PipelineLayout layout; Sampler sampler; Pipeline easu, rcas;
    Image between, target; DeviceMemory memory; ImageView betweenView, targetView; uint width, height;
    struct Parameters { public float InW, InH, OutW, OutH, Sharp; }

    /// <param name="sharpness">0..1: how far RCAS goes, in the two stops below its full strength.</param>
    public CanvasUpscaler(Gpu gpu, float sharpness) { g = gpu; vk = gpu.vk; sharp = MathF.Pow(2, -2 * (1 - sharpness)); }

    void Make() {
        var sci = new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo, AddressModeU = SamplerAddressMode.ClampToEdge, AddressModeV = SamplerAddressMode.ClampToEdge, AddressModeW = SamplerAddressMode.ClampToEdge };
        Sampler s; Gpu.Check(vk.CreateSampler(g.Device, &sci, null, &s)); sampler = s;
        var binding = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = DescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = ShaderStageFlags.FragmentBit };
        var dci = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, Flags = DescriptorSetLayoutCreateFlags.PushDescriptorBitKhr, BindingCount = 1, PBindings = &binding };
        DescriptorSetLayout d; Gpu.Check(vk.CreateDescriptorSetLayout(g.Device, &dci, null, &d)); set = d;
        var range = new PushConstantRange(ShaderStageFlags.FragmentBit, 0, (uint)sizeof(Parameters));
        var lci = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &d, PushConstantRangeCount = 1, PPushConstantRanges = &range };
        PipelineLayout l; Gpu.Check(vk.CreatePipelineLayout(g.Device, &lci, null, &l)); layout = l;
        var vertex = Module("vert"); easu = MakePipeline(vertex, "easu"); rcas = MakePipeline(vertex, "rcas"); vk.DestroyShaderModule(g.Device, vertex, null);
    }
    ShaderModule Module(string name) {
        using var stream = typeof(CanvasUpscaler).Assembly.GetManifestResourceStream($"llmge/canvas-upscale.{name}.spv") ?? throw new Exception("CANVAS_UPSCALE_SHADER_MISSING: " + name);
        var code = new byte[stream.Length]; stream.ReadExactly(code);
        fixed (byte* p = code) {
            var ci = new ShaderModuleCreateInfo { SType = StructureType.ShaderModuleCreateInfo, CodeSize = (nuint)code.Length, PCode = (uint*)p };
            ShaderModule m; Gpu.Check(vk.CreateShaderModule(g.Device, &ci, null, &m)); return m;
        }
    }
    Pipeline MakePipeline(ShaderModule vertex, string name) {
        var fragment = Module(name); var entry = SilkMarshal.StringToPtr("main");
        try {
            var stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.VertexBit, Module = vertex, PName = (byte*)entry };
            stages[1] = new() { SType = StructureType.PipelineShaderStageCreateInfo, Stage = ShaderStageFlags.FragmentBit, Module = fragment, PName = (byte*)entry };
            var vi = new PipelineVertexInputStateCreateInfo { SType = StructureType.PipelineVertexInputStateCreateInfo };
            var ia = new PipelineInputAssemblyStateCreateInfo { SType = StructureType.PipelineInputAssemblyStateCreateInfo, Topology = PrimitiveTopology.TriangleList };
            var vp = new PipelineViewportStateCreateInfo { SType = StructureType.PipelineViewportStateCreateInfo, ViewportCount = 1, ScissorCount = 1 };
            var rs = new PipelineRasterizationStateCreateInfo { SType = StructureType.PipelineRasterizationStateCreateInfo, PolygonMode = PolygonMode.Fill, LineWidth = 1, CullMode = CullModeFlags.None };
            var ms = new PipelineMultisampleStateCreateInfo { SType = StructureType.PipelineMultisampleStateCreateInfo, RasterizationSamples = SampleCountFlags.Count1Bit };
            var write = new PipelineColorBlendAttachmentState { ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit | ColorComponentFlags.BBit | ColorComponentFlags.ABit };
            var cb = new PipelineColorBlendStateCreateInfo { SType = StructureType.PipelineColorBlendStateCreateInfo, AttachmentCount = 1, PAttachments = &write };
            var dyn = stackalloc DynamicState[] { DynamicState.Viewport, DynamicState.Scissor };
            var dy = new PipelineDynamicStateCreateInfo { SType = StructureType.PipelineDynamicStateCreateInfo, DynamicStateCount = 2, PDynamicStates = dyn };
            var format = Format.R8G8B8A8Unorm;
            var ri = new PipelineRenderingCreateInfo { SType = StructureType.PipelineRenderingCreateInfo, ColorAttachmentCount = 1, PColorAttachmentFormats = &format };
            var ci = new GraphicsPipelineCreateInfo { SType = StructureType.GraphicsPipelineCreateInfo, PNext = &ri, StageCount = 2, PStages = stages, PVertexInputState = &vi, PInputAssemblyState = &ia,
                PViewportState = &vp, PRasterizationState = &rs, PMultisampleState = &ms, PColorBlendState = &cb, PDynamicState = &dy, Layout = layout };
            return g.CreatePipeline(&ci);
        }
        finally { SilkMarshal.Free(entry); vk.DestroyShaderModule(g.Device, fragment, null); }
    }

    // Views and the picture between the passes, for this output. The ones before may still be read by an earlier frame.
    void Fit(Image output, uint w, uint h) {
        if (output.Handle == target.Handle && w == width && h == height) return;
        var (view, old, oldMemory, oldView) = (targetView, between, memory, betweenView);
        if (view.Handle != 0) g.Later(() => vk.DestroyImageView(g.Device, view, null));
        target = output; targetView = g.CreateView(output, ImageViewType.Type2D, Format.R8G8B8A8Unorm, ImageAspectFlags.ColorBit, 0, 1, 0, 1);
        if (w == width && h == height) return;
        if (old.Handle != 0) g.Later(() => Free(old, oldMemory, oldView));
        (width, height) = (w, h);
        (between, memory) = g.CreateImage(ImageType.Type2D, Format.R8G8B8A8Unorm, w, h, 1, 1, 1, ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit, 0);
        betweenView = g.CreateView(between, ImageViewType.Type2D, Format.R8G8B8A8Unorm, ImageAspectFlags.ColorBit, 0, 1, 0, 1);
    }
    void Free(Image image, DeviceMemory m, ImageView view) { vk.DestroyImageView(g.Device, view, null); vk.DestroyImage(g.Device, image, null); g.FreeMemory(m); }

    /// <summary>canvas: in General, its writes finished. The output, whatever it held, ends in ColorAttachmentOptimal.</summary>
    public void Record(ImageView canvas, int canvasWidth, int canvasHeight, Image output, uint w, uint h) {
        if (easu.Handle == 0) Make();
        Fit(output, w, h);
        var p = new Parameters { InW = canvasWidth, InH = canvasHeight, OutW = w, OutH = h, Sharp = sharp };
        Barrier(between, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.AllCommandsBit, AccessFlags.MemoryWriteBit, PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.ColorAttachmentWriteBit);
        Pass(easu, canvas, ImageLayout.General, betweenView, p);
        Barrier(between, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal, PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.ColorAttachmentWriteBit, PipelineStageFlags.FragmentShaderBit, AccessFlags.ShaderReadBit);
        Barrier(output, ImageLayout.Undefined, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.AllCommandsBit, AccessFlags.MemoryWriteBit, PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.ColorAttachmentWriteBit);
        p.InW = w; p.InH = h; Pass(rcas, betweenView, ImageLayout.ShaderReadOnlyOptimal, targetView, p);
        Barrier(output, ImageLayout.ColorAttachmentOptimal, ImageLayout.ColorAttachmentOptimal, PipelineStageFlags.ColorAttachmentOutputBit, AccessFlags.ColorAttachmentWriteBit, PipelineStageFlags.AllCommandsBit, AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit);
    }
    void Barrier(Image image, ImageLayout from, ImageLayout to, PipelineStageFlags before, AccessFlags wrote, PipelineStageFlags after, AccessFlags uses) {
        var b = new ImageMemoryBarrier { SType = StructureType.ImageMemoryBarrier, OldLayout = from, NewLayout = to, Image = image, SubresourceRange = new(ImageAspectFlags.ColorBit, 0, 1, 0, 1),
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored, SrcAccessMask = wrote, DstAccessMask = uses };
        vk.CmdPipelineBarrier(g.Cmd, before, after, 0, 0, null, 0, null, 1, &b);
    }
    void Pass(Pipeline pipeline, ImageView from, ImageLayout fromLayout, ImageView to, Parameters p) {
        var area = new Rect2D(default, new(width, height)); var view = new Viewport(0, 0, width, height, 0, 1);
        var color = new RenderingAttachmentInfo { SType = StructureType.RenderingAttachmentInfo, ImageView = to, ImageLayout = ImageLayout.ColorAttachmentOptimal, LoadOp = AttachmentLoadOp.DontCare, StoreOp = AttachmentStoreOp.Store };
        var ri = new RenderingInfo { SType = StructureType.RenderingInfo, RenderArea = area, LayerCount = 1, ColorAttachmentCount = 1, PColorAttachments = &color };
        vk.CmdBeginRendering(g.Cmd, &ri);
        vk.CmdBindPipeline(g.Cmd, PipelineBindPoint.Graphics, pipeline); vk.CmdSetViewport(g.Cmd, 0, 1, &view); vk.CmdSetScissor(g.Cmd, 0, 1, &area);
        var image = new DescriptorImageInfo(sampler, from, fromLayout);
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &image };
        g.PushDescriptors(layout, 1, &write);
        vk.CmdPushConstants(g.Cmd, layout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(Parameters), &p);
        vk.CmdDraw(g.Cmd, 3, 1, 0, 0); vk.CmdEndRendering(g.Cmd);
    }
    /// <summary>The GPU has finished with it.</summary>
    public void Dispose() {
        if (targetView.Handle != 0) vk.DestroyImageView(g.Device, targetView, null);
        if (between.Handle != 0) Free(between, memory, betweenView);
        foreach (var x in new[] { easu, rcas }) if (x.Handle != 0) vk.DestroyPipeline(g.Device, x, null);
        if (layout.Handle != 0) vk.DestroyPipelineLayout(g.Device, layout, null);
        if (set.Handle != 0) vk.DestroyDescriptorSetLayout(g.Device, set, null);
        if (sampler.Handle != 0) vk.DestroySampler(g.Device, sampler, null);
        targetView = default; between = default; easu = rcas = default; layout = default; set = default; sampler = default;
    }
}
