using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    // This callback receives no active module, renderer or Simulation state. A marked private
    // candidate is exclusively worker-owned until it is published to Main.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LiveCpuPreparedReload PrepareReloadCpu(RenderLiveCompiler compiler, ShaderDevelopmentCooker cooker,
        LiveReloadRequest request, ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        RenderDeviceCapabilities capabilities, string? driverCache, string output, bool finiteReference, string[] sources,
        Action<LiveDeclarationSnapshot>? warmClassification = null)
    {
        var total = Stopwatch.StartNew(); RenderLiveCandidate? candidate = null;
        var result = compiler.Compile(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("live-" + request.Revision))), requireBackgroundHandoff: true);
        var observation = new LiveCompileObservation(result.Succeeded, request.Revision, result.SourceSha256,
            result.CompileMilliseconds, result.InstantiationMilliseconds, result.EmitReused, result.Diagnostics)
            { ModuleLoadTiming = result.ModuleLoadTiming };
        var record = new LiveReloadRecord { Revision = request.Revision, SourceSha256 = result.SourceSha256,
            CompileMilliseconds = result.CompileMilliseconds, InstantiationMilliseconds = result.InstantiationMilliseconds,
            ModuleLoadTiming = result.ModuleLoadTiming,
            EmitReused = result.EmitReused, Diagnostics = result.Diagnostics, ContextToAudit = result.RejectedLoadContext,
            PreparationMode = "resident-cpu-private-gpu", PreparationThreadId = Environment.CurrentManagedThreadId };
        int cook = cooker.CookCount, starts = cooker.CompilerStarts, hits = cooker.PersistentCacheHits, memoryHits = cooker.CacheHits;
        candidate = result.Candidate;
        try
        {
            string compileFile = Path.Combine(output, "live-compile.json");
            File.WriteAllText(compileFile + ".pending", JsonSerializer.Serialize(observation, LiveJson.Default.LiveCompileObservation) + "\n");
            File.Move(compileFile + ".pending", compileFile, true);
            if (LiveSourceMonitor.Fingerprint(sources) != request.Fingerprint)
                throw new RenderContractException("LIVE_RELOAD_SOURCE_SUPERSEDED");
            if (result.Diagnostics.Any(d => d.Code == "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED"))
            {
                record.PreparationReason = "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED";
                return new(request, record, null, null, requiresMainAuthoring: true);
            }
            if (!result.Succeeded || candidate is null) { record.Failure = "RENDER_LIVE_COMPILE"; return new(request, record, null, null); }
            var scene = candidate.Instance.Frame(request.Elapsed); var stage = Stopwatch.StartNew();
            var profile=(candidate.Instance as IRenderLiveTargetProfile)?.Profile??RenderTargetProfile.WindowsDeferred;
            var build = new RenderAuthoringJob(cooker).Build(c => RenderLiveAuthoring.Compose(candidate.Instance, c), profile,
                capabilities, defaultSurface: paths.MaterialPackage!.Fragment);
            record.AuthoringMilliseconds = stage.Elapsed.TotalMilliseconds;
            record.AuthoringCpuTiming = build.CpuTiming; record.CookCpuAfterBuild = cooker.InspectCpuWork();
            record.ShaderInspections = build.ShaderInspections; record.AuthoringDiagnostics = build.Diagnostics;
            if (!build.Succeeded) throw new RenderContractException(string.Join("\n", build.Diagnostics.Select(d => d.Code + ": " + d.Message)));
            if (build.RequirePlan().Composition is { } inspection) _ = RenderTargetCompositionJson.Write(inspection);
            var descriptor = new RenderThreadRendererDescriptor(paths with { MaterialPrograms = build.MaterialPrograms }, settings,
                effects with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true,
                profileInitialization: true, pipelineCacheDirectory: driverCache);
            if (candidate.Instance is IRenderLiveView viewModule) viewModule.SetViewCamera(scene.Camera);
            var frame = new RenderFramePacket(scene, candidate.Instance.SceneId, 1, CollectParameters(candidate.Instance, request.Elapsed));
            var prepared = new PreparedRendererDeclarationRequest(descriptor, frame,
                Path.Combine(Path.GetDirectoryName(effects.EffectsCompute)!, "finite-validation.comp.spv"), finiteReference);
            LiveDeclarationSnapshot? snapshot = null;
            if (candidate.Instance is IRenderLiveDeltaModule)
            {
                var snapshotWatch = Stopwatch.StartNew();
                try
                {
                    snapshot = LiveDeclarationDelta.Capture(prepared);
                    if (warmClassification is not null)
                    {
                        var warmupWatch = Stopwatch.StartNew();
                        try { warmClassification(snapshot); }
                        finally { record.DeclarationClassificationWarmupMilliseconds = warmupWatch.Elapsed.TotalMilliseconds; }
                    }
                }
                catch (Exception error) when (error is RenderContractException or ShaderBuildException or IOException
                    or InvalidDataException or ArgumentException or InvalidOperationException or JsonException)
                { record.PreparationReason = "LIVE_DELTA_PREPARATION_UNSUPPORTED"; }
                finally { record.DeclarationPreparationMilliseconds = snapshotWatch.Elapsed.TotalMilliseconds; }
            }
            if (LiveSourceMonitor.Fingerprint(sources) != request.Fingerprint)
                throw new RenderContractException("LIVE_RELOAD_SOURCE_SUPERSEDED");
            var owned = new LiveCpuPreparedReload(request, record, candidate, prepared, declarationSnapshot: snapshot); candidate = null; return owned;
        }
        catch (Exception error)
        {
            record.Failure = error.ToString();
            if (candidate is not null) { record.ContextToAudit = candidate.LoadContextWeakReference; candidate.Dispose(); candidate = null; }
            return new(request, record, null, null);
        }
        finally
        {
            record.CookCount = cooker.CookCount - cook; record.CompilerStarts = cooker.CompilerStarts - starts;
            record.PersistentCacheHits = cooker.PersistentCacheHits - hits; record.TotalMilliseconds = total.Elapsed.TotalMilliseconds;
            record.MemoryCacheHits = cooker.CacheHits - memoryHits;
        }
    }

    private sealed class LiveBackgroundReload
    {
        internal readonly LiveReloadPreparation Service;
        internal LiveCpuPreparedReload? Cpu;
        internal PreparedRendererSet? Gpu;
        internal LiveReloadRequest? Latest, Queued;
        internal long StartedFrames;
        internal bool NeedsRequest;
        private string? invalidatedFingerprint;

        internal LiveBackgroundReload(string root, string output, string? cache, RenderLiveCompiler compiler,
            ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
            RenderDeviceCapabilities capabilities, string? driverCache, bool finiteReference, string[] sources,
            ShaderCookCacheSnapshot initialCache, ShaderCookReflectionEncoding reflectionEncoding)
        {
            // Exclusively worker-owned: warm pure classification once using only the first
            // private candidate. Self-comparison cannot authorize a Shader replacement.
            bool classificationWarmed = false;
            void WarmClassification(LiveDeclarationSnapshot snapshot)
            {
                classificationWarmed = true;
                _ = LiveDeclarationDelta.CompareColorShaderReplacement(snapshot, snapshot.Request, snapshot);
            }
            Service = new(root, Path.Combine(output, "reload-cook"), cache,
                (cooker, request) => PrepareReloadCpu(compiler, cooker, request, paths, settings, effects, capabilities, driverCache,
                    output, finiteReference, sources, classificationWarmed ? null : WarmClassification),
                initialCache, reflectionEncoding,
                prepareCompilerWhileIdle: Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_SKIP_COMPILER_WARMUP") != "1");
        }

        internal void Invalidate(string fingerprint)
        {
            invalidatedFingerprint = fingerprint;
            if (Latest is not null && Latest.Fingerprint != fingerprint) NeedsRequest = true;
            if (Cpu is not null && Cpu.Request.Fingerprint != fingerprint) Gpu?.Dispose();
        }
        internal bool Current(LiveReloadRequest request) => request == Latest &&
            (invalidatedFingerprint is null || invalidatedFingerprint == request.Fingerprint);
        internal void Request(LiveReloadRequest request, long frames)
        {
            Latest = request; StartedFrames = frames; invalidatedFingerprint = request.Fingerprint; NeedsRequest = false;
            if (Gpu is not null) { Queued = request; Gpu.Dispose(); }
            else Service.Request(request);
        }
        internal void FinishGpu(List<WeakReference> retired, LiveShowcaseReport report)
        {
            var gpu = Gpu;
            if (gpu is not null)
            {
                gpu.Dispose(); gpu.Completion.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                var observation = gpu.Inspect(); report.ReloadGpuPreparations.Add(observation);
                if (observation.Teardowns.Any(r => r.Live != 0 || r.AllocationBytes != 0))
                    throw new RenderContractException("LIVE_BACKGROUND_CANDIDATE_RETIREMENT");
                Gpu = null;
            }
            var cpu = Cpu; Cpu = null;
            if (cpu is not null) { cpu.Dispose(); if (cpu.Record.ContextToAudit is { } context) retired.Add(context); }
            if (Queued is { } request) { Queued = null; Service.Request(request); }
        }
        internal void Close(List<WeakReference> retired, LiveShowcaseReport report)
        {
            Queued = null;
            try { FinishGpu(retired, report); }
            finally
            {
                Service.Dispose(); retired.AddRange(Service.TakeRetiredContexts());
                report.ReloadPreparationAfterClose = Service.Inspect();
                if (Gpu is not null) report.ReloadGpuPreparations.Add(Gpu.Inspect());
                if (Cpu is not null && (Gpu is null || Gpu.Completion.IsCompleted))
                { Cpu.Dispose(); if (Cpu.Record.ContextToAudit is { } context) retired.Add(context); Cpu = null; }
            }
            if (Service.Inspect().DroppedRetiredContexts != 0)
                throw new RenderContractException("LIVE_BACKGROUND_CONTEXT_AUDIT_CAPACITY");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static LiveReloadRecord? PumpBackgroundReload(LiveBackgroundReload state, RenderThreadHost host, RenderLiveCompiler compiler,
        ShaderDevelopmentCooker cooker, ForwardShaderPaths paths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        RenderDeviceCapabilities capabilities, string? driverCache, float elapsed, string output, bool finiteReference, bool savePipeline,
        RenderPipelineSettings saveSettings, Process child, LivePresentationState presentation, Stopwatch startup, bool observeFrames,
        ref RenderLiveCandidate? module, ref LiveRenderOwner? active, List<WeakReference> retired, List<LiveRenderOwner> rejectedOwners,
        LiveShowcaseReport report)
    {
        if (state.Gpu is not null)
        {
            var inspection = state.Gpu.Inspect();
            if (!state.Current(state.Cpu!.Request))
            {
                state.Gpu.Dispose(); if (state.Gpu.Completion.IsCompleted) state.FinishGpu(retired, report); return null;
            }
            if (inspection.Stage == PreparedRendererSetStage.Ready)
            {
                var result = state.Cpu.Record; var setup = inspection.Setups.Single();
                result.RendererMilliseconds = setup.CreationMilliseconds;
                result.RendererInitializationTimings = setup.Timings;
                result.DriverPipelineCache = setup.Cache;
                result.GpuValidationMilliseconds = setup.ValidationMilliseconds;
                result.FiniteReadbackBytes = setup.FiniteReadbackBytes; result.FiniteReferenceMatched = setup.FiniteReferenceMatched;
                result.FiniteReferenceMilliseconds = setup.FiniteReferenceMilliseconds; result.PassIds = setup.PassIds;
                result.HistoryCount = setup.History.Length; result.InitialHistoryGenerations = setup.History.Select(h => h.Generation).ToArray();
                result.OldPlayFramesDuringPreparation = report.Frames - state.StartedFrames;
                var switching = Stopwatch.StartNew();
                // Only this accepted candidate boundary drains old replies and exact releases.
                DrainPendingPresentations(child, presentation, report, startup, observeFrames);
                LiveRenderOwner? renderer = null; RenderLiveCandidate? candidate = null;
                try
                {
                    renderer = LiveRenderOwner.AdoptPrepared(host, state.Gpu);
                    candidate = state.Cpu.TakeCandidate();
                    if (candidate.Instance is IRenderLiveDeltaModule)
                        renderer.Declaration = LiveDeclarationDelta.Capture(state.Cpu.RendererRequest!);
                    if (savePipeline)
                    {
                        var descriptor = state.Cpu.RendererRequest!.Descriptor;
                        if(renderer.ExportColorPipeline().Deferred is not null)
                            result.OwnedPipelineCapacity = DevelopmentPipelinePackage.InspectDeferredCapacity(paths.MaterialPackage!,
                                saveSettings, paths, effects.EffectsCompute, renderer.ExportColorPipeline(), descriptor.Paths.MaterialPrograms);
                        var owned = DevelopmentPipelinePackage.Create(paths.MaterialPackage!, null, saveSettings, paths,
                            effects.EffectsCompute, renderer.ExportColorPipeline(), descriptor.Paths.MaterialPrograms);
                        string file = Path.Combine(output, "pipeline-revision" + result.Revision + ".dpv"); File.WriteAllBytes(file, owned);
                        result.OwnedPipelinePath = file; result.OwnedPipelineBytes = owned.Length;
                        result.OwnedRenderWidth = saveSettings.RenderWidth; result.OwnedRenderHeight = saveSettings.RenderHeight;
                    }
                    var connection = renderer.ConfigureGpuSharing(child.Id); Write(child, new("reconnect", Connection: connection));
                    if (Read(child).Kind != "handles-adopted") throw new IOException("LIVE_HANDLE_ADOPTION"); renderer.ConnectionImported(connection.Id);
                    var ready = Read(child); if (ready.Kind != "ready") throw new RenderContractException(ready.Failure ?? "LIVE_RECONNECT");
                    report.Window = ready.Window;
                    var old = active!; active = renderer; renderer = null;
                    var oldModule = module!; module = candidate; candidate = null;
                    try { old.Dispose(consumerRetired: true); }
                    catch (Exception error) { rejectedOwners.Add(old); throw new IOException("LIVE_OLD_OWNER_RETIREMENT", error); }
                    report.ProducerTeardowns.Add(old.Resources()); report.SharingTeardowns.Add(old.SharedGpuProducerObservation());
                    retired.Add(oldModule.LoadContextWeakReference); oldModule.Dispose(); result.Applied = true;
                }
                catch (Exception error)
                {
                    result.Failure = error.ToString();
                    result.OwnedPipelineCapacity ??= error.Data[DevelopmentPipelinePackage.DeferredCapacityDiagnosticKey]
                        as DevelopmentDeferredPipelineCapacity;
                    try { renderer?.Dispose(); result.RejectedTeardown = renderer?.Resources(); }
                    catch (Exception retirementError)
                    { if (renderer is not null) rejectedOwners.Add(renderer); throw new IOException("LIVE_RECONNECT_RESTART_REQUIRED", retirementError); }
                    finally { if (candidate is not null) { retired.Add(candidate.LoadContextWeakReference); candidate.Dispose(); } }
                    if (error is IOException or TimeoutException) throw;
                }
                finally { result.MainSwitchMilliseconds = switching.Elapsed.TotalMilliseconds; state.FinishGpu(retired, report); }
                result.TotalMilliseconds += inspection.SetupAndValidationMilliseconds + result.MainSwitchMilliseconds; return result;
            }
            if (inspection.Finished)
            {
                var result = state.Cpu!.Record; result.Failure = inspection.FailureDetail ?? inspection.Code ?? "LIVE_BACKGROUND_GPU_PREPARATION";
                result.OldPlayFramesDuringPreparation = report.Frames - state.StartedFrames;
                state.FinishGpu(retired, report); return result;
            }
            return null;
        }
        if (!state.Service.TryTakeReady(out var prepared)) return null;
        if (!state.Current(prepared!.Request))
        { prepared.Dispose(); if (prepared.Record.ContextToAudit is { } context) retired.Add(context); return null; }
        if (prepared.RequiresMainAuthoring)
        {
            var request = prepared.Request; prepared.Dispose(); if (prepared.Record.ContextToAudit is { } context) retired.Add(context);
            DrainPendingPresentations(child, presentation, report, startup, observeFrames);
            var result = Reload(host, compiler, cooker, paths, settings, effects, capabilities, driverCache, elapsed, request.Revision,
                output, finiteReference, savePipeline, saveSettings, child, ref module, ref active, retired, rejectedOwners, report);
            result.PreparationReason = "LIVE_BACKGROUND_HANDOFF_NOT_DECLARED"; return result;
        }
        if (prepared.Record.Failure is not null)
        { var result = prepared.Record; prepared.Dispose(); if (result.ContextToAudit is { } context) retired.Add(context); return result; }
        state.Cpu = prepared;
        prepared.Record.OldPlayFramesDuringPreparation = report.Frames - state.StartedFrames;
        try
        {
            if (module?.Instance is IRenderLiveDeltaModule && prepared.Candidate?.Instance is IRenderLiveDeltaModule)
            {
                if (prepared.DeclarationSnapshot is { } snapshot)
                {
                    var externalWatch = Stopwatch.StartNew();
                    try { LiveDeclarationDelta.ValidatePreparedExternalProducts(snapshot); }
                    finally
                    {
                        prepared.Record.PreparedExternalValidationMilliseconds = externalWatch.Elapsed.TotalMilliseconds;
                        prepared.Record.TotalMilliseconds += prepared.Record.PreparedExternalValidationMilliseconds;
                    }
                }
                if (TryIncrementalReload(prepared, active!, ref module, retired, savePipeline,
                    () => DrainPendingPresentations(child, presentation, report, startup, observeFrames), out var incremental))
                { state.FinishGpu(retired, report); return incremental; }
                if (TryColorShaderReload(prepared, active!, ref module, retired, savePipeline,
                    () => DrainPendingPresentations(child, presentation, report, startup, observeFrames), out var shaderReplacement))
                { state.FinishGpu(retired, report); return shaderReplacement; }
            }
        }
        catch (Exception error)
        {
            var result = prepared.Record; result.Failure = error.ToString(); state.FinishGpu(retired, report); return result;
        }
        try { state.Gpu = new(new PreparedRendererDeclarationRequest[] { prepared.RendererRequest! }); }
        catch (Exception error)
        {
            var result = prepared.Record; result.Failure = error.ToString(); state.FinishGpu(retired, report); return result;
        }
        return null;
    }
}
