using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record PipelinePassRecording(GraphBarrier[] Barriers, EffectStep? Effect);
    private sealed record PipelineRecordingPlan(GraphPass[] Passes, GraphBarrier[] Barriers,
        RenderPipelineShaderPaths Paths, PipelinePassRecording[] Commands, bool CanDeferExtraction);
    private PipelineRecordingPlan? _pipelineRecordingPlan;
    private (RenderViews? Views, GraphPass[] Passes, RenderPipelineShaderPaths Paths)? _validatedPostViewInputs;
    private readonly record struct OpaqueDrawRange(int Offset, int Count);
    private sealed class OpaqueDrawPlan(ForwardScene scene, bool instanced, int visible, OpaqueDrawRange[] draws,
        bool threeDepth, bool ordered)
    {
        internal ForwardScene Scene = scene;
        internal readonly bool Instanced = instanced;
        internal readonly int Visible = visible;
        internal readonly OpaqueDrawRange[] Draws = draws;
        internal readonly bool ThreeDepth = threeDepth;
        internal readonly bool Ordered = ordered;
        internal int[]? TransparentOffsets;
        internal Dictionary<uint, int>? Declarations;
    }
    private readonly ConditionalWeakTable<object, OpaqueDrawPlan> _opaqueDrawPlans = new();

    private EffectStep LookupEffect(string id) => _effectSteps.Single(step => step.Id == id);

    private PipelinePassRecording[]? GetPipelineRecordingPlan(CompiledRenderGraph graph)
    {
        if (_fullFrameValidation || _legacyCpuPreparation) return null;
        if (_pipelineRecordingPlan is not { } plan || !ReferenceEquals(plan.Passes, graph.Passes) ||
            !ReferenceEquals(plan.Barriers, graph.Barriers) || !ReferenceEquals(plan.Paths, _pipelinePaths))
        {
            // The compiled graph gives the pass/barrier ordering. Native handles and
            // layouts are still read on this submission, including slot-local descriptors.
            var barriers = graph.Barriers.ToLookup(barrier => barrier.BeforePass, StringComparer.Ordinal);
            var commands = new PipelinePassRecording[graph.Passes.Length];
            for (int index = 0; index < commands.Length; index++)
            {
                string id = graph.Passes[index].Id;
                commands[index] = new(barriers[id].ToArray(), _effectSteps.Find(step => step.Id == id));
            }
            _pipelineRecordingPlan = plan = new(graph.Passes, graph.Barriers, _pipelinePaths!, commands,
                CanDeferExtraction(graph, commands));
        }
        return plan.Commands;
    }

    // A logical scene-color edge can bind the resolved image (or its blitted
    // pyramid) instead of the Float4 buffer. Keep the edge and its barriers.
    private bool CanDeferExtraction(CompiledRenderGraph graph, PipelinePassRecording[] commands)
    {
        if (IsDeferred || _pipelinePaths?.ColorPipeline is null || UpscaleBeforeDisplay ||
            _pipelinePaths.DevelopmentNonfiniteCompute is not null)
            return false;
        bool extract = false;
        for (int i = 0; i < commands.Length; ++i)
        {
            var pass = graph.Passes[i];
            if (pass.Id == "extract-pass") { extract = true; continue; }
            if (!pass.Accesses.Any(a => a.ResourceId == "extracted")) continue;
            if (commands[i].Effect?.Custom is not { Kind: "shader" or "compute", Shader.Program: { UsesThreeGpuMath: true } program } custom)
                return false;
            if (custom.AuxiliaryInput == "extracted" || custom.Input == "extracted" &&
                program.Parameters.Any(p => p.Name is "color" or "auxColor")) return false;
            foreach (var resource in program.ResourceData)
                if (custom.Samples[resource.Name].Resource == "extracted" && resource.ThreeSampler is not { IsTarget: true })
                    return false;
        }
        return extract;
    }

    private void ValidatePipelinePostViewInputs(RenderViews? views, CompiledRenderGraph graph, bool owned)
    {
        bool reusable = owned && !_fullFrameValidation && !_legacyCpuPreparation;
        if (reusable && _validatedPostViewInputs is { } prior &&
            SameViewContract(prior.Views, views) && ReferenceEquals(prior.Passes, graph.Passes) &&
            ReferenceEquals(prior.Paths, _pipelinePaths)) return;
        ValidateRenderViewPostInputs(views, graph);
        if (reusable) _validatedPostViewInputs = (views, graph.Passes, _pipelinePaths!);
    }

    private object? DrawSelectionOrder(List<ForwardInstance> instances)
        => _recordingRenderView is { } view
            ? ReferenceEquals(view.Visible, instances) ? view.Selection?.Order : null
            : ReferenceEquals(_pipelineInstances, instances)
                ? _pipelineInstanceSelection?.TransformSlots ?? _pipelineInstanceSelection?.Order : null;

    private bool SameOpaqueRanges(ForwardScene previous, ForwardScene scene)
    {
        // In the ordinary queue even a translucent priority can enable ordered
        // opaque draws. Keep that predicate unchanged, including for batches.
        if (!scene.Camera.ThreeRenderOrder && !ReferenceEquals(previous.Materials, scene.Materials))
            for (int i = 0; i < scene.Materials.Length; i++)
                if (previous.Materials[i].AuthorOrderedPremultiplied != scene.Materials[i].AuthorOrderedPremultiplied)
                    return false;
        if (SameSelectionRows(previous, scene)) return true;
        // The slots key survives only a successful in-place visibility update.
        // Transparent priorities and depths are sorted again in the current frame.
        if (ConsecutiveRetainedDelta(previous, scene) is not { } delta ||
            !ReferenceEquals(previous.RetainedVersion!.Layout, delta.Layout)) return false;
        foreach (int index in delta.RowChanges)
        {
            var before = previous.Instances[index];
            var after = scene.Instances[index];
            var material = scene.Materials[after.MaterialIndex];
            if (before.MaterialIndex != after.MaterialIndex || before.MeshIndex != after.MeshIndex ||
                before.BatchInstance != after.BatchInstance || before.ReceiveShadow != after.ReceiveShadow ||
                material.Blend == ForwardMaterialBlend.Opaque && before.RenderOrder != after.RenderOrder ||
                !scene.Camera.ThreeRenderOrder && (before.RenderOrder == 0) != (after.RenderOrder == 0) ||
                UsesMirroredFaces(material, before) != UsesMirroredFaces(material, after)) return false;
        }
        return true;
    }

    // Only consume a plan checked for this exact raster above the transparent queue.
    // Depth sorting and the per-draw state still use the current camera and materials.
    private OpaqueDrawPlan? TransparentCandidates(ForwardScene scene, List<ForwardInstance> instances)
    {
        if (_fullFrameValidation || _legacyCpuPreparation || _recordingCubeFace ||
            DrawSelectionOrder(instances) is not { } order || !_opaqueDrawPlans.TryGetValue(order, out var plan) ||
            !ReferenceEquals(scene, plan.Scene) || plan.Visible != ForwardGeometryVisibleCount) return null;
        plan.TransparentOffsets ??= FindTransparentOffsets(scene, instances, plan.Visible);

        static int[] FindTransparentOffsets(ForwardScene source, List<ForwardInstance> rows, int visible)
            => Enumerable.Range(0, visible)
                .Where(i => source.Materials[rows[i].MaterialIndex].Blend != ForwardMaterialBlend.Opaque).ToArray();
        return plan;
    }

    private OpaqueDrawRange[]? PrepareOpaqueDrawRanges(ForwardFrameInput input, List<ForwardInstance> instances,
        bool threeDepth = false)
    {
        if (_fullFrameValidation || _legacyCpuPreparation || _recordingCubeFace ||
            _gpuProfileActive && _profileColorExperiment == "front-to-back") return null;

        // The selection owns the visible prefix and its row order. Slots and native
        // handles are resolved during recording from the current frame.
        object? order = DrawSelectionOrder(instances);
        if (order is null) return null;
        int visible = ForwardGeometryVisibleCount;
        var scene = input.Scene;
        if (_opaqueDrawPlans.TryGetValue(order, out var prior) && prior.Visible == visible &&
            prior.Instanced == input.Instanced && prior.ThreeDepth == threeDepth &&
            prior.Scene.Camera.ThreeRenderOrder == scene.Camera.ThreeRenderOrder &&
            SameViewMaterials(prior.Scene, scene, raster: true) && SameOpaqueRanges(prior.Scene, scene))
        {
            prior.Scene = scene;
            return prior.Draws;
        }

        return BuildOpaqueRanges(input, instances, threeDepth, order, visible, scene);
    }

    private readonly List<OpaqueDrawRange> _rangeScratch = [];

    private OpaqueDrawRange[]? BuildOpaqueRanges(ForwardFrameInput input, List<ForwardInstance> instances,
        bool threeDepth, object order, int visible, ForwardScene scene)
    {
        bool IsOpaque(int offset)
        {
            var material = scene.Materials[instances[offset].MaterialIndex];
            return material.Blend == ForwardMaterialBlend.Opaque && material.PbrMaps?.UsesTransmission != true;
        }

        var ranges = _rangeScratch;
        ranges.Clear();
        bool ordered = HasForwardRenderOrder(scene, ForwardMaterialBlend.Opaque);
        if (ordered)
        {
            if (scene.Camera.ThreeRenderOrder || threeDepth)
                ranges = ThreeOrderedOpaqueRanges(input, instances);
            else
                foreach (int index in Enumerable.Range(0, visible).Where(IsOpaque).OrderBy(i => instances[i].RenderOrder))
                    ranges.Add(new(index, 1));
        }
        else
        {
            for (int index = 0; index < visible;)
            {
                int count = ForwardMaterialInstances(input, instances, index);
                if (IsOpaque(index)) ranges.Add(new(index, count));
                index += count;
            }
        }
        var result = ranges.ToArray();
        _opaqueDrawPlans.Remove(order);
        _opaqueDrawPlans.Add(order, new(scene, input.Instanced, visible, result, threeDepth, ordered));
        return result;
    }
}
