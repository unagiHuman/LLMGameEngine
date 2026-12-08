using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Engine.Rendering.Live;

/// <summary>Resident CoreCLR authoring compiler. It caches references, syntax trees and emitted bytes, never the accepted module.</summary>
public sealed partial class RenderLiveCompiler : IDisposable
{
    public const int MaximumSourceFiles = 32;
    public const int MaximumSourceBytes = 1024 * 1024;
    public const int MaximumTotalSourceBytes = 16 * MaximumSourceBytes;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);
    private const string ImplicitUsings = "global using System;\nglobal using System.Collections.Generic;\nglobal using System.IO;\nglobal using System.Linq;\nglobal using System.Net.Http;\nglobal using System.Threading;\nglobal using System.Threading.Tasks;\n";
    private readonly object gate = new();
    private readonly string[] sourcePaths;
    private readonly string typeName;
    private readonly Type moduleContract;
    private readonly OptimizationLevel optimizationLevel;
    private readonly Dictionary<string, SourceState> sources = new(StringComparer.OrdinalIgnoreCase);
    // Only the shader development service opts in. Four exact source versions at
    // most, each subject to the existing 1 MiB source limit; never retain modules.
    private readonly List<(string Path, SourceState State)> shaderSyntaxHistory = [];
    private MetadataReference[] references;
    private CSharpCompilation? compilation;
    private Emission? emission;
    private bool disposed;
    private int parseCount, emitCount;
    internal bool IncrementalShaderParsing { get; set; }

    public int ParseCount { get { lock (gate) return parseCount; } }
    public int EmitCount { get { lock (gate) return emitCount; } }

    private sealed record SourceState(byte[] Bytes, SyntaxTree Tree);
    private sealed record SourceInput(string Path, byte[] Bytes, string Text);
    private sealed record Emission(string SourceSha256, bool Succeeded, byte[] Image, byte[] Symbols,
        RenderLiveDiagnostic[] Diagnostics);

    public RenderLiveCompiler(string[] sourcePaths, string fullyQualifiedTypeName, Type? moduleContract = null)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            throw new NotSupportedException("LIVE_DYNAMIC_CODE_UNSUPPORTED: CoreCLR dynamic code is required.");
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullyQualifiedTypeName);
        optimizationLevel = ReadOptimizationLevel();
        this.moduleContract = moduleContract ?? typeof(IRenderLiveModule);
        if (!this.moduleContract.IsInterface || this.moduleContract.ContainsGenericParameters || !this.moduleContract.IsVisible)
            throw new ArgumentException("LIVE_MODULE_CONTRACT: Select a public closed interface.", nameof(moduleContract));
        if (sourcePaths.Length is < 1 or > MaximumSourceFiles)
            throw new ArgumentException("LIVE_SOURCE_COUNT: Supply between 1 and 32 C# source files.", nameof(sourcePaths));
        this.sourcePaths = sourcePaths.Select(path =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return Path.GetFullPath(path);
        }).Order(StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal).ToArray();
        if (this.sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != this.sourcePaths.Length)
            throw new ArgumentException("LIVE_SOURCE_DUPLICATE: A source file can only be declared once.", nameof(sourcePaths));
        typeName = fullyQualifiedTypeName;
        references = ReferencePaths().Append(this.moduleContract.Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        var globals = CSharpSyntaxTree.ParseText(SourceText.From(ImplicitUsings, Utf8, SourceHashAlgorithm.Sha256), ParseOptions, "<implicit-usings>");
        compilation = CSharpCompilation.Create("EngineRenderLiveAuthoring", [globals], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimizationLevel,
                allowUnsafe: true, deterministic: true, nullableContextOptions: NullableContextOptions.Enable,
                generalDiagnosticOption: ReportDiagnostic.Error));
        sharedAssemblies.SeedDefault();
    }

    /// <summary>Returns a fully emitted and instantiated private candidate. Compile failures never mutate previously returned candidates.</summary>
    public RenderLiveCompilationResult Compile(string buildIdentity) => Compile(buildIdentity, requireBackgroundHandoff: false);
    internal bool RequireStableSourceRead { get; set; }
    internal string? SharedSceneModuleFile { get; set; }
    internal string? SharedSceneEntryFile { get; set; }

    private string[] CurrentSourcePaths() => SharedSceneEntryFile is { } scene
        ? [SharedSceneModuleFile!, ..ThreeShaderSources.Companions(scene)]
        : sourcePaths;

    internal CSharpCompilation GetCompiledSource(string sourceSha256)
    {
        lock (gate)
        {
            if (emission is not { Succeeded: true } current || current.SourceSha256 != sourceSha256)
                throw new InvalidOperationException("LIVE_EMISSION_UNAVAILABLE");
            return compilation!;
        }
    }

    // A ready candidate can wait while the author saves again. Re-read and hash the
    // same bounded inputs immediately before installation; file timestamps are not proof.
    internal bool MatchesCurrentSources(string expected)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int total = 0;
            var input = CurrentSourcePaths().Select(path =>
            {
                var source = ReadSource(path);
                total = checked(total + source.Bytes.Length);
                if (total > MaximumTotalSourceBytes)
                    throw new SourceException("LIVE_SOURCE_TOTAL_SIZE", path, "All source files together must be at most 16MiB.");
                return source;
            }).ToArray();
            return StringComparer.Ordinal.Equals(SourceHash(input), expected);
        }
    }

    /// <summary>When required, inspect the shared background marker before executing a module constructor.
    /// An unmarked entry retains its successful emission and returns LIVE_BACKGROUND_HANDOFF_NOT_DECLARED;
    /// callers may explicitly retry normal authoring on Main with the same cached emission.</summary>
    public RenderLiveCompilationResult Compile(string buildIdentity, bool requireBackgroundHandoff)
    {
        ArgumentNullException.ThrowIfNull(buildIdentity);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var clock = Stopwatch.StartNew(); string sourceSha256 = "";
            double inputMilliseconds = 0;
            try
            {
                int totalSourceBytes=0;
                var input = CurrentSourcePaths().Select(path=>
                {
                    var source=ReadSource(path);
                    totalSourceBytes=checked(totalSourceBytes+source.Bytes.Length);
                    if(totalSourceBytes>MaximumTotalSourceBytes)
                        throw new SourceException("LIVE_SOURCE_TOTAL_SIZE",path,"All source files together must be at most 16MiB.");
                    return source;
                }).ToArray();
                sourceSha256 = SourceHash(input);
                string? rawSha256 = null;
                if (RequireStableSourceRead)
                {
                    if (input.Length == 1) rawSha256 = Convert.ToHexString(SHA256.HashData(input[0].Bytes));
                    else if (SharedSceneModuleFile is { } module && SharedSceneEntryFile is { } scene)
                    {
                        var bytes = input.ToDictionary(item => item.Path, item => item.Bytes, StringComparer.OrdinalIgnoreCase);
                        rawSha256 = ThreeShaderSources.Hash(module, scene, input.Skip(1).Select(item => item.Path),
                            path => SHA256.HashData(bytes[path]));
                    }
                }
                inputMilliseconds = clock.Elapsed.TotalMilliseconds;
                bool reused = emission?.SourceSha256 == sourceSha256;
                if (!reused)
                {
                    if (SharedSceneEntryFile is not null)
                    {
                        var active = input.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        foreach (string removed in sources.Keys.Where(path => !active.Contains(path)).ToArray())
                        {
                            compilation = compilation!.RemoveSyntaxTrees(sources[removed].Tree);
                            sources.Remove(removed);
                        }
                    }
                    foreach (var file in input)
                    {
                        if (sources.TryGetValue(file.Path, out var prior) && prior.Bytes.AsSpan().SequenceEqual(file.Bytes)) continue;
                        SyntaxTree tree;
                        int cached = IncrementalShaderParsing ? shaderSyntaxHistory.FindIndex(item =>
                            StringComparer.OrdinalIgnoreCase.Equals(item.Path, file.Path) && item.State.Bytes.AsSpan().SequenceEqual(file.Bytes)) : -1;
                        if (cached >= 0) { tree = shaderSyntaxHistory[cached].State.Tree; shaderSyntaxHistory.RemoveAt(cached); }
                        else
                        {
                            tree = IncrementalShaderParsing && prior is not null
                                ? ParseChanged(prior.Tree, file.Text)
                                : CSharpSyntaxTree.ParseText(SourceText.From(file.Text, Utf8, SourceHashAlgorithm.Sha256), ParseOptions, file.Path);
                            parseCount++;
                        }
                        if (IncrementalShaderParsing && prior is not null)
                        {
                            shaderSyntaxHistory.Add((file.Path, prior));
                            if (shaderSyntaxHistory.Count > 4) shaderSyntaxHistory.RemoveAt(0);
                        }
                        compilation = prior is null ? compilation!.AddSyntaxTrees(tree) : compilation!.ReplaceSyntaxTree(prior.Tree, tree);
                        sources[file.Path] = new(file.Bytes, tree);
                    }
                    using var pe = new MemoryStream(); using var pdb = new MemoryStream();
                    // Emit produces compiler diagnostics too. Do not perform another full GetDiagnostics/Emit pass.
                    var emitted = compilation!.Emit(pe, pdb, options: new EmitOptions(
                        debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: "EngineRenderLiveAuthoring.pdb"));
                    emitCount++;
                    emission = new(sourceSha256, emitted.Success, emitted.Success ? pe.ToArray() : [],
                        emitted.Success ? pdb.ToArray() : [], emitted.Diagnostics.Select(ToDiagnostic).ToArray());
                }
                clock.Stop();
                var current = emission!;
                if (!current.Succeeded) return new(false, current.Diagnostics.ToArray(), clock.Elapsed.TotalMilliseconds, sourceSha256, null, reused)
                    { InputMilliseconds = inputMilliseconds, SingleSourceBytesSha256 = rawSha256 };
                return LoadCandidate(current, buildIdentity, clock.Elapsed.TotalMilliseconds, reused, requireBackgroundHandoff)
                    with { InputMilliseconds = inputMilliseconds, SingleSourceBytesSha256 = rawSha256 };
            }
            catch (Exception error) when (Recoverable(error))
            {
                clock.Stop();
                string code = error is SourceException source ? source.Code : "LIVE_COMPILER_FAILURE";
                string? file = error is SourceException input ? input.SourcePath : null;
                return new(false, [Failure(code, error.Message, file)], clock.Elapsed.TotalMilliseconds, sourceSha256, null, false)
                    { InputMilliseconds = inputMilliseconds };
            }
        }
    }

    internal static SyntaxTree ParseChanged(SyntaxTree previous, string value)
    {
        var old = previous.GetText();
        int prefix = 0, limit = Math.Min(old.Length, value.Length);
        while (prefix < limit && old[prefix] == value[prefix]) prefix++;
        int oldEnd = old.Length, newEnd = value.Length;
        while (oldEnd > prefix && newEnd > prefix && old[oldEnd - 1] == value[newEnd - 1]) { oldEnd--; newEnd--; }
        if (prefix == old.Length && prefix == value.Length) return previous;
        var changed = old.WithChanges(new TextChange(new TextSpan(prefix, oldEnd - prefix), value.Substring(prefix, newEnd - prefix)));
        return previous.WithChangedText(changed);
    }

    /// <summary>Optionally save the last successful full emission, including one whose module constructor was rejected.</summary>
    public void SaveLastEmission(string directory)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            if (emission is not { Succeeded: true })
                throw new InvalidOperationException("LIVE_EMISSION_UNAVAILABLE: No successful full emission is available.");
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(Path.Combine(directory, "module.dll"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(emission.Image);
            using (var stream = new FileStream(Path.Combine(directory, "module.pdb"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(emission.Symbols);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private RenderLiveCompilationResult LoadCandidate(Emission product, string buildIdentity, double compileMilliseconds, bool reused,
        bool requireBackgroundHandoff)
    {
        var clock = Stopwatch.StartNew(); var stages = new ModuleLoadStages();
        stages.Begin(ModuleLoadStage.ContextCreation);
        var context = new SharedAuthoringContext(sharedAssemblies);
        var weak = new WeakReference(context, trackResurrection: true);
        stages.Begin(ModuleLoadStage.AssemblyLoad);
        try
        {
            using var pe = new MemoryStream(product.Image, writable: false);
            using var pdb = new MemoryStream(product.Symbols, writable: false);
            var assembly = context.LoadFromStream(pe, pdb);
            stages.Begin(ModuleLoadStage.TypeValidation);
            var type = assembly.GetType(typeName, throwOnError: false, ignoreCase: false);
            if (type is null) throw new ModuleException("LIVE_MODULE_TYPE", "Module type '" + typeName + "' was not found.");
            if (!type.IsVisible || type.IsAbstract || type.ContainsGenericParameters || !moduleContract.IsAssignableFrom(type))
                throw new ModuleException("LIVE_MODULE_CONTRACT", "The entry must be a public concrete " + moduleContract.FullName + " using the shared engine contract.");
            if (requireBackgroundHandoff && !typeof(IRenderLiveBackgroundModule).IsAssignableFrom(type))
                throw new ModuleException("LIVE_BACKGROUND_HANDOFF_NOT_DECLARED",
                    "The module must explicitly implement IRenderLiveBackgroundModule before its constructor and initial authoring may execute on a preparation worker.");
            stages.Begin(ModuleLoadStage.ConstructorLookup);
            var constructor = type.GetConstructor([typeof(string)]);
            if (constructor is null) throw new ModuleException("LIVE_MODULE_CONSTRUCTOR", "The entry requires a public constructor(string identity).");
            stages.Begin(ModuleLoadStage.ConstructorInvocation);
            var instance = constructor.Invoke([buildIdentity]);
            stages.Begin(ModuleLoadStage.CandidateCreation);
            var candidate = new RenderLiveCandidate(context, assembly, instance, product.Image, product.Symbols, product.SourceSha256);
            stages.End();
            clock.Stop();
            return new(true, product.Diagnostics.ToArray(), compileMilliseconds, product.SourceSha256, candidate, reused, clock.Elapsed.TotalMilliseconds)
                { ModuleLoadTiming = stages.Receipt(context, clock.Elapsed.TotalMilliseconds) };
        }
        catch (Exception error) when (Recoverable(error))
        {
            stages.Begin(ModuleLoadStage.RejectedRetirement);
            context.Unload(); stages.End(); clock.Stop();
            var cause = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
            string code = error is ModuleException module ? module.Code : error is TargetInvocationException ? "LIVE_MODULE_CONSTRUCTOR_FAILED" : "LIVE_MODULE_LOAD";
            return new(false, [..product.Diagnostics, Failure(code, cause.GetType().Name + ": " + cause.Message)],
                compileMilliseconds, product.SourceSha256, null, reused, clock.Elapsed.TotalMilliseconds, weak)
                { ModuleLoadTiming = stages.Receipt(context, clock.Elapsed.TotalMilliseconds) };
        }
    }

    private SourceInput ReadSource(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                RequireStableSourceRead ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaximumSourceBytes) throw new SourceException("LIVE_SOURCE_SIZE", path, "Each source file must be at most 1MiB.");
            byte[] bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new SourceException("LIVE_SOURCE_CHANGED", path, "The source grew during its bounded read; retry the saved version.");
            var textBytes = bytes.AsSpan();
            if (textBytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) textBytes = textBytes[3..];
            return new(path, bytes, Utf8.GetString(textBytes));
        }
        catch (DecoderFallbackException error) { throw new SourceException("LIVE_SOURCE_UTF8", path, "Source must be valid UTF-8: " + error.Message); }
        catch (IOException error) when (error is not SourceException) { throw new SourceException("LIVE_SOURCE_READ", path, error.Message); }
        catch (UnauthorizedAccessException error) { throw new SourceException("LIVE_SOURCE_READ", path, error.Message); }
    }

    private static OptimizationLevel ReadOptimizationLevel()
    {
        string? value = Environment.GetEnvironmentVariable("ENGINE_RENDER_LIVE_OPTIMIZATION");
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "debug", StringComparison.OrdinalIgnoreCase))
            return OptimizationLevel.Debug;
        if (string.Equals(value.Trim(), "release", StringComparison.OrdinalIgnoreCase))
            return OptimizationLevel.Release;
        throw new ArgumentException("LIVE_OPTIMIZATION_MODE: ENGINE_RENDER_LIVE_OPTIMIZATION must be debug or release.");
    }

    private string SourceHash(SourceInput[] input)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Debug retains the original byte-for-byte cache identity. Capture the mode
        // once per compiler so a later process environment edit cannot relabel an emission.
        string optimization = optimizationLevel == OptimizationLevel.Release ? "Release" : "Debug";
        hash.AppendData(Utf8.GetBytes("engine-render-live-v1\nCSharp14\n" + optimization + "\nNullableEnable\n" + typeName + "\n" + ImplicitUsings));
        if (moduleContract != typeof(IRenderLiveModule)) hash.AppendData(Utf8.GetBytes("\ncontract:" + moduleContract.AssemblyQualifiedName + "\n"));
        Span<byte> length = stackalloc byte[8];
        foreach (var source in input)
        {
            var path = Utf8.GetBytes(source.Path.Replace('\\', '/'));
            BinaryPrimitives.WriteInt64LittleEndian(length, path.Length); hash.AppendData(length); hash.AppendData(path);
            BinaryPrimitives.WriteInt64LittleEndian(length, source.Bytes.Length); hash.AppendData(length); hash.AppendData(source.Bytes);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static IEnumerable<string> ReferencePaths()
    {
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not string trusted)
            throw new NotSupportedException("LIVE_RUNTIME_REFERENCES: CoreCLR runtime references are unavailable.");
        var required = new[] { typeof(IRenderLiveModule).Assembly.Location, typeof(RenderAuthoringComposer).Assembly.Location,
            typeof(RenderSceneFrame).Assembly.Location };
        if (required.Any(string.IsNullOrEmpty)) throw new NotSupportedException("LIVE_REFERENCE_LOCATION: Shared engine assemblies must have file locations.");
        return trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Concat(required)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal);
    }

    private static RenderLiveDiagnostic ToDiagnostic(Diagnostic value)
    {
        var location = value.Location.IsInSource ? value.Location.GetLineSpan() : default;
        return new(value.Id, value.Severity.ToString(), value.GetMessage(CultureInfo.InvariantCulture),
            value.Location.IsInSource ? location.Path : null,
            value.Location.IsInSource ? location.StartLinePosition.Line + 1 : 0,
            value.Location.IsInSource ? location.StartLinePosition.Character + 1 : 0);
    }
    private static RenderLiveDiagnostic Failure(string code, string message, string? file = null) => new(code, "Error", message, file, 0, 0);
    private static bool Recoverable(Exception error) => error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);
    private sealed class SourceException(string code, string path, string message) : IOException(message)
    { public string Code { get; } = code; public string SourcePath { get; } = path; }
    private sealed class ModuleException(string code, string message) : Exception(message)
    { public string Code { get; } = code; }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true; compilation = null; emission = null; sources.Clear(); references = [];
            sharedAssemblies.Clear();
            shaderSyntaxHistory.Clear();
        }
    }
}
