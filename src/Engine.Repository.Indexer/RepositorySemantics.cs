using System.Globalization;
using System.Text;
using Engine.Repository;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Engine.Repository.Indexer;

internal static class RepositorySemantics
{
    // Every serialized location field participates, so equal primary keys cannot inherit Roslyn order.
    internal static string LocationOrderKey(RepositoryLocation? location) => location is null ? "" :
        string.Join("\0", location.File, location.FileHash, location.Start.ToString("D10", CultureInfo.InvariantCulture),
            location.Length.ToString("D10", CultureInfo.InvariantCulture), location.StartLine.ToString("D10", CultureInfo.InvariantCulture),
            location.StartColumn.ToString("D10", CultureInfo.InvariantCulture), location.EndLine.ToString("D10", CultureInfo.InvariantCulture),
            location.EndColumn.ToString("D10", CultureInfo.InvariantCulture));

    internal static void Build(RepositoryIndex index)
    {
        if (index.Profile.Projects.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != index.Profile.Projects.Length ||
            index.Profile.Projects.Select(p => p.AssemblyName).Distinct(StringComparer.Ordinal).Count() != index.Profile.Projects.Length) throw new RepositoryException("INDEXER_PROJECT");
        string runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        string referenceRoot = Path.GetFullPath(Path.Combine(runtimeDirectory, "..", "..", "..", "packs", "Microsoft.NETCore.App.Ref", "10.0.12", "ref", "net10.0"));
        if (!Directory.Exists(referenceRoot)) throw new RepositoryException("INDEXER_REFERENCE_PACK");
        string[] referencePaths = Directory.GetFiles(referenceRoot, "*.dll").OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
        var referenceFacts = referencePaths.Select(path => new RepositoryReferenceFile(Path.GetFileName(path), RepositoryFiles.Hash(File.ReadAllBytes(path)))).ToArray();
        var frameworkReferences = referencePaths.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
        var files = index.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var compilations = new Dictionary<string, CSharpCompilation>(StringComparer.Ordinal);
        var projectMap = index.Profile.Projects.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var assemblyToProject = index.Profile.Projects.ToDictionary(p => p.AssemblyName, p => p.Id, StringComparer.Ordinal);
        var symbols = new List<RepositorySymbol>(); var relations = new List<RepositoryRelation>(); var unresolved = new List<RepositoryUnresolved>();
        var diagnostics = new List<RepositoryCompilerDiagnostic>(); var coverage = new List<RepositoryCoverage>(); var active = new HashSet<string>(StringComparer.Ordinal);
        string Id(ISymbol symbol)
        {
            if (symbol is IMethodSymbol method && method.ReducedFrom is not null) symbol = method.ReducedFrom;
            symbol = symbol.OriginalDefinition; string assembly = symbol.ContainingAssembly?.Name ?? "namespace";
            string project = assemblyToProject.GetValueOrDefault(assembly, "external");
            return project + "|" + assembly + "|" + (symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        }
        RepositoryLocation? Location(Location location) => location.IsInSource && files.TryGetValue(location.SourceTree?.FilePath ?? "", out var file)
            ? RepositoryFiles.Location(file, location.SourceSpan.Start, location.SourceSpan.Length) : null;
        CSharpCompilation Compile(string projectId)
        {
            if (compilations.TryGetValue(projectId, out var done)) return done;
            if (!projectMap.TryGetValue(projectId, out var project) || !active.Add(projectId)) throw new RepositoryException("INDEXER_PROJECT_GRAPH", projectId);
            if (string.IsNullOrEmpty(project.Id) || string.IsNullOrEmpty(project.AssemblyName) || project.Id.Length > 128 || project.AssemblyName.Length > 128 ||
                project.SourceDirectories is null || project.SourceFiles is null || project.ProjectReferences is null || project.ImplicitUsings is null || project.Defines is null ||
                project.ImplicitUsings.Length > 32 || project.Defines.Length > 64) throw new RepositoryException("INDEXER_PROJECT", projectId);
            foreach (string directory in project.SourceDirectories) _ = RepositoryFiles.Relative(directory);
            var selected = index.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal) &&
                (project.SourceFiles.Contains(f.Path, StringComparer.Ordinal) || project.SourceDirectories.Any(d => f.Path.StartsWith(d.TrimEnd('/') + "/", StringComparison.Ordinal)))).ToArray();
            if (selected.Length == 0 || project.SourceFiles.Any(path => !files.ContainsKey(path))) throw new RepositoryException("INDEXER_COMPILE_SET", projectId);
            if (project.ImplicitUsings.Any(u => string.IsNullOrEmpty(u) || u.Split('.').Any(segment => !SyntaxFacts.IsValidIdentifier(segment))) || project.Defines.Any(d => !SyntaxFacts.IsValidIdentifier(d))) throw new RepositoryException("INDEXER_PROJECT", projectId);
            var parse = new CSharpParseOptions(LanguageVersion.CSharp14, preprocessorSymbols: project.Defines);
            var trees = selected.Select(f => CSharpSyntaxTree.ParseText(f.Text, parse, f.Path, Encoding.UTF8)).ToList();
            if (project.ImplicitUsings.Length > 0) trees.Add(CSharpSyntaxTree.ParseText(string.Concat(project.ImplicitUsings.Select(u => "global using " + u + ";\n")), parse, "__repository_implicit_usings_" + projectId + ".g.cs", Encoding.UTF8));
            var references = new List<MetadataReference>(frameworkReferences);
            foreach (string dependency in project.ProjectReferences.Order(StringComparer.Ordinal)) references.Add(Compile(dependency).ToMetadataReference());
            var compilation = CSharpCompilation.Create(project.AssemblyName, trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: project.AllowUnsafe, nullableContextOptions: NullableContextOptions.Enable));
            compilations[projectId] = compilation; active.Remove(projectId); return compilation;
        }
        foreach (string id in projectMap.Keys.Order(StringComparer.Ordinal)) _ = Compile(id);
        foreach (var project in index.Profile.Projects.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            var compilation = compilations[project.Id]; int unresolvedStart = unresolved.Count;
            foreach (var item in compilation.GetDiagnostics().Select(d => new { Diagnostic = d, Message = d.GetMessage(CultureInfo.InvariantCulture) })
                .OrderBy(d => d.Diagnostic.Location.SourceTree?.FilePath ?? "", StringComparer.Ordinal)
                .ThenBy(d => d.Diagnostic.Location.SourceSpan.Start).ThenBy(d => d.Diagnostic.Location.SourceSpan.Length)
                .ThenBy(d => d.Diagnostic.Id, StringComparer.Ordinal).ThenBy(d => d.Diagnostic.Severity)
                .ThenBy(d => d.Message, StringComparer.Ordinal).ThenBy(d => d.Diagnostic.Location.Kind))
            {
                var diagnostic = item.Diagnostic;
                if (diagnostic.Severity == DiagnosticSeverity.Hidden) continue;
                string message = item.Message; if (message.Length > 512) message = message[..(char.IsHighSurrogate(message[511]) ? 511 : 512)];
                diagnostics.Add(new(project.Id, diagnostic.Id, diagnostic.Severity.ToString(), message, Location(diagnostic.Location)));
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                {
                    string identity = string.Join(":", project.Id, diagnostic.Id, diagnostic.Location.SourceTree?.FilePath ?? "",
                        diagnostic.Location.SourceSpan.Start.ToString(CultureInfo.InvariantCulture), diagnostic.Location.SourceSpan.Length.ToString(CultureInfo.InvariantCulture),
                        RepositoryFiles.Hash(item.Message));
                    unresolved.Add(new("semantic", identity, "compiler error: " + message, Location(diagnostic.Location)));
                }
            }
            foreach (var tree in compilation.SyntaxTrees.Where(t => files.ContainsKey(t.FilePath)).OrderBy(t => t.FilePath, StringComparer.Ordinal))
            {
                var file = files[tree.FilePath]; var model = compilation.GetSemanticModel(tree); var syntax = tree.GetRoot();
                foreach (var node in syntax.DescendantNodes().Where(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or BaseMethodDeclarationSyntax or PropertyDeclarationSyntax or EventDeclarationSyntax or VariableDeclaratorSyntax))
                {
                    ISymbol? symbol = model.GetDeclaredSymbol(node);
                    if (symbol is not (INamedTypeSymbol or IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol) || symbol.IsImplicitlyDeclared) continue;
                    var location = Location(node.GetLocation()); if (location is null) continue;
                    var namespaceSymbol = symbol.ContainingNamespace;
                    string id = Id(symbol); string qualified = (namespaceSymbol is null || namespaceSymbol.IsGlobalNamespace ? "" : namespaceSymbol.ToDisplayString() + ".") +
                        (symbol.ContainingType is { } containingType ? containingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." : "") + symbol.Name;
                    symbols.Add(new(id, project.Id, project.AssemblyName, symbol.Name, qualified, symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat), symbol.Kind.ToString(), location));
                    if (symbol is INamedTypeSymbol type)
                    {
                        if (type.BaseType is { SpecialType: not SpecialType.System_Object } parent) relations.Add(new("inherits", id, Id(parent), location, "semantic static base type"));
                        foreach (var implemented in type.Interfaces) relations.Add(new("implements", id, Id(implemented), location, "semantic declared interface"));
                    }
                    ISymbol? overridden = symbol is IMethodSymbol m ? m.OverriddenMethod : symbol is IPropertySymbol p ? p.OverriddenProperty : null;
                    if (overridden is not null) relations.Add(new("overrides", id, Id(overridden), location, "semantic override"));
                }
                foreach (var node in syntax.DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    var info = model.GetSymbolInfo(node); var location = RepositoryFiles.Location(file, node.SpanStart, node.Span.Length);
                    if (info.Symbol is { } symbol && symbol is not ILocalSymbol and not IParameterSymbol and not INamespaceSymbol)
                    {
                        ISymbol? owner = model.GetEnclosingSymbol(node.SpanStart); if (owner is null) continue;
                        relations.Add(new("reference", Id(owner), Id(symbol), location, "semantic binding"));
                    }
                    else if (info.CandidateSymbols.Length > 0 || model.GetTypeInfo(node).Type?.TypeKind == TypeKind.Error)
                        unresolved.Add(new("semantic", project.Id + ":" + file.Path + ":" + node.SpanStart.ToString(CultureInfo.InvariantCulture), "unresolved/candidate binding: " + info.CandidateReason, location));
                }
                foreach (var node in syntax.DescendantNodes().Where(n => n is InvocationExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax))
                {
                    ISymbol? target = model.GetSymbolInfo(node).Symbol; ISymbol? owner = model.GetEnclosingSymbol(node.SpanStart);
                    if (target is IMethodSymbol && owner is not null) relations.Add(new("calls", Id(owner), Id(target), RepositoryFiles.Location(file, node.SpanStart, node.Span.Length), "static compile target; dynamic dispatch not inferred"));
                }
            }
            int unresolvedCount = unresolved.Count - unresolvedStart;
            bool errors = diagnostics.Any(d => d.ProjectId == project.Id && d.Severity == "Error");
            coverage.Add(new(project.Id, project.AssemblyName, !errors && unresolvedCount == 0 ? "complete" : "partial", "CSharp14",
                compilation.SyntaxTrees.Where(t => files.ContainsKey(t.FilePath)).Select(t => t.FilePath).Order(StringComparer.Ordinal).ToArray(), project.ImplicitUsings, project.Defines,
                project.ProjectReferences, referenceFacts, unresolvedCount));
        }
        if (symbols.Count > RepositoryLimits.MaximumSymbols || relations.Count > RepositoryLimits.MaximumRelations) throw new RepositoryException("INDEXER_SEMANTIC_LIMIT");
        index.Symbols = symbols.Distinct().OrderBy(s => s.Id, StringComparer.Ordinal).ThenBy(s => LocationOrderKey(s.Location), StringComparer.Ordinal)
            .ThenBy(s => s.ProjectId, StringComparer.Ordinal).ThenBy(s => s.AssemblyName, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal)
            .ThenBy(s => s.QualifiedName, StringComparer.Ordinal).ThenBy(s => s.Signature, StringComparer.Ordinal).ThenBy(s => s.Kind, StringComparer.Ordinal).ToArray();
        index.Relations = relations.Distinct().OrderBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.From, StringComparer.Ordinal).ThenBy(r => r.To, StringComparer.Ordinal)
            .ThenBy(r => LocationOrderKey(r.Location), StringComparer.Ordinal).ThenBy(r => r.Resolution, StringComparer.Ordinal).ToArray();
        index.Coverage = coverage.ToArray(); index.CompilerDiagnostics = diagnostics.ToArray(); index.Unresolved = unresolved.ToArray();
    }
}
