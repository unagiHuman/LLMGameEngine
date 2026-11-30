using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const long SharedOutputSlotLimit = 2 * 1024 * 1024;

    private void RecordSharedOutputPack(GpuFrameSlot slot, ForwardFrameInput input)
    {
        slot.SharedOutputRecorded = false;
        // The standard final pack has no History, sampled views or other frame-dependent descriptor writes.
        // Its input and output are produced/consumed in the usual graph order on the producer queue.
        bool fused = _fusedOutputPackPipeline.Handle != 0;
        string effectId = fused ? FusedOutputPackPass : "ui-pack-pass";
        var step = _effectSteps.Find(step => step.Id == effectId && step.Custom is null);
        if (step is null || !string.Equals(_effectShaderHash, StandardEffectsSha256, StringComparison.OrdinalIgnoreCase) ||
            input.Ui.Length > _pipelineUiBytes.Length / 32)
        {
            _sharedPreparationSkip = "output-pack-recording-unsupported";
            return;
        }

        try
        {
            EnsureSharedOutputPack(slot, step);
        }
        catch (RenderContractException) when (!_poisoned)
        {
            DestroySharedOutputPack(slot);
            _sharedPreparationSkip = "output-pack-slot-allocation";
            return;
        }

        var bytes = slot.SharedOutputUiBytes!.AsSpan(0, input.Ui.Length * 32);
        PackPipelineUi(input.Ui, bytes);
        if (!bytes.IsEmpty) Write(slot.SharedOutputUi!, bytes);

        var command = slot.SharedOutputPack;
        Check(_vk.ResetCommandBuffer(command, 0), "ResetSharedOutputPack");
        var inheritance = new CommandBufferInheritanceInfo { SType = StructureType.CommandBufferInheritanceInfo };
        var begin = new CommandBufferBeginInfo
        {
            SType = StructureType.CommandBufferBeginInfo, Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
            PInheritanceInfo = &inheritance
        };
        Check(_vk.BeginCommandBuffer(command, in begin), "BeginSharedOutputPack");
        var previous = _command;
        _command = command;
        try
        {
            uint uiCount = checked((uint)input.Ui.Length);
            if (fused) DispatchFusedOutputPack(uiCount, slot.SharedOutputSet);
            else DispatchEffect(step, uiCount, slot.SharedOutputSet);
            Check(_vk.EndCommandBuffer(command), "EndSharedOutputPack");
        }
        finally { _command = previous; }
        slot.SharedOutputRecorded = true;
    }

    private void EnsureSharedOutputPack(GpuFrameSlot slot, EffectStep step)
    {
        var input = _pipelineBuffers[step.Input];
        var output = _pipelineBuffers[step.Output];
        var secondary = _pipelineBuffers[step.Id == FusedOutputPackPass ? "scaled" : _neuralRgbSource];
        if (slot.SharedOutputPack.Handle == 0)
        {
            var allocate = new CommandBufferAllocateInfo
            {
                SType = StructureType.CommandBufferAllocateInfo, CommandPool = slot.Pool,
                Level = CommandBufferLevel.Secondary, CommandBufferCount = 1
            };
            CandidateCheck(_vk.AllocateCommandBuffers(_device, in allocate, out slot.SharedOutputPack), "SharedOutputPackCommand");
        }
        if (slot.SharedOutputUi is null)
        {
            slot.SharedOutputUi = Buffer((ulong)_pipelineUiBytes.Length, BufferUsageFlags.StorageBufferBit, recoverable: true);
            if (slot.SharedOutputUi.Allocation > SharedOutputSlotLimit)
                throw new RenderContractException("GPU_SHARED_OUTPUT_SLOT_BUDGET");
            slot.SharedOutputUiBytes = new byte[_pipelineUiBytes.Length];
        }
        if (slot.SharedOutputPool.Handle == 0)
        {
            DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2]
            {
                new(DescriptorType.SampledImage, 1), new(DescriptorType.StorageBuffer, 4)
            };
            var pool = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 2, PPoolSizes = sizes
            };
            CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out slot.SharedOutputPool), "SharedOutputPackPool");
            Created();
            var layout = _effectDescriptorLayout;
            var allocate = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = slot.SharedOutputPool,
                DescriptorSetCount = 1, PSetLayouts = &layout
            };
            CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out slot.SharedOutputSet), "SharedOutputPackSet");
            Created();
        }
        if (!ReferenceEquals(input, slot.SharedOutputInput) || !ReferenceEquals(output, slot.SharedOutputPacked) ||
            !ReferenceEquals(secondary, slot.SharedOutputSecondary))
        {
            WriteEffectDescriptors(step, slot.SharedOutputSet, slot.SharedOutputUi);
            slot.SharedOutputInput = input;
            slot.SharedOutputPacked = output;
            slot.SharedOutputSecondary = secondary;
        }
        if (_gpuProfileEnabled && _pipelineQueryCount != 0 && slot.SharedPipelineQueries.Handle == 0)
        {
            var queries = new QueryPoolCreateInfo
            {
                SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = _pipelineQueryCount
            };
            CandidateCheck(_vk.CreateQueryPool(_device, in queries, null, out slot.SharedPipelineQueries), "SharedPipelineQueries");
            Created();
        }
    }

    private bool CanUseSharedOutputPack(GpuFrameSlot slot, CompiledRenderGraph graph)
    {
        if (!slot.SharedOutputRecorded) return false;
        string id = _fusedOutputPackPipeline.Handle != 0 ? FusedOutputPackPass : "ui-pack-pass";
        var step = _effectSteps.Find(step => step.Id == id);
        if (step is null || !ReferenceEquals(slot.SharedOutputInput, _pipelineBuffers[step.Input]) ||
            !ReferenceEquals(slot.SharedOutputPacked, _pipelineBuffers[step.Output]) ||
            !ReferenceEquals(slot.SharedOutputSecondary, _pipelineBuffers[id == FusedOutputPackPass ? "scaled" : _neuralRgbSource]))
        {
            _sharedPreparationSkip = "output-pack-buffer-rebound";
            return false;
        }
        bool foundPack = false;
        foreach (var pass in graph.Passes)
        {
            if (pass.Id == "ui-pack-pass") { foundPack = true; continue; }
            foreach (var access in pass.Accesses)
            {
                if (access.ResourceId != "ui") continue;
                _sharedPreparationSkip = "output-pack-ui-shared";
                return false;
            }
        }
        if (!foundPack) _sharedPreparationSkip = "output-pack-pass-missing";
        return foundPack;
    }

    private void DestroySharedOutputPack(GpuFrameSlot slot)
    {
        if (slot.SharedPipelineQueries.Handle != 0)
        {
            _vk.DestroyQueryPool(_device, slot.SharedPipelineQueries, null);
            slot.SharedPipelineQueries = default;
            Destroyed();
        }
        if (slot.SharedOutputPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, slot.SharedOutputPool, null);
            slot.SharedOutputPool = default;
            Destroyed();
            if (slot.SharedOutputSet.Handle != 0) Destroyed();
            slot.SharedOutputSet = default;
        }
        if (slot.SharedOutputUi is { } ui) Free(ui);
        slot.SharedOutputUi = slot.SharedOutputInput = slot.SharedOutputPacked = slot.SharedOutputSecondary = null;
        slot.SharedOutputUiBytes = null;
    }
}
