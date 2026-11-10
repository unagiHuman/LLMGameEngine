using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    internal (ForwardShaderPaths Forward, RenderPipelineShaderPaths Effects) OwnedRuntimePaths()
        => (new ForwardShaderPaths("", "", "", "", "", "") { MaterialPackage = material, MaterialPrograms = MaterialPrograms, OwnedUiVertex = uiVertex, OwnedUiFragment = uiFragment, PipelineCacheIdentity = PayloadSha256 },
            new RenderPipelineShaderPaths("") { AuthoredPost = post, ColorPipeline = ColorPipeline, OwnedEffects = effects, OwnedImagePacking = imagePacking, OwnedTransientValidation = transientValidation, OwnedGeometryValidation = geometryValidation });
}
public sealed partial class PipelineDevelopmentSession
{
    /// <summary>Validate and atomically apply a fully owned package. Failure keeps the active renderer; success starts cold History.</summary>
    public PipelineApplyResult TryApplyOwned(long expectedRevision, DevelopmentPipelinePackage package, RenderSceneFrame scene)
    {
        Own(); if (expectedRevision != Revision) return new(false, Revision, "PIPELINE_REVISION_CONFLICT", null, null, null);
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(scene);
        try
        {
            var plan = package.ColorPipeline ?? throw new RenderContractException("DYNAMIC_PROBE_COMPOSITION_REQUIRED");
            string sceneId = plan.Composition?.SceneId ?? throw new RenderContractException("DYNAMIC_PROBE_COMPOSITION_REQUIRED");
            ForwardRenderer.ValidateCompositionFrame(plan, scene, sceneId);
        }
        catch (RenderContractException error) { return new(false, Revision, error.Code, null, null, null); }
        var paths = package.OwnedRuntimePaths();
        return TryApplyCore(expectedRevision, paths.Forward, package.Settings, paths.Effects, scene.ToForwardFrameInput(), null);
    }
}
public sealed record DynamicProbeApplyResult(bool Applied, long Revision, string? Code,
    StaticProbePipelineAsset? Asset, PipelineApplyResult? Application);
public sealed class PreparedProbeUpdate : IDisposable
{
    public PreparedPipelineChange PipelineChange { get; }
    public StaticProbePipelineAsset Asset => PipelineChange.Archive;
    internal DynamicProbeUpdateResult Generation { get; }
    internal PreparedProbeUpdate(PreparedPipelineChange change, DynamicProbeUpdateResult generation) { PipelineChange = change; Generation = generation; }
    public void Dispose() => PipelineChange.Dispose();
}

public sealed partial class RenderAuthoringJob
{
    /// <summary>Freeze current accepted values, then build and validate the owned Probe candidate on the bounded background lane.</summary>
    public PreparedProbeUpdate PrepareProbeUpdate(PipelineDevelopmentSession session, long expectedRevision,
        StaticProbePipelineAsset currentArchive, DynamicProbeUpdateResult completed,
        DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource, RenderSceneFrame displayScene, RenderBackgroundOptions? options = null)
    {
        Own(); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(currentArchive); ArgumentNullException.ThrowIfNull(displayScene);
        var snapshot = session.PreparationSnapshot(expectedRevision);
        RequireProbeSource(completed, capturePackage, currentSource); RequireProbeDefaults(currentArchive, completed, displayScene);
        return new(session.PrepareOwnedCore(expectedRevision, displayScene, () =>
        { var archive = currentArchive.WithPipeline(snapshot.Save()).WithProbe(completed.Probe, completed.Visibility); return new(archive.Package, archive); }, options), completed);
    }
    /// <summary>Nonblocking adoption of a ready, GPU-validated generation. A changed Revision or Source rejects it; old renderer/history remain intact.</summary>
    public DynamicProbeApplyResult TryCommitProbeUpdate(PipelineDevelopmentSession session, PreparedProbeUpdate prepared,
        DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource)
    {
        Own(); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(prepared);
        if (session.Revision != prepared.PipelineChange.ExpectedRevision)
        {
            var rejected = session.TryCommitPrepared(prepared.PipelineChange);
            return new(false, rejected.Revision, rejected.Code, null, rejected);
        }
        try
        {
            RequireProbeSource(prepared.Generation, capturePackage, currentSource);
            if (!prepared.PipelineChange.Ready) return new(false, session.Revision, prepared.PipelineChange.Inspect().Code ?? "PIPELINE_CANDIDATE_PENDING", null, null);
            var archive = prepared.Asset; var applied = session.TryCommitPrepared(prepared.PipelineChange);
            return new(applied.Applied, applied.Revision, applied.Code, applied.Applied ? archive : null, applied);
        }
        catch (Exception error) when (Recoverable(error))
        {
            string code = error is RenderContractException contract ? contract.Code : error.GetType().Name;
            prepared.PipelineChange.Reject(code); return new(false, session.Revision, code, null, null);
        }
    }
    private static void RequireProbeSource(DynamicProbeUpdateResult completed, DevelopmentPipelinePackage capturePackage, ForwardFrameInput source)
    {
        ArgumentNullException.ThrowIfNull(completed); ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(source);
        var old = completed.SourceBinding; var next = source.Binding;
        if (old.RunId != next.RunId || old.BuildHash != next.BuildHash || old.AssetHash != next.AssetHash || old.SimEpoch != next.SimEpoch || old.RenderEpoch != next.RenderEpoch)
            throw new RenderContractException("DYNAMIC_PROBE_SOURCE_IDENTITY");
        completed.Probe.RequireCurrentSource(capturePackage, source); completed.Visibility.RequireCurrentSource(completed.Probe, capturePackage, source);
    }
    private static void RequireProbeDefaults(StaticProbePipelineAsset archive, DynamicProbeUpdateResult completed, RenderSceneFrame frame)
    {
        var raw = frame.ToForwardFrameInput();
        foreach (var path in archive.Bindings.Where(b => b.ProbeId == completed.Probe.DiffuseProbe.Id && b.Target == StaticProbePipelineBindingTarget.MaterialDefault))
            if (raw.Scene.Materials.Any(m => m.Id == path.TargetId && m.ProgramBinding is not null)) throw new RenderContractException("DYNAMIC_PROBE_MATERIAL_OVERRIDE");
    }
    /// <summary>Publish a complete same-source generation using all currently accepted values, owned Cube paths and existing candidate validation. No Cook is invoked.</summary>
    public DynamicProbeApplyResult TryApplyProbeUpdate(PipelineDevelopmentSession session, long expectedRevision,
        StaticProbePipelineAsset currentArchive, DynamicProbeUpdateResult completed,
        DevelopmentPipelinePackage capturePackage, ForwardFrameInput currentSource, RenderSceneFrame displayScene)
    {
        Own(); ArgumentNullException.ThrowIfNull(session);
        if (expectedRevision != session.Revision) return new(false, session.Revision, "PIPELINE_REVISION_CONFLICT", null, null);
        try
        {
            ArgumentNullException.ThrowIfNull(currentArchive); ArgumentNullException.ThrowIfNull(completed);
            ArgumentNullException.ThrowIfNull(capturePackage); ArgumentNullException.ThrowIfNull(currentSource); ArgumentNullException.ThrowIfNull(displayScene);
            var old = completed.SourceBinding; var next = currentSource.Binding;
            if (old.RunId != next.RunId || old.BuildHash != next.BuildHash || old.AssetHash != next.AssetHash
                || old.SimEpoch != next.SimEpoch || old.RenderEpoch != next.RenderEpoch)
                throw new RenderContractException("DYNAMIC_PROBE_SOURCE_IDENTITY");
            completed.Probe.RequireCurrentSource(capturePackage, currentSource);
            completed.Visibility.RequireCurrentSource(completed.Probe, capturePackage, currentSource);
            var raw = displayScene.ToForwardFrameInput();
            foreach (var path in currentArchive.Bindings.Where(b => b.ProbeId == completed.Probe.DiffuseProbe.Id && b.Target == StaticProbePipelineBindingTarget.MaterialDefault))
                if (raw.Scene.Materials.Any(m => m.Id == path.TargetId && m.ProgramBinding is not null))
                    throw new RenderContractException("DYNAMIC_PROBE_MATERIAL_OVERRIDE");
            // Rebase on accepted Light/Uniform/Shadow values changed while capture was advancing.
            var candidate = currentArchive.WithPipeline(SaveCurrent(session)).WithProbe(completed.Probe, completed.Visibility);
            var application = session.TryApplyOwned(expectedRevision, candidate.Package, displayScene);
            return new(application.Applied, application.Revision, application.Code, application.Applied ? candidate : null, application);
        }
        catch (Exception error) when (Recoverable(error))
        { return new(false, session.Revision, error is RenderContractException contract ? contract.Code : error.GetType().Name, null, null); }
    }
}
