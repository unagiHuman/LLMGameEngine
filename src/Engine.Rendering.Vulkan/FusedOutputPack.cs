using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const string StandardEffectsSha256 = "7b6caec8654baffe886f506f763b4bcdf3e18c359f0d4198a355209af39da426";
    private const string FusedOutputPackSha256 = "b32cc2442f08e02b724b7f5858ffd03ba6ea628402e0e3a0d169a7b66369a24e";
    private const string FusedOutputPackPass = "scale-ui-pack-pass";
    private Pipeline _fusedOutputPackPipeline;
    private string _fusedOutputPackHash = "";
    private string? _nativeSizeOutputPackInput;
    private string? _displayPackPass;

    private bool SupportsStandardOutputPack(string effectsHash, bool allowDevelopmentMarkers = false)
        => !IsDeferred && _neuralModel is null && !UpscaleBeforeDisplay && _pipelinePaths!.PresentationUpscale is null
            && _pipelinePaths.OwnedEffects is null && (allowDevelopmentMarkers || !DevelopmentNonfiniteMarkers)
            && string.Equals(effectsHash, StandardEffectsSha256, StringComparison.OrdinalIgnoreCase)
            && Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_OUTPUT_PACK") != "1";

    private bool CanPackAtNativeSize(SpirvAsset effects, string input)
    {
        if (!_gpuPresentation || ScaledSpatial || !SupportsStandardOutputPack(effects.Sha256)) return false;

        // A final Three screen or composer output already contains display pixels
        // at the output extent. Avoid a second bilinear sample (and its coordinate
        // rounding) and a full-size RGBA32F write. Keep any later FXAA pass intact.
        var choice = Environment.GetEnvironmentVariable("ENGINE_RENDER_NATIVE_SIZE_OUTPUT_PACK");
        bool directScreen = _pipelinePaths!.ColorPipeline?.Passes.LastOrDefault()?.Shader?.Program is
            { EntryPoint: "threeScreenOutput" or "threeComposerOutput", ColorOutputEncoding: ColorOutputEncoding.DisplaySrgb };
        var final = _pipelinePaths.ColorPipeline?.Passes.LastOrDefault();
        // A native-size chain of fullscreen attachments already samples at
        // pixel centers. Its final shader can pack UI and publish directly.
        // Keep the old filtered scale for mixed extents and legacy packages.
        bool authored = final is { Kind: "shader", AuxiliaryInput: null, Shader: { } shader } &&
            final.Output == input && ColorShaderAuthoring.CanPackDisplay(shader.Program) &&
            (final.Input == "extracted" || shader.HasDisplayImage && NativeAttachmentChain(_pipelinePaths.ColorPipeline!, final));
        if (choice is null ? !directScreen && !authored : choice != "1") return false;

        var settings = _pipelineSettings!;
        var extent = (settings.RenderWidth, settings.RenderHeight);
        var buffer = _pipelinePaths!.ColorPipeline?.Buffers.FirstOrDefault(b => b.Resource == input);
        // The source also serves as the retained pre-UI tensor. It must remain readable after the frame.
        return (buffer is null || buffer.Lifetime == RenderResourceLifetime.Retained &&
            buffer.Format == RenderBufferFormat.Rgba32Float && buffer.MipFilter == TextureMipFilter.None &&
            buffer.Extent.Resolve(extent.RenderWidth, extent.RenderHeight) == extent) &&
            _pipelineBuffers[input].Bytes == (ulong)extent.RenderWidth * (uint)extent.RenderHeight * 16;
    }

    private bool NativeAttachmentChain(ColorPipelinePlan plan, ColorPassDefinition final)
    {
        string previous = "extracted";
        foreach (var pass in plan.Passes)
        {
            if (pass.Input != previous || pass.AuxiliaryInput is not null) return false;
            if (pass == final) return pass.Shader!.Program.FullscreenFragment;
            if (pass.Shader?.HasColorAttachment != true ||
                !_targetCopies.TryGetValue(pass.Id, out var copies) || copies.Count != 1 ||
                !_threeDataImages[copies[0]].ColorAttachment) return false;
            previous = pass.Output;
        }
        return false;
    }

    private SpirvAsset? SelectFusedOutputPack(string effectsHash, bool allowDevelopmentMarkers = false)
    {
        if (!SupportsStandardOutputPack(effectsHash, allowDevelopmentMarkers)) return null;
        // The additional fixed shader is optional for existing portable packages and custom shader roots.
        string path = Path.Combine(Path.GetDirectoryName(_pipelinePaths!.EffectsCompute) ?? "", "fused-output-pack.comp.spv");
        if (!File.Exists(path)) return null;
        var shader = SpirvAsset.Read(path, 5);
        return string.Equals(shader.Sha256, FusedOutputPackSha256, StringComparison.OrdinalIgnoreCase)
            ? shader : null;
    }

    private static GraphPass[] FusedOutputPackGraphPasses(EffectStep step, string shaderHash) =>
    [
        new("scale-pass", "Prepare source for fused bilinear scale",
            [new(step.Input, "compute-read")], [], "ForwardRenderer.ApplyPipelineBarrier", ""),
        new("ui-pack-pass", "Fused bilinear scale and UI pack",
            [new(step.Input, "compute-read"), new("ui", "compute-read"), new("scaled", "compute-write"), new(step.Output, "compute-write")],
            ["scale-pass"], "ForwardRenderer.DispatchFusedOutputPack", shaderHash)
    ];

    private Pipeline ActiveFusedOutputPack => ProductPacingOutputPackStep is null
        ? _fusedOutputPackPipeline : ProductPacingOutputPackPipeline;

    private EffectStep? ActiveOutputPackStep => ProductPacingOutputPackStep ??
        _effectSteps.Find(step => step.Id == (_fusedOutputPackPipeline.Handle != 0 ? FusedOutputPackPass : "ui-pack-pass"));

#if SHADER_DEVELOPMENT_WORKER
    private Pipeline ProductPacingOutputPackPipeline;
    private DescriptorPool _productPacingOutputPackPool;
    private DescriptorSet _productPacingOutputPackSet;
    private EffectStep? _productPacingOutputPack;
    private EffectStep? ProductPacingOutputPackStep => ProductPacingSample ? _productPacingOutputPack : null;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CompiledRenderGraph, CompiledRenderGraph> _productPacingOutputGraphs = new();

    private void PrepareProductPacingOutputPack()
    {
        if (!DevelopmentNonfiniteMarkers ||
            Environment.GetEnvironmentVariable("ENGINE_RENDER_NATIVE_SIZE_OUTPUT_PACK") == "1" ||
            _pipelinePaths?.ColorPipeline is { } plan &&
                (plan.UsesComputeReuse || plan.Buffers.Any(buffer => buffer.Lifetime == RenderResourceLifetime.FrameTransient)))
            return;
        if (_productPacingOutputPack is { } acceptedPack)
        {
            // Reload can replace a buffer without replacing the renderer.
            WriteEffectDescriptors(acceptedPack, _productPacingOutputPackSet);
            return;
        }
        if (SelectFusedOutputPack(_effectShaderHash, allowDevelopmentMarkers: true) is not { } shader ||
            _effectSteps.Count < 2 ||
            _effectSteps[^2] is not { Id: "scale-pass", Mode: 4, Output: "scaled", Custom: null } scale ||
            _effectSteps[^1] is not { Id: "ui-pack-pass", Input: "scaled", Custom: null } pack)
            return;

        var step = pack with { Id = FusedOutputPackPass, Input = scale.Input };
        try
        {
            DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
            sizes[0] = new(DescriptorType.SampledImage, 1);
            sizes[1] = new(DescriptorType.StorageBuffer, 4);
            var pool = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 2, PPoolSizes = sizes
            };
            CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out _productPacingOutputPackPool), "ProductPacingOutputPackPool");
            Created();
            var layout = _effectDescriptorLayout;
            var allocate = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _productPacingOutputPackPool,
                DescriptorSetCount = 1, PSetLayouts = &layout
            };
            CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out _productPacingOutputPackSet), "ProductPacingOutputPackSet");
            Created();
            WriteEffectDescriptors(step, _productPacingOutputPackSet);
            ProductPacingOutputPackPipeline = ComputePipeline(shader, _effectLayout);
            _productPacingOutputPack = step;
        }
        catch
        {
            DestroyProductPacingOutputPack();
            throw;
        }
    }

    private CompiledRenderGraph WithProductPacingOutputPack(CompiledRenderGraph graph)
    {
        if (ProductPacingOutputPackStep is not { } step) return graph;
        if (_productPacingOutputGraphs.TryGetValue(graph, out var cached)) return cached;
        return _productPacingOutputGraphs.GetValue(graph, source =>
        {
            var fused = FusedOutputPackGraphPasses(step, FusedOutputPackSha256);
            var passes = source.Passes.Select(pass => pass.Id switch
            {
                "scale-pass" => fused[0],
                "ui-pack-pass" => fused[1],
                _ => pass
            }).ToArray();
            return RenderGraphCompiler.Compile(new(source.Resources, passes), PipelineGraphCapacity,
                _pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes) with { Scope = source.Scope };
        });
    }

    private void DestroyProductPacingOutputPack()
    {
        FreePipeline(ProductPacingOutputPackPipeline);
        ProductPacingOutputPackPipeline = default;
        if (_productPacingOutputPackPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, _productPacingOutputPackPool, null);
            Destroyed();
            if (_productPacingOutputPackSet.Handle != 0) Destroyed();
        }
        _productPacingOutputPackSet = default;
        _productPacingOutputPackPool = default;
        _productPacingOutputPack = null;
    }
#else
    private static EffectStep? ProductPacingOutputPackStep => null;
    private static Pipeline ProductPacingOutputPackPipeline => default;
#endif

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
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, ActiveFusedOutputPack);
#if SHADER_DEVELOPMENT_WORKER
        if (ProductPacingOutputPackStep is not null) preparedSet ??= _productPacingOutputPackSet;
#endif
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
