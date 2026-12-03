using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

internal sealed record ForwardGpuWorkRecord(string Pass, int DrawCalls, int? Result,
    ulong? InputPrimitives, ulong? VertexInvocations, ulong? FragmentInvocations, ulong? ComputeInvocations);

public sealed unsafe partial class ForwardRenderer
{
    private const int GpuWorkQueryCount = 512;
    private readonly string? _gpuWorkMode = Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_PASS_WORK");
    private bool _gpuWorkStatisticsSupported;

    private bool RecordingGpuWork => _recordingIntervalCommand is not null && _gpuWorkMode is "time" or "statistics";

    private void ResetGpuWork(CommandBuffer command, GpuIntervalCommand timing)
    {
        if (_gpuWorkMode != "statistics") return;
        (timing.WorkPasses ??= []).Clear();
        timing.WorkDraws = 0;
        if (!_gpuWorkStatisticsSupported) return;
        if (timing.WorkPool.Handle == 0)
        {
            var create = new QueryPoolCreateInfo
            {
                SType = StructureType.QueryPoolCreateInfo,
                QueryType = QueryType.PipelineStatistics,
                QueryCount = GpuWorkQueryCount,
                PipelineStatistics = QueryPipelineStatisticFlags.InputAssemblyPrimitivesBit |
                    QueryPipelineStatisticFlags.VertexShaderInvocationsBit |
                    QueryPipelineStatisticFlags.FragmentShaderInvocationsBit |
                    QueryPipelineStatisticFlags.ComputeShaderInvocationsBit
            };
            Check(_vk.CreateQueryPool(_device, in create, null, out timing.WorkPool), "CreateForwardGpuWorkPool");
            Created();
        }
        _vk.CmdResetQueryPool(command, timing.WorkPool, 0, GpuWorkQueryCount);
    }

    private int BeginGpuWork(string id, bool statistics = true)
    {
        if (!RecordingGpuWork) return -1;
        var timing = _recordingIntervalCommand!;
        MarkGpuInterval("work-start/" + id);
        if (!statistics || timing.WorkPasses is not { } passes) return -1;
        if (passes.Count == GpuWorkQueryCount) { timing.Overflow = true; return -1; }
        int index = passes.Count;
        passes.Add((id, timing.WorkDraws));
        if (timing.WorkPool.Handle != 0)
            _vk.CmdBeginQuery(_command, timing.WorkPool, (uint)index, 0);
        return index;
    }

    private void EndGpuWork(string id, int index)
    {
        if (!RecordingGpuWork) return;
        var timing = _recordingIntervalCommand!;
        if (index >= 0)
        {
            var passes = timing.WorkPasses!;
            passes[index] = (id, timing.WorkDraws - passes[index].Draws);
            if (timing.WorkPool.Handle != 0)
                _vk.CmdEndQuery(_command, timing.WorkPool, (uint)index);
        }
        MarkGpuInterval("work-end/" + id);
    }

    private void CountGpuWorkDraw()
    {
        if (_recordingIntervalCommand is { WorkPasses: not null } timing) timing.WorkDraws++;
    }

    private ForwardGpuWorkRecord[]? ReadGpuWork(GpuIntervalCommand timing)
    {
        if (timing.WorkPasses is not { } passes) return null;
        var records = new ForwardGpuWorkRecord[passes.Count];
        const int bytes = 4 * sizeof(ulong);
        ulong* counters = stackalloc ulong[4];
        for (int i = 0; i < records.Length; i++)
        {
            var (id, draws) = passes[i];
            Result? result = timing.WorkPool.Handle == 0 ? null :
                _vk.GetQueryPoolResults(_device, timing.WorkPool, (uint)i, 1, bytes, counters, bytes, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result.Value, "ReadForwardGpuWork");
            bool available = result == Result.Success;
            records[i] = new(id, draws, (int?)result, available ? counters[0] : null,
                available ? counters[1] : null, available ? counters[2] : null, available ? counters[3] : null);
        }
        return records;
    }
}
