using System.Diagnostics;
using System.Reflection;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Engine.Reload.CoreClr;

public sealed record DevelopmentSetupDecision(string Decision, string Reason)
{
    public string? StaticStateReason { get; init; }
    public bool DeclarationShapeChanged { get; init; }
}

/// <summary>
/// Development-only method delta preparation. The caller owns candidate validation,
/// quiescence, state and the decision to publish; preparation never updates the active assembly.
/// This uses the same Roslyn/portable-PDB/MetadataUpdater mechanism as GameplayModule.
/// </summary>
public sealed class DevelopmentDelta : IDisposable
{
    private const int MaximumSourceFiles = 512;
    private readonly bool three;
    private bool ThreeSource(string path) => three && path.StartsWith("AuthorShaders/", StringComparison.OrdinalIgnoreCase);
    private readonly MetadataReference[] references;
    private readonly DevelopmentReferenceSet referenceSet;
    private readonly string assemblyName;
    private readonly string[] paths;
    private CSharpCompilation compilation;
    private (CSharpCompilation Baseline, CSharpCompilation Candidate)? analyzedCandidate;
    private ModuleMetadata metadata;
    private MemoryStream peStream;
    private PEReader peReader;
    private readonly MetadataReaderProvider pdbReader;
    private EmitBaseline baseline;
    private AssemblyLoadContext? context;
    private Assembly? assembly;
    private bool disposed;
    private bool quarantined;
    private int generation;
    private readonly object owner = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14);
    // Portable PDB custom debug information used by Roslyn's EnC baseline.
    private static readonly Guid EncLocalSlots = new("755F52A8-91C5-45BE-B4B8-209571E552BD");
    private static readonly Guid EncClosures = new("A643004C-0240-496F-A783-30D64F4979DE");

    public Assembly Assembly
    {
        get { EnsureUsable(); return assembly!; }
    }
    public WeakReference ContextWeakReference { get; }
    public int Generation => generation;

    /// <summary>Locate the declaration in the accepted sources, even if the file on disk has since changed.</summary>
    public string? GuiInitializer(string declaringType, string member)
    {
        EnsureUsable();
        var type = compilation.Assembly.GetTypeByMetadataName(declaringType);
        if (type?.GetMembers(member) is not [var symbol]) return null;
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var value = reference.GetSyntax() switch
            {
                VariableDeclaratorSyntax field => field.Initializer?.Value,
                PropertyDeclarationSyntax property => property.Initializer?.Value,
                _ => null
            };
            if (value is null) continue;
            var location = value.GetLocation().GetLineSpan();
            return $"{location.Path}:{location.StartLinePosition.Line + 1}";
        }
        return null;
    }

    public static DevelopmentReferenceSet CreateReferenceSet(IEnumerable<string> referencePaths) => new(referencePaths);

    /// <summary>Constructs an isolated, immutable set of explicitly hashed managed assemblies.
    /// The caller remains responsible for authenticating the package closure and its inputs.</summary>
    public static DevelopmentReferenceSet CreateReferenceSetWithIsolatedAssemblies(IEnumerable<string> referencePaths, IReadOnlyDictionary<string, string> isolatedAssemblies)
        => new(referencePaths, isolatedAssemblies);

    public DevelopmentDelta(string assemblyName, IReadOnlyDictionary<string, string> sources, IEnumerable<string> referencePaths)
        : this(assemblyName, sources, CreateReferenceSet(referencePaths)) { }

    public DevelopmentDelta(string assemblyName, IReadOnlyDictionary<string, string> sources, DevelopmentReferenceSet referenceSet)
        : this(assemblyName, sources, referenceSet, preflightSkeletonScene: false) { }

    public DevelopmentDelta(string assemblyName, IReadOnlyDictionary<string, string> sources, DevelopmentReferenceSet referenceSet,
        bool preflightSkeletonScene)
        : this(assemblyName, sources, referenceSet, preflightSkeletonScene, optimizeThreeFactory: false) { }

    public DevelopmentDelta(string assemblyName, IReadOnlyDictionary<string, string> sources, DevelopmentReferenceSet referenceSet,
        bool preflightSkeletonScene, bool optimizeThreeFactory)
    {
        if (!System.Reflection.Metadata.MetadataUpdater.IsSupported) throw new InvalidOperationException("METHOD_UPDATE_DISABLED");
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(referenceSet);
        three = sources.Keys.Contains("AuthorShaders/ThreeScene.cs", StringComparer.OrdinalIgnoreCase);
        if (sources.Count < 1 || sources.Keys.Count(path => !ThreeSource(path)) > MaximumSourceFiles)
            throw new ArgumentException("LIVE_SOURCE_COUNT");
        this.assemblyName = assemblyName;
        paths = sources.Keys.Order(StringComparer.Ordinal).ToArray();
        this.referenceSet = referenceSet;
        references = referenceSet.References;
        compilation = Compile(sources);
        if (preflightSkeletonScene) SkeletonDevelopmentSafety.ValidateStartupDeclarations(compilation);
        // A combined edit already needs its own assembly. Let the JIT optimize
        // procedural generation in that owner, including its helper files.
        if (three && optimizeThreeFactory && !System.Diagnostics.Debugger.IsAttached)
            compilation = compilation.WithOptions(compilation.Options.WithOptimizationLevel(OptimizationLevel.Release));
        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        var emitted = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: assemblyName + ".pdb"));
        if (!emitted.Success) throw new InvalidOperationException("GAME_DEV_BASELINE_COMPILE: " + string.Join("; ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        byte[] image = pe.ToArray(), symbols = pdb.ToArray();
        context = referenceSet.CreateContext();
        ContextWeakReference = new WeakReference(context, trackResurrection: true);
        using (var p = new MemoryStream(image, false)) using (var d = new MemoryStream(symbols, false)) assembly = context.LoadFromStream(p, d);
        metadata = ModuleMetadata.CreateFromImage(image);
        peStream = new MemoryStream(image, false);
        peReader = new PEReader(peStream);
        pdbReader = MetadataReaderProvider.FromPortablePdbImage(ImmutableArray.Create(symbols));
        var reader = peReader.GetMetadataReader();
        baseline = EmitBaseline.CreateInitialBaseline(compilation, metadata, ReadMethodDebugInformation,
            method => { var rva = reader.GetMethodDefinition(method).RelativeVirtualAddress; return rva == 0 ? default : peReader.GetMethodBody(rva).LocalSignature; },
            hasPortableDebugInformation: true);
    }

    private EditAndContinueMethodDebugInformation ReadMethodDebugInformation(MethodDefinitionHandle method)
    {
        var reader = pdbReader.GetMetadataReader();
        ImmutableArray<byte> slots = default, closures = default;
        foreach (var handle in reader.GetCustomDebugInformation(method))
        {
            var entry = reader.GetCustomDebugInformation(handle);
            var kind = reader.GetGuid(entry.Kind);
            if (kind == EncLocalSlots) slots = ImmutableArray.Create(reader.GetBlobBytes(entry.Value));
            if (kind == EncClosures) closures = ImmutableArray.Create(reader.GetBlobBytes(entry.Value));
        }
        return EditAndContinueMethodDebugInformation.Create(slots, closures);
    }

    /// <summary>Prepares a method-only delta or returns the emitted full candidate for a separate ALC swap.</summary>
    public DevelopmentDeltaPreparation Prepare(IReadOnlyDictionary<string, string> sources)
    {
        EnsureUsable();
        var analyzed = analyzedCandidate;
        analyzedCandidate = null;
        // The host analyzes Setup before it attempts a method-only delta. Reuse
        // that compilation and its bound symbols for the same accepted baseline
        // and exact candidate source. Emit and all delta checks still run.
        var candidate = analyzed is { } previous && ReferenceEquals(previous.Baseline, compilation) &&
            sources.Count == paths.Length && previous.Candidate.SyntaxTrees.All(tree =>
                sources.TryGetValue(tree.FilePath, out string? source) && tree.GetText().ToString() == source)
            ? previous.Candidate : CompileCandidate(sources);
        using var image = new MemoryStream(); using var symbols = new MemoryStream();
        var full = candidate.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: assemblyName + ".pdb"));
        var diagnostics = full.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(Diagnostic).ToArray();
        if (!full.Success) return new("compile-failed", diagnostics, [], [], null, null, null, null, null, generation, owner);
        // MetadataUpdater cannot patch an optimized assembly. The next logic-only
        // edit replaces it with the normal editable baseline.
        if (compilation.Options.OptimizationLevel == OptimizationLevel.Release || !SameMethodShapes(compilation, candidate))
            return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        var edits = new List<SemanticEdit>();
        for (int i = 0; i < paths.Length; i++)
        {
            var before = compilation.SyntaxTrees.ElementAt(i); var after = candidate.SyntaxTrees.ElementAt(i);
            if (ReferenceEquals(before, after)) continue;
            var oldNodes = BodyDeclarations(before.GetRoot());
            var newNodes = BodyDeclarations(after.GetRoot());
            for (int j = 0; j < oldNodes.Length; j++)
            {
                var oldBody = Bodies(oldNodes[j]); var newBody = Bodies(newNodes[j]);
                if (SyntaxFactory.AreEquivalent(oldBody.Body, newBody.Body) && SyntaxFactory.AreEquivalent(oldBody.Expression, newBody.Expression)) continue;
                var oldModel = compilation.GetSemanticModel(before); var newModel = candidate.GetSemanticModel(after);
                if (HasUnsupportedSynthesis(oldNodes[j], oldModel) || HasUnsupportedSynthesis(newNodes[j], newModel) ||
                    !TryMapUnchangedLambdas(oldNodes[j], newNodes[j], oldModel, newModel, out var syntaxMap))
                    return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
                var oldMethod = MethodSymbol(oldModel, oldNodes[j]);
                var newMethod = MethodSymbol(newModel, newNodes[j]);
                if (oldMethod is null || newMethod is null) return new("assembly-swap-required", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
                // Updating a constructor does not reinitialize existing objects or statics.
                if (oldMethod.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor)
                    return new("initialization-changed", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
                edits.Add(new SemanticEdit(SemanticEditKind.Update, oldMethod, newMethod, syntaxMap, runtimeRudeEdit: null));
            }
        }
        if (edits.Count == 0) return new("unchanged", diagnostics, image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        using var md = new MemoryStream(); using var il = new MemoryStream(); using var pdb = new MemoryStream();
        var delta = candidate.EmitDifference(baseline, edits, isAddedSymbol: _ => false, metadataStream: md, ilStream: il, pdbStream: pdb);
        if (!delta.Success || delta.Baseline is null)
            return new("assembly-swap-required", delta.Diagnostics.Select(Diagnostic).ToArray(), image.ToArray(), symbols.ToArray(), null, null, null, candidate, null, generation, owner);
        return new("method-body", diagnostics, image.ToArray(), symbols.ToArray(), md.ToArray(), il.ToArray(), pdb.ToArray(), candidate, delta.Baseline, generation, owner);
    }

    /// <summary>Determines whether changed game code can affect retained scene construction.</summary>
    public DevelopmentSetupDecision AnalyzeSetupScene(IReadOnlyDictionary<string, string> sources)
    {
        EnsureUsable();
        string? timing = Environment.GetEnvironmentVariable("ENGINE_DEV_DEPENDENCY_TIMING");
        long started = timing is null ? 0 : Stopwatch.GetTimestamp();
        analyzedCandidate = null;
        var candidate = CompileCandidate(sources);
        var previousSetup = new DevelopmentSetupAnalysis(compilation);
        var candidateSetup = new DevelopmentSetupAnalysis(candidate);
        var changed = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        var nextMethods = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        var structural = new List<string>();
        bool sameShape = SameMethodShapes(compilation, candidate);
        foreach (var (before, after) in compilation.SyntaxTrees.Zip(candidate.SyntaxTrees))
        {
            if (ReferenceEquals(before, after)) continue;
            if (!sameShape)
            {
                DevelopmentSetupAnalysis.CollectDeclarationChanges(compilation, candidate, before, after, changed, structural);
                continue;
            }
            var model = previousSetup.Model(before);
            var nextModel = candidateSetup.Model(after);
            foreach (var (oldNode, newNode) in BodyDeclarations(before.GetRoot()).Zip(BodyDeclarations(after.GetRoot())))
            {
                var (oldBody, oldExpression) = Bodies(oldNode);
                var (newBody, newExpression) = Bodies(newNode);
                if (SyntaxFactory.AreEquivalent(oldBody, newBody) && SyntaxFactory.AreEquivalent(oldExpression, newExpression)) continue;
                if (MethodSymbol(model, oldNode) is { } method) changed[method] = method.ToDisplayString();
                else structural.Add(oldNode.ToString());
                if (MethodSymbol(nextModel, newNode) is { } nextMethod) nextMethods[nextMethod] = nextMethod.ToDisplayString();
            }
        }
        long compareStarted = started == 0 ? 0 : Stopwatch.GetTimestamp();
        var (decision, reason) = previousSetup.Compare(changed, structural, sameShape);
        long staticStarted = started == 0 ? 0 : Stopwatch.GetTimestamp();
        var result = new DevelopmentSetupDecision(decision, reason)
        {
            DeclarationShapeChanged = !sameShape,
            StaticStateReason = sameShape
                ? previousSetup.StaticStateChange(candidateSetup, changed, nextMethods, timing)
                : null
        };
        if (started != 0)
            Console.WriteLine(FormattableString.Invariant($"GAME_DEV_DEPENDENCY_TIMING analysis changedMethodsMs={Stopwatch.GetElapsedTime(started, compareStarted).TotalMilliseconds:F3} setupWalkMs={Stopwatch.GetElapsedTime(compareStarted, staticStarted).TotalMilliseconds:F3} staticStateMs={Stopwatch.GetElapsedTime(staticStarted).TotalMilliseconds:F3}"));
        analyzedCandidate = (compilation, candidate);
        return result;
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
        compilation = prepared.Compilation; analyzedCandidate = null; baseline = prepared.Baseline; generation++;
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
        referenceSet.RetainSources(sources.Keys);
        var trees = paths.Select(path =>
        {
            return referenceSet.ParseSource(path, sources[path]);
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
                candidate = candidate.ReplaceSyntaxTree(trees[i], referenceSet.ParseSource(paths[i], source));
        }
        return candidate;
    }

    private void ValidateSources(IReadOnlyDictionary<string, string> sources)
    {
        if (sources.Count != paths.Length || paths.Any(path => !sources.ContainsKey(path))) throw new ArgumentException("GAME_DEV_SOURCE_SET");
        int total = 0;
        foreach (string path in paths)
        {
            if (ThreeSource(path)) continue;
            int bytes = Utf8.GetByteCount(sources[path]);
            total = checked(total + bytes);
            if (bytes > 1_048_576 || total > 16 * 1_048_576) throw new ArgumentException("LIVE_SOURCE_SIZE");
        }
    }

    internal static SyntaxTree ParseSource(string path, string source) =>
        CSharpSyntaxTree.ParseText(SourceText.From(source, Utf8, SourceHashAlgorithm.Sha256), ParseOptions, path);

    internal static SourceText SourceTextFor(string source) => SourceText.From(source, Utf8, SourceHashAlgorithm.Sha256);

    private static bool SameMethodShapes(CSharpCompilation before, CSharpCompilation after)
    {
        var oldTrees = before.SyntaxTrees.ToArray(); var newTrees = after.SyntaxTrees.ToArray();
        if (oldTrees.Length != newTrees.Length) return false;
        for (int i = 0; i < oldTrees.Length; i++)
        {
            if (ReferenceEquals(oldTrees[i], newTrees[i])) continue;
            var a = oldTrees[i].GetRoot(); var b = newTrees[i].GetRoot();
            var am = BodyDeclarations(a); var bm = BodyDeclarations(b);
            if (am.Length != bm.Length) return false;
            if (!SyntaxFactory.AreEquivalent(a.ReplaceNodes(am, (node, _) => Strip(node)), b.ReplaceNodes(bm, (node, _) => Strip(node)))) return false;
        }
        return true;
    }

    private static SyntaxNode[] BodyDeclarations(SyntaxNode root) => root.DescendantNodes()
        .Where(node => node is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax ||
            node is PropertyDeclarationSyntax { ExpressionBody: not null } or IndexerDeclarationSyntax { ExpressionBody: not null }).ToArray();

    private static (BlockSyntax? Body, ArrowExpressionClauseSyntax? Expression) Bodies(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax method => (method.Body, method.ExpressionBody),
        AccessorDeclarationSyntax accessor => (accessor.Body, accessor.ExpressionBody),
        PropertyDeclarationSyntax property => (null, property.ExpressionBody),
        IndexerDeclarationSyntax indexer => (null, indexer.ExpressionBody),
        _ => throw new ArgumentException("GAME_DEV_METHOD_NODE")
    };

    private static SyntaxNode Strip(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax method => method.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
        AccessorDeclarationSyntax accessor => accessor.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default),
        PropertyDeclarationSyntax property => property.WithExpressionBody(null).WithSemicolonToken(default),
        IndexerDeclarationSyntax indexer => indexer.WithExpressionBody(null).WithSemicolonToken(default),
        _ => throw new ArgumentException("GAME_DEV_METHOD_NODE")
    };

    private static IMethodSymbol? MethodSymbol(SemanticModel model, SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
        AccessorDeclarationSyntax accessor => model.GetDeclaredSymbol(accessor),
        PropertyDeclarationSyntax property => model.GetDeclaredSymbol(property)?.GetMethod,
        IndexerDeclarationSyntax indexer => model.GetDeclaredSymbol(indexer)?.GetMethod,
        _ => null
    };

    private static bool HasUnsupportedSynthesis(SyntaxNode node, SemanticModel model)
    {
        if (node.DescendantNodes().Any(child => child is LocalFunctionStatementSyntax or AwaitExpressionSyntax or YieldStatementSyntax or QueryExpressionSyntax))
            return true;
        return node.DescendantNodes().OfType<ExpressionSyntax>().Any(expression =>
            model.GetOperation(expression) is IDelegateCreationOperation { Target: IMethodReferenceOperation } or IMethodReferenceOperation { Parent: IDelegateCreationOperation });
    }

    private static bool TryMapUnchangedLambdas(SyntaxNode before, SyntaxNode after, SemanticModel oldModel, SemanticModel newModel,
        out Func<SyntaxNode, SyntaxNode?>? syntaxMap)
    {
        syntaxMap = null;
        var oldLambdas = before.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>().ToArray();
        var newLambdas = after.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>().ToArray();
        if (oldLambdas.Length != newLambdas.Length) return false;
        if (oldLambdas.Length == 0) return true;

        var map = new Dictionary<SyntaxNode, SyntaxNode>();
        Match(before, after);
        foreach (var lambda in newLambdas)
        {
            if (lambda.AsyncKeyword != default || !map.TryGetValue(lambda, out var old) || !SyntaxFactory.AreEquivalent(old, lambda) ||
                !EquivalentClosure(old, lambda, oldModel, newModel)) return false;
        }
        syntaxMap = node => map.GetValueOrDefault(node);
        return true;

        void Match(SyntaxNode old, SyntaxNode next)
        {
            if (old.RawKind != next.RawKind) return;
            map.Add(next, old);
            var left = old.ChildNodes().ToArray();
            var right = next.ChildNodes().ToArray();
            int start = 0, leftEnd = left.Length, rightEnd = right.Length;
            while (start < leftEnd && start < rightEnd && SyntaxFactory.AreEquivalent(left[start], right[start]))
            {
                Match(left[start], right[start]);
                start++;
            }
            while (leftEnd > start && rightEnd > start && SyntaxFactory.AreEquivalent(left[leftEnd - 1], right[rightEnd - 1]))
                Match(left[--leftEnd], right[--rightEnd]);
            if (leftEnd == rightEnd)
                for (int i = start; i < leftEnd; i++) Match(left[i], right[i]);
        }
    }

    private static bool EquivalentClosure(SyntaxNode before, SyntaxNode after, SemanticModel oldModel, SemanticModel newModel)
    {
        var oldFlow = oldModel.AnalyzeDataFlow(before);
        var newFlow = newModel.AnalyzeDataFlow(after);
        if (oldFlow is not { Succeeded: true } || newFlow is not { Succeeded: true }) return false;
        return oldFlow.CapturedInside.Select(Capture).SequenceEqual(newFlow.CapturedInside.Select(Capture));

        static string Capture(ISymbol symbol) => symbol.Kind + ":" + symbol.Name + ":" + (symbol switch
        {
            ILocalSymbol local => local.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            IParameterSymbol parameter => parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            _ => symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
        });
    }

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
        disposed = true; assembly = null; metadata.Dispose(); peReader.Dispose(); peStream.Dispose(); pdbReader.Dispose();
        context?.Unload(); context = null;
    }
}

/// <summary>Immutable references shared by collectible development generations in a session.</summary>
public sealed class DevelopmentReferenceSet
{
    internal readonly MetadataReference[] References;
    private readonly Dictionary<string, (AssemblyName Name, byte[] Image)> isolated = new(StringComparer.OrdinalIgnoreCase);
    private readonly object syntaxGate = new();
    private readonly Dictionary<string, (string Source, SyntaxTree Tree)> fixedTrees = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WeakReference<SyntaxTree>> gameTrees = new(StringComparer.Ordinal);
    internal DevelopmentReferenceSet(IEnumerable<string> referencePaths)
        : this(referencePaths, new Dictionary<string, string>()) { }

    internal DevelopmentReferenceSet(IEnumerable<string> referencePaths, IReadOnlyDictionary<string, string> isolatedAssemblies)
    {
        ArgumentNullException.ThrowIfNull(referencePaths);
        ArgumentNullException.ThrowIfNull(isolatedAssemblies);
        var paths = referencePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (isolatedAssemblies.Count != 0)
            foreach (var path in paths) { var name = AssemblyName.GetAssemblyName(path); if (name.Name is not null) existing.Add(name.Name); }
        var references = paths.Select(path => MetadataReference.CreateFromFile(path)).ToList();
        foreach (var (path, expectedHash) in isolatedAssemblies)
        {
            if (expectedHash is null || expectedHash.Length != 64 || expectedHash.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("GAME_DEV_PACKAGE_HASH");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is <= 0 or > int.MaxValue) throw new ArgumentException("GAME_DEV_PACKAGE_SIZE");
            byte[] image = new byte[checked((int)file.Length)]; file.ReadExactly(image);
            if (!StringComparer.OrdinalIgnoreCase.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image)), expectedHash)) throw new ArgumentException("GAME_DEV_PACKAGE_HASH");
            var name = AssemblyName.GetAssemblyName(path);
            if (name.Name is null || existing.Contains(name.Name) || isolated.ContainsKey(name.Name)) throw new ArgumentException("GAME_DEV_PACKAGE_IDENTITY");
            using (var stream = new MemoryStream(image, writable: false)) using (var pe = new PEReader(stream))
            {
                if (!pe.HasMetadata || pe.PEHeaders.CorHeader is null || (pe.PEHeaders.CorHeader.Flags & CorFlags.ILOnly) == 0) throw new ArgumentException("GAME_DEV_PACKAGE_NOT_MANAGED");
                var metadata = pe.GetMetadataReader();
                foreach (var method in metadata.MethodDefinitions)
                    if ((metadata.GetMethodDefinition(method).Attributes & MethodAttributes.PinvokeImpl) != 0) throw new ArgumentException("GAME_DEV_PACKAGE_NATIVE_IMPORT");
            }
            isolated.Add(name.Name, (name, image));
            references.Add(MetadataReference.CreateFromImage(System.Collections.Immutable.ImmutableArray.CreateRange(image)));
        }
        References = references.ToArray();
    }

    internal AssemblyLoadContext CreateContext() => isolated.Count == 0
        ? new AssemblyLoadContext("dev-rules-" + Guid.NewGuid().ToString("N"), isCollectible: true)
        : new IsolatedPackageContext(isolated);

    private sealed class IsolatedPackageContext(Dictionary<string, (AssemblyName Name, byte[] Image)> packages)
        : AssemblyLoadContext("dev-rules-packages-" + Guid.NewGuid().ToString("N"), isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName requested)
        {
            if (requested.Name is null || !packages.TryGetValue(requested.Name, out var package)) return null;
            if (!StringComparer.OrdinalIgnoreCase.Equals(requested.FullName, package.Name.FullName)) throw new FileLoadException("GAME_DEV_PACKAGE_IDENTITY: " + requested.FullName);
            using var stream = new MemoryStream(package.Image, writable: false);
            return LoadFromStream(stream);
        }
    }

    internal SyntaxTree ParseSource(string path, string source)
    {
        lock (syntaxGate)
        {
            if (path is "__development/adapter.cs" or "__development/global-usings.cs")
            {
                if (fixedTrees.TryGetValue(path, out var cached) && string.Equals(cached.Source, source, StringComparison.Ordinal))
                    return cached.Tree;
                var fixedTree = DevelopmentDelta.ParseSource(path, source);
                fixedTrees[path] = (source, fixedTree);
                return fixedTree;
            }
            var text = DevelopmentDelta.SourceTextFor(source);
            SyntaxTree tree;
            if (gameTrees.TryGetValue(path, out var weak) && weak.TryGetTarget(out var previous))
                tree = previous.GetText().ContentEquals(text) ? previous : previous.WithChangedText(text);
            else
                tree = DevelopmentDelta.ParseSource(path, source);
            gameTrees[path] = new WeakReference<SyntaxTree>(tree);
            return tree;
        }
    }

    internal void RetainSources(IEnumerable<string> paths)
    {
        var current = paths.ToHashSet(StringComparer.Ordinal);
        lock (syntaxGate)
        {
            foreach (string path in gameTrees.Keys.Where(path => !current.Contains(path)).ToArray())
                gameTrees.Remove(path);
        }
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
