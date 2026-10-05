using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _legacyDeferredDiagnosticStaging=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING")=="1";
    private bool SharedDeferredDiagnostics=>IsDeferred&&!_legacyDeferredDiagnosticStaging;
    public string DeferredDiagnosticStagingMode{get{Own();return SharedDeferredDiagnostics?"shared-renderer":"private-reference";}}

    // Callers complete the previous fence and export into owned CPU arrays before reuse.
    // Public GPU outputs remain independently owned and retained.
    private NativeBuffer EnsureTensorReadback(ulong bytes)
    {
        if(_pipelineTensorReadback is null||_pipelineTensorReadback.Bytes<bytes)
        {
            if(_pipelineTensorReadback is{}old){_pipelineTensorReadback=null;Free(old);}
            _pipelineTensorReadback=Buffer(bytes,BufferUsageFlags.TransferDstBit);
        }
        return _pipelineTensorReadback;
    }
    private NativeBuffer EnsureDiagnosticReadback(ref NativeBuffer? privateStaging,ulong bytes)
    {
        if(SharedDeferredDiagnostics)return EnsureTensorReadback(bytes);
        if(privateStaging is null||privateStaging.Bytes<bytes)
        {
            if(privateStaging is{}old){privateStaging=null;Free(old);}
            privateStaging=Buffer(bytes,BufferUsageFlags.TransferDstBit);
        }
        return privateStaging;
    }
}
