using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

/// <summary>Small CoreCLR-only authoring module. Its code returns one owned typed program, not a renderer or a callback.</summary>
public interface IShaderDevelopmentModule
{
    ShaderProgram BuildShader();
}

/// <summary>Optional skeleton PostModule declaration. Executed by the Cook worker, once per source generation.</summary>
public interface ISkeletonShaderTargets : IShaderDevelopmentModule
{
    void ConfigureTargets(ColorPipelineBuilder targets, Func<ShaderProgram, PostShaderPackage> cookPass);
}

/// <summary>Opt into an authored skeleton post chain and explicit color output settings.</summary>
public interface ISkeletonPostProcessing : IShaderDevelopmentModule
{
    SkeletonPostSettings PostSettings => new();
    SkeletonPostPass ConfigurePost(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker);
}

/// <summary>Opt into a cooked skeleton scene and post graph in PostModule.</summary>
public interface ISkeletonSceneComposition : IShaderDevelopmentModule
{
    SkeletonPostSettings PostSettings => new();
    SkeletonPostPass ConfigureScene(RenderAuthoringComposer composer);
}

/// <summary>Optional PostModule setting. Return false to omit the skeleton's default FXAA.</summary>
public interface ISkeletonAntialiasing : IShaderDevelopmentModule
{
    bool EnableFxaa { get; }
}

/// <summary>Select Windows Vulkan MSAA for an author PostModule. The default FXAA pass is omitted.</summary>
public interface ISkeletonMultisampling : IShaderDevelopmentModule
{
    RenderMsaaSamples Msaa { get; }
}

/// <summary>Select the main Windows Vulkan Forward HDR color storage from PostModule.</summary>
public interface ISkeletonHdrColor : IShaderDevelopmentModule
{
    RenderHdrColorFormat HdrColor { get; }
}

/// <summary>Optional skeleton PostModule declaration of one RenderBudgetPolicy. The skeleton uses it for the
/// per-frame RenderSceneBuilder (SceneDraw.Builder), the author pipeline (UseDeviceBudget before any declaration)
/// and SceneDraw.RenderBudget for UiCanvas. Without it the Standard compatibility limits apply.</summary>
public interface ISkeletonRenderBudget : IShaderDevelopmentModule
{
    RenderBudgetPolicy RenderBudget { get; }
}

/// <summary>Optional skeleton MaterialModule with a linked, cooked vertex program.</summary>
public interface ISkeletonVertexMaterial : IShaderDevelopmentModule
{
    ShaderProgram BuildVertex();
    ShaderProgram BuildShader(ShaderProgram vertex);
    ShaderProgram IShaderDevelopmentModule.BuildShader() => BuildShader(BuildVertex());
}

/// <summary>Declare all named GLSL material programs in MaterialModule.</summary>
public interface ISkeletonMaterialPrograms : IShaderDevelopmentModule
{
    IReadOnlyList<SkeletonMaterialProgram> BuildMaterialPrograms();
    ShaderProgram IShaderDevelopmentModule.BuildShader() => throw new RenderContractException(
        "AUTHOR_MATERIAL_FORM_CONFLICT", "Use BuildMaterialPrograms for named skeleton materials.");
}

/// <summary>A material ID, a GLSL fragment and optional vertex, aliases and initial author uniforms.</summary>
public sealed record SkeletonMaterialProgram(string Id, ShaderProgram Fragment, ShaderProgram? Vertex = null,
    IReadOnlyList<string>? MaterialIds = null, IReadOnlyDictionary<string, float[]>? InitialUniforms = null)
{
    /// <summary>Cook the Windows Forward lit GLSL color variant that orients normals for Back or Double raster sides.
    /// Also set the bound ForwardMaterial's RasterState.Side. Shadow faces are controlled by RasterState.ShadowSide.</summary>
    public bool CookFacingNormals { get; init; }
    internal string? AuthorMaterialLabel { get; init; }
}

/// <summary>Color is a resource-free post pass. Material prepares an owned material package;
/// installation is deliberately not implied by preparation.</summary>
public enum ShaderDevelopmentKind { Color, Material }

/// <summary>Times are nested: Cook includes compiler execution and validation; Compiler is its measured subset.</summary>
public sealed record ShaderDevelopmentTiming(double CSharpMilliseconds, double ModuleLoadMilliseconds,
    double AuthoringMilliseconds, double CookMilliseconds, double CompilerMilliseconds, int CompilerStarts,
    int DiskHits, int MemoryHits, double TotalMilliseconds)
{
    public double SpirvPostprocessMilliseconds { get; init; }
    public double CompilerVerificationMilliseconds { get; init; }
    public double InputReadAndHashMilliseconds { get; init; }
    public int DiskMisses { get; init; }
    public int DiskRejected { get; init; }
    public int DiskWrites { get; init; }
    public int DiskWriteFailures { get; init; }
    public string? DiskDiagnostic { get; init; }
    public IReadOnlyDictionary<string, double>? CookStagesMilliseconds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public long StartedTimestamp { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public long FinishedTimestamp { get; init; }
    public int ReusedStaticDataTextures { get; init; }
    public IReadOnlyDictionary<string, string> RebuiltStaticDataTextures { get; init; } = new Dictionary<string, string>();
    public double ConfigurePostMilliseconds { get; init; }
    public int ReusedDataTexturePayloads { get; init; }
    public double DataTextureValidationMilliseconds { get; init; }
    public double DataTexturePayloadMilliseconds { get; init; }
#if SHADER_DEVELOPMENT_WORKER
    public int StageCacheHits { get; init; }
    public bool SharedDeclaration { get; init; }
#endif
}

/// <summary>Private prepared data. A successful result has not yet changed the renderer or presented an image.</summary>
public sealed record ShaderDevelopmentResult(long Sequence, string File, bool Prepared, string? Code,
    RenderLiveDiagnostic[] Diagnostics, string SourceSha256, ShaderDevelopmentTiming Timing,
    PostShaderPackage? Color, MaterialShaderPackage? Material, WeakReference? RetiredContext)
{
    public ColorPipelinePlan? SkeletonTargets { get; init; }
    /// <summary>Raster package paired with the skeleton's Deferred default G-buffer surface.</summary>
    public MaterialShaderPackage? SkeletonDeferredDefault { get; init; }
    /// <summary>Whether the prepared Forward graph samples world-normal or roughness attachments.</summary>
    public RenderBudgetPolicy? SkeletonDeviceBudget => SkeletonTargets is { ResourceProfile: RenderResourceProfile.DeviceBudget } plan ? plan.BudgetPolicy : null;
    public bool RequiresSkeletonScreenData => SkeletonTargets?.Inspect().Any(pass => pass.ReadsSurface) == true;
    public IReadOnlyList<AuthorMaterialProgram>? SkeletonMaterials { get; init; }
    public string? SourceBytesSha256 { get; init; }
    public IReadOnlyDictionary<string, string>? ThreeImageInputs { get; init; }
    public Engine.Three.ThreeAssetSnapshot? ThreeAssets { get; init; }
    public IReadOnlyDictionary<string, string>? ThreeAddonInputs { get; init; }
    public bool MatchesThreeAddonInputs(ShaderDevelopmentResult other)
        => ThreeAddonInputs?.Count == other.ThreeAddonInputs?.Count &&
           ThreeAddonInputs?.All(pair => other.ThreeAddonInputs!.TryGetValue(pair.Key, out var hash) && hash == pair.Value) != false;
    public IReadOnlyDictionary<string, ShaderGlslControlInspection> GlslControl { get; init; } =
        new Dictionary<string, ShaderGlslControlInspection>(StringComparer.Ordinal);
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Authoring-only location receipts, retained independently of the collectible module.</summary>
    public ShaderNodeInspection[] AuthoringNodes { get; init; } = [];
    public ShaderCookCompilerTiming[] CompilerEntries { get; init; } = [];
    public double MaterialPackageCheckMilliseconds { get; init; }
    internal IReadOnlyList<Engine.Three.THREE.ThreeMaterialRecipe>? ThreePrograms { get; init; }
    public IReadOnlyDictionary<string, DevelopmentHdrFragment>? PreviewFragments { get; internal init; }
#endif
}

#if SHADER_DEVELOPMENT_WORKER
public sealed class ShaderDevelopmentRejectedException(RenderLiveDiagnostic diagnostic) : InvalidOperationException(diagnostic.Message)
{ public RenderLiveDiagnostic Diagnostic { get; } = diagnostic; }
#endif

/// <summary>CoreCLR development worker. The existing pinned compiler and normal package validation are used;
/// authoring and Cook never execute on the renderer owner. Callers must keep a valid GPU lock around Cook.
/// Results are bounded to one active and one queued request. A renderer is changed only through its existing
/// candidate API; preparation alone never replaces the accepted generation.</summary>
public sealed partial class ShaderDevelopmentReload : IDisposable
{
    // A rejected candidate never replaces the proof attached to the accepted plan.
    private readonly ConditionalWeakTable<ColorPipelinePlan, Dictionary<string, string?>> staticTextureProofs = new();
    private abstract record Request
    {
        internal abstract void Fail(Exception error);
    }
    private sealed record SourceRequest(long Sequence, TaskCompletionSource<ShaderDevelopmentResult> Completion,
        CancellationToken Token, bool ScreenData, RenderBudgetPolicy? MaterialBudget, ColorPipelinePlan? AcceptedPost, bool SkeletonMaterial) : Request
    {
#if SHADER_DEVELOPMENT_WORKER
        internal DevelopmentThreeDeclaration? Declaration { get; init; }
        internal SwapInput? Swap { get; init; }
#endif
        internal override void Fail(Exception error)
        {
            if (error is OperationCanceledException && Token.IsCancellationRequested) Completion.TrySetCanceled(Token);
            else Completion.TrySetException(error);
        }
    }
#if SHADER_DEVELOPMENT_WORKER
    private sealed record DiagnosticRequest(MaterialShaderPackage Package, ShaderStage Stage, string? Function,
        TaskCompletionSource<MaterialShaderPackage> Completion, CancellationToken Token) : Request
    {
        internal override void Fail(Exception error)
        {
            if (error is OperationCanceledException && Token.IsCancellationRequested) Completion.TrySetCanceled(Token);
            else Completion.TrySetException(error);
        }
    }
#endif
    private readonly BlockingCollection<Request> requests = new(1);
    private readonly string file, typeName, root, output, persistent;
    private readonly string? threeSceneFile;
#if SHADER_DEVELOPMENT_WORKER
    private readonly string? residentWorkerPath;
#endif
    private readonly ShaderDevelopmentKind kind;
    private readonly ShaderCookProfile profile;
    private readonly Thread worker;
    private readonly object stateGate = new();
    private readonly TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private RenderLiveCompiler? compiler;
    private long sequence;
    private int disposed;
    private bool applying;
    private ShaderDevelopmentResult? latestPrepared;
    private ShaderCookCacheSnapshot? previousCook;
    private ShaderDevelopmentCooker? progressCooker;
    private long requestProgress;

    /// <summary>
    /// A count that grows while the worker completes Cook work: accepted requests, compiler starts,
    /// Cook products and cache reuses. A development client compares successive values to tell a long
    /// update that is still working from a stalled one. The value has no other meaning.
    /// </summary>
    public long WorkProgress
    {
        get
        {
            long value = Volatile.Read(ref requestProgress);
            var cooker = Volatile.Read(ref progressCooker);
            return cooker is null ? value
                : value + cooker.CompilerStarts + cooker.CookCount + cooker.CacheHits + cooker.PersistentCacheHits;
        }
    }

    public ShaderDevelopmentReload(string sourceFile, string fullyQualifiedTypeName, string compilerRoot,
        string outputDirectory, string persistentCacheDirectory, ShaderDevelopmentKind kind
#if SHADER_DEVELOPMENT_WORKER
        , string? residentWorkerPath = null
#endif
        ) : this(sourceFile, fullyQualifiedTypeName, compilerRoot, outputDirectory, persistentCacheDirectory, kind,
#if SHADER_DEVELOPMENT_WORKER
            residentWorkerPath,
#endif
            ShaderCookProfile.Iteration) { }

    public ShaderDevelopmentReload(string sourceFile, string fullyQualifiedTypeName, string compilerRoot,
        string outputDirectory, string persistentCacheDirectory, ShaderDevelopmentKind kind,
#if SHADER_DEVELOPMENT_WORKER
        string? residentWorkerPath,
#endif
        ShaderCookProfile profile) : this(sourceFile, fullyQualifiedTypeName, compilerRoot, outputDirectory,
            persistentCacheDirectory, kind,
#if SHADER_DEVELOPMENT_WORKER
            residentWorkerPath,
#endif
            profile, null) { }

    public ShaderDevelopmentReload(string sourceFile, string fullyQualifiedTypeName, string compilerRoot,
        string outputDirectory, string persistentCacheDirectory, ShaderDevelopmentKind kind,
#if SHADER_DEVELOPMENT_WORKER
        string? residentWorkerPath,
#endif
        ShaderCookProfile profile, string? threeSceneFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile); ArgumentException.ThrowIfNullOrWhiteSpace(fullyQualifiedTypeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(compilerRoot); ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(persistentCacheDirectory);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        file = Path.GetFullPath(sourceFile); typeName = fullyQualifiedTypeName; root = Path.GetFullPath(compilerRoot);
        if (threeSceneFile is not null)
        {
            if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(threeSceneFile), ThreeShaderSources.Companion(file)))
                throw new ArgumentException("THREE_SHADER_SOURCE: expected AuthorShaders/ThreeScene.cs next to the module.", nameof(threeSceneFile));
            this.threeSceneFile = Path.GetFullPath(threeSceneFile);
        }
        output = Path.GetFullPath(outputDirectory); persistent = Path.GetFullPath(persistentCacheDirectory); this.kind = kind; this.profile = profile;
#if SHADER_DEVELOPMENT_WORKER
        this.residentWorkerPath = residentWorkerPath is null ? null : Path.GetFullPath(residentWorkerPath);
#endif
        worker = new Thread(Work) { IsBackground = true, Name = "Shader development reload" };
        if (ExecutionContext.IsFlowSuppressed()) worker.Start(); else { using (ExecutionContext.SuppressFlow()) worker.Start(); }
    }

    /// <summary>Completes when the worker is ready to receive requests. Product-parity Cook verifies its
    /// compiler on the first cache miss, before starting any compilation.</summary>
    public Task Ready => ready.Task;

    /// <summary>Queue one saved source file. The declared file path cannot be changed after construction.</summary>
    public Task<ShaderDevelopmentResult> RequestAsync(string changedFile, CancellationToken cancellation = default)
        => Enqueue(changedFile, cancellation, false, null);

    /// <summary>Prepare a skeleton post edit using only the caller's accepted plan for static data reuse.</summary>
    public Task<ShaderDevelopmentResult> RequestSkeletonPostAsync(string changedFile, ColorPipelinePlan? acceptedPost, CancellationToken cancellation = default)
    {
        if (kind != ShaderDevelopmentKind.Color) throw new RenderContractException("SKELETON_POST_MODULE");
        return Enqueue(changedFile, cancellation, false, null, acceptedPost);
    }

    /// <summary>Cook the same MaterialModule with the additional Forward screen-data output.</summary>
    public Task<ShaderDevelopmentResult> RequestMaterialWithScreenDataAsync(string changedFile, CancellationToken cancellation = default)
    {
        if (kind != ShaderDevelopmentKind.Material) throw new RenderContractException("SKELETON_SCREEN_DATA_MATERIAL_REQUIRED");
        return Enqueue(changedFile, cancellation, true, null);
    }

    /// <summary>Cook the MaterialModule with the owning PostModule's declared budget and screen-data requirements.</summary>
    public Task<ShaderDevelopmentResult> RequestSkeletonMaterialAsync(string changedFile, bool screenData, RenderBudgetPolicy? budget,
        CancellationToken cancellation = default)
    {
        if (kind != ShaderDevelopmentKind.Material) throw new RenderContractException("SKELETON_SCREEN_DATA_MATERIAL_REQUIRED");
        return Enqueue(changedFile, cancellation, screenData, budget, skeletonMaterial: true);
    }

#if SHADER_DEVELOPMENT_WORKER
    public Task<ShaderDevelopmentResult> RequestThreeAsync(string changedFile, DevelopmentThreeDeclaration declaration,
        ShaderDevelopmentResult post)
        => kind == ShaderDevelopmentKind.Color
            ? Enqueue(changedFile, default, false, null, post.SkeletonTargets, declaration: declaration)
            : Enqueue(changedFile, default, post.RequiresSkeletonScreenData, post.SkeletonDeviceBudget,
                skeletonMaterial: true, declaration: declaration);
#endif
    private Task<ShaderDevelopmentResult> Enqueue(string changedFile, CancellationToken cancellation, bool screenData,
        RenderBudgetPolicy? budget, ColorPipelinePlan? acceptedPost = null, bool skeletonMaterial = false
#if SHADER_DEVELOPMENT_WORKER
        , DevelopmentThreeDeclaration? declaration = null, SwapInput? swap = null
#endif
        )
    {
        cancellation.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(changedFile);
        if (!StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(changedFile), file))
            throw new ArgumentException("SHADER_DEV_SOURCE_NOT_DECLARED: request the configured source file.", nameof(changedFile));
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (!ready.Task.IsCompleted) throw new InvalidOperationException("SHADER_DEV_NOT_READY: await Ready before requesting.");
            ready.Task.GetAwaiter().GetResult();
            if (applying) throw new InvalidOperationException("SHADER_DEV_BUSY: an apply is in progress.");
            long id = checked(sequence + 1);
            var promise = new TaskCompletionSource<ShaderDevelopmentResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var request = new SourceRequest(id, promise, cancellation, screenData, budget, acceptedPost, skeletonMaterial)
            {
#if SHADER_DEVELOPMENT_WORKER
                Declaration = declaration, Swap = swap
#endif
            };
            if (!requests.TryAdd(request)) throw new InvalidOperationException("SHADER_DEV_BUSY: one request is already waiting.");
            sequence = id; latestPrepared = null; return promise.Task;
        }
    }

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Prepare a diagnostic for one cooked material, without changing the saved source or accepted request.</summary>
    public Task<MaterialShaderPackage> RequestMaterialDiagnosticAsync(MaterialShaderPackage package, ShaderStage stage,
        string? function, CancellationToken cancellation = default)
    {
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (kind != ShaderDevelopmentKind.Material || !ready.Task.IsCompletedSuccessfully || applying)
                throw new InvalidOperationException("SHADER_DEV_MATERIAL_DIAGNOSTIC_UNAVAILABLE");
            var completion = new TaskCompletionSource<MaterialShaderPackage>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!requests.TryAdd(new DiagnosticRequest(package, stage, function, completion, cancellation)))
                throw new InvalidOperationException("SHADER_DEV_BUSY: one request is already waiting.");
            return completion.Task;
        }
    }
#endif

    /// <summary>Install a prepared Color plan through the existing GPU-owner candidate validation.
    /// Unsupported bindings and resource changes retain the accepted pipeline and return its diagnostic.
    /// This operation does not claim a Present; the host must observe the first Present separately.</summary>
    public async Task<ColorShaderReplacementResult> ApplyColorAsync(ShaderDevelopmentResult prepared,
        RenderThreadRenderer renderer, ColorPipelinePlan candidate, string passId, string finiteValidationShaderPath)
    {
        ArgumentNullException.ThrowIfNull(prepared); ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(passId);
        if (!prepared.Prepared || prepared.Color is null || kind != ShaderDevelopmentKind.Color)
            throw new InvalidOperationException("SHADER_DEV_COLOR_NOT_PREPARED");
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (applying || prepared.Sequence != sequence || !ReferenceEquals(prepared, latestPrepared))
                throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED: prepare the latest saved source before applying.");
            applying = true;
        }
        try
        {
            // Keep the source immutable from the comparison through the owner command.
            using var sourceLock = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (compiler is null || !compiler.MatchesCurrentSources(prepared.SourceSha256))
                throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED: prepare the latest saved source before applying.");
            if (!candidate.Inspect().Any(p => p.Id == passId && p.ShaderCacheKey == prepared.Color.Manifest.CacheKey))
                throw new InvalidOperationException("SHADER_DEV_CANDIDATE_MISMATCH: plan must contain this prepared shader at the selected pass.");
            return await renderer.TryReplaceColorShaderAsync(candidate, finiteValidationShaderPath, passId, prepared.Color.Manifest.CacheKey).ConfigureAwait(false);
        }
        finally { lock (stateGate) { applying = false; Monitor.PulseAll(stateGate); } }
    }

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Map a rejected binding declaration back to its saved authoring file when that location is known.</summary>
    public RenderLiveDiagnostic DiagnoseColorRejection(ShaderDevelopmentResult prepared,ColorPipelinePlan accepted,ColorPipelinePlan candidate,string passId)
    {
        ArgumentNullException.ThrowIfNull(prepared);ArgumentNullException.ThrowIfNull(accepted);ArgumentNullException.ThrowIfNull(candidate);
        var inspection=ColorShaderReplacement.Compare(accepted,candidate);
        if(inspection.Compatible)throw new InvalidOperationException("SHADER_DEV_CANDIDATE_COMPATIBLE");
        var oldUniforms=accepted.Inspect().FirstOrDefault(p=>p.Id==passId)?.Uniforms;
        var node=inspection.Code=="COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED"&&oldUniforms is not null
            ?prepared.AuthoringNodes.FirstOrDefault(n=>n.Operation=="Uniform" && n.Name is not null && !oldUniforms.ContainsKey(n.Name)):null;
        var location=node?.Source;
        string detail=inspection.Code switch
        {
            "COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED"=>"shader inputs, outputs or binding contract changed",
            "COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED"=>"plan, resource shape or History declaration changed",
            "COLOR_SHADER_REPLACEMENT_UNIFORM_VALUES_CHANGED"=>"accepted uniform values differ from the candidate",
            "COLOR_SHADER_REPLACEMENT_STATEFUL_PLAN_UNSUPPORTED"=>"this stateful plan is not supported by the private replay",
            "COLOR_SHADER_REPLACEMENT_TRANSIENT_UNSUPPORTED"=>"transient resources are not supported by the private replay",
            "COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED"=>"the downstream pass cannot be replayed privately",
            "COLOR_SHADER_REPLACEMENT_RESOURCE_OR_VIEW_UNSUPPORTED"=>"the shader uses an unsupported resource or view input",
            _=>"the candidate cannot be exchanged safely"
        };
        return new(inspection.Code,"Error",inspection.Code+": "+detail+"; use a complete candidate reload or restart.",
            NormalizeLocation(location?.File,prepared.File),location?.Line??0,location?.Column??0);
    }

    /// <summary>Prepare the Color pipeline off the GPU owner, then validate and commit on a frame boundary.</summary>
    public async Task<ColorShaderReplacementResult> ApplyColorBackgroundAsync(ShaderDevelopmentResult prepared,
        RenderThreadRenderer renderer, ColorPipelinePlan candidate, string passId, string finiteValidationShaderPath)
    {
        ArgumentNullException.ThrowIfNull(prepared); ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(candidate);
        if (!prepared.Prepared || prepared.Color is null || kind != ShaderDevelopmentKind.Color) throw new InvalidOperationException("SHADER_DEV_COLOR_NOT_PREPARED");
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (applying || prepared.Sequence != sequence || !ReferenceEquals(prepared, latestPrepared)) throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED");
            applying = true;
        }
        BackgroundColorShaderCandidate? ticket = null; bool consumed = false;
        try
        {
            if (!candidate.Inspect().Any(p => p.Id == passId && p.ShaderCacheKey == prepared.Color.Manifest.CacheKey)) throw new InvalidOperationException("SHADER_DEV_CANDIDATE_MISMATCH");
            var accepted=await renderer.ExportColorPipelineAsync().ConfigureAwait(false);
            var comparison=ColorShaderReplacement.Compare(accepted,candidate);
            if(!comparison.Compatible&&comparison.Code!="COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED")
                throw new ShaderDevelopmentRejectedException(DiagnoseColorRejection(prepared,accepted,candidate,passId));
            try { ticket = await renderer.BeginBackgroundColorShaderAsync(candidate, finiteValidationShaderPath, passId, prepared.Color.Manifest.CacheKey).ConfigureAwait(false); }
            catch(RenderContractException error)
            {
                throw new ShaderDevelopmentRejectedException(new(error.Code,"Error",error.Message,prepared.File,0,0));
            }
            await Task.WhenAny(ticket.Ready).ConfigureAwait(false);
            using var sourceLock = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (compiler is null || !compiler.MatchesCurrentSources(prepared.SourceSha256)) throw new InvalidOperationException("SHADER_DEV_SOURCE_CHANGED");
            consumed = true;
            return await renderer.FinishBackgroundColorShaderAsync(ticket).ConfigureAwait(false);
        }
        finally
        {
            try { if (ticket is not null && !consumed) { await Task.WhenAny(ticket.Ready).ConfigureAwait(false); await renderer.DiscardBackgroundColorShaderAsync(ticket).ConfigureAwait(false); } }
            finally { lock (stateGate) { applying = false; Monitor.PulseAll(stateGate); } }
        }
    }
#endif

    private void Work()
    {
        try
        {
            using var live = new RenderLiveCompiler(threeSceneFile is null ? [file] : [file, threeSceneFile], typeName, typeof(IShaderDevelopmentModule));
            live.RequireStableSourceRead = profile == ShaderCookProfile.ProductParityIteration || threeSceneFile is not null;
            if (threeSceneFile is not null)
            {
                live.SharedSceneModuleFile = file;
                live.SharedSceneEntryFile = threeSceneFile;
            }
#if SHADER_DEVELOPMENT_WORKER
            live.IncrementalShaderParsing = true;
#endif
            var cacheBudget = threeSceneFile is null ? null : ShaderCookCacheBudget.ForThreeScene();
            var threeDataBudget = cacheBudget is null ? null : ThreeDataBudget.Resolve(cacheBudget, threeSceneFile!);
            if (cacheBudget is not null && Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1")
                Console.WriteLine($"THREE_SHADER_COOK_BUDGET entries={cacheBudget.MemoryEntries} memoryBytes={cacheBudget.MemoryBytes} " +
                    $"entryBytes={cacheBudget.EntryBytes} fileBytes={cacheBudget.FileBytes}. {cacheBudget.ThreeDeviceSummary}");
            if (threeDataBudget is not null)
                Console.WriteLine($"THREE_DATA_BUDGET inputBytes={threeDataBudget.InputBytes} canvasBytes={threeDataBudget.InputBytes} " +
                    $"storageBytes={ThreeDataBudget.StorageBytes(threeDataBudget)} nativeBytes={threeDataBudget.NativeBytes}");
            using var cooker = new ShaderDevelopmentCooker(root, output, persistent, ShaderCookReflectionEncoding.CompilerJson,
                cacheBudget, profile)
            {
                ShadowDepth = SkeletonShadowDepth(),
                ColorShadowReceiver = SkeletonColorShadowReceiver(),
                CookColorDepthCoverage = SkeletonMaterialSetting("skeleton-depth-prepass.txt") is "Main"
            };
            compiler = live;
            Volatile.Write(ref progressCooker, cooker);
            if (profile != ShaderCookProfile.ProductParityIteration)
                cooker.PrepareCompilerForDevelopment();
#if SHADER_DEVELOPMENT_WORKER
            using var resident = residentWorkerPath is null ? null : new ResidentShaderCompilerPool(root,
                Path.Combine(root, ".tools/slang-2026.19/bin/slangc.exe"), residentWorkerPath);
            if (resident is not null) cooker.SetDevelopmentCompiler(resident);
#endif
            ready.TrySetResult(true);
            foreach (var request in requests.GetConsumingEnumerable())
            {
                try
                {
#if SHADER_DEVELOPMENT_WORKER
                    if (request is DiagnosticRequest diagnostic)
                    {
                        cooker.BeginJob();
                        diagnostic.Completion.TrySetResult(cooker.CookDevelopmentMaterialDiagnostic(
                            diagnostic.Package, diagnostic.Stage, diagnostic.Function, diagnostic.Token));
                        continue;
                    }
#endif
                    var source = (SourceRequest)request;
                    Interlocked.Increment(ref requestProgress);
                    // Both services probe independently. Never let material and post declare different scenes.
                    if (cacheBudget is not null && source.MaterialBudget is { } postBudget &&
                        postBudget.ThreeCapabilities != threeDataBudget?.ThreeCapabilities)
                        throw new RenderContractException("THREE_CAPABILITIES_CHANGED",
                            "The Forward adapter limits changed between post and material Cook. Restart the session and re-Cook.");
                    using var declarationBudget = Engine.Three.THREE.UseDataBudget(threeDataBudget,
                        cacheBudget?.ThreeLimits is { } limits ? new(limits.MaxImageDimension2D, limits.MaxImageDimension3D,
                            limits.MaxImageArrayLayers, limits.MaxUniformBufferRange, limits.MaxVertexInputAttributes, limits.MaxVaryingVectors) : null);
#if SHADER_DEVELOPMENT_WORKER
                    if (source.Swap is { } swap)
                    {
                        cooker.BeginJob();
                        source.Completion.TrySetResult(PrepareSwap(cooker, swap));
                        continue;
                    }
#endif
                    ShaderDevelopmentResult result;
#if SHADER_DEVELOPMENT_WORKER
                    try { result = Prepare(live, cooker, source); }
                    finally { if (kind == ShaderDevelopmentKind.Color) source.Declaration?.PostFinished(); }
#else
                    result = Prepare(live, cooker, source);
#endif
                    lock (stateGate) { if (source.Sequence == sequence) latestPrepared = result; }
                    source.Completion.TrySetResult(result);
                }
                catch (Exception error) { request.Fail(error); }
            }
        }
        catch (Exception error)
        {
            requests.CompleteAdding();
            ready.TrySetException(error);
            while (requests.TryTake(out var pending)) pending.Fail(error);
        }
        finally { compiler = null; Volatile.Write(ref progressCooker, null); }
    }

    private string? SkeletonMaterialSetting(string name)
    {
        var authorDirectory = Path.GetDirectoryName(file)!;
        if (kind != ShaderDevelopmentKind.Material ||
            !string.Equals(Path.GetFileName(authorDirectory), "AuthorShaders", StringComparison.OrdinalIgnoreCase))
            return null;
        string settings = Path.Combine(Path.GetDirectoryName(authorDirectory)!, name);
        return File.Exists(settings) ? File.ReadAllText(settings).Trim() : null;
    }

    private ShadowDepthMode SkeletonShadowDepth() =>
        SkeletonMaterialSetting("skeleton-shadow-depth.txt") switch
        {
            null or "Legacy" => ShadowDepthMode.Legacy,
            "Coverage" => ShadowDepthMode.Coverage,
            "CoverageProjectedMip" => ShadowDepthMode.CoverageProjectedMip,
            _ => throw new RenderContractException("MATERIAL_SHADOW_DEPTH_MODE",
                "In skeleton-shadow-depth.txt, select Legacy, Coverage, or CoverageProjectedMip.")
        };

    private ColorShadowReceiver SkeletonColorShadowReceiver() =>
        SkeletonMaterialSetting("skeleton-color-shadow-receiver.txt") switch
        {
            null or "Legacy" => ColorShadowReceiver.Legacy,
            "SelectedCascade" => ColorShadowReceiver.SelectedCascade,
            _ => throw new RenderContractException("MATERIAL_COLOR_SHADOW_RECEIVER",
                "In skeleton-color-shadow-receiver.txt, select Legacy or SelectedCascade.")
        };

    private ShaderDevelopmentResult Prepare(RenderLiveCompiler live, ShaderDevelopmentCooker cooker, SourceRequest request)
    {
        var (id, _, cancellation, screenData, materialBudget, acceptedPost, skeletonMaterial) = request;
        cancellation.ThrowIfCancellationRequested();
        long startedTimestamp = Stopwatch.GetTimestamp();
        var all = Stopwatch.StartNew(); var compile = live.Compile(string.Create(System.Globalization.CultureInfo.CurrentCulture, $"shader-dev-{id}"));
        if (cancellation.IsCancellationRequested) { compile.Candidate?.Dispose(); cancellation.ThrowIfCancellationRequested(); }
        double authorMs = 0, cookMs = 0; int starts = cooker.CompilerStarts, disk = cooker.PersistentCacheHits, memory = cooker.CacheHits;
        int misses = cooker.PersistentCacheMisses, rejected = cooker.PersistentCacheRejected;
        int writes = cooker.PersistentCacheWrites, writeFailures = cooker.PersistentCacheWriteFailures;
        double compilerMs = cooker.CompilerMilliseconds;
        double spirvMs = cooker.SpirvPostprocessMilliseconds;
        double compilerVerificationMs = cooker.CompilerVerificationMilliseconds;
        var beforeCook = cooker.InspectCpuWork();
        bool startupMaterial = id == 1 && kind == ShaderDevelopmentKind.Material &&
            Environment.GetEnvironmentVariable("SKELETON_DEV_GAME") is { Length: > 0 };
        void BeginCook()
        {
            cooker.BeginJob();
            if (startupMaterial) cooker.ReadStartupMaterialDependencies();
            if (previousCook is { } snapshot) cooker.RestoreCache(snapshot);
        }
        void RememberCook()
        {
            if (startupMaterial) cooker.WriteStartupMaterialDependencies();
            if (profile == ShaderCookProfile.ProductParityIteration) previousCook = cooker.ExportCache();
        }
        IReadOnlyDictionary<string, double> CookStages()
        {
            var after = cooker.InspectCpuWork();
            var stages = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < after.Stages.Length; i++)
                if (after.Stages[i].Calls != beforeCook.Stages[i].Calls)
                    stages.Add(after.Stages[i].Name, (after.Stages[i].Ticks - beforeCook.Stages[i].Ticks) * 1000d / after.ClockFrequency);
            return stages;
        }
#if SHADER_DEVELOPMENT_WORKER
        long previousCompilerCount = cooker.CompilerCompletions;
        int previousStageHits = cooker.DevelopmentStageHits;
        bool sharedDeclaration = false;
#endif
        WeakReference? retired = compile.RejectedLoadContext;
        int reusedStaticDataTextures = 0;
        var rebuiltStaticDataTextures = new Dictionary<string, string>(StringComparer.Ordinal);
        double configurePostMs = 0;
        int reusedDataTexturePayloads = 0;
        double dataTextureValidationMs = 0, dataTexturePayloadMs = 0;
        ShaderDevelopmentTiming Timing() => new(compile.CompileMilliseconds, compile.InstantiationMilliseconds,
            authorMs, cookMs, cooker.CompilerMilliseconds - compilerMs, cooker.CompilerStarts - starts,
            cooker.PersistentCacheHits - disk, cooker.CacheHits - memory, all.Elapsed.TotalMilliseconds)
        {
            SpirvPostprocessMilliseconds = cooker.SpirvPostprocessMilliseconds - spirvMs,
#if SHADER_DEVELOPMENT_WORKER
            StageCacheHits = cooker.DevelopmentStageHits - previousStageHits,
            SharedDeclaration = sharedDeclaration,
#endif
            CompilerVerificationMilliseconds = cooker.CompilerVerificationMilliseconds - compilerVerificationMs,
            InputReadAndHashMilliseconds = compile.InputMilliseconds,
            DiskMisses = cooker.PersistentCacheMisses - misses,
            DiskRejected = cooker.PersistentCacheRejected - rejected,
            DiskWrites = cooker.PersistentCacheWrites - writes,
            DiskWriteFailures = cooker.PersistentCacheWriteFailures - writeFailures,
            DiskDiagnostic = cooker.PersistentCacheRejected != rejected || cooker.PersistentCacheWriteFailures != writeFailures
                ? cooker.PersistentCacheLastDiagnostic : null,
            CookStagesMilliseconds = CookStages(),
            StartedTimestamp = startedTimestamp,
            FinishedTimestamp = Stopwatch.GetTimestamp(),
            ReusedStaticDataTextures = reusedStaticDataTextures,
            RebuiltStaticDataTextures = rebuiltStaticDataTextures,
            ConfigurePostMilliseconds = configurePostMs,
            ReusedDataTexturePayloads = reusedDataTexturePayloads,
            DataTextureValidationMilliseconds = dataTextureValidationMs,
            DataTexturePayloadMilliseconds = dataTexturePayloadMs
        };
        if (!compile.Succeeded || compile.Candidate is null)
            return new(id, file, false, "SHADER_DEV_CSHARP_FAILED",
                threeSceneFile is null ? compile.Diagnostics : compile.Diagnostics.Select(ThreeCompilerHint).ToArray(),
                compile.SourceSha256, Timing(), null, null, retired);
        using var candidate = compile.Candidate; retired = candidate.LoadContextWeakReference;
        Stopwatch? cookClock = null;
        try
        {
            using var imageCook = threeSceneFile is null ? null : new ThreeImageCook(threeSceneFile);
            using var addonCook = threeSceneFile is null ? null : new ThreeAssetCook(threeSceneFile);
#if SHADER_DEVELOPMENT_WORKER
            // A material request started beside the post request compiles in parallel, then
            // loads its module only after the post worker has bound the shared declaration.
            if (kind != ShaderDevelopmentKind.Color) request.Declaration?.WaitForPost(cancellation);
#endif
            var stage = Stopwatch.StartNew(); var module = candidate.RequireModule<IShaderDevelopmentModule>();
#if SHADER_DEVELOPMENT_WORKER
            if (request.Declaration is { } declarationOwner && threeSceneFile is not null)
                sharedDeclaration = declarationOwner.Bind(module, live.GetCompiledSource(compile.SourceSha256),
                    file, kind == ShaderDevelopmentKind.Color);
#endif
            if (module is ISkeletonPostProcessing or ISkeletonSceneComposition)
            {
                if (kind != ShaderDevelopmentKind.Color)
                    throw new RenderContractException("SKELETON_POST_MODULE", "Declare ISkeletonPostProcessing in PostModule.");
                if (module is ISkeletonShaderTargets || module is ISkeletonPostProcessing and ISkeletonSceneComposition)
                    throw new RenderContractException("SKELETON_POST_CONFIG_CONFLICT", "Select one post configuration interface.");
            }
            if (module is ISkeletonRenderBudget && kind != ShaderDevelopmentKind.Color)
                throw new RenderContractException("SKELETON_RENDER_BUDGET_MODULE", "Declare ISkeletonRenderBudget in PostModule.");
            if (module is ISkeletonAntialiasing && kind != ShaderDevelopmentKind.Color)
                throw new RenderContractException("SKELETON_FXAA_MODULE", "Declare ISkeletonAntialiasing in PostModule.");
            if (module is ISkeletonMultisampling && kind != ShaderDevelopmentKind.Color)
                throw new RenderContractException("SKELETON_MSAA_MODULE", "Declare ISkeletonMultisampling in PostModule.");
            if (module is ISkeletonHdrColor && kind != ShaderDevelopmentKind.Color)
                throw new RenderContractException("SKELETON_HDR_COLOR_MODULE", "Declare ISkeletonHdrColor in PostModule.");
            if (module is ISkeletonMaterialPrograms named)
            {
                if (kind != ShaderDevelopmentKind.Material)
                    throw new RenderContractException("SKELETON_MATERIAL_MODULE", "Declare named programs in MaterialModule.");
                if (module is ISkeletonVertexMaterial ||
                    module.GetType().GetInterfaceMap(typeof(IShaderDevelopmentModule)).TargetMethods[0].DeclaringType != typeof(ISkeletonMaterialPrograms))
                    throw new RenderContractException("AUTHOR_MATERIAL_FORM_CONFLICT", "Use BuildMaterialPrograms alone, with optional vertices on each program.");
                if (module is ISkeletonShaderTargets)
                    throw new RenderContractException("SKELETON_TARGET_MODULE", "Declare skeleton targets in PostModule.");
                var declarations = named.BuildMaterialPrograms();
                int count = declarations?.Count ?? 0;
                MaterialProgramLibrary.ValidateCapacity(count, count, materialBudget);
                authorMs = stage.Elapsed.TotalMilliseconds; stage.Restart(); cookClock = stage;
                BeginCook();
                var programs = new AuthorMaterialProgram[count];
                var control = new Dictionary<string, ShaderGlslControlInspection>(StringComparer.Ordinal);
                var diagnostics = new List<RenderLiveDiagnostic>(compile.Diagnostics);
                if (addonCook is not null) diagnostics.AddRange(addonCook.Notices);
                for (int i = 0; i < programs.Length; i++)
                {
                    var declaration = declarations![i];
                    if (declaration?.Fragment is null)
                        throw new RenderContractException("SHADER_DEV_PROGRAM_REQUIRED", $"Named material declaration {i} requires a fragment.");
                    AuthorShaderComposition.ValidateSkeletonMaterialShadows(declaration.Fragment, declaration.Id);
#if SHADER_DEVELOPMENT_WORKER
                    RejectExplicitNativeNonfinite(declaration.Fragment, file);
                    if (declaration.Vertex is { } namedVertex) RejectExplicitNativeNonfinite(namedVertex, file);
#endif
                    // CookMaterial adds variants only for lit GLSL. The renderer keeps the
                    // original variant for scenes without additional Forward lights.
                    var raster = declaration.CookFacingNormals ? new ForwardRasterState { Side = ForwardSide.Double } : default;
                    string? label = declaration.AuthorMaterialLabel;
                    MaterialCookProduct cooked;
                    try
                    {
                        cooked = cooker.CookMaterial(declaration.Fragment, raster, sceneLighting: true, localShadows: true,
                            vertex: declaration.Vertex, cancellation: cancellation, screenData: false,
                            authorMaterial: label ?? $"material '{declaration.Id}' in ThreeScene.cs");
                    }
                    catch (ShaderBuildException error) when (label is not null && error.Diagnostic.Code.StartsWith("SHADER_GLSL_", StringComparison.Ordinal))
                    {
                        throw new ShaderBuildException(error.Diagnostic with { Message = $"{label}: {error.Diagnostic.Message}" });
                    }
                    var package = cooked.Package;
                    if (ShadowDepthNotice(package, declaration.Id) is { } namedNotice) diagnostics.Add(namedNotice);
                    var warnings = declaration.Fragment.AuthoringWarnings;
                    if (label is not null && declaration.Vertex is { } vertexWithWarnings)
                        warnings = [.. warnings, .. vertexWithWarnings.AuthoringWarnings];
                    diagnostics.AddRange(warnings.Where(d => d.Severity == "warning" && ShaderAuthoringInspection.IsControlDiagnostic(d))
                        .Distinct().Select(d => AuthoringWarning(label is null ? d : d with { Message = $"{label}: {d.Message}" }, file)));
                    string subject = label ?? declaration.Id;
                    if (cooked.FragmentGlslControl is { } fragmentControl) control.TryAdd(subject + "/fragment", fragmentControl);
                    if (cooked.VertexGlslControl is { } vertexControl) control.TryAdd(subject + "/vertex", vertexControl);
#if SHADER_DEVELOPMENT_WORKER
                    package = package.WithDevelopmentSource(declaration.Fragment, declaration.Vertex);
#endif
                    programs[i] = new(declaration.Id, package, declaration.MaterialIds?.ToArray(),
                        declaration.InitialUniforms?.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal));
                }
                RememberCook();
                cookMs = stage.Elapsed.TotalMilliseconds;
                return new(id, file, true, null, diagnostics.ToArray(), compile.SourceSha256, Timing(), null, null, retired)
                    { SkeletonMaterials = programs, GlslControl = control, SourceBytesSha256 = compile.SingleSourceBytesSha256,
#if SHADER_DEVELOPMENT_WORKER
                        ThreePrograms = (module as IDevelopmentThreePrograms)?.Recipes,
#endif
                        ThreeImageInputs = imageCook?.Hashes, ThreeAddonInputs = addonCook?.Hashes };
            }
            ShaderProgram? vertex = null;
            if (module is ISkeletonVertexMaterial withVertex)
            {
                if (kind != ShaderDevelopmentKind.Material) throw new RenderContractException("SKELETON_VERTEX_MODULE", "Declare the vertex program in MaterialModule.");
                vertex = withVertex.BuildVertex() ?? throw new RenderContractException("SHADER_DEV_VERTEX_REQUIRED");
            }
            var shader = (vertex is not null ? ((ISkeletonVertexMaterial)module).BuildShader(vertex) : module.BuildShader())
                ?? throw new InvalidOperationException("SHADER_DEV_PROGRAM_REQUIRED");
            if (skeletonMaterial)
                AuthorShaderComposition.ValidateSkeletonMaterialShadows(shader, shader.EntryPoint);
#if SHADER_DEVELOPMENT_WORKER
            RejectExplicitNativeNonfinite(shader,file);
#endif
            authorMs = stage.Elapsed.TotalMilliseconds; stage.Restart(); cookClock = stage;
            BeginCook();
            PostShaderPackage? color = null; MaterialShaderPackage? material = null;
            ColorPipelinePlan? targets = null;
            var shaderControl = new Dictionary<string, ShaderGlslControlInspection>(StringComparer.Ordinal);
            if (ShaderAuthoringInspection.InspectGlslControl(shader) is { } shaderReport)
                shaderControl.Add(kind == ShaderDevelopmentKind.Color ? "post" : "fragment", shaderReport);
            if (vertex is not null && ShaderAuthoringInspection.InspectGlslControl(vertex) is { } vertexReport)
                shaderControl.Add("vertex", vertexReport);
            if (kind == ShaderDevelopmentKind.Color) color = cooker.Cook(shader, RenderShaderKind.Color, cancellation).Package;
            else
            {
                material = cooker.CookMaterial(shader, vertex, cancellation, screenData).Package;
#if SHADER_DEVELOPMENT_WORKER
                material = material.WithDevelopmentSource(shader, vertex);
#endif
            }
            var passNotices = new List<RenderLiveDiagnostic>();
            cooker.ObserveGlslControl = (program, control) =>
            {
                string subject = $"pass/{program.EntryPoint}/{program.IrSha256[..8]}/{control.PreferRuntimeBranches}";
                if (shaderControl.TryAdd(subject, control))
                    passNotices.AddRange(program.AuthoringWarnings.Where(d => d.Severity == "warning").Select(d => AuthoringWarning(d, file)));
            };
            RenderBudgetPolicy? budget = null;
            if (module is ISkeletonRenderBudget declared)
                budget = declared.RenderBudget ?? throw new RenderContractException("SKELETON_RENDER_BUDGET_REQUIRED",
                    "ISkeletonRenderBudget.RenderBudget returned null. Return new RenderBudgetPolicy(nativeBytes, inputBytes).");
            if (budget is not null && Engine.Three.THREE.CurrentDataBudget?.ThreeCapabilities is { } profileLimits)
                budget = budget with { ThreeCapabilities = profileLimits };
            var msaa = (module as ISkeletonMultisampling)?.Msaa ?? RenderMsaaSamples.Disabled;
            var hdrColor = (module as ISkeletonHdrColor)?.HdrColor ?? RenderHdrColorFormat.Rgba32Float;
            bool enableFxaa = (module as ISkeletonAntialiasing)?.EnableFxaa ?? (msaa==RenderMsaaSamples.Disabled);
            if (module is ISkeletonSceneComposition sceneComposition)
                targets = AuthorShaderComposition.BuildScenePostPlan(color!, cooker, sceneComposition.PostSettings,
                    sceneComposition.ConfigureScene, budget, enableFxaa, msaa, hdrColor);
            else if (module is ISkeletonPostProcessing postProcessing)
            {
                StaticTextureFactoryAnalysis? factories = null;
                var nextProofs = new Dictionary<string, string?>(StringComparer.Ordinal);
                Dictionary<string, string?>? previousProofs = null;
                if (acceptedPost is not null) staticTextureProofs.TryGetValue(acceptedPost, out previousProofs);
                bool ApproveReuse(string texture, Func<float[]> factory, bool declarationMatches)
                {
                    factories ??= new(live.GetCompiledSource(compile.SourceSha256), candidate);
                    var proof = factories.Inspect(factory);
                    nextProofs[texture] = proof.Hash;
                    if (previousProofs is null || !previousProofs.TryGetValue(texture, out string? previousHash))
                    {
                        if (declarationMatches) rebuiltStaticDataTextures[texture] = "Accepted factory dependencies unavailable";
                        return false;
                    }
                    if (declarationMatches && proof.Hash is not null && proof.Hash == previousHash) return true;
                    rebuiltStaticDataTextures[texture] = !declarationMatches ? "Construction key or texture declaration changed"
                        : proof.Hash is null ? $"Factory dependencies unresolved: {proof.Reason}"
                        : previousHash is null ? "Accepted factory dependencies unresolved"
                        : $"Factory dependencies changed: {proof.Reason}";
                    return false;
                }
                StaticTextureStartupCache? startupTextures = null;
                if (id == 1 && profile == ShaderCookProfile.ProductParityIteration &&
                    Environment.GetEnvironmentVariable("SKELETON_DEV_DATA_TEXTURE_CACHE") is { Length: > 0 } textureDirectory &&
                    Environment.GetEnvironmentVariable("SKELETON_DEV_SDK_ID") is { Length: 64 } sdkId)
                    startupTextures = new(textureDirectory, Path.Combine(output, "validated-texels"), sdkId);
                targets = AuthorShaderComposition.BuildDevelopmentPostPlan(color!, cooker, postProcessing.PostSettings,
                    colors =>
                    {
                        if (startupTextures is not null)
                            colors.LoadStaticDataTexture = (request, factory) =>
                            {
                                factories ??= new(live.GetCompiledSource(compile.SourceSha256), candidate);
                                return startupTextures.Restore(request, factory, factories.Inspect(factory).Hash);
                            };
                        long started = Stopwatch.GetTimestamp();
                        try { return postProcessing.ConfigurePost(colors, cooker); }
                        finally
                        {
                            colors.LoadStaticDataTexture = null;
                            configurePostMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                            reusedDataTexturePayloads = colors.DataTexturePayloadHits;
                            dataTextureValidationMs = colors.DataTextureValidationMilliseconds;
                            dataTexturePayloadMs = colors.DataTexturePayloadMilliseconds;
                        }
                    }, budget, enableFxaa, msaa, hdrColor, acceptedPost, ApproveReuse, out reusedStaticDataTextures);
                if (startupTextures is not null && Environment.GetEnvironmentVariable("ENGINE_BUILD_TIMING") == "1")
                    Console.WriteLine(FormattableString.Invariant($"GAME_DEV_STARTUP_DATA_TEXTURE hits={startupTextures.Hits} generated={startupTextures.Generated} factoryMs={startupTextures.FactoryMilliseconds:F3}"));
                if (nextProofs.Count != 0) staticTextureProofs.Add(targets, nextProofs);
            }
            else if (module is ISkeletonShaderTargets skeleton)
            {
                if (color is null) throw new RenderContractException("SKELETON_TARGET_MODULE", "Declare skeleton targets in PostModule.");
                targets = AuthorShaderComposition.BuildPlan(color, null, builder => skeleton.ConfigureTargets(builder,
                    program => cooker.Cook(program, RenderShaderKind.Compute, cancellation).Package), budget, enableFxaa, msaa, hdrColor);
            }
            else if (budget is not null || !enableFxaa || msaa!=RenderMsaaSamples.Disabled || hdrColor!=RenderHdrColorFormat.Rgba32Float)
                targets = AuthorShaderComposition.BuildPlan(color!, null, null, budget, enableFxaa, msaa, hdrColor);
            var deferredDefault = targets?.Deferred?.DefaultGeometry is { } geometry
                ? cooker.CookMaterial(geometry.Fragment, geometry.Vertex, cancellation).Package : null;
            RememberCook();
            cookMs = stage.Elapsed.TotalMilliseconds;
            var notices=shader.AuthoringWarnings.Where(d => d.Severity == "warning").Select(d => AuthoringWarning(d, file));
            if (ShadowDepthNotice(material) is { } notice) notices = notices.Append(notice);
#if SHADER_DEVELOPMENT_WORKER
            if (imageCook?.Hashes.Count > 0 || addonCook?.Hashes.Count > 0)
                request.Declaration?.RequireAssetReplay();
#endif
            return new(id, file, true, null, [..compile.Diagnostics,..notices,..passNotices.Distinct(), ..(addonCook?.Notices ?? [])], compile.SourceSha256, Timing(), color, material, retired)
                { SkeletonTargets = targets, SkeletonDeferredDefault = deferredDefault, GlslControl = shaderControl, SourceBytesSha256 = compile.SingleSourceBytesSha256,
                    ThreeImageInputs = imageCook?.Hashes,
                    ThreeAddonInputs = addonCook?.Hashes,
                    ThreeAssets = addonCook?.Snapshot is { IsEmpty: false } snapshot ? snapshot : null,
#if SHADER_DEVELOPMENT_WORKER
                    AuthoringNodes = shader.Nodes, CompilerEntries = cooker.InspectCompilerTimings().TakeLast((int)Math.Min(256, cooker.CompilerCompletions - previousCompilerCount)).ToArray(),
                    MaterialPackageCheckMilliseconds = kind == ShaderDevelopmentKind.Material && cooker.PersistentCacheHits == disk && cooker.CacheHits == memory ? cooker.DevelopmentMaterialPackageCheckMilliseconds : 0
#endif
                };
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException and not OperationCanceledException)
        {
            if (cookClock is not null) cookMs = cookClock.Elapsed.TotalMilliseconds;
            var trace = new StackTrace(error, true); var frames = trace.GetFrames();
            // Prefer the module file, then the deepest frame in any author C# file beside it (ThreeScene.cs and companions).
            string authorRoot = Path.GetDirectoryName(file) + Path.DirectorySeparatorChar;
            var location = frames?.FirstOrDefault(f =>
                f.GetFileName() is { } source && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(source), file))
                ?? frames?.FirstOrDefault(f => f.GetFileName() is { } source && f.GetFileLineNumber() > 0 &&
                    Path.GetFullPath(source).StartsWith(authorRoot, StringComparison.OrdinalIgnoreCase));
            var shader = (error as ShaderBuildException)?.Diagnostic;
            var contract = error as RenderContractException;
            var origin = shader?.Source ?? contract?.ShaderSource ?? error.Data[nameof(ShaderSourceSpan)] as ShaderSourceSpan;
            var diagnostic = new RenderLiveDiagnostic(shader?.Code ?? contract?.Code ?? "SHADER_DEV_PREPARE_FAILED", "Error",
                shader?.NodeId is { } node ? error.Message + " (node " + node + ")" : error.Message,
                NormalizeLocation(origin?.File ?? location?.GetFileName(),file),
                origin?.Line ?? location?.GetFileLineNumber() ?? 0,
                origin?.Column ?? location?.GetFileColumnNumber() ?? 0)
            {
                Hint = shader?.Hint ?? (threeSceneFile is null ? contract?.Hint : ThreeDrawHint(contract))
            };
            return new(id, file, false, diagnostic.Code, [.. compile.Diagnostics, diagnostic], compile.SourceSha256, Timing(), null, null, retired);
        }
        finally { cooker.ObserveGlslControl = null; }
    }

    private static string? ThreeDrawHint(RenderContractException? contract)
    {
        if (contract?.Code == "THREE_SAMPLER_ORDER" && contract.Message.Contains("feedback loop"))
            return "If the same quad runs twice, start with one update per frame. Sample prev.texture, draw to dst, then swap (prev, dst) and update the sampler.";
        return contract?.Hint ?? contract?.Code switch
        {
            "DEVICE_BUDGET_INPUT" => Engine.Three.THREE.DataBudgetHint,
            "THREE_TARGET_COUNT" or "THREE_GLSL3_OUTPUT" =>
                "For MRT, use two to four layout(location = i) out vec4 and set WebGLRenderTarget count to match; otherwise give each draw its own ShaderMaterial and bind that output's texture in the next pass.",
            "THREE_TARGET_SWAP" or "THREE_TARGET_SWAP_LAYOUT" or "THREE_TARGET_FEEDBACK" =>
                "Use two matching targets. Sample prev.texture, draw to dst, then swap (prev, dst) and update the sampler.",
            "THREE_TARGET_LOAD" =>
                "Move the copy after both scene draws, or copy to a separate target and composite into a third target with THREE.FullScreenQuad.",
            _ => null
        };
    }

    private static RenderLiveDiagnostic ThreeCompilerHint(RenderLiveDiagnostic diagnostic)
    {
        if (diagnostic.Hint is not null || diagnostic.Code is not ("CS1061" or "CS0117" or "CS0426" or "CS0246" or "CS1729"))
            return diagnostic;
        string? hint = diagnostic.Message switch
        {
            var m when m.Contains("'GPUComputationRenderer'") => "Use THREE.FullScreenQuad with two WebGLRenderTargets before the first scene draw. See docs/threejs-reference.md#fullscreen-passes-and-feedback.",
            var m when m.Contains("'addUpdateRange'") && m.Contains("BufferAttribute") => "Edit the array and set needsUpdate = true to upload the entire attribute.",
            var m when m.Contains("'onBeforeCompile'") => "Set vertexShader and fragmentShader on a THREE.ShaderMaterial in Create().",
            var m when m.Contains("'fromScene'") && m.Contains("PMREMGenerator") => "Use CubeCamera.update for scene capture or fromEquirectangular for HDR input.",
            var m when m.Contains("WebGLRenderer") && (m.Contains("'getContext'") || m.Contains("'readRenderTargetPixels'")) =>
                "For GPU processing, sample target.texture in a ShaderMaterial. For a file, use the product --capture and --out options.",
            var m when m.Contains("'samples'") && m.Contains("WebGLRenderTargetOptions") =>
                "Omit samples and apply FXAA with new ShaderPass(PostShaders.FXAAShader) before OutputPass.",
            var m when m.Contains("'Camera'") && m.Contains("'THREE'") => "Choose THREE.PerspectiveCamera or THREE.OrthographicCamera.",
            var m when m.Contains("'Frustum'") && m.Contains("'THREE'") => "Use renderer culling or test bounds in your own scene code.",
            var m when m.Contains("'Plane'") && m.Contains("'THREE'") => "For a mirror use Engine.Three.Addons.Reflector. For plane math store a unit normal and a signed offset.",
            var m when m.Contains("'AlwaysDepth'") && m.Contains("'THREE'") => "For an overlay set depthTest and depthWrite to false. This does not write depth.",
            var m when m.Contains("'DataUtils'") && m.Contains("'THREE'") => "For binary16 storage use System.BitConverter.HalfToUInt16Bits and UInt16BitsToHalf.",
            var m when m.Contains("'THREE.Texture'") => "Use THREE.DataTexture for pixel arrays or THREE.TextureLoader for image files.",
            var m when m.Contains("'SimplexNoise'") => "Generate a noise table in C# and upload it as a THREE.DataTexture.",
            _ => null
        };
        return hint is null ? diagnostic : diagnostic with { Hint = hint };
    }

    private RenderLiveDiagnostic? ShadowDepthNotice(MaterialShaderPackage? package, string? program = null)
    {
        var warning = package?.ShadowDepthDiagnostic;
        return warning is null ? null : new(warning.Code, "Warning",
            program is null ? warning.Message : $"Program '{program}': {warning.Message}", file, 0, 0) { Hint = warning.Hint };
    }

#if SHADER_DEVELOPMENT_WORKER
    // A literal NaN/Inf used as an operand need not propagate through floating-point
    // operations on Vulkan. Flag this precisely recognizable case before GPU proof;
    // other native expressions still require the complete existing finite check.
    private static void RejectExplicitNativeNonfinite(ShaderProgram shader,string sourceFile)
    {
        var nodes=shader.Nodes;
        foreach(var function in shader.NativeFunctions)
        {
            var node=nodes.FirstOrDefault(n=>n.Operation=="Native"&&n.Name==function.Name);
            if(node is null)continue;
            var match=System.Text.RegularExpressions.Regex.Match(function.Expression,
                @"^\s*asfloat\s*\(\s*(?<bits>0[xX][0-9a-fA-F]+|[0-9]+)[uU]?\s*\)\s*$",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if(!match.Success)continue;
            string literal=match.Groups["bits"].Value;
            bool hex=literal.StartsWith("0x",StringComparison.OrdinalIgnoreCase);
            if(!uint.TryParse(hex?literal[2..]:literal,hex?System.Globalization.NumberStyles.AllowHexSpecifier:System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out uint bits)||(bits&0x7f800000u)!=0x7f800000u)continue;
            throw new ShaderBuildException(new ShaderDiagnostic("SHADER_DEV_NATIVE_NONFINITE_LITERAL","Error",
                "Native function '"+function.Name+"' explicitly creates NaN or infinity; subsequent GPU floating-point results are not reliable for candidate validation.",
                node.Id,function.Source??(node.Source.File=="<constructed>"?new ShaderSourceSpan(sourceFile):node.Source),Actual:literal,
                Hint:"Use finite inputs and operations. This diagnostic covers only literal asfloat bit patterns; other native expressions still need validation."));
        }
    }
#endif

    private static RenderLiveDiagnostic AuthoringWarning(ShaderDiagnostic diagnostic, string file)
        => new(diagnostic.Code, "Warning", diagnostic.Message, NormalizeLocation(diagnostic.Source?.File, file),
            diagnostic.Source?.Line ?? 0, diagnostic.Source?.Column ?? 0)
        { Hint = ShaderAuthoringInspection.IsControlDiagnostic(diagnostic) ? diagnostic.Hint : null };

    private static string NormalizeLocation(string? path,string configuredFile)
    {
        if (string.IsNullOrWhiteSpace(path)) return configuredFile;
        try { if (Path.IsPathFullyQualified(path) && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path), configuredFile)) return configuredFile; }
        catch (ArgumentException) { }
        return path;
    }

    public void Dispose()
    {
        lock (stateGate)
        {
            if (disposed != 0) return;
            disposed = 1;
            while (applying) Monitor.Wait(stateGate);
            requests.CompleteAdding();
        }
        worker.Join(); requests.Dispose();
    }
}
