using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Build-host Slang compiler. Cache hits validate owned bytes and never start Slang.</summary>
public sealed class WebGpuShaderCooker : IDisposable
{
    private const string ArtifactAbi = "engine-webgpu-wgsl-v1";
    private readonly string compilerPath;
    private readonly string cacheDirectory;
    private readonly string compilerSha256;
    private readonly string toolchainSha256;
    private readonly string[] compilerFiles;
    private readonly (string Path, long Length, DateTime Modified)[] toolFiles;
    private readonly NativeSlangCompiler? native;
    private readonly string backend;
    private readonly string options;
    private readonly string bridgeSha256;
    private bool disposed;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public double InitializationMilliseconds { get; }

    public WebGpuShaderCooker(string compilerPath, string cacheDirectory, string? nativeBridgePath = null)
    {
        var initialization = Stopwatch.StartNew();
        this.compilerPath = Path.GetFullPath(compilerPath);
        this.cacheDirectory = Path.GetFullPath(cacheDirectory);
        if (!File.Exists(this.compilerPath)) throw Fail("WEBGPU_COMPILER_MISSING", "Slang compiler was not found: " + this.compilerPath);
        RefuseRedirected(this.cacheDirectory);
        compilerSha256 = Hash(File.ReadAllBytes(this.compilerPath));
        string compilerDirectory = Path.GetDirectoryName(this.compilerPath)!;
        string[] files = compilerFiles = CompilerFiles(this.compilerPath);
        backend = nativeBridgePath is null ? "slang-cli" : "slang-native-api";
        options = nativeBridgePath is null ? "wgsl;-O2;slangc-default-column-major" : NativeSlangCompiler.Options;
        bridgeSha256 = nativeBridgePath is null ? "" : Hash(File.ReadAllBytes(Path.GetFullPath(nativeBridgePath)));
        toolFiles = files.Concat(nativeBridgePath is null ? [] : new[] { Path.GetFullPath(nativeBridgePath), Path.GetFullPath(Path.Combine(compilerDirectory, "../include/slang.h")) })
            .Select(f => { var info = new FileInfo(f); return (f, info.Length, info.LastWriteTimeUtc); }).ToArray();
        toolchainSha256 = Hash(Utf8.GetBytes(string.Join("\n", files.Select(f =>
            Path.GetRelativePath(compilerDirectory, f).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(f))))));
        if (nativeBridgePath is not null) native = new(compilerDirectory, Path.GetFullPath(nativeBridgePath));
        InitializationMilliseconds = initialization.Elapsed.TotalMilliseconds;
    }

    /// <summary>Generate the existing typed IR without weakening Windows-only feature guards.</summary>
    public Task<WebGpuShaderResult> CookProgramAsync(ShaderProgram program, string stageWrapper,
        string entryPoint, string sourceBindingAbi = "engine-shader-function-v1", CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);
        ShaderBuildResult generated = ShaderCompiler.Generate(program, bindingAbi: sourceBindingAbi);
        if (!generated.Success) throw Fail("WEBGPU_IR_GENERATION", string.Join("\n", generated.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        var request = new WebGpuShaderRequest(generated.GeneratedSource + "\n" + stageWrapper, entryPoint, program.Stage)
        { BindingAbi = ArtifactAbi + ":" + sourceBindingAbi };
        return CookCoreAsync(request, generated.SourceMap, cancellationToken);
    }

    /// <summary>Generate the unchanged Windows authoring wrapper, then lower/cook it with the typed program guards and source map intact.</summary>
    public Task<WebGpuShaderResult> CookAuthoringProgramAsync(ShaderProgram program, bool colorPass,
        bool packedBuffers = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(program);
        ShaderBuildResult generated = colorPass ? ColorShaderAuthoring.Generate(program, packedBuffers) : ComputeShaderAuthoring.Generate(program, packedBuffers);
        if (!generated.Success) throw Fail("WEBGPU_IR_GENERATION", string.Join("\n", generated.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        string wrapped = colorPass ? ColorShaderAuthoring.Wrap(program, generated) : ComputeShaderAuthoring.Wrap(program, generated);
        var request = new WebGpuShaderRequest(wrapped, "authoredMain", ShaderStage.Compute)
        { BindingAbi = ArtifactAbi + ":" + generated.Manifest!.BindingAbi };
        return CookCoreAsync(request, generated.SourceMap, cancellationToken);
    }

    /// <summary>Cook a common Pass with its WebGPU Uniform and deduplicated physical sample layout.</summary>
    public Task<WebGpuShaderResult> CookAuthoringProgramAsync(RenderAuthoringPass pass,
        bool packedBuffers = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ShaderProgram program = pass.Program ?? throw Fail("WEBGPU_AUTHORING_PROGRAM", "An authored Shader or Compute Pass is required.");
        WebGpuRenderResourceLayout layout = WebGpuRenderResourceLayout.Create(pass);
        bool colorPass = pass.Kind == "shader";
        ShaderBuildResult generated = colorPass ? ColorShaderAuthoring.Generate(program, packedBuffers) : ComputeShaderAuthoring.Generate(program, packedBuffers);
        if (!generated.Success) throw Fail("WEBGPU_IR_GENERATION", string.Join("\n", generated.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        string wrapped = colorPass ? ColorShaderAuthoring.Wrap(program, generated) : ComputeShaderAuthoring.Wrap(program, generated);
        string lowered = WebGpuAuthoringWrapper.Lower(wrapped, generated, layout);
        var request = new WebGpuShaderRequest(lowered, "authoredMain", ShaderStage.Compute)
        { BindingAbi = WebGpuAuthoringWrapper.BindingAbi(ArtifactAbi + ":" + generated.Manifest!.BindingAbi, layout) };
        return CookCoreAsync(request, generated.SourceMap, cancellationToken);
    }

    public Task<WebGpuShaderResult> CookAsync(WebGpuShaderRequest request, CancellationToken cancellationToken = default)
        => CookCoreAsync(request, [], cancellationToken);

    internal Task<WebGpuShaderResult> CookGeneratedAsync(WebGpuShaderRequest request, ShaderSourceMapEntry[] sourceMap, CancellationToken cancellationToken)
        => CookCoreAsync(request, sourceMap, cancellationToken);

    private async Task<WebGpuShaderResult> CookCoreAsync(WebGpuShaderRequest request, ShaderSourceMapEntry[] sourceMap, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        ObjectDisposedException.ThrowIf(disposed, this);
        Validate(request);
        if (!CompilerFiles(compilerPath).SequenceEqual(compilerFiles))
            throw Fail("WEBGPU_TOOLCHAIN_CHANGED", "The compiler distribution file set changed during this cooker session. Construct a fresh cooker before continuing.");
        foreach (var file in toolFiles)
        {
            var info = new FileInfo(file.Path);
            if (!info.Exists || info.Length != file.Length || info.LastWriteTimeUtc != file.Modified)
                throw Fail("WEBGPU_TOOLCHAIN_CHANGED", "The compiler distribution changed during this cooker session. Construct a fresh cooker before continuing.");
        }
        WebGpuShaderDependency[] dependencies = WebGpuShaderInputs.RequiredDependencies(request);
        var dependencyHashes = dependencies.Select(d => new WebGpuShaderDependencyHash(d.Path, Hash(Utf8.GetBytes(d.Source)))).ToArray();
        string lowered = WebGpuShaderAbi.Lower(request);
        string sourceSha = Hash(Utf8.GetBytes(request.Source));
        string loweredSha = Hash(Utf8.GetBytes(lowered));
        string key = Hash(Utf8.GetBytes(string.Join("\n", "webgpu-shader-cache-v1", ArtifactAbi,
            backend, options, bridgeSha256, WebGpuShaderOutput.Recipe, compilerSha256, toolchainSha256,
            request.Profile, request.BindingAbi, request.SourceName, sourceSha, loweredSha,
            request.EntryPoint, request.Stage, request.PushUniformGroup, request.PushUniformBinding,
            string.Join("\n", dependencyHashes.Select(d => d.Path + ":" + d.Sha256)),
            JsonSerializer.Serialize(sourceMap, WebGpuShaderJson.Default.ShaderSourceMapEntryArray))));
        // Key-scoped file lock prevents two build processes from compiling the same missing product.
        RefuseRedirected(cacheDirectory);
        Directory.CreateDirectory(cacheDirectory);
        await using FileStream cacheLock = await LockAsync(Path.Combine(cacheDirectory, key + ".lock"), token);
        WebGpuShaderResult? cached = ReadCache(key, request, dependencyHashes, sourceMap);
        if (cached is not null) return cached with { Telemetry = new(true, 0, 0, 0, elapsed.Elapsed.TotalMilliseconds) };
        string generation = "g-" + Guid.NewGuid().ToString("N");
        string candidate = Path.Combine(cacheDirectory, generation);
        Directory.CreateDirectory(candidate);
        string sourceRoot = Path.Combine(candidate, "source");
        Directory.CreateDirectory(sourceRoot);
        string sourcePath = WebGpuShaderInputs.OwnedPath(sourceRoot, request.SourceName);
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllTextAsync(sourcePath, lowered, Utf8, token);
        foreach (WebGpuShaderDependency dependency in dependencies)
        {
            string path = WebGpuShaderInputs.OwnedPath(sourceRoot, dependency.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Dependency push parameters receive the same explicit stage ABI.
            string dependencySource = WebGpuShaderAbi.Lower(request with { Source = dependency.Source });
            await File.WriteAllTextAsync(path, dependencySource, Utf8, token);
        }
        string wgslPath = Path.Combine(candidate, "shader.wgsl");
        string reflectionPath = Path.Combine(candidate, "reflection.json");
        var compile = Stopwatch.StartNew();
        NativeSlangOutput? nativeOutput = null;
        if (native is not null)
        {
            string moduleKey = Hash(Utf8.GetBytes(string.Join("\n", "webgpu-native-module-v1", options, bridgeSha256,
                toolchainSha256, request.Profile, request.BindingAbi, request.SourceName, loweredSha,
                request.PushUniformGroup, request.PushUniformBinding,
                string.Join("\n", dependencyHashes.Select(d => d.Path + ":" + d.Sha256)))));
            nativeOutput = native.CompileShader(moduleKey, sourceRoot, sourcePath, lowered, request.EntryPoint, request.Stage, token);
            await File.WriteAllTextAsync(Path.Combine(candidate, "stdout.txt"), "", Utf8, token);
            await File.WriteAllTextAsync(Path.Combine(candidate, "stderr.txt"), nativeOutput.Diagnostics, Utf8, token);
            if (!nativeOutput.Success) throw Fail("WEBGPU_COMPILER", "Native Slang failed. " + nativeOutput.Diagnostics.Trim() + " Candidate: " + candidate);
            await File.WriteAllTextAsync(wgslPath, nativeOutput.Wgsl, Utf8, token);
            await File.WriteAllTextAsync(reflectionPath, nativeOutput.Reflection, Utf8, token);
        }
        else await CompileCliAsync(request, sourceRoot, candidate, wgslPath, reflectionPath, token);
        compile.Stop();
        byte[] wgslBytes = await File.ReadAllBytesAsync(wgslPath, token);
        byte[] reflectionBytes = await File.ReadAllBytesAsync(reflectionPath, token);
        if (wgslBytes.Length is 0 or > 4194304 || reflectionBytes.Length is 0 or > 4194304)
            throw Fail("WEBGPU_OUTPUT_BOUNDS", "Compiler output exceeds the owned artifact size bound.");
        string rawSha = Hash(wgslBytes);
        await File.WriteAllBytesAsync(Path.Combine(candidate, "slang-output.wgsl"), wgslBytes, token);
        string wgsl = WebGpuShaderOutput.Lower(Utf8.GetString(wgslBytes)), reflection = Utf8.GetString(reflectionBytes);
        wgslBytes = Utf8.GetBytes(wgsl);
        await File.WriteAllBytesAsync(wgslPath, wgslBytes, token);
        var abi = WebGpuShaderAbi.Inspect(wgsl, reflection, request);
        var manifest = new WebGpuShaderManifest(1, "wgsl", request.Profile, request.BindingAbi, key,
            compilerSha256, toolchainSha256, sourceSha, loweredSha, request.EntryPoint,
            request.Stage.ToString().ToLowerInvariant(), Hash(wgslBytes), Hash(reflectionBytes), dependencyHashes,
            abi.Bindings, abi.Vertex, abi.Outputs, abi.Fields, abi.Limits, "slang-emission-and-abi-inspection; browser-validation-required")
        { SourceMap = sourceMap, OutputRecipe = WebGpuShaderOutput.Recipe, SlangWgslSha256 = rawSha,
            CompilerBackend = backend, CompilerOptions = options, NativeBridgeSha256 = bridgeSha256 };
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, WebGpuShaderJson.Default.WebGpuShaderManifest);
        await File.WriteAllBytesAsync(Path.Combine(candidate, "manifest.json"), manifestBytes, token);
        var receipt = new WebGpuShaderCacheReceipt(1, key, generation, Hash(manifestBytes));
        string receiptCandidate = Path.Combine(cacheDirectory, generation + ".receipt.tmp");
        await File.WriteAllBytesAsync(receiptCandidate, JsonSerializer.SerializeToUtf8Bytes(receipt, WebGpuShaderJson.Default.WebGpuShaderCacheReceipt), token);
        File.Move(receiptCandidate, Path.Combine(cacheDirectory, key + ".json"), overwrite: true);
        return new(wgsl, reflection, manifest, new(false, 1, native is null ? 1 : 0, compile.Elapsed.TotalMilliseconds, elapsed.Elapsed.TotalMilliseconds)
        { FrontendLoads = nativeOutput?.FrontendLoads ?? 0, LinkInvocations = nativeOutput?.LinkInvocations ?? 0,
            TargetEmissions = nativeOutput?.TargetEmissions ?? 0, RetainedModules = nativeOutput?.RetainedModules ?? 0, GlobalRecycles = nativeOutput?.GlobalRecycles ?? 0 });
    }

    // Unix distributions keep the executable in bin/ and shared compiler libraries in lib/.
    // Include versioned .so files and the extensionless executable in both cache identity and session guards.
    private static string[] CompilerFiles(string compiler)
    {
        string bin = Path.GetDirectoryName(compiler)!;
        var roots = new List<string> { bin };
        if (Path.GetFileName(bin) == "bin")
        {
            string lib = Path.Combine(Path.GetDirectoryName(bin)!, "lib");
            if (Directory.Exists(lib)) roots.Add(lib);
        }
        return roots.Where(Directory.Exists).SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            .Where(file => file == compiler || Path.GetExtension(file) is ".dll" or ".exe" or ".slang" or ".slang-module" or ".so" or ".dylib"
                || Path.GetFileName(file).Contains(".so.", StringComparison.Ordinal)
                || file.Contains("slang-standard-module", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private async Task CompileCliAsync(WebGpuShaderRequest request, string sourceRoot, string candidate,
        string wgslPath, string reflectionPath, CancellationToken token)
    {
        var infoStart = new ProcessStartInfo(compilerPath)
        {
            WorkingDirectory = sourceRoot, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string argument in new[] { request.SourceName, "-I", ".", "-target", "wgsl", "-entry", request.EntryPoint,
            "-stage", request.Stage.ToString().ToLowerInvariant(), "-O2", "-o", wgslPath, "-reflection-json", reflectionPath })
            infoStart.ArgumentList.Add(argument);
        using Process process = Process.Start(infoStart) ?? throw Fail("WEBGPU_COMPILER_START", "Slang failed to start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw Fail("WEBGPU_COMPILER_TIMEOUT", "Slang was cancelled or exceeded the 60 second compile deadline; the accepted cache is unchanged.");
        }
        string stdoutText = await stdout, stderrText = await stderr;
        await File.WriteAllTextAsync(Path.Combine(candidate, "stdout.txt"), stdoutText, Utf8, token);
        await File.WriteAllTextAsync(Path.Combine(candidate, "stderr.txt"), stderrText, Utf8, token);
        if (process.ExitCode != 0 || !File.Exists(wgslPath) || !File.Exists(reflectionPath))
            throw Fail("WEBGPU_COMPILER", $"Slang exited {process.ExitCode}. {stderrText.Trim()} Candidate: {candidate}");
    }

    private WebGpuShaderResult? ReadCache(string key, WebGpuShaderRequest request, WebGpuShaderDependencyHash[] dependencies, ShaderSourceMapEntry[] sourceMap)
    {
        string receiptPath = Path.Combine(cacheDirectory, key + ".json");
        if (!File.Exists(receiptPath)) return null;
        RefuseRedirected(receiptPath);
        try
        {
            if (new FileInfo(receiptPath).Length > 8192) return null;
            var receipt = JsonSerializer.Deserialize(File.ReadAllBytes(receiptPath), WebGpuShaderJson.Default.WebGpuShaderCacheReceipt);
            if (receipt is null || receipt.SchemaVersion != 1 || receipt.CacheKey != key ||
                !Regex.IsMatch(receipt.Generation, "^g-[0-9a-f]{32}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))) return null;
            string generation = Path.Combine(cacheDirectory, receipt.Generation);
            RefuseRedirected(generation);
            string manifestPath = Path.Combine(generation, "manifest.json"), wgslPath = Path.Combine(generation, "shader.wgsl"), reflectionPath = Path.Combine(generation, "reflection.json"), rawPath = Path.Combine(generation, "slang-output.wgsl");
            foreach (string path in new[] { manifestPath, wgslPath, reflectionPath, rawPath })
            {
                RefuseRedirected(path);
                if (!File.Exists(path) || new FileInfo(path).Length is 0 or > 4194304) return null;
            }
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            if (Hash(manifestBytes) != receipt.ManifestSha256) return null;
            var manifest = JsonSerializer.Deserialize(manifestBytes, WebGpuShaderJson.Default.WebGpuShaderManifest);
            if (manifest is null || manifest.SchemaVersion != 1 || manifest.CacheKey != key || manifest.Target != "wgsl" ||
                manifest.Profile != request.Profile || manifest.BindingAbi != request.BindingAbi ||
                manifest.CompilerSha256 != compilerSha256 || manifest.ToolchainSha256 != toolchainSha256 ||
                manifest.CompilerBackend != backend || manifest.CompilerOptions != options || manifest.NativeBridgeSha256 != bridgeSha256 ||
                manifest.OutputRecipe != WebGpuShaderOutput.Recipe ||
                manifest.SourceSha256 != Hash(Utf8.GetBytes(request.Source)) ||
                manifest.EntryPoint != request.EntryPoint || manifest.Stage != request.Stage.ToString().ToLowerInvariant() ||
                manifest.Dependencies is null || !manifest.Dependencies.SequenceEqual(dependencies) ||
                manifest.SourceMap is null || !manifest.SourceMap.SequenceEqual(sourceMap)) return null;
            byte[] wgslBytes = File.ReadAllBytes(wgslPath), reflectionBytes = File.ReadAllBytes(reflectionPath);
            if (Hash(wgslBytes) != manifest.WgslSha256 || Hash(reflectionBytes) != manifest.ReflectionSha256) return null;
            byte[] rawBytes = File.ReadAllBytes(rawPath);
            if (Hash(rawBytes) != manifest.SlangWgslSha256 || !Utf8.GetBytes(WebGpuShaderOutput.Lower(Utf8.GetString(rawBytes))).SequenceEqual(wgslBytes)) return null;
            string wgsl = Utf8.GetString(wgslBytes), reflection = Utf8.GetString(reflectionBytes);
            var abi = WebGpuShaderAbi.Inspect(wgsl, reflection, request);
            if (manifest.Bindings is null || !manifest.Bindings.SequenceEqual(abi.Bindings) ||
                manifest.VertexAttributes is null || !manifest.VertexAttributes.SequenceEqual(abi.Vertex) ||
                manifest.FragmentOutputs is null || !manifest.FragmentOutputs.SequenceEqual(abi.Outputs) ||
                manifest.UniformFields is null || !manifest.UniformFields.SequenceEqual(abi.Fields) || manifest.RequiredLimits != abi.Limits) return null;
            return new(wgsl, reflection, manifest, new(true, 0, 0, 0, 0));
        }
        catch (Exception exception) when (exception is IOException or JsonException or DecoderFallbackException or WebGpuShaderCookException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { return null; }
    }

    private static void Validate(WebGpuShaderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Source is null || Utf8.GetByteCount(request.Source) is 0 or > 1048576)
            throw Fail("WEBGPU_SOURCE_BOUNDS", "Shader source must contain between one byte and 1 MiB.");
        if (!Regex.IsMatch(request.EntryPoint, @"^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)) || !Enum.IsDefined(request.Stage))
            throw Fail("WEBGPU_ENTRY", "An explicit bounded entry identifier and valid stage are required.");
        if (request.Profile != "webgpu-core-v1" || string.IsNullOrEmpty(request.BindingAbi) || request.BindingAbi.Length > 256 || request.BindingAbi.Contains('\n'))
            throw Fail("WEBGPU_PROFILE", "Only the explicit webgpu-core-v1 profile is implemented.");
        if (request.PushUniformGroup is < 0 or >= 4 || request.PushUniformBinding is < 0 or >= 1000)
            throw Fail("WEBGPU_BINDING", "Push Uniform binding exceeds the core profile.");
        _ = WebGpuShaderInputs.OwnedPath(Path.Combine(Path.GetTempPath(), "webgpu-input-contract"), request.SourceName);
    }

    private static async Task<FileStream> LockAsync(string path, CancellationToken token)
    {
        var time = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested(); RefuseRedirected(path);
            try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (time.Elapsed < TimeSpan.FromSeconds(65)) { await Task.Delay(50, token); }
        }
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static void RefuseRedirected(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if ((Directory.Exists(current) || File.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw Fail("WEBGPU_REDIRECTED_PATH", "Cook artifacts refuse redirected paths: " + current);
        }
    }
    private static WebGpuShaderCookException Fail(string code, string message) => new(code, message);
    public void Dispose() { if (disposed) return; disposed = true; native?.Dispose(); }
}
