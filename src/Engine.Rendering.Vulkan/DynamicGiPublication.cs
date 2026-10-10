using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed class PreparedDynamicGiUpdate : IDisposable
{
    internal PreparedProbeUpdate ProbeUpdate { get; }
    internal DynamicGiSource CapturedSource { get; }
    internal long StartedTick { get; }
    internal DynamicGiUpdatePolicy Policy { get; }
    public PreparedPipelineChange PipelineChange => ProbeUpdate.PipelineChange;
    public StaticProbePipelineAsset Asset => ProbeUpdate.Asset;
    public DynamicGiPublicationReceipt PreparedPublication { get; }
    internal PreparedDynamicGiUpdate(PreparedProbeUpdate update, DynamicGiSource captured, long started,
        DynamicGiUpdatePolicy policy, DynamicGiPublicationReceipt receipt)
    { ProbeUpdate = update; CapturedSource = captured; StartedTick = started; Policy = policy; PreparedPublication = receipt; }
    public void Dispose() => ProbeUpdate.Dispose();
}
public sealed record DynamicGiApplyResult(DynamicProbeApplyResult Application, DynamicGiPublicationReceipt? Publication);

public sealed partial class RenderAuthoringJob
{
    /// <summary>Prove the actual captured Source separately from live Source freshness; never relabel an old snapshot as current.</summary>
    public PreparedDynamicGiUpdate PrepareDynamicGiUpdate(PipelineDevelopmentSession session, long expectedRevision,
        StaticProbePipelineAsset archive, DynamicProbeUpdateResult generation, DynamicGiSource capturedSource,
        DynamicGiSource currentSource, long captureStartedTick, long currentTick, RenderSceneFrame display,
        DynamicGiUpdatePolicy? policy = null, RenderBackgroundOptions? options = null)
    {
        Own(); ArgumentNullException.ThrowIfNull(capturedSource); ArgumentNullException.ThrowIfNull(currentSource);
        policy ??= new(); var receipt = DynamicGiPublicationReceipt.Require(capturedSource, currentSource, captureStartedTick, currentTick, policy);
        RequireDynamicGiGeneration(generation, capturedSource);
        currentSource.RequireDisplay(display);
        if (session.Composition?.SceneId != capturedSource.Scope.DisplaySceneId) throw new RenderContractException("DYNAMIC_GI_SCOPE_CHANGED");
        var update = PrepareProbeUpdate(session, expectedRevision, archive, generation, capturedSource.Input.Package,
            capturedSource.Input.Source, display, options);
        return new(update, capturedSource, captureStartedTick, policy with { }, receipt);
    }
    /// <summary>Recheck live identity, hash/explicit lag and age at the adoption boundary. Rejection keeps old renderer and History.</summary>
    public DynamicGiApplyResult TryCommitDynamicGiUpdate(PipelineDevelopmentSession session, PreparedDynamicGiUpdate prepared,
        DynamicGiSource currentSource, long currentTick, RenderSceneFrame display)
    {
        Own(); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(prepared);
        try
        {
            var captured = prepared.CapturedSource;
            var receipt = DynamicGiPublicationReceipt.Require(captured, currentSource, prepared.StartedTick, currentTick, prepared.Policy);
            RequireDynamicGiGeneration(prepared.ProbeUpdate.Generation, captured);
            currentSource.RequireDisplay(display);
            if (session.Composition?.SceneId != captured.Scope.DisplaySceneId) throw new RenderContractException("DYNAMIC_GI_SCOPE_CHANGED");
            if (!prepared.PipelineChange.Ready)
                return new(new(false, session.Revision, prepared.PipelineChange.Inspect().Code ?? "PIPELINE_CANDIDATE_PENDING", null, null), null);
            ForwardRenderer.ValidateCompositionFrame(prepared.Asset.Package.ColorPipeline!, display, captured.Scope.DisplaySceneId);
            RequireProbeDefaults(prepared.Asset, prepared.ProbeUpdate.Generation, display);
            var applied = TryCommitProbeUpdate(session, prepared.ProbeUpdate, captured.Input.Package, captured.Input.Source);
            return new(applied, applied.Applied ? receipt : null);
        }
        catch (Exception error) when (Recoverable(error))
        {
            string code = error is RenderContractException contract ? contract.Code : error.GetType().Name;
            prepared.PipelineChange.Reject(code); return new(new(false, session.Revision, code, null, null), null);
        }
    }
    private static void RequireDynamicGiGeneration(DynamicProbeUpdateResult generation, DynamicGiSource source)
    {
        RequireProbeSource(generation, source.Input.Package, source.Input.Source);
        if (generation.SourceInputSha256 != source.SourceInputSha256 || generation.Probe.SpecularOptions != source.Recipe || generation.Probe.SpecularProbe is not { } specular
            || specular.SpecularCube.Size != source.Recipe.SpecularSize || specular.ParallaxBox != source.Recipe.ParallaxBox)
            throw new RenderContractException("DYNAMIC_GI_RECIPE_CHANGED");
    }
}
