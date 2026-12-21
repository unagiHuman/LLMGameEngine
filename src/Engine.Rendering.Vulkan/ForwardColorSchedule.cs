using System.Runtime.CompilerServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ScheduledColorCopy(NativeBuffer Source, NativeBuffer Destination);
    private sealed record ScheduledColorSample(DescriptorSet Set, uint Slot, string Original, string Selected, ThreeImageSampler? Layout);
    private sealed record PreparedColorSchedule(CompiledRenderGraph Graph, Dictionary<string, ScheduledColorCopy> Copies,
        ScheduledColorSample[] Samples, HashSet<string> OmittedOutputs, Dictionary<string, HeldOutput[]> Held);
    private sealed record HeldOutput(NativeBuffer Buffer, bool Half, HeldColorPass Pass, NativeBuffer? Source);
    private bool _colorTargetsInitialized;

    private readonly ConditionalWeakTable<RenderColorSchedule, ConditionalWeakTable<CompiledRenderGraph, PreparedColorSchedule>>
        _preparedColorSchedules = new();
    private PreparedColorSchedule? _activeColorSchedule;

    private CompiledRenderGraph SelectColorSchedule(CompiledRenderGraph basis, RenderColorSchedule? schedule)
    {
        if (schedule is null && _activeColorSchedule is null) return basis;
        return ChangeColorSchedule(basis, schedule);
    }

    private CompiledRenderGraph ChangeColorSchedule(CompiledRenderGraph basis, RenderColorSchedule? schedule)
    {
        // A schedule may retain or copy the last unscheduled frame's color.
        if (_activeColorSchedule is null) EnsureFullscreenTensors();
        if (!ReferenceEquals(schedule?.TargetExtents, _selectedTargetExtents))
            ResizeColorTargets(schedule);
        var next = schedule is null ? null : _preparedColorSchedules.GetOrCreateValue(schedule)
            .GetValue(basis, graph => PrepareColorSchedule(graph, schedule));
        if (ReferenceEquals(next, _activeColorSchedule)) return next?.Graph ?? basis;

        // Scheduling runs on the owner after the last submission is complete. No callback
        // can change a descriptor still in use by another frame.
        if (_activeColorSchedule is { } prior)
            foreach (var sample in prior.Samples) WriteScheduledColorSample(sample, sample.Original);
        if (next is not null)
            foreach (var sample in next.Samples) WriteScheduledColorSample(sample, sample.Selected);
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
        var held = new Dictionary<string, HeldOutput[]>(StringComparer.Ordinal);
        foreach (var item in schedule.HeldPasses)
        {
            string id = "user-" + item.Id;
            var step = _effectSteps.SingleOrDefault(step => step.Id == id);
            if (step?.Custom is not { } pass || !(IsIntermediateColor(step) ||
                    pass.Kind == "compute" && pass.Shader?.Program.IsGlslPass == true) ||
                !basis.Passes.Any(p => p.Id == id) || held.ContainsKey(id) ||
                pass.OutputResources.Any(output => _transientBufferIds.Contains(output)))
                throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", item.Id);
            NativeBuffer? source = null;
            if (item.CopyFrom is { } from)
            {
                var origin = from == "extracted" ? null : ScheduledColorStep(from);
                string resource = origin?.Output ?? "extracted";
                source = _pipelineBuffers[resource];
                if (origin is not null && !IsIntermediateColor(origin) || _transientBufferIds.Contains(resource) ||
                    pass.OutputResources.Length != 1 || source.Handle.Handle == _pipelineBuffers[step.Output].Handle.Handle ||
                    source.Bytes != _pipelineBuffers[step.Output].Bytes || IsHalfTensor(resource) != IsHalfTensor(step.Output))
                    throw new RenderContractException("RENDER_COLOR_SCHEDULE_EXTENT", item.Id);
            }
            held.Add(id, pass.OutputResources.Select(output =>
                new HeldOutput(_pipelineBuffers[output], IsHalfTensor(output), item, source)).ToArray());
        }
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
            var layout = reader.Custom.Shader.Program.Resources[slot].ThreeSampler;
            if (layout is { IsTarget: true } target) EnsureTargetImage(resource, target);
            samples.Add(new(_effectSets[reader.Id], checked((uint)(5 + slot)), EffectiveColorSample(reader, original), resource, layout));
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
        return new(graph with { Scope = basis.Scope }, copies, samples.ToArray(), omittedOutputs, held);
    }

    private EffectStep ScheduledColorStep(string pass)
        => _effectSteps.SingleOrDefault(step => step.Id == "user-" + pass && step.Custom is { Kind: "shader", Shader: not null })
            ?? throw new RenderContractException("RENDER_COLOR_SCHEDULE_PASS", pass);

    private static bool IsIntermediateColor(EffectStep step)
        => step.Custom is { Kind: "shader", OutputSpace: ShaderSemantic.LinearColor } pass &&
            pass.Shader!.Program.ColorOutputEncoding == ColorOutputEncoding.SceneLinear;

    private void WriteScheduledColorSample(ScheduledColorSample sample, string resource)
    {
        var (set, slot, _, _, layout) = sample;
        if (layout is { IsTarget: true } target)
        {
            WriteTargetDescriptor(set, slot, resource, target);
            return;
        }
        var buffer = _pipelineBuffers[resource];
        var descriptor = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
        var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot,
            DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &descriptor };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    private bool RecordScheduledColorCopy(string id)
    {
        if (_activeColorSchedule is null) return false;
        if (_activeColorSchedule.Held.TryGetValue(id, out var held))
        {
            // Leave the graph slot and its synchronization in place, without dispatching
            // the writer. The allocation is private and has no other writer.
            foreach (var output in held)
            {
                var buffer = output.Buffer;
                if (output.Source is { } source && (!output.Pass.PreviousFrame || _colorTargetsInitialized))
                {
                    FiniteValidationBarrier(source, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
                        AccessFlags.MemoryWriteBit, AccessFlags.TransferReadBit);
                    var copyRegion = new BufferCopy(0, 0, buffer.Bytes);
                    _vk.CmdCopyBuffer(_command, source.Handle, buffer.Handle, 1, in copyRegion);
                    FiniteValidationBarrier(source, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
                        AccessFlags.TransferReadBit, AccessFlags.MemoryWriteBit);
                }
                else if (!_colorTargetsInitialized) ClearHeldTarget(buffer, output.Pass.Clear, output.Half);
                // A retained, unchanged buffer has no new write to publish.
                if (!_colorTargetsInitialized || output.Source is not null)
                    FiniteValidationBarrier(buffer, PipelineStageFlags.TransferBit,
                        PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.FragmentShaderBit |
                        PipelineStageFlags.VertexShaderBit | PipelineStageFlags.TransferBit,
                        AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit | AccessFlags.TransferReadBit);
            }
            return true;
        }
        if (!_activeColorSchedule.Copies.TryGetValue(id, out var copy)) return false;
        var region = new BufferCopy(0, 0, copy.Source.Bytes);
        _vk.CmdCopyBuffer(_command, copy.Source.Handle, copy.Destination.Handle, 1, in region);
        return true;
    }

    private void ClearHeldTarget(NativeBuffer buffer, System.Numerics.Vector4 clear, bool half)
    {
        if (clear == default)
        {
            _vk.CmdFillBuffer(_command, buffer.Handle, 0, buffer.Bytes, 0);
            return;
        }
        // Seed a texel and double the initialized range with disjoint transfers.
        Half* packed = stackalloc Half[4] { (Half)clear.X, (Half)clear.Y, (Half)clear.Z, (Half)clear.W };
        ulong written = half ? 8UL : 16UL;
        _vk.CmdUpdateBuffer(_command, buffer.Handle, 0, written, half ? (void*)packed : &clear);
        while (written < buffer.Bytes)
        {
            FiniteValidationBarrier(buffer, PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit,
                AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit | AccessFlags.TransferWriteBit);
            ulong count = Math.Min(written, buffer.Bytes - written);
            var region = new BufferCopy(0, written, count);
            _vk.CmdCopyBuffer(_command, buffer.Handle, buffer.Handle, 1, in region);
            written += count;
        }
    }
}
