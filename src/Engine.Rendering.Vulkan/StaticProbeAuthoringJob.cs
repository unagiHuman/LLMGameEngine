using System.Diagnostics;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit author-owned Capture package and Scene. Neither is inferred from the saved Probe receipts.</summary>
public sealed record StaticProbeAuthoringSource(DevelopmentPipelinePackage CapturePackage, ForwardFrameInput Frame);

/// <summary>The author rebuilds their complete lighting expression with new immutable Probe owners. No fixed lighting formula is imposed.</summary>
public interface IStaticProbePipelineAuthor
{
    StaticProbeAuthoringSource GetCaptureSource(StaticProbePipelineAsset current, StaticProbeAuthoringRequest request);
    RenderGBufferLightingDefinition CreateLighting(StaticProbePipelineAsset current, StaticProbeAsset nextProbe,
        StaticProbeVisibilityAsset nextVisibility);
}

/// <summary>
/// Explicit recipe changes for one existing donor. Omitted quality values and parallax retain the old recipe.
/// A moved capture must still lie inside retained parallax bounds; ReplaceParallaxBox permits an explicit new box or null.
/// </summary>
public sealed record StaticProbeAuthoringRequest(string ProbeId, Vector3 Position, int CaptureSize, float NearPlane, float FarPlane)
{
    public float? InfluenceRadius { get; init; }
    public int? DiffuseSize { get; init; }
    public int? SpecularSize { get; init; }
    public int? Samples { get; init; }
    public bool ReplaceParallaxBox { get; init; }
    public StaticProbeParallaxBox? ParallaxBox { get; init; }
}

/// <summary>GPU-free diagnostics. SourceCurrentVerified refers to the old receipt against this explicit Source, never an inferred current Scene.</summary>
public sealed record StaticProbeAuthoringInspection(bool Succeeded, string? Code, string ProbeId,
    StaticProbePlacementInspection? Placement, StaticProbePairBakeEstimate? Estimate, string? BudgetCode,
    StaticProbeUpdateState? UpdateState, bool SourceCurrentVerified, RenderingAuthoringDiagnostic[] Diagnostics)
{
    public double ElapsedMilliseconds { get; init; }
    public string? CapturePackageSha256 { get; init; }
    public string? SourceStateSha256 { get; init; }
}

/// <summary>Observed synchronous wall times, with no deadline or frame-update guarantee.</summary>
public sealed record StaticProbeAuthoringTimings(double InspectionMilliseconds, double CaptureMilliseconds,
    double ConvolutionMilliseconds, double VisibilityMilliseconds, double ReauthorMilliseconds, double TotalMilliseconds);

/// <summary>
/// A candidate is returned only after all owned archive checks succeed. Publication and file writes remain explicit.
/// CaptureTeardown names the unique shared native owner on success and on failures after its construction.
/// </summary>
public sealed record StaticProbeAuthoringResult(bool Succeeded, string? Code, StaticProbePipelineAsset? Candidate,
    StaticProbeAuthoringInspection Inspection, StaticProbeAuthoringTimings Timings, ForwardNativeResources? CaptureTeardown)
{
    public RenderingAuthoringDiagnostic[] Diagnostics { get; init; } = [];
    /// <summary>The completed pair was explicitly checked against its privately copied Capture Source.</summary>
    public bool SourceCurrentVerified { get; init; }
}

/// <summary>
/// Synchronous development operation: inspect, shared six-face Bake, author declaration, Cook and owned candidate.
/// This first version supports TPB2 donors bound exclusively to the current Deferred lighting target.
/// Other authored passes, History declarations, resources, producers and fixed products are retained.
/// </summary>
public sealed class StaticProbeAuthoringJob
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly ShaderDevelopmentCooker cooker;
    public StaticProbeAuthoringJob(ShaderDevelopmentCooker cooker)
    { ArgumentNullException.ThrowIfNull(cooker); this.cooker = cooker; }

    private sealed record Prepared(StaticProbePipelineAsset Current, StaticProbeAsset Previous,
        StaticProbeAuthoringSource Source, StaticDiffuseProbeCaptureOptions Diffuse,
        StaticSpecularProbeCaptureOptions? Specular, string TargetId, StaticProbeAuthoringInspection Inspection);

    public StaticProbeAuthoringInspection Inspect(StaticProbePipelineAsset current, StaticProbeAuthoringRequest request,
        StaticProbePairBakeBudget budget, IStaticProbePipelineAuthor author, CancellationToken cancellation = default)
        => Prepare(current, request, budget, author, cancellation).Inspection;

    public StaticProbeAuthoringResult Bake(StaticProbePipelineAsset current, StaticProbeAuthoringRequest request,
        StaticProbePairBakeBudget budget, IStaticProbePipelineAuthor author, CancellationToken cancellation = default)
    {
        long started = Stopwatch.GetTimestamp(); var prepared = Prepare(current, request, budget, author, cancellation);
        var inspection = prepared.Inspection;
        if (prepared.Value is not { } input)
            return new(false, inspection.Code, null, inspection,
                new(inspection.ElapsedMilliseconds, 0, 0, 0, 0, Stopwatch.GetElapsedTime(started).TotalMilliseconds), null)
            { Diagnostics = inspection.Diagnostics };
        ForwardNativeResources? teardown = null; double captureMilliseconds = 0, reauthorMilliseconds = 0;
        StaticProbePairBakeResult? pair = null; long reauthorStarted = 0;
        try
        {
            void Observe(ForwardNativeResources resources, double milliseconds)
            { teardown = resources; captureMilliseconds = milliseconds; }
            pair = input.Specular is { } specular
                ? StaticProbePairBakePlanning.BakeObserved(input.Source.CapturePackage, input.Source.Frame, specular, budget, Observe, cancellation)
                : StaticProbePairBakePlanning.BakeObserved(input.Source.CapturePackage, input.Source.Frame, input.Diffuse, budget, Observe, cancellation);
            pair.Visibility.RequireCurrentSource(pair.Probe, input.Source.CapturePackage, input.Source.Frame);
            cancellation.ThrowIfCancellationRequested(); reauthorStarted = Stopwatch.GetTimestamp();
            var definition = author.CreateLighting(input.Current, pair.Probe, pair.Visibility)
                ?? throw new RenderContractException("PROBE_AUTHORING_LIGHTING_REQUIRED");
            ValidateLighting(input, definition, pair);
            cancellation.ThrowIfCancellationRequested();
            var lighting = cooker.CookGBufferLighting(definition, cancellation).Package;
            var ownedPipeline = input.Current.Package.ReauthorProbeLighting(input.TargetId, lighting, definition.Binding);
            var candidate = StaticProbePipelineAsset.Create(ownedPipeline,
                input.Current.Probes.Select(p => p.DiffuseProbe.Id == request.ProbeId ? pair.Probe : p).ToArray(),
                input.Current.Visibilities.Select(v => v.Id == request.ProbeId ? pair.Visibility : v).ToArray(), input.Current.Bindings);
            cancellation.ThrowIfCancellationRequested();
            reauthorMilliseconds = Stopwatch.GetElapsedTime(reauthorStarted).TotalMilliseconds;
            return new(true, null, candidate, inspection, Times(), teardown)
            { SourceCurrentVerified = true };
        }
        catch (Exception error) when (Recoverable(error))
        {
            if (reauthorStarted != 0) reauthorMilliseconds = Stopwatch.GetElapsedTime(reauthorStarted).TotalMilliseconds;
            var diagnostic = Diagnostic(error, request.ProbeId);
            return new(false, diagnostic.Code, null, inspection, Times(), teardown)
            { Diagnostics = [diagnostic] };
        }
        StaticProbeAuthoringTimings Times() => new(inspection.ElapsedMilliseconds, captureMilliseconds,
            pair?.Timings.ConvolutionMilliseconds ?? 0, pair?.Timings.VisibilityMilliseconds ?? 0,
            reauthorMilliseconds, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    // One provider call per operation; Bake consumes this exact private Scene after inspection.
    private (Prepared? Value, StaticProbeAuthoringInspection Inspection) Prepare(StaticProbePipelineAsset current,
        StaticProbeAuthoringRequest request, StaticProbePairBakeBudget budget, IStaticProbePipelineAuthor author,
        CancellationToken cancellation)
    {
        long started = Stopwatch.GetTimestamp(); string id = request?.ProbeId ?? "";
        StaticProbePlacementInspection? placement = null; StaticProbePairBakeEstimate? estimate = null;
        string? budgetCode = null, packageHash = null, sourceHash = null; StaticProbeUpdateState? state = null; bool sourceCurrent = false;
        try
        {
            if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD");
            ArgumentNullException.ThrowIfNull(current); ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(budget); ArgumentNullException.ThrowIfNull(author); cancellation.ThrowIfCancellationRequested();
            // The author receives a separate complete owner; neither source edits nor failed candidates can mutate the prior archive bytes.
            var frozen = StaticProbePipelineAsset.Load(current.Save());
            if (frozen.Inspect().Version != 2) throw new RenderContractException("PROBE_AUTHORING_TPB2_REQUIRED");
            var previous = frozen.Probes.SingleOrDefault(p => p.DiffuseProbe.Id == id)
                ?? throw new RenderContractException("PROBE_PIPELINE_PROBE_MISSING");
            var visibility = frozen.Visibilities.SingleOrDefault(v => v.Id == id)
                ?? throw new RenderContractException("PROBE_PIPELINE_VISIBILITY_MISSING");
            visibility.RequireProbe(previous.DiffuseProbe);
            var paths = frozen.Bindings.Where(b => b.ProbeId == id).ToArray();
            if (paths.Any(b => b.Target == StaticProbePipelineBindingTarget.MaterialDefault))
                throw new RenderContractException("PROBE_AUTHORING_MATERIAL_UNSUPPORTED");
            var targets = paths.Select(b => b.TargetId).Distinct(StringComparer.Ordinal).ToArray();
            if (targets.Length != 1 || paths.Any(b => b.Target != StaticProbePipelineBindingTarget.DeferredLighting))
                throw new RenderContractException("PROBE_AUTHORING_TARGETS_UNSUPPORTED");
            if (frozen.Package.Deferred is not { } deferred || deferred.Id != targets[0])
                throw new RenderContractException("PROBE_AUTHORING_DEFERRED_REQUIRED");
            var diffuse = previous.DiffuseOptions with { Position = request.Position, CaptureSize = request.CaptureSize,
                NearPlane = request.NearPlane, FarPlane = request.FarPlane,
                InfluenceRadius = request.InfluenceRadius ?? previous.DiffuseOptions.InfluenceRadius,
                DiffuseSize = request.DiffuseSize ?? previous.DiffuseOptions.DiffuseSize,
                Samples = request.Samples ?? previous.DiffuseOptions.Samples };
            StaticSpecularProbeCaptureOptions? specular = null;
            if (previous.SpecularOptions is { } oldSpecular)
                specular = oldSpecular with { Position = diffuse.Position, CaptureSize = diffuse.CaptureSize,
                    NearPlane = diffuse.NearPlane, FarPlane = diffuse.FarPlane, InfluenceRadius = diffuse.InfluenceRadius,
                    DiffuseSize = diffuse.DiffuseSize, Samples = diffuse.Samples,
                    SpecularSize = request.SpecularSize ?? oldSpecular.SpecularSize,
                    ParallaxBox = request.ReplaceParallaxBox ? request.ParallaxBox : oldSpecular.ParallaxBox };
            else if (request.SpecularSize is not null || request.ReplaceParallaxBox || request.ParallaxBox is not null)
                throw new RenderContractException("PROBE_AUTHORING_KIND_CHANGE_UNSUPPORTED");
            if (!request.ReplaceParallaxBox && request.ParallaxBox is not null)
                throw new RenderContractException("PROBE_AUTHORING_PARALLAX_CHOICE_REQUIRED");
            estimate = specular is null ? StaticProbePairBakePlanning.Estimate(diffuse) : StaticProbePairBakePlanning.Estimate(specular);
            try { estimate.RequireWithin(budget); }
            catch (RenderContractException error) { budgetCode = error.Code; throw; }
            var supplied = author.GetCaptureSource(frozen, request) ?? throw new RenderContractException("PROBE_AUTHORING_SOURCE_REQUIRED");
            ArgumentNullException.ThrowIfNull(supplied.CapturePackage); ArgumentNullException.ThrowIfNull(supplied.Frame);
            // Validate before CopySource, whose intentional empty UI must never conceal an unsupported provided UI.
            StaticDiffuseProbeBakeJob.ValidateCaptureInput(supplied.CapturePackage, supplied.Frame, diffuse);
            var source = new StaticProbeAuthoringSource(supplied.CapturePackage, StaticDiffuseProbeBakeJob.CopySource(supplied.Frame));
            StaticDiffuseProbeBakeJob.ValidateCaptureInput(source.CapturePackage, source.Frame, diffuse);
            packageHash = source.CapturePackage.PayloadSha256; sourceHash = source.Frame.Binding.StateSha256;
            placement = specular is null ? StaticProbePlacement.Inspect(source.Frame, diffuse) : StaticProbePlacement.Inspect(source.Frame, specular);
            // An old recipe cannot be tested against a package explicitly authored for a different Capture extent.
            // Such a requested recipe is a new Bake, not a malformed current-source proof.
            if (previous.DiffuseOptions.CaptureSize == diffuse.CaptureSize)
            {
                sourceCurrent = StaticProbePairBakePlanning.AssessUpdate(previous, visibility, source.CapturePackage, source.Frame) == StaticProbeUpdateState.Current;
                state = sourceCurrent && previous.DiffuseOptions == diffuse && previous.SpecularOptions == specular
                    ? StaticProbeUpdateState.Current : StaticProbeUpdateState.RebakeRequired;
            }
            else state = StaticProbeUpdateState.RebakeRequired;
            cancellation.ThrowIfCancellationRequested(); var inspection = Inspection(true, null, []);
            return (new(frozen, previous, source, diffuse, specular, targets[0], inspection), inspection);
        }
        catch (Exception error) when (Recoverable(error))
        {
            var diagnostic = Diagnostic(error, id); return (null, Inspection(false, diagnostic.Code, [diagnostic]));
        }
        StaticProbeAuthoringInspection Inspection(bool success, string? code, RenderingAuthoringDiagnostic[] diagnostics)
            => new(success, code, id, placement, estimate, budgetCode, state, sourceCurrent, diagnostics)
            { ElapsedMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                CapturePackageSha256 = packageHash, SourceStateSha256 = sourceHash };
    }

    private static void ValidateLighting(Prepared input, RenderGBufferLightingDefinition definition, StaticProbePairBakeResult pair)
    {
        var old = input.Current.Package.Deferred!;
        if (definition.Layout.ContentSha256 != old.Layout.ContentSha256)
            throw new RenderContractException("PROBE_AUTHORING_LAYOUT_CHANGE_UNSUPPORTED");
        if (definition.Program.EntryPoint != old.Lighting.Program.EntryPoint)
            throw new RenderContractException("PROBE_AUTHORING_LIGHTING_ENTRY");
        var previous = old.Binding; var next = definition.Binding;
        var selected = input.Current.Bindings.Where(b => b.ProbeId == input.Previous.DiffuseProbe.Id)
            .Select(b => b.CubeName).ToHashSet(StringComparer.Ordinal);
        if (next.Cubes.Count != previous.Cubes.Count || next.Cubes.Keys.Any(k => !previous.Cubes.ContainsKey(k))
            || previous.Cubes.Any(p => !selected.Contains(p.Key) && next.Cubes[p.Key].ContentSha256 != p.Value.ContentSha256)
            || next.Lighting?.ContentSha256 != previous.Lighting?.ContentSha256
            || next.Shadows.Count != previous.Shadows.Count
            || previous.Shadows.Any(p => !next.Shadows.TryGetValue(p.Key, out var value) || value.ContentSha256 != p.Value.ContentSha256)
            || next.Uniforms.Count != previous.Uniforms.Count
            || previous.Uniforms.Any(p => !next.Uniforms.TryGetValue(p.Key, out var values) || !SameValues(p.Value, values)))
            throw new RenderContractException("PROBE_AUTHORING_UNRELATED_BINDING_CHANGED");
        foreach (var path in input.Current.Bindings.Where(b => b.ProbeId == input.Previous.DiffuseProbe.Id))
        {
            var expected = path.Component switch
            {
                StaticProbePipelineComponent.Diffuse => pair.Probe.DiffuseProbe.DiffuseCube,
                StaticProbePipelineComponent.Specular => pair.Probe.SpecularProbe?.SpecularCube
                    ?? throw new RenderContractException("PROBE_PIPELINE_COMPONENT"),
                StaticProbePipelineComponent.Visibility => pair.Visibility.DistanceCube,
                _ => throw new RenderContractException("PROBE_PIPELINE_COMPONENT")
            };
            if (!next.Cubes.TryGetValue(path.CubeName, out var actual) || actual.ContentSha256 != expected.ContentSha256)
                throw new RenderContractException("PROBE_PIPELINE_CUBE_MISMATCH");
        }
    }
    private static bool SameValues(float[] first, float[] second)
        => first.Length == second.Length && first.Select(BitConverter.SingleToInt32Bits).SequenceEqual(second.Select(BitConverter.SingleToInt32Bits));
    private static bool Recoverable(Exception error)
        => error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);
    private static RenderingAuthoringDiagnostic Diagnostic(Exception error, string id)
        => error is OperationCanceledException
            ? RenderingAuthoringDiagnostics.Create("AUTHORING_CANCELLED", "The explicit Probe authoring operation was cancelled.", subject: "probe:" + id)
            : RenderingAuthoringDiagnostics.FromException(error, subject: "probe:" + id, connectionPath: ["probe:" + id, "deferred-lighting"]);
}
