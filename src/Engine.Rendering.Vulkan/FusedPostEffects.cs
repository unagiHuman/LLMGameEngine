using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class FusedPostEffect(EffectStep first, EffectStep second, SpirvAsset shader,
        GraphAccess source, string label, float? acesExposure)
    {
        internal EffectStep First { get; } = first;
        internal EffectStep Second { get; } = second;
        internal SpirvAsset Shader { get; } = shader;
        internal GraphAccess Source { get; } = source;
        internal string Label { get; } = label;
        internal float? AcesExposure { get; } = acesExposure;
        internal Pipeline Pipeline;
    }

    private readonly Dictionary<string, FusedPostEffect> _fusedPostStarts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FusedPostEffect> _fusedPostEnds = new(StringComparer.Ordinal);

    private void ConfigureFusedPostEffects(SpirvAsset effects)
    {
        var paths = _pipelinePaths!;
        var plan = paths.ColorPipeline;
        if (IsDeferred || UpscaleBeforeDisplay || DevelopmentNonfiniteMarkers || paths.OwnedEffects is not null
            || paths.AuthoredPost is not null || _neuralModel is not null || plan?.UsesComputeReuse == true
            || plan?.Buffers.Any(b => b.Lifetime == RenderResourceLifetime.FrameTransient) == true
            || !string.Equals(effects.Sha256, StandardEffectsSha256, StringComparison.OrdinalIgnoreCase))
            return;

        if (Environment.GetEnvironmentVariable("ENGINE_RENDER_FUSE_TONE_FXAA") is null or "1")
            TryFusePostEffect(2, 3, "fused-tone-fxaa.comp.spv",
                "39241c5ea8ed9f0d5ce763de820fab1bf7799499811f39c841577f06ac32eab0", "Fused tone and FXAA");
        if (Environment.GetEnvironmentVariable("ENGINE_RENDER_FUSE_EXTRACT_BLOOM") is null or "1")
            TryFusePostEffect(0, 1, "fused-extract-bloom.comp.spv",
                "221edfb8c710ed9b74c6be99b1072e63118ab6f6667a20633dbdb68ced001e08", "Fused HDR extract and bloom");
    }

    private void TryFusePostEffect(uint firstMode, uint secondMode, string shaderFile, string sha256, string label)
    {
        for (int i = 0; i < _effectSteps.Count - 1; i++)
        {
            var first = _effectSteps[i];
            var acesExposure = firstMode == 2 && first.Id == "user-target-tone" &&
                _pipelinePaths!.ColorPipeline?.Composition is { ToneMapOperator: ToneMapOperator.AcesFilmic } profile
                ? profile.ToneMapExposure : null;
            if (acesExposure is null && (first.Mode != firstMode || first.Custom?.Shader is not null)) continue;
            var second = _effectSteps.Skip(i + 1).FirstOrDefault(s => s.Mode == secondMode && s.Input == first.Output);
            if (second is null || second.Custom?.Shader is not null || !CanFusePostPair(first, second)) continue;

            string path = Path.Combine(Path.GetDirectoryName(_pipelinePaths!.EffectsCompute) ?? "", shaderFile);
            if (!File.Exists(path)) return; // Legacy and custom shader roots may omit the optional product.
            var shader = SpirvAsset.Read(path, 5);
            if (!string.Equals(shader.Sha256, sha256, StringComparison.OrdinalIgnoreCase)) return;
            GraphAccess source = firstMode == 0 ? new("color", "compute-sampled-read") : new(first.Input, "compute-read");
            var fusion = new FusedPostEffect(first, second, shader, source, label, acesExposure);
            _fusedPostStarts.Add(first.Id, fusion);
            _fusedPostEnds.Add(second.Id, fusion);
            return;
        }
    }

    private bool CanFusePostPair(EffectStep first, EffectStep second)
    {
        var plan = _pipelinePaths!.ColorPipeline;
        if (plan?.Histories.Any(h => h.Source == first.Output) == true
            || plan?.MaterialInputs.Any(m => m.ResourceId == first.Output) == true
            || plan?.GeometryInputs.Any(g => g.ResourceId == first.Output) == true
            || _effectSteps.Any(s => s != second && (s.Input == first.Output ||
                s.Custom?.AuxiliaryInput == first.Output || s.Custom?.Samples.Values.Any(b => b.Resource == first.Output) == true)))
            return false;

        bool RenderRgba32(string id)
        {
            if (_pipelineBuffers[id].Bytes != (ulong)_renderWidth * _renderHeight * 16) return false;
            var declaration = plan?.Buffers.FirstOrDefault(b => b.Resource == id);
            return declaration is null || declaration.Format == RenderBufferFormat.Rgba32Float &&
                declaration.MipFilter == TextureMipFilter.None &&
                declaration.Extent.Resolve((int)_renderWidth, (int)_renderHeight) == ((int)_renderWidth, (int)_renderHeight);
        }
        return RenderRgba32(first.Output) && RenderRgba32(second.Output) &&
            (first.Mode == 0 || RenderRgba32(first.Input));
    }

    private GraphPass? FusedPostGraphPass(EffectStep step)
    {
        if (_fusedPostStarts.TryGetValue(step.Id, out var start))
            return new(step.Id, "Prepare source for " + start.Label, [start.Source], [],
                "ForwardRenderer.ApplyPipelineBarrier", "");
        if (_fusedPostEnds.TryGetValue(step.Id, out var end))
            return new(step.Id, end.Label, [end.Source, new(end.First.Output, "compute-write"),
                new(step.Output, "compute-write")], [end.First.Id], "ForwardRenderer.RecordFusedPostEffect", end.Shader.Sha256);
        return null;
    }

    private bool RecordFusedPostEffect(string passId)
    {
        if (_fusedPostStarts.Count == 0) return false;
        if (_fusedPostStarts.ContainsKey(passId)) return true;
        if (!_fusedPostEnds.TryGetValue(passId, out var fusion)) return false;
        var settings = _pipelineSettings!;
        var parameters = new EffectParameters
        {
            Width = (uint)settings.RenderWidth, Height = (uint)settings.RenderHeight,
            OutWidth = (uint)settings.RenderWidth, OutHeight = (uint)settings.RenderHeight,
            Mode = fusion.AcesExposure.HasValue ? 1u : 0u,
            Exposure = fusion.AcesExposure ?? settings.Exposure, Contrast = settings.Contrast, Saturation = settings.Saturation,
            Threshold = settings.BloomThreshold, Intensity = settings.BloomIntensity
        };
        var set = FrameEffectSet(passId);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, fusion.Pipeline);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _effectLayout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _effectLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(EffectParameters), &parameters);
        uint tile = fusion.First.Mode == 0 ? 8u : 16u;
        BudgetDispatch(_command, (parameters.OutWidth + tile - 1) / tile, (parameters.OutHeight + tile - 1) / tile, 1);
        return true;
    }
}
