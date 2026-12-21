using System.Numerics;
using Engine.Rendering;
using Engine.Three.Addons;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // All sums are private to this renderer. Command order on its graphics queue
    // also orders successive frames, including frames submitted without a CPU wait.
    private sealed class SampleTargets
    {
        internal readonly NativeBuffer[] Sums = new NativeBuffer[2];
        internal NativeBuffer? Preview, Parameters;
        internal DescriptorPool Pool;
        internal DescriptorSet First;
        internal readonly DescriptorSet[] Add = new DescriptorSet[2], Finish = new DescriptorSet[2];
        internal int Sets, Completed, Generation;
        internal bool Initialized, ClearFirst;
    }

    private SampleTargets? _samples;
    private Vector2 _sampleOffset;
    private Vector4? _firstSampleClear;

    private void CreateSampleTargets(EffectStep step)
    {
        var shader = step.Custom!.Shader!;
        if (step.Input != "extracted" || step.Custom.AuxiliaryInput != step.Input || shader.UsesFragmentStage ||
            shader.Manifest.BindingAbi != ColorShaderAuthoring.BindingAbi ||
            step.Custom.UniformValues.Length != 6 || !step.Custom.Uniforms.ContainsKey("clearValue"))
            throw new RenderContractException("THREE_SAMPLE_COOK", "Cook the scene pass before the first composer filter.");
        var samples = _samples = new SampleTargets();
        samples.ClearFirst = shader.Program.Parameters.First(p => p.Kind == "uniform").Name == "clearValue";
        var input = _pipelineBuffers[step.Input];
        var output = _pipelineBuffers[step.Output];
        var usage = BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit | BufferUsageFlags.TransferDstBit;
        for (int i = 0; i < 2; ++i) samples.Sums[i] = Buffer(input.Bytes, usage, BufferMemoryRole.GpuStorage);
        samples.Preview = Buffer(input.Bytes, usage, BufferMemoryRole.GpuStorage);
        samples.Parameters = Buffer(24, usage, BufferMemoryRole.GpuStorage);

        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new(DescriptorType.SampledImage, 5);
        sizes[1] = new(DescriptorType.StorageBuffer, 20);
        var info = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo,
            MaxSets = 5, PoolSizeCount = 2, PPoolSizes = sizes };
        Check(CreateBudgetDescriptorPool(_device, in info, null, out samples.Pool), "CreateSamplePool");
        Created();
        samples.First = Bind(input, input, samples.Sums[1]);
        for (int i = 0; i < 2; ++i)
        {
            samples.Add[i] = Bind(input, samples.Sums[i], samples.Sums[1 - i]);
            samples.Finish[i] = Bind(samples.Sums[i], samples.Preview, output);
        }

        DescriptorSet Bind(NativeBuffer source, NativeBuffer other, NativeBuffer destination)
        {
            var layout = _effectDescriptorLayout;
            var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = samples.Pool, DescriptorSetCount = 1, PSetLayouts = &layout };
            Check(_vk.AllocateDescriptorSets(_device, in allocate, out DescriptorSet set), "AllocateSampleSet");
            Created();
            ++samples.Sets;
            DescriptorBufferInfo* buffers = stackalloc DescriptorBufferInfo[4];
            buffers[0] = new(source.Handle, 0, source.Bytes);
            buffers[1] = new(destination.Handle, 0, destination.Bytes);
            buffers[2] = new(samples.Parameters.Handle, 0, samples.Parameters.Bytes);
            buffers[3] = new(other.Handle, 0, other.Bytes);
            WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[4];
            for (uint j = 0; j < 4; ++j)
                writes[j] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set,
                    DstBinding = j + 1, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer,
                    PBufferInfo = &buffers[j] };
            _vk.UpdateDescriptorSets(_device, 4, writes, 0, null);
            return set;
        }
    }

    private void DestroySampleTargets()
    {
        if (_samples is not { } samples) return;
        if (samples.Pool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, samples.Pool, null);
            Destroyed();
            for (int i = 0; i < samples.Sets; ++i) Destroyed();
        }
        foreach (var buffer in samples.Sums) if (buffer is not null) Free(buffer);
        if (samples.Preview is not null) Free(samples.Preview);
        if (samples.Parameters is not null) Free(samples.Parameters);
        _samples = null;
    }

    private void SampleBarrier()
    {
        var barrier = new MemoryBarrier { SType = StructureType.MemoryBarrier,
            SrcAccessMask = AccessFlags.MemoryWriteBit,
            DstAccessMask = AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.AllCommandsBit,
            0, 1, in barrier, 0, null, 0, null);
    }

    private void CombineSamples(EffectStep step, DescriptorSet set, float weight, float other, Vector4 clear)
    {
        var samples = _samples!;
        float* values = stackalloc float[6];
        int c = samples.ClearFirst ? 0 : 2;
        values[c] = clear.X;
        values[c + 1] = clear.Y;
        values[c + 2] = clear.Z;
        values[c + 3] = clear.W;
        values[samples.ClearFirst ? 4 : 0] = weight;
        values[samples.ClearFirst ? 5 : 1] = other;
        SampleBarrier();
        _vk.CmdUpdateBuffer(_command, samples.Parameters!.Handle, 0, 24, values);
        SampleBarrier();
        DispatchEffect(step, 0, set);
    }

    private void RecordSamples(ThreeSampleFrame frame, CompiledRenderGraph graph, EffectStep step,
        ForwardFrameInput input, ShadowTarget shadow, List<ForwardInstance> instances, ref int draws, ref int instanceDraws)
    {
        var targets = _samples!;
        if (!targets.Initialized)
        {
            _vk.CmdFillBuffer(_command, targets.Preview!.Handle, 0, targets.Preview.Bytes, 0);
            targets.Initialized = true;
        }
        int count = 0;
        try
        {
            // The first raster and extraction ran in their normal graph slots.
            // Reuse the same scene, shadows and material uploads for the rest.
            for (int i = 0; i < frame.Count; ++i)
            {
                if (i != 0)
                {
                    _sampleOffset = -frame.Offset(i);
                    RepeatSample(graph, input, shadow, instances, ref draws, ref instanceDraws);
                }
                count = i < frame.SpatialCount ? i : frame.Start + i - frame.SpatialCount;
                CombineSamples(step, count == 0 ? targets.First : targets.Add[count & 1],
                    frame.Weight(i), count == 0 ? 0 : 1, default);
                ++count;
                if (frame.Index == -1 && i + 1 == frame.SpatialCount)
                {
                    SampleBarrier();
                    var copy = new BufferCopy(0, 0, targets.Preview!.Bytes);
                    _vk.CmdCopyBuffer(_command, targets.Sums[count & 1].Handle, targets.Preview.Handle, 1, in copy);
                }
            }
            targets.Completed = frame.End;
            targets.Generation = frame.Generation;
            if (frame.Index.HasValue) count = frame.End;
            CombineSamples(step, targets.Finish[count & 1], 1, frame.Index.HasValue ? 1 - count / 32f : 0,
                frame.Index.HasValue ? frame.ScreenClear : default);
        }
        finally { _sampleOffset = default; }
    }

    private void RepeatSample(CompiledRenderGraph graph, ForwardFrameInput input, ShadowTarget shadow,
        List<ForwardInstance> instances, ref int draws, ref int instanceDraws)
    {
        SampleBarrier();
        // Replay only raster attachment transitions, never the shadow or scene producers.
        foreach (var pass in graph.Passes)
        {
            if (pass.Id is not ("forward-pass" or VolumeBackground or "opaque-depth-snapshot" or
                "opaque-color-snapshot" or "transmission-depth-snapshot" or "transparent-pass" or "extract-pass")) continue;
            foreach (var barrier in graph.Barriers)
                if (barrier.BeforePass == pass.Id && barrier.ResourceId is ("color" or "opaque-color" or "depth" or
                    "objectId" or "surface-data" or VolumeBackground or "opaque-depth" or "opaque-color-copy" or
                    "transmission-depth" or "transmission-depth-copy"))
                    ApplyPipelineBarrier(barrier, shadow);
            switch (pass.Id)
            {
                case "forward-pass": RecordForward(input, shadow, instances, 0, ref draws, ref instanceDraws); break;
                case VolumeBackground: RecordVolumeView(input, shadow, instances, ref draws, ref instanceDraws); break;
                case "opaque-depth-snapshot": RecordOpaqueDepthSnapshot(); break;
                case "opaque-color-snapshot": RecordOpaqueColorSnapshot(); break;
                case "transmission-depth-snapshot": RecordTransmissionDepthSnapshot(); break;
                case "transparent-pass": RecordTransparentForward(input, shadow, instances, 0, ref draws, ref instanceDraws); break;
                case "extract-pass": DispatchEffect(_effectSteps[0], 0); return;
            }
        }
    }
}
