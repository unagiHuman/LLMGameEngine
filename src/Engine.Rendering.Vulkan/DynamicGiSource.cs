using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit authoring identity absent from ForwardBinding. Lag never crosses this scope.</summary>
public sealed record DynamicGiScope(string CaptureSceneId, string DisplaySceneId, uint CodeEpoch, string BranchId)
{
    public void Validate()
    {
        if (!Valid(CaptureSceneId) || !Valid(DisplaySceneId) || !Valid(BranchId)) throw new RenderContractException("DYNAMIC_GI_SCOPE");
    }
    private static bool Valid(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128
        && !value.Any(char.IsControl);
}

public enum DynamicGiFreshness { RequireCurrentSource, AllowSnapshotLag }
/// <summary>Author-owned nondecreasing update clock, independent of Simulation Tick. Time limits are not GPU deadlines.</summary>
public sealed record DynamicGiUpdatePolicy(long MinimumIntervalTicks = 1,
    DynamicGiFreshness Freshness = DynamicGiFreshness.RequireCurrentSource, long MaximumSourceAgeTicks = 0)
{
    public void Validate()
    {
        if (MinimumIntervalTicks < 0 || MaximumSourceAgeTicks < 0 || !Enum.IsDefined(Freshness)
            || Freshness == DynamicGiFreshness.RequireCurrentSource && MaximumSourceAgeTicks != 0
            || Freshness == DynamicGiFreshness.AllowSnapshotLag && MaximumSourceAgeTicks == 0)
            throw new RenderContractException("DYNAMIC_GI_POLICY");
    }
}

/// <summary>GPU-free validated, privately owned direct/emission snapshot. Create on Scene changes, not every Draw.</summary>
public sealed class DynamicGiSource
{
    internal StaticProbeCaptureInput Input { get; }
    internal StaticSpecularProbeCaptureOptions Recipe { get; }
    public DynamicGiScope Scope { get; }
    public long Revision { get; }
    public string SourceInputSha256 => Input.SourceInputSha256;
    public string CapturePackageSha256 => Input.Package.PayloadSha256;
    public long SourcePayloadBytes { get; }
    private readonly long reservation;
    private DynamicGiSource(StaticProbeCaptureInput input, StaticSpecularProbeCaptureOptions recipe, long revision, DynamicGiScope scope)
    {
        Input = input; Recipe = recipe; Revision = revision; Scope = scope;
        SourcePayloadBytes = DynamicProbeUpdateJob.SourcePayload(input.Source);
        reservation = DynamicProbeUpdateJob.Reservation(input.Source, StaticProbePairBakePlanning.Estimate(recipe));
    }
    public static DynamicGiSource Create(DevelopmentPipelinePackage package, RenderSceneFrame scene,
        StaticSpecularProbeCaptureOptions recipe, long revision, DynamicGiScope scope)
    {
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(recipe); ArgumentNullException.ThrowIfNull(scope); scope.Validate();
        if (revision < 0) throw new RenderContractException("DYNAMIC_GI_SOURCE_REVISION");
        var plan = package.ColorPipeline ?? throw new RenderContractException("DYNAMIC_PROBE_COMPOSITION_REQUIRED");
        if (plan.Composition?.SceneId != scope.CaptureSceneId) throw new RenderContractException("DYNAMIC_GI_SCOPE");
        ForwardRenderer.ValidateCompositionFrame(plan, scene, scope.CaptureSceneId);
        var raw = scene.ToForwardFrameInput();
        if (DynamicProbeUpdateJob.SourcePayload(raw) > DynamicProbeUpdateJob.MaximumStagingPayloadBytes)
            throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        return new(StaticProbeCapture.Prepare(package, raw, recipe.CaptureOptions(), default), recipe with { }, revision, scope with { });
    }
    internal long Reservation => reservation;
    internal DynamicProbeUpdatePreparation Prepare(StaticProbePairBakeBudget budget, long maximumStagingPayloadBytes)
    {
        var estimate = StaticProbePairBakePlanning.Estimate(Recipe); estimate.RequireWithin(budget);
        if (Reservation > maximumStagingPayloadBytes) throw new RenderContractException("DYNAMIC_PROBE_STAGING_BUDGET");
        // Only this private snapshot is shared with the worker; no caller arrays can mutate it.
        return new(Input, Input.Options, Recipe, estimate, Reservation);
    }
    internal void RequireCompatible(DynamicGiSource current)
    {
        if (Scope != current.Scope) throw new RenderContractException("DYNAMIC_GI_SCOPE_CHANGED");
        if (Recipe != current.Recipe) throw new RenderContractException("DYNAMIC_GI_RECIPE_CHANGED");
        var old = Input.Source.Binding; var next = current.Input.Source.Binding;
        if (CapturePackageSha256 != current.CapturePackageSha256 || old.RunId != next.RunId || old.BuildHash != next.BuildHash
            || old.AssetHash != next.AssetHash || old.SimEpoch != next.SimEpoch || old.RenderEpoch != next.RenderEpoch)
            throw new RenderContractException("DYNAMIC_PROBE_SOURCE_IDENTITY");
    }
    internal void RequireDisplay(RenderSceneFrame display)
    {
        var source = Input.Source.Binding; var target = display.Binding;
        if (source.RunId != target.RunId || source.BuildHash != target.BuildHash || source.SimEpoch != target.SimEpoch)
            throw new RenderContractException("DYNAMIC_GI_DISPLAY_IDENTITY");
    }
}

/// <summary>Actual captured provenance and live Source comparison. SnapshotLagAllowed never means latest Source was captured.</summary>
public sealed record DynamicGiPublicationReceipt(string CapturedSourceSha256, string CurrentSourceSha256,
    long CapturedSourceRevision, long CurrentSourceRevision, long CaptureStartedTick, long CurrentTick,
    long SourceAgeTicks, bool CurrentSourceMatched, bool SnapshotLagAllowed)
{
    internal static DynamicGiPublicationReceipt Require(DynamicGiSource captured, DynamicGiSource current,
        long started, long tick, DynamicGiUpdatePolicy policy)
    {
        policy.Validate(); captured.RequireCompatible(current);
        if (current.Revision < captured.Revision) throw new RenderContractException("DYNAMIC_GI_SOURCE_REVISION");
        if (started < 0 || tick < started) throw new RenderContractException("DYNAMIC_GI_CLOCK");
        bool exact = captured.SourceInputSha256 == current.SourceInputSha256;
        if (!exact && policy.Freshness == DynamicGiFreshness.RequireCurrentSource) throw new RenderContractException("PROBE_CAPTURE_SOURCE_STALE");
        long age = tick - started;
        if (!exact && age > policy.MaximumSourceAgeTicks) throw new RenderContractException("DYNAMIC_GI_SOURCE_AGE");
        return new(captured.SourceInputSha256, current.SourceInputSha256, captured.Revision, current.Revision,
            started, tick, age, exact, !exact);
    }
}
