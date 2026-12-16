using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // The producer's cooked pipeline owns the mip code and already has this exact descriptor set bound.
    private void RecordNumericMips(NativeBuffer buffer, PipelineLayout layout, uint width, uint height, Pipeline fragment = default, DescriptorSet set = default)
    {
        var stage = fragment.Handle == 0 ? PipelineStageFlags.ComputeShaderBit : PipelineStageFlags.FragmentShaderBit;
        uint offset = 0;
        while (width > 1 || height > 1)
        {
            uint nextWidth = Math.Max(1, width / 2), nextHeight = Math.Max(1, height / 2);
            uint nextOffset = checked(offset + width * height);
            FiniteValidationBarrier(buffer, stage, stage,
                AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
            var parameters = new EffectParameters
            {
                Width = width, Height = height, OutWidth = nextWidth, OutHeight = nextHeight,
                Mode = 255, UiCount = offset, Pad1 = nextOffset
            };
            if (fragment.Handle != 0) DrawFullscreen(fragment, layout, set, parameters);
            else
            {
                _vk.CmdPushConstants(_command, layout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(EffectParameters), &parameters);
                BudgetDispatch(_command, (nextWidth + 7) / 8, (nextHeight + 7) / 8, 1);
            }
            (width, height, offset) = (nextWidth, nextHeight, nextOffset);
        }
    }

    private bool IsHalfTensor(string id)
    {
        var plan = _pipelinePaths?.ColorPipeline;
        return plan is not null && (plan.Buffers.Any(b => b.Resource == id && b.Format == RenderBufferFormat.Rgba16Float)
            || plan.Histories.Any(h => h.Resource == id && h.Format == RenderBufferFormat.Rgba16Float));
    }

    private void ValidateHalfTensor(string id)
    {
        var source = _pipelineBuffers[id];
        var staging = CopyColorTensorToStaging(source, id);
        var bytes = ReadPipelineBuffer(staging, checked((int)source.Bytes));
        foreach (Half value in MemoryMarshal.Cast<byte, Half>(bytes.AsSpan()))
            if (!Half.IsFinite(value)) throw PipelineNonfiniteError(id);
    }
}
