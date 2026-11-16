using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;
using Engine.Platform.Windows;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "graphics-showcase") args = args[1..];
        if (args.Length > 0 && args[0] == "authoring-cpu-benchmark") return LiveAuthoringCpuBenchmark.Run(args[1..]);
        if (args.Length == 5 && args[0] == "shader-dev-preparation-check" && args[1] == "--engine-root" && args[3] == "--output") return ShaderDevelopmentChecks.Run(args[2], args[4]);
#if SHADER_DEVELOPMENT_WORKER
        if (args.Length == 1 && args[0] == "shader-dev-ledger-parity")
        {
            try
            {
                var type=typeof(ForwardRenderer).Assembly.GetType("Engine.Rendering.Vulkan.ShaderDevelopmentSubmissionLedger",true)!;
                var run=type.GetMethod("VerifyParity",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
                Console.WriteLine("Ledger/list parity submissions: "+run.Invoke(null,null));return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Length == 1 && args[0] == "shader-dev-incremental-parity")
        {
            try
            {
                var type=typeof(ShaderDevelopmentReload).Assembly.GetType("Engine.Rendering.Live.ShaderIncrementalParity",true)!;
                var run=type.GetMethod("Run",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
                Console.WriteLine("Incremental/full parser cases: "+run.Invoke(null,null));return 0;
            }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Length == 7 && args[0] == "shader-dev-resident-check" && args[1] == "--engine-root" && args[3] == "--output" && args[5] == "--worker")
        { try { return ResidentShaderChecks.Run(args[2], args[4], args[6]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-background-gpu-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
            return ShaderDevelopmentGpuChecks.Run(args[2], args[4], args[6], args[8]);
        if (args.Length == 9 && args[0] == "shader-dev-cook-image-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
            return ShaderDevelopmentGpuChecks.Run(args[2], args[4], args[6], args[8],true);
        if (args.Length == 9 && args[0] == "shader-dev-present-smoke" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return ShaderDevelopmentPresentChecks.Run(args[2],args[4],args[6],args[8]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-present-measure" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return ShaderDevelopmentPresentChecks.Run(args[2],args[4],args[6],args[8],true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 11 && args[0] == "shader-dev-shape-present-measure" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker" && args[9] == "--mode")
        { try { return ShapePresentChecks.Run(args[2],args[4],args[6],args[8],args[10]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-present-failures" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return ShaderDevelopmentPresentChecks.Run(args[2],args[4],args[6],args[8],false,true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-present-smoke" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return MaterialPresentChecks.Run(args[2],args[4],args[6],args[8]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-present-measure" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return MaterialPresentChecks.Run(args[2],args[4],args[6],args[8],true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-resident-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return MaterialPresentChecks.Run(args[2],args[4],args[6],args[8],residentCheck:true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-cook-image" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return MaterialPresentChecks.Run(args[2],args[4],args[6],args[8],false,true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-transparent-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return MaterialPresentChecks.Run(args[2],args[4],args[6],args[8],compareCook:true,transparentCheck:true); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-material-bound-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
        { try { return BoundMaterialPresentChecks.Run(args[2],args[4],args[6],args[8]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-large-prepare" && args[1] == "--engine-root" && args[3] == "--ir" && args[5] == "--output" && args[7] == "--worker")
        { try { return LargeShaderChecks.Run(args[2],args[4],args[6],args[8]); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 9 && args[0] == "shader-dev-background-cycles" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
            return ShaderDevelopmentGpuChecks.Run(args[2],args[4],args[6],args[8],false,true);
        if (args.Length == 9 && args[0] == "shader-dev-cycle-controls" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
            return ShaderDevelopmentGpuChecks.Run(args[2],args[4],args[6],args[8],false,false,true);
        if (args.Length == 9 && args[0] == "shader-dev-prepare-controls" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output" && args[7] == "--worker")
            return ShaderDevelopmentGpuChecks.Run(args[2],args[4],args[6],args[8],false,false,false,true);
        if (args.Length == 5 && args[0] == "shader-dev-invalid-compile-memory" && args[1] == "--engine-root" && args[3] == "--output")
        { try { return InvalidCompileMemoryChecks.Run(args[2],args[4]); } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 5 && args[0] == "shader-dev-invalid-reset-memory" && args[1] == "--engine-root" && args[3] == "--output")
        { try { return InvalidCompileMemoryChecks.Run(args[2],args[4],true); } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 5 && args[0] == "shader-dev-invalid-heap" && args[1] == "--engine-root" && args[3] == "--output")
        { try { return InvalidCompileMemoryChecks.Heap(args[2],args[4]); } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
        if (args.Length == 7 && args[0] == "shader-dev-service-heap" && args[1] == "--engine-root" && args[3] == "--output" && args[5] == "--worker")
        { try { return InvalidCompileMemoryChecks.ServiceHeap(args[2],args[4],args[6]); } catch(Exception e) { Console.Error.WriteLine(e); return 1; } }
#endif
        if (args.Length == 7 && args[0] == "shader-dev-gpu-check" && args[1] == "--engine-root" && args[3] == "--shaders" && args[5] == "--output") return ShaderDevelopmentGpuChecks.Run(args[2], args[4], args[6]);
        if (args.Length == 5 && args[0] == "cook-product-reuse-check" && args[1] == "--output" && args[3] == "--fixture") return LiveCookProductReuseChecks.Run(args[2], args[4]);
        if (args.Length == 5 && args[0] == "cook-dependency-reuse-check" && args[1] == "--output" && args[3] == "--fixture") return LiveCookDependencyReuseChecks.Run(args[2], args[4]);
        if (args.Length == 5 && args[0] == "reload-latency-check" && args[1] == "--output" && args[3] == "--fixture") return LiveReloadLatencyChecks.Run(args[2], args[4]);
        if (args.Length == 3 && args[0] == "module-load-check" && args[1] == "--output") return LiveModuleLoadChecks.Run(args[2]);
        if (args is ["free-camera-check"]) return CheckFreeCamera();
        if (args.Length == 3 && args[0] == "session-generation-check" && args[1] == "--output") return LiveSessionGenerationChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "session-ui-check" && args[1] == "--output") return LiveSessionUiChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "component-inspection-check" && args[1] == "--output") return LiveComponentInspectorChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "compiler-check" && args[1] == "--output") return LiveCompilerChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "source-monitor-check" && args[1] == "--output") return LiveSourceMonitorChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "completion-wait-check" && args[1] == "--output") return LiveCompletionWaitChecks.Run(args[2]);
        if (args.Length == 1 && args[0] == "focus-pause-check") return FocusPauseChecks.Run();
        if (args.Length == 3 && args[0] == "reload-preparation-check" && args[1] == "--output") return LiveReloadPreparationChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "declaration-delta-check" && args[1] == "--output") return LiveDeclarationDeltaChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "structural-preparation-check" && args[1] == "--output") return LiveStructuralPreparationChecks.Run(args[2]);
        if (args.Length == 7 && args[0] == "color-shader-replacement-check" && args[1] == "--output"
            && args[3] == "--before" && args[5] == "--after") return LiveColorShaderReplacementChecks.Run(args[2], args[4], args[6]);
        if (args.Length == 3 && args[0] == "comparison-session-check" && args[1] == "--output") return LiveComparisonSessionChecks.Run(args[2]);
        if (args.Length == 3 && args[0] == "report-publication-check" && args[1] == "--output") return LiveReportPublicationChecks.Run(args[2]);
        if (args.Length == 5 && args[0] == "shader-cook-snapshot-check" && args[1] == "--output" && args[3] == "--fixture") return LiveShaderCookSnapshotChecks.Run(args[2], args[4]);
        if (args.Contains("--consumer")) return args.Contains("--inspect-source") ? 2 : GraphicsShowcase.Run(args);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--watch" or "--inspect-source") continue;
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (args.Contains("--inspect-source"))
            return options.ContainsKey("--output") && options.ContainsKey("--engine-root") ? InspectSource(options) : 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        if (options.TryGetValue("--free-camera", out var cameraOption) && cameraOption is not ("true" or "false")) return 2;
        int status = Run(options, out var report, out var retired);
        if (status == 2) return status;
        CollectRetired(retired); report.RetiredContexts = retired.Count; report.LiveRetiredContexts = retired.Count(w => w.IsAlive);
        Save(Path.GetFullPath(options["--output"]), report);
        return report.LiveRetiredContexts == 0 ? status : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(Dictionary<string, string> options, out LiveShowcaseReport report, out List<WeakReference> retired)
    {
        string output = Path.GetFullPath(options["--output"]), root = Path.GetFullPath(options["--engine-root"]);
        report = new LiveShowcaseReport { ProducerPid = Environment.ProcessId }; retired = [];
        if (File.Exists(output) || Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output); Directory.CreateDirectory(Path.Combine(output, "consumer"));
        RenderThreadHost? renderHost = null;
        LiveSourceMonitor? sourceMonitor = null;
        RenderLiveCompiler? liveCompiler = null;
        LiveBackgroundReload? backgroundReload = null;
        bool renderThreadEnabled = Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_RENDER_THREAD") == "1";
        report.ContinueUnfocused = Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_CONTINUE_UNFOCUSED") == "1";
        string? gpuFramesRequested=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT");
        if(!string.IsNullOrWhiteSpace(gpuFramesRequested)&&(gpuFramesRequested is not("1" or "2")||gpuFramesRequested=="2"&&!renderThreadEnabled))
            throw new RenderContractException("LIVE_GPU_FRAMES_RENDER_THREAD_REQUIRED");
        Process? child = null; Task<string>? childError = null; LiveRenderOwner? active = null; RenderLiveCandidate? module = null;
        var rejectedOwners = new List<LiveRenderOwner>();
        var presentationState = new LivePresentationState(renderThreadEnabled || Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_PIPELINED_PRESENT") == "1");
        var preview = new LiveComparisonSession(output);
        presentationState.Session = preview;
        report.PresentationSchedulingMode = renderThreadEnabled ? "render-thread-fifo-two" : presentationState.Pipelined ? "fifo-two-synchronous-gpu-draw" : "synchronous";
        report.MaximumPendingFrames = presentationState.MaximumPendingFrames;
        bool observeFrames = Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_FRAME_TIMINGS") == "1";
        bool legacySceneInput = Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_SCENE_INPUT") == "1";
        var startup = Stopwatch.StartNew();
        try
        {
            string? requestedPresent = options.GetValueOrDefault("--present");
            string? requestedCap = options.GetValueOrDefault("--fps-cap");
            var requestedMode = GraphicsShowcaseConsumer.RequestedPresentMode(requestedPresent);
            double? capRate = GraphicsShowcaseConsumer.RequestedFrameCap(requestedCap, out bool capEnabled);
            report.RequestedPresentMode = requestedPresent; report.RequestedFrameCap = requestedCap;
            if (renderThreadEnabled && legacySceneInput) throw new RenderContractException("LIVE_RENDER_THREAD_IMMUTABLE_INPUT_REQUIRED");
            string? cpuJobsRequested = Environment.GetEnvironmentVariable("ENGINE_RENDER_CPU_JOBS");
            int cpuWorkers = string.IsNullOrWhiteSpace(cpuJobsRequested) || cpuJobsRequested == "0" ? 0
                : cpuJobsRequested == "2" ? 2 : throw new RenderContractException("LIVE_CPU_JOBS_WORKERS");
            if (cpuWorkers != 0 && !renderThreadEnabled) throw new RenderContractException("LIVE_CPU_JOBS_RENDER_THREAD_REQUIRED");
            if (renderThreadEnabled) renderHost = new RenderThreadHost(cpuJobs: new RenderCpuJobOptions(WorkerCount: cpuWorkers));
            report.FrameCompletionMode = renderHost?.FrameCompletionMode ?? "inline";
            var source = Sources(options, root);
            report.SourcePaths = source.Files;
            sourceMonitor = new LiveSourceMonitor(source.Files);
            string initialFingerprint = sourceMonitor.InitialFingerprint;
            bool finiteReference = options.GetValueOrDefault("--finite-reference") == "true";
            bool savePipeline = options.GetValueOrDefault("--save-pipeline") == "true";
            var compiler = liveCompiler = new RenderLiveCompiler(source.Files, source.Type);
            string? cache = options.GetValueOrDefault("--cook-cache") == "off" ? null
                : options.GetValueOrDefault("--cook-cache", Path.Combine(root, ".cache/shader-authoring-v1"));
            var reflectionEncoding = options.GetValueOrDefault("--reflection-encoding", "compiler") switch
            {
                "compiler" => ShaderCookReflectionEncoding.CompilerJson,
                "compact" => ShaderCookReflectionEncoding.CompactJson,
                _ => throw new RenderContractException("LIVE_REFLECTION_ENCODING: expected compiler or compact")
            };
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), cache, reflectionEncoding);
            var material = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package;
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = material };
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(1920, 1080, 1920, 1080, true, .65f, .32f, .90f, 1.08f, 1.12f, true);
            string? renderScale=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_RENDER_SCALE");
            string? upscaleMode=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_UPSCALE");
            if(renderScale is not null||upscaleMode is not null)
            {
                if(renderScale is null||!float.TryParse(renderScale,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float scale)
                    ||!float.IsFinite(scale)||scale<.5f||scale>1f)
                    throw new RenderContractException("LIVE_RENDER_SCALE", "specify a finite scale from 0.5 to 1.0");
                var mode=upscaleMode switch {null or "bilinear"=>RenderSpatialUpscale.Bilinear,"edge"=>RenderSpatialUpscale.EdgeAware,"fsr1"=>RenderSpatialUpscale.Fsr1,"nis"=>RenderSpatialUpscale.Nis,
                    _=>throw new RenderContractException("LIVE_UPSCALE", "expected bilinear, edge, fsr1 or nis")};
                settings=settings with{RenderWidth=(int)MathF.Round(1920*scale,MidpointRounding.AwayFromZero),RenderHeight=(int)MathF.Round(1080*scale,MidpointRounding.AwayFromZero)};
                string? sharpnessText=Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_UPSCALE_SHARPNESS");
                float sharpness=0.5f;
                if(sharpnessText is not null&&(!float.TryParse(sharpnessText,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out sharpness)||!float.IsFinite(sharpness)||sharpness<0||sharpness>1))
                    throw new RenderContractException("LIVE_UPSCALE_SHARPNESS", "expected a finite value from 0 to 1");
                effects=effects with{PresentationUpscale=mode,PresentationSharpness=sharpness};
            }
            var requestedTensors = RequestedTensorCaptures(options);
            var saveSettings = settings;
            if (options.TryGetValue("--save-size", out var saveSize))
            {
                var parts = saveSize.Split('x');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int width) || !int.TryParse(parts[1], out int height))
                    throw new ArgumentException("LIVE_SAVE_SIZE: supply an explicit owned extent such as 256x144.");
                saveSettings = settings with { RenderWidth = width, RenderHeight = height, OutputWidth = width, OutputHeight = height };
            }
            string? driverCache = options.GetValueOrDefault("--pipeline-cache") == "off" ? null
                : options.GetValueOrDefault("--pipeline-cache", Path.Combine(root, ".cache/vulkan-pipeline-v1"));
            RenderDeviceCapabilities capabilities;
            using (var discovery = LiveRenderOwner.Create(renderHost, paths, new(16, 16, 16, 16), effects with { PresentationUpscale = null }))
            { capabilities = discovery.Capabilities; discovery.Dispose(); report.DiscoveryTeardown = discovery.Resources(); }
            var initial = Prepare(renderHost, compiler, cooker, paths, settings, effects, capabilities, driverCache, 0, 1, output, finiteReference, savePipeline, saveSettings, rejectedOwners, out module, out active);
            report.Reloads.Add(initial);
            if (initial.ContextToAudit is not null) retired.Add(initial.ContextToAudit);
            if (!initial.Applied || module is null || active is null) throw new InvalidOperationException(initial.Failure);
            report.Revision = 1;
            PublishComponentInspection(output, report, initial);
            report.SessionUi = new(); report.SessionUi.Refresh(preview, report);
            report.GpuProfilingEnabled = active.IsGpuProfilingEnabled;
            report.DeferredFrameSubmissionMode = active.DeferredFrameSubmissionMode;
            report.MainThreadId = Environment.CurrentManagedThreadId;
            report.RenderThread = renderHost?.Inspect();
            if (renderHost is not null && Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_BACKGROUND_RELOAD") != "1")
            {
                backgroundReload = new(root, output, cache, compiler, paths, settings, effects, capabilities, driverCache, finiteReference, source.Files,
                    cooker.ExportCache(), cooker.ReflectionEncoding);
                cooker.BeginJob(); // Returned packages stay owned; the worker now holds the bounded reuse seed.
            }
            report.ReloadPreparationMode = backgroundReload is null ? "main-synchronous" : "resident-cpu-private-gpu";
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment["ENGINE_SHOWCASE_GPU_PRESENT_CONTEXTS"] =
                Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_PRESENT_RETIREMENT")=="1"?"1":"2";
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(typeof(LiveShowcaseProgram).Assembly.Location);
            foreach (string arg in new[] { "graphics-showcase", "--consumer", "--output", Path.Combine(output, "consumer") }) start.ArgumentList.Add(arg);
            child = Process.Start(start) ?? throw new IOException("LIVE_PRESENTER_START"); childError = child.StandardError.ReadToEndAsync(); report.ConsumerPid = child.Id;
            var connection = active.ConfigureGpuSharing(child.Id);
            Write(child, new("connect", Connection: connection) { FreeCamera = options.GetValueOrDefault("--free-camera") == "true",
                RequestedPresentMode = requestedPresent, RequestedFrameCap = requestedCap });
            if (Read(child).Kind != "handles-adopted") throw new IOException("LIVE_HANDLE_ADOPTION");
            active.ConnectionImported(connection.Id);
            var ready = Read(child); if (ready.Kind != "ready") throw new IOException("LIVE_READY"); report.Window = ready.Window; report.FocusLossCount = ready.FocusLossCount;
            if (requestedPresent is not null || requestedCap is not null)
            {
                if (ready.RequestedPresentMode != requestedPresent || ready.RequestedFrameCap != requestedCap
                    || ready.Present?.PresentMode != requestedMode.ToString().ToUpperInvariant())
                    throw new RenderContractException("LIVE_PRESENT_SELECTION_MISMATCH");
            }
            using var framePacer = capEnabled ? new WindowFramePacer((nint)Convert.ToInt64(
                ready.Window?.ImageHandle ?? throw new RenderContractException("LIVE_FRAME_CAP_WINDOW"), 16), capRate) : null;
            presentationState.AcceptCameraInput(ready.CameraInput);
            var freeCamera = new ShowcaseFreeCamera();
            string observed = initialFingerprint, attempted = initialFingerprint; long changedAt = 0, nextPoll = 0, nextComponentPoll = 0;
            string componentShowRequest = Path.Combine(output, "component-inspector.show.request");
            long forcedRefresh = 0;
            var clock = Stopwatch.StartNew(); double last = 0; float animation = 0; LiveReloadRecord? pendingPresent = null;
            ForwardCamera? previousCamera = null;
            var valueUpdateModes=new HashSet<string>(StringComparer.Ordinal);
            float? fixedTime = options.TryGetValue("--fixed-time", out var time) ? float.Parse(time, System.Globalization.CultureInfo.InvariantCulture) : null;
            float? animationStep = options.TryGetValue("--animation-step", out var step) ? float.Parse(step, System.Globalization.CultureInfo.InvariantCulture) : null;
            if(animationStep is {} seconds&&(!float.IsFinite(seconds)||seconds<=0||seconds>.1f))throw new ArgumentOutOfRangeException("--animation-step");
            report.AnimationStepSeconds=animationStep;
            int limit = options.TryGetValue("--frames", out var frames) ? int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture) : 0;
            int captureEvery = options.TryGetValue("--capture-every", out var captureStep) ? int.Parse(captureStep, System.Globalization.CultureInfo.InvariantCulture) : 0;
            if (captureEvery is < 0 or > 4096) throw new ArgumentOutOfRangeException("--capture-every");
            report.CaptureEveryFrames = captureEvery;
            if (observeFrames) { report.FrameTimingFrequency = Stopwatch.Frequency; report.FrameTimingCapacity=Math.Clamp(limit > 0 ? limit : 4096,1,16384); report.FrameTimings = new(report.FrameTimingCapacity); report.GcStart=LiveGcSnapshot.Capture(); }
            report.Status = "running"; Save(output, report);
            for (long sequence = 1; ; sequence++)
            {
                long loopStart = observeFrames ? Stopwatch.GetTimestamp() : 0;
                framePacer?.Wait();
                if (framePacer is not null) report.FrameCapRate = framePacer.Rate;
                int gc0=observeFrames?GC.CollectionCount(0):0,gc1=observeFrames?GC.CollectionCount(1):0,gc2=observeFrames?GC.CollectionCount(2):0;
                if (File.Exists(Path.Combine(output, "close.request"))) break;
                if (clock.ElapsedMilliseconds >= nextComponentPoll)
                {
                    nextComponentPoll = clock.ElapsedMilliseconds + 250;
                    if (File.Exists(componentShowRequest))
                    { File.Delete(componentShowRequest); report.ComponentInspectorShowPending = true; }
                    ReadSessionUiRequests(output, report);
                }
                SendReadyDraws(child, presentationState, report, observeFrames);
                CompleteReadyAcknowledgements(presentationState, report, startup, observeFrames);
                long pumpDone=observeFrames?Stopwatch.GetTimestamp():0;
                // Include unsent GPU tickets and sent frames awaiting exact consumer release.
                // This leaves headroom in the three shared image slots without dropping frames.
                if (presentationState.OutstandingFrames >= presentationState.MaximumPendingFrames)
                {
                    if (presentationState.Pending.Count == 0)
                        SendNextDraw(child, presentationState, report, observeFrames);
                    ProcessPendingPresentation(child, presentationState, report, startup, observeFrames);
                }
                long pressureDone=observeFrames?Stopwatch.GetTimestamp():0;
                if (presentationState.SaveRequested)
                {
                    DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                    Save(output, report); presentationState.SaveRequested = false;
                }
                if (presentationState.CloseRequested) break;
                double now = clock.Elapsed.TotalSeconds; float cameraDelta = (float)Math.Min(.1, now - last);
                if (ShowcasePausePolicy.AdvanceClock(presentationState.Paused,preview.Paused)) animation += animationStep ?? cameraDelta;
                else report.PausedClockFrames++;
                last = now;
                preview.Advance(animationStep ?? cameraDelta, presentationState.Paused);
                if (presentationState.SessionCommands.TryDequeue(out var uiCommand))
                {
                    DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                    bool accepted = preview.ProcessRequest(new(uiCommand.Id, uiCommand.ExpectedRevision, uiCommand.Command,
                        uiCommand.Name, uiCommand.Other, uiCommand.Time, uiCommand.StartTime, uiCommand.StepSeconds, uiCommand.WarmupFrames),
                        preview.Elapsed(fixedTime ?? animation), previousCamera ?? active!.Declaration?.Request.Frame.Scene.Camera ?? ForwardCamera.Game,
                        report.Revision, module!.SourceSha256, active!.ResetTemporalHistory,
                        module.Instance is IRenderLivePreviewReplay replayModule ? replayModule.ResetPreview : null, active!.InspectColorHistory);
                    RefreshSessionCommandUi(preview, report, presentationState, accepted ? uiCommand.Command : null);
                }
                if (File.Exists(Path.Combine(output, "session.request.json")) && !preview.Busy
                    && report.SessionUi!.PendingCommandId is null)
                {
                    DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                    bool accepted = preview.TryProcess(preview.Elapsed(fixedTime ?? animation), previousCamera ?? active!.Declaration?.Request.Frame.Scene.Camera ?? ForwardCamera.Game,
                        report.Revision, module!.SourceSha256, active!.ResetTemporalHistory,
                        module!.Instance is IRenderLivePreviewReplay replayModule ? replayModule.ResetPreview : null, active!.InspectColorHistory);
                    RefreshSessionCommandUi(preview, report, presentationState, accepted ? preview.LastAcceptedCommand : null);
                }
                long watcherStart=observeFrames?Stopwatch.GetTimestamp():0;
                bool requestRefresh = TakeRequest(output, "reload.request");
                if (requestRefresh) forcedRefresh = sourceMonitor.RequestRefresh();
                if (sourceMonitor.Mode == "legacy-poll" && (clock.ElapsedMilliseconds >= nextPoll || requestRefresh))
                {
                    nextPoll = clock.ElapsedMilliseconds + 100;
                    sourceMonitor.PollLegacy();
                }
                var sourceVersion = sourceMonitor.ReadCurrent();
                bool forced = false;
                if (forcedRefresh != 0 && sourceMonitor.TryReadRefresh(forcedRefresh, out var refreshedVersion))
                { sourceVersion = refreshedVersion; forced = true; }
                if (sourceVersion.Error is null)
                {
                    string current = sourceVersion.Fingerprint;
                    if (observed != current)
                    {
                        if (backgroundReload is null) DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                        backgroundReload?.Invalidate(current);
                        observed = current; changedAt = clock.ElapsedMilliseconds;
                    }
                    if (!preview.Busy && (forced || forcedRefresh == 0 && (current != attempted || backgroundReload?.NeedsRequest == true) && clock.ElapsedMilliseconds - changedAt >= 150))
                    {
                        if (backgroundReload is null) DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                        forcedRefresh = 0;
                        attempted = current;
                        if (backgroundReload is not null)
                            backgroundReload.Request(new(current, preview.Elapsed(fixedTime ?? animation), report.Revision + 1, sourceVersion.CompletedRequest), report.Frames);
                        else
                        {
                        var result = Reload(renderHost, compiler, cooker, paths, settings, effects, capabilities, driverCache, preview.Elapsed(fixedTime ?? animation),
                            report.Revision + 1, output, finiteReference, savePipeline, saveSettings, child, ref module, ref active, retired, rejectedOwners, report);
                        report.Reloads.Add(result); if (result.Applied) report.Revision++;
                        PublishComponentInspection(output, report, result);
                        report.SessionUiNeedsRefresh = true;
                        if (result.Applied) pendingPresent = result;
                        Save(output, report);
                        Console.Error.WriteLine($"[live] {(result.Applied ? "applied" : "retained")}: C# {result.CompileMilliseconds:F1} ms, total {result.TotalMilliseconds:F1} ms; {result.Failure}");
                        }
                    }
                }
                if (backgroundReload is not null && !preview.Busy)
                {
                    retired.AddRange(backgroundReload.Service.TakeRetiredContexts());
                    var result = PumpBackgroundReload(backgroundReload, renderHost!, compiler, cooker, paths, settings, effects, capabilities, driverCache,
                        preview.Elapsed(fixedTime ?? animation), output, finiteReference, savePipeline, saveSettings, child, presentationState, startup, observeFrames,
                        ref module, ref active, retired, rejectedOwners, report);
                    if (result is not null)
                    {
                        report.Reloads.Add(result); if (result.Applied) { report.Revision++; pendingPresent = result; }
                        PublishComponentInspection(output, report, result);
                        report.SessionUiNeedsRefresh = true;
                        Save(output, report);
                    }
                }
                long watcherDone=observeFrames?Stopwatch.GetTimestamp():0;
                if (presentationState.CloseRequested) break;
                bool capture = sequence == 8 || captureEvery > 0 && sequence % captureEvery == 0 || presentationState.RequestedCapture || TakeRequest(output, "capture.request") || limit > 0 && sequence == limit;
                presentationState.RequestedCapture = false;
                long firstNewPresentStart = pendingPresent is null ? 0 : Stopwatch.GetTimestamp();
                long inputStart=observeFrames?Stopwatch.GetTimestamp():0;
                float frameTime = preview.Elapsed(fixedTime ?? animation);
                if (report.SessionUiNeedsRefresh) { report.SessionUi!.Refresh(preview, report); report.SessionUiNeedsRefresh = false; }
                report.SessionUiClock = frameTime;
                report.SessionUiPaused = preview.Paused || presentationState.Paused;
                report.SessionUiBusy = preview.Busy;
                report.SessionUiNow = clock.ElapsedMilliseconds;
                var scene = module!.Instance.Frame(frameTime);
                bool wasFree = freeCamera.Enabled;
                var cameraInput = presentationState.TakeCameraInput();
                var inputCamera = freeCamera.Apply(scene.Camera, preview.Busy ? null : cameraInput, cameraDelta);
                var viewCamera = preview.Camera(preview.UseAuthoredCamera ? scene.Camera : inputCamera);
                if (freeCamera.Enabled || viewCamera != scene.Camera) scene = scene.WithCamera(viewCamera, preserveDirectionalShadowSelection: true);
                if (wasFree != freeCamera.Enabled) scene = scene.WithTemporalReset("showcase-camera-mode");
                if (module.Instance is IRenderLiveView viewModule) viewModule.SetViewCamera(viewCamera);
                report.FreeCameraEnabled = freeCamera.Enabled && !preview.HasCameraOverride;
                report.FreeCameraInputChangedFrames = freeCamera.ChangedFrames;
                report.FreeCameraInputPackets = presentationState.CameraInputPackets;
                report.FreeCameraMouseCounts = [presentationState.CameraMouseX, presentationState.CameraMouseY];
                report.CameraDependentModule = module.Instance is IRenderLiveView;
                var updates = CollectParameters(module.Instance, frameTime);
                foreach(var update in updates)valueUpdateModes.Add(update.Values.ValueUpdateMode);
                var camera = scene.Camera;
                var sessionCapture = preview.CaptureForFrame(report.Revision, module.SourceSha256, camera);
                capture |= sessionCapture is not null;
                if(previousCamera is not null&&(previousCamera.ViewProjection!=camera.ViewProjection||previousCamera.Eye!=camera.Eye))report.CameraChangedFrames++;
                previousCamera=camera;
                if(sequence==1)report.InitialCameraPose=ObserveCamera(camera);
                if(capture)report.LastCapturedCameraPose=ObserveCamera(camera);
                long inputReady = observeFrames ? Stopwatch.GetTimestamp() : 0;
                var owner = active!;
                long submitStart=observeFrames?Stopwatch.GetTimestamp():0;
                var completion = owner.Submit(scene, module.Instance.SceneId, sequence, updates, legacySceneInput);
                preview.Submitted();
                long submitReturned=observeFrames?Stopwatch.GetTimestamp():0;
                report.ParameterUpdates += updates.Length;
                presentationState.PendingDraws.Enqueue(new(owner, completion, report.Revision, capture, loopStart,
                    inputReady, pendingPresent, firstNewPresentStart){SessionCapture=sessionCapture,HostWork=observeFrames?new(inputStart,submitStart,submitReturned,pumpDone-loopStart,pressureDone-pumpDone,watcherDone-watcherStart,
                        GC.CollectionCount(0)-gc0,GC.CollectionCount(1)-gc1,GC.CollectionCount(2)-gc2):null});
                pendingPresent = null;
                report.PeakPendingFrames = Math.Max(report.PeakPendingFrames, presentationState.OutstandingFrames);
                SendReadyDraws(child, presentationState, report, observeFrames);
                if (!presentationState.Pipelined || preview.Busy)
                    DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                if (presentationState.SaveRequested)
                {
                    DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
                    Save(output, report); presentationState.SaveRequested = false;
                }
                if (presentationState.CloseRequested || limit > 0 && sequence >= limit) break;
            }
            DrainPendingPresentations(child, presentationState, report, startup, observeFrames);
            if(observeFrames)report.GcEnd=LiveGcSnapshot.Capture();
            CaptureRequestedTensors(active!, requestedTensors, settings, output, report);
            report.FinalHistoryGenerations = active!.InspectColorHistory().Select(h => h.Generation).ToArray();
            report.GpuInFlight=active.InspectGpuInFlight();
            report.GpuTemporal=active.InspectGpuTemporal();
            report.OwnedMeshCopies=active.InspectOwnedMeshCopies();
            report.GpuUploads=active.InspectGpuUploads();
            report.UniformPreparation=active.InspectUniformPreparation();
            report.MaterialHashes=active.InspectMaterialHashes();
            report.SourceMonitor=sourceMonitor.Inspect();
            report.CompletionWait=presentationState.CompletionWait.Inspect();
            report.ShaderValueUpdateModes=valueUpdateModes.Order(StringComparer.Ordinal).ToArray();
            report.FinalHistoryFrames = active.InspectColorHistory().Select(h => h.Frames).ToArray();
            if (presentationState.SaveRequested) { Save(output, report); presentationState.SaveRequested = false; }
            Write(child, new("close")); var closed = Read(child); if (closed.Kind != "closed") throw new IOException("LIVE_CLOSE");
            report.ConsumerTeardown = closed.Resources;
            report.Present = closed.Present ?? report.Present;
            if (!child.WaitForExit(10000) || child.ExitCode != 0) throw new IOException("LIVE_CONSUMER_EXIT");
            report.CompilerVerifications = cooker.CompilerVerifications; report.Status = "closed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        finally
        {
            if (backgroundReload is not null)
            {
                try { backgroundReload.Close(retired, report); }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Reload preparation: " + error); }
            }
            try { liveCompiler?.Dispose(); }
            catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Live compiler: " + error); }
            if (sourceMonitor is not null)
            {
                report.SourceMonitor ??= sourceMonitor.Inspect();
                try { sourceMonitor.Dispose(); }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Source monitor: " + error); }
                report.SourceMonitorAfterClose = sourceMonitor.Inspect();
            }
            bool consumerExitConfirmed = child is null;
            if (child is not null)
            {
                try { DrainPendingPresentations(child, presentationState, report, startup, observeFrames); }
                catch (Exception error) { report.CleanupFailure = "Pending drain: " + error.Message; }
                try
                {
                    if (!child.HasExited)
                    {
                        Write(child, new("close"));
                        if (!child.WaitForExit(5000)) { child.Kill(true); if (!child.WaitForExit(5000)) throw new IOException("LIVE_CONSUMER_KILL_TIMEOUT"); }
                    }
                }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.Message); }
                // A broken close pipe must still terminate the consumer before releasing its
                // producer images. This also ends any pending asynchronous protocol reader.
                try
                {
                    if (!child.HasExited)
                    {
                        child.Kill(true);
                        if (!child.WaitForExit(5000)) throw new IOException("LIVE_CONSUMER_KILL_TIMEOUT");
                    }
                }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.Message); }
                try { consumerExitConfirmed = child.HasExited; }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.Message); }
                if (childError is not null && consumerExitConfirmed) File.WriteAllText(Path.Combine(output, "consumer.stderr.log"), childError.GetAwaiter().GetResult());
                child.Dispose();
            }
            report.ConsumerExitConfirmed = consumerExitConfirmed;
            // A poisoned lane publishes preserved observations during its terminal cleanup.
            // Wait only for a lane already closing; a live consumer never grants retirement.
            if (renderHost?.Inspect().Closing == true)
            {
                try { renderHost.Completion.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult(); }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Lane completion: " + error.Message); }
            }
            // An unconfirmed consumer may still use its imported images. Preserve the pending
            // owners and report live resources instead of destroying them or claiming teardown.
            if (!consumerExitConfirmed)
            {
                report.Status = "failed"; report.ProducerRecoverySkipped = active is not null || presentationState.OutstandingFrames > 0;
                ObserveUnrecoveredOwner(active, report);
                string pending = string.Join(", ", presentationState.Pending.Select(p => $"{p.Frame.ConnectionId}/{p.Frame.Slot}/{p.Frame.Sequence}/revision{p.Revision}"));
                report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure,
                    $"LIVE_CONSUMER_EXIT_UNCONFIRMED: pid={report.ConsumerPid}; explicit GPU owner recovery skipped; pending={presentationState.Pending.Count} [{pending}]");
            }
            else
            {
                presentationState.Pending.Clear(); presentationState.PendingDraws.Clear();
                presentationState.PendingAcknowledgements.Clear(); presentationState.LastReplyRead = null;
            }
            try
            {
                if (consumerExitConfirmed && active is not null) { active.Dispose(consumerRetired: true); report.ProducerTeardowns.Add(active.Resources()); report.SharingTeardowns.Add(active.SharedGpuProducerObservation()); }
            }
            catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.ToString()); }
            foreach (var rejectedOwner in rejectedOwners)
            {
                try
                {
                    if (consumerExitConfirmed)
                    {
                        rejectedOwner.Dispose(consumerRetired: true);
                        report.ProducerTeardowns.Add(rejectedOwner.Resources());
                        report.SharingTeardowns.Add(rejectedOwner.SharedGpuProducerObservation());
                    }
                }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Rejected owner: " + error); }
            }
            // Module release and lane termination must still be attempted when shared retirement
            // is refused. Such an owner stays live and is reported, never counted as recovered.
            try
            {
                if (module is not null) { retired.Add(module.LoadContextWeakReference); module.Dispose(); module = null; }
                report.RetiredContexts = retired.Count;
            }
            catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.ToString()); }
            if (consumerExitConfirmed)
            {
                try { renderHost?.Dispose(); }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, error.ToString()); }
            }
            report.RenderThread = renderHost?.Inspect();
            report.CpuJobs = renderHost?.TerminalCpuJobs;
            report.OwnedMeshCopiesAfterClose = active?.RetiredOwnedMeshCopies;
            report.GpuUploadsAfterClose = active?.RetiredGpuUploads;
            report.UniformPreparationAfterClose = active?.RetiredUniformPreparation;
            report.MaterialHashesAfterClose = active?.RetiredMaterialHashes;
            if (consumerExitConfirmed && report.CleanupFailure is not null) ObserveUnrecoveredOwner(active, report);
            foreach (var rejectedOwner in rejectedOwners)
            {
                try
                {
                    var resources = rejectedOwner.Resources();
                    if (resources.Live > 0 || resources.AllocationBytes > 0)
                    {
                        report.ProducerRecoverySkipped = true;
                        report.UnrecoveredCandidateResources.Add(resources);
                        report.UnrecoveredCandidateSharing.Add(rejectedOwner.SharedGpuProducerObservation());
                    }
                }
                catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Rejected owner observation: " + error.Message); }
            }
            Save(output, report);
        }
        return report.Status == "closed" && report.CleanupFailure is null && report.LiveRetiredContexts == 0
            && report.ProducerTeardowns.All(r => r.Live == 0 && r.AllocationBytes == 0)
            && report.ConsumerTeardown is { Live: 0, AllocationBytes: 0 } ? 0 : 1;
    }

    private static LiveReloadRecord Prepare(RenderThreadHost? renderHost, RenderLiveCompiler compiler, ShaderDevelopmentCooker cooker, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderDeviceCapabilities capabilities, string? driverCache,
        float elapsed, long revision, string output, bool finiteReference, bool savePipeline, RenderPipelineSettings saveSettings,
        List<LiveRenderOwner> rejectedOwners, out RenderLiveCandidate? candidate, out LiveRenderOwner? renderer)
    {
        candidate = null; renderer = null; var total = Stopwatch.StartNew();
        var result = compiler.Compile(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("live-" + revision))));
        var compilation = new LiveCompileObservation(result.Succeeded, revision, result.SourceSha256, result.CompileMilliseconds,
            result.InstantiationMilliseconds, result.EmitReused, result.Diagnostics) { ModuleLoadTiming = result.ModuleLoadTiming };
        string compileFile = Path.Combine(output, "live-compile.json");
        File.WriteAllText(compileFile + ".pending", JsonSerializer.Serialize(compilation, LiveJson.Default.LiveCompileObservation) + "\n");
        File.Move(compileFile + ".pending", compileFile, true);
        Console.Error.WriteLine($"[live-compile] {(result.Succeeded ? "passed" : "failed")}: {result.CompileMilliseconds:F1} ms");
        foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity == "Error"))
            Console.Error.WriteLine($"{diagnostic.File}({diagnostic.Line},{diagnostic.Column}): {diagnostic.Code}: {diagnostic.Message}");
        var record = new LiveReloadRecord { Revision = revision, CompileMilliseconds = result.CompileMilliseconds,
            SourceSha256 = result.SourceSha256, EmitReused = result.EmitReused, Diagnostics = result.Diagnostics,
            InstantiationMilliseconds = result.InstantiationMilliseconds, ContextToAudit = result.RejectedLoadContext,
            ModuleLoadTiming = result.ModuleLoadTiming };
        int cook = cooker.CookCount, starts = cooker.CompilerStarts, hits = cooker.PersistentCacheHits, memoryHits = cooker.CacheHits;
        try
        {
            if (!result.Succeeded || result.Candidate is null) { record.Failure = "RENDER_LIVE_COMPILE"; return record; }
            candidate = result.Candidate;
            var scene = candidate.Instance.Frame(elapsed);
            record.CookCpuBegin = cooker.InspectCpuWork();
            cooker.BeginJob(); var stage = Stopwatch.StartNew();
            var profile=(candidate.Instance as IRenderLiveTargetProfile)?.Profile??RenderTargetProfile.WindowsDeferred;
            var author = candidate.Instance;
            var build = new RenderAuthoringJob(cooker).Build(c => RenderLiveAuthoring.Compose(author, c), profile, capabilities, defaultSurface: paths.MaterialPackage!.Fragment);
            record.AuthoringMilliseconds = stage.Elapsed.TotalMilliseconds;
            record.AuthoringCpuTiming = build.CpuTiming; record.CookCpuAfterBuild = cooker.InspectCpuWork();
            record.ShaderInspections = build.ShaderInspections; record.AuthoringDiagnostics = build.Diagnostics;
            if (!build.Succeeded) throw new RenderContractException(string.Join("\n", build.Diagnostics.Select(d => d.Code + ": " + d.Message)));
            if (build.RequirePlan().Composition is { } inspection) _ = RenderTargetCompositionJson.Write(inspection);
            stage.Restart();
            renderer = LiveRenderOwner.Create(renderHost, paths with { MaterialPrograms = build.MaterialPrograms }, settings, effects with { ColorPipeline = build.RequirePlan() },
                gpuPresentation: true, pipelineCacheDirectory: driverCache, profileInitialization: true);
            record.RendererMilliseconds = stage.Elapsed.TotalMilliseconds; stage.Restart();
            record.RendererInitializationTimings = renderer.InitializationTimings();
            record.DriverPipelineCache = renderer.DriverPipelineCacheObservation();
            if (candidate.Instance is IRenderLiveView viewModule) viewModule.SetViewCamera(scene.Camera);
            ApplyParameters(candidate.Instance, renderer, elapsed);
            if (candidate.Instance is IRenderLiveDeltaModule)
                renderer.Declaration = LiveDeclarationDelta.Capture(new(new(paths with { MaterialPrograms = build.MaterialPrograms }, settings,
                effects with { ColorPipeline = build.RequirePlan() }, gpuPresentation: true,
                profileInitialization: true, pipelineCacheDirectory: driverCache),
                new(scene, candidate.Instance.SceneId, 1, CollectParameters(candidate.Instance, elapsed)),
                Path.Combine(Path.GetDirectoryName(effects.EffectsCompute)!, "finite-validation.comp.spv"), finiteReference));
            renderer.DrawComposition(scene, candidate.Instance.SceneId);
            RenderContractException? finiteFailure = null;
            try { renderer.ValidatePipelineFiniteOutputs(Path.Combine(Path.GetDirectoryName(effects.EffectsCompute)!, "finite-validation.comp.spv")); }
            catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal)) { finiteFailure = error; }
            record.GpuValidationMilliseconds = stage.Elapsed.TotalMilliseconds;
            record.FiniteReadbackBytes = renderer.LastPipelineTensorReadbackObservation() is { } finiteObservation ? checked((long)finiteObservation.HostMappedBytes) : -1;
            if (record.FiniteReadbackBytes != 16) throw new RenderContractException("LIVE_FINITE_READBACK_BYTES");
            if (finiteReference)
            {
                stage.Restart(); RenderContractException? referenceFailure = null;
                try { renderer.ValidatePipelineFiniteOutputs(); }
                catch (RenderContractException error) when (error.Code.StartsWith("PIPELINE_NONFINITE_RESULT", StringComparison.Ordinal)) { referenceFailure = error; }
                record.FiniteReferenceMilliseconds = stage.Elapsed.TotalMilliseconds;
                if (finiteFailure?.Message != referenceFailure?.Message) throw new RenderContractException("LIVE_FINITE_VALIDATOR_MISMATCH");
                record.FiniteReferenceMatched = true;
            }
            if (finiteFailure is not null) throw finiteFailure;
            record.PassIds = renderer.InspectColorPipeline().Select(p => p.Id).ToArray();
            record.HistoryCount = renderer.InspectColorHistory().Length;
            // Save declarations and current numeric values, never GPU cache pixels.
            record.InitialHistoryGenerations = renderer.InspectColorHistory().Select(h => h.Generation).ToArray();
            if (savePipeline)
            {
                var savePlan=renderer.ExportColorPipeline();
                if(savePlan.Deferred is not null)record.OwnedPipelineCapacity = DevelopmentPipelinePackage.InspectDeferredCapacity(paths.MaterialPackage!,
                    saveSettings, paths, effects.EffectsCompute, savePlan, build.MaterialPrograms);
                var owned = DevelopmentPipelinePackage.Create(paths.MaterialPackage!, null, saveSettings,
                    paths, effects.EffectsCompute, savePlan, build.MaterialPrograms);
                string pipelinePath = Path.Combine(output, "pipeline-revision" + revision + ".dpv");
                File.WriteAllBytes(pipelinePath, owned);
                record.OwnedPipelinePath = pipelinePath; record.OwnedPipelineBytes = owned.Length;
                record.OwnedRenderWidth = saveSettings.RenderWidth; record.OwnedRenderHeight = saveSettings.RenderHeight;
            }
            record.Applied = true;
        }
        catch (Exception error)
        {
            record.Failure = error.ToString();
            if(error is RenderContractException { Code: "GRAPH_BOUNDS" })
            {
                var bounds=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(var key in new[]{"resourceCount","resourceLimit","passCount","passLimit"})
                    if(error.Data[key] is int value)bounds.Add(key,value);
                if(bounds.Count>0)record.Failure+="\nCompleted graph bounds: "+string.Join(", ",bounds.Select(p=>p.Key+"="+p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            record.OwnedPipelineCapacity ??= error.Data[DevelopmentPipelinePackage.DeferredCapacityDiagnosticKey]
                as DevelopmentDeferredPipelineCapacity;
            try { renderer?.Dispose(); record.RejectedTeardown = renderer?.Resources(); }
            catch (Exception retirementError)
            {
                if (renderer is not null) rejectedOwners.Add(renderer);
                record.Failure += "\nCandidate retirement: " + retirementError.Message;
            }
            finally
            {
                renderer = null;
                if (candidate is not null) { record.ContextToAudit = candidate.LoadContextWeakReference; candidate.Dispose(); candidate = null; }
            }
        }
        finally
        {
            record.CookCount = cooker.CookCount - cook; record.CompilerStarts = cooker.CompilerStarts - starts;
            record.PersistentCacheHits = cooker.PersistentCacheHits - hits; record.TotalMilliseconds = total.Elapsed.TotalMilliseconds;
            record.MemoryCacheHits = cooker.CacheHits - memoryHits;
        }
        return record;
    }

    // Separate stack frame prevents retired ALC references from surviving in the animation loop.
    private static LiveReloadRecord Reload(RenderThreadHost? renderHost, RenderLiveCompiler compiler, ShaderDevelopmentCooker cooker, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderDeviceCapabilities capabilities, string? driverCache,
        float elapsed, long revision, string output, bool finiteReference, bool savePipeline, RenderPipelineSettings saveSettings, Process child, ref RenderLiveCandidate? module, ref LiveRenderOwner? active,
        List<WeakReference> retired, List<LiveRenderOwner> rejectedOwners, LiveShowcaseReport report)
    {
        var clock = Stopwatch.StartNew();
        var result = Prepare(renderHost, compiler, cooker, paths, settings, effects, capabilities, driverCache, elapsed, revision, output, finiteReference, savePipeline, saveSettings, rejectedOwners, out var candidate, out var renderer);
        if (!result.Applied || candidate is null || renderer is null)
        { if (result.ContextToAudit is not null) retired.Add(result.ContextToAudit); return result; }
        try
        {
            var connection = renderer.ConfigureGpuSharing(child.Id); Write(child, new("reconnect", Connection: connection));
            if (Read(child).Kind != "handles-adopted") throw new IOException("LIVE_HANDLE_ADOPTION"); renderer.ConnectionImported(connection.Id);
            var ready = Read(child); if (ready.Kind != "ready") throw new RenderContractException(ready.Failure ?? "LIVE_RECONNECT");
            report.Window = ready.Window;
        }
        catch (Exception error)
        {
            result.Applied = false; result.Failure = error.ToString(); bool retirementDeferred = false;
            try { renderer.Dispose(); result.RejectedTeardown = renderer.Resources(); }
            catch (Exception retirementError)
            {
                retirementDeferred = true; rejectedOwners.Add(renderer);
                result.Failure += "\nRetirement deferred until consumer exit: " + retirementError.Message;
            }
            finally { retired.Add(candidate.LoadContextWeakReference); candidate.Dispose(); }
            result.TotalMilliseconds = clock.Elapsed.TotalMilliseconds;
            if (retirementDeferred || error is IOException or TimeoutException)
            {
                report.Reloads.Add(result);
                throw new IOException("LIVE_RECONNECT_RESTART_REQUIRED", error);
            }
            return result;
        }
        var old = active!; active = renderer;
        var oldModule = module!; module = candidate;
        old.Dispose(consumerRetired: true); report.ProducerTeardowns.Add(old.Resources()); report.SharingTeardowns.Add(old.SharedGpuProducerObservation());
        retired.Add(oldModule.LoadContextWeakReference); oldModule.Dispose();
        result.TotalMilliseconds = clock.Elapsed.TotalMilliseconds;
        return result;
    }

    private static LiveSources Sources(Dictionary<string, string> options, string root)
    {
        if (options.TryGetValue("--live-source", out var file))
        {
            file = Path.GetFullPath(file); if (new FileInfo(file).Length > 65536) throw new InvalidDataException("LIVE_MANIFEST_BYTES");
            var sources = JsonSerializer.Deserialize(File.ReadAllText(file), LiveJson.Default.LiveSources) ?? throw new InvalidDataException("LIVE_MANIFEST");
            return sources with { Files = sources.Files.Select(p => Path.GetFullPath(p, Path.GetDirectoryName(file)!)).ToArray() };
        }
        return new("Engine.Rendering.PipelineProbe.AureoleLiveModule", [Path.Combine(root, "src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs"),
            Path.Combine(root, "src/Engine.Rendering.PipelineProbe/GraphicsShowcasePipeline.cs"), Path.Combine(root, "assets/showcase/aureole/AureoleLiveModule.cs")]);
    }
    private static bool TakeRequest(string output, string name)
    { string path = Path.Combine(output, name); if (!File.Exists(path)) return false; File.Delete(path); return true; }
    private static LiveCameraPose ObserveCamera(ForwardCamera camera)
    {
        var m=camera.ViewProjection;
        return new([camera.Eye.X,camera.Eye.Y,camera.Eye.Z],
            [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44],camera.Orthographic);
    }
    private static int ApplyParameters(IRenderLiveModule module, LiveRenderOwner renderer, float elapsed)
    {
        if (module is not IRenderLiveParameters animated) return 0;
        int count = 0;
        foreach (var update in animated.Parameters(elapsed))
        {
            renderer.SetShaderParameters(update.PassId, update.Values);
            count++;
        }
        return count;
    }
    private static RenderShaderParameterUpdate[] CollectParameters(IRenderLiveModule module, float elapsed)
        => module is IRenderLiveParameters animated
            ? animated.Parameters(elapsed).Select(update => new RenderShaderParameterUpdate(update.PassId, update.Values)).ToArray()
            : [];
    private static void CollectRetired(List<WeakReference> retired)
    { for (int i = 0; i < 3 && retired.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } }
    internal static void Write(Process child, ShowcaseMessage message)
    { child.StandardInput.WriteLine(JsonSerializer.Serialize(message, ShowcaseJson.Default.ShowcaseMessage)); child.StandardInput.Flush(); }
    internal static ShowcaseMessage Read(Process child)
    {
        var line = child.StandardOutput.ReadLineAsync(); if (!line.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("LIVE_PEER_TIMEOUT");
        var result = JsonSerializer.Deserialize(line.Result ?? throw new IOException("LIVE_PEER_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("LIVE_PEER_MESSAGE");
        if (result.Kind == "failed") throw new IOException(result.Failure); return result;
    }
    // Each protocol reader awaits its predecessor before touching StreamReader.
    // These readers never call a module or mutate a renderer/report.
    private static async Task<LivePresentationReply> ReadPresentationAsync(Process child, Task<LivePresentationReply>? previous)
    {
        if (previous is not null) { _ = await previous.ConfigureAwait(false); previous = null; }
        string? line = await child.StandardOutput.ReadLineAsync().ConfigureAwait(false);
        long lineRead=Stopwatch.GetTimestamp();
        var message = JsonSerializer.Deserialize(line ?? throw new IOException("LIVE_PEER_EOF"), ShowcaseJson.Default.ShowcaseMessage)
            ?? throw new IOException("LIVE_PEER_MESSAGE");
        if (message.Kind == "failed") throw new IOException(message.Failure);
        return new(message, Stopwatch.GetTimestamp()){LineReadCompleteTicks=lineRead};
    }
    private static void ProcessPendingPresentation(Process child, LivePresentationState state, LiveShowcaseReport report,
        Stopwatch startup, bool observeFrames)
    {
        if (state.Pending.Count == 0) return;
        long processingStart=observeFrames?Stopwatch.GetTimestamp():0;
        var pending = state.Pending.Peek();
        var deadline=LiveCompletionWait.Deadline(TimeSpan.FromSeconds(30));
        LivePresentationReply reply;
        if(pending.ReplyRead is { } task)
        {
            while(!task.IsCompleted)
            {
                var renderHead=state.PendingDraws.TryPeek(out var waitingDraw)?waitingDraw.Completion:null;
                if(state.CompletionWait.WaitForEither(task,renderHead,deadline)==LiveCompletionReady.RenderReady)
                    SendReadyDraws(child,state,report,observeFrames);
            }
            reply=state.CompletionWait.WaitResult(task,deadline);
        }
        else reply=new(Read(child),Stopwatch.GetTimestamp());
        var presented = reply.Message;
        if (presented.Kind != "presented" || presented.Release is not { } release
            || release.ConnectionId != pending.Frame.ConnectionId || release.Sequence != pending.Frame.Sequence
            || release.Slot != pending.Frame.Slot || release.ConsumerProcessId != child.Id)
            throw new IOException("LIVE_PRESENT_EXACT_RELEASE");
        // The queued owner, rather than a later active candidate, accepts this exact release.
        long acknowledgementStart=observeFrames?Stopwatch.GetTimestamp():0;
        var acknowledgement = pending.Owner.AcknowledgeSharedGpuRelease(release);
        state.Pending.Dequeue(); if (state.Pending.Count == 0) state.LastReplyRead = null;
        state.Paused = presented.Paused; state.RequestedCapture |= presented.Capture; state.CloseRequested |= presented.Close;
        report.FocusLossCount = presented.FocusLossCount;
        state.AcceptCameraInput(presented.CameraInput);
        AcceptSessionUiCommand(state, report, presented.SessionCommand, pending.Frame.Sequence);
        state.PendingAcknowledgements.Enqueue(new(pending, reply, acknowledgement){ProcessingStartedTicks=processingStart,AcknowledgementRequestedTicks=acknowledgementStart});
        CompleteReadyAcknowledgements(state, report, startup, observeFrames);
        if (state.PendingAcknowledgements.Count >= 2)
            CompleteNextAcknowledgement(state, report, startup, observeFrames);
    }
    private static void CompleteReadyAcknowledgements(LivePresentationState state, LiveShowcaseReport report,
        Stopwatch startup, bool observeFrames)
    {
        while (state.PendingAcknowledgements.TryPeek(out var ack) && ack.Completed.IsCompleted)
            CompleteNextAcknowledgement(state, report, startup, observeFrames);
    }
    private static void CompleteNextAcknowledgement(LivePresentationState state, LiveShowcaseReport report,
        Stopwatch startup, bool observeFrames)
    {
        var accepted = state.PendingAcknowledgements.Peek();
        long acknowledgement = state.CompletionWait.WaitResult(accepted.Completed,LiveCompletionWait.Deadline(TimeSpan.FromSeconds(30)));
        var pending = accepted.Pending; var reply = accepted.Reply; var presented = reply.Message;
        state.PendingAcknowledgements.Dequeue();
        report.Frames = pending.Frame.Sequence; report.Present = presented.Present;
        if (presented.Window is not null) { report.Window = presented.Window; state.SaveRequested = true; }
        report.SessionUi!.ObserveWindow(presented.Window?.SessionWindow, pending.Frame.Sequence);
        if (presented.SessionUiTest is { } test)
        {
            report.SessionUiTestResults ??= [];
            if (report.SessionUiTestResults.Count >= 64) throw new InvalidDataException("LIVE_SESSION_UI_TEST_RESULT_CAPACITY");
            report.SessionUiTestResults.Add(test); state.SaveRequested = true;
        }
        if (observeFrames && report.FrameTimings!.Count < report.FrameTimingCapacity)
            report.FrameTimings.Add(new(pending.Frame.Sequence, pending.LoopStartTicks, pending.InputReadyTicks,
                pending.DrawCompleteTicks, acknowledgement, pending.Capture, pending.Revision) {
                FrameSentTicks = pending.FrameSentTicks, PresentReplyReadCompleteTicks = reply.ReadCompleteTicks,
                PendingFramesAtSend = pending.PendingFramesAtSend, ConnectionId = pending.Frame.ConnectionId,
                EnqueuedTicks = pending.EnqueuedTicks, RenderStartedTicks = pending.RenderStartedTicks,
                Temporal = pending.Temporal,HostWork=pending.HostWork,Execution=pending.Execution,Publication=pending.Publication,Consumer=presented.FrameTiming,
                MainAdoptStartedTicks=pending.MainAdoptStartedTicks,MainAdoptedTicks=pending.MainAdoptedTicks,
                FrameSendStartedTicks=pending.FrameSendStartedTicks,ReplyLineReadCompleteTicks=reply.LineReadCompleteTicks,
                ReplyProcessingStartedTicks=accepted.ProcessingStartedTicks,AcknowledgementRequestedTicks=accepted.AcknowledgementRequestedTicks
            });
        else if(observeFrames)report.FrameTimingDroppedFrames++;
        if (pending.FirstNewPresent is { } first)
        {
            // This observes host protocol receipt, not the consumer's unavailable generation time.
            first.FirstNewPresentMilliseconds = first.TotalMilliseconds
                + Stopwatch.GetElapsedTime(pending.FirstNewPresentStartTicks, reply.ReadCompleteTicks).TotalMilliseconds;
            state.SaveRequested = true;
        }
        if (pending.Frame.Sequence == 1)
            report.FirstPresentMilliseconds = startup.Elapsed.TotalMilliseconds - Stopwatch.GetElapsedTime(reply.ReadCompleteTicks).TotalMilliseconds;
        if (pending.Capture)
        {
            report.CapturePath = presented.CapturePath; report.CaptureRevision = pending.Revision;
            state.SaveRequested = true;
        }
        if (pending.SessionCapture is { } sessionCapture)
        {
            state.Session!.Complete(sessionCapture, pending.Frame.Sequence, presented.CapturePath, pending.SessionGenerationFailure);
            report.SessionCaptures = state.Session.CompletedCaptures;
            report.SessionUiNeedsRefresh = true;
            state.SaveRequested = true;
        }
    }
    private static void DrainPendingPresentations(Process child, LivePresentationState state, LiveShowcaseReport report,
        Stopwatch startup, bool observeFrames)
    {
        while (state.PendingDraws.Count > 0) SendNextDraw(child, state, report, observeFrames);
        while (state.Pending.Count > 0) ProcessPendingPresentation(child, state, report, startup, observeFrames);
        while (state.PendingAcknowledgements.Count > 0) CompleteNextAcknowledgement(state, report, startup, observeFrames);
        state.LastReplyRead = null;
    }
    private static void SendReadyDraws(Process child, LivePresentationState state, LiveShowcaseReport report, bool observeFrames)
    {
        while (state.PendingDraws.TryPeek(out var draw) && draw.Completion.IsCompleted)
            SendNextDraw(child, state, report, observeFrames);
    }
    private static void SendNextDraw(Process child, LivePresentationState state, LiveShowcaseReport report, bool observeFrames)
    {
        long adoptStarted=observeFrames?Stopwatch.GetTimestamp():0;
        var draw = state.PendingDraws.Peek();
        var completed = state.CompletionWait.WaitResult(draw.Completion,LiveCompletionWait.Deadline(TimeSpan.FromSeconds(30)));
        long adopted=observeFrames?Stopwatch.GetTimestamp():0;
        var mapped = completed.Readback;
        if (mapped is null || mapped.HostMappedBytes != 0 || mapped.Copies.Length != 0)
            throw new InvalidOperationException("LIVE_NORMAL_READBACK");
        long sendStart=observeFrames?Stopwatch.GetTimestamp():0;
        var inspector = TakeComponentInspectorUpdate(report);
        var ui = report.SessionUi!;
        var sessionState = ui.Take(report.SessionUiNow, report.SessionUiClock, report.SessionUiPaused, report.SessionUiBusy,
            report.Window?.SessionWindow?.Visible == true);
        bool showSession = ui.ShowPending; ui.ShowPending = false;
        var sessionTest = ui.TestPending; ui.TestPending = null;
        Write(child, new("frame", Frame: completed.Frame, Capture: draw.Capture) {
            ComponentInspectorText = inspector.Text, ShowComponentInspector = inspector.Show,
            SessionState = sessionState, ShowSessionWindow = showSession, SessionUiTestAction = sessionTest });
        long sent = observeFrames ? Stopwatch.GetTimestamp() : 0;
        Task<LivePresentationReply>? replyRead = null;
        if (state.Pipelined)
            state.LastReplyRead = replyRead = ReadPresentationAsync(child, state.LastReplyRead);
        var sessionCapture = draw.SessionCapture;
        string? sessionGenerationFailure = null;
        if (sessionCapture?.GenerationSnapshot is not null)
        {
            try { sessionCapture = LiveComparisonSession.AttachCaptureGenerations(sessionCapture, draw.Owner.InspectColorHistory(), completed.Frame.Sequence); }
            catch (RenderContractException error) { sessionGenerationFailure = error.Code; }
        }
        state.Pending.Enqueue(new(draw.Owner, completed.Frame, draw.Revision, draw.Capture, draw.LoopStartTicks,
            draw.InputReadyTicks, observeFrames ? completed.CompletedTicks : 0, sent, state.Pending.Count + 1,
            draw.FirstNewPresent, draw.FirstNewPresentStartTicks, replyRead)
            { EnqueuedTicks = completed.EnqueuedTicks, RenderStartedTicks = completed.StartedTicks,
                Temporal = completed.Temporal,Execution=completed.Execution,Publication=completed.Publication,HostWork=draw.HostWork,FrameSendStartedTicks=sendStart,
                MainAdoptStartedTicks=adoptStarted,MainAdoptedTicks=adopted,SessionCapture=sessionCapture,SessionGenerationFailure=sessionGenerationFailure });
        state.PendingDraws.Dequeue();
        report.CompletedGpuFrames++;
    }
    private static string JoinCleanupFailure(string? previous, string current)
        => previous is null ? current : previous + "\n" + current;
    private static void ObserveUnrecoveredOwner(LiveRenderOwner? owner, LiveShowcaseReport report)
    {
        if (owner is null) return;
        try
        {
            var resources = owner.Resources();
            if (resources.Live == 0 && resources.AllocationBytes == 0) return;
            report.ProducerRecoverySkipped = true;
            report.UnrecoveredProducerResources = resources;
            report.UnrecoveredSharing = owner.SharedGpuProducerObservation();
        }
        catch (Exception error) { report.CleanupFailure = JoinCleanupFailure(report.CleanupFailure, "Owner observation: " + error.Message); }
    }
    private sealed class LivePresentationState(bool pipelined)
    {
        internal readonly LiveCompletionWait CompletionWait=new(Environment.GetEnvironmentVariable("ENGINE_SHOWCASE_LEGACY_COMPLETION_WAIT")=="1");
        internal bool Pipelined { get; } = pipelined;
        internal int MaximumPendingFrames => Pipelined ? 2 : 1;
        internal readonly Queue<LivePendingPresentation> Pending = new(2);
        internal readonly Queue<LivePendingDraw> PendingDraws = new(2);
        internal readonly Queue<LivePendingAcknowledgement> PendingAcknowledgements = new(2);
        internal int OutstandingFrames => Pending.Count + PendingDraws.Count;
        internal Task<LivePresentationReply>? LastReplyRead;
        internal bool Paused, RequestedCapture, CloseRequested, SaveRequested;
        internal LiveComparisonSession? Session;
        internal readonly Queue<ShowcaseSessionCommand> SessionCommands = new(4);
        private ShowcaseCameraInput? cameraInput;
        internal long CameraInputPackets, CameraMouseX, CameraMouseY;
        internal void AcceptCameraInput(ShowcaseCameraInput? next)
        {
            if (next is null) return;
            CameraInputPackets++; CameraMouseX += next.MouseX; CameraMouseY += next.MouseY;
            bool continuing = cameraInput is { Focused: true }
                && next.Focused && cameraInput.Enabled == next.Enabled;
            int x = (int)Math.Clamp((long)next.MouseX + (continuing ? cameraInput!.MouseX : 0), -1000000, 1000000);
            int y = (int)Math.Clamp((long)next.MouseY + (continuing ? cameraInput!.MouseY : 0), -1000000, 1000000);
            // A button-up reply must not erase preceding, still-unconsumed raw motion.
            cameraInput = next with { MouseX = x, MouseY = y, Looking = next.Looking || x != 0 || y != 0 };
        }
        internal ShowcaseCameraInput? TakeCameraInput()
        {
            var next = cameraInput;
            if (next is not null) cameraInput = next with { MouseX = 0, MouseY = 0 };
            return next;
        }
    }
    private readonly record struct LivePresentationReply(ShowcaseMessage Message, long ReadCompleteTicks){internal long LineReadCompleteTicks{get;init;}}
    private readonly record struct LivePendingAcknowledgement(LivePendingPresentation Pending,
        LivePresentationReply Reply, Task<long> Completed){internal long ProcessingStartedTicks{get;init;}internal long AcknowledgementRequestedTicks{get;init;}}
    private readonly record struct LivePendingDraw(LiveRenderOwner Owner, Task<RenderFrameCompletion> Completion,
        long Revision, bool Capture, long LoopStartTicks, long InputReadyTicks,
        LiveReloadRecord? FirstNewPresent, long FirstNewPresentStartTicks){internal LiveHostFrameWork? HostWork{get;init;} internal LiveSessionCapture? SessionCapture{get;init;}}
    private readonly record struct LivePendingPresentation(LiveRenderOwner Owner, SharedGpuFrame Frame, long Revision, bool Capture,
        long LoopStartTicks, long InputReadyTicks, long DrawCompleteTicks, long FrameSentTicks, int PendingFramesAtSend,
        LiveReloadRecord? FirstNewPresent, long FirstNewPresentStartTicks, Task<LivePresentationReply>? ReplyRead)
    {
        internal long EnqueuedTicks { get; init; }
        internal long RenderStartedTicks { get; init; }
        internal RenderGpuTemporalObservation? Temporal { get; init; }
        internal RenderFrameExecutionObservation? Execution{get;init;}
        internal RenderFramePublicationObservation? Publication{get;init;}
        internal LiveHostFrameWork? HostWork{get;init;}
        internal long FrameSendStartedTicks{get;init;}
        internal long MainAdoptStartedTicks{get;init;}
        internal long MainAdoptedTicks{get;init;}
        internal LiveSessionCapture? SessionCapture{get;init;}
        internal string? SessionGenerationFailure{get;init;}
    }
    private static void Save(string output, LiveShowcaseReport report)
    {
        _ = LiveReportPublication.Publish(Path.Combine(output, "live.json"),
            JsonSerializer.Serialize(report, LiveJson.Default.LiveShowcaseReport) + "\n");
    }
}

internal sealed record LiveSources(string Type, string[] Files);
internal sealed record LiveCompileObservation(bool Succeeded, long CandidateRevision, string SourceSha256,
    double CompileMilliseconds, double InstantiationMilliseconds, bool EmitReused, RenderLiveDiagnostic[] Diagnostics)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RenderLiveModuleLoadTiming? ModuleLoadTiming { get; init; }
}
internal sealed class LiveReloadRecord
{
    [JsonIgnore] public RenderAuthoredShaderInspection[] ShaderInspections { get; set; } = [];
    [JsonIgnore] public RenderingAuthoringDiagnostic[] AuthoringDiagnostics { get; set; } = [];
    public string ChangeKind { get; set; } = "full-candidate";
    public bool RendererReused { get; set; }
    public string GpuValidationMode { get; set; } = "full-output-domain";
    public string PreparationMode { get; set; } = "main-synchronous";
    public string? PreparationReason { get; set; }
    public int PreparationThreadId { get; set; }
    public long OldPlayFramesDuringPreparation { get; set; }
    public double MainSwitchMilliseconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LiveMainSwitchTiming? MainSwitchTiming { get; set; }
    public double DeclarationPreparationMilliseconds { get; set; }
    public double DeclarationClassificationWarmupMilliseconds { get; set; }
    public double PreparedExternalValidationMilliseconds { get; set; }
    public double IncrementalPreflightMilliseconds { get; set; }
    public int IncrementalDrainCount { get; set; }
    public long Revision { get; set; }
    public bool Applied { get; set; }
    public string SourceSha256 { get; set; } = "";
    public bool EmitReused { get; set; }
    public double CompileMilliseconds { get; set; }
    public double InstantiationMilliseconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RenderLiveModuleLoadTiming? ModuleLoadTiming { get; set; }
    public double AuthoringMilliseconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RenderAuthoringCpuTiming? AuthoringCpuTiming { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShaderCookCpuObservation? CookCpuBegin { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShaderCookCpuObservation? CookCpuAfterBuild { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShaderCookCpuObservation? CookCpuReady { get; set; }
    public double RendererMilliseconds { get; set; }
    public RendererInitializationTiming[] RendererInitializationTimings { get; set; } = [];
    public DriverPipelineCacheObservation? DriverPipelineCache { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ColorShaderReplacementResult? ColorShaderReplacement { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ColorShaderReplacementReason { get; set; }
    public double GpuValidationMilliseconds { get; set; }
    public double FiniteReferenceMilliseconds { get; set; }
    public bool FiniteReferenceMatched { get; set; }
    public long FiniteReadbackBytes { get; set; }
    public double TotalMilliseconds { get; set; }
    public double FirstNewPresentMilliseconds { get; set; }
    public int CookCount { get; set; }
    public int CompilerStarts { get; set; }
    public int PersistentCacheHits { get; set; }
    public int MemoryCacheHits { get; set; }
    public string[] PassIds { get; set; } = [];
    public int HistoryCount { get; set; }
    public string? OwnedPipelinePath { get; set; }
    public int OwnedPipelineBytes { get; set; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DevelopmentDeferredPipelineCapacity? OwnedPipelineCapacity { get; set; }
    public int OwnedRenderWidth { get; set; }
    public int OwnedRenderHeight { get; set; }
    public long[] InitialHistoryGenerations { get; set; } = [];
    public RenderLiveDiagnostic[] Diagnostics { get; set; } = [];
    public string? Failure { get; set; }
    public ForwardNativeResources? RejectedTeardown { get; set; }
    [JsonIgnore] public WeakReference? ContextToAudit { get; set; }
}
internal sealed class LiveShowcaseReport
{
    [JsonIgnore] public LiveComponentInspector? ComponentInspector { get; set; }
    [JsonIgnore] public string? ComponentInspectorPendingText { get; set; }
    [JsonIgnore] public bool ComponentInspectorShowPending { get; set; }
    [JsonIgnore] public LiveSessionUi? SessionUi { get; set; }
    [JsonIgnore] public bool SessionUiNeedsRefresh { get; set; }
    [JsonIgnore] public float SessionUiClock { get; set; }
    [JsonIgnore] public bool SessionUiPaused { get; set; }
    [JsonIgnore] public bool SessionUiBusy { get; set; }
    [JsonIgnore] public long SessionUiNow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ShowcaseSessionUiTestObservation>? SessionUiTestResults { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? ComponentInspectionRevision { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ComponentInspectionFailure { get; set; }
    public long SessionCaptures { get; set; }
    public bool FreeCameraEnabled { get; set; }
    public bool CameraDependentModule { get; set; }
    public long FreeCameraInputChangedFrames { get; set; }
    public long FreeCameraInputPackets { get; set; }
    public long[] FreeCameraMouseCounts { get; set; } = [0, 0];
    public string ReloadPreparationMode { get; set; } = "main-synchronous";
    public LiveReloadPreparationObservation? ReloadPreparationAfterClose { get; set; }
    public List<PreparedRendererSetObservation> ReloadGpuPreparations { get; set; } = [];
    public int FrameTimingCapacity{get;set;}
    public long FrameTimingDroppedFrames{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public LiveGcSnapshot? GcStart{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public LiveGcSnapshot? GcEnd{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderGpuInFlightObservation? GpuInFlight{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderGpuTemporalObservation? GpuTemporal{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderCpuJobObservation? CpuJobs{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderOwnedMeshCopyObservation? OwnedMeshCopies{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderOwnedMeshCopyObservation? OwnedMeshCopiesAfterClose{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderGpuUploadObservation? GpuUploads{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderGpuUploadObservation? GpuUploadsAfterClose{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderUniformPreparationObservation? UniformPreparation{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderUniformPreparationObservation? UniformPreparationAfterClose{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderMaterialHashObservation? MaterialHashes{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public RenderMaterialHashObservation? MaterialHashesAfterClose{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public LiveSourceMonitorObservation? SourceMonitor{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public LiveSourceMonitorObservation? SourceMonitorAfterClose{get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public LiveCompletionWaitObservation? CompletionWait{get;set;}
    public string[] ShaderValueUpdateModes{get;set;}=[];
    public string FrameCompletionMode{get;set;}="inline";
    public string Status { get; set; } = "preparing";
    public int ProducerPid { get; set; }
    public int ConsumerPid { get; set; }
    public string[] SourcePaths { get; set; } = [];
    public long Revision { get; set; }
    public long Frames { get; set; }
    public long CompletedGpuFrames { get; set; }
    public int MainThreadId { get; set; }
    public RenderThreadHostObservation? RenderThread { get; set; }
    public double FirstPresentMilliseconds { get; set; }
    public string PresentationSchedulingMode { get; set; } = "synchronous";
    public bool ContinueUnfocused { get; set; }
    public long PausedClockFrames { get; set; }
    public long FocusLossCount { get; set; }
    public int MaximumPendingFrames { get; set; } = 1;
    public int PeakPendingFrames { get; set; }
    public bool GpuProfilingEnabled { get; set; }
    public string DeferredFrameSubmissionMode { get; set; } = "unknown";
    public long CameraChangedFrames { get; set; }
    public long ParameterUpdates { get; set; }
    public long[] FinalHistoryGenerations { get; set; } = [];
    public long[] FinalHistoryFrames { get; set; } = [];
    public float? AnimationStepSeconds { get; set; }
    public int CaptureEveryFrames { get; set; }
    public LiveCameraPose? InitialCameraPose { get; set; }
    public LiveCameraPose? LastCapturedCameraPose { get; set; }
    public string FrameTimingContract { get; set; } = "EnqueuedTicks is accepted engine packet submission. Execution holds owner asset/preparation/native Submit/Fence-observation/commit phases. Publication separates notification start, admission release and public Task publication start; publication start precedes TrySetResult rather than certifying its return. MainAdoptStartedTicks/MainAdoptedTicks bracket the caller's completion wait. HostWork separates input, watcher, ready-presentation pump and capacity wait. FrameSendStartedTicks/FrameSentTicks bracket pipe Write/Flush; ReplyLineReadCompleteTicks/PresentReplyReadCompleteTicks bracket decode; AcknowledgementRequestedTicks/PresentAckTicks bracket exact owner release. Consumer holds same-sequence process-local phases and native Present observations. Phases overlap across frames, native pending time includes host completion observation, and physical scanout is unavailable. No cross-process absolute timestamp subtraction. FrameTimingCapacity is explicit and bounded to 16384; discarded observations are reported.";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? FrameTimingFrequency { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<LiveFrameTiming>? FrameTimings { get; set; }
    public ShowcaseWindowInfo? Window { get; set; }
    public SharedGpuPresentObservation? Present { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RequestedPresentMode { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RequestedFrameCap { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameCapRate { get; set; }
    public string? CapturePath { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LiveTensorCapture[]? TensorCaptures { get; set; }
    public long CaptureRevision { get; set; }
    public int CompilerVerifications { get; set; }
    public List<LiveReloadRecord> Reloads { get; set; } = [];
    public ForwardNativeResources? DiscoveryTeardown { get; set; }
    public List<ForwardNativeResources> ProducerTeardowns { get; set; } = [];
    public List<SharedGpuProducerObservation> SharingTeardowns { get; set; } = [];
    public SharedGpuResources? ConsumerTeardown { get; set; }
    public bool ConsumerExitConfirmed { get; set; }
    public bool ProducerRecoverySkipped { get; set; }
    public ForwardNativeResources? UnrecoveredProducerResources { get; set; }
    public SharedGpuProducerObservation? UnrecoveredSharing { get; set; }
    public List<ForwardNativeResources> UnrecoveredCandidateResources { get; set; } = [];
    public List<SharedGpuProducerObservation> UnrecoveredCandidateSharing { get; set; } = [];
    public int RetiredContexts { get; set; }
    public int LiveRetiredContexts { get; set; }
    public string? Failure { get; set; }
    public string? CleanupFailure { get; set; }
}
// Opt-in bounded scalar observation. Both read completion and Ack processing are host timestamps,
// not consumer reply generation or physical monitor scanout. No per-frame file writes/readback.
internal sealed record LiveCameraPose(float[] Eye,float[] ViewProjection,bool Orthographic);
internal readonly record struct LiveFrameTiming(long Sequence, long LoopStartTicks, long InputReadyTicks,
    long DrawCompleteTicks, long PresentAckTicks, bool Capture, long Revision)
{
    public long FrameSentTicks { get; init; }
    public long PresentReplyReadCompleteTicks { get; init; }
    public int PendingFramesAtSend { get; init; }
    public Guid ConnectionId { get; init; }
    public long EnqueuedTicks { get; init; }
    public long RenderStartedTicks { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public RenderGpuTemporalObservation? Temporal { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public RenderFrameExecutionObservation? Execution{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public RenderFramePublicationObservation? Publication{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public LiveHostFrameWork? HostWork{get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ShowcaseConsumerFrameTiming? Consumer{get;init;}
    public long FrameSendStartedTicks{get;init;}
    public long MainAdoptStartedTicks{get;init;}
    public long MainAdoptedTicks{get;init;}
    public long ReplyLineReadCompleteTicks{get;init;}
    public long ReplyProcessingStartedTicks{get;init;}
    public long AcknowledgementRequestedTicks{get;init;}
}
internal sealed record LiveHostFrameWork(long InputBuildStartedTicks,long SubmitStartedTicks,long SubmitReturnedTicks,
    long ReadyPresentationPumpTicks,long CapacityBackpressureTicks,long WatcherTicks,int Gen0Collections,int Gen1Collections,int Gen2Collections);
internal sealed record LiveGcSnapshot(long Ticks,long TotalAllocatedBytes,int Gen0,int Gen1,int Gen2)
{
    internal static LiveGcSnapshot Capture()=>new(Stopwatch.GetTimestamp(),GC.GetTotalAllocatedBytes(false),GC.CollectionCount(0),GC.CollectionCount(1),GC.CollectionCount(2));
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(LiveShowcaseReport))]
[JsonSerializable(typeof(LiveSources))]
[JsonSerializable(typeof(LiveCompileObservation))]
[JsonSerializable(typeof(LiveCompilerCheckReport))]
[JsonSerializable(typeof(LiveSourceMonitorCheckReport))]
[JsonSerializable(typeof(LiveCompletionWaitCheckReport))]
[JsonSerializable(typeof(RendererInitializationTiming[]))]
[JsonSerializable(typeof(DriverPipelineCacheObservation))]
internal sealed partial class LiveJson : JsonSerializerContext;
