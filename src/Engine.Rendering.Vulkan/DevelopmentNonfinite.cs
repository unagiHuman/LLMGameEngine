using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const int DevelopmentReportWords = 6;
    private readonly Dictionary<string, DevelopmentOutput> _developmentOutputs = new(StringComparer.Ordinal);
    private NativeBuffer? _developmentMask, _developmentReports, _developmentReadback;
    private DescriptorSetLayout _developmentDescriptors;
    private DescriptorPool _developmentPool;
    private PipelineLayout _developmentLayout;
    private Pipeline _developmentPipeline;
    private DescriptorSet _developmentPack;
    private bool _reportedDevelopmentNonfinite;
    internal string? FirstDevelopmentNonfinite { get; private set; }

    private sealed record DevelopmentOutput(int Index, NativeBuffer Buffer, DescriptorSet Set,
        uint Width, uint Height, uint Words, bool HalfFormat);

    [StructLayout(LayoutKind.Sequential)]
    private struct DevelopmentParameters
    {
        public uint Count, Words, HalfFormat, Report, Width, Height, OutputWidth, OutputHeight;
    }

    /// <summary>Whether this synchronous development owner marks non-finite output.</summary>
    public bool DevelopmentNonfiniteMarkers => !ProductPacingSample && _pipelinePaths?.DevelopmentNonfiniteCompute is not null;

#if SHADER_DEVELOPMENT_WORKER
    private bool ProductPacingSample { get; set; }

    internal void SetProductPacingSample(bool enabled)
    {
        CheckOwner();
        if (enabled) PrepareProductPacingOutputPack();
        ProductPacingSample = enabled;
    }
#else
    private const bool ProductPacingSample = false;
#endif

    private void InitializeDevelopmentNonfinite()
    {
        if (_pipelinePaths!.DevelopmentNonfiniteCompute is not { } shaderPath) return;
        if (IsDeferred || _neuralModel is not null)
            throw new RenderContractException("PIPELINE_DEVELOPMENT_NONFINITE_TARGET", "Development markers require synchronous Forward.");

        var settings = _pipelineSettings!;
        var ids = FiniteOutputIds().Where(_pipelineBuffers.ContainsKey).Concat(_pipelineBuffers.ContainsKey("scaled") ? ["scaled"] : Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
        _developmentMask = Buffer(checked((ulong)settings.OutputWidth * (uint)settings.OutputHeight * 4),
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit, BufferMemoryRole.GpuStorage);
        _developmentReports = Buffer(checked((ulong)ids.Length * DevelopmentReportWords * 4),
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit | BufferUsageFlags.TransferSrcBit, BufferMemoryRole.GpuStorage);
        _developmentReadback = Buffer(_developmentReports.Bytes, BufferUsageFlags.TransferDstBit);

        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[3];
        for (uint i = 0; i < 3; i++) bindings[i] = new(i, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
        var descriptors = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 3, PBindings = bindings };
        Check(CreateBudgetDescriptorSetLayout(_device, in descriptors, null, out _developmentDescriptors), "CreateDevelopmentNonfiniteDescriptors"); Created();
        var range = new PushConstantRange(ShaderStageFlags.ComputeBit, 0, (uint)sizeof(DevelopmentParameters));
        var descriptorLayout = _developmentDescriptors;
        var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &descriptorLayout,
            PushConstantRangeCount = 1, PPushConstantRanges = &range };
        Check(CreateBudgetPipelineLayout(_device, in layout, null, out _developmentLayout), "CreateDevelopmentNonfiniteLayout"); Created();
        uint sets = checked((uint)ids.Length + 1);
        var poolSize = new DescriptorPoolSize(DescriptorType.StorageBuffer, sets * 3);
        var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = sets, PoolSizeCount = 1, PPoolSizes = &poolSize };
        Check(CreateBudgetDescriptorPool(_device, in pool, null, out _developmentPool), "CreateDevelopmentNonfinitePool"); Created();

        for (int i = 0; i < ids.Length; i++)
        {
            string id = ids[i];
            var buffer = _pipelineBuffers[id];
            var definition = _pipelinePaths.ColorPipeline?.Buffers.FirstOrDefault(b => b.Resource == id);
            bool screen = definition is null && !id.StartsWith("image-packing-buffer-", StringComparison.Ordinal);
            bool output = id is "scaled" or "fsr-easu" or DisplayHdrBuffer || _effectSteps.Any(step => step.Output == id && _displayExtentPasses.Contains(step.Id));
            bool half = IsHalfTensor(id);
            uint words = half ? 2 : (uint)(definition?.Format ?? RenderBufferFormat.Rgba32Float);
            _developmentOutputs.Add(id, new(i, buffer, AllocateDevelopmentSet(buffer),
                screen ? (uint)(output ? settings.OutputWidth : settings.RenderWidth) : 0,
                screen ? (uint)(output ? settings.OutputHeight : settings.RenderHeight) : 0, words, half));
        }
        _developmentPack = AllocateDevelopmentSet(_pipelineBuffers["packed"]);
        _developmentPipeline = ComputePipeline(SpirvAsset.Read(shaderPath, 5), _developmentLayout);
    }

    private DescriptorSet AllocateDevelopmentSet(NativeBuffer source)
    {
        var layout = _developmentDescriptors;
        var allocate = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _developmentPool,
            DescriptorSetCount = 1, PSetLayouts = &layout };
        Check(_vk.AllocateDescriptorSets(_device, in allocate, out DescriptorSet set), "AllocateDevelopmentNonfiniteSet"); Created();
        DescriptorBufferInfo* buffers = stackalloc DescriptorBufferInfo[3]
        {
            new(source.Handle, 0, source.Bytes), new(_developmentMask!.Handle, 0, _developmentMask.Bytes),
            new(_developmentReports!.Handle, 0, _developmentReports.Bytes)
        };
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[3];
        for (uint i = 0; i < 3; i++) writes[i] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set,
            DstBinding = i, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &buffers[i] };
        _vk.UpdateDescriptorSets(_device, 3, writes, 0, null);
        return set;
    }

    private void BeginDevelopmentNonfinite()
    {
        if (ProductPacingSample || _developmentReports is null) return;
        ClearDevelopmentBuffer(_developmentReports);
        ClearDevelopmentBuffer(_developmentMask!);
    }

    private void ClearDevelopmentBuffer(NativeBuffer buffer)
    {
        FiniteValidationBarrier(buffer, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
            AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, AccessFlags.TransferWriteBit);
        _vk.CmdFillBuffer(_command, buffer.Handle, 0, buffer.Bytes, 0);
        FiniteValidationBarrier(buffer, PipelineStageFlags.TransferBit, PipelineStageFlags.ComputeShaderBit,
            AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);
    }

    private void RecordDevelopmentNonfinite(GraphPass pass)
    {
        if (ProductPacingSample || _developmentReports is null) return;
        var parameters = new DevelopmentParameters { OutputWidth = (uint)_pipelineSettings!.OutputWidth, OutputHeight = (uint)_pipelineSettings.OutputHeight };
        if (pass.Id == "ui-pack-pass")
        {
            var packed = _pipelineBuffers["packed"];
            BarrierForDevelopmentScan(packed);
            DispatchDevelopmentScan(_developmentPack, parameters, (parameters.OutputWidth + 7) / 8, (parameters.OutputHeight + 7) / 8);
            BarrierAfterDevelopmentScan(packed);
            FiniteValidationBarrier(_developmentReports, PipelineStageFlags.ComputeShaderBit | PipelineStageFlags.TransferBit,
                PipelineStageFlags.TransferBit, AccessFlags.ShaderWriteBit | AccessFlags.TransferWriteBit, AccessFlags.TransferReadBit);
            var copy = new BufferCopy(0, 0, _developmentReports.Bytes);
            _vk.CmdCopyBuffer(_command, _developmentReports.Handle, _developmentReadback!.Handle, 1, in copy);
            FiniteValidationBarrier(_developmentReadback, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, AccessFlags.TransferWriteBit, AccessFlags.HostReadBit);
            return;
        }
        foreach (var access in pass.Accesses)
        {
            if (access.Access is not ("compute-write" or "transfer-write") ||
                !_developmentOutputs.TryGetValue(access.ResourceId, out var output)) continue;
            BarrierForDevelopmentScan(output.Buffer);
            parameters.Count = checked((uint)(output.Buffer.Bytes / sizeof(uint) / output.Words));
            parameters.Words = output.Words;
            parameters.HalfFormat = output.HalfFormat ? 1u : 0u;
            parameters.Report = (uint)output.Index;
            parameters.Width = output.Width;
            parameters.Height = output.Height;
            DispatchDevelopmentScan(output.Set, parameters, 128, (parameters.Count + 8191) / 8192);
            BarrierAfterDevelopmentScan(output.Buffer);
            BarrierAfterDevelopmentScan(_developmentMask!);
            BarrierAfterDevelopmentScan(_developmentReports);
        }
    }

    private void BarrierForDevelopmentScan(NativeBuffer buffer) =>
        FiniteValidationBarrier(buffer, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.ComputeShaderBit,
            AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, AccessFlags.ShaderReadBit | AccessFlags.ShaderWriteBit);

    private void BarrierAfterDevelopmentScan(NativeBuffer buffer) =>
        FiniteValidationBarrier(buffer, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.AllCommandsBit,
            AccessFlags.ShaderWriteBit, AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit);

    private void DispatchDevelopmentScan(DescriptorSet set, DevelopmentParameters parameters, uint x, uint y)
    {
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, _developmentPipeline);
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _developmentLayout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _developmentLayout, ShaderStageFlags.ComputeBit, 0, (uint)sizeof(DevelopmentParameters), &parameters);
        BudgetDispatch(_command, x, y, 1);
    }

    private bool CompleteDevelopmentNonfinite(ForwardFrameInput input, CompiledRenderGraph graph, bool sharedPublication)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.OutputValidation);
#endif
        if (ProductPacingSample || _developmentReadback is null) return false;
        var reports = MemoryMarshal.Cast<byte, uint>(ReadPipelineBuffer(_developmentReadback, checked((int)_developmentReadback.Bytes)));
        bool invalid = false;
        foreach (var (id, output) in _developmentOutputs)
        {
            var report = reports.Slice(output.Index * DevelopmentReportWords, DevelopmentReportWords);
            if (report[0] == 0) continue;
            invalid = true;
#if SHADER_DEVELOPMENT_WORKER
            if (id == "extracted" && DevelopmentMaterialNonfinite is { } diagnose && !_developmentMaterialFaultObserved)
            {
                uint pixel = report[1];
                uint[] sample = report[2..].ToArray();
                // Reading an opaque pixel's ObjectId submits a transfer. A shared
                // frame must commit its own submit serial before that can happen.
                if (sharedPublication)
                    _pendingDevelopmentMaterialDiagnostic = () => ReportDevelopmentMaterialFault(input, graph, pixel, sample, diagnose);
                else
                    ReportDevelopmentMaterialFault(input, graph, pixel, sample, diagnose);
            }
#endif
            if (_reportedDevelopmentNonfinite) continue;
            var step = _effectSteps.FirstOrDefault(s => s.Output == id || s.Custom?.OutputResources.Contains(id) == true);
            string pass = step?.Id ?? id;
            string location = output.Width != 0 && report[1] < output.Width * output.Height
                ? $"example=({report[1] % output.Width},{report[1] / output.Width}) extent={output.Width}x{output.Height}"
                : $"exampleElement={report[1]}";
            string program = step?.Custom?.Shader?.Program.EntryPoint ?? "engine";
            if (id == "extracted")
            {
                var programs = _materialProgramLibrary?.Programs.Keys;
                if (programs is not null) program = string.Join(",", programs);
                var source = MaterialNonfiniteError("PIPELINE_NONFINITE_RESULT", MemoryMarshal.Cast<uint, float>(report[2..]).ToArray()).ShaderSource;
                if (source is not null) location += $" source={source.File}:{source.Line}:{source.Column}";
            }
            string detail = $"resource={id} pass={pass} program={program} count={report[0]} {location} history=held";
            FirstDevelopmentNonfinite ??= detail;
            Console.WriteLine($"PIPELINE_NONFINITE_RESULT: {detail}");
            Console.WriteLine("Hint: Skeleton GLSL templates normally check only final output. A development session automatically re-checks a material with a non-finite final output. "
                + AuthorShaderComposition.PerNodeHint);
        }
        _reportedDevelopmentNonfinite |= invalid;
        return invalid;
    }

    private void DestroyDevelopmentNonfinite()
    {
        if (_developmentPipeline.Handle != 0) { _vk.DestroyPipeline(_device, _developmentPipeline, null); Destroyed(); }
        if (_developmentPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, _developmentPool, null); Destroyed();
            foreach (var output in _developmentOutputs.Values) if (output.Set.Handle != 0) Destroyed();
            if (_developmentPack.Handle != 0) Destroyed();
        }
        if (_developmentLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _developmentLayout, null); Destroyed(); }
        if (_developmentDescriptors.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _developmentDescriptors, null); Destroyed(); }
        _developmentOutputs.Clear();
    }
}
