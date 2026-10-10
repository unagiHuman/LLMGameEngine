using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Cheap immutable notification. Revision is monotonic scheduling metadata; InputSha256 identifies all declared source settings.</summary>
public sealed class AtmosphereUpdateSource
{
    public long Revision { get; }
    public AtmosphereParameters Parameters { get; }
    public AtmosphereIntegrationSettings Settings { get; }
    public string InputSha256 { get; }
    public AtmosphereUpdateSource(long revision, AtmosphereParameters parameters, AtmosphereIntegrationSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (revision < 0) throw new RenderContractException("ATMOSPHERE_RUNTIME_SOURCE_REVISION");
        settings ??= new(); parameters.Validate(); settings.Validate();
        Revision = revision; Parameters = parameters with { }; Settings = settings with { MultipleScattering = settings.MultipleScattering with { } };
        var values = new List<float>();
        void Scalar(float value) => values.Add(value);
        void Vector(Vector3 value) { Scalar(value.X); Scalar(value.Y); Scalar(value.Z); }
        var p = Parameters; var s = Settings;
        Scalar(p.MetresPerWorldUnit); Scalar(p.PlanetRadiusMetres); Scalar(p.AtmosphereRadiusMetres); Scalar(p.ObserverAltitudeMetres);
        Vector(p.SunDirection); Vector(p.SolarIrradiance); Scalar(p.SolarAngularRadiusRadians);
        Vector(p.RayleighScatteringPerMetre); Scalar(p.RayleighScaleHeightMetres); Vector(p.MieScatteringPerMetre);
        Vector(p.MieAbsorptionPerMetre); Scalar(p.MieScaleHeightMetres); Scalar(p.MieAnisotropy);
        Vector(p.OzoneAbsorptionPerMetre); Scalar(p.OzoneCentreAltitudeMetres); Scalar(p.OzoneHalfWidthMetres);
        Vector(p.GroundAlbedo); Scalar(p.MultipleScatteringScale); Scalar(s.ViewSamples); Scalar(s.SunSamples);
        Scalar(s.MultipleScattering.AltitudeSamples); Scalar(s.MultipleScattering.SunZenithSamples);
        Scalar(s.MultipleScattering.DirectionSamples); Scalar(s.MultipleScattering.GroundHemisphereSamples);
        byte[] bytes = new byte[8 + values.Count * sizeof(float)]; "ATMOR1\0\0"u8.CopyTo(bytes);
        for (int i = 0; i < values.Count; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8 + i * 4, 4), BitConverter.SingleToInt32Bits(values[i]));
        InputSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}

/// <summary>Explicit bounded preparation recipe. Payload is logical owned Cube/LUT float storage, not process allocation or GPU VRAM.</summary>
public sealed record AtmosphereRuntimeOptions
{
    public int SkyFaceSize { get; init; } = 16;
    public int DiffuseSize { get; init; } = 4;
    public int SpecularSize { get; init; } = 16;
    public int EnvironmentSamples { get; init; } = 64;
    /// <summary>Start-to-start interval in the author's explicit nonnegative monotonic clock units. No wall clock is read.</summary>
    public long MinimumIntervalTicks { get; init; } = 1;
    public long MaximumPreparedPayloadBytes { get; init; } = 512 * 1024;
    public const long MaximumPayloadBytes = 1024 * 1024;

    internal void Validate()
    {
        if (SkyFaceSize is < 1 or > TextureCubeAsset.MaximumSize || DiffuseSize is < 1 or > 16
            || SpecularSize is < 1 or > TextureCubeAsset.MaximumSize || EnvironmentSamples is < 1 or > EnvironmentLighting.MaximumSamples)
            throw new RenderContractException("ATMOSPHERE_RUNTIME_QUALITY");
        if (MinimumIntervalTicks < 0) throw new RenderContractException("ATMOSPHERE_RUNTIME_INTERVAL");
        if (MaximumPreparedPayloadBytes is < 0 or > MaximumPayloadBytes)
            throw new RenderContractException("ATMOSPHERE_RUNTIME_PAYLOAD_BUDGET");
    }

    public long EstimatePreparedPayloadBytes(AtmosphereUpdateSource source)
    {
        ArgumentNullException.ThrowIfNull(source); Validate();
        static long CubeBytes(int size, bool fullMips)
        {
            long bytes = 0; do { bytes += 6L * size * size * 4 * sizeof(float); if (!fullMips || size == 1) break; size = Math.Max(1, size >> 1); } while (true);
            return bytes;
        }
        long result = CubeBytes(SkyFaceSize, false) + CubeBytes(DiffuseSize, false) + CubeBytes(SpecularSize, true);
        var p = source.Parameters; var s = source.Settings.MultipleScattering;
        if (p.MultipleScatteringScale > 0f) result += (long)s.AltitudeSamples * s.SunZenithSamples * 9 * sizeof(float);
        if (p.GroundAlbedo != Vector3.Zero) result += (long)s.SunZenithSamples * 3 * sizeof(float) * (p.MultipleScatteringScale > 0f ? 2 : 1);
        if (p.GroundAlbedo != Vector3.Zero || p.MultipleScatteringScale > 0f)
        {
            int size = Math.Max(s.SunZenithSamples, p.MultipleScatteringScale > 0f ? s.AltitudeSamples : 1);
            result += 6L * size * size * 4 * sizeof(float);
        }
        return result;
    }

    internal bool SameRecipe(AtmosphereRuntimeOptions other) => SkyFaceSize == other.SkyFaceSize && DiffuseSize == other.DiffuseSize
        && SpecularSize == other.SpecularSize && EnvironmentSamples == other.EnvironmentSamples;
}

/// <summary>One complete immutable source, model, sky and environment. The disk is excluded from Sky/IBL; direct irradiance is Model.DirectSunIrradiance.
/// Never update display sun/observer independently while this generation's IBL remains accepted.</summary>
public sealed class AtmospherePreparedBundle
{
    public AtmosphereUpdateSource Source { get; }
    public AtmosphereRuntimeOptions Options { get; }
    public AtmosphereModel Model { get; }
    public AtmosphereSky Sky { get; }
    public EnvironmentLighting Environment { get; }
    public AtmosphereTransportTable? Transport { get; }
    public string SourceHash => Model.SourceHash;
    public long PreparedPayloadBytes { get; }
    internal AtmospherePreparedBundle(AtmosphereUpdateSource source, AtmosphereRuntimeOptions options, AtmosphereModel model,
        AtmosphereSky sky, EnvironmentLighting environment, AtmosphereTransportTable? transport)
    {
        if (!ReferenceEquals(sky.Model, model) || environment.SourceContentSha256 != sky.Radiance.ContentSha256
            || transport is not null && !ReferenceEquals(transport.Model, model)
            || (source.Parameters.GroundAlbedo != Vector3.Zero || source.Parameters.MultipleScatteringScale > 0f) && transport is null)
            throw new RenderContractException("ATMOSPHERE_RUNTIME_INCOMPLETE_BUNDLE");
        Source = source; Options = options; Model = model; Sky = sky; Environment = environment; Transport = transport;
        PreparedPayloadBytes = options.EstimatePreparedPayloadBytes(source);
    }
}

public enum AtmosphereRuntimeStage { Idle, Preparing, Ready, Failed, Canceled, Disposed }
public sealed record AtmosphereRuntimeObservation(AtmosphereRuntimeStage Stage, string? Code, bool Dirty,
    long LatestSourceRevision, long ActiveSourceRevision, long AcceptedSourceRevision,
    long StartedRequests, long AcceptedRequests, long CoalescedSources, long DiscardedRequests, long ReservedPreparedPayloadBytes);

/// <summary>Identity lease for an external authoring candidate. RequireCurrent immediately before apply and acknowledge on the same owner thread.</summary>
public sealed class AtmosphereUpdateGeneration
{
    private readonly AtmosphereRuntimeController controller;
    public long RequestId { get; }
    public AtmospherePreparedBundle Bundle { get; }
    public long StartedClock { get; }
    internal AtmosphereUpdateGeneration(AtmosphereRuntimeController controller, long requestId, AtmospherePreparedBundle bundle, long startedClock)
    { this.controller = controller; RequestId = requestId; Bundle = bundle; StartedClock = startedClock; }
    public void RequireCurrent() => controller.RequireCurrent(this);
}

/// <summary>
/// One owner thread, one Task.Run preparation and one latest dirty Source. Advance/Cancel/Dispose never join a worker.
/// A complete Ready bundle is private until the external Job candidate succeeds and its exact generation is acknowledged.
/// This controller creates no renderer and owns no GPU candidate; its Completion observes CPU preparation retirement only.
/// Caller must revalidate immediately before external apply and acknowledge in the same uninterrupted owner-thread transaction.
/// </summary>
public sealed class AtmosphereRuntimeController : IDisposable
{
    private readonly int owner = System.Environment.CurrentManagedThreadId;
    private readonly AtmosphereRuntimeOptions options;
    private AtmosphereUpdateSource? latest, active;
    private Task<PreparationOutcome>? worker;
    private CancellationTokenSource? cancellation;
    private Task completion = Task.CompletedTask;
    private AtmosphereUpdateGeneration? ready;
    private AtmospherePreparedBundle? accepted;
    private long clock = -1, startedClock = -1, starts, acceptances, coalesced, discarded;
    private string? code, blockedHash;
    private bool canceled, disposed;
    private AtmosphereRuntimeStage stage;

    public AtmospherePreparedBundle? Accepted { get { Own(); return accepted; } }
    public AtmosphereUpdateGeneration? ReadyGeneration { get { Own(); return ready; } }
    /// <summary>Current/last worker completion; after Cancel/Dispose includes actual background work ending. No external GPU retirement is included.</summary>
    public Task Completion { get { Own(); return completion; } }
    public AtmosphereRuntimeController(AtmosphereRuntimeOptions options, AtmospherePreparedBundle? accepted = null)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (accepted is not null && !options.SameRecipe(accepted.Options)) throw new RenderContractException("ATMOSPHERE_RUNTIME_RECIPE_CHANGED");
        this.options = options with { }; this.accepted = accepted; latest = accepted?.Source;
    }

    /// <summary>Cheap validated notification. Identical content is not dirty; increasing revisions do not relabel an older accepted receipt.</summary>
    public bool ObserveSource(AtmosphereUpdateSource source)
    {
        Own(); RequireActive(); ArgumentNullException.ThrowIfNull(source);
        if (latest is not null && (source.Revision < latest.Revision
            || source.Revision == latest.Revision && source.InputSha256 != latest.InputSha256))
            throw new RenderContractException("ATMOSPHERE_RUNTIME_SOURCE_REVISION");
        RequireBudget(source);
        bool changed = latest is null || source.InputSha256 != latest.InputSha256;
        if (changed && active is not null && latest is not null && latest.InputSha256 != active.InputSha256) coalesced++;
        latest = source;
        if (changed)
        {
            blockedHash = null; code = null;
            if (stage == AtmosphereRuntimeStage.Failed) stage = AtmosphereRuntimeStage.Idle;
            if (active is not null && active.InputSha256 != source.InputSha256) cancellation?.Cancel();
        }
        return Dirty;
    }

    public AtmosphereRuntimeObservation Advance(long updateClock)
    {
        Own(); ObjectDisposedException.ThrowIf(disposed, this);
        if (updateClock < 0 || updateClock < clock) throw new RenderContractException("ATMOSPHERE_RUNTIME_CLOCK");
        clock = updateClock;
        if (canceled) return Inspect();
        if (ready is not null && latest?.InputSha256 != ready.Bundle.Source.InputSha256)
        { ready = null; active = null; discarded++; stage = AtmosphereRuntimeStage.Idle; }
        if (worker is not null)
        {
            if (!worker.IsCompleted) return Inspect();
            PreparationOutcome outcome;
            try { outcome = worker.GetAwaiter().GetResult(); }
            catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
            { outcome = new(null, error is RenderContractException contract ? contract.Code : error.GetType().Name); }
            worker = null; cancellation?.Dispose(); cancellation = null;
            if (latest?.InputSha256 != active?.InputSha256)
            { discarded++; active = null; stage = AtmosphereRuntimeStage.Idle; }
            else if (outcome.Bundle is not null)
            { ready = new(this, starts, outcome.Bundle, startedClock); stage = AtmosphereRuntimeStage.Ready; code = null; }
            else
            { blockedHash = active?.InputSha256; code = outcome.Code ?? "ATMOSPHERE_RUNTIME_PREPARATION_FAILED"; active = null; stage = AtmosphereRuntimeStage.Failed; }
        }
        if (ready is null && worker is null && Dirty && latest!.InputSha256 != blockedHash
            && (startedClock < 0 || updateClock - startedClock >= options.MinimumIntervalTicks))
        {
            active = latest; startedClock = updateClock; starts++; stage = AtmosphereRuntimeStage.Preparing; code = null;
            cancellation = new(); var requestSource = active!; var requestOptions = options; CancellationToken token = cancellation.Token;
            // Locals alone keep immutable inputs alive. The worker never mutates controller, latest, accepted or any external authoring Job.
            worker = Task.Run(() => Prepare(requestSource, requestOptions, token), CancellationToken.None);
            completion = worker.ContinueWith(static finished => { _ = finished.Exception; }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        return Inspect();
    }

    public void RequireCurrent(AtmosphereUpdateGeneration generation)
    {
        Own(); RequireActive(); ArgumentNullException.ThrowIfNull(generation);
        if (!ReferenceEquals(ready, generation) || generation.RequestId != starts)
            throw new RenderContractException("ATMOSPHERE_RUNTIME_REQUEST_IDENTITY");
        if (latest?.InputSha256 != generation.Bundle.Source.InputSha256)
            throw new RenderContractException("ATMOSPHERE_RUNTIME_SOURCE_STALE");
    }

    /// <summary>Only success swaps Accepted. Failure retains it and blocks this source until Retry or a different notification.</summary>
    public void Acknowledge(AtmosphereUpdateGeneration generation, bool applied, string? failureCode = null)
    {
        RequireCurrent(generation);
        if (applied)
        { accepted = generation.Bundle; acceptances++; blockedHash = null; code = null; stage = AtmosphereRuntimeStage.Idle; }
        else
        { blockedHash = generation.Bundle.Source.InputSha256; code = string.IsNullOrWhiteSpace(failureCode) ? "ATMOSPHERE_RUNTIME_APPLICATION_FAILED" : failureCode; stage = AtmosphereRuntimeStage.Failed; }
        ready = null; active = null;
    }

    public void Retry()
    { Own(); RequireActive(); blockedHash = null; code = null; if (stage == AtmosphereRuntimeStage.Failed) stage = AtmosphereRuntimeStage.Idle; }

    public AtmosphereRuntimeObservation Inspect()
    {
        Own(); return new(stage, code, Dirty, latest?.Revision ?? -1, active?.Revision ?? -1, accepted?.Source.Revision ?? -1,
            starts, acceptances, coalesced, discarded, active is null ? 0 : options.EstimatePreparedPayloadBytes(active));
    }

    public void Cancel()
    {
        Own(); if (canceled || disposed) return; canceled = true;
        var retiring = worker; var signal = cancellation; signal?.Cancel();
        // Observe completion and release the CTS only after the worker stops reading its token. No synchronous wait and no worker publication.
        if (retiring is not null) completion = retiring.ContinueWith(static (finished, state) =>
        { _ = finished.Exception; ((CancellationTokenSource?)state)?.Dispose(); }, signal, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else signal?.Dispose();
        worker = null; cancellation = null; latest = active = null; ready = null;
        stage = AtmosphereRuntimeStage.Canceled; code = "ATMOSPHERE_RUNTIME_CANCELED";
    }

    public void Dispose() { Own(); if (disposed) return; Cancel(); disposed = true; stage = AtmosphereRuntimeStage.Disposed; }
    private bool Dirty => latest is not null && latest.InputSha256 != accepted?.Source.InputSha256;
    private void RequireBudget(AtmosphereUpdateSource source)
    { if (options.EstimatePreparedPayloadBytes(source) > options.MaximumPreparedPayloadBytes) throw new RenderContractException("ATMOSPHERE_RUNTIME_PAYLOAD_BUDGET"); }
    private void RequireActive()
    { ObjectDisposedException.ThrowIf(disposed, this); if (canceled) throw new RenderContractException("ATMOSPHERE_RUNTIME_CANCELED"); }
    private void Own() { if (owner != System.Environment.CurrentManagedThreadId) throw new RenderContractException("AUTHORING_THREAD"); }

    private readonly record struct PreparationOutcome(AtmospherePreparedBundle? Bundle, string? Code);
    private static PreparationOutcome Prepare(AtmosphereUpdateSource source, AtmosphereRuntimeOptions options, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var model = new AtmosphereModel(source.Parameters, source.Settings); token.ThrowIfCancellationRequested();
            var sky = AtmosphereSky.Create(model, options.SkyFaceSize); token.ThrowIfCancellationRequested();
            var environment = sky.BakeEnvironment(options.DiffuseSize, options.SpecularSize, options.EnvironmentSamples); token.ThrowIfCancellationRequested();
            var transport = source.Parameters.GroundAlbedo != Vector3.Zero || source.Parameters.MultipleScatteringScale > 0f
                ? AtmosphereTransportTable.Create(model) : null;
            token.ThrowIfCancellationRequested();
            return new(new(source, options, model, sky, environment, transport), null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new(null, "ATMOSPHERE_RUNTIME_CANCELED"); }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        { return new(null, error is RenderContractException contract ? contract.Code : error.GetType().Name); }
    }
}
