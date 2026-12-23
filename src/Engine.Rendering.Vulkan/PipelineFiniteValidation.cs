using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record PipelineFiniteValidationObservation(string Method, int OutputResources, long HostMappedBytes,
    long Submissions, double ElapsedMilliseconds, string? Code);

public sealed unsafe partial class ForwardRenderer
{
    private const uint FiniteValidationStride = 4096;
    private const ulong FiniteValidationFlagBytes = 16;
    private DescriptorSetLayout _finiteValidationDescriptorLayout;
    private PipelineLayout _finiteValidationLayout;
    private DescriptorPool _finiteValidationPool;
    private DescriptorSet[] _finiteValidationSets = [];
    private Pipeline _finiteValidationPipeline;
    private NativeBuffer? _finiteValidationFlag, _finiteValidationReadback;
    private string _finiteValidationShaderHash = "";
    private string[] _finiteValidationOutputs = [];
    private PipelineFiniteValidationObservation? _lastFiniteValidation;
    [StructLayout(LayoutKind.Sequential)]
    private struct FiniteValidationParameters { public uint Count, CountStride, ResourceIndex; }

    /// <summary>Explicit candidate diagnostic: scan every extracted/authored output float on the GPU and read back 16 bytes.
    /// It never advances the frame or History and is never called by an ordinary Draw.</summary>
    /// <param name="computeShaderPath">The fixed finite-validation Compute product, compiled from the engine's development diagnostic shader.</param>
    public void ValidatePipelineFiniteOutputs(string computeShaderPath)
    {
        Own(); ArgumentException.ThrowIfNullOrWhiteSpace(computeShaderPath);
        ValidatePipelineFiniteOutputs(SpirvAsset.Read(computeShaderPath, 5), CancellationToken.None, "explicit-gpu-all-float-16b");
    }

    /// <summary>The last explicit finite check only; no frame, tensor, or history is retained in this observation.</summary>
    public PipelineFiniteValidationObservation? InspectPipelineFiniteValidation() { Own(); return _lastFiniteValidation; }

    internal bool HasOwnedPipelineFiniteValidation => _pipelinePaths?.OwnedTransientValidation is not null;
    internal bool TryValidateOwnedPipelineFiniteOutputs(out string? nonfiniteResource, CancellationToken cancellation = default)
    {
        Own(); nonfiniteResource = null;
        if (_pipelinePaths?.OwnedTransientValidation is not { } asset) return false;
        try { ValidatePipelineFiniteOutputs(asset, cancellation, "owned-gpu-all-float-16b"); }
        catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT: resource=", StringComparison.Ordinal))
        { nonfiniteResource = error.Code["PIPELINE_NONFINITE_RESULT: resource=".Length..]; }
        return true;
    }

    private void RecordFiniteValidation(string method, int resources, long bytes, long started, long submitted, string? code)
        => _lastFiniteValidation = new(method, resources, bytes, _submitted - submitted,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds, code);

    private void ValidatePipelineFiniteOutputs(SpirvAsset asset, CancellationToken cancellation, string method)
    {
        long began = Stopwatch.GetTimestamp(), submitted = _submitted, mappedBytes = 0; int resources = 0; string? code = null;
        try
        {
        cancellation.ThrowIfCancellationRequested();
        if (_pipelineGraph is null || _pipelinePaths is null) throw new RenderContractException("PIPELINE_UNAVAILABLE");
        if (!_pipelineFrameAvailable) throw new RenderContractException("PIPELINE_NO_FRAME");
        RequireEffectOutputs();
        EnsureThreeDisplayTensors();
        string[] ids = FiniteOutputIds(); resources = ids.Length;
        if (_pipelinePaths.ColorPipeline?.UsesNumericTextures == true)
        {
            foreach (string id in ids.Where(IsHalfTensor))
            {
                mappedBytes += checked((long)_pipelineBuffers[id].Bytes);
                ValidateHalfTensor(id);
            }
            ids = ids.Where(id => !IsHalfTensor(id)).ToArray();
        }
        bool readInline = _transientBufferIds.Count != 0 && !_transientValidationRead;
        try { ValidateTransientFiniteOutputs(); }
        finally { if (readInline && _transientValidationRead) mappedBytes += (long)FiniteValidationFlagBytes; }
        _vk.GetPhysicalDeviceProperties(_physical, out var properties); var limits = properties.Limits;
        if (limits.MaxPushConstantsSize < sizeof(FiniteValidationParameters) || limits.MaxBoundDescriptorSets < 1 ||
            limits.MaxDescriptorSetStorageBuffers < 2 || limits.MaxPerStageDescriptorStorageBuffers < 2 || limits.MaxPerStageResources < 2 ||
            limits.MaxStorageBufferRange < FiniteValidationFlagBytes || limits.MaxComputeWorkGroupInvocations < 64 ||
            limits.MaxComputeWorkGroupSize[0] < 8 || limits.MaxComputeWorkGroupSize[1] < 8 || limits.MaxComputeWorkGroupSize[2] < 1 ||
            limits.MaxComputeWorkGroupCount[1] < 1 || limits.MaxComputeWorkGroupCount[2] < 1)
            throw new RenderContractException("PIPELINE_FINITE_VALIDATION_DEVICE_LIMIT");
        foreach (string id in ids)
        {
            if (!_pipelineBuffers.TryGetValue(id, out var source) || id is "dummy" or "packed" || _colorUniformIds.Contains(id) || _historyBufferIds.Contains(id))
                throw new RenderContractException("PIPELINE_TENSOR_ID: resource=" + id);
            if (source.Bytes == 0 || source.Bytes % sizeof(float) != 0 || source.Bytes > limits.MaxStorageBufferRange || source.Bytes / sizeof(float) > uint.MaxValue ||
                (source.Bytes / sizeof(float) + FiniteValidationStride - 1) / FiniteValidationStride > limits.MaxComputeWorkGroupCount[0])
                throw new RenderContractException("PIPELINE_FINITE_VALIDATION_DEVICE_LIMIT: resource=" + id);
        }
        cancellation.ThrowIfCancellationRequested(); Wait(); ValidateFiniteValidationMetadata(asset);
        EnsureFiniteValidationResources(asset, ids);
        Begin();
        FiniteValidationBarrier(_finiteValidationFlag!,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,
            AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.TransferWriteBit);
        // Non-overlapping fills avoid a transfer write-after-write race while initializing the error flag and sentinel index.
        _vk.CmdFillBuffer(_command, _finiteValidationFlag!.Handle, 4, 12, uint.MaxValue);
        _vk.CmdFillBuffer(_command, _finiteValidationFlag.Handle, 0, 4, 0);
        FiniteValidationBarrier(_finiteValidationFlag, PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit,
            AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, _finiteValidationPipeline);
        for (int i = 0; i < ids.Length; i++)
        {
            if(_inlineTransientValidationIds.Contains(ids[i])||_activeColorSchedule?.OmittedOutputs.Contains(ids[i])==true)continue;
            var source = _pipelineBuffers[ids[i]];
            FiniteValidationBarrier(source, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.ComputeShaderBit,
                AccessFlags.MemoryWriteBit | AccessFlags.MemoryReadBit, AccessFlags.ShaderReadBit);
            if (i > 0) FiniteValidationBarrier(_finiteValidationFlag, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.ComputeShaderBit,
                AccessFlags.ShaderWriteBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
            DescriptorSet set = _finiteValidationSets[i];
            _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _finiteValidationLayout, 0, 1, in set, 0, null);
            var p = new FiniteValidationParameters { Count = checked((uint)(source.Bytes / sizeof(float))), CountStride = FiniteValidationStride, ResourceIndex = (uint)i };
            _vk.CmdPushConstants(_command, _finiteValidationLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(FiniteValidationParameters), &p);
            BudgetDispatch(_command, (uint)(((ulong)p.Count + FiniteValidationStride - 1) / FiniteValidationStride), 1, 1);
        }
        // On a fully finite frame the shader need not write any flag. The original transfer fills must also become visible to the copy.
        FiniteValidationBarrier(_finiteValidationFlag, PipelineStageFlags.TransferBit | PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.TransferBit,
            AccessFlags.TransferWriteBit | AccessFlags.ShaderWriteBit, AccessFlags.TransferReadBit);
        var copy = new BufferCopy(0, 0, FiniteValidationFlagBytes);
        _vk.CmdCopyBuffer(_command, _finiteValidationFlag.Handle, _finiteValidationReadback!.Handle, 1, in copy);
        FiniteValidationBarrier(_finiteValidationReadback, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit,
            AccessFlags.TransferWriteBit, AccessFlags.HostReadBit);
        Submit();
        void* pointer = null;
        Check(_vk.MapMemory(_device, _finiteValidationReadback.Memory, 0, FiniteValidationFlagBytes, 0, ref pointer), "MapFiniteValidation");
        mappedBytes += (long)FiniteValidationFlagBytes;
        try
        {
            _pipelineTensorReadbackObservation = new([new("pipeline-finite-validation", 0, FiniteValidationFlagBytes)], FiniteValidationFlagBytes, _submitted, _completed);
            uint* flags = (uint*)pointer;
            if (flags[2] != uint.MaxValue || flags[3] != uint.MaxValue || flags[0] > 1 ||
                (flags[0] == 0 ? flags[1] != uint.MaxValue : flags[1] >= ids.Length))
                throw new RenderContractException("PIPELINE_FINITE_VALIDATION_RESULT");
            if (flags[0] != 0) throw PipelineNonfiniteError(ids[flags[1]]);
        }
        finally { _vk.UnmapMemory(_device, _finiteValidationReadback.Memory); }
        cancellation.ThrowIfCancellationRequested();
        }
        catch (Exception error) { code = error is RenderContractException contract ? contract.Code : error.GetType().Name; throw; }
        finally { RecordFiniteValidation(method, resources, mappedBytes, began, submitted, code); }
    }

    private void FiniteValidationBarrier(NativeBuffer buffer, PipelineStageFlags source, PipelineStageFlags destination, AccessFlags sourceAccess, AccessFlags destinationAccess)
    {
        var barrier = new BufferMemoryBarrier { SType = StructureType.BufferMemoryBarrier, Buffer = buffer.Handle, Size = buffer.Bytes,
            SrcAccessMask = sourceAccess, DstAccessMask = destinationAccess, SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored };
        _vk.CmdPipelineBarrier(_command, source, destination, 0, 0, null, 1, in barrier, 0, null);
    }
    private void EnsureFiniteValidationResources(SpirvAsset asset, string[] ids)
    {
        if (_finiteValidationPipeline.Handle != 0)
        {
            if (_finiteValidationShaderHash != asset.Sha256 || !_finiteValidationOutputs.SequenceEqual(ids, StringComparer.Ordinal))
                throw new RenderContractException("PIPELINE_FINITE_VALIDATION_CONFIGURATION_CHANGED");
            return;
        }
        try
        {
            DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[2]
                { new(0, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit), new(1, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit) };
            var dl = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 2, PBindings = bindings };
            Check(CreateBudgetDescriptorSetLayout(_device, in dl, null, out _finiteValidationDescriptorLayout), "CreateFiniteValidationDescriptorLayout"); Created();
            var range = new PushConstantRange(ShaderStageFlags.ComputeBit, 0, (uint)sizeof(FiniteValidationParameters));
            DescriptorSetLayout descriptor = _finiteValidationDescriptorLayout;
            var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &descriptor,
                PushConstantRangeCount = 1, PPushConstantRanges = &range };
            Check(CreateBudgetPipelineLayout(_device, in layout, null, out _finiteValidationLayout), "CreateFiniteValidationLayout"); Created();
            _finiteValidationFlag = CreateFiniteValidationFlag();
            _finiteValidationReadback = Buffer(FiniteValidationFlagBytes, BufferUsageFlags.TransferDstBit);
            var size = new DescriptorPoolSize(DescriptorType.StorageBuffer, checked((uint)ids.Length * 2));
            var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = (uint)ids.Length, PoolSizeCount = 1, PPoolSizes = &size };
            Check(CreateBudgetDescriptorPool(_device, in pool, null, out _finiteValidationPool), "CreateFiniteValidationPool"); Created();
            _finiteValidationSets = new DescriptorSet[ids.Length];
            DescriptorBufferInfo* buffers = stackalloc DescriptorBufferInfo[2]; WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[2];
            for (int i = 0; i < ids.Length; i++)
            {
                var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _finiteValidationPool,
                    DescriptorSetCount = 1, PSetLayouts = &descriptor };
                Check(_vk.AllocateDescriptorSets(_device, in allocate, out DescriptorSet set), "AllocateFiniteValidationSet"); Created(); _finiteValidationSets[i] = set;
                var source = _pipelineBuffers[ids[i]];
                buffers[0] = new(source.Handle, 0, source.Bytes); buffers[1] = new(_finiteValidationFlag.Handle, 0, FiniteValidationFlagBytes);
                for (uint b = 0; b < 2; b++) writes[b] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = b,
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &buffers[b] };
                _vk.UpdateDescriptorSets(_device, 2, writes, 0, null);
            }
            _finiteValidationPipeline = ComputePipeline(asset, _finiteValidationLayout);
            _finiteValidationShaderHash = asset.Sha256; _finiteValidationOutputs = ids.ToArray();
            SaveDriverPipelineCache(); // The diagnostic pipeline is lazy and is created after constructor-time cache persistence.
        }
        catch { DestroyFiniteValidationResources(); throw; }
    }
    private NativeBuffer CreateFiniteValidationFlag()
    {
        // Keep the flag device-local even when the legacy buffer-placement comparison mode is selected.
        var flag = new NativeBuffer { Bytes = FiniteValidationFlagBytes }; _buffers.Add(flag);
        var create = new BufferCreateInfo { SType = StructureType.BufferCreateInfo, Size = flag.Bytes,
            Usage = BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit | BufferUsageFlags.TransferDstBit, SharingMode = SharingMode.Exclusive };
        Check(_vk.CreateBuffer(_device, in create, null, out flag.Handle), "CreateFiniteValidationFlag"); Created();
        _vk.GetBufferMemoryRequirements(_device, flag.Handle, out var requirements);
        var allocate = new MemoryAllocateInfo { SType = StructureType.MemoryAllocateInfo, AllocationSize = requirements.Size,
            MemoryTypeIndex = MemoryType(requirements.MemoryTypeBits, MemoryPropertyFlags.DeviceLocalBit) };
        Check(AllocateBudgetMemory(_device, in allocate, null, out flag.Memory), "AllocateFiniteValidationFlag"); Created();
        flag.MemoryTypeIndex = allocate.MemoryTypeIndex; flag.Allocation = requirements.Size; AddAllocation(requirements.Size);
        Check(_vk.BindBufferMemory(_device, flag.Handle, flag.Memory, 0), "BindFiniteValidationFlag"); return flag;
    }
    private static void ValidateFiniteValidationMetadata(SpirvAsset asset)
    {
        bool localSize = false; int entries = 0, pushes = 0;
        var bindings = new Dictionary<uint, uint>(); var sets = new Dictionary<uint, uint>(); var storage = new Dictionary<uint, uint>();
        for (int i = 5; i < asset.Words.Length;)
        {
            uint instruction = asset.Words[i]; int count = (int)(instruction >> 16); uint op = instruction & 0xffff;
            if (op == 15) { entries++; if (asset.Words[i + 1] != 5) throw new RenderContractException("PIPELINE_FINITE_VALIDATION_ABI"); }
            if (op == 16 && count == 6 && asset.Words[i + 2] == 17)
                localSize = asset.Words[i + 3] == 8 && asset.Words[i + 4] == 8 && asset.Words[i + 5] == 1;
            if (op == 71 && count == 4)
            {
                if (asset.Words[i + 2] == 33) bindings.Add(asset.Words[i + 1], asset.Words[i + 3]);
                if (asset.Words[i + 2] == 34) sets.Add(asset.Words[i + 1], asset.Words[i + 3]);
            }
            if (op == 59 && count >= 4) { storage.Add(asset.Words[i + 2], asset.Words[i + 3]); if (asset.Words[i + 3] == 9) pushes++; }
            i += count;
        }
        if (entries != 1 || !localSize || pushes != 1 || bindings.Count != 2 || sets.Count != 2 ||
            !bindings.Values.Order().SequenceEqual(new uint[] { 0, 1 }) ||
            bindings.Any(b => !sets.TryGetValue(b.Key, out uint set) || set != 0 || !storage.TryGetValue(b.Key, out uint s) || s is not (2 or 12)))
            throw new RenderContractException("PIPELINE_FINITE_VALIDATION_ABI");
    }
    private void DestroyFiniteValidationResources()
    {
        if (_finiteValidationPipeline.Handle != 0) { _vk.DestroyPipeline(_device, _finiteValidationPipeline, null); Destroyed(); _finiteValidationPipeline = default; }
        if (_finiteValidationPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, _finiteValidationPool, null); Destroyed(); _finiteValidationPool = default;
            foreach (var set in _finiteValidationSets) if (set.Handle != 0) Destroyed();
        }
        _finiteValidationSets = [];
        if (_finiteValidationLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _finiteValidationLayout, null); Destroyed(); _finiteValidationLayout = default; }
        if (_finiteValidationDescriptorLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _finiteValidationDescriptorLayout, null); Destroyed(); _finiteValidationDescriptorLayout = default; }
        if (_finiteValidationFlag is not null) { Free(_finiteValidationFlag); _finiteValidationFlag = null; }
        if (_finiteValidationReadback is not null) { Free(_finiteValidationReadback); _finiteValidationReadback = null; }
        _finiteValidationShaderHash = ""; _finiteValidationOutputs = [];
    }
}
