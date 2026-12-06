using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Engine.Reload.CoreClr;

/// <summary>
/// Narrow allowlist for in-process skeleton candidates. Anything outside it must
/// use the ordinary process boundary until an equivalent isolation proof exists.
/// </summary>
public static class SkeletonDevelopmentSafety
{
    internal static void ValidateStartupDeclarations(CSharpCompilation compilation)
    {
        var lightShadow = compilation.GetTypeByMetadataName("Engine.Rendering.ForwardLightShadow");
        var map = compilation.GetTypeByMetadataName("Engine.Rendering.RenderDirectionalShadow");
        var inspectFields = compilation.GetTypeByMetadataName("JsonFields");
        int? minimum = map?.GetMembers("MinimumSize").OfType<IFieldSymbol>().SingleOrDefault()?.ConstantValue as int?;
        int? maximum = map?.GetMembers("MaximumSize").OfType<IFieldSymbol>().SingleOrDefault()?.ConstantValue as int?;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var semantics = compilation.GetSemanticModel(tree);
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var name = call.Expression is MemberAccessExpressionSyntax member ? member.Name : call.Expression as SimpleNameSyntax;
                string? method = name?.Identifier.ValueText;
                bool cascadeCall = method == "DirectionalCascades" && lightShadow is not null && minimum.HasValue && maximum.HasValue;
                bool inspectCall = method == "Add" && inspectFields is not null &&
                    call.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { Identifier.ValueText: "Inspect" };
                if ((!cascadeCall && !inspectCall) || semantics.GetOperation(call) is not IInvocationOperation operation) continue;

                if (cascadeCall && SymbolEqualityComparer.Default.Equals(operation.TargetMethod.ContainingType, lightShadow) &&
                    operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "mapSize") is
                        { IsImplicit: false, Value.ConstantValue: { HasValue: true, Value: int size } } mapSize &&
                    (size < minimum || size > maximum))
                    throw new InvalidOperationException($"FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE: {Location(mapSize)}: " +
                        $"mapSize {size} is outside [{minimum}, {maximum}]. Choose a cascade map size within that range.");

                if (inspectCall && SymbolEqualityComparer.Default.Equals(operation.TargetMethod.ContainingType, inspectFields) &&
                    operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0) is
                        { Value.ConstantValue: { HasValue: true, Value: "tick" } } field)
                    throw new InvalidOperationException($"SKELETON_INSPECT_DUPLICATE: {Location(field)}: 'tick' is reserved by the host. Rename the field in Inspect.");
            }
        }

        static string Location(IArgumentOperation argument)
        {
            var span = argument.Syntax.GetLocation().GetLineSpan();
            return $"{span.Path}:{span.StartLinePosition.Line + 1}:{span.StartLinePosition.Character + 1}";
        }
    }

    public static bool IsSafe(string source, string standard)
    {
        var candidate = CSharpSyntaxTree.ParseText(source).GetRoot();
        var baseline = CSharpSyntaxTree.ParseText(standard).GetRoot();
        if (candidate.ContainsDiagnostics || baseline.ContainsDiagnostics) return false;
        var states = candidate.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(x => x.Identifier.ValueText == "StateData").Take(2).ToArray();
        var standardStates = baseline.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(x => x.Identifier.ValueText == "StateData").Take(2).ToArray();
        var huds = candidate.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Hud").Take(2).ToArray();
        var standardHuds = baseline.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Hud").Take(2).ToArray();
        var steps = candidate.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Step").Take(2).ToArray();
        var standardSteps = baseline.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(x => x.Identifier.ValueText == "Step").Take(2).ToArray();
        if (states.Length != 1 || standardStates.Length != 1 || huds.Length != 1 || standardHuds.Length != 1 || steps.Length != 1 || standardSteps.Length != 1) return false;
        var candidateState = states[0]; var baselineState = standardStates[0]; var candidateHud = huds[0]; var baselineHud = standardHuds[0];
        if (!candidateState.Members.All(SafeStateMember) || !SafeHud(candidateHud) || !SafeStep(steps[0], NumericMembers(candidateState))) return false;
        if (!SyntaxFactory.AreEquivalent(candidateState.WithMembers(default), baselineState.WithMembers(default))) return false;
        var normalized = candidate.ReplaceNodes(new SyntaxNode[] { candidateState, candidateHud, steps[0] }, (node, _) =>
            node is ClassDeclarationSyntax ? baselineState : ReferenceEquals(node, candidateHud)
                ? candidateHud.WithExpressionBody(baselineHud.ExpressionBody) : steps[0].WithBody(standardSteps[0].Body));
        return SyntaxFactory.AreEquivalent(normalized, baseline);
    }

    private static HashSet<string> NumericMembers(ClassDeclarationSyntax state)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in state.Members)
        {
            if (member is PropertyDeclarationSyntax { Type: PredefinedTypeSyntax type } property && !type.Keyword.IsKind(SyntaxKind.BoolKeyword)) names.Add(property.Identifier.ValueText);
            if (member is FieldDeclarationSyntax { Declaration.Type: PredefinedTypeSyntax fieldType } field && !fieldType.Keyword.IsKind(SyntaxKind.BoolKeyword))
                foreach (var variable in field.Declaration.Variables) names.Add(variable.Identifier.ValueText);
        }
        return names;
    }

    private static bool SafeStep(MethodDeclarationSyntax method, HashSet<string> numeric)
    {
        if (method.Body is null || method.ExpressionBody is not null) return false;
        var statements = new Stack<StatementSyntax>(); statements.Push(method.Body);
        while (statements.TryPop(out var statement))
        {
            if (statement is BlockSyntax block) { foreach (var item in block.Statements) statements.Push(item); continue; }
            if (statement is IfStatementSyntax branch && SafeInputCondition(branch.Condition))
            { statements.Push(branch.Statement); if (branch.Else is not null) statements.Push(branch.Else.Statement); continue; }
            if (statement is not ExpressionStatementSyntax expression) return false;
            if (expression.Expression is PostfixUnaryExpressionSyntax post &&
                (post.IsKind(SyntaxKind.PostIncrementExpression) || post.IsKind(SyntaxKind.PostDecrementExpression)) && SafeStateTarget(post.Operand, numeric)) continue;
            if (expression.Expression is PrefixUnaryExpressionSyntax pre &&
                (pre.IsKind(SyntaxKind.PreIncrementExpression) || pre.IsKind(SyntaxKind.PreDecrementExpression)) && SafeStateTarget(pre.Operand, numeric)) continue;
            if (expression.Expression is AssignmentExpressionSyntax assignment &&
                (assignment.IsKind(SyntaxKind.AddAssignmentExpression) || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression)) &&
                SafeStateTarget(assignment.Left, numeric) && SafeNumber(assignment.Right)) continue;
            return false;
        }
        return true;
    }

    private static bool SafeStateTarget(ExpressionSyntax value, HashSet<string> numeric) =>
        value is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "State" }, Name: IdentifierNameSyntax name } && numeric.Contains(name.Identifier.ValueText);
    private static bool SafeNumber(ExpressionSyntax value) => value.IsKind(SyntaxKind.NumericLiteralExpression) ||
        value is PrefixUnaryExpressionSyntax unary && (unary.IsKind(SyntaxKind.UnaryMinusExpression) || unary.IsKind(SyntaxKind.UnaryPlusExpression)) && unary.Operand.IsKind(SyntaxKind.NumericLiteralExpression);
    private static bool SafeInputCondition(ExpressionSyntax condition)
    {
        var expressions = new Stack<ExpressionSyntax>(); expressions.Push(condition);
        while (expressions.TryPop(out var value))
        {
            if (value.IsKind(SyntaxKind.TrueLiteralExpression) || value.IsKind(SyntaxKind.FalseLiteralExpression)) continue;
            if (value is ParenthesizedExpressionSyntax parentheses) { expressions.Push(parentheses.Expression); continue; }
            if (value is PrefixUnaryExpressionSyntax not && not.IsKind(SyntaxKind.LogicalNotExpression)) { expressions.Push(not.Operand); continue; }
            if (value is BinaryExpressionSyntax binary && (binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression)))
            { expressions.Push(binary.Left); expressions.Push(binary.Right); continue; }
            if (value is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "input" }, Name: IdentifierNameSyntax name } &&
                name.Identifier.ValueText is "Primary" or "Reset" or "PrimaryPressed" or "ResetPressed" or "PointerHeld" or "PointerPressed") continue;
            return false;
        }
        return true;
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
