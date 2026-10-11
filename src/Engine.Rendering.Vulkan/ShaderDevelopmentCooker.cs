using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record ShaderCookProduct(PostShaderPackage Package, string DependencyKey, bool CacheHit);
public sealed record MaterialCookProduct(MaterialShaderPackage Package, string DependencyKey, bool CacheHit);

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
        ShaderCookReflectionEncoding reflectionEncoding)
    {
        if (!Enum.IsDefined(reflectionEncoding)) throw new RenderContractException("AUTHORING_REFLECTION_ENCODING");
        ReflectionEncoding = reflectionEncoding;
        this.engineRoot = Path.GetFullPath(engineRoot); outputRoot = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(outputRoot) || File.Exists(outputRoot)) throw new RenderContractException("SHADER_OUTPUT_EXISTS");
        Directory.CreateDirectory(outputRoot);
        if (persistentCacheDirectory is not null) persistentCache = new(persistentCacheDirectory, CookRecipe);
    }
    private void Own()
    { if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD"); ObjectDisposedException.ThrowIf(disposed, this); }
    /// <summary>Start another development job without releasing the verified toolchain. Already returned packages remain owned.</summary>
    public void BeginJob()
    {
        Own(); postCache.Clear(); materialCache.Clear(); gBufferCache.Clear(); gBufferLightingCache.Clear(); CacheBytes = 0;
    }
    public ShaderCookProduct Cook(RenderShaderDefinition shader, CancellationToken cancellation = default)
        => Cook(shader.Program, shader.Kind, cancellation,shader.Samples.Values.Any(s=>s.BufferProducer?.Format is {} format&&format!=RenderBufferFormat.Rgba32Float));
    public ShaderCookProduct Cook(RenderShaderDefinition shader,RenderBufferFormat outputFormat,CancellationToken cancellation=default)
    {if(shader.Kind!=RenderShaderKind.Compute||!Enum.IsDefined(outputFormat))throw new RenderContractException("RENDER_BUFFER_FORMAT");if(shader.Program.ComputePairOutputs is not null&&outputFormat!=RenderBufferFormat.Rgba32Float)throw new RenderContractException("RENDER_COMPUTE_PAIR_FORMAT");return Cook(shader.Program,shader.Kind,cancellation,outputFormat!=RenderBufferFormat.Rgba32Float||shader.Samples.Values.Any(s=>s.BufferProducer?.Format is {} format&&format!=RenderBufferFormat.Rgba32Float));}
    public ShaderCookProduct Cook(ShaderProgram program, RenderShaderKind kind, CancellationToken cancellation = default,bool packedBuffers=false)
    {
        Own(); cancellation.ThrowIfCancellationRequested();
        if(declarationOnly){var declaration=PostShaderPackage.Capture(program,kind,packedBuffers);return new(declaration,program.IrSha256,false);}
        if(packedBuffers&&kind is not(RenderShaderKind.Color or RenderShaderKind.Compute))throw new RenderContractException("AUTHORING_PACKED_BUFFER_KIND");
        var generated = Generate(program, kind,packedBuffers); Require(generated);
        string source = Wrap(program, kind, generated);
        string sourceHash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
        string key = Key(program.IrSha256, sourceHash, generated.Manifest!.BindingAbi, "");
        if (postCache.TryGetValue(key, out var files))
        { var owned = PostShaderPackage.LoadFiles(files); CacheHits++; return new(owned, key, true); }
        Capacity(); string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("post", key, PostShaderPackage.LoadFiles,
            p => p.Manifest.IrSha256 == program.IrSha256 && p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == generated.Manifest!.BindingAbi,
            out PostShaderPackage? restored))
        { Store(postCache, key, restored!.ExportFiles()); return new(restored, key, true); }
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        var package = CookPostCore(program, kind, engineRoot, output, cancellation, compiler, CompilerStarted, CompilerCompleted,packedBuffers, ReflectionEncoding);
        files = package.ExportFiles(); Store(postCache, key, files); PublishPersistent("post", key, files); CookCount++; return new(package, key, false);
    }
    public MaterialCookProduct CookMaterial(ShaderProgram fragment, ShaderProgram? vertex = null, CancellationToken cancellation = default,bool screenData=false)
    {
        Own(); cancellation.ThrowIfCancellationRequested(); vertex ??= MaterialShaderAuthoring.Vertex(); MaterialShaderAuthoring.Validate(fragment, vertex);
        if(declarationOnly)return new(MaterialShaderPackage.Capture(fragment,vertex,screenData),fragment.IrSha256,false);
        var (fixedSource, hdrSource) = FixedMaterialSources(engineRoot);
        string source = MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource, hdrSource);
        string sourceHash = PostShaderPackage.Hash(Encoding.UTF8.GetBytes(source));
        string key = Key(fragment.IrSha256, sourceHash, MaterialShaderAuthoring.AbiFor(fragment), vertex.IrSha256+(screenData?"\nscreen-data-v1":""));
        if (materialCache.TryGetValue(key, out var files))
        { var owned = MaterialShaderPackage.LoadFiles(files); CacheHits++; return new(owned, key, true); }
        Capacity(); string compiler = CompilerForJob(); cancellation.ThrowIfCancellationRequested();
        if (TryPersistent("material", key, MaterialShaderPackage.LoadFiles,
            p => p.Manifest.FragmentIrSha256 == fragment.IrSha256 && p.Manifest.VertexIrSha256 == vertex.IrSha256 &&
                p.Manifest.SourceSha256 == sourceHash && p.Manifest.BindingAbi == MaterialShaderAuthoring.AbiFor(fragment) && p.HasScreenData == screenData,
            out MaterialShaderPackage? restored))
        { Store(materialCache, key, restored!.ExportFiles()); return new(restored, key, true); }
        string output = Path.Combine(outputRoot, "cook-" + (++attempt).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
        var package = CookMaterialCore(fragment, vertex, engineRoot, output, cancellation, compiler, screenData, CompilerStarted, CompilerCompleted, ReflectionEncoding);
        files = package.ExportFiles(); Store(materialCache, key, files); PublishPersistent("material", key, files); CookCount++; return new(package, key, false);
    }
    private string Key(string ir, string source, string abi, string vertex)
        => PostShaderPackage.Hash(Encoding.UTF8.GetBytes(string.Join('\n', CookRecipe, ir, vertex, source, "slang-2026.19", PostShaderPackage.CompilerBinarySha256, VerifiedShaderCompiler.ArchiveSha256, "spirv", "spirv_1_3", "-O2", abi)));
    private void Capacity()
    { if (postCache.Count + materialCache.Count + gBufferCache.Count + gBufferLightingCache.Count >= MaximumEntries) throw new RenderContractException("AUTHORING_COOK_CACHE_CAPACITY"); }
    private void Store(Dictionary<string, Dictionary<string, byte[]>> cache, string key, Dictionary<string, byte[]> files)
    {
        long bytes = files.Values.Sum(v => (long)v.Length);
        if (CacheBytes + bytes > MaximumCacheBytes) throw new RenderContractException("AUTHORING_COOK_CACHE_BYTES");
        cache.Add(key, files); CacheBytes += bytes;
    }
    internal static ShaderBuildResult Generate(ShaderProgram program, RenderShaderKind kind,bool packedBuffers=false) => kind switch
    {
        RenderShaderKind.Color => ColorShaderAuthoring.Generate(program,packedBuffers),
        RenderShaderKind.Compute => ComputeShaderAuthoring.Generate(program,packedBuffers),
        RenderShaderKind.Post => PostShaderAuthoring.Generate(program),
        _ => throw new RenderContractException("AUTHORING_SHADER_KIND")
    };
    private static string Wrap(ShaderProgram program, RenderShaderKind kind, ShaderBuildResult result)
        => kind switch { RenderShaderKind.Compute => ComputeShaderAuthoring.Wrap(program, result), RenderShaderKind.Post => PostShaderAuthoring.Wrap(program, result), _ => ColorShaderAuthoring.Wrap(program, result) };
    private static void Require(ShaderBuildResult result)
    { if (!result.Success) throw new ShaderBuildException(result.Diagnostics.FirstOrDefault() ?? new("SHADER_IR_INVALID", "error", "Shader generation failed.")); }
    private static void Destination(string output, string product)
    {
        if (File.Exists(output) || File.Exists(Path.Combine(output, "package.json")) || File.Exists(Path.Combine(output, product))) throw new RenderContractException("SHADER_OUTPUT_EXISTS");
        Directory.CreateDirectory(output);
    }
    /// <summary>Same Cook boundary used by the CLI and C# authoring. Existing generated diagnostic files may occupy the new output.</summary>
    public static PostShaderPackage CookPostToDirectory(ShaderProgram program, RenderShaderKind kind, string engineRoot, string outputDirectory,
        CancellationToken cancellation = default,bool packedBuffers=false)
    { cancellation.ThrowIfCancellationRequested(); return CookPostCore(program, kind, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot),packedBuffers:packedBuffers); }
    private static PostShaderPackage CookPostCore(ShaderProgram program, RenderShaderKind kind, string engineRoot, string outputDirectory,
        CancellationToken cancellation, string verifiedCompiler, Action? compilerStarted = null, Action<double>? compilerCompleted = null,bool packedBuffers=false,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson)
    {
        if (kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Post)) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if(packedBuffers&&kind==RenderShaderKind.Post)throw new RenderContractException("AUTHORING_PACKED_BUFFER_KIND");
        cancellation.ThrowIfCancellationRequested(); var generated = Generate(program, kind,packedBuffers); Require(generated);
        string source = Wrap(program, kind, generated), output = Path.GetFullPath(outputDirectory);
        if (Encoding.UTF8.GetByteCount(source) > 1048576) throw new RenderContractException("POST_SOURCE_SIZE");
        Destination(output, "post.comp.spv"); string sourcePath = Path.Combine(output, "post.slang"), binary = Path.Combine(output, "post.comp.spv");
        File.WriteAllText(Path.Combine(output, "program.ir.json"), program.CanonicalJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "function.slang"), generated.GeneratedSource, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "source-map.json"), generated.SourceMapJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "ir-manifest.json"), generated.ManifestJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, "diagnostics.json"), generated.DiagnosticsJson, new UTF8Encoding(false));
        File.WriteAllText(sourcePath, source, new UTF8Encoding(false)); string compiler = verifiedCompiler;
        Compile(compiler, sourcePath, binary, "authoredMain", "compute", Path.Combine(output, "compiler.log"), cancellation,
            (log, line) => generated.CompilerDiagnostic(log, line), compilerStarted: compilerStarted, compilerCompleted: compilerCompleted,
            reflectionEncoding: reflectionEncoding);
        var manifest = new PostShaderManifest(1, "slang-2026.19", HashFile(compiler), "spirv", "spirv_1_3", generated.Manifest!.BindingAbi,
            "authoredMain", "main", program.IrSha256, HashFile(sourcePath), HashFile(binary), HashFile(binary + ".reflection.json"), ""){ComputePairOutputs=program.ComputePairOutputs};
        manifest = manifest with { CacheKey = PostShaderPackage.ComputeKey(manifest) };
        string path = Path.Combine(output, "package.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, PostPackageJson.Default.PostShaderManifest), new UTF8Encoding(false));
        return PostShaderPackage.Load(path);
    }
    public static MaterialShaderPackage CookMaterialToDirectory(ShaderProgram fragment, ShaderProgram vertex, string engineRoot,
        string outputDirectory, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return CookMaterialCore(fragment, vertex, engineRoot, outputDirectory, cancellation, VerifyCompiler(engineRoot)); }
    private static MaterialShaderPackage CookMaterialCore(ShaderProgram fragment, ShaderProgram vertex, string engineRoot,
        string outputDirectory, CancellationToken cancellation, string verifiedCompiler,bool screenData=false, Action? compilerStarted = null, Action<double>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson)
    {
        cancellation.ThrowIfCancellationRequested(); MaterialShaderAuthoring.Validate(fragment, vertex);
        var fs = ShaderCompiler.Generate(fragment, bindingAbi: MaterialShaderAuthoring.AbiFor(fragment));
        var vs = ShaderCompiler.Generate(vertex, bindingAbi: MaterialShaderAuthoring.AbiFor(fragment)); Require(fs); Require(vs);
        var (fixedSource, hdrSource) = FixedMaterialSources(engineRoot);
        string source = MaterialShaderAuthoring.Wrap(fragment, vertex, fixedSource, hdrSource), output = Path.GetFullPath(outputDirectory);
        if (Encoding.UTF8.GetByteCount(source) > 1048576) throw new RenderContractException("MATERIAL_SOURCE_SIZE");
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
        foreach (var (name, entry, stage) in new[] { ("vertex", "vertexMain", "vertex"), ("fragment", "fragmentMain", "fragment"), ("shadow", "shadowMain", "vertex"), ("hdr", "fragmentHdrMain", "fragment") })
        {
            string binary = Path.Combine(output, name + ".spv");
            Compile(compiler, sourcePath, binary, entry, stage, Path.Combine(output, name + ".compiler.log"), cancellation, (log, line) =>
            {
                var origin = sourceMap.FirstOrDefault(m => line >= m.GeneratedLineStart && line <= m.GeneratedLineEnd);
                return new("MATERIAL_COMPILER", "error", log, origin?.NodeId, origin?.Source,
                    Hint: "Product=" + name + "; stage=" + (origin?.Stage.ToString() ?? stage) + "; generatedLine=" + line);
            }, Path.Combine(output,name+".reflection.json"), compilerStarted, compilerCompleted, reflectionEncoding);
            products.Add(new(name, entry, stage, HashFile(binary), HashFile(Path.Combine(output,name+".reflection.json"))));
        }
        string? surfaceHash=null;
        if(screenData)
        {
            string surfaceSource=MaterialShaderAuthoring.WrapScreenData(fragment,vertex,fixedSource,hdrSource);
            if(Encoding.UTF8.GetByteCount(surfaceSource)>1048576)throw new RenderContractException("MATERIAL_SOURCE_SIZE");
            string surfacePath=Path.Combine(output,"surface.slang"),binary=Path.Combine(output,"surface.spv"),reflection=Path.Combine(output,"surface.reflection.json");
            File.WriteAllText(surfacePath,surfaceSource,new UTF8Encoding(false));
            Compile(compiler,surfacePath,binary,"fragmentSurfaceMain","fragment",Path.Combine(output,"surface.compiler.log"),cancellation,
                (log,line)=>{var origin=sourceMap.FirstOrDefault(m=>line>=m.GeneratedLineStart&&line<=m.GeneratedLineEnd);return new("MATERIAL_COMPILER","error",log,origin?.NodeId,origin?.Source,Hint:"Product=surface; generatedLine="+line);},reflection, compilerStarted, compilerCompleted, reflectionEncoding);
            products.Add(new("surface","fragmentSurfaceMain","fragment",HashFile(binary),HashFile(reflection)));surfaceHash=HashFile(surfacePath);
        }
        var manifest = new MaterialShaderManifest(screenData?2:1, HashFile(compiler), MaterialShaderAuthoring.AbiFor(fragment), fragment.IrSha256, vertex.IrSha256, HashFile(sourcePath), products.ToArray(), ""){SurfaceSourceSha256=surfaceHash};
        manifest = manifest with { CacheKey = MaterialShaderPackage.ComputeKey(manifest) };
        string path = Path.Combine(output, "package.json"); File.WriteAllText(path, JsonSerializer.Serialize(manifest, MaterialPackageJson.Default.MaterialShaderManifest), new UTF8Encoding(false));
        return MaterialShaderPackage.Load(path);
    }
    private static (string Forward, string Hdr) FixedMaterialSources(string root)
    {
        var fixedBytes = File.ReadAllBytes(Path.Combine(root, "assets/shaders/w66-forward/forward.slang"));
        var hdrBytes = File.ReadAllBytes(Path.Combine(root, "assets/shaders/pipeline/hdr.slang"));
        if (PostShaderPackage.Hash(fixedBytes) != ForwardReloadPayload.OriginalSourceSha256 || PostShaderPackage.Hash(hdrBytes) != MaterialShaderPackage.FixedHdrSha256)
            throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        return (Encoding.UTF8.GetString(fixedBytes), Encoding.UTF8.GetString(hdrBytes));
    }
    private static void Compile(string compiler, string source, string binary, string entry, string stage, string logPath,
        CancellationToken cancellation, Func<string, int, ShaderDiagnostic> diagnostic, string? reflectionOutput = null, Action? compilerStarted = null, Action<double>? compilerCompleted = null,
        ShaderCookReflectionEncoding reflectionEncoding = ShaderCookReflectionEncoding.CompilerJson)
    {
        cancellation.ThrowIfCancellationRequested();
        if (HashFile(compiler) != PostShaderPackage.CompilerBinarySha256) throw new RenderContractException("SHADER_COMPILER_BYTES");
        var start = new ProcessStartInfo(compiler) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { source, "-target", "spirv", "-profile", "spirv_1_3", "-entry", entry, "-stage", stage, "-O2", "-o", binary, "-reflection-json", reflectionOutput??binary+".reflection.json" }) start.ArgumentList.Add(arg);
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(start) ?? throw new IOException("SHADER_COMPILER_START");
        compilerStarted?.Invoke();
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
            while (!process.WaitForExit(50))
            {
                if (cancellation.IsCancellationRequested || clock.Elapsed.TotalSeconds > 60)
                {
                    process.Kill(true); process.WaitForExit(); cancellation.ThrowIfCancellationRequested();
                    throw new RenderContractException("AUTHORING_COOK_TIMEOUT");
                }
            }
            string log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(log))
                log = $"Shader compiler exited with code {process.ExitCode} (0x{unchecked((uint)process.ExitCode):X8}) without stdout/stderr. Entry={entry}; stage={stage}; source={Path.GetFileName(source)}.";
            File.WriteAllText(logPath, log, new UTF8Encoding(false));
            cancellation.ThrowIfCancellationRequested(); if (process.ExitCode == 0)
            {
                if (reflectionEncoding == ShaderCookReflectionEncoding.CompactJson)
                    CompactCookReflection(reflectionOutput ?? binary + ".reflection.json");
                return;
            }
            var match = Regex.Match(log, Regex.Escape(Path.GetFileName(source)) + @"(?::(\d+):\d+|\((\d+)(?:,\d+)?\))", RegexOptions.IgnoreCase);
            string number = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int line);
            throw new ShaderBuildException(diagnostic(log.Length > 4096 ? log[..4096] : log, line));
        }
        finally { compilerCompleted?.Invoke(clock.Elapsed.TotalMilliseconds); }
    }
    private static string HashFile(string path) => PostShaderPackage.Hash(File.ReadAllBytes(path));
    public static string VerifyCompiler(string root)
    {
        root = Path.GetFullPath(root); using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng", "shader-toolchain.json"))); var t = doc.RootElement;
        if (t.GetProperty("version").GetString() != "2026.19" || t.GetProperty("target").GetString() != "spirv" || t.GetProperty("profile").GetString() != "spirv_1_3") throw new RenderContractException("SHADER_COMPILER_ID");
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
