using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _colorStatisticsRequested = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_COLOR_STATISTICS") == "1";
    private readonly string? _profileColorExperiment = GpuProfileOutput.DirectoryPath is not null
        ? Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_COLOR_EXPERIMENT") : null;
    private bool _colorStatisticsSupported;
    private bool CollectColorStatistics => _colorStatisticsSupported || _measureWindowProfile && _windowProfileStatisticsSupported;
    private QueryPool _colorStatisticsPool;
    private uint _colorStatisticsCapacity;
    private readonly List<(string Id, uint Width, uint Height)> _colorStatisticsViews = [];

    private void ResetColorStatistics()
    {
        if (!CollectColorStatistics || !_gpuProfileActive) return;
        _colorStatisticsViews.Clear();
        uint capacity = checked(1u + (uint)_renderViewTargets.Count);
        if (_colorStatisticsCapacity < capacity)
        {
            DestroyColorStatistics();
            var create = new QueryPoolCreateInfo
            {
                SType = StructureType.QueryPoolCreateInfo,
                QueryType = QueryType.PipelineStatistics,
                QueryCount = capacity,
                PipelineStatistics = QueryPipelineStatisticFlags.InputAssemblyPrimitivesBit |
                    QueryPipelineStatisticFlags.VertexShaderInvocationsBit |
                    QueryPipelineStatisticFlags.ClippingPrimitivesBit |
                    QueryPipelineStatisticFlags.FragmentShaderInvocationsBit
            };
            Check(_vk.CreateQueryPool(_device, in create, null, out _colorStatisticsPool), "CreateColorStatisticsPool");
            Created();
            _colorStatisticsCapacity = capacity;
        }
        _vk.CmdResetQueryPool(_command, _colorStatisticsPool, 0, capacity);
    }

    private int BeginColorStatistics(uint width, uint height)
    {
        if (!_gpuProfileActive || !CollectColorStatistics || _colorStatisticsPool.Handle == 0 || _recordingOutputViewport is not null) return -1;
        int index = _colorStatisticsViews.Count;
        _colorStatisticsViews.Add((_recordingRenderView is { } view ? "view-offscreen-" + view.Key.Id : "view-main", width, height));
        _vk.CmdBeginQuery(_command, _colorStatisticsPool, (uint)index, 0);
        return index;
    }

    private GpuProfileColorStatisticsReport ReadColorStatistics()
    {
        var views = new GpuProfileColorStatistics[_colorStatisticsViews.Count];
        ulong* counters = stackalloc ulong[4];
        for (int i = 0; i < views.Length; i++)
        {
            var view = _colorStatisticsViews[i];
            // Vulkan returns selected counters in increasing bit order.
            const int bytes = 4 * sizeof(ulong);
            var result = _vk.GetQueryPoolResults(_device, _colorStatisticsPool, (uint)i, 1,
                bytes, counters, bytes, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result, "ReadColorStatistics");
            bool ready = result == Result.Success;
            views[i] = new(view.Id, view.Width, view.Height, (int)result,
                ready ? counters[0] : null, ready ? counters[1] : null, ready ? counters[2] : null, ready ? counters[3] : null);
        }
        return new(CollectColorStatistics, views);
    }

    private void DestroyColorStatistics()
    {
        if (_colorStatisticsPool.Handle == 0) return;
        _vk.DestroyQueryPool(_device, _colorStatisticsPool, null);
        _colorStatisticsPool = default;
        _colorStatisticsCapacity = 0;
        Destroyed();
    }
}
