using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record ShaderCookProduct(PostShaderPackage Package, string DependencyKey, bool CacheHit)
{
    public ShaderGlslControlInspection? GlslControl { get; init; }
}
public sealed record MaterialCookProduct(MaterialShaderPackage Package, string DependencyKey, bool CacheHit)
{
    public ShaderGlslControlInspection? FragmentGlslControl { get; init; }
    public ShaderGlslControlInspection? VertexGlslControl { get; init; }
}

/// <summary>Explicit development tool. Owned Runtime packages and Shipping never construct or depend on this service.</summary>
public sealed partial class ShaderDevelopmentCooker : IDisposable
{
    public const int MaximumEntries = 32;
    public const long MaximumCacheBytes = 64 * 1024 * 1024;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly string engineRoot, outputRoot;
    private readonly Dictionary<string, Dictionary<string, byte[]>> postCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, byte[]>> materialCache = new(StringComparer.Ordinal);
    private int attempt;
    private readonly bool declarationOnly;
    internal Action<ShaderProgram, ShaderGlslControlInspection>? ObserveGlslControl { get; set; }
#if SHADER_DEVELOPMENT_WORKER
    private IShaderDevelopmentCompiler? developmentCompiler;
    private DevelopmentStageCache? stages;
    public int DevelopmentStageHits => stages?.Hits ?? 0;
    public double DevelopmentMaterialPackageCheckMilliseconds { get; private set; }
#endif
    public ShaderCookCacheBudget CacheBudget {get;}=ShaderCookCacheBudget.Compatibility;
    private bool BudgetedCache {get;}
    private bool FlowCompatibilityLimits {get;}
    public int CacheRetirements {get;private set;}
    private ShaderDevelopmentCooker() {engineRoot="";outputRoot="";declarationOnly=true;}
    /// <summary>Own public Shader IR and graph handles without loading files, compiling or creating GPU products.</summary>
    public static ShaderDevelopmentCooker CreateDeclarationCapture() => new();
    public int CookCount { get; private set; }
    public int CacheHits { get; private set; }
    public long CacheBytes { get; private set; }
    public ShaderDevelopmentCooker(string engineRoot, string outputDirectory, string? persistentCacheDirectory = null)
        : this(engineRoot, outputDirectory, persistentCacheDirectory, ShaderCookReflectionEncoding.CompilerJson) { }
    /// <summary>Opt in to full-information compact Reflection products. Existing calls retain exact compiler JSON bytes.</summary>
    public ShaderDevelopmentCooker(string engineRoot, string outputDirectory, string? persistentCacheDirectory,
        ShaderCookReflectionEncoding reflectionEncoding):this(engineRoot,outputDirectory,persistentCacheDirectory,reflectionEncoding,null) {}
    public ShaderDevelopmentCooker(string engineRoot,string outputDirectory,string? persistentCacheDirectory,ShaderCookReflectionEncoding reflectionEncoding,ShaderCookCacheBudget? cacheBudget)
        :this(engineRoot,outputDirectory,persistentCacheDirectory,reflectionEncoding,cacheBudget,ShaderCookProfile.Standard) {}
    /// <summary>Iteration selects non-releasable low-optimization Shader products.</summary>
    public ShaderDevelopmentCooker(string engineRoot,string outputDirectory,string? persistentCacheDirectory,ShaderCookReflectionEncoding reflectionEncoding,ShaderCookCacheBudget? cacheBudget,ShaderCookProfile profile)
    {
        bool flowBudget=cacheBudget is null&&persistentCacheDirectory is not null&&Environment.GetEnvironmentVariable("ENGINE_SHADER_CACHE_FILE_BYTES") is not null;
        cacheBudget=ResolveFlowCacheBudget(cacheBudget,persistentCacheDirectory);
        if(flowBudget)
        {
            string? flowDirectory=Environment.GetEnvironmentVariable("ENGINE_SHADER_CACHE_DIRECTORY");
            if(string.IsNullOrWhiteSpace(flowDirectory))throw new RenderContractException("AUTHORING_CACHE_BUDGET_POLICY","Explicit flow cache directory required.");
            persistentCacheDirectory=Path.GetFullPath(flowDirectory);
        }
        CacheBudget=cacheBudget??ShaderCookCacheBudget.Compatibility;BudgetedCache=cacheBudget is not null;FlowCompatibilityLimits=flowBudget;
        if (!Enum.IsDefined(profile)) throw new RenderContractException("AUTHORING_SHADER_PROFILE");
        Profile=profile;
#if SHADER_DEVELOPMENT_WORKER
        if (profile == ShaderCookProfile.ProductParityIteration)
            stages = new(Math.Min(32L << 20, CacheBudget.MemoryBytes / 16));
#endif
        if (!Enum.IsDefined(reflectionEncoding)) throw new RenderContractException("AUTHORING_REFLECTION_ENCODING");
        ReflectionEncoding = reflectionEncoding;
        this.engineRoot = Path.GetFullPath(engineRoot); outputRoot = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(outputRoot) || File.Exists(outputRoot)) throw new RenderContractException("SHADER_OUTPUT_EXISTS", "Choose a new output directory for each Cook generation; retain the accepted generation and retry with a new path.");
        Directory.CreateDirectory(outputRoot);
        if (persistentCacheDirectory is not null) persistentCache = new(persistentCacheDirectory, CookRecipe,CacheBudget,BudgetedCache&&!FlowCompatibilityLimits,BudgetedCache);
    }
    private void Own()
    { if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD"); ObjectDisposedException.ThrowIf(disposed, this); }
    /// <summary>Start another development job without releasing the verified toolchain. Already returned packages remain owned.</summary>
    public void BeginJob()
    {
        Own(); using var measurement = MeasureCpu(CookCpuStage.BeginJob);
        postCache.Clear(); materialCache.Clear(); gBufferCache.Clear(); gBufferLightingCache.Clear(); CacheBytes = 0; restoredCookCache = null;
        validatedCookPackages.Clear(); validatedCookPackageBytes = 0;
        largestThreePackage = default;
        dependencyReceipts.Clear(); dependencyPayloadBytes = 0;
        startupMaterialDependencies = null;
    }
#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Attach an iteration-only transport after warming the verified toolchain, before the first Cook.</summary>
    public void SetDevelopmentCompiler(IShaderDevelopmentCompiler value)
    {
        Own(); ArgumentNullException.ThrowIfNull(value);
        if (Profile != ShaderCookProfile.Iteration || compilerSnapshot is null || CookCount != 0 || developmentCompiler is not null)
            throw new RenderContractException("SHADER_DEV_COMPILER_STATE");
        developmentCompiler = value;
    }
#endif
    public ShaderCookProduct Cook(RenderShaderDefinition shader, CancellationToken cancellation = default)
        => Cook(shader.Program, shader.Kind, cancellation,shader.Samples.Values.Any(s=>s.IsNarrowFloat));
    public ShaderCookProduct Cook(RenderShaderDefinition shader,RenderBufferFormat outputFormat,CancellationToken cancellation=default)
    {
        if(shader.Kind!=RenderShaderKind.Compute||!Enum.IsDefined(outputFormat))throw new RenderContractException("RENDER_BUFFER_FORMAT");
        if(shader.Program.ComputePairOutputs is not null&&outputFormat!=RenderBufferFormat.Rgba32Float)throw new RenderContractException("RENDER_COMPUTE_PAIR_FORMAT");
        var program = shader.Program;
        if (outputFormat == RenderBufferFormat.Rgba16Float)
            program = program.WithNumericTextures(program.Resources, NumericTextureStorage.Layout(outputFormat));
        return Cook(program,shader.Kind,cancellation,(outputFormat is RenderBufferFormat.R32Float or RenderBufferFormat.Rg32Float)||shader.Samples.Values.Any(s=>s.IsNarrowFloat));
    }
    /// <summary>Cook a numerical Compute program for the destination's full storage layout.</summary>
    public ShaderCookProduct Cook(RenderShaderDefinition shader, RenderStorageBuffer output, CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.NumericLayout.IsExtended) return Cook(shader,output.Format,cancellation);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("RENDER_BUFFER_FORMAT");
        var program = shader.Program.WithNumericTextures(shader.Program.Resources,output.NumericLayout);
        return Cook(program,shader.Kind,cancellation,shader.Samples.Values.Any(s=>s.IsNarrowFloat));
    }
    public ShaderCookProduct Cook(ShaderProgram program, RenderShaderKind kind, CancellationToken cancellation = default,bool packedBuffers=false)
    {
        try { return CookPost(program, kind, cancellation, packedBuffers); }
        catch (Exception error) when (program.CanExpand && ShaderProductLimits.NeedsLargerFile(error))
        {
            // A small graph can generate a large product. Recompute all hashes under the extended IR contract.
            return CookPost(program.ExpandForCook(), kind, cancellation, packedBuffers);
        }
    }

    private ShaderCookProduct CookPost(ShaderProgram program, RenderShaderKind kind, CancellationToken cancellation, bool packedBuffers)
    {
        Own(); cancellation.ThrowIfCancellationRequested();
        string? subject = CacheBudget.IsThreeScene ? $"pass '{program.EntryPoint}' in ThreeScene.cs" : null;
        int? threeProductBytes = CacheBudget.HasThreeDevice ? CacheBudget.FileBytes : null;
        var control = ShaderAuthoringInspection.InspectGlslControl(program);
        if (control is not null) ObserveGlslControl?.Invoke(program, control);
        ShaderCookProduct Product(PostShaderPackage package, string key, bool cacheHit)
            => new(package, key, cacheHit) { GlslControl = control };
        if (declarationOnly)
        {
            if (packedBuffers && kind is not (RenderShaderKind.Color or RenderShaderKind.Compute))
                throw new RenderContractException("AUTHORING_PACKED_BUFFER_KIND");
            var declaration = PostShaderPackage.Capture(program, kind, packedBuffers);
            return Product(declaration, program.IrSha256, false);
        }
        ShaderCookDependencyReceipt dependency;
        using (MeasureCpu(CookCpuStage.Dependency))
            dependency = ResolvePostDependency(program, kind, packedBuffers);
        string sourceHash = dependency.SourceSha256, key = dependency.DependencyKey, abi = dependency.BindingAbi;
        if (postCache.TryGetValue(key, out var files))
        {
            var owned = LoadOrReuseCookPackage("post", key, files, PostShaderPackage.LoadFiles,
                p => p.Manifest.IrSha256 == program.IrSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == abi);
            CacheHits++; return Product(owned, key, true);
        }
        if (TryRestoredCookCache("post", key, postCache, PostShaderPackage.LoadFiles,
            p => p.Manifest.IrSha256 == program.IrSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == abi,
            p => p.ExportFiles(), out PostShaderPackage? reused, subject))
            return Product(reused!, key, true);
        Capacity(subject); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("post", key, files => Profile == ShaderCookProfile.ProductParityIteration
                ? PostShaderPackage.LoadFilesForCook(files, program, dependency) : PostShaderPackage.LoadFiles(files),
            p => p.Manifest.IrSha256 == program.IrSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == abi,
            out PostShaderPackage? restored, ProductCacheFileBytes(program)))
        { files = ExportCookProduct(restored!, p => p.ExportFiles()); Store(postCache, key, files, subject); RetainCookPackage("post", key, restored!, files); return Product(restored!, key, true); }
        string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        PostShaderPackage package;
        using (MeasureCpu(CookCpuStage.ColdCook))
            package = CookPostCore(program, kind, engineRoot, output, cancellation, compiler, CompilerStarted, CompilerCompleted,packedBuffers, ReflectionEncoding, dependency.ScalarBuffers,Profile
#if SHADER_DEVELOPMENT_WORKER
                ,developmentCompiler, stages
#endif
                , spirvPostprocessed: RecordSpirvPostprocess, threeProductBytes: threeProductBytes, subject: subject);
        files = ExportCookProduct(package, p => p.ExportFiles()); Store(postCache, key, files, subject); PublishProductPersistent("post", key, files, ProductCacheFileBytes(program)); CookCount++; return Product(package, key, false);
    }
    public MaterialCookProduct CookMaterial(ShaderProgram fragment, ShaderProgram? vertex = null, CancellationToken cancellation = default,bool screenData=false)
        => CookMaterial(fragment, default(ForwardRasterState), vertex, cancellation, screenData);

    /// <summary>Depth-pass Cook policy for authored cutouts. Opaque products and legacy Cook are unchanged.</summary>
    public ShadowDepthMode ShadowDepth { get; init; }

    /// <summary>Wrapper used by the Windows Forward scene-light products that receive cascades.</summary>
    public ColorShadowReceiver ColorShadowReceiver { get; init; } = ColorShadowReceiver.SelectedCascade;

    /// <summary>Cook a coverage-only color depth fragment for eligible authored cutouts.</summary>
    public bool CookColorDepthCoverage { get; init; }

    /// <summary>Cook the additional normal-oriented products needed by a Back or Double lit GLSL material.</summary>
    public MaterialCookProduct CookMaterial(ShaderProgram fragment, ForwardRasterState rasterState, ShaderProgram? vertex = null,
        CancellationToken cancellation = default, bool screenData = false)
        => CookMaterial(fragment, rasterState, false, vertex, cancellation, screenData);

    /// <summary>Include the additional scene-light products for a lit GLSL material when the scene declares lights.</summary>
    public MaterialCookProduct CookMaterial(ShaderProgram fragment, ForwardRasterState rasterState, bool sceneLighting, ShaderProgram? vertex = null,
        CancellationToken cancellation = default, bool screenData = false)
        => CookMaterial(fragment, rasterState, sceneLighting, false, vertex, cancellation, screenData);

    /// <summary>Include the point and spot shadow products when the material may receive local shadows.</summary>
    public MaterialCookProduct CookMaterial(ShaderProgram fragment, ForwardRasterState rasterState, bool sceneLighting, bool localShadows,
        ShaderProgram? vertex = null, CancellationToken cancellation = default, bool screenData = false)
        => CookMaterial(fragment, rasterState, sceneLighting, localShadows, vertex, cancellation, screenData, authorMaterial: null);

    internal MaterialCookProduct CookMaterial(ShaderProgram fragment, ForwardRasterState rasterState, bool sceneLighting,
        bool localShadows, ShaderProgram? vertex, CancellationToken cancellation, bool screenData, string? authorMaterial)
    {
        try { return CookMaterialProduct(fragment, rasterState, sceneLighting, localShadows, vertex, cancellation, screenData, authorMaterial); }
        catch (Exception error) when ((fragment.CanExpand || vertex?.CanExpand == true) && ShaderProductLimits.NeedsLargerFile(error))
        {
            return CookMaterialProduct(fragment.ExpandForCook(), rasterState, sceneLighting, localShadows,
                vertex?.ExpandForCook(), cancellation, screenData, authorMaterial);
        }
    }

    private MaterialCookProduct CookMaterialProduct(ShaderProgram fragment, ForwardRasterState rasterState, bool sceneLighting,
        bool localShadows, ShaderProgram? vertex, CancellationToken cancellation, bool screenData, string? authorMaterial)
    {
        Own(); cancellation.ThrowIfCancellationRequested();
        string? subject = CacheBudget.IsThreeScene ? authorMaterial ?? $"material '{fragment.EntryPoint}' in ThreeScene.cs" : null;
        int? threeProductBytes = CacheBudget.HasThreeDevice ? CacheBudget.FileBytes : null;
        MaterialCookProduct Product(MaterialShaderPackage package, string key, bool cacheHit)
            => new(package, key, cacheHit)
            {
                FragmentGlslControl = ShaderAuthoringInspection.InspectGlslControl(fragment),
                VertexGlslControl = vertex is null ? null : ShaderAuthoringInspection.InspectGlslControl(vertex)
            };
        bool facing = rasterState.UsesFacingNormals && MaterialShaderAuthoring.IsGlslLit(fragment);
        bool sceneLights = (sceneLighting || localShadows) && MaterialShaderAuthoring.IsGlslLit(fragment);
        localShadows &= sceneLights;
        if (!Enum.IsDefined(ShadowDepth)) throw new RenderContractException("MATERIAL_SHADOW_DEPTH_MODE");
        if (!Enum.IsDefined(ColorShadowReceiver)) throw new RenderContractException("MATERIAL_COLOR_SHADOW_RECEIVER");
        var shadowDepth = MaterialShaderAuthoring.CastsMaskedShadow(fragment) ? ShadowDepth : ShadowDepthMode.Legacy;
        if (shadowDepth == ShadowDepthMode.Legacy && fragment.SurfaceOutputs?.Raster is not null &&
            MaterialShaderAuthoring.CastsMaskedShadow(fragment))
            shadowDepth = ShadowDepthMode.Coverage;
        var receiver = localShadows ? ColorShadowReceiver : ColorShadowReceiver.Legacy;
        bool colorDepth = CookColorDepthCoverage && MaterialShaderAuthoring.CanCookColorDepthCoverage(fragment);
        if (declarationOnly)
        {
            vertex ??= MaterialShaderAuthoring.Vertex();
            return Product(MaterialShaderPackage.Capture(fragment, vertex, screenData), fragment.IrSha256, false);
        }
        ShaderCookDependencyReceipt dependency;
        bool fromStartup;
        using (MeasureCpu(CookCpuStage.Dependency))
        {
            vertex ??= MaterialShaderAuthoring.Vertex();
            dependency = ResolveMaterialDependency(fragment, vertex, screenData, facing, sceneLights,
                localShadows, shadowDepth, receiver, colorDepth, useStartupReceipt: true, out fromStartup);
        }
        string sourceHash = dependency.SourceSha256, key = dependency.DependencyKey;
        bool Matches(MaterialShaderPackage p) => p.Manifest.FragmentIrSha256 == fragment.IrSha256 &&
            p.Manifest.VertexIrSha256 == vertex.IrSha256 && p.Manifest.SourceSha256 == sourceHash &&
            p.Manifest.BindingAbi == dependency.BindingAbi && p.HasScreenData == screenData &&
            (p.Manifest.FacingSourceSha256 is not null) == facing && p.HasSceneLights == sceneLights && p.HasLocalShadows == localShadows;
        MaterialCookProduct KeepDiskProduct(MaterialShaderPackage product)
        {
            var exported = ExportCookProduct(product, p => p.ExportFiles());
            Store(materialCache, key, exported, subject);
            RetainCookPackage("material", key, product, exported);
            return Product(product, key, true);
        }
        if (fromStartup && !materialCache.ContainsKey(key))
        {
            Capacity(subject); cancellation.ThrowIfCancellationRequested();
            using var startup = MeasureCpu(CookCpuStage.StartupDependency);
            if (TryPersistent("material", key, MaterialShaderPackage.LoadFiles, p => Matches(p) &&
                p.Manifest.ShadowDepth == shadowDepth && p.Manifest.ColorShadowReceiver == receiver &&
                (p.Manifest.ColorDepthSourceSha256 is not null) == colorDepth,
                out MaterialShaderPackage? checkedProduct, ProductCacheFileBytes(fragment, vertex), requireMaterialValidation: true))
            {
                RetainDependency(dependency);
                return KeepDiskProduct(checkedProduct!);
            }
            // A missing entry or a broken receipt must regenerate the ordinary key.
            // The saved descriptor is never used to compile or publish anything new.
            using (MeasureCpu(CookCpuStage.Dependency))
                dependency = ResolveMaterialDependency(fragment, vertex, screenData, facing, sceneLights,
                    localShadows, shadowDepth, receiver, colorDepth, useStartupReceipt: false, out _);
            sourceHash = dependency.SourceSha256;
            key = dependency.DependencyKey;
        }
        if (materialCache.TryGetValue(key, out var files))
        {
            var owned = LoadOrReuseCookPackage("material", key, files, MaterialShaderPackage.LoadFiles, Matches);
            if (fromStartup && dependency.DependencyKey == key) RetainDependency(dependency);
            CacheHits++; return Product(owned, key, true);
        }
        if (TryRestoredCookCache("material", key, materialCache, MaterialShaderPackage.LoadFiles, Matches,
            p => p.ExportFiles(), out MaterialShaderPackage? reused, subject))
            return Product(reused!, key, true);
        Capacity(subject); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("material", key, MaterialShaderPackage.LoadFiles, Matches,
            out MaterialShaderPackage? restored, ProductCacheFileBytes(fragment, vertex)))
            return KeepDiskProduct(restored!);
        string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        MaterialShaderPackage package;
        using (MeasureCpu(CookCpuStage.ColdCook))
            package = CookMaterialCore(fragment, vertex, engineRoot, output, cancellation, compiler, screenData, CompilerStarted, CompilerCompleted, ReflectionEncoding,Profile
#if SHADER_DEVELOPMENT_WORKER
                ,developmentCompiler, ms => DevelopmentMaterialPackageCheckMilliseconds = ms, stages
#endif
                , facing: facing, sceneLights: sceneLights, localShadows: localShadows, shadowDepth: shadowDepth, receiver: receiver, colorDepth: colorDepth,
                spirvPostprocessed: RecordSpirvPostprocess, threeProductBytes: threeProductBytes, subject: subject
                );
        files = ExportCookProduct(package, p => p.ExportFiles());
        Store(materialCache, key, files, subject);
#if SHADER_DEVELOPMENT_WORKER
        // Keep the validated decoded product under the ordinary receipt budget.
        // Diagnostic variants contain author programs rather than restored IR.
        if (stages is not null && CacheBudget.IsThreeScene &&
            fragment.DevelopmentCheckedFunction is null && vertex.DevelopmentCheckedFunction is null)
            RetainCookPackage("material", key, package.PortableDevelopmentCopy(), files);
#endif
        // CookMaterialCore returns a fully loaded and validated package. Publish its receipt
        // with the same bytes so the next process does not repeat source regeneration.
        PublishProductPersistent("material", key, files, ProductCacheFileBytes(fragment, vertex),
            Profile == ShaderCookProfile.ProductParityIteration
#if SHADER_DEVELOPMENT_WORKER
            && fragment.DevelopmentCheckedFunction is null && vertex.DevelopmentCheckedFunction is null
#endif
            ? package.HasRectAreaLights : null);
        CookCount++;
        return Product(package, key, false);
    }
    private string Key(string ir, string source, string abi, string vertex, bool usesGlslNoiseLibrary, bool postShadowInlining = false)
        => PostShaderPackage.Hash(Encoding.UTF8.GetBytes(string.Join('\n', CookRecipe, ir, vertex, source, "slang-2026.19", PostShaderPackage.CompilerBinarySha256, VerifiedShaderCompiler.ArchiveSha256, "spirv", "spirv_1_3", "-O2", abi)
            + (usesGlslNoiseLibrary ? GlslSpirvInlining.NoiseCacheSuffix : "")
            + (postShadowInlining ? GlslSpirvInlining.PostShadowCacheSuffix : "")));
    private (string? Subject, long Bytes) largestThreePackage;

    private void Capacity(string? subject = null)
    {
        int entries = postCache.Count + materialCache.Count + gBufferCache.Count + gBufferLightingCache.Count;
        if (entries < CacheBudget.MemoryEntries) return;
        if (CacheBudget.IsThreeScene)
            throw ThreeCacheCapacity($"needs {entries + 1} distinct shader entries; its limit is {CacheBudget.MemoryEntries}", subject);
        if (BudgetedCache && !FlowCompatibilityLimits) RetireMemoryEntry();
        else throw ShaderCookCacheSnapshot.CapacityError(entries + 1, CacheBudget.MemoryEntries);
    }

    private RenderContractException ThreeCacheCapacity(string detail, string? subject)
        => new("AUTHORING_COOK_CACHE_CAPACITY",
            $"The Three shader Cook cache {detail}. Current: {subject ?? "shader"}. " +
            $"Largest completed package: {largestThreePackage.Subject ?? "none"} ({largestThreePackage.Bytes} bytes). " +
            CacheBudget.ThreeDeviceSummary)
        {
            Hint = "Reduce unique GLSL or share shader code with different uniforms. The game-three budget is automatic; " +
                "Cook on hardware with more available Vulkan device memory for a larger budget."
        };

    private void Store(Dictionary<string, Dictionary<string, byte[]>> cache, string key, Dictionary<string, byte[]> files,
        string? subject = null)
    {
        long bytes = files.Values.Sum(v => (long)v.Length);
        if (CacheBudget.IsThreeScene)
        {
            if (CacheBudget.HasThreeDevice)
                foreach (var (file, contents) in files)
                    if (file.EndsWith(".spv", StringComparison.Ordinal) || file.EndsWith(".slang", StringComparison.Ordinal) ||
                        file.EndsWith(".reflection.json", StringComparison.Ordinal))
                        ShaderProductLimits.CheckFile(contents.Length, CacheBudget.FileBytes, file, subject);
            if (bytes > CacheBudget.EntryBytes)
                throw ThreeCacheCapacity($"needs {bytes} bytes for one entry; its entry limit is {CacheBudget.EntryBytes} bytes", subject);
            if (CacheBytes + bytes > CacheBudget.MemoryBytes)
                throw ThreeCacheCapacity($"needs {CacheBytes + bytes} bytes; its limit is {CacheBudget.MemoryBytes} bytes", subject);
            if (bytes > largestThreePackage.Bytes) largestThreePackage = (subject, bytes);
        }
        if(bytes>CacheBudget.EntryBytes||bytes>CacheBudget.MemoryBytes)throw new RenderContractException("AUTHORING_COOK_CACHE_BYTES");
        while(checked(CacheBytes+bytes)>CacheBudget.MemoryBytes){if(!BudgetedCache||FlowCompatibilityLimits)throw new RenderContractException("AUTHORING_COOK_CACHE_BYTES");RetireMemoryEntry();}
        cache.Add(key, files); CacheBytes += bytes;
    }
    private void RetireMemoryEntry()
    {
        foreach(var cache in new[]{postCache,materialCache,gBufferCache,gBufferLightingCache})
            if(cache.Count>0){var entry=cache.First();CacheBytes-=entry.Value.Values.Sum(v=>(long)v.Length);cache.Remove(entry.Key);CacheRetirements++;return;}
        throw new RenderContractException("AUTHORING_COOK_CACHE_BYTES");
    }
    internal static ShaderBuildResult Generate(ShaderProgram program, RenderShaderKind kind,bool packedBuffers=false) => kind switch
    {
        RenderShaderKind.Color => ColorShaderAuthoring.Generate(program,packedBuffers),
        RenderShaderKind.Compute => ComputeShaderAuthoring.Generate(program,packedBuffers),
        RenderShaderKind.Post => PostShaderAuthoring.Generate(program),
        _ => throw new RenderContractException("AUTHORING_SHADER_KIND")
    };
    private static string Wrap(ShaderProgram program, RenderShaderKind kind, ShaderBuildResult result, bool? scalarBuffers = null)
        => kind switch { RenderShaderKind.Compute => ComputeShaderAuthoring.Wrap(program, result, scalarBuffers ?? ColorShaderAuthoring.LegacyScalarBufferSampling), RenderShaderKind.Post => PostShaderAuthoring.Wrap(program, result), _ => ColorShaderAuthoring.Wrap(program, result, scalarBuffers ?? ColorShaderAuthoring.LegacyScalarBufferSampling, sceneImage: true) };
    private static void Require(ShaderBuildResult result)
    { if (!result.Success) throw new ShaderBuildException(result.Diagnostics.FirstOrDefault() ?? new("SHADER_IR_INVALID", "error", "Shader generation failed.")); }
    private static void Destination(string output, string product)
    {
        if (File.Exists(output) || File.Exists(Path.Combine(output, "package.json")) || File.Exists(Path.Combine(output, product))) throw new RenderContractException("SHADER_OUTPUT_EXISTS", "Choose a new output directory for each Cook generation; retain the accepted generation and retry with a new path.");
        Directory.CreateDirectory(output);
    }
    /// <summary>Same Cook boundary used by the CLI and C# authoring. Existing generated diagnostic files may occupy the new output.</summary>
    public static PostShaderPackage CookPostToDirectory(ShaderProgram program, RenderShaderKind kind, string engineRoot, string outputDirectory,
        CancellationToken cancellation = default,bool packedBuffers=false)
    { cancellation.ThrowIfCancellationRequested(); return CookPostCore(program, kind, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot),packedBuffers:packedBuffers); }
    private static PostShaderPackage CookPostCore(ShaderProgram program, RenderShaderKind kind, string engineRoot, string outputDirectory,
        CancellationToken cancellation, string verifiedCompiler, Action? compilerStarted = null, Action<double,string,string,string>? compilerCompleted = null,bool packedBuffers=false,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson, bool? scalarBuffers = null, ShaderCookProfile profile = ShaderCookProfile.Standard
#if SHADER_DEVELOPMENT_WORKER
        ,IShaderDevelopmentCompiler? developmentCompiler = null, DevelopmentStageCache? stages = null
#endif
        , Action<long>? spirvPostprocessed = null, int? threeProductBytes = null, string? subject = null
        )
    {
        if (kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Post)) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(packedBuffers&&kind==RenderShaderKind.Post)throw new RenderContractException("AUTHORING_PACKED_BUFFER_KIND");
        cancellation.ThrowIfCancellationRequested(); var generated = Generate(program, kind,packedBuffers); Require(generated);
        string source = Wrap(program, kind, generated, scalarBuffers), output = Path.GetFullPath(outputDirectory);
        int maximum = Math.Min(ShaderProductLimits.For(program), threeProductBytes ?? int.MaxValue);
        int sourceBytes = Encoding.UTF8.GetByteCount(source);
        if (subject is not null) ShaderProductLimits.CheckFile(sourceBytes, maximum, "post.slang", subject);
        else if (sourceBytes > maximum) throw new RenderContractException("POST_SOURCE_SIZE");
        Destination(output, "post.comp.spv"); string sourcePath = Path.Combine(output, "post.slang"), binary = Path.Combine(output, "post.comp.spv");
        File.WriteAllText(Path.Combine(output, "program.ir.json"), program.CanonicalJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "function.slang"), generated.GeneratedSource, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "source-map.json"), generated.SourceMapJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "ir-manifest.json"), generated.ManifestJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "diagnostics.json"), generated.DiagnosticsJson, new UTF8Encoding(false));
        File.WriteAllText(sourcePath, source, new UTF8Encoding(false)); string compiler = verifiedCompiler;
        bool fragment = program.FullscreenFragment && !(kind == RenderShaderKind.Color && ColorShaderAuthoring.DispatchDisplayFilter(program));
        Compile(compiler, sourcePath, binary, "authoredMain", fragment ? "fragment" : "compute", Path.Combine(output, "compiler.log"), cancellation,
            (log, line) =>
            {
                var diagnostic=generated.CompilerDiagnostic(log,line);
                if(log.Contains("0xC00000FD",StringComparison.OrdinalIgnoreCase))
                    diagnostic=diagnostic with { Message=$"The shader compiler stack overflowed on a large program ({program.Nodes.Length} nodes, {generated.GeneratedSource.Count(c=>c==';')} semicolon-delimited statements). "+log,
                        Hint="Reduce heavy function calls and unrolled loops; move calculations to uniforms, textures, or another pass. The active package remains unchanged." };
                return diagnostic;
            }, compilerStarted: compilerStarted, compilerCompleted: compilerCompleted,
            reflectionEncoding: reflectionEncoding,productMaximum:maximum,profile:profile
#if SHADER_DEVELOPMENT_WORKER
            ,developmentCompiler:developmentCompiler, stages: stages
#endif
            , program: program, postShadowInlining: GlslSpirvInlining.UsesPostShadow(program, kind),
            spirvPostprocessed: spirvPostprocessed, subject: subject);
        var manifest = new PostShaderManifest(program.ExtendedBudget ? 2 : 1, "slang-2026.19", HashFile(compiler), "spirv", "spirv_1_3", generated.Manifest!.BindingAbi,
            "authoredMain", "main", program.IrSha256, HashFile(sourcePath), HashFile(binary), HashFile(binary + ".reflection.json"), ""){ComputePairOutputs=program.ComputePairOutputs};
        manifest = manifest with { CacheKey = PostShaderPackage.ComputeKey(manifest) };
        string path = Path.Combine(output, "package.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, PostPackageJson.Default.PostShaderManifest), new UTF8Encoding(false));
        return PostShaderPackage.Load(path);
    }
    public static MaterialShaderPackage CookMaterialToDirectory(ShaderProgram fragment, ShaderProgram vertex, string engineRoot,
        string outputDirectory, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return CookMaterialCore(fragment, vertex, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot)); }

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Cook one temporary material proof using the original package variants and budgets.</summary>
    public MaterialShaderPackage CookDevelopmentMaterialDiagnostic(MaterialShaderPackage original, ShaderStage stage,
        string? function, CancellationToken cancellation = default)
    {
        Own();
        var fragment = original.DevelopmentFragment ?? original.Fragment;
        var vertex = original.DevelopmentVertex ?? original.Vertex;
        if (!(stage == ShaderStage.Vertex ? vertex : fragment).CanDiagnoseGlslResult)
            throw new RenderContractException("SHADER_DEV_MATERIAL_DIAGNOSTIC_UNAVAILABLE");
        if (stage == ShaderStage.Vertex) vertex = vertex.WithNumericChecks(ShaderNumericChecks.PerNode, function ?? "");
        else fragment = fragment.WithNumericChecks(ShaderNumericChecks.PerNode, function ?? "");
        string output = Path.Combine(outputRoot, "diagnostic-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        if (File.Exists(output) || Directory.Exists(output))
            throw new RenderContractException("SHADER_OUTPUT_EXISTS", "The diagnostic Cook requires a new output directory.");
        try
        {
            return CookMaterialCore(fragment, vertex, engineRoot, output, cancellation, CompilerForJob(), original.HasScreenData,
                CompilerStarted, CompilerCompleted, ReflectionEncoding,
                Profile == ShaderCookProfile.ProductParityIteration ? Profile : ShaderCookProfile.Iteration, developmentCompiler,
                facing: original.Manifest.FacingSourceSha256 is not null, sceneLights: original.HasSceneLights,
                localShadows: original.HasLocalShadows, receiver: original.Manifest.ColorShadowReceiver,
                colorDepth: original.ColorDepthAsset is not null);
        }
        finally
        {
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }
#endif
    private static MaterialShaderPackage CookMaterialCore(ShaderProgram fragment, ShaderProgram vertex, string engineRoot,
        string outputDirectory, CancellationToken cancellation, string verifiedCompiler,bool screenData=false, Action? compilerStarted = null, Action<double,string,string,string>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson, ShaderCookProfile profile = ShaderCookProfile.Standard
#if SHADER_DEVELOPMENT_WORKER
        ,IShaderDevelopmentCompiler? developmentCompiler = null, Action<double>? packageTiming = null, DevelopmentStageCache? stages = null
#endif
        , bool facing = false, bool sceneLights = false, bool localShadows = false, ShadowDepthMode shadowDepth = ShadowDepthMode.Legacy,
        ColorShadowReceiver receiver = ColorShadowReceiver.Legacy, bool colorDepth = false, Action<long>? spirvPostprocessed = null,
        int? threeProductBytes = null, string? subject = null)
    {
        cancellation.ThrowIfCancellationRequested(); MaterialShaderAuthoring.Validate(fragment, vertex);
        string abi=MaterialShaderAuthoring.AbiFor(fragment,vertex);
        var fs = ShaderCompiler.GenerateMaterialFragment(fragment,vertex,abi);
        var vs = ShaderCompiler.GenerateMaterialVertex(fragment,vertex,abi); Require(fs); Require(vs);
        var (fixedSource, hdrSource) = FixedMaterialSources(engineRoot);
        bool masked=MaterialShaderAuthoring.CastsMaskedShadow(fragment);
        string raw=MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource, hdrSource);
        string source = MaterialShaderPackage.CookedMaterialSource(fragment, vertex, raw, masked, shadowDepth), output = Path.GetFullPath(outputDirectory);
        int maximum = Math.Min(ShaderProductLimits.For(fragment, vertex), threeProductBytes ??
            (subject is null ? int.MaxValue : ShaderProductLimits.LegacyMaterialFileBytes));
        void CheckSource(string file, string value)
        {
            int bytes = Encoding.UTF8.GetByteCount(value);
            if (subject is not null) ShaderProductLimits.CheckFile(bytes, maximum, file, subject);
            else if (bytes > maximum) throw new RenderContractException("MATERIAL_SOURCE_SIZE");
        }
        CheckSource("material.slang", source);
        Destination(output, "vertex.spv"); string sourcePath = Path.Combine(output, "material.slang");
        File.WriteAllText(Path.Combine(output, "fragment.ir.json"), fragment.CanonicalJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "vertex.ir.json"), vertex.CanonicalJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "fragment.source-map.json"), fs.SourceMapJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "vertex.source-map.json"), vs.SourceMapJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "fragment.function.slang"), fs.GeneratedSource, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "vertex.function.slang"), vs.GeneratedSource, new UTF8Encoding(false));
        File.WriteAllText(sourcePath, source, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "fixed-forward.slang"), fixedSource, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "fixed-hdr.slang"), hdrSource, new UTF8Encoding(false));
        var sourceMap = MaterialShaderAuthoring.SourceMap(fragment, vertex);
        File.WriteAllText(Path.Combine(output, "material.source-map.json"), JsonSerializer.Serialize(sourceMap, ShaderCookJson.Default.MaterialSourceMapEntryArray), new UTF8Encoding(false));
        string compiler = verifiedCompiler; var products = new List<MaterialShaderProduct>();
        var entries = new[] { ("vertex", "vertexMain", "vertex"), ("fragment", "fragmentMain", "fragment"), ("shadow", masked?"maskedShadowMain":"shadowMain", "vertex"), ("hdr", "fragmentHdrMain", "fragment") };
        MaterialShaderProduct CompileEntry((string name, string entry, string stage) item, string? variantSource = null)
        {
            var (name, entry, stage) = item;
            string binary = Path.Combine(output, name + ".spv");
#if SHADER_DEVELOPMENT_WORKER
            if (stages is not null && (stage == "vertex" || name is "shadow-fragment" or "color-depth"))
            {
                var input = variantSource ?? sourcePath;
                var original = File.ReadAllText(input);
                var evaluation = name == "vertex" ? fragment : fragment.ThreeShadowCoverage ?? fragment;
                var specialized = StageSource(original, evaluation, stage == "vertex");
                if (!ReferenceEquals(original, specialized))
                {
                    variantSource = Path.Combine(output, name + ".stage.slang");
                    CheckSource(variantSource, specialized);
                    File.WriteAllText(variantSource, specialized, new UTF8Encoding(false));
                }
            }
#endif
            Compile(compiler, variantSource ?? sourcePath, binary, entry, stage, Path.Combine(output, name + ".compiler.log"), cancellation, (log, line) =>
            {
                var origin = sourceMap.FirstOrDefault(m => line >= m.GeneratedLineStart && line <= m.GeneratedLineEnd);
                return new("MATERIAL_COMPILER", "error", log, origin?.NodeId, origin?.Source,
                    Hint: "Product=" + name + "; stage=" + (origin?.Stage.ToString() ?? stage) + "; generatedLine=" + line);
            }, Path.Combine(output,name+".reflection.json"), compilerStarted, compilerCompleted, reflectionEncoding,maximum,profile
#if SHADER_DEVELOPMENT_WORKER
                ,developmentCompiler, stages
#endif
                , program: stage == "vertex" ? vertex : name is "shadow-fragment" or "color-depth" ? fragment.ThreeShadowCoverage ?? fragment : fragment,
                spirvPostprocessed: spirvPostprocessed, subject: subject);
            return new(name, entry, stage, HashFile(binary), HashFile(Path.Combine(output,name+".reflection.json")));
        }
        MaterialShaderProduct? shadowFragment = null;
        string? shadowVertexPath = null;
        string? shadowSourcePath = null;
        var coverage = fragment.ThreeShadowCoverage ?? fragment;
        string shadowSource = source;
        if (!ReferenceEquals(coverage, fragment))
        {
            shadowSource = MaterialShaderPackage.EagerCoverageSource(fragment, vertex, fixedSource, hdrSource, shadowDepth, source);
            CheckSource("shadow.compile.slang", shadowSource);
            shadowSourcePath = Path.Combine(output, "shadow.compile.slang");
            File.WriteAllText(shadowSourcePath, shadowSource, new UTF8Encoding(false));
            shadowVertexPath = shadowSourcePath;
        }
        if (shadowDepth != ShadowDepthMode.Legacy)
        {
            string? shadowFragmentPath = shadowSourcePath;
            if (shadowDepth == ShadowDepthMode.CoverageProjectedMip)
            {
                string shadowMip = MaterialShaderAuthoring.ShadowDepthMipSource(shadowSource, coverage, vertex);
                CheckSource("shadow-fragment.compile.slang", shadowMip);
                shadowFragmentPath = Path.Combine(output, "shadow-fragment.compile.slang");
                File.WriteAllText(shadowFragmentPath, shadowMip, new UTF8Encoding(false));
            }
            shadowFragment = CompileEntry(("shadow-fragment", "maskedShadowFragmentMain", "fragment"), shadowFragmentPath);
            var inputs = SpirvAsset.Read(Path.Combine(output, "shadow-fragment.spv"), 4, maximum).RasterLocations(inputs: true);
            string shadowVertex = MaterialShaderAuthoring.ShadowDepthVertexSource(shadowSource, inputs, vertex);
            CheckSource("shadow-vertex.compile.slang", shadowVertex);
            shadowVertexPath = Path.Combine(output, "shadow-vertex.compile.slang");
            File.WriteAllText(shadowVertexPath, shadowVertex, new UTF8Encoding(false));
        }
        MaterialShaderProduct CompileMainEntry((string name, string entry, string stage) item)
            => CompileEntry(item, item.name == "shadow" ? shadowVertexPath : null);
        bool parallelCompiler = false;
#if SHADER_DEVELOPMENT_WORKER
        parallelCompiler = developmentCompiler is IParallelShaderDevelopmentCompiler;
#endif
        List<Func<MaterialShaderProduct>>? pendingEntries = profile == ShaderCookProfile.ProductParityIteration ? [] : null;
        // Keep the existing four-job bound for large generated sources. On a larger
        // machine, smaller development variants can use up to half the logical CPUs.
        int parallelism = pendingEntries is not null && source.Length <= 256 * 1024
            ? Math.Clamp(Environment.ProcessorCount / 2, 4, 8) : 4;

        void CompileParallelEntries(int count, Func<int, MaterialShaderProduct> compile)
        {
            var completed = new MaterialShaderProduct[count];
            var errors = new System.Runtime.ExceptionServices.ExceptionDispatchInfo?[count];
            // Slang jobs write independent files. Wait for all jobs before disposing the compiler
            // or publishing a package, and keep the same product and diagnostic order.
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = parallelism }, i =>
            {
                try { completed[i] = compile(i); }
                catch (Exception error) { errors[i] = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); }
            });
            foreach (var error in errors) error?.Throw();
            products.AddRange(completed);
        }

        void AddEntries(int count, Func<int, MaterialShaderProduct> compile)
        {
            if (pendingEntries is not null)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = i;
                    pendingEntries.Add(() => compile(index));
                }
            }
            else if (parallelCompiler && count > 1) CompileParallelEntries(count, compile);
            else for (int i = 0; i < count; i++) products.Add(compile(i));
        }
        bool linkThreeColorVertex = MaterialShaderAuthoring.LinksThreeColorVertex(fragment, vertex);
        int firstEntry = linkThreeColorVertex ? 1 : 0;
        AddEntries(entries.Length - firstEntry, i => CompileMainEntry(entries[i + firstEntry]));
        string? surfaceHash=null;
        if(screenData)
        {
            string surfaceSource=IndependentTextureSampling.UpgradeMaterialSource(MaterialShaderAuthoring.WrapScreenData(fragment,vertex,fixedSource,hdrSource));
            CheckSource("surface.slang", surfaceSource);
            string surfacePath=Path.Combine(output,"surface.slang"),binary=Path.Combine(output,"surface.spv"),reflection=Path.Combine(output,"surface.reflection.json");
            File.WriteAllText(surfacePath,surfaceSource,new UTF8Encoding(false));
            AddEntries(1, _ =>
            {
                Compile(compiler,surfacePath,binary,"fragmentSurfaceMain","fragment",Path.Combine(output,"surface.compiler.log"),cancellation,
                    (log,line)=>{var origin=sourceMap.FirstOrDefault(m=>line>=m.GeneratedLineStart&&line<=m.GeneratedLineEnd);return new("MATERIAL_COMPILER","error",log,origin?.NodeId,origin?.Source,Hint:"Product=surface; generatedLine="+line);},reflection, compilerStarted, compilerCompleted, reflectionEncoding,maximum,profile
#if SHADER_DEVELOPMENT_WORKER
                    ,developmentCompiler, stages
#endif
                    , program: fragment, subject: subject);
                return new("surface","fragmentSurfaceMain","fragment",HashFile(binary),HashFile(reflection));
            });
            surfaceHash=HashFile(surfacePath);
        }
        if (shadowFragment is { } compiledShadow) AddEntries(1, _ => compiledShadow);
        else if(masked){
            AddEntries(1, _ =>
            {
                string binary=Path.Combine(output,"shadow-fragment.spv"),reflection=Path.Combine(output,"shadow-fragment.reflection.json");
                Compile(compiler,shadowSourcePath ?? sourcePath,binary,"maskedShadowFragmentMain","fragment",Path.Combine(output,"shadow-fragment.compiler.log"),cancellation,
                    (log,line)=>new("MATERIAL_COMPILER","error",log,Hint:"masked shadow; line="+line),reflection,compilerStarted,compilerCompleted,reflectionEncoding,maximum,profile
#if SHADER_DEVELOPMENT_WORKER
                    ,developmentCompiler, stages
#endif
                    , program: coverage, subject: subject);
                return new("shadow-fragment","maskedShadowFragmentMain","fragment",HashFile(binary),HashFile(reflection));
            });
        }
        string? facingHash = null;
        if (facing)
        {
            string facingSource = MaterialShaderPackage.FacingSource(fragment, vertex, fixedSource, hdrSource);
            CheckSource("facing.slang", facingSource);
            string facingPath = Path.Combine(output, "facing.slang");
            File.WriteAllText(facingPath, facingSource, new UTF8Encoding(false));
            facingHash = HashFile(facingPath);
            AddEntries(2, i => CompileEntry(i == 0
                ? ("fragment-facing", "fragmentMain", "fragment")
                : ("hdr-facing", "fragmentHdrMain", "fragment"), facingPath));
        }
        string[]? lightHashes = null;
        if (sceneLights)
        {
            lightHashes = new string[localShadows ? 4 : 2];
            AddEntries(lightHashes.Length, i =>
            {
                bool orient = (i & 1) != 0, shadows = i >= 2;
                string name = MaterialShaderPackage.SceneLightProductName(orient, shadows);
                string lightSource = MaterialShaderPackage.SceneLightSource(fragment, vertex, fixedSource, hdrSource, orient, shadows, receiver: receiver);
                CheckSource(name + ".slang", lightSource);
                string lightPath = Path.Combine(output, name + ".slang");
                File.WriteAllText(lightPath, lightSource, new UTF8Encoding(false));
                lightHashes[i] = HashFile(lightPath);
                return CompileEntry((name, "fragmentHdrMain", "fragment"), lightPath);
            });
        }
        string? colorDepthHash = null;
        if (colorDepth)
        {
            string depthSource = MaterialShaderAuthoring.WrapColorDepthCoverage(shadowSource, coverage);
            CheckSource("color-depth.slang", depthSource);
            string depthPath = Path.Combine(output, "color-depth.slang");
            File.WriteAllText(depthPath, depthSource, new UTF8Encoding(false));
            AddEntries(1, _ => CompileEntry(("color-depth", "colorDepthCoverageMain", "fragment"), depthPath));
            colorDepthHash = HashFile(depthPath);
        }
        // Coverage reflection above is a dependency of the shadow vertex source.
        // Other development entries can share the compiler slots without waiting for each group.
        if (pendingEntries is not null) CompileParallelEntries(pendingEntries.Count, i => pendingEntries[i]());
        if (linkThreeColorVertex)
        {
            var inputs = new HashSet<uint>();
            foreach (var product in products.Where(p => p.Stage == "fragment" && p.Name != "shadow-fragment"))
                inputs.UnionWith(SpirvAsset.Read(Path.Combine(output, product.Name + ".spv"), 4, maximum).RasterLocations(inputs: true));
            string vertexSource = MaterialShaderAuthoring.ThreeColorVertexSource(source, inputs, vertex);
            CheckSource("vertex.compile.slang", vertexSource);
            string vertexPath = Path.Combine(output, "vertex.compile.slang");
            File.WriteAllText(vertexPath, vertexSource, new UTF8Encoding(false));
            products.Insert(0, CompileEntry(entries[0], vertexPath));
        }
        var manifest = new MaterialShaderManifest(MaterialShaderPackage.SchemaFor(fragment,vertex,screenData), HashFile(compiler), MaterialShaderAuthoring.AbiFor(fragment,vertex), fragment.IrSha256, vertex.IrSha256, HashFile(sourcePath), products.ToArray(), ""){MaskedShadowVersion=masked?1:0,ShadowDepth=shadowDepth,SurfaceSourceSha256=surfaceHash,TextureSamplingVersion=IndependentTextureSampling.Version,FacingSourceSha256=facingHash,SceneLightSourceSha256=lightHashes,ColorShadowReceiver=receiver,ColorDepthSourceSha256=colorDepthHash,RasterOutputNames=MaterialShaderPackage.RasterNames(fragment)};
        if (threeProductBytes > ShaderProductLimits.LegacyMaterialFileBytes || fragment.ExtendedBudget || vertex.ExtendedBudget)
        {
            bool Large(string file) => new FileInfo(Path.Combine(output, file)).Length > ShaderProductLimits.LegacyMaterialFileBytes;
            if (Large("material.slang") || surfaceHash is not null && Large("surface.slang") ||
                products.Any(product => Large(product.Name + ".spv") || Large(product.Name + ".reflection.json")))
                manifest = manifest with { LargeProductFiles = true };
        }
        manifest = manifest with { CacheKey = MaterialShaderPackage.ComputeKey(manifest) };
        string path = Path.Combine(output, "package.json"); File.WriteAllText(path, JsonSerializer.Serialize(manifest, MaterialPackageJson.Default.MaterialShaderManifest), new UTF8Encoding(false));
#if SHADER_DEVELOPMENT_WORKER
        long packageStart = Stopwatch.GetTimestamp();
        try
        {
            return fragment.DevelopmentCheckedFunction is not null || vertex.DevelopmentCheckedFunction is not null
                ? MaterialShaderPackage.LoadDevelopmentDiagnostic(path, fragment, vertex)
                : MaterialShaderPackage.Load(path);
        }
        finally { packageTiming?.Invoke(Stopwatch.GetElapsedTime(packageStart).TotalMilliseconds); }
#else
        return MaterialShaderPackage.Load(path);
#endif
    }
    private static (string Forward, string Hdr) FixedMaterialSources(string root)
    {
        var (fixedBytes, hdrBytes) = FixedMaterialSourceBytes(root);
        return (Encoding.UTF8.GetString(fixedBytes), Encoding.UTF8.GetString(hdrBytes));
    }
    private static (byte[] Forward, byte[] Hdr) FixedMaterialSourceBytes(string root)
    {
        var fixedBytes = File.ReadAllBytes(Path.Combine(root, "assets/shaders/w66-forward/forward.slang"));
        var hdrBytes = File.ReadAllBytes(Path.Combine(root, "assets/shaders/pipeline/hdr.slang"));
        if (PostShaderPackage.Hash(fixedBytes) != ForwardReloadPayload.OriginalSourceSha256 || PostShaderPackage.Hash(hdrBytes) != MaterialShaderPackage.FixedHdrSha256)
            throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        return (fixedBytes, hdrBytes);
    }
    internal const int CompilerStackOverflowExitCode = unchecked((int)0xC00000FDu);

    private static void Compile(string compiler, string source, string binary, string entry, string stage, string logPath,
        CancellationToken cancellation, Func<string, int, ShaderDiagnostic> diagnostic, string? reflectionOutput = null, Action? compilerStarted = null, Action<double,string,string,string>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson,int productMaximum=1048576,ShaderCookProfile profile=ShaderCookProfile.Standard
#if SHADER_DEVELOPMENT_WORKER
        ,IShaderDevelopmentCompiler? developmentCompiler=null, DevelopmentStageCache? stages = null
#endif
        ,ShaderProgram? program = null, bool postShadowInlining = false, Action<long>? spirvPostprocessed = null,
        string? subject = null
        )
    {
        cancellation.ThrowIfCancellationRequested();
        if (HashFile(compiler) != PostShaderPackage.CompilerBinarySha256) throw new RenderContractException("SHADER_COMPILER_BYTES");
        string reflection = reflectionOutput ?? binary + ".reflection.json";
        string[] options = ["-target", "spirv", "-profile", "spirv_1_3", "-entry", entry, "-stage", stage,
            profile == ShaderCookProfile.Iteration ? "-O0" : "-O2"];
#if SHADER_DEVELOPMENT_WORKER
        // Only compiler output is shared. Reapply the current IR's inlining policy, marker,
        // reflection encoding and package checks, even on a hit.
        string? stageKey = stages?.Key(source, options);
        bool reused = stageKey is not null && stages!.Restore(stageKey, binary, reflection, productMaximum, subject);
#endif
        var clock = Stopwatch.StartNew();
        long spirvStart = 0;
        try
        {
            string log; bool success;
            int? compilerExit = null;
#if SHADER_DEVELOPMENT_WORKER
            if (reused) { log = ""; success = true; }
            else if (developmentCompiler is not null)
            {
                var result = developmentCompiler.Compile(compiler, source, entry, stage, productMaximum, cancellation, compilerStarted);
                log = result.Diagnostic; success = result.Success;
                compilerExit = result.ProcessExitCode;
                if (success)
                {
                    ShaderProductLimits.CheckFile(result.Binary.Length, productMaximum, binary, subject);
                    ShaderProductLimits.CheckFile(result.Reflection.Length, productMaximum, reflectionOutput ?? binary + ".reflection.json", subject);
                    File.WriteAllBytes(binary, result.Binary); File.WriteAllBytes(reflectionOutput ?? binary + ".reflection.json", result.Reflection);
                }
            }
            else
#endif
            {
                var start = new ProcessStartInfo(compiler) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(source);
                foreach (string arg in options) start.ArgumentList.Add(arg);
                foreach (string arg in new[] { "-o", binary, "-reflection-json", reflection }) start.ArgumentList.Add(arg);
                using var process = Process.Start(start) ?? throw new IOException("SHADER_COMPILER_START"); compilerStarted?.Invoke();
                var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                while (!process.WaitForExit(50))
                {
                    if (cancellation.IsCancellationRequested || clock.Elapsed.TotalSeconds > 60)
                    {
                        process.Kill(true); process.WaitForExit(); cancellation.ThrowIfCancellationRequested();
                        throw new RenderContractException("AUTHORING_COOK_TIMEOUT");
                    }
                }
                log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult(); success = process.ExitCode == 0;
                compilerExit = process.ExitCode;
                if (!success && string.IsNullOrWhiteSpace(log)) log = $"Shader compiler exited with code {process.ExitCode} (0x{unchecked((uint)process.ExitCode):X8}) without stdout/stderr. Entry={entry}; stage={stage}; source={Path.GetFileName(source)}.";
                else if(!success && compilerExit == CompilerStackOverflowExitCode)log += "\nShader compiler exited with stack overflow (0xC00000FD).";
            }
            File.WriteAllText(logPath, log, new UTF8Encoding(false));
            cancellation.ThrowIfCancellationRequested(); if (success)
            {
                if (spirvPostprocessed is not null) spirvStart = Stopwatch.GetTimestamp();
                foreach(string product in new[]{binary,reflectionOutput??binary+".reflection.json"})
                    ShaderProductLimits.CheckFile(new FileInfo(product).Length, productMaximum, product, subject);
#if SHADER_DEVELOPMENT_WORKER
                if (!reused && stageKey is not null) stages!.Store(stageKey, binary, reflection);
#endif
                if (program is not null && (program.UsesGlslNoiseLibrary || postShadowInlining))
                    GlslSpirvInlining.PermitInlining(binary, productMaximum, program, postShadowInlining);
                if (profile != ShaderCookProfile.Standard)
                {
                    byte[] marked=ShaderIterationMarker.Mark(File.ReadAllBytes(binary));
                    ShaderProductLimits.CheckFile(marked.Length, productMaximum, binary, subject);
                    File.WriteAllBytes(binary,marked);
                }
                if (reflectionEncoding == ShaderCookReflectionEncoding.CompactJson)
                    CompactCookReflection(reflectionOutput ?? binary + ".reflection.json",productMaximum);
                return;
            }
            var match = Regex.Match(log, Regex.Escape(Path.GetFileName(source)) + @"(?::(\d+):\d+|\((\d+)(?:,\d+)?\))", RegexOptions.IgnoreCase);
            string number = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int line);
            var failure = diagnostic(log.Length > 4096 ? log[..4096] : log, line);
            if (compilerExit == CompilerStackOverflowExitCode && program is not null &&
                AuthoredCompilerLocation(program) is { } authored)
            {
                failure = failure with
                {
                    Code = "SHADER_GLSL_COMPILER_STACK",
                    Source = failure.Source is { Line: > 0, Column: > 0 } ? failure.Source : authored,
                    Message = $"Slang exceeded its stack compiling '{program.EntryPoint}' ({stage}, {entry}, 0xC00000FD).",
                    Hint = "Reduce repeated dependencies in unrolled expressions. Split the calculation into separate passes or use a lookup texture. The accepted shader remains active in a development session."
                };
            }
            throw new ShaderBuildException(failure);
        }
        finally
        {
            if (spirvStart != 0) spirvPostprocessed!(Stopwatch.GetTimestamp() - spirvStart);
#if SHADER_DEVELOPMENT_WORKER
            if (!reused)
#endif
                compilerCompleted?.Invoke(clock.Elapsed.TotalMilliseconds,entry,stage,source);
        }
    }

    private static ShaderSourceSpan? AuthoredCompilerLocation(ShaderProgram program)
    {
        // A native crash can end before Slang supplies any source line. Prefer the
        // largest authored helper, then the first mapped expression of the entry.
        foreach (var function in program.GraphFunctionData.OrderByDescending(function => function.NodeData.Length))
            foreach (var node in function.NodeData)
                if (HasLocation(node.Source)) return node.Source;
        foreach (var node in program.NodeData)
            if (HasLocation(node.Source)) return node.Source;
        return null;

        static bool HasLocation(ShaderSourceSpan span) => span.Line > 0 && span.Column > 0;
    }
    private static string HashFile(string path) {using var stream=File.OpenRead(path);return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));}
    public static string VerifyCompiler(string root)
    {
        root = Path.GetFullPath(root); using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng", "shader-toolchain.json"))); var t = doc.RootElement;
        if (t.GetProperty("version").GetString() != "2026.19" || t.GetProperty("target").GetString() != "spirv" || t.GetProperty("profile").GetString() != "spirv_1_3") throw new RenderContractException("SHADER_COMPILER_ID");
        if (OperatingSystem.IsMacOS() || t.TryGetProperty("sdkBinaries", out var binaries) && binaries.GetBoolean())
        {
            using var verified = VerifiedShaderCompiler.Open(root);
            return verified.CompilerPath;
        }
        string archive = Path.Combine(root, ".tools/downloads/slang-2026.19-windows-x86_64.zip"), install = Path.Combine(root, ".tools/slang-2026.19");
        if (HashFile(archive) != "fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33") throw new RenderContractException("SHADER_COMPILER_ARCHIVE");
        using var zip = ZipFile.OpenRead(archive); int checkedFiles = 0;
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("bin/", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 1 && (e.FullName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))))
        { using var stream = e.Open(); string expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream)); if (HashFile(Path.Combine(install, e.FullName)) != expected) throw new RenderContractException("SHADER_COMPILER_BYTES"); checkedFiles++; }
        if (checkedFiles == 0) throw new RenderContractException("SHADER_COMPILER_BYTES"); return Path.Combine(install, "bin/slangc.exe");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(MaterialSourceMapEntry[]))]
internal partial class ShaderCookJson : JsonSerializerContext;
