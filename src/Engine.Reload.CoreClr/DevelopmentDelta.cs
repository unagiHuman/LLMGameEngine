using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace Engine.Reload.CoreClr;

/// <summary>
/// Development-only method delta preparation. The caller owns candidate validation,
/// quiescence, state and the decision to publish; preparation never updates the active assembly.
/// This uses the same Roslyn/portable-PDB/MetadataUpdater mechanism as GameplayModule.
/// </summary>
public sealed class DevelopmentDelta : IDisposable
{
    private readonly MetadataReference[] references;
    private readonly string assemblyName;
    private readonly string[] paths;
    private CSharpCompilation compilation;
    private ModuleMetadata metadata;
    private MemoryStream peStream;
    private PEReader peReader;
    private EmitBaseline baseline;
    private AssemblyLoadContext? context;
    private Assembly? assembly;
    private bool disposed;
    private bool quarantined;
    private int generation;
    private readonly object owner = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);

    public Assembly Assembly
    {
        get { EnsureUsable(); return assembly!; }
    }
    public WeakReference ContextWeakReference { get; }
    public int Generation => generation;

    public DevelopmentDelta(string assemblyName, IReadOnlyDictionary<string, string> sources, IEnumerable<string> referencePaths)
    {
        if (!System.Reflection.Metadata.MetadataUpdater.IsSupported) throw new InvalidOperationException("METHOD_UPDATE_DISABLED");
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(referencePaths);
        if (sources.Count is < 1 or > 32) throw new ArgumentException("LIVE_SOURCE_COUNT");
        this.assemblyName = assemblyName;
        paths = sources.Keys.Order(StringComparer.Ordinal).ToArray();
        references = referencePaths.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        compilation = Compile(sources);
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        var emitted = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: assemblyName + ".pdb"));
        if (!emitted.Success) throw new InvalidOperationException("GAME_DEV_BASELINE_COMPILE: " + string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        byte[] image = pe.ToArray(), symbols = pdb.ToArray();
        context = new AssemblyLoadContext("dev-rules-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        ContextWeakReference = new WeakReference(context, trackResurrection: true);
        using (var p = new MemoryStream(image, false)) using (var d = new MemoryStream(symbols, false)) assembly = context.LoadFromStream(p, d);
        metadata = ModuleMetadata.CreateFromImage(image);
        peStream = new MemoryStream(image, false);
        peReader = new PEReader(peStream);
        var reader = peReader.GetMetadataReader();
        baseline = EmitBaseline.CreateInitialBaseline(compilation, metadata, _ => default,
            method => { var rva = reader.GetMethodDefinition(method).RelativeVirtualAddress; return rva == 0 ? default : peReader.GetMethodBody(rva).LocalSignature; },
            hasPortableDebugInformation: true);
    }

    /// <summary>Prepares a method-only delta or returns the emitted full candidate for a separate ALC swap.</summary>
    public DevelopmentDeltaPreparation Prepare(IReadOnlyDictionary<string, string> sources)
    {
        EnsureUsable();
        var candidate = CompileCandidate(sources);
        using var image = new MemoryStream(); using var symbols = new MemoryStream();
        var full = candidate.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: assemblyName + ".pdb"));
        var diagnostics = full.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(Diagnostic).ToArray();
        if (!full.Success) return new("compile-failed", diagnostics, [], [], null, null, null, null, null, generation, owner);
        if (!SameMethodShapes(compilation, candidate))
            return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        var edits = new List<SemanticEdit>();
        for (int i = 0; i < paths.Length; i++)
        {
            var before = compilation.SyntaxTrees.ElementAt(i); var after = candidate.SyntaxTrees.ElementAt(i);
            var oldNodes = before.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var newNodes = after.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            for (int j = 0; j < oldNodes.Length; j++)
            {
                if (SyntaxFactory.AreEquivalent(oldNodes[j].Body, newNodes[j].Body) && SyntaxFactory.AreEquivalent(oldNodes[j].ExpressionBody, newNodes[j].ExpressionBody)) continue;
                // The Alpha path deliberately excludes synthesized methods and state machines.
                // Preserve that boundary here; a full candidate may handle these changes later.
                if (HasUnsupportedBody(oldNodes[j]) || HasUnsupportedBody(newNodes[j]))
                    return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
                var oldMethod = compilation.GetSemanticModel(before).GetDeclaredSymbol(oldNodes[j]);
                var newMethod = candidate.GetSemanticModel(after).GetDeclaredSymbol(newNodes[j]);
                if (oldMethod is null || newMethod is null) return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
                edits.Add(new SemanticEdit(SemanticEditKind.Update, oldMethod, newMethod, syntaxMap: null, runtimeRudeEdit: null));
            }
        }
        if (edits.Count == 0) return new("unchanged", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        using var md = new MemoryStream(); using var il = new MemoryStream(); using var pdb = new MemoryStream();
        var delta = candidate.EmitDifference(baseline, edits, isAddedSymbol: _ => false, metadataStream: md, ilStream: il, pdbStream: pdb);
        if (!delta.Success || delta.Baseline is null)
            return new("assembly-swap-required", delta.Diagnostics.Select(Diagnostic).ToArray(), image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        return new("method-body", diagnostics, image.ToArray(), symbols.ToArray(), md.ToArray(), il.ToArray(), pdb.ToArray(), candidate, delta.Baseline, generation, owner);
    }

    /// <summary>Applies only the previously prepared method delta after caller validation and quiescence.</summary>
    public void CommitMethod(DevelopmentDeltaPreparation prepared)
    {
        EnsureUsable();
        ArgumentNullException.ThrowIfNull(prepared);
        if (!ReferenceEquals(prepared.Owner, owner) || prepared.Classification != "method-body" || prepared.Generation != generation || prepared.MetadataDelta is null || prepared.IlDelta is null || prepared.PdbDelta is null || prepared.Compilation is null || prepared.Baseline is null)
            throw new InvalidOperationException("GAME_DEV_DELTA_STALE");
        // If the runtime throws, the outcome is not a transactional rollback. Do
        // not let this owner issue further updates to an uncertain generation.
        quarantined = true;
        System.Reflection.Metadata.MetadataUpdater.ApplyUpdate(assembly!, prepared.MetadataDelta, prepared.IlDelta, prepared.PdbDelta);
        compilation = prepared.Compilation; baseline = prepared.Baseline; generation++;
        quarantined = false;
    }

    /// <summary>
    /// Quarantines this generation after an exception in updated code. The caller
    /// must stop invoking all previously obtained instances and delegates, restore
    /// a separate accepted generation from a checkpoint, and dispose this owner.
    /// This does not undo side effects or invalidate references already handed out.
    /// </summary>
    public void Quarantine() { ObjectDisposedException.ThrowIf(disposed, this); quarantined = true; }

    private void EnsureUsable()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (quarantined) throw new InvalidOperationException("GAME_DEV_DELTA_QUARANTINED");
    }

    private CSharpCompilation Compile(IReadOnlyDictionary<string, string> sources)
    {
        ValidateSources(sources);
        var trees = paths.Select(path =>
        {
            return ParseSource(path, sources[path]);
        }).ToArray();
        return CSharpCompilation.Create(assemblyName, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug,
                deterministic: true, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));
    }

    private CSharpCompilation CompileCandidate(IReadOnlyDictionary<string, string> sources)
    {
        ValidateSources(sources);
        var candidate = compilation;
        var trees = compilation.SyntaxTrees.ToArray();
        for (int i = 0; i < paths.Length; i++)
        {
            string source = sources[paths[i]];
            if (!string.Equals(trees[i].GetText().ToString(), source, StringComparison.Ordinal))
                candidate = candidate.ReplaceSyntaxTree(trees[i], ParseSource(paths[i], source));
        }
        return candidate;
    }

    private void ValidateSources(IReadOnlyDictionary<string, string> sources)
    {
        if (sources.Count != paths.Length || paths.Any(path => !sources.ContainsKey(path))) throw new ArgumentException("GAME_DEV_SOURCE_SET");
        int total = 0;
        foreach (string path in paths)
        {
            int bytes = Utf8.GetByteCount(sources[path]);
            total = checked(total + bytes);
            if (bytes > 1_048_576 || total > 16 * 1_048_576) throw new ArgumentException("LIVE_SOURCE_SIZE");
        }
    }

    private static SyntaxTree ParseSource(string path, string source) =>
        CSharpSyntaxTree.ParseText(SourceText.From(source, Utf8, SourceHashAlgorithm.Sha256), ParseOptions, path);

    private static bool SameMethodShapes(CSharpCompilation before, CSharpCompilation after)
    {
        var oldTrees = before.SyntaxTrees.ToArray(); var newTrees = after.SyntaxTrees.ToArray();
        if (oldTrees.Length != newTrees.Length) return false;
        for (int i = 0; i < oldTrees.Length; i++)
        {
            var a = oldTrees[i].GetRoot(); var b = newTrees[i].GetRoot();
            var am = a.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            var bm = b.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            if (am.Length != bm.Length) return false;
            static MethodDeclarationSyntax Strip(MethodDeclarationSyntax m) => m.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default);
            if (!SyntaxFactory.AreEquivalent(a.ReplaceNodes(am, (node, _) => Strip(node)), b.ReplaceNodes(bm, (node, _) => Strip(node)))) return false;
        }
        return true;
    }

    private static bool HasUnsupportedBody(MethodDeclarationSyntax method) => method.DescendantNodes().Any(node =>
        node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or AwaitExpressionSyntax or YieldStatementSyntax);

    private static DevelopmentDeltaDiagnostic Diagnostic(Diagnostic d)
    {
        var span = d.Location.IsInSource ? d.Location.GetLineSpan() : default;
        return new(d.Id, d.Severity.ToString(), d.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            d.Location.IsInSource ? span.Path : null, d.Location.IsInSource ? span.StartLinePosition.Line + 1 : 0,
            d.Location.IsInSource ? span.StartLinePosition.Character + 1 : 0);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; assembly = null; metadata.Dispose(); peReader.Dispose(); peStream.Dispose();
        context?.Unload(); context = null;
    }
}

public sealed record DevelopmentDeltaDiagnostic(string Code, string Severity, string Message, string? File, int Line, int Column);

public sealed class DevelopmentDeltaPreparation
{
    internal DevelopmentDeltaPreparation(string classification, DevelopmentDeltaDiagnostic[] diagnostics, byte[] image, byte[] symbols,
        byte[]? metadataDelta, byte[]? ilDelta, byte[]? pdbDelta, CSharpCompilation? compilation, EmitBaseline? baseline, int generation, object owner)
    { Classification = classification; Diagnostics = diagnostics; Image = image; Symbols = symbols; MetadataDelta = metadataDelta; IlDelta = ilDelta; PdbDelta = pdbDelta; Compilation = compilation; Baseline = baseline; Generation = generation; Owner = owner; }
    public string Classification { get; }
    public DevelopmentDeltaDiagnostic[] Diagnostics { get; }
    public byte[] Image { get; }
    public byte[] Symbols { get; }
    internal byte[]? MetadataDelta { get; }
    internal byte[]? IlDelta { get; }
    internal byte[]? PdbDelta { get; }
    internal CSharpCompilation? Compilation { get; }
    internal EmitBaseline? Baseline { get; }
    internal int Generation { get; }
    internal object Owner { get; }
}
