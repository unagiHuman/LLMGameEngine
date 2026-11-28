using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _gpuProfileDetailsEnabled =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_VIEWS") == "1";
    private QueryPool _gpuProfileDetailQueries;
    private int _gpuProfileDetailCapacity;
    private readonly List<string> _gpuProfileDetailIds = [];

    private void InitializeGpuProfileDetails()
    {
        if (!_gpuProfileActive || !_gpuProfileDetailsEnabled || _timestampBits == 0) return;
        _gpuProfileDetailIds.Clear();
        // The profiled shared path is synchronous. All uses of the old pool have completed.
        int capacity = checked(_renderViewTargets.Count + 3); // main, overlay, publication
        if (_gpuProfileDetailCapacity >= capacity) return;
        DestroyGpuProfileDetails();
        var create = new QueryPoolCreateInfo
        {
            SType = StructureType.QueryPoolCreateInfo,
            QueryType = QueryType.Timestamp,
            QueryCount = checked((uint)capacity * 2)
        };
        Check(_vk.CreateQueryPool(_device, in create, null, out _gpuProfileDetailQueries), "CreateGpuProfileDetailQueries");
        Created();
        _gpuProfileDetailCapacity = capacity;
    }

    private int BeginGpuProfileDetail(string id, bool afterExistingCommands = true)
    {
        if (!_gpuProfileActive || _gpuProfileDetailQueries.Handle == 0) return -1;
        int index = _gpuProfileDetailIds.Count;
        _gpuProfileDetailIds.Add(id);
        uint query = (uint)index * 2;
        _vk.CmdResetQueryPool(_command, _gpuProfileDetailQueries, query, 2);
        _vk.CmdWriteTimestamp(_command, afterExistingCommands ? PipelineStageFlags.BottomOfPipeBit :
            PipelineStageFlags.TopOfPipeBit, _gpuProfileDetailQueries, query);
        return index;
    }

    private void EndGpuProfileDetail(int index)
    {
        if (index >= 0)
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _gpuProfileDetailQueries, (uint)index * 2 + 1);
    }

    private ForwardGpuTimestamp[] ReadGpuProfileDetails()
    {
        var records = new ForwardGpuTimestamp[_gpuProfileDetailIds.Count];
        ulong* ticks = stackalloc ulong[2];
        for (int i = 0; i < records.Length; i++)
        {
            uint query = (uint)i * 2;
            var result = _vk.GetQueryPoolResults(_device, _gpuProfileDetailQueries, query, 2, 16, ticks, 8, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result, "GpuProfileDetailQuery");
            bool ready = result == Result.Success;
            records[i] = new(_gpuProfileDetailIds[i], _gpuProfileDetailQueries.Handle, query, query + 1,
                ready ? ticks[0] : null, ready ? ticks[1] : null, _timestampPeriod, _timestampBits, (int)result);
        }
        return records;
    }

    private void DestroyGpuProfileDetails()
    {
        if (_gpuProfileDetailQueries.Handle == 0) return;
        _vk.DestroyQueryPool(_device, _gpuProfileDetailQueries, null);
        _gpuProfileDetailQueries = default;
        _gpuProfileDetailCapacity = 0;
        Destroyed();
    }
}
