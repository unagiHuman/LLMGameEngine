using Engine.Rendering;
using ScreenEffectState = Engine.Three.Addons.ScreenEffectState;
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
        var target = CreateFullscreenTarget(step);
        var pass = target?.Pass ?? _fullscreenPass;
        if (target?.BlendProgram is { } program)
        {
            bool ao = program == ScreenEffectState.AoBlend;
            string uniform = ao ? "aoOutput" : "modeInfo";
            if (step.Custom!.Uniforms.GetValueOrDefault(uniform) is not { Length: 4 })
                throw new RenderContractException("THREE_COMPOSER_UNIFORM", step.Id);
            var blend = ao
                ? new ForwardColorBlend(true, ForwardBlendFactor.DestinationColor, ForwardBlendFactor.Zero, ForwardBlendOperation.Add,
                    ForwardBlendFactor.DestinationAlpha, ForwardBlendFactor.Zero, ForwardBlendOperation.Add)
                : new ForwardColorBlend(true, ForwardBlendFactor.SourceAlpha, ForwardBlendFactor.OneMinusSourceAlpha, ForwardBlendOperation.Add,
                    ForwardBlendFactor.One, ForwardBlendFactor.OneMinusSourceAlpha, ForwardBlendOperation.Add);
            target.Blend = Pipeline(_fullscreenVertex, fragment, pass, layout, false, false, sceneBackground: true,
                rasterState: new(ForwardSide.Legacy, false, ColorBlend: blend));
        }
        return Pipeline(_fullscreenVertex, fragment, pass, layout, false, false, sceneBackground: true);
    }

    private void DrawFullscreen(Pipeline pipeline, PipelineLayout layout, DescriptorSet set, EffectParameters parameters,
        FullscreenTarget? target = null)
    {
        bool blend = false;
        if (target is not null)
        {
            target.Drawn = true;
            target.Pending = target.ImageOnly && _activeColorSchedule is null && _targetCopies[target.Id].Count == 1;
            if (target.Pending)
            {
                parameters.Mode = ColorShaderAuthoring.ColorAttachmentMode;
                if (target.BlendProgram is { } program)
                {
                    var mode = _colorUniformValues[target.Id][program == ScreenEffectState.AoBlend ? "aoOutput" : "modeInfo"];
                    blend = program switch
                    {
                        ScreenEffectState.AoBlend => mode[0] == 0,
                        ScreenEffectState.Bounce => mode[3] >= 0,
                        _ => mode[0] == 0 && mode[2] <= 0 && mode[3] >= 0
                    };
                    if (blend) parameters.Pad2 = -2; // base
                }
            }
            if (RecordingGpuWork) MarkGpuInterval((target.Pending ? "image-only/" : "image-and-buffer/") + target.Id);
        }
        var begin = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo, RenderPass = target?.Pass ?? _fullscreenPass,
            Framebuffer = target?.Frame ?? _fullscreenFramebuffer,
            RenderArea = new(default, new(parameters.OutWidth, parameters.OutHeight))
        };
        _vk.CmdBeginRenderPass(_command, in begin, SubpassContents.Inline);
        Viewport(parameters.OutWidth, parameters.OutHeight);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, pipeline);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, layout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(EffectParameters), &parameters);
        _vk.CmdDraw(_command, 3, 1, 0, 0);
        if (blend)
        {
            // SSR's reflection-only output is exactly the source for NormalBlending.
            parameters.Pad2 = target!.BlendProgram == ScreenEffectState.SsrBlend ? 1 : -3;
            _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, target.Blend);
            _vk.CmdPushConstants(_command, layout, ShaderStageFlags.FragmentBit, 0, (uint)sizeof(EffectParameters), &parameters);
            _vk.CmdDraw(_command, 3, 1, 0, 0);
        }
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
