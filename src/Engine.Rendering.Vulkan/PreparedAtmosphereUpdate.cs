using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Small preparation receipt. Timings and GPU retirement belong to PipelineChange; Cook counts belong to the private worker job.</summary>
public sealed record PreparedAtmosphereUpdateObservation(long RequestId, long SourceRevision, string SourceInputSha256,
    int CookCount, int CacheHits, RenderingAuthoringDiagnostic[] Diagnostics, PreparedPipelineChangeObservation PipelineChange);

/// <summary>One private, complete atmosphere candidate. No worker can publish its bundle or acknowledge the controller.
/// Dispose requests cancellation without joining; Completion observes candidate or previous-renderer GPU retirement.</summary>
public sealed class PreparedAtmosphereUpdate : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly PipelineDevelopmentSession session;
    private readonly AtmosphereBackgroundBuildState build;
    private AtmosphereRuntimeController? controller;
    private AtmosphereUpdateGeneration? generation;
    private bool disposed;
    public PreparedPipelineChange PipelineChange { get; }
    public Task Completion => PipelineChange.Completion;
    public bool Ready => !disposed && PipelineChange.Ready;
    public long RequestId { get; }
    public long SourceRevision { get; }
    public string SourceInputSha256 { get; }

    internal PreparedAtmosphereUpdate(PipelineDevelopmentSession session, AtmosphereRuntimeController controller,
        AtmosphereUpdateGeneration generation, PreparedPipelineChange pipelineChange, AtmosphereBackgroundBuildState build)
    {
        this.session = session; this.controller = controller; this.generation = generation; this.build = build;
        PipelineChange = pipelineChange; RequestId = generation.RequestId; SourceRevision = generation.Bundle.Source.Revision;
        SourceInputSha256 = generation.Bundle.Source.InputSha256;
    }

    public PreparedAtmosphereUpdateObservation Inspect()
    {
        Own(); var receipt = build.Read();
        return new(RequestId, SourceRevision, SourceInputSha256, receipt.CookCount, receipt.CacheHits,
            receipt.Diagnostics.Select(d => d with { ConnectionPath = d.ConnectionPath.ToArray() }).ToArray(), PipelineChange.Inspect());
    }

    internal AtmosphereUpdateGeneration RequireOwner(PipelineDevelopmentSession target, AtmosphereRuntimeController atmosphere)
    {
        Own();
        if (!ReferenceEquals(target, session)) throw new RenderContractException("PIPELINE_CANDIDATE_OWNER");
        if (disposed) throw new RenderContractException("ATMOSPHERE_RUNTIME_CANDIDATE_CANCELED");
        if (generation is null) throw new RenderContractException("ATMOSPHERE_RUNTIME_CANDIDATE_CONSUMED");
        if (!ReferenceEquals(atmosphere, controller)) throw new RenderContractException("ATMOSPHERE_RUNTIME_CANDIDATE_OWNER");
        return generation;
    }

    // Only the owner releases the lease. The worker uses a private immutable bundle captured at preparation,
    // and never reads this wrapper, the current Source, the Session or the controller's accepted state.
    internal void ReleaseLease() { Own(); generation = null; controller = null; }
    internal void Reject(string code) { Own(); PipelineChange.Reject(code); ReleaseLease(); }
    public void Dispose()
    {
        Own(); if (disposed) return; disposed = true; PipelineChange.Dispose(); ReleaseLease();
    }
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}

internal sealed record AtmosphereBackgroundBuildReceipt(int CookCount, int CacheHits, RenderingAuthoringDiagnostic[] Diagnostics);
internal sealed class AtmosphereBackgroundBuildState
{
    private AtmosphereBackgroundBuildReceipt receipt = new(0, 0, []);
    internal AtmosphereBackgroundBuildReceipt Read() => Volatile.Read(ref receipt);
    internal void Write(RenderAuthoringBuildResult result) => Volatile.Write(ref receipt,
        new(result.CookCount, result.CacheHits, result.Diagnostics.Select(d => d with { ConnectionPath = d.ConnectionPath.ToArray() }).ToArray()));
}

public sealed partial class RenderAuthoringJob
{
    internal Func<ShaderDevelopmentCooker> SnapshotAtmosphereBackgroundCooker()
    { Own(); return cooker.SnapshotBackgroundCooker(); }
}

public sealed partial class ShaderDevelopmentCooker
{
    /// <summary>Freeze bounded cache maps on their owner. File arrays are private, immutable owned Cook products;
    /// map edits, BeginJob and disposal of the original job cannot change this snapshot.</summary>
    internal Func<ShaderDevelopmentCooker> SnapshotBackgroundCooker()
    {
        Own();
        static Dictionary<string, Dictionary<string, byte[]>> Snapshot(Dictionary<string, Dictionary<string, byte[]>> source)
            => source.ToDictionary(p => p.Key, p => new Dictionary<string, byte[]>(p.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        var post = Snapshot(postCache); var material = Snapshot(materialCache);
        var geometry = Snapshot(gBufferCache); var lighting = Snapshot(gBufferLightingCache);
        string root = engineRoot, output = Path.Combine(outputRoot, "background-atmosphere-" + Guid.NewGuid().ToString("N"));
        string? persistent = persistentCache?.DirectoryPath;
        return () =>
        {
            var fork = new ShaderDevelopmentCooker(root, output, persistent);
            try
            {
                void Restore(Dictionary<string, Dictionary<string, byte[]>> source, Dictionary<string, Dictionary<string, byte[]>> target)
                { foreach (var item in source) { fork.Capacity(); fork.Store(target, item.Key, item.Value); } }
                Restore(post, fork.postCache); Restore(material, fork.materialCache);
                Restore(geometry, fork.gBufferCache); Restore(lighting, fork.gBufferLightingCache);
                return fork;
            }
            catch { fork.Dispose(); throw; }
        };
    }
}

public sealed partial class PipelineDevelopmentSession
{
    // The existing candidate lane supplies this token to CPU declaration/Cook work as well as GPU validation.
    // No extra Task or GPU lane is created, and the accepted owner continues drawing until idle adoption.
    internal PreparedPipelineChange PrepareAtmosphereOwned(long expectedRevision, RenderSceneFrame scene,
        Func<CancellationToken, OwnedPipelinePreparation> create, RenderBackgroundOptions? options)
    {
        Own(); if (expectedRevision != Revision) throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        if (backgroundChange is not null && !backgroundChange.Completion.IsCompleted) throw new RenderContractException("PIPELINE_CANDIDATE_BUSY");
        current.RequireIdleTransfer(); return backgroundChange = new(this, expectedRevision, scene, create, options);
    }
    // New resource classes still pass the same immutable fixed-SPIR-V ownership checks as synchronous authoring.
    internal static RenderPipelineShaderPaths OwnAtmospherePreparationEffects(RenderPipelineShaderPaths next) => OwnFixed(next);
}
