using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _gpuProfileDetailsEnabled =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_VIEWS") == "1";
    private readonly bool _gpuProfileDrawsEnabled =
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DRAWS") == "1";
    private readonly bool _gpuProfileShadowDrawsEnabled = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_DRAWS") == "1";
    private bool ProfileViewTimings => _gpuProfileDetailsEnabled || _measureWindowProfile;
    private bool ProfileDrawTimings => _gpuProfileDrawsEnabled || _measureWindowProfile;
    private bool ProfileShadowDrawTimings => _gpuProfileShadowDrawsEnabled || _measureWindowProfile;
    private const int MaxShadowDrawTimings = 2048;
    private int _remainingShadowDrawTimings;
    private readonly bool _gpuProfileCoverageRequested =
        GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DRAW_COVERAGE") == "1";
    private bool _gpuProfilePreciseCoverage;
    private bool _recordMainDrawProfile;
    private bool _recordTransparentDrawProfile;
    /// <summary>Set while an additional view records its draws with ENGINE_GPU_PROFILE_DRAWS=1; draws are named
    /// view-draw/{view id}/{material}/{program}/{object}/{instances}/{face}.</summary>
    private string? _recordViewDrawProfile;
    private QueryPool _gpuProfileDetailQueries;
    private QueryPool _gpuProfileCoverageQueries;
    private int _gpuProfileDetailCapacity;
    private readonly List<string> _gpuProfileDetailIds = [];
    private readonly List<int> _gpuProfileDrawQueries = [];

    private void InitializeGpuProfileDetails()
    {
        if (!_gpuProfileActive || !(ProfileViewTimings || ProfileDrawTimings || ProfileShadowDrawTimings) || _timestampBits == 0) return;
        _gpuProfileDetailIds.Clear();
        _gpuProfileDrawQueries.Clear();
        _remainingShadowDrawTimings = ProfileShadowDrawTimings ? MaxShadowDrawTimings : 0;
        // The profiled shared path is synchronous. All uses of the old pool have completed.
        int capacity = checked(2 * _renderViewTargets.Count + 3); // view raster + publication, main, overlay, shared publication
        if (ProfileViewTimings && ProfileSceneWork)
            capacity = checked(capacity + 1 + (_activeLocalShadows?.Layers.Length ?? 0));
        // Each visible instance draws at most twice (two-sided materials). The other
        // queries cover the attachment boundaries, background, UI and MSAA resolve.
        if (ProfileDrawTimings) capacity = checked(capacity + 4 * ForwardGeometryVisibleCount + 5);
        if (ProfileDrawTimings) foreach (var view in _renderViewTargets)
        {
            int phases = view.Input?.ThreeDepthPrepass == true ? 2 : 1;
            capacity = checked(capacity + phases * 2 * view.VisibleCount);
        }
        capacity = checked(capacity + _remainingShadowDrawTimings);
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
        if (_gpuProfileDrawsEnabled && _gpuProfilePreciseCoverage)
        {
            create.QueryType = QueryType.Occlusion;
            create.QueryCount = (uint)capacity;
            Check(_vk.CreateQueryPool(_device, in create, null, out _gpuProfileCoverageQueries), "CreateGpuProfileCoverageQueries");
            Created();
        }
    }

    private void ResetGpuProfileDrawQueries()
    {
        ResetShadowStatistics();
        ResetColorStatistics();
        // Vulkan query resets must be outside a render pass.
        if (!(ProfileDrawTimings || ProfileShadowDrawTimings) || !_gpuProfileActive || _gpuProfileDetailCapacity == 0) return;
        _vk.CmdResetQueryPool(_command, _gpuProfileDetailQueries, 0, (uint)_gpuProfileDetailCapacity * 2);
        if (_gpuProfileCoverageQueries.Handle != 0)
            _vk.CmdResetQueryPool(_command, _gpuProfileCoverageQueries, 0, (uint)_gpuProfileDetailCapacity);
    }

    private int BeginGpuProfileDetail(string id, bool afterExistingCommands = true)
    {
        if (!_gpuProfileActive || !(ProfileViewTimings || ProfileDrawTimings || ProfileShadowDrawTimings) ||
            _gpuProfileDetailQueries.Handle == 0) return -1;
        int index = _gpuProfileDetailIds.Count;
        if (index >= _gpuProfileDetailCapacity)
            throw new InvalidOperationException("Forward GPU detail query capacity exceeded.");
        _gpuProfileDetailIds.Add(id);
        uint query = (uint)index * 2;
        if (!(ProfileDrawTimings || ProfileShadowDrawTimings)) _vk.CmdResetQueryPool(_command, _gpuProfileDetailQueries, query, 2);
        _vk.CmdWriteTimestamp(_command, afterExistingCommands ? PipelineStageFlags.BottomOfPipeBit :
            PipelineStageFlags.TopOfPipeBit, _gpuProfileDetailQueries, query);
        return index;
    }

    private void EndGpuProfileDetail(int index)
    {
        if (index >= 0)
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _gpuProfileDetailQueries, (uint)index * 2 + 1);
    }

    private sealed class ShadowDrawTimings(ForwardRenderer renderer, string lightId, int face)
    {
        private (int Material, int Mesh, bool Mirrored)? _key;
        private int _query = -1;
        public int Omitted { get; private set; }

        public void Begin(ForwardScene scene, ForwardInstance instance, bool mirrored)
        {
            var key = (instance.ShadowMaterialIndex, instance.ShadowMeshIndex, mirrored);
            if (_key == key) return;
            renderer.EndGpuProfileDetail(_query);
            _query = -1;
            _key = key;
            if (renderer._remainingShadowDrawTimings == 0)
            {
                Omitted++;
                return;
            }
            renderer._remainingShadowDrawTimings--;
            string material = scene.Materials[instance.ShadowMaterialIndex].Id;
            string program = renderer._materials[material].Program?.Id ?? "default";
            string mesh = scene.Meshes[instance.ShadowMeshIndex].Id;
            _query = renderer.BeginGpuProfileDetail($"shadow-draw/{lightId}/{face}/{material}/{program}/{mesh}/{(mirrored ? 1 : 0)}");
        }

        public void End() => renderer.EndGpuProfileDetail(_query);
    }

    private int BeginGpuProfileMainDraw(string materialId, string programId, uint objectId, int instances, int face,
        bool depthPrepass = false)
    {
        if (!_recordMainDrawProfile && !_recordTransparentDrawProfile && _recordViewDrawProfile is null) return -1;
        // Additional views share the pool; a view whose draws were not counted at initialization is left unprofiled.
        if (_recordViewDrawProfile is not null && _gpuProfileDetailIds.Count >= _gpuProfileDetailCapacity - 1) return -1;
        int index = BeginGpuProfileDetail(_recordViewDrawProfile is { } view
            ? $"{(depthPrepass ? "view-depth-draw" : "view-draw")}/{view}/{materialId}/{programId}/{objectId}/{instances}/{face}"
            : $"{(_recordTransparentDrawProfile ? "transparent-draw" : "main-draw")}/{materialId}/{programId}/{objectId}/{instances}/{face}");
        if (index >= 0 && _gpuProfileCoverageQueries.Handle != 0)
        {
            _gpuProfileDrawQueries.Add(index);
            _vk.CmdBeginQuery(_command, _gpuProfileCoverageQueries, (uint)index, QueryControlFlags.PreciseBit);
        }
        return index;
    }

    private void EndGpuProfileMainDraw(int index)
    {
        if (index >= 0 && _gpuProfileCoverageQueries.Handle != 0)
            _vk.CmdEndQuery(_command, _gpuProfileCoverageQueries, (uint)index);
        EndGpuProfileDetail(index);
    }

    private GpuProfileDrawCoverage[]? ReadGpuProfileDrawCoverage()
    {
        if (_gpuProfileCoverageQueries.Handle == 0) return null;
        var records = new GpuProfileDrawCoverage[_gpuProfileDrawQueries.Count];
        for (int i = 0; i < records.Length; i++)
        {
            int query = _gpuProfileDrawQueries[i];
            ulong samples = 0;
            var result = _vk.GetQueryPoolResults(_device, _gpuProfileCoverageQueries, (uint)query, 1, 8, &samples, 8, QueryResultFlags.Result64Bit);
            if (result == Result.ErrorDeviceLost) Check(result, "GpuProfileCoverageQuery");
            records[i] = new(_gpuProfileDetailIds[query], result == Result.Success ? samples : null);
        }
        return records;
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
        if (_gpuProfileCoverageQueries.Handle != 0)
        {
            _vk.DestroyQueryPool(_device, _gpuProfileCoverageQueries, null);
            _gpuProfileCoverageQueries = default;
            Destroyed();
        }
        if (_gpuProfileDetailQueries.Handle == 0) return;
        _vk.DestroyQueryPool(_device, _gpuProfileDetailQueries, null);
        _gpuProfileDetailQueries = default;
        _gpuProfileDetailCapacity = 0;
        Destroyed();
    }
}
