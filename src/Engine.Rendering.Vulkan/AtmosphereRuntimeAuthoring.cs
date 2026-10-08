using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One synchronous owner-thread transaction from a complete atmosphere lease to the existing validated authoring candidate.</summary>
public static class AtmosphereRuntimeAuthoring
{
    /// <summary>
    /// Freeze an update of the accepted composition's settings and fixed GPU products on the owner thread.
    /// SceneFactory and requirements enumeration execute on that owner; Compose executes on the single dedicated
    /// candidate worker and must use immutable captured inputs and only its supplied composer/bundle.
    /// The worker gets an independent development Job/Cooker with a bounded snapshot of the owner's Cook cache.
    /// CPU authoring, owned package construction and GPU validation happen before Ready without publishing a generation.
    /// This update entry requires an already accepted authored composition. Shared/presenting owners are explicitly refused.
    /// Caller must poll and commit on the original owner; identical Scene/Sun/Sky/IBL/Shadow dependencies remain the author's contract.
    /// </summary>
    public static PreparedAtmosphereUpdate PrepareUpdate(RenderAuthoringJob job, PipelineDevelopmentSession session, long expectedRevision,
        AtmosphereRuntimeController controller, AtmosphereUpdateGeneration generation,
        Func<AtmospherePreparedBundle, RenderSceneFrame> sceneFactory, string sceneId,
        Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor> compose, RenderTargetProfile profile,
        IEnumerable<RenderRequirement>? requirements = null, RenderBackgroundOptions? backgroundOptions = null)
    {
        ArgumentNullException.ThrowIfNull(job); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(generation); ArgumentNullException.ThrowIfNull(sceneFactory); ArgumentNullException.ThrowIfNull(compose);
        ArgumentNullException.ThrowIfNull(profile);
        controller.RequireCurrent(generation);
        var snapshot = session.PreparationSnapshot(expectedRevision);
        if (snapshot.Effects.AuthoredPost is not null) throw new RenderContractException("COLOR_PLAN_POST_CONFLICT");
        var capabilities = session.Capabilities;
        // Enumeration and SceneFactory are arbitrary owner callbacks. Recheck the exact lease after each one;
        // Session revision is checked again by PrepareAtmosphereOwned immediately before starting the worker.
        var fixedRequirements = requirements?.ToArray(); controller.RequireCurrent(generation);
        var bundle = generation.Bundle;
        var scene = sceneFactory(bundle) ?? throw new RenderContractException("ATMOSPHERE_RUNTIME_SCENE_REQUIRED");
        controller.RequireCurrent(generation);
        var fork = job.SnapshotAtmosphereBackgroundCooker();
        var buildState = new AtmosphereBackgroundBuildState();
        var pipeline = session.PrepareAtmosphereOwned(expectedRevision, scene, token =>
        {
            token.ThrowIfCancellationRequested();
            using var cooker = fork(); var worker = new RenderAuthoringJob(cooker);
            var build = worker.Build(composer => compose(composer, bundle), profile, capabilities,
                fixedRequirements, token, snapshot.Material.Fragment);
            buildState.Write(build); token.ThrowIfCancellationRequested();
            var plan = build.RequirePlan(); ForwardRenderer.ValidateCompositionFrame(plan, scene, sceneId);
            var effects = PipelineDevelopmentSession.OwnAtmospherePreparationEffects(snapshot.Effects with { ColorPipeline = plan, AuthoredPost = null });
            var payload = DevelopmentPipelinePackage.CreateAccepted(snapshot.Material, snapshot.Settings, snapshot.Forward,
                effects, plan, build.MaterialPrograms);
            token.ThrowIfCancellationRequested();
            return new(DevelopmentPipelinePackage.Load(payload));
        }, backgroundOptions);
        return new(session, controller, generation, pipeline, buildState);
    }

    /// <summary>Nonblocking owner-side adoption. Exact current Source, lease and Session revision are checked immediately
    /// before idle transfer; success alone acknowledges the complete bundle. Failed or stale candidates keep the old GPU owner.
    /// Completion includes asynchronous candidate/old-owner retirement, unlike the CPU controller's Completion.
    /// Build is null in this result; Inspect provides the background job's scalar Cook/cache receipt and bounded diagnostics.</summary>
    public static RenderAuthoringApplyResult TryCommitPrepared(PipelineDevelopmentSession session, AtmosphereRuntimeController controller,
        PreparedAtmosphereUpdate prepared)
    {
        ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(controller); ArgumentNullException.ThrowIfNull(prepared);
        AtmosphereUpdateGeneration generation = prepared.RequireOwner(session, controller);
        bool published = false;
        long transactionRevision = session.Revision;
        try
        {
            controller.RequireCurrent(generation);
            if (session.Revision != prepared.PipelineChange.ExpectedRevision)
                throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
            var observation = prepared.Inspect();
            if (!prepared.Ready)
            {
                if (observation.PipelineChange.Stage == PreparedPipelineChangeStage.Preparing)
                    return new(false, session.Revision, null, null, [RenderingAuthoringDiagnostics.Create("PIPELINE_CANDIDATE_PENDING",
                        "The private complete atmosphere candidate is still preparing; the accepted renderer remains active.",
                        revision: session.Revision)]);
                string failure = observation.PipelineChange.Code ?? "ATMOSPHERE_RUNTIME_APPLICATION_FAILED";
                AcknowledgeFailureIfCurrent(controller, generation, failure); prepared.Reject(failure);
                var application = new PipelineApplyResult(false, session.Revision, failure, null, observation.PipelineChange.CandidateTeardown, null);
                return new(false, session.Revision, null, application, BackgroundDiagnostics(observation, failure, session.Revision));
            }
            controller.RequireCurrent(generation);
            var applied = session.TryCommitPrepared(prepared.PipelineChange);
            if (!applied.Applied)
            {
                string failure = applied.Code ?? "ATMOSPHERE_RUNTIME_APPLICATION_FAILED";
                AcknowledgeFailureIfCurrent(controller, generation, failure); prepared.Reject(failure);
                return new(false, applied.Revision, null, applied, BackgroundDiagnostics(observation, failure, applied.Revision));
            }
            // After publication, an unexpected Ack exception is surfaced. It cannot be reported as old-owner rollback.
            published = true; controller.RequireCurrent(generation); controller.Acknowledge(generation, applied: true); prepared.ReleaseLease();
            return new(true, applied.Revision, null, applied, []);
        }
        catch (Exception error) when (!published && session.Revision == transactionRevision
            && error is not OutOfMemoryException and not StackOverflowException)
        {
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, "atmosphere-runtime-background", session.Revision);
            AcknowledgeFailureIfCurrent(controller, generation, diagnostic.Code); prepared.Reject(diagnostic.Code);
            return new(false, session.Revision, null, null, [diagnostic]);
        }
    }

    private static RenderingAuthoringDiagnostic[] BackgroundDiagnostics(PreparedAtmosphereUpdateObservation observation, string failure, long revision)
        => observation.Diagnostics.Length > 0 ? observation.Diagnostics : [RenderingAuthoringDiagnostics.Create(failure,
            "The private atmosphere candidate was rejected; the accepted renderer and complete bundle were retained.",
            subject: "atmosphere-runtime-background", revision: revision)];

    /// <summary>
    /// SceneFactory and Compose must author the same supplied bundle's direct sun, Environment, transport tables and dependent Shadows.
    /// The complete inputs and exact current request are checked; this helper does not prove which lighting values an arbitrary callback used.
    /// User callbacks must not publish or acknowledge a generation themselves. A failed pre-publication candidate retains the old renderer
    /// and old Accepted bundle. Once the GPU candidate is published, an unexpected acknowledgment error is propagated rather than called rollback.
    /// </summary>
    public static RenderAuthoringApplyResult TryApply(RenderAuthoringJob job, PipelineDevelopmentSession session, long expectedRevision,
        AtmosphereRuntimeController controller, AtmosphereUpdateGeneration generation,
        Func<AtmospherePreparedBundle, RenderSceneFrame> sceneFactory, string sceneId,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        Func<RenderAuthoringComposer, AtmospherePreparedBundle, RenderColor> compose, RenderTargetProfile profile,
        IEnumerable<RenderRequirement>? requirements = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(job); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(generation); ArgumentNullException.ThrowIfNull(sceneFactory); ArgumentNullException.ThrowIfNull(compose);
        ArgumentNullException.ThrowIfNull(settings); ArgumentNullException.ThrowIfNull(effects); ArgumentNullException.ThrowIfNull(profile);
        // Reject a wrong/expired lease before invoking any user code or creating an authoring candidate.
        controller.RequireCurrent(generation);
        long transactionRevision = session.Revision;
        bool published = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            controller.RequireCurrent(generation);
            // An IEnumerable may execute user code. Freeze it while still guarded, before the final compose/publication boundary.
            RenderRequirement[]? fixedRequirements = requirements?.ToArray();
            controller.RequireCurrent(generation);
            var scene = sceneFactory(generation.Bundle);
            controller.RequireCurrent(generation);
            if (scene is null) throw new RenderContractException("ATMOSPHERE_RUNTIME_SCENE_REQUIRED");
            cancellation.ThrowIfCancellationRequested();
            controller.RequireCurrent(generation);
            var result = job.TryApply(session, expectedRevision, scene, sceneId, settings, effects, composer =>
            {
                controller.RequireCurrent(generation);
                var output = compose(composer, generation.Bundle);
                // This is the last user callback: the synchronous Job proceeds to compile/validate/publish on the same owner thread.
                controller.RequireCurrent(generation);
                return output;
            }, profile, fixedRequirements, cancellation);
            if (!result.Applied)
            {
                AcknowledgeFailureIfCurrent(controller, generation, result.Diagnostics.FirstOrDefault()?.Code ?? "ATMOSPHERE_RUNTIME_APPLICATION_FAILED");
                return result;
            }
            published = true;
            controller.RequireCurrent(generation);
            controller.Acknowledge(generation, applied: true);
            return result;
        }
        catch (Exception error) when (!published && session.Revision == transactionRevision
            && error is not OutOfMemoryException and not StackOverflowException)
        {
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, "atmosphere-runtime:" + sceneId,
                session.Revision, profile.Target, ["scene:" + sceneId]);
            AcknowledgeFailureIfCurrent(controller, generation, diagnostic.Code);
            return new(false, session.Revision, null, null, [diagnostic]);
        }
    }

    private static void AcknowledgeFailureIfCurrent(AtmosphereRuntimeController controller, AtmosphereUpdateGeneration generation, string code)
    {
        try { controller.RequireCurrent(generation); controller.Acknowledge(generation, applied: false, failureCode: code); }
        catch (RenderContractException error) when (error.Code is "ATMOSPHERE_RUNTIME_SOURCE_STALE" or "ATMOSPHERE_RUNTIME_REQUEST_IDENTITY"
            or "ATMOSPHERE_RUNTIME_CANCELED") { /* Superseded/canceled leases cannot acknowledge the new Source or alter old Accepted. */ }
        catch (ObjectDisposedException) { /* The external owner already ended the controller; no publication is recorded. */ }
    }
}
