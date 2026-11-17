using System.Diagnostics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum PreparedPipelineChangeStage { Preparing, Ready, Committed, Rejected, Canceled, Failed }
public sealed record PreparedPipelineChangeObservation(PreparedPipelineChangeStage Stage, long ExpectedRevision, bool Finished,
    string? Code, double SetupAndValidationMilliseconds, double TeardownMilliseconds,
    ForwardNativeResources? CandidateTeardown, ForwardNativeResources? PreviousTeardown)
{
    public BackgroundWorkInterval[] Timeline { get; init; } = [];
    public BackgroundRendererSetup? Setup { get; init; }
    /// <summary>Bounded provenance from this rejected candidate, independent of the accepted renderer.</summary>
    public RenderGeometryFailureDiagnostic? GeometryFailure { get; init; }
}
internal sealed record OwnedPipelinePreparation(DevelopmentPipelinePackage Package, StaticProbePipelineAsset? ProbeArchive = null);
internal sealed record PipelinePreparationSnapshot(MaterialShaderPackage Material, RenderPipelineSettings Settings,
    ForwardShaderPaths Forward, RenderPipelineShaderPaths Effects, ColorPipelinePlan Plan, MaterialProgramLibrary? Programs)
{
    internal byte[] Save() => DevelopmentPipelinePackage.CreateAccepted(Material, Settings, Forward, Effects, Plan, Programs);
}

/// <summary>A private candidate on one bounded dedicated thread. Ready is a completed GPU proof; Commit only transfers idle ownership. Dispose requests cleanup without joining.</summary>
public sealed class PreparedPipelineChange : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly object gate = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly ManualResetEventSlim decision = new(false);
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PipelineDevelopmentSession session;
    private readonly RenderBackgroundOptions options;
    private PreparedPipelineChangeObservation observation;
    private ForwardRenderer.IdleTransfer? candidate, retired;
    private OwnedPipelinePreparation? prepared;
    private PipelineFrameCapture? frame;
    private bool disposed, cancellationDisposed;
    public long ExpectedRevision { get; }
    public Task Completion => completion.Task;
    public bool Ready => Inspect().Stage == PreparedPipelineChangeStage.Ready;
    internal StaticProbePipelineAsset Archive => prepared?.ProbeArchive ?? throw new RenderContractException("PIPELINE_CANDIDATE_PENDING");
    internal PreparedPipelineChange(PipelineDevelopmentSession session, long revision, RenderSceneFrame scene, Func<OwnedPipelinePreparation> create, RenderBackgroundOptions? options = null)
        : this(session, revision, scene, _ => create(), options) { }
    internal PreparedPipelineChange(PipelineDevelopmentSession session, long revision, RenderSceneFrame scene, Func<CancellationToken, OwnedPipelinePreparation> create, RenderBackgroundOptions? options = null)
    {
        this.options = options ?? new(); this.options.Validate();
        this.session = session; ExpectedRevision = revision;
        observation = new(PreparedPipelineChangeStage.Preparing, revision, false, null, 0, 0, null, null);
        var lane = RenderBackgroundLane.Acquire();
        try { this.options.Start(() => Run(scene, create, lane), "Engine Pipeline Candidate"); }
        catch { lane.Dispose(); cancellation.Dispose(); decision.Dispose(); throw; }
    }
    public PreparedPipelineChangeObservation Inspect() => Volatile.Read(ref observation);
    private void Publish(PreparedPipelineChangeObservation next) => Volatile.Write(ref observation, next);
    private void Run(RenderSceneFrame scene, Func<CancellationToken, OwnedPipelinePreparation> create, RenderBackgroundLane lane)
    {
        long started = Stopwatch.GetTimestamp(); ForwardRenderer? renderer = null; ForwardNativeResources? candidateTeardown = null, previousTeardown = null;
        var timeline = new List<BackgroundWorkInterval>(); BackgroundRendererSetup? setup = null;
        double preparationMs = 0, teardownMs = 0; string? code = null; var stage = PreparedPipelineChangeStage.Failed;
        RenderGeometryFailureDiagnostic? candidateFailure = null;
        try
        {
            long assembling = Stopwatch.GetTimestamp(); cancellation.Token.ThrowIfCancellationRequested(); var owned = create(cancellation.Token);
            timeline.Add(new("package", assembling, Stopwatch.GetTimestamp())); options.Yield(cancellation.Token);
            var plan = owned.Package.ColorPipeline ?? throw new RenderContractException("DYNAMIC_PROBE_COMPOSITION_REQUIRED");
            ForwardRenderer.ValidateCompositionFrame(plan, scene, plan.Composition?.SceneId ?? throw new RenderContractException("TARGET_DECLARATION_REQUIRED"));
            long initializing = Stopwatch.GetTimestamp(); var paths = owned.Package.OwnedRuntimePaths(); renderer = options.Create(owned.Package);
            setup = new(renderer.InitializationTimings(), renderer.DriverPipelineCacheObservation()); timeline.Add(new("initialization", initializing, Stopwatch.GetTimestamp()));
            options.Yield(cancellation.Token); long validating = Stopwatch.GetTimestamp();
            var checkedFrame = PipelineCandidateValidation.Validate(renderer, paths.Effects, scene.ToForwardFrameInput(), out _, out _, cancellation.Token, options);
            timeline.Add(new("validation", validating, Stopwatch.GetTimestamp()));
            cancellation.Token.ThrowIfCancellationRequested(); var transfer = renderer.DetachIdle(); renderer = null;
            lock (gate)
            {
                candidate = transfer; prepared = owned; frame = checkedFrame;
                cancellation.Token.ThrowIfCancellationRequested();
                preparationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Publish(new(PreparedPipelineChangeStage.Ready, ExpectedRevision, false, null, preparationMs, 0, null, null) { Timeline = timeline.ToArray(), Setup = setup });
            }
            decision.Wait(cancellation.Token);
            lock (gate) { stage = observation.Stage; code = observation.Code; }
        }
        catch (Exception error)
        {
            candidateFailure = PipelineCandidateFailure.Snapshot(error);
            lock (gate)
            {
                stage = observation.Stage == PreparedPipelineChangeStage.Committed ? PreparedPipelineChangeStage.Committed
                    : observation.Stage == PreparedPipelineChangeStage.Rejected ? PreparedPipelineChangeStage.Rejected
                    : error is OperationCanceledException ? PreparedPipelineChangeStage.Canceled : PreparedPipelineChangeStage.Failed;
                code = observation.Code ?? (error is RenderContractException contract ? contract.Code : error.GetType().Name);
            }
        }
        finally
        {
            if (preparationMs == 0) preparationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long cleanup = Stopwatch.GetTimestamp();
            try
            {
                ForwardRenderer.IdleTransfer? unused, old;
                lock (gate) { unused = candidate; old = retired; candidate = retired = null; }
                if (unused is not null) { unused.Renderer.AdoptIdle(unused); renderer = unused.Renderer; }
                if (renderer is not null) { try { renderer.Dispose(); } finally { candidateTeardown = renderer.Resources(); } }
                if (old is not null) { old.Renderer.AdoptIdle(old); try { old.Renderer.Dispose(); } finally { previousTeardown = old.Renderer.Resources(); } }
            }
            catch (Exception error) { stage = PreparedPipelineChangeStage.Failed; code = "PIPELINE_BACKGROUND_TEARDOWN: " + error.GetType().Name; }
            teardownMs = Stopwatch.GetElapsedTime(cleanup).TotalMilliseconds;
            // Commit already returned its frame and transferred the owned package to the accepted Session.
            // Completed tickets retain receipts, not discarded packages or full diagnostic image buffers.
            lock (gate) { prepared = null; frame = null; cancellation.Dispose(); cancellationDisposed = true; decision.Dispose(); }
            lane.Dispose(); Publish(new(stage, ExpectedRevision, true, code, preparationMs, teardownMs, candidateTeardown, previousTeardown)
            { Timeline = timeline.ToArray(), Setup = setup, GeometryFailure = candidateFailure }); completion.SetResult();
        }
    }
    internal PipelineApplyResult Commit(PipelineDevelopmentSession target, long revision, ForwardRenderer previous,
        Action<ForwardRenderer, DevelopmentPipelinePackage> accept)
    {
        Own();
        if (!ReferenceEquals(target, session)) throw new RenderContractException("PIPELINE_CANDIDATE_OWNER");
        if (revision != ExpectedRevision) { Reject("PIPELINE_REVISION_CONFLICT"); return new(false, revision, "PIPELINE_REVISION_CONFLICT", null, null, null); }
        lock (gate)
        {
            if (disposed || !cancellationDisposed && cancellation.IsCancellationRequested)
                return PipelineCandidateFailure.Result(revision, "PIPELINE_CANDIDATE_CANCELED", observation.CandidateTeardown, observation.GeometryFailure);
            if (observation.Stage != PreparedPipelineChangeStage.Ready || candidate is null || prepared is null)
                return PipelineCandidateFailure.Result(revision, observation.Code ?? (observation.Stage == PreparedPipelineChangeStage.Committed ? "PIPELINE_CANDIDATE_CONSUMED" : "PIPELINE_CANDIDATE_PENDING"), observation.CandidateTeardown, observation.GeometryFailure);
            previous.RequireIdleTransfer();
            var replacement = candidate.Renderer; replacement.AdoptIdle(candidate); candidate = null;
            retired = previous.DetachIdle(); accept(replacement, prepared.Package);
            Publish(observation with { Stage = PreparedPipelineChangeStage.Committed }); decision.Set();
            return new(true, revision + 1, null, frame, null, null);
        }
    }
    internal void Reject(string code)
    {
        Own(); lock (gate)
        {
            if (observation.Stage is PreparedPipelineChangeStage.Committed or PreparedPipelineChangeStage.Failed or PreparedPipelineChangeStage.Canceled || observation.Finished) return;
            Publish(observation with { Stage = PreparedPipelineChangeStage.Rejected, Code = code }); if (!cancellationDisposed) cancellation.Cancel();
        }
    }
    public void Dispose()
    {
        Own(); if (disposed) return; disposed = true;
        lock (gate) if (!cancellationDisposed && observation.Stage != PreparedPipelineChangeStage.Committed)
        {
            if (observation.Stage is PreparedPipelineChangeStage.Preparing or PreparedPipelineChangeStage.Ready)
                Publish(observation with { Stage = PreparedPipelineChangeStage.Canceled, Code = "PIPELINE_CANDIDATE_CANCELED" });
            cancellation.Cancel();
        }
    }
    private void Own() { if (owner != Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }
}

internal static class PipelineCandidateFailure
{
    // Completed tickets must not retain the exception, discarded renderer, shader program, or package.
    internal static RenderGeometryFailureDiagnostic? Snapshot(Exception error)
    {
        if (error.Data[nameof(RenderGeometryFailureDiagnostic)] is not RenderGeometryFailureDiagnostic value) return null;
        static string Bounded(string? text, int maximum = 4096) => text is null ? "" : text.Length <= maximum ? text : text[..(maximum - 1)] + "…";
        return value with
        {
            MeshId = Bounded(value.MeshId), ResourceId = Bounded(value.ResourceId), ProducerPassId = Bounded(value.ProducerPassId),
            ProducerShaderSha256 = Bounded(value.ProducerShaderSha256, 64),
            ProducerOutputNodeIds = Array.AsReadOnly(value.ProducerOutputNodeIds.Take(2).ToArray()),
            ProducerSources = Array.AsReadOnly(value.ProducerSources.Take(64)
                .Select(source => source with { File = Bounded(source.File), Symbol = Bounded(source.Symbol) }).ToArray())
        };
    }
    internal static PipelineApplyResult Result(long revision, string code, ForwardNativeResources? teardown, RenderGeometryFailureDiagnostic? failure)
        => new(false, revision, code, null, teardown, null)
        {
            GeometryFailure = failure,
            AuthoringDiagnostics = failure is null ? [] : [failure.ToAuthoringDiagnostic(revision)]
        };
}

internal static class PipelineCandidateValidation
{
    internal static PipelineFrameCapture Validate(ForwardRenderer candidate, RenderPipelineShaderPaths effects, ForwardFrameInput input,
        out string? subject, out string[] connection, CancellationToken cancellation = default, RenderBackgroundOptions? background = null,
        bool captureColor = true)
    {
        subject = null; connection = []; background?.Yield(cancellation); cancellation.ThrowIfCancellationRequested();
        var frame = !captureColor && candidate.HasOwnedPipelineFiniteValidation ? candidate.DrawPipeline(input) : candidate.CapturePipeline(input);
        if (candidate.TryValidateOwnedPipelineFiniteOutputs(out var invalid, cancellation))
        {
            if (invalid is not null)
            {
                // The former CPU reader throws this resource diagnostic before All(IsFinite) for overwritten aliases.
                if (candidate.IsInlinePipelineFiniteOutput(invalid))
                {
                    if(effects.ColorPipeline?.Passes.FirstOrDefault(p=>p.ComputePair is not null&&p.Writes(invalid)) is {} pairPass)
                    {subject="pass:"+pairPass.Id;connection=[subject,"resource:"+invalid];throw new RenderContractException("COLOR_PASS_NONFINITE_RESULT");}
                    throw new RenderContractException("PIPELINE_NONFINITE_RESULT: resource=" + invalid);
                }
                if (invalid == "extracted")
                {
                    if (effects.ColorPipeline?.Deferred is { } ownedDeferred)
                    { subject = "pass:gbuffer-lighting-" + ownedDeferred.Id + "-compute"; connection = [subject, "resource:extracted"]; throw new RenderContractException("DEFERRED_LIGHTING_NONFINITE_RESULT"); }
                    throw candidate.MaterialNonfiniteError("MATERIAL_NONFINITE_RESULT");
                }
                if (effects.ColorPipeline?.Deferred is { } ownedOutputs && ownedOutputs.Outputs.Values.FirstOrDefault(o => o.ResourceId == invalid) is { } ownedOutput)
                { subject = "pass:gbuffer-lighting-" + ownedOutput.ProducerId + "-compute"; connection = [subject, "resource:" + ownedOutput.ResourceId]; throw new RenderContractException("DEFERRED_OUTPUT_NONFINITE_RESULT: " + ownedOutput.Id); }
                if (effects.ColorPipeline?.Deferred is { } ownedLayers && ownedLayers.Layers.Values.FirstOrDefault(layer => layer.ColorResourceId == invalid) is { } ownedLayer)
                { subject = "pass:gbuffer-lighting-" + ownedLayer.ProducerId + "-compute"; connection = [subject, "resource:" + ownedLayer.ColorResourceId]; throw new RenderContractException("DEFERRED_LAYER_NONFINITE_RESULT: " + ownedLayer.Id); }
                if (effects.AuthoredPost is not null && invalid == "tone") throw new RenderContractException("POST_NONFINITE_RESULT");
                if (effects.ColorPipeline?.Passes.FirstOrDefault(p => candidate.PipelineCandidateOutputResources(p).Contains(invalid,StringComparer.Ordinal)) is { } ownedPass)
                { subject = "pass:" + ownedPass.Id; connection = [subject, "resource:" + invalid]; throw new RenderContractException("COLOR_PASS_NONFINITE_RESULT"); }
                throw new RenderContractException("PIPELINE_NONFINITE_RESULT: resource=" + invalid);
            }
            cancellation.ThrowIfCancellationRequested(); return frame;
        }
        float[] extracted=candidate.ReadPipelineTensor("extracted");
        if (!extracted.All(float.IsFinite))
        {
            if (effects.ColorPipeline?.Deferred is { } deferred)
            { subject = "pass:gbuffer-lighting-" + deferred.Id + "-compute"; connection = [subject, "resource:extracted"]; throw new RenderContractException("DEFERRED_LIGHTING_NONFINITE_RESULT"); }
            throw candidate.MaterialNonfiniteError("MATERIAL_NONFINITE_RESULT",extracted);
        }
        if (effects.ColorPipeline?.Deferred is { } outputs) foreach (var o in outputs.Outputs.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!candidate.ReadPipelineTensor(o.ResourceId).All(float.IsFinite))
            { subject = "pass:gbuffer-lighting-" + o.ProducerId + "-compute"; connection = [subject, "resource:" + o.ResourceId]; throw new RenderContractException("DEFERRED_OUTPUT_NONFINITE_RESULT: " + o.Id); }
        }
        if (effects.ColorPipeline?.Deferred is { } layers) foreach (var layer in layers.Layers.Values)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!candidate.ReadPipelineTensor(layer.ColorResourceId).All(float.IsFinite))
            { subject = "pass:gbuffer-lighting-" + layer.ProducerId + "-compute"; connection = [subject, "resource:" + layer.ColorResourceId]; throw new RenderContractException("DEFERRED_LAYER_NONFINITE_RESULT: " + layer.Id); }
        }
        if (effects.AuthoredPost is not null && !candidate.ReadPipelineTensor("tone").All(float.IsFinite)) throw new RenderContractException("POST_NONFINITE_RESULT");
        if (effects.ColorPipeline is { } plan) foreach (var pass in plan.Passes)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach(string resource in candidate.PipelineCandidateOutputResources(pass))
                if (!candidate.ReadPipelineCandidateOutput(pass,resource).All(float.IsFinite))
                { subject = "pass:" + pass.Id; connection = [subject, "resource:" + resource]; throw new RenderContractException("COLOR_PASS_NONFINITE_RESULT"); }
        }
        cancellation.ThrowIfCancellationRequested(); return frame;
    }
}

public sealed partial class PipelineDevelopmentSession
{
    private PreparedPipelineChange? backgroundChange;
    internal PipelinePreparationSnapshot PreparationSnapshot(long expectedRevision)
    {
        Own(); if (expectedRevision != Revision) throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        return new(MaterialPackage ?? throw new RenderContractException("AUTHORING_SAVE_MATERIAL"), Settings, ActiveForward, ActiveEffects, ExportColorPipeline(), MaterialPrograms);
    }
    internal PreparedPipelineChange PrepareOwnedCore(long expectedRevision, RenderSceneFrame scene, Func<OwnedPipelinePreparation> create, RenderBackgroundOptions? options = null)
    {
        Own(); if (expectedRevision != Revision) throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        if (backgroundChange is not null && !backgroundChange.Completion.IsCompleted) throw new RenderContractException("PIPELINE_CANDIDATE_BUSY");
        current.RequireIdleTransfer(); return backgroundChange = new(this, expectedRevision, scene, create, options);
    }
    public PreparedPipelineChange PrepareOwned(long expectedRevision, DevelopmentPipelinePackage package, RenderSceneFrame scene, RenderBackgroundOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(scene);
        var plan = package.ColorPipeline ?? throw new RenderContractException("DYNAMIC_PROBE_COMPOSITION_REQUIRED");
        ForwardRenderer.ValidateCompositionFrame(plan, scene, plan.Composition?.SceneId ?? throw new RenderContractException("TARGET_DECLARATION_REQUIRED"));
        return PrepareOwnedCore(expectedRevision, scene, () => new(package), options);
    }
    public PipelineApplyResult TryCommitPrepared(PreparedPipelineChange prepared)
    {
        Own(); ArgumentNullException.ThrowIfNull(prepared);
        return prepared.Commit(this, Revision, current, (replacement, package) =>
        { var paths = package.OwnedRuntimePaths(); current = replacement; forward = paths.Forward; settings = package.Settings; effects = paths.Effects; Revision++; });
    }
}
