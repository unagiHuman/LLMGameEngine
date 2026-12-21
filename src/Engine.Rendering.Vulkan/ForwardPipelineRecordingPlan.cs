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
    private readonly record struct OpaqueDrawRange(int Offset, int Count, float RenderOrder = 0);
    private sealed class OpaqueDrawPlan
    {
        internal ForwardScene? Scene;
        internal bool Instanced, ThreeDepth, Ordered, TransparentReady;
        internal int Visible;
        internal readonly List<OpaqueDrawRange> Draws = [];
        internal readonly List<int> TransparentOffsets = [];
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

    private static bool CanUseImageInputs(RenderColorSchedule? schedule)
    {
        if (schedule is null) return true;
        if (schedule.BypassedPasses.Length != 0 || schedule.Samples.Length != 0) return false;
        foreach (var held in schedule.HeldPasses)
            if (held.CopyFrom == "extracted") return false;
        return true;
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
        if (!plan.TransparentReady)
        {
            plan.TransparentOffsets.Clear();
            for (int i = 0; i < plan.Visible; i++)
                if (scene.Materials[instances[i].MaterialIndex].Blend != ForwardMaterialBlend.Opaque)
                    plan.TransparentOffsets.Add(i);
            plan.TransparentReady = true;
        }
        return plan;
    }

    private List<OpaqueDrawRange>? PrepareOpaqueDrawRanges(ForwardFrameInput input, List<ForwardInstance> instances,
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
        var prior = _opaqueDrawPlans.GetValue(order, static _ => new());
        if (prior.Scene is not null && prior.Visible == visible &&
            prior.Instanced == input.Instanced && prior.ThreeDepth == threeDepth &&
            prior.Scene.Camera.ThreeRenderOrder == scene.Camera.ThreeRenderOrder &&
            SameViewMaterials(prior.Scene, scene, raster: true) && SameOpaqueRanges(prior.Scene, scene))
        {
            prior.Scene = scene;
            return prior.Draws;
        }

        return BuildOpaqueRanges(input, instances, threeDepth, prior, visible, scene);
    }

    private readonly List<OpaqueDrawRange> _rangeScratch = [];

    private List<OpaqueDrawRange> BuildOpaqueRanges(ForwardFrameInput input, List<ForwardInstance> instances,
        bool threeDepth, OpaqueDrawPlan plan, int visible, ForwardScene scene)
    {
        bool IsOpaque(int offset)
        {
            var material = scene.Materials[instances[offset].MaterialIndex];
            return material.Blend == ForwardMaterialBlend.Opaque && material.PbrMaps?.UsesTransmission != true;
        }

        // Only CPU recording reads these lists. Invalidate before editing so a
        // rejected rebuild cannot expose partial ranges to another raster.
        plan.Scene = null;
        plan.TransparentReady = false;
        plan.Declarations?.Clear();
        var ranges = plan.Draws;
        ranges.Clear();
        bool ordered = HasForwardRenderOrder(scene, ForwardMaterialBlend.Opaque);
        if (ordered)
        {
            if (scene.Camera.ThreeRenderOrder || threeDepth)
                ThreeOrderedOpaqueRanges(input, instances, destination: ranges);
            else
            {
                for (int i = 0; i < visible; i++)
                    if (IsOpaque(i)) ranges.Add(new(i, 1, instances[i].RenderOrder));
                ranges.Sort(CompareOpaqueRanges);
            }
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
        plan.Instanced = input.Instanced;
        plan.Visible = visible;
        plan.ThreeDepth = threeDepth;
        plan.Ordered = ordered;
        plan.Scene = scene;
        return ranges;
    }
}
