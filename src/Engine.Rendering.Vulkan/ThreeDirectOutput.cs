using Engine.Rendering;
using Silk.NET.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private string? _threeDirectMode;
    private string? _threeDirectBlocker;
    private CompiledRenderGraph? _threeDirectBasis, _threeDirectGraph;
    private bool _threeTensorsPending;
    private bool _extractionPending;
    private int _displayStart = -1;

    // Only replay the replaced, side-effect-free tail. In particular do not
    // advance motion, temporal accumulation, user post or History a second time.
    private void EnsureDisplayTail()
    {
        if (_displayStart < 0) return;
        Wait();
        Begin();
        if (_displayStart == 0)
            Transition(_color, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ShaderReadOnlyOptimal,
                SampleWriter | SampleReader, PipelineStageFlags.ComputeShaderBit,
                AccessFlags.ColorAttachmentWriteBit | AccessFlags.ShaderReadBit, AccessFlags.ShaderReadBit);
        // The extracted color is available again. Reconstruct the skipped
        // display tensor without replaying the author or updating history.
        if (_displayStart >= 2 && _effectSteps[_displayStart - 2].Id == DisplayHdrUpscalePass &&
            UsesSceneImage(_effectSteps[_displayStart - 1]))
        {
            ApplyTailEdges(DisplayHdrUpscalePass);
            DispatchEffect(_effectSteps[_displayStart - 2], 0);
        }
        for (int i = _displayStart; i < _effectSteps.Count; i++)
        {
            var step = _effectSteps[i];
            if (step.Id == "ui-pack-pass") break;
            if (step.Id == FusedOutputPackPass)
            {
                ApplyTailEdges("scale-pass");
                ApplyTailEdges("ui-pack-pass");
                DispatchFusedOutputPack(0);
                continue;
            }
            ApplyTailEdges(step.Id);
            if (!RecordFusedPostEffect(step.Id)) DispatchEffect(step, 0);
        }
        Submit();
        _displayStart = -1;

        void ApplyTailEdges(string id)
        {
            foreach (var edge in _pipelineGpuGraph!.Barriers)
                if (edge.BeforePass == id && edge.ResourceId != "color")
                    ApplyPipelineBarrier(edge, _shadows[512]);
        }
    }

    private bool SupportsForwardBlendFormat =>
        _color.Format is Format.R32G32B32A32Sfloat or Format.R16G16B16A16Sfloat ||
        _color.Format == Format.R8G8B8A8Unorm && _threeDirectMode is not null && _threeDirectBlocker is null;

    /// <summary>Final decision for a cooked Three direct screen, including late frame restrictions.</summary>
    public string? ThreeDirectOutput { get; private set; }

    private bool ConfigureThreeDirectOutput(ColorPipelinePlan? plan, RenderPipelineSettings? settings,
        RenderPipelineShaderPaths? paths, bool neural)
    {
        if (plan is null || settings is null || paths is null ||
            !plan.Passes.Any(p => p.Shader?.Program is { EntryPoint: THREE.DirectEntry } shader &&
                shader.IrSha256 == THREE.DirectPost().IrSha256)) return false;
        _threeDirectMode = THREE.DirectOutputMode();
        if (_threeDirectMode == "0")
            throw new RenderContractException("THREE_DIRECT_OUTPUT_UNAVAILABLE",
                "Direct materials were cooked. Rebuild with ENGINE_RENDER_THREE_DIRECT_OUTPUT=0 to disable them.");

        _threeDirectBlocker = CheckPlan();
        ThreeDirectOutput = _threeDirectBlocker is null ? "direct" : THREE.DirectFallback(_threeDirectMode, _threeDirectBlocker);
        return _threeDirectBlocker is null;

        string? CheckPlan()
        {
            if (neural || paths.PresentationUpscale is not null || paths.UpscaleBeforeDisplay ||
                settings.RenderWidth != settings.OutputWidth || settings.RenderHeight != settings.OutputHeight) return "scale";
            if (plan.Histories.Count != 0 || plan.UsesViewHistory) return "history";
            if (plan.Images.Count != 0) return "additional-target";
            if (plan.Deferred is not null || plan.Passes is not
                [{ Kind: "shader", Input: "extracted", AuxiliaryInput: null }, ..] ||
                !(plan.Passes.Count == 1 || plan.Passes is [_, { Kind: "fxaa" }])) return "color-pass";
            if (_mayReadOpaqueColor || _mayReadOpaqueViewDepth || UsesOpaqueDepthPhase || _threeVolume) return "opaque-read";
            if (paths.DevelopmentNonfiniteCompute is not null || ThreeGlslMath.CheckNonfinite) return "nonfinite-diagnostics";
            if (!_gpuPresentation) return "offscreen";
            return null;
        }
    }

    // The presentation graph writes no floating-point post tensors. Materialize
    // them only for an explicit tensor read or finite check, after the frame fence.
    // No temporal, geometry or authored side-effect pass is eligible on this route.
    private void EnsureThreeDisplayTensors()
    {
        EnsureFullscreenTensors();
        if (_extractionPending || _samples is { Pending: true })
        {
            // The extraction edge already transitioned color for sampling.
            // No other effect needs to be repeated (especially not history).
            Wait();
            Begin();
            if (_extractionPending) DispatchEffect(_effectSteps.Single(s => s.Id == "extract-pass"), 0);
            if (_samples is { Pending: true } samples)
            {
                DispatchEffect(_effectSteps[0], 0, samples.Output);
                samples.Pending = false;
            }
            Submit();
            _extractionPending = false;
        }
        EnsureDisplayTail();
        if (!_threeTensorsPending) return;
        Wait();
        Begin();
        bool sampled = _defaultFxaaShaderPath is not null;
        foreach (var pass in _pipelineGpuGraph!.Passes)
        {
            if (pass.Id == "output-copy-pass") break;
            if (!_effectSets.ContainsKey(pass.Id) && pass.Id is not ("scale-pass" or "ui-pack-pass")) continue;
            foreach (var barrier in _pipelineGpuGraph.Barriers)
                if (barrier.BeforePass == pass.Id && !(sampled && barrier.ResourceId == "color"))
                    ApplyPipelineBarrier(barrier, _shadows[512]);
            if (pass.Id == "ui-pack-pass" && ActiveFusedOutputPack.Handle != 0) DispatchFusedOutputPack(0);
            else if (_effectSets.ContainsKey(pass.Id)) DispatchEffect(_effectSteps.Single(s => s.Id == pass.Id), 0);
        }
        if (!sampled)
            Transition(_color, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ColorAttachmentOptimal,
                PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ColorAttachmentOutputBit,
                AccessFlags.ShaderReadBit, AccessFlags.ColorAttachmentWriteBit);
        Submit();
        _threeTensorsPending = false;
    }

    private bool UseThreeDirectOutput(ForwardFrameInput input, bool gpuOnly, bool publishing)
    {
        if (_threeDirectMode is null || _threeDirectBlocker is not null || !gpuOnly) return false;
        string? reason = input.Ui.Length != 0 ? "ui-rectangles" :
            HasAdditionalViews(input.Scene.Views) ? "additional-view" :
            input.Scene.Views?.ColorSchedule is not null ? "color-schedule" :
            !publishing ? "separate-publication" : null;
        ThreeDirectOutput = reason is null ? "direct" : THREE.DirectFallback(_threeDirectMode, reason);
        return reason is null;
    }

    // Keep the full graph available for diagnostic readbacks and per-frame fallback.
    // Recompile the edges after removing the display tail, preserving all material,
    // field, geometry and shadow dependencies (including replacement generations).
    private CompiledRenderGraph ThreePresentationGraph(CompiledRenderGraph basis)
    {
        if (ReferenceEquals(_threeDirectBasis, basis)) return _threeDirectGraph!;
        var passes = basis.Passes.Where(p => p.Id is not ("output-copy-pass" or "scale-pass" or "ui-pack-pass")
            && !_effectSets.ContainsKey(p.Id)).ToList();
        int forward = passes.FindIndex(p => p.Id == "forward-pass");
        passes[forward] = passes[forward] with { Label = "Three display RGB / RGBA8" };
        var ids = passes.SelectMany(p => p.Accesses).Select(a => a.ResourceId).ToHashSet(StringComparer.Ordinal);
        var resources = basis.Resources.Where(r => ids.Contains(r.Id)).ToList();
        if (_defaultFxaaShaderPath is not null)
        {
            resources.Add(new("fxaa-packed", "buffer", "uint32", false, null));
            resources.Add(new("output", "color", "RGBA8_UNORM", false, null));
            passes.Add(new("forward-fxaa-pass", "FXAA on Three display color",
                [new("color", "compute-sampled-read"), new("fxaa-packed", "compute-write")],
                ["forward-pass"], "ForwardRenderer.RecordDefaultFxaa", _defaultFxaaHash));
            passes.Add(new("output-copy-pass", "FXAA packed RGBA8 to presentation",
                [new("fxaa-packed", "transfer-read"), new("output", "transfer-write")],
                ["forward-fxaa-pass"], "ForwardRenderer.CopyPackedOutput", _defaultFxaaHash));
        }
        var graph = RenderGraphCompiler.Compile(new(resources.ToArray(), passes.ToArray()),
            PipelineGraphCapacity, _pipelinePaths!.ColorPipeline!.BudgetPolicy.InputBytes);
        _threeDirectBasis = basis;
        return _threeDirectGraph = graph;
    }
}
