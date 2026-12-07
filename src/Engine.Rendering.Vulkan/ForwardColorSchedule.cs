using System.Runtime.CompilerServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ScheduledColorCopy(NativeBuffer Source, NativeBuffer Destination);
    private sealed record ScheduledColorSample(DescriptorSet Set, uint Slot, NativeBuffer Original, NativeBuffer Selected);
    private sealed record PreparedColorSchedule(CompiledRenderGraph Graph, Dictionary<string, ScheduledColorCopy> Copies,
        ScheduledColorSample[] Samples, HashSet<string> OmittedOutputs);

    private readonly ConditionalWeakTable<RenderColorSchedule, ConditionalWeakTable<CompiledRenderGraph, PreparedColorSchedule>>
        _preparedColorSchedules = new();
    private PreparedColorSchedule? _activeColorSchedule;

    private CompiledRenderGraph SelectColorSchedule(CompiledRenderGraph basis, RenderColorSchedule? schedule)
    {
        if (schedule is null && _activeColorSchedule is null) return basis;
        var next = schedule is null ? null : _preparedColorSchedules.GetOrCreateValue(schedule)
            .GetValue(basis, graph => PrepareColorSchedule(graph, schedule));
        if (ReferenceEquals(next, _activeColorSchedule)) return next?.Graph ?? basis;

        // Scheduling runs on the owner after the last submission is complete. No callback
        // can change a descriptor still in use by another frame.
        if (_activeColorSchedule is { } prior)
            foreach (var sample in prior.Samples) WriteScheduledColorSample(sample.Set, sample.Slot, sample.Original);
        if (next is not null)
            foreach (var sample in next.Samples) WriteScheduledColorSample(sample.Set, sample.Slot, sample.Selected);
        _activeColorSchedule = next;
        return next?.Graph ?? basis;
    }

    private PreparedColorSchedule PrepareColorSchedule(CompiledRenderGraph basis, RenderColorSchedule schedule)
    {
        var copies = new Dictionary<string, ScheduledColorCopy>(StringComparer.Ordinal);
        var copyAccess = new Dictionary<string, GraphAccess[]>(StringComparer.Ordinal);
        var reads = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var samples = new List<ScheduledColorSample>();
        var slots = new HashSet<(string Pass, string Sampler)>();
        var omitted = new HashSet<string>(StringComparer.Ordinal);
        var omittedOutputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (string pass in schedule.OmittedComputes)
        {
            string id = "user-" + pass;
            var step = _effectSteps.SingleOrDefault(step => step.Id == id);
            if (step?.Custom is not { Kind: "compute", UpdateMode: RenderComputeUpdateMode.EveryFrame } compute ||
                !basis.Passes.Any(graphPass => graphPass.Id == id) || !omitted.Add(id))
                throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", pass);
            foreach (string output in compute.OutputResources)
            {
                if (!_pipelinePaths!.ColorPipeline!.Buffers.Any(buffer => buffer.Resource == output &&
                    buffer.Lifetime == RenderResourceLifetime.FrameTransient) || !omittedOutputs.Add(output))
                    throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", pass);
            }
        }
        foreach (string pass in schedule.BypassedPasses)
        {
            var step = ScheduledColorStep(pass);
            var input = _pipelineBuffers[step.Input];
            var output = _pipelineBuffers[step.Output];
            if (!IsIntermediateColor(step) || input.Bytes != output.Bytes ||
                !copies.TryAdd(step.Id, new(input, output)))
                throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", pass);
            copyAccess.Add(step.Id, [new(step.Input, "transfer-read"), new(step.Output, "transfer-write")]);
        }
        foreach (var route in schedule.Samples)
        {
            var reader = ScheduledColorStep(route.Pass);
            var producer = route.ProducerPass is { } id ? ScheduledColorStep(id) : null;
            if (producer is not null && (!IsIntermediateColor(producer) || copies.ContainsKey(producer.Id)) ||
                copies.ContainsKey(reader.Id) || !slots.Add((reader.Id, route.Sampler)) ||
                reader.Custom!.Samples.GetValueOrDefault(route.Sampler) is not { Kind: "colorBuffer" } original)
                throw new RenderContractException("RENDER_COLOR_SCHEDULE_SAMPLE", $"{route.Pass}/{route.Sampler}");
            string resource = producer?.Output ?? "extracted";
            var selected = _pipelineBuffers[resource];
            var previous = _pipelineBuffers[EffectiveColorSample(reader, original)];
            if (selected.Bytes != previous.Bytes)
                throw new RenderContractException("RENDER_COLOR_SCHEDULE_EXTENT", $"{route.Pass}/{route.Sampler}");
            int slot = Array.FindIndex(reader.Custom.Shader!.Program.Resources, value => value.Name == route.Sampler);
            if (slot < 0) throw new RenderContractException("RENDER_COLOR_SCHEDULE_SAMPLE", $"{route.Pass}/{route.Sampler}");
            samples.Add(new(_effectSets[reader.Id], checked((uint)(5 + slot)), previous, selected));
            if (!reads.TryGetValue(reader.Id, out var resources)) reads.Add(reader.Id, resources = new(StringComparer.Ordinal));
            resources.Add(resource);
        }

        // Reuse the graph's known ownership and ordering. Only the affected passes acquire new accesses.
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var passes = basis.Passes.Where(pass => !omitted.Contains(pass.Id)).Select(pass =>
        {
            if (copyAccess.TryGetValue(pass.Id, out var access))
            {
                changed.Add(pass.Id);
                return pass with { Accesses = access, SourceSymbol = "ForwardRenderer.RecordScheduledColorCopy", ShaderSha256 = "" };
            }
            if (!reads.TryGetValue(pass.Id, out var resources)) return pass;
            changed.Add(pass.Id);
            return pass with
            {
                Accesses = [..pass.Accesses, ..resources.Where(resource => !pass.Accesses.Any(access =>
                    access.ResourceId == resource && access.Access == "compute-read")).Select(resource => new GraphAccess(resource, "compute-read"))]
            };
        }).ToArray();
        if (changed.Count != copyAccess.Count + reads.Count) throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS");
        var graph = RenderGraphCompiler.Compile(new(basis.Resources, passes), PipelineGraphCapacity,
            ActiveDeviceBudget?.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes);
        return new(graph with { Scope = basis.Scope }, copies, samples.ToArray(), omittedOutputs);
    }

    private EffectStep ScheduledColorStep(string pass)
        => _effectSteps.SingleOrDefault(step => step.Id == "user-" + pass && step.Custom is { Kind: "shader", Shader: not null })
            ?? throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", pass);

    private static bool IsIntermediateColor(EffectStep step)
        => step.Custom is { Kind: "shader", OutputSpace: ShaderSemantic.LinearColor } pass &&
            pass.Shader!.Program.ColorOutputEncoding == ColorOutputEncoding.SceneLinear;

    private void WriteScheduledColorSample(DescriptorSet set, uint slot, NativeBuffer buffer)
    {
        var descriptor = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot,
            DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptor };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    private bool RecordScheduledColorCopy(string id)
    {
        if (_activeColorSchedule is null || !_activeColorSchedule.Copies.TryGetValue(id, out var copy)) return false;
        var region = new BufferCopy(0, 0, copy.Source.Bytes);
        _vk.CmdCopyBuffer(_command, copy.Source.Handle, copy.Destination.Handle, 1, in region);
        return true;
    }
}
