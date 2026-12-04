using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Engine.Reload.CoreClr;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Engine.Rendering.Live;

internal sealed class StaticTextureFactoryAnalysis(CSharpCompilation compilation, RenderLiveCandidate candidate)
{
    private readonly Dictionary<MethodInfo, (string? Hash, string Reason)> proofs = new();
    private readonly DevelopmentSetupAnalysis dependencies = new(compilation, fingerprint: true);

    internal (string? Hash, string Reason) Inspect(Func<float[]> factory)
    {
        if (factory.HasSingleTarget && candidate.Owns(factory.Method))
        {
            if (proofs.TryGetValue(factory.Method, out var proof)) return proof;
            try { proof = Analyze(factory); }
            catch (Exception error) when (error is ArgumentException or BadImageFormatException or InvalidOperationException or NotSupportedException)
            {
                proof = (null, $"Could not map {factory.Method.Name} to the compiled post source ({error.GetType().Name})");
            }
            proofs.Add(factory.Method, proof);
            return proof;
        }
        return (null, "Factory delegate is outside the compiled post source or has multiple targets");
    }

    private (string? Hash, string Reason) Analyze(Func<float[]> factory)
    {
        var method = factory.Method;
        // A source declaration alone cannot identify the closed runtime instantiation.
        if (method.IsGenericMethod || method.DeclaringType?.IsGenericType == true) return Unknown();
        using var symbols = MetadataReaderProvider.FromPortablePdbImage(ImmutableArray.Create(candidate.Symbols));
        var reader = symbols.GetMetadataReader();
        var handle = MetadataTokens.EntityHandle(method.MetadataToken);
        if (handle.Kind != HandleKind.MethodDefinition) return Unknown();
        var debug = reader.GetMethodDebugInformation(((MethodDefinitionHandle)handle).ToDebugInformationHandle());
        bool lambda = method.Name.Contains("b__", StringComparison.Ordinal);
        bool local = method.Name.Contains("g__", StringComparison.Ordinal);
        if (factory.Target is not null && (!lambda || method.DeclaringType?.Name != "<>c")) return Unknown();
        foreach (var point in debug.GetSequencePoints())
        {
            if (point.IsHidden) continue;
            var document = point.Document.IsNil ? debug.Document : point.Document;
            if (document.IsNil) continue;
            string path = reader.GetString(reader.GetDocument(document).Name);
            var tree = compilation.SyntaxTrees.FirstOrDefault(tree => StringComparer.OrdinalIgnoreCase.Equals(tree.FilePath, path));
            if (tree is null) continue;
            var root = tree.GetRoot();
            if (root.DescendantTrivia().Any(trivia => trivia.GetStructure() is LineDirectiveTriviaSyntax or LineSpanDirectiveTriviaSyntax))
                return Unknown();
            var lines = tree.GetText().Lines;
            if (point.StartLine < 1 || point.StartLine > lines.Count) continue;
            int position = lines[point.StartLine - 1].Start + point.StartColumn - 1;
            if (!root.FullSpan.Contains(position)) continue;
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in root.FindToken(position).Parent!.AncestorsAndSelf())
            {
                IMethodSymbol? source = node switch
                {
                    AnonymousFunctionExpressionSyntax expression when lambda => (model.GetOperation(expression) as IAnonymousFunctionOperation)?.Symbol,
                    LocalFunctionStatementSyntax function when local && method.Name.Contains($"g__{function.Identifier.ValueText}|", StringComparison.Ordinal)
                        => model.GetDeclaredSymbol(function),
                    BaseMethodDeclarationSyntax declaration when !lambda && !local && model.GetDeclaredSymbol(declaration) is IMethodSymbol named
                        && named.MetadataName == method.Name => named,
                    AccessorDeclarationSyntax accessor when !lambda && !local && model.GetDeclaredSymbol(accessor) is IMethodSymbol named
                        && named.MetadataName == method.Name => named,
                    _ => null
                };
                if (source is not null) return dependencies.Fingerprint(source);
            }
        }
        return Unknown();

        (string?, string) Unknown() => (null, $"Could not prove dependencies of {method.DeclaringType?.FullName}.{method.Name}");
    }
}
