using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Borrowed from the permanent render host. A renderer neither schedules Vulkan work on these
    // workers nor owns their lifetime; host Close joins them even if native retirement fails.
    private RenderCpuJobService? _cpuJobs;
    private RenderOwnedMeshCopyCache? _ownedMeshCopies;
    private RenderOwnedMaterialCopyCache? _ownedMaterialCopies;
    private readonly bool _legacyOwnedMeshCopies=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_OWNED_MESH_COPIES")=="1";

    internal void ConfigureCpuJobs(RenderCpuJobService service)
    {
        Own();
        ArgumentNullException.ThrowIfNull(service);
        if (_cpuJobs is not null || HasPendingGpuFrames || service.Inspect().Closed)
            throw new RenderContractException("RENDER_CPU_JOBS_BINDING");
        _cpuJobs = service;
        if(!_legacyOwnedMeshCopies){_ownedMeshCopies=new();_ownedMaterialCopies=new();}
    }
    internal RenderOwnedMeshCopyObservation? InspectOwnedMeshCopies()
    {if(_ownerThread!=Environment.CurrentManagedThreadId)throw new RenderContractException("RENDER_THREAD");return _ownedMeshCopies?.Inspect();}
}
