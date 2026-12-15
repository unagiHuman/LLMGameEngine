using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Numeric targets, histories and the display pack use the storage ABI.
    private RenderPass _fullscreenPass;
    private Framebuffer _fullscreenFramebuffer;
    private SpirvAsset? _fullscreenVertex;

    // Graph barriers describe the shared storage ABI. Include both stages for
    // resources that can be produced or consumed by a mixture of these passes.
    private PipelineStageFlags EffectStage(string stage) =>
        stage == "compute" && _fullscreenPass.Handle != 0
            ? PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit : Stage(stage);

    private Pipeline CreateFullscreenPipeline(EffectStep step, SpirvAsset fragment, PipelineLayout layout)
    {
        if (_fullscreenPass.Handle == 0)
        {
            _vk.GetPhysicalDeviceFeatures(_physical, out var features);
            if (!features.FragmentStoresAndAtomics)
                throw new RenderContractException("THREE_FULLSCREEN_FRAGMENT_STORES",
                    "Fullscreen ShaderMaterial requires Vulkan fragmentStoresAndAtomics.");
            var subpass = new SubpassDescription { PipelineBindPoint = PipelineBindPoint.Graphics };
            var create = new RenderPassCreateInfo
            {
                SType = StructureType.RenderPassCreateInfo, SubpassCount = 1, PSubpasses = &subpass
            };
            Check(_vk.CreateRenderPass(_device, in create, null, out _fullscreenPass), "CreateFullscreenPass");
            Created();
            // No attachments consume memory. The render area and viewport bound
            // each draw, even for an odd extent or a resized intermediate mip.
            _vk.GetPhysicalDeviceProperties(_physical, out var properties);
            var framebuffer = new FramebufferCreateInfo
            {
                SType = StructureType.FramebufferCreateInfo, RenderPass = _fullscreenPass, Layers = 1,
                Width = properties.Limits.MaxFramebufferWidth, Height = properties.Limits.MaxFramebufferHeight
            };
            Check(_vk.CreateFramebuffer(_device, in framebuffer, null, out _fullscreenFramebuffer), "CreateFullscreenFramebuffer");
            Created();
        }
        _fullscreenVertex ??= _ownedMsaaShaders?.Vertex ?? ReadSceneEnvironmentShader(ForwardMsaaShaderProducts.VertexName, 0);
        var pass = CreateFullscreenTarget(step) ? _fullscreenColorPass : _fullscreenPass;
        return Pipeline(_fullscreenVertex, fragment, pass, layout, false, false, sceneBackground: true);
    }

    private void DrawFullscreen(Pipeline pipeline, PipelineLayout layout, DescriptorSet set, EffectParameters parameters,
        FullscreenTarget? target = null)
    {
        if (target is not null)
        {
            target.Drawn = true;
            target.Pending = target.ImageOnly && _activeColorSchedule is null && _targetCopies[target.Id].Count == 1;
            if (target.Pending) parameters.Mode = ColorShaderAuthoring.ColorAttachmentMode;
            if (RecordingGpuWork) MarkGpuInterval((target.Pending ? "image-only/" : "image-and-buffer/") + target.Id);
        }
        var begin = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = target is null ? _fullscreenPass : _fullscreenColorPass,
            Framebuffer = target?.Frame ?? _fullscreenFramebuffer,
            RenderArea = new(default, new(parameters.OutWidth, parameters.OutHeight))
        };
        _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline);
        Viewport(parameters.OutWidth, parameters.OutHeight);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(EffectParameters), &parameters);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
        _vk.CmdEndRenderPass(_command);
    }

    private void DestroyFullscreenPass()
    {
        DestroyFullscreenTargets();
        if (_fullscreenFramebuffer.Handle != 0)
        {
            _vk.DestroyFramebuffer(_device, _fullscreenFramebuffer, null);
            _fullscreenFramebuffer = default;
            Destroyed();
        }
        if (_fullscreenPass.Handle != 0)
        {
            _vk.DestroyRenderPass(_device, _fullscreenPass, null);
            _fullscreenPass = default;
            Destroyed();
        }
    }
}
