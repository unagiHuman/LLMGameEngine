using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const string StandardEffectsSha256 = "7b6caec8654baffe886f506f763b4bcdf3e18c359f0d4198a355209af39da426";
    private const string FusedOutputPackSha256 = "b32cc2442f08e02b724b7f5858ffd03ba6ea628402e0e3a0d169a7b66369a24e";
    private const string FusedOutputPackPass = "scale-ui-pack-pass";
    private Pipeline _fusedOutputPackPipeline;
    private string _fusedOutputPackHash = "";

    private SpirvAsset? SelectFusedOutputPack(SpirvAsset effects)
    {
        if (IsDeferred || _neuralModel is not null || UpscaleBeforeDisplay || _pipelinePaths!.PresentationUpscale is not null
            || _pipelinePaths.OwnedEffects is not null
            || UsesFsr1Upscale || UsesNisUpscale || DevelopmentNonfiniteMarkers
            || !string.Equals(effects.Sha256, StandardEffectsSha256, StringComparison.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_OUTPUT_PACK") == "1")
            return null;

        // The additional fixed shader is optional for existing portable packages and custom shader roots.
        string path = Path.Combine(Path.GetDirectoryName(_pipelinePaths.EffectsCompute) ?? "", "fused-output-pack.comp.spv");
        if (!File.Exists(path)) return null;
        var shader = SpirvAsset.Read(path, 5);
        return string.Equals(shader.Sha256, FusedOutputPackSha256, StringComparison.OrdinalIgnoreCase)
            ? shader : null;
    }

    private void DispatchFusedOutputPack(uint uiCount, DescriptorSet? preparedSet = null)
    {
        var settings = _pipelineSettings!;
        var parameters = new EffectParameters
        {
            Width = (uint)settings.RenderWidth,
            Height = (uint)settings.RenderHeight,
            OutWidth = (uint)settings.OutputWidth,
            OutHeight = (uint)settings.OutputHeight,
            UiCount = uiCount
        };
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, _fusedOutputPackPipeline);
        var set = preparedSet ?? FrameEffectSet(FusedOutputPackPass);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _effectLayout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _effectLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(EffectParameters), &parameters);
        BudgetDispatch(_command, (parameters.OutWidth + 7) / 8, (parameters.OutHeight + 7) / 8, 1);
    }

    // Candidate proofs keep the original scratch budget and validate the scaled float plane
    // before packing. Their buffers never alias the accepted renderer's outputs.
    private static IEnumerable<EffectStep> OutputPackProofSteps(IEnumerable<EffectStep> steps)
    {
        foreach (var step in steps)
        {
            if (step.Id != FusedOutputPackPass)
            {
                yield return step;
                continue;
            }
            yield return new("scale-pass", step.Input, "scaled", 4);
            yield return new("ui-pack-pass", "scaled", step.Output, 5);
        }
    }
}
