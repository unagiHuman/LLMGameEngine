using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record PipelinePassRecording(GraphBarrier[] Barriers, EffectStep? Effect);
    private sealed record PipelineRecordingPlan(GraphPass[] Passes, GraphBarrier[] Barriers,
        RenderPipelineShaderPaths Paths, PipelinePassRecording[] Commands);
    private PipelineRecordingPlan? _pipelineRecordingPlan;
    private (RenderViews? Views, GraphPass[] Passes, RenderPipelineShaderPaths Paths)? _validatedPostViewInputs;
    private readonly record struct OpaqueDrawRange(int Offset, int Count);
    private sealed class OpaqueDrawPlan(ForwardScene scene, bool instanced, int visible, OpaqueDrawRange[] draws)
    {
        internal ForwardScene Scene = scene;
        internal readonly bool Instanced = instanced;
        internal readonly int Visible = visible;
        internal readonly OpaqueDrawRange[] Draws = draws;
        internal int[]? TransparentOffsets;
        internal Dictionary<uint, int>? Declarations;
    }
    private readonly ConditionalWeakTable<object, OpaqueDrawPlan> _opaqueDrawPlans = new();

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
            _pipelineRecordingPlan = plan = new(graph.Passes, graph.Barriers, _pipelinePaths!, commands);
        }
        return plan.Commands;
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
            : ReferenceEquals(_pipelineInstances, instances) ? _pipelineInstanceSelection?.Order : null;

    // Only consume a plan checked for this exact raster above the transparent queue.
    // Depth sorting and the per-draw state still use the current camera and materials.
    private OpaqueDrawPlan? TransparentCandidates(ForwardScene scene, List<ForwardInstance> instances)
    {
        if (_fullFrameValidation || _legacyCpuPreparation || _recordingCubeFace ||
            DrawSelectionOrder(instances) is not { } order || !_opaqueDrawPlans.TryGetValue(order, out var plan) ||
            !ReferenceEquals(scene, plan.Scene) || plan.Visible != ForwardGeometryVisibleCount) return null;
        plan.TransparentOffsets ??= Enumerable.Range(0, plan.Visible)
            .Where(i => scene.Materials[instances[i].MaterialIndex].Blend != ForwardMaterialBlend.Opaque).ToArray();
        return plan;
    }

    private OpaqueDrawRange[]? PrepareOpaqueDrawRanges(ForwardFrameInput input, List<ForwardInstance> instances)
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
            prior.Instanced == input.Instanced && SameSelectionRows(prior.Scene, scene) &&
            prior.Scene.Camera.ThreeRenderOrder == scene.Camera.ThreeRenderOrder && SameViewMaterials(prior.Scene, scene, raster: true))
        {
            prior.Scene = scene;
            return prior.Draws;
        }

        bool IsOpaque(int offset)
        {
            var material = scene.Materials[instances[offset].MaterialIndex];
            return material.Blend == ForwardMaterialBlend.Opaque && material.PbrMaps?.UsesTransmission != true;
        }

        var ranges = new List<OpaqueDrawRange>();
        if (HasForwardRenderOrder(scene, ForwardMaterialBlend.Opaque))
        {
            if (scene.Camera.ThreeRenderOrder)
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
        _opaqueDrawPlans.Add(order, new(scene, input.Instanced, visible, result));
        return result;
    }
}
