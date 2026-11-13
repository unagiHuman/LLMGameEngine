using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Engine.Reload.CoreClr;

/// <summary>
/// Narrow allowlist for in-process skeleton candidates. Anything outside it must
/// use the ordinary process boundary until an equivalent isolation proof exists.
/// </summary>
public static class SkeletonDevelopmentSafety
{
    public static bool IsSafe(string source, string standard)
    {
        var candidate = CSharpSyntaxTree.ParseText(source).GetRoot();
        var baseline = CSharpSyntaxTree.ParseText(standard).GetRoot();
        if (candidate.ContainsDiagnostics || baseline.ContainsDiagnostics) return false;
        var states = candidate.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(x => x.Identifier.ValueText == "StateData").Take(2).ToArray();
        var standardStates = baseline.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(x => x.Identifier.ValueText == "StateData").Take(2).ToArray();
        var huds = candidate.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Hud").Take(2).ToArray();
        var standardHuds = baseline.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Hud").Take(2).ToArray();
        if (states.Length != 1 || standardStates.Length != 1 || huds.Length != 1 || standardHuds.Length != 1) return false;
        var candidateState = states[0]; var baselineState = standardStates[0]; var candidateHud = huds[0]; var baselineHud = standardHuds[0];
        if (!candidateState.Members.All(SafeStateMember) || !SafeHud(candidateHud)) return false;
        if (!SyntaxFactory.AreEquivalent(candidateState.WithMembers(default), baselineState.WithMembers(default))) return false;
        var normalized = candidate.ReplaceNodes(new SyntaxNode[] { candidateState, candidateHud }, (node, _) =>
            node is ClassDeclarationSyntax ? baselineState : candidateHud.WithExpressionBody(baselineHud.ExpressionBody));
        return SyntaxFactory.AreEquivalent(normalized, baseline);
    }

    private static bool SafeHud(MethodDeclarationSyntax method) =>
        method.Body is null && method.ExpressionBody?.Expression is InvocationExpressionSyntax
        {
            Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "hud" }, Name.Identifier.ValueText: "Add" },
            ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } }]
        };

    private static bool SafeStateMember(MemberDeclarationSyntax member)
    {
        static bool Builtin(TypeSyntax type) => type is PredefinedTypeSyntax p && p.Keyword.Kind() is
            SyntaxKind.IntKeyword or SyntaxKind.LongKeyword or SyntaxKind.BoolKeyword or SyntaxKind.FloatKeyword or SyntaxKind.DoubleKeyword;
        static bool PublicOnly(SyntaxTokenList modifiers) => modifiers.Count == 1 && modifiers[0].IsKind(SyntaxKind.PublicKeyword);
        static bool SafeInitializer(EqualsValueClauseSyntax? init) => init is null || init.Value is LiteralExpressionSyntax ||
            init.Value is PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax };
        return member switch
        {
            FieldDeclarationSyntax field => field.AttributeLists.Count == 0 && PublicOnly(field.Modifiers) && Builtin(field.Declaration.Type) &&
                field.Declaration.Variables.All(v => SafeInitializer(v.Initializer)),
            PropertyDeclarationSyntax property => property.AttributeLists.Count == 0 && PublicOnly(property.Modifiers) && Builtin(property.Type) &&
                property.ExpressionBody is null && SafeInitializer(property.Initializer) && property.AccessorList is { Accessors.Count: 2 } accessors &&
                accessors.Accessors.All(a => a.AttributeLists.Count == 0 && a.Modifiers.Count == 0 && a.Body is null && a.ExpressionBody is null &&
                    (a.IsKind(SyntaxKind.GetAccessorDeclaration) || a.IsKind(SyntaxKind.SetAccessorDeclaration))) &&
                accessors.Accessors.Select(a => a.Kind()).Distinct().Count() == 2,
            _ => false
        };
    }
}
