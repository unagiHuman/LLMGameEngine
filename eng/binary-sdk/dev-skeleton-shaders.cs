// Development host only. Author modules are kept outside the logic assembly.
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

internal sealed class DevelopmentSkeletonShaders : IDisposable
{
    private readonly string materialFile, postFile, shaders, validator;
    private readonly string diagnosticReceipt;
    private readonly DevelopmentAuthorAllocations? authorAllocations;
    private readonly ForwardShaderPaths original;
    private readonly bool supportsNamedMaterials;
    private readonly ShaderDevelopmentReload material, post;
    private RenderPipelineSettings settings = new(1920, 1080, 1920, 1080);
    private readonly float renderScale;
    private ForwardShaderPaths paths;
    private Task<ShaderDevelopmentResult>? materialRequest, postRequest;
    private ShaderDevelopmentResult? materialPrepared, postPrepared;
    // The accepted post whose screen-data and budget a material request started beside the post request assumes.
    private ShaderDevelopmentResult? materialAssumedPost;
    private BackgroundMaterialShaderCandidate? materialCandidate;
    private BackgroundColorShaderCandidate? colorCandidate;
    private string? materialHash, postHash;
    private readonly string? threeSceneFile;
    private string passId;
    private ShaderDevelopmentResult acceptedMaterial, acceptedPost;
    private AuthorShaderComposition composition;
    private bool profileInitialization, screenDataRecook;
    private string? pipelineCache;
    private DevelopmentUpdateTiming? timing;
    private DevelopmentThreeDeclaration? declaration;
    private Task<ShaderDevelopmentResult>? previewTask;
    private ShaderDevelopmentResult? preview;
    public bool PreviewReady => previewTask is not { IsCompleted: false };
    public void AcceptFullRenderer() => preview = null; // retired renderer owns the preview handles
    public string? PreviewDifference { get; private set; }

    public void PrepareSwap(Dictionary<string, string> previous, Dictionary<string, string> next)
    {
        PreviewDifference = null;
        try { previewTask = material.TrySwapThreeAsync(acceptedMaterial, acceptedPost, previous, next); }
        catch (Exception) { previewTask = null; } // The combined transaction owns diagnostics.
    }

    public bool InstallSwap(string request, ForwardWindowPresenter presenter, ForwardRenderer renderer)
    {
        if (previewTask is not { } task) return false;
        previewTask = null;
        try
        {
            var candidate = task.GetAwaiter().GetResult();
            var hashes = request.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            using var companion = OpenThreeScene();
            using var materialSource = OpenSource(materialFile, hashes[1], companion);
            using var postSource = OpenSource(postFile, hashes[2], companion);
            presenter.DrainForDevelopmentChange();
            renderer.BeginDevelopmentShaderSwap(acceptedMaterial.SkeletonMaterials!, candidate.SkeletonMaterials!, candidate.PreviewFragments!);
            preview = candidate;
            return true;
        }
        catch (Exception error)
        {
            Console.WriteLine("GAME_DEV_SHADER_SWAP_FALLBACK " + error.GetBaseException().Message.Split('\n')[0]);
            return false;
        }
    }

    public void EndSwap(ForwardWindowPresenter presenter, ForwardRenderer renderer)
    {
        if (preview is null) return;
        presenter.DrainForDevelopmentChange();
        renderer.EndDevelopmentShaderSwap();
        preview = null;
    }

    private string? ComparePreview(ShaderDevelopmentResult nextMaterial, ShaderDevelopmentResult nextPost)
    {
        if (preview?.SkeletonMaterials is not { } expected || nextMaterial.SkeletonMaterials is not { } actual ||
            expected.Count != actual.Count) return "material-count";
        foreach (var (left, right) in expected.Zip(actual))
        {
            if (left.Id != right.Id) return "material-order";
            if (preview.PreviewFragments!.TryGetValue(left.Id, out var hdr)
                ? !hdr.Matches(right.Package)
                : left.Package.Manifest.CacheKey != right.Package.Manifest.CacheKey) return left.Id;
        }
        if (acceptedPost.Color?.Manifest.CacheKey != nextPost.Color?.Manifest.CacheKey) return "post";
        if (acceptedPost.SkeletonTargets?.Composition?.Identity != nextPost.SkeletonTargets?.Composition?.Identity) return "targets";
        return null;
    }
    // The session client times out an update only when this count stops changing.
    private readonly string progressFile;
    private System.Threading.Timer? progressTimer;
    private long progressWritten = -1;
    // Install stages completed on the window thread after Cook (composition, renderer, binding, first frame).
    private long installSteps;
    public AuthorShaderComposition Composition => composition;
    public Engine.Three.ThreeAssetSnapshot? ThreeAssets => acceptedPost.ThreeAssets;

    private static readonly System.Text.Json.JsonSerializerOptions GlslControlJsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
    };

    public string GlslControlJson() => System.Text.Json.JsonSerializer.Serialize(new
    {
        material = acceptedMaterial.GlslControl,
        post = acceptedPost.GlslControl
    }, GlslControlJsonOptions);

    public DevelopmentSkeletonShaders(string game, string sdk, string work, ForwardShaderPaths original, bool supportsNamedMaterials = false, float renderScale = 1f)
    {
        DevelopmentStartupTiming.Mark("shader-modules-entry");
        materialFile = Path.Combine(game, "AuthorShaders", "MaterialModule.cs.txt");
        threeSceneFile = ThreeShaderSources.Companion(materialFile);
        postFile = Path.Combine(game, "AuthorShaders", "PostModule.cs.txt");
        diagnosticReceipt = Path.Combine(work, "material-nonfinite.json");
        progressFile = Path.Combine(work, "update-progress.txt");
        string root = Path.Combine(sdk, "tools", "surface-cook", "root");
        // Use the product's verified Slang executable and optimization options.
        // The low-optimization resident worker remains available to other authoring tools.
        shaders = Path.Combine(sdk, "shaders");
        this.original = original with { DefaultFxaaCompute = null };
        this.supportsNamedMaterials = supportsNamedMaterials;
        this.renderScale = renderScale;
        validator = Path.Combine(shaders, "finite-validation.comp.spv");
        // Persistent packages are checked against the current authoring declarations.
        string cache = Environment.GetEnvironmentVariable("SKELETON_DEV_SHADER_CACHE") ?? work;
        material = new(materialFile, "MaterialModule", root, Path.Combine(work, "material-cook"), Path.Combine(cache, "material-cache"), ShaderDevelopmentKind.Material,
            residentWorkerPath: null, profile: ShaderCookProfile.ProductParityIteration, threeSceneFile: threeSceneFile);
        post = new(postFile, "PostModule", root, Path.Combine(work, "post-cook"), Path.Combine(cache, "post-cache"), ShaderDevelopmentKind.Color,
            residentWorkerPath: null, profile: ShaderCookProfile.ProductParityIteration, threeSceneFile: threeSceneFile);
        try
        {
            StartProgress();
            material.Ready.GetAwaiter().GetResult(); post.Ready.GetAwaiter().GetResult();
            var initialPost = post.RequestAsync(postFile).GetAwaiter().GetResult();
            ReportStartupTiming("PostModule", initialPost.Timing);
            if (!initialPost.Prepared || initialPost.Color is null) throw new ShaderDevelopmentRejectedException(Failure(initialPost));
            var initialMaterial = RequestMaterial(initialPost).GetAwaiter().GetResult();
            ReportStartupTiming("MaterialModule", initialMaterial.Timing);
            if (!initialMaterial.Prepared || initialMaterial.Material is null && initialMaterial.SkeletonMaterials is null)
                throw new ShaderDevelopmentRejectedException(Failure(initialMaterial));
            if (!initialPost.MatchesThreeAddonInputs(initialMaterial))
                throw new ShaderDevelopmentRejectedException(new("THREE_ASSET_SOURCE_CHANGED", "Error",
                    "glTF or HDR input changed during Cook; retry with stable files.", threeSceneFile, 0, 0));
            acceptedMaterial = initialMaterial;
            acceptedPost = initialPost;
            try { composition = CreateComposition(initialMaterial, initialPost); }
            catch (RenderContractException error) { throw new ShaderDevelopmentRejectedException(ContractFailure(error, materialFile)); }
            if (initialPost.ThreeAddonInputs is { } inputs)
            {
                using var receipt = File.Create(Path.Combine(work, "three-addon-inputs.json"));
                using var writer = new System.Text.Json.Utf8JsonWriter(receipt);
                writer.WriteStartObject();
                foreach (var (file, sha256) in inputs) writer.WriteString(file, sha256);
                writer.WriteEndObject();
            }
            passId = composition.PostPassId;
            paths = composition.Forward;
            StopProgress();
            DevelopmentStartupTiming.Mark("shader-modules-ready");
            if (threeSceneFile is not null) authorAllocations = new(work);
        }
        catch { Dispose(); throw; }
    }

    private static void ReportStartupTiming(string module, ShaderDevelopmentTiming timing)
    {
        if (Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1")
        {
            Console.WriteLine($"GAME_DEV_STARTUP_SHADER {module} {timing}");
            if (timing.CookStagesMilliseconds is { } stages)
                foreach (var (stage, milliseconds) in stages)
                    Console.WriteLine(FormattableString.Invariant($"GAME_DEV_STARTUP_COOK_STAGE {module} {stage} {milliseconds:F3}ms"));
        }
        if (timing.DiskDiagnostic is { } diagnostic)
            Console.WriteLine($"GAME_DEV_STARTUP_CACHE {module} rejected={timing.DiskRejected} writeFailures={timing.DiskWriteFailures} {diagnostic}");
    }

    private static RenderLiveDiagnostic Failure(ShaderDevelopmentResult result) =>
        result.Diagnostics.FirstOrDefault(d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase))
        ?? new(result.Code ?? "SHADER_DEV_PREPARE_FAILED", "Error", "Shader preparation failed.", result.File, 0, 0);

    private static RenderLiveDiagnostic ContractFailure(RenderContractException error, string file) =>
        new(error.Code, "Error", error.Message, error.ShaderSource?.File ?? file,
            error.ShaderSource?.Line ?? 0, error.ShaderSource?.Column ?? 0) { Hint = error.Hint };

    public static string FormatDiagnostic(RenderLiveDiagnostic diagnostic) =>
        $"{diagnostic.Code} {diagnostic.File}:{diagnostic.Line}:{diagnostic.Column}: {diagnostic.Message}"
        + (diagnostic.Hint is { } hint ? $" Hint: {hint}" : "");

    public static void WriteDiagnostic(System.Text.Json.Utf8JsonWriter writer, RenderLiveDiagnostic diagnostic)
    {
        writer.WriteStartObject();
        writer.WriteString("code", diagnostic.Code); writer.WriteString("severity", diagnostic.Severity);
        writer.WriteString("message", diagnostic.Message); writer.WriteString("file", diagnostic.File);
        writer.WriteNumber("line", diagnostic.Line); writer.WriteNumber("column", diagnostic.Column);
        writer.WriteString("hint", diagnostic.Hint);
        writer.WriteEndObject();
    }

    private Task<ShaderDevelopmentResult> RequestMaterial(ShaderDevelopmentResult nextPost) =>
        declaration is null
            ? material.RequestSkeletonMaterialAsync(materialFile, nextPost.RequiresSkeletonScreenData, nextPost.SkeletonDeviceBudget)
            : material.RequestThreeAsync(materialFile, declaration, nextPost);

    private AuthorShaderComposition CreateComposition(ShaderDevelopmentResult nextMaterial, ShaderDevelopmentResult nextPost,
        MaterialProgramLibrary? unchangedLibrary = null)
    {
        var forward = nextPost.SkeletonDeferredDefault is { } deferredDefault
            ? original with { MaterialPackage = deferredDefault } : original;
        if (nextMaterial.SkeletonMaterials is { } programs)
        {
            if (!supportsNamedMaterials)
                throw new RenderContractException("SKELETON_MATERIAL_HOST_REQUIRED", "Regenerate the skeleton host for named material programs.");
            var postProgram = nextPost.Color!;
            var namedPlan = nextPost.SkeletonTargets ?? AuthorShaderComposition.BuildPlan(postProgram, null, null);
            var budget = namedPlan.ResourceProfile == RenderResourceProfile.DeviceBudget ? namedPlan.BudgetPolicy : null;
            if (unchangedLibrary is not null && Equals(unchangedLibrary.DeviceBudget, budget))
                return AuthorShaderComposition.RestoreNamedMaterials(shaders, forward, postProgram, namedPlan, unchangedLibrary);
            return AuthorShaderComposition.CreateCooked(shaders, forward, null, postProgram,
                namedPlan, programs);
        }
        return nextPost.SkeletonTargets is { } plan
            ? AuthorShaderComposition.CreateCooked(shaders, forward, nextMaterial.Material!, nextPost.Color!, plan)
            : AuthorShaderComposition.Create(shaders, original, nextMaterial.Material!, nextPost.Color!);
    }

    public ForwardRenderer CreateRenderer(bool timing, string? cache)
    {
        profileInitialization = timing;
        pipelineCache = cache;
        var renderer = CreateRenderer(composition);
        if (timing)
        {
            var observation = renderer.DriverPipelineCacheObservation();
            Console.WriteLine($"GAME_DEV_STARTUP_PIPELINE_CACHE loadedBytes={observation.LoadedBytes} savedBytes={observation.SavedBytes} rejected={observation.Rejected} diagnostic={observation.Diagnostic}");
        }
        return renderer;
    }

    internal void AcceptResolution(ForwardRenderer renderer)
    {
        var extent = renderer.QueryExtentLimits();
        settings = settings with
        {
            RenderWidth = extent.RenderWidth, RenderHeight = extent.RenderHeight,
            OutputWidth = extent.OutputWidth, OutputHeight = extent.OutputHeight
        };
    }

    private ForwardRenderer CreateRenderer(AuthorShaderComposition candidate, Action<string>? rejectDiagnosticFailure = null,
        ForwardRenderer? previous = null)
    {
        int width = settings.OutputWidth, height = settings.OutputHeight;
        bool profile = profileInitialization || timing is not null;
        var renderer = previous is null
            ? candidate.CreateRenderer(width, height, renderScale, presentation: true, development: true,
                profileInitialization: profile, pipelineCacheDirectory: pipelineCache)
            : candidate.CreateDevelopmentCandidate(previous, width, height, renderScale, profile, pipelineCache);
        if (renderer.DevelopmentNonfiniteMarkers)
            renderer.DevelopmentMaterialNonfinite = (owner, input, fault) =>
            {
                string? failure = RecheckMaterial(candidate.Forward, owner, input, fault);
                if (failure is not null) rejectDiagnosticFailure?.Invoke(failure);
            };
        return renderer;
    }

    private string? RecheckMaterial(ForwardShaderPaths paths, ForwardRenderer owner, ForwardFrameInput input,
        DevelopmentMaterialFault original)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        DevelopmentMaterialFault? site = null;
        string? failure = null;
        int captures = 0;
        var expanded = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            string? function = null;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            do
            {
                var diagnostic = material.RequestMaterialDiagnosticAsync(original.Package, original.Stage, function, deadline.Token)
                    .GetAwaiter().GetResult();
                site = owner.CaptureDevelopmentMaterialFault(paths, input, original, diagnostic);
                captures++;
                if (site?.NodeId is null || site.Source is null)
                    throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_NO_SITE");
                function = site.CalledFunction;
                if (function is not null && !expanded.Add(function))
                    throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_NO_EXPRESSION");
            } while (function is not null);
        }
        catch (Exception error)
        {
            failure = error.Message;
        }
        clock.Stop();
        string location = site?.Source is { } source ? $"{source.File}:{source.Line}:{source.Column}" : "";
        string hint = failure is null
            ? $"First non-finite node {site!.NodeId} ({site.Operation}) at {location}."
            : $"Material re-check failed ({failure}). Inspect the domain of pow, sqrt, log, normalization and division.";
        var view = input.Scene.Camera;
        var receipt = new
        {
            program = original.ProgramId ?? original.Package.Fragment.EntryPoint,
            stage = original.Stage.ToString(), tick = input.Binding.Tick,
            view = new { eye = new[] { view.Eye.X, view.Eye.Y, view.Eye.Z },
                direction = new[] { view.ViewDirection.X, view.ViewDirection.Y, view.ViewDirection.Z } },
            x = site?.X ?? original.X, y = site?.Y ?? original.Y,
            nodeId = failure is null ? site?.NodeId : null,
            operation = failure is null ? site?.Operation : null,
            file = failure is null ? site?.Source?.File : null,
            line = failure is null ? site?.Source?.Line : null,
            column = failure is null ? site?.Source?.Column : null,
            expandedFunctions = expanded.ToArray(), captures, elapsedMs = clock.Elapsed.TotalMilliseconds, failure, hint
        };
        try
        {
            var options = new System.Text.Json.JsonSerializerOptions
            {
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
            };
            File.WriteAllText(diagnosticReceipt + ".tmp", System.Text.Json.JsonSerializer.Serialize(receipt, options));
            File.Move(diagnosticReceipt + ".tmp", diagnosticReceipt, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            failure ??= "SHADER_DEV_MATERIAL_DIAGNOSTIC_RECEIPT: " + error.Message;
            Console.Error.WriteLine(failure);
        }
        Console.WriteLine($"Hint: {hint} Re-check took {clock.Elapsed.TotalMilliseconds:F1} ms.");
        return failure;
    }

    public void ValidateFrame(ForwardRenderer renderer) => composition.ValidateFrame(renderer);
    public void UpdateFrame(ForwardRenderer renderer, long tick) => composition.UpdateFrame(renderer, tick);
    public void ValidateInitial(ForwardRenderer renderer)
    {
        composition.ValidateInitial(renderer);
    }

    public void Begin(string kind, string hash, DevelopmentUpdateTiming? timing = null,
        DevelopmentThreeDeclaration? combinedDeclaration = null)
    {
        if (materialRequest is not null || postRequest is not null || materialCandidate is not null || colorCandidate is not null) throw new InvalidOperationException("SHADER_DEV_BUSY");
        this.timing = timing;
        declaration = kind == "both" && threeSceneFile is not null && acceptedPost.ThreeAssets is null &&
            acceptedPost.ThreeImageInputs?.Count == 0 ? combinedDeclaration : null;
        var hashes = hash.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (kind == "material" || kind == "both")
        {
            materialHash = hashes[0];
            if (kind == "material") materialRequest = RequestMaterial(acceptedPost);
        }
        if (kind == "post" || kind == "both")
        {
            postHash = hashes[kind == "both" ? 1 : 0];
            postRequest = declaration is null ? post.RequestSkeletonPostAsync(postFile, acceptedPost.SkeletonTargets)
                : post.RequestThreeAsync(postFile, declaration, acceptedPost);
            // A shared Three declaration lets the material module compile while the post module prepares.
            // It assumes the accepted post's screen data and budget; Poll prepares again if the new post differs.
            if (kind == "both" && declaration is not null)
            {
                materialAssumedPost = acceptedPost;
                materialRequest = RequestMaterial(acceptedPost);
            }
        }
        if (kind is not ("material" or "post" or "both")) throw new InvalidOperationException("SHADER_DEV_KIND");
        StartProgress();
    }

    private void StartProgress()
    {
        StopProgress();
        WriteProgress();
        progressTimer = new System.Threading.Timer(_ => WriteProgress(), null, 1000, 1000);
    }
    private void StopProgress() { progressTimer?.Dispose(); progressTimer = null; }
    private void InstallStep() => Interlocked.Increment(ref installSteps);
    private void WriteProgress()
    {
        long value = material.WorkProgress + post.WorkProgress + Volatile.Read(ref installSteps);
        if (Interlocked.Exchange(ref progressWritten, value) == value) return;
        try
        {
            string temporary = progressFile + ".tmp";
            File.WriteAllText(temporary, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(temporary, progressFile, true);
        }
        catch (IOException) { Interlocked.Exchange(ref progressWritten, -1); }
        catch (UnauthorizedAccessException) { Interlocked.Exchange(ref progressWritten, -1); }
    }

    // Sample once before building the frame. A completion during recording waits until
    // the next iteration, so installation always gets a completed frame and its overlay.
    public bool ReadyToPoll => materialRequest is not { IsCompleted: false } && postRequest is not { IsCompleted: false };

    // Called on the renderer owner each frame. Nothing is installed before the candidate is validated.
    public (bool Applied, bool Fallback, string Reason, RenderLiveDiagnostic? Diagnostic)? Poll(ForwardRenderer renderer, RenderSceneFrame scene,
        ForwardWindowPresenter? presenter = null, Action<ForwardRenderer, AuthorShaderComposition>? adopt = null, UiLayer? overlay = null,
        Func<bool, RenderSceneFrame>? sceneInOrder = null,
        Func<ForwardRenderer, AuthorShaderComposition, RenderSceneFrame>? bindCombined = null,
        Action? validateCombined = null, string? logicRejection = null)
    {
        bool adoptedComposition = false;
        try
        {
            if (materialRequest is not null || postRequest is not null)
            {
                if (!ReadyToPoll) return null;
                if (materialRequest is not null)
                {
                    materialPrepared = materialRequest.GetAwaiter().GetResult();
                    if (timing is not null)
                    {
                        var prepared = timing.Material = materialPrepared.Timing;
                        timing.Record("materialPreparation", prepared.StartedTimestamp, prepared.FinishedTimestamp);
                    }
                }
                if (postRequest is not null)
                {
                    postPrepared = postRequest.GetAwaiter().GetResult();
                    if (timing is not null)
                    {
                        var prepared = timing.Post = postPrepared.Timing;
                        timing.Record("postPreparation", prepared.StartedTimestamp, prepared.FinishedTimestamp);
                    }
                }
                materialRequest = null; postRequest = null;
                InstallStep();
                if (materialAssumedPost is { } assumed)
                {
                    materialAssumedPost = null;
                    // Keep the early material only when the new post asks for the same inputs. A failed
                    // post is reported as before, when the material waited for it.
                    if (postPrepared is not { Prepared: true } ||
                        postPrepared.RequiresSkeletonScreenData != assumed.RequiresSkeletonScreenData ||
                        !Equals(postPrepared.SkeletonDeviceBudget, assumed.SkeletonDeviceBudget))
                        materialPrepared = null;
                }
                if (logicRejection is not null)
                {
                    var failed = materialPrepared is { Prepared: false } ? materialPrepared :
                        postPrepared is { Prepared: false } ? postPrepared : null;
                    if (failed is null) return Finish(false, false, logicRejection);
                    var diagnostic = Failure(failed);
                    return Finish(false, false, logicRejection + " | Shader: " + FormatDiagnostic(diagnostic), diagnostic);
                }
                if (materialPrepared is { Prepared: false }) return Reject(Failure(materialPrepared));
                if (postPrepared is { Prepared: false }) return Reject(Failure(postPrepared));
                if (materialHash is not null && materialPrepared is null && postPrepared is not null)
                {
                    materialRequest = RequestMaterial(postPrepared);
                    return null;
                }
                if (screenDataRecook && materialPrepared!.SourceSha256 != acceptedMaterial.SourceSha256)
                    return Finish(false, false, "SHADER_DEV_SOURCE_CHANGED");
                VerifyPreparedSource(materialPrepared, materialHash);
                VerifyPreparedSource(postPrepared, postHash);
                var nextMaterial = materialPrepared ?? acceptedMaterial;
                var nextPost = postPrepared ?? acceptedPost;
                if (preview is not null) PreviewDifference = ComparePreview(nextMaterial, nextPost);
                if (!nextPost.MatchesThreeAddonInputs(nextMaterial))
                    return Reject(new("THREE_ASSET_SOURCE_CHANGED", "Error",
                        "glTF or HDR input changed during Cook; retry with stable files.", threeSceneFile, 0, 0));
                if (!SameThreeAssets(nextPost, acceptedPost))
                    return Finish(false, true, "GAME_DEV_THREE_ASSET_TIER3: the scene uses a different glTF/HDR asset or content.");
                // The live scene still uses the accepted decoded assets. Drop the
                // equivalent candidate copy after comparing the input hashes.
                if (!ReferenceEquals(nextPost.ThreeAssets, acceptedPost.ThreeAssets))
                    nextPost = nextPost with { ThreeAssets = acceptedPost.ThreeAssets };
                if (nextPost.RequiresSkeletonScreenData && nextMaterial.Material is { HasScreenData: false })
                {
                    if (materialHash is null)
                    {
                        // The session checks raw bytes at install. The compiler digest also
                        // covers file identity and guards against silently applying a material edit.
                        using var source = File.OpenRead(materialFile);
                        using var companion = OpenThreeScene();
                        materialHash = HashSource(source, companion);
                        screenDataRecook = true;
                    }
                    materialRequest = RequestMaterial(nextPost);
                    return null;
                }
                if (bindCombined is not null || renderer.DevelopmentNonfiniteMarkers || renderScale != 1 || acceptedPost.SkeletonTargets is not null || nextPost.SkeletonTargets is not null || paths.MaterialPrograms is not null
                    || nextMaterial.SkeletonMaterials is not null || nextMaterial.Material is { } package && AuthorShaderComposition.UsesNamedMaterial(package))
                {
                    if (presenter is null || adopt is null)
                        return Finish(false, false, "SKELETON_TARGET_HOST_REQUIRED: regenerate the skeleton host for target declaration reload.");
                    long checkStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    using var companionLock = materialHash is null && postHash is null ? null : OpenThreeScene();
                    using var materialSourceLock = OpenSource(materialFile, materialHash, companionLock);
                    using var postSourceLock = OpenSource(postFile, postHash, companionLock);
                    var next = CreateComposition(nextMaterial, nextPost,
                        ReferenceEquals(nextMaterial, acceptedMaterial) ? paths.MaterialPrograms : null);
                    timing?.Record("compositionCheck", checkStart);
                    InstallStep();
                    if (bindCombined is null && renderScale == 1 && materialPrepared is null && postPrepared is not null &&
                        ReferenceEquals(next.Forward.MaterialPrograms, paths.MaterialPrograms) &&
                        ReferenceEquals(next.Forward.MaterialPackage, paths.MaterialPackage) &&
                        TryReplaceTone(renderer, next))
                    {
                        adoptedComposition = true;
                        composition = next;
                        paths = next.Forward;
                        passId = next.PostPassId;
                        acceptedPost = nextPost;
                        adopt(renderer, next);
                        return Finish(true, false, "SHADER_DEV_APPLIED");
                    }
                    string? diagnosticFailure = null;
                    long rendererStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    presenter.EndPresent();
                    var candidateRenderer = CreateRenderer(next, failure => diagnosticFailure = failure, previous: renderer);
                    ForwardRenderer? retired = null;
                    var firstFrameTiming = timing is null ? null : candidateRenderer.ObserveDevelopmentFirstFrame();
                    try
                    {
                        timing?.Record("rendererCreation", rendererStart);
                        InstallStep();
                        if (timing is not null)
                        {
                            timing.Renderer = candidateRenderer.InitializationTimings();
                            timing.PipelineCache = candidateRenderer.DriverPipelineCacheObservation();
                        }
                        long bindStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        RenderSceneFrame candidateFrame;
                        if (bindCombined is not null)
                        {
                            using var setup = declaration?.BeginSetup();
                            candidateFrame = bindCombined(candidateRenderer, next);
                            if (timing is not null) timing.SharedThreeSetup = declaration?.SharedSetup == true;
                        }
                        else candidateFrame = next.BindDevelopmentCandidateFrame(candidateRenderer,
                            (sceneInOrder?.Invoke(next.RequiresAuthorInstanceOrder) ?? scene).WithOverlay(overlay));
                        timing?.Record("candidateFrameBinding", bindStart);
                        InstallStep();
                        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        long adoptionStart = 0;
                        retired = presenter.ReplaceRenderer(candidateRenderer, candidateFrame, AuthorShaderComposition.SceneId, owner =>
                        {
                            long validationStart = System.Diagnostics.Stopwatch.GetTimestamp();
                            timing?.Record("firstFrame", frameStart, validationStart);
                            InstallStep();
                            try
                            {
                                next.ValidateFrame(owner, rejectMarkedOutput: bindCombined is not null);
                                if (diagnosticFailure is not null)
                                    throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_FAILED", diagnosticFailure);
                                validateCombined?.Invoke();
                            }
                            finally
                            {
                                timing?.Record("validation", validationStart);
                                if (timing is not null && !owner.Resources().Poisoned)
                                    timing.CandidateMemory = owner.InspectResourceBudget();
                            }
                            adoptionStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        });
                        adoptedComposition = true;
                        composition = next;
                        paths = next.Forward;
                        passId = next.PostPassId;
                        acceptedMaterial = nextMaterial;
                        acceptedPost = nextPost;
                        adopt(candidateRenderer, next);
                        timing?.Record("adoption", adoptionStart);
                    }
                    finally
                    {
                        if (firstFrameTiming is not null)
                        {
                            timing!.CandidateFirstFrame = firstFrameTiming.Snapshot();
                            timing.CandidateReuse = candidateRenderer.InspectDevelopmentCandidateReuse();
                            firstFrameTiming.Dispose();
                        }
                        var release = retired ?? candidateRenderer;
                        long retiredStart = System.Diagnostics.Stopwatch.GetTimestamp();
                        release.Dispose();
                        timing?.Record("rendererRetirement", retiredStart);
                        var resources = release.Resources();
                        if (resources.Live != 0 || resources.AllocationBytes != 0 || resources.Created != resources.Destroyed)
                            throw new InvalidOperationException($"SHADER_DEV_RENDERER_RETAINED: created={resources.Created} destroyed={resources.Destroyed} live={resources.Live} bytes={resources.AllocationBytes}");
                        Console.WriteLine($"SHADER_DEV_RENDERER_RETIRED created={resources.Created} destroyed={resources.Destroyed} live={resources.Live} bytes={resources.AllocationBytes}");
                    }
                    return Finish(true, false, "SHADER_DEV_APPLIED");
                }
                ColorPipelinePlan? candidate = null;
                if (postPrepared is not null)
                {
                    // The replacement component requires an initialized finite-output validator.
                    // Poll runs after a presented frame, so this checks the accepted pipeline first.
                    ValidateInitial(renderer);
                    candidate = ColorShaderReplacement.CreateCandidate(renderer.DevelopmentActivePipelinePaths().ColorPipeline!, passId, postPrepared.Color!);
                }
                if (materialPrepared is not null)
                    materialCandidate = renderer.BeginBackgroundMaterialShader(materialPrepared.Material!, paths, settings, renderer.DevelopmentActivePipelinePaths(), scene, validator, candidate);
                if (postPrepared is not null)
                    colorCandidate = renderer.BeginBackgroundColorShader(candidate!, validator, passId, postPrepared.Color!.Manifest.CacheKey);
            }
            if (materialCandidate is not null && !materialCandidate.Ready.IsCompleted || colorCandidate is not null && !colorCandidate.Ready.IsCompleted) return null;
            using var materialSource = materialHash is null ? null : new FileStream(materialFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var threeSceneSource = materialHash is null && postHash is null ? null : OpenThreeScene();
            using var postSource = postHash is null ? null : new FileStream(postFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            bool materialChanged = materialSource is not null && !StringComparer.OrdinalIgnoreCase.Equals(HashSource(materialSource, threeSceneSource), materialHash);
            if (materialChanged || postSource is not null && !StringComparer.OrdinalIgnoreCase.Equals(HashSource(postSource, threeSceneSource), postHash))
            {
                if (materialCandidate is not null) renderer.DiscardBackgroundMaterialShader(materialCandidate);
                if (colorCandidate is not null) renderer.DiscardBackgroundColorShader(colorCandidate);
                return Finish(false, false, "SHADER_DEV_SOURCE_CHANGED");
            }
            if (materialCandidate is not null && colorCandidate is not null)
            {
                var result = renderer.FinishBackgroundShaders(materialCandidate, colorCandidate);
                if (!result.Applied) return Finish(false, !result.Supported, "PostModule: " + (result.Code ?? "SHADER_DEV_COLOR_REJECTED"));
                paths = paths with { MaterialPackage = materialPrepared!.Material };
            }
            else if (materialCandidate is not null)
            {
                renderer.FinishBackgroundMaterialShader(materialCandidate); paths = paths with { MaterialPackage = materialPrepared!.Material };
            }
            else if (colorCandidate is not null)
            {
                var result = renderer.FinishBackgroundColorShader(colorCandidate);
                if (!result.Applied) return Finish(false, !result.Supported, result.Code ?? "SHADER_DEV_COLOR_REJECTED");
            }
            acceptedMaterial = materialPrepared ?? acceptedMaterial;
            acceptedPost = postPrepared ?? acceptedPost;
            return Finish(true, false, "SHADER_DEV_APPLIED");
        }
        catch (RenderContractException error) when (!adoptedComposition)
        {
            DiscardReady(renderer);
            // Contract/shape incompatibilities can be rebuilt. A non-finite result,
            // mismatched candidate, or failed proof teardown remains a hard rejection.
            bool unsupported = error.Code.StartsWith("COLOR_SHADER_REPLACEMENT_", StringComparison.Ordinal)
                && error.Code is not ("COLOR_SHADER_REPLACEMENT_FINITE_RESULT" or "COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH")
                && !error.Code.StartsWith("COLOR_SHADER_REPLACEMENT_NONFINITE", StringComparison.Ordinal)
                || error.Code.StartsWith("SHADER_DEV_MATERIAL_", StringComparison.Ordinal)
                && error.Code is not ("SHADER_DEV_MATERIAL_PROOF_TEARDOWN" or "SHADER_DEV_MATERIAL_DIAGNOSTIC_FAILED")
                || error.Code == "COLOR_SHADER_PARAMETER";
            return unsupported ? Finish(false, true, error.Message) : Reject(ContractFailure(error, postPrepared is not null && materialPrepared is null ? postFile : materialFile));
        }
        catch (Exception error) when (!adoptedComposition)
        { DiscardReady(renderer); return Finish(false, false, error.GetType().Name + ": " + error.Message); }
    }

    private ThreeShaderSources.SourceSet? OpenThreeScene() => threeSceneFile is null ? null : new(threeSceneFile);

    private static string HashSource(FileStream source, ThreeShaderSources.SourceSet? companion)
        => companion?.HashModule(source, source.Name) ?? ThreeShaderSources.Hash(source, null);

    private static FileStream? OpenSource(string path, string? expected, ThreeShaderSources.SourceSet? companion = null)
    {
        if (expected is null) return null;
        var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(HashSource(source, companion), expected))
                throw new RenderContractException("SHADER_DEV_SOURCE_CHANGED", Path.GetFileName(path));
            return source;
        }
        catch { source.Dispose(); throw; }
    }

    private static void VerifyPreparedSource(ShaderDevelopmentResult? prepared, string? expected)
    {
        if (prepared is not null && !StringComparer.OrdinalIgnoreCase.Equals(prepared.SourceBytesSha256, expected))
            throw new RenderContractException("SHADER_DEV_SOURCE_CHANGED", Path.GetFileName(prepared.File));
    }

    private static bool SameThreeAssets(ShaderDevelopmentResult candidate, ShaderDevelopmentResult accepted)
    {
        if (!candidate.MatchesThreeAddonInputs(accepted)) return false;
        var previous = accepted.ThreeAssets?.SourcePaths;
        return previous is null ? candidate.ThreeAssets is null :
            candidate.ThreeAssets is { } assets && previous.ToHashSet(StringComparer.Ordinal).SetEquals(assets.SourcePaths);
    }

    private bool TryReplaceTone(ForwardRenderer renderer, AuthorShaderComposition next)
    {
        var current = renderer.DevelopmentActivePipelinePaths().ColorPipeline!;
        var candidate = next.Pipeline.ColorPipeline!;
        var change = ColorShaderReplacement.Compare(current, candidate);
        if (!change.Compatible || change.PassId != "user-target-tone") return false;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            // Prime the accepted diagnostic on the first use, including marker sessions.
            // A marked or otherwise unsupported target still uses the complete private trial.
            if (renderer.InspectPipelineFiniteValidation() is null)
                renderer.ValidatePipelineFiniteOutputs(validator);
            var result = renderer.TryReplaceColorShader(candidate, validator, change.PassId, change.CandidateShaderCacheKey!);
            if (timing is not null)
            {
                timing.ReusedPipeline = result;
                timing.PipelineCache = renderer.DriverPipelineCacheObservation();
            }
            return result.Applied;
        }
        catch (RenderContractException)
        {
            return false;
        }
        finally { timing?.Record("residentToneTrial", started); }
    }

    private void DiscardReady(ForwardRenderer renderer)
    {
        // Finish consumes a ticket even when validation throws; discard only if it is still owned.
        try { if (materialCandidate is not null) { try { materialCandidate.Ready.GetAwaiter().GetResult(); } catch { } renderer.DiscardBackgroundMaterialShader(materialCandidate); } } catch (RenderContractException) { }
        try { if (colorCandidate is not null) { try { colorCandidate.Ready.GetAwaiter().GetResult(); } catch { } renderer.DiscardBackgroundColorShader(colorCandidate); } } catch (RenderContractException) { }
    }
    private (bool, bool, string, RenderLiveDiagnostic?) Reject(RenderLiveDiagnostic diagnostic) =>
        Finish(false, false, FormatDiagnostic(diagnostic), diagnostic);

    private (bool, bool, string, RenderLiveDiagnostic?) Finish(bool applied, bool fallback, string reason, RenderLiveDiagnostic? diagnostic = null)
    {
        if (applied && !screenDataRecook) authorAllocations?.Reset();
        StopProgress(); declaration = null; materialAssumedPost = null; materialRequest = null; postRequest = null; materialPrepared = null; postPrepared = null; materialCandidate = null; colorCandidate = null; materialHash = null; postHash = null; screenDataRecook = false; timing = null; return (applied, fallback, reason, diagnostic);
    }
    public void Dispose() { authorAllocations?.Dispose(); StopProgress(); material.Dispose(); post.Dispose(); }
}

// Stack walks are bounded and kept out of the byte counter. Keep strings only:
// retaining MethodBase, StackFrame or an author delegate prevents assembly unload.
internal sealed class DevelopmentAuthorAllocations(string work) : ThreeAnimationObserver
{
    private const int Warmup = 30, Window = 30, Threshold = 4096, SampleLimit = 48;
    private readonly string path = Path.Combine(work, "author-allocations.json");
    private readonly Dictionary<(string File, int Line, string Method, string Type), int> sites = new();
    private int frames, samples, hotWindows;
    private long windowBytes, warmBytes, earlyBytes, started;
    private bool warned, notificationSent, earlyComplete;
    private int earlyFrames;
    private double earlySeconds;

    public void Reset()
    {
        frames = samples = hotWindows = earlyFrames = 0;
        windowBytes = warmBytes = earlyBytes = started = 0;
        earlySeconds = 0;
        earlyComplete = warned = Sampling = false;
        sites.Clear();
        try { File.Delete(path); } catch { }
    }

    protected override void OnSample(string type)
    {
        if (++samples >= SampleLimit) Sampling = false;
        foreach (var frame in new System.Diagnostics.StackTrace(true).GetFrames())
        {
            // The running scene belongs to the reloadable rules assembly. Shader
            // compilation also sees these files, but does not own the window loop.
            if (frame.GetFileName() is not { } file || frame.GetFileLineNumber() <= 0 ||
                !file.Replace('\\', '/').StartsWith("AuthorShaders/", StringComparison.OrdinalIgnoreCase) ||
                frame.GetMethod() is not { } method ||
                method.Module.Assembly.GetName().Name?.StartsWith("SkeletonRules_", StringComparison.Ordinal) != true)
                continue;
            var key = (Path.GetFileName(file), frame.GetFileLineNumber(), method.Name, type);
            sites[key] = sites.GetValueOrDefault(key) + 1;
        }
    }

    protected override void OnFrame(long bytes)
    {
        // Setup and the first presentation may be separated by a long pipeline build.
        if (++frames <= 2) return;
        if (frames == 3) started = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!earlyComplete)
        {
            earlyBytes += bytes;
            earlyFrames++;
            earlySeconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
            earlyComplete = earlySeconds >= 2;
        }
        if (frames <= Warmup) return;
        warmBytes += bytes;
        windowBytes += bytes;
        int count = frames - Warmup;
        if (count % Window != 0) return;
        long average = windowBytes / Window;
        windowBytes = 0;
        hotWindows = average >= Threshold ? hotWindows + 1 : 0;
        Sampling = !warned && samples < SampleLimit && average >= Threshold;
        bool warn = !warned && hotWindows >= 2;
        if (warn) { warned = true; Sampling = false; }
        // Avoid I/O on the steady rendering path. Publish once more when the
        // initial two seconds are complete, including on slow machines.
        if (count > 2 * Window && !warn && earlyComplete && frames - earlyFrames >= Window) return;
        var top = sites.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Method.StartsWith('<')).Take(8).Select(pair => new
        {
            file = pair.Key.File, line = pair.Key.Line, method = pair.Key.Method, type = pair.Key.Type, samples = pair.Value
        }).ToArray();
        string location = top.Length == 0 ? "setAnimationLoop" : $"{top[0].file}:{top[0].line} {top[0].method} ({top[0].type})";
        var diagnostic = !warned ? null : new
        {
            code = "THREE_FRAME_ALLOCATION", severity = "Warning", location,
            hint = "Reuse Vector3, Matrix4 and Quaternion scratch objects created outside the loop. Pass a target to getWorldPosition(target). Compute with System.Numerics values and apply with set(value)."
        };
        if (warn && !notificationSent)
        {
            notificationSent = true;
            Console.WriteLine($"THREE_FRAME_ALLOCATION Warning {location} {average} B/frame. {diagnostic!.hint}");
        }
        var report = new
        {
            frames = count, bytesPerFrame = (double)warmBytes / count, lastWindowBytesPerFrame = average,
            earlyFrames, earlySeconds, earlyBytesPerFrame = (double)earlyBytes / earlyFrames,
            samples, top, diagnostic
        };
        byte[] data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(report, new System.Text.Json.JsonSerializerOptions
            { TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver() });
        File.WriteAllBytes(path + ".tmp", data);
        File.Move(path + ".tmp", path, true);
    }
}
