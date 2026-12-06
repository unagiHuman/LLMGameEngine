using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _shadowStatisticsRequested = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_STATISTICS") == "1";
    private readonly bool _profileTinyShadowViewport = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_TINY_VIEWPORT") == "1";
    private bool _shadowStatisticsSupported;
    private bool CollectShadowStatistics => _shadowStatisticsSupported || _measureWindowProfile && _windowProfileStatisticsSupported;
    private QueryPool _shadowStatisticsPool;
    private uint _shadowStatisticsCapacity;
    private readonly List<(string? LightId, int Face, uint Size)> _shadowStatisticsMaps = [];

    private void ResetShadowStatistics()
    {
        if (!CollectShadowStatistics || !_gpuProfileActive) return;
        _shadowStatisticsMaps.Clear();
        uint capacity = checked(1u + (uint)(_activeLocalShadows?.Layers.Length ?? 0));
        if (_shadowStatisticsCapacity < capacity)
        {
            DestroyShadowStatistics();
            var create = new QueryPoolCreateInfo
            {
                SType = StructureType.QueryPoolCreateInfo,
                QueryType = QueryType.PipelineStatistics,
                QueryCount = capacity,
                PipelineStatistics = QueryPipelineStatisticFlags.InputAssemblyPrimitivesBit |
                    QueryPipelineStatisticFlags.VertexShaderInvocationsBit |
                    QueryPipelineStatisticFlags.FragmentShaderInvocationsBit
            };
            Check(_vk.CreateQueryPool(_device, in create, null, out _shadowStatisticsPool), "CreateShadowStatisticsPool");
            Created();
            _shadowStatisticsCapacity = capacity;
        }
        _vk.CmdResetQueryPool(_command, _shadowStatisticsPool, 0, capacity);
    }

    private int BeginShadowStatistics(string? lightId, int face, uint size)
    {
        if (!_gpuProfileActive || !CollectShadowStatistics || _shadowStatisticsPool.Handle == 0) return -1;
        int index = _shadowStatisticsMaps.Count;
        _shadowStatisticsMaps.Add((lightId, face, size));
        _vk.CmdBeginQuery(_command, _shadowStatisticsPool, (uint)index, 0);
        return index;
    }

    private GpuProfileShadowStatisticsReport ReadShadowStatistics()
    {
        var maps = new GpuProfileShadowStatistics[_shadowStatisticsMaps.Count];
        ulong* counters = stackalloc ulong[3];
        for (int i = 0; i < maps.Length; i++)
        {
            var map = _shadowStatisticsMaps[i];
            // Vulkan returns selected counters in increasing bit order.
            const int bytes = 3 * sizeof(ulong);
            var result = _vk.GetQueryPoolResults(_device, _shadowStatisticsPool, (uint)i, 1,
                bytes, counters, bytes, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result, "ReadShadowStatistics");
            bool ready = result == Result.Success;
            maps[i] = new(map.LightId, map.Face, map.Size, (int)result,
                ready ? counters[0] : null, ready ? counters[1] : null, ready ? counters[2] : null);
        }
        return new(CollectShadowStatistics, maps);
    }

    private void DestroyShadowStatistics()
    {
        if (_shadowStatisticsPool.Handle == 0) return;
        _vk.DestroyQueryPool(_device, _shadowStatisticsPool, null);
        _shadowStatisticsPool = default;
        _shadowStatisticsCapacity = 0;
        Destroyed();
    }
}
