using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Engine.Reload.CoreClr;

public sealed record DevelopmentSetupDecision(string Decision, string Reason);

internal sealed class DevelopmentSetupAnalysis(CSharpCompilation compilation) : OperationWalker
{
    private readonly Queue<ISymbol> pending = new();
    private readonly HashSet<ISymbol> seen = new(SymbolEqualityComparer.Default);
    private string? uncertain;
    private ISymbol? current;

    internal static DevelopmentSetupDecision Compare(CSharpCompilation compilation, IReadOnlyDictionary<ISymbol, string> changed,
        IReadOnlyList<string> structural, bool sameShape)
    {
        var rules = compilation.GetTypeByMetadataName("GameRules");
        if (rules is null || rules.TypeKind == TypeKind.Error) return new("unknown", "GameRules");
        var contract = rules.AllInterfaces.SingleOrDefault(type => type.ToDisplayString() == "IRetainedSceneRules");
        if (contract is null)
            return sameShape ? new("unaffected", "GameRules does not declare a retained SetupScene") : Unknown();
        var setup = contract.GetMembers("SetupScene").OfType<IMethodSymbol>().SingleOrDefault();
        if (setup is null || rules.FindImplementationForInterfaceMember(setup) is not IMethodSymbol root)
            return new("unknown", "IRetainedSceneRules.SetupScene");
        if (changed.Count == 0 && sameShape && structural.Count == 0) return new("unaffected", "No changed method bodies");

        var analysis = new DevelopmentSetupAnalysis(compilation);
        analysis.Add(root);
        // Instance initialization can supply values subsequently read by SetupScene.
        foreach (var constructor in rules.InstanceConstructors)
            analysis.Add(constructor);
        while (analysis.pending.TryDequeue(out var symbol))
        {
            if (changed.TryGetValue(symbol, out string? name)) return new("affected", name);
            analysis.Scan(symbol);
        }
        if (!sameShape || structural.Count != 0) return Unknown();
        return analysis.uncertain is { } reason ? new("unknown", reason)
            : new("unaffected", string.Join(", ", changed.Values.Order(StringComparer.Ordinal)));

        DevelopmentSetupDecision Unknown() => new("unknown", structural.Count == 0 ? "C# declaration shape" : string.Join(", ", structural.Distinct().Order(StringComparer.Ordinal)));
    }

    internal static void CollectDeclarationChanges(CSharpCompilation compilation, CSharpCompilation candidate, SyntaxTree before, SyntaxTree after,
        Dictionary<ISymbol, string> changed, List<string> structural)
    {
        var previous = Declarations(compilation.GetSemanticModel(before), before.GetRoot());
        var next = Declarations(candidate.GetSemanticModel(after), after.GetRoot());
        foreach (var (key, old) in previous)
        {
            if (next.TryGetValue(key, out var current) && SyntaxFactory.AreEquivalent(old.Syntax, current.Syntax)) continue;
            string name = old.Symbol.ToDisplayString();
            changed[old.Symbol] = name;
            structural.Add(name);
        }
        foreach (var (key, declaration) in next)
            if (!previous.ContainsKey(key)) structural.Add(declaration.Symbol.ToDisplayString());
    }

    private static Dictionary<string, (ISymbol Symbol, SyntaxNode Syntax)> Declarations(SemanticModel model, SyntaxNode root)
    {
        var result = new Dictionary<string, (ISymbol, SyntaxNode)>(StringComparer.Ordinal);
        foreach (var node in root.DescendantNodes().Where(node => node is MemberDeclarationSyntax or AccessorDeclarationSyntax
            or VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax }))
        {
            if (model.GetDeclaredSymbol(node) is not { } symbol) continue;
            string key = symbol.GetDocumentationCommentId() ?? symbol.ToDisplayString();
            SyntaxNode declaration = node switch
            {
                TypeDeclarationSyntax type => type.WithMembers(default),
                VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field } variable => field switch
                {
                    FieldDeclarationSyntax typed => typed.WithDeclaration(typed.Declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(variable))),
                    EventFieldDeclarationSyntax typed => typed.WithDeclaration(typed.Declaration.WithVariables(SyntaxFactory.SingletonSeparatedList(variable))),
                    _ => node
                },
                _ => node
            };
            result[key] = (symbol, declaration);
        }
        return result;
    }

    private void Add(ISymbol? symbol)
    {
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced }) symbol = reduced;
        if (symbol is null || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)) return;
        symbol = symbol.OriginalDefinition;
        if (seen.Add(symbol)) pending.Enqueue(symbol);
    }

    private void Scan(ISymbol symbol)
    {
        current = symbol;
        Add(symbol.ContainingType);
        if (symbol is INamedTypeSymbol type)
        {
            Add(type.BaseType);
            foreach (var initializer in type.StaticConstructors) Add(initializer);
            foreach (var member in type.GetMembers())
                if (member.IsStatic && member is IFieldSymbol or IPropertySymbol) Add(member);
        }
        if (symbol is IMethodSymbol { MethodKind: MethodKind.Constructor, ContainingType: { } owner })
        {
            if (owner.BaseType is { } baseType)
                foreach (var ctor in baseType.InstanceConstructors) Add(ctor);
            foreach (var member in owner.GetMembers())
                if (!member.IsStatic && member is IFieldSymbol or IPropertySymbol) Add(member);
        }
        foreach (var reference in symbol.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax();
            var model = compilation.GetSemanticModel(reference.SyntaxTree);
            switch (declaration)
            {
                case BaseMethodDeclarationSyntax method:
                    Visit(model.GetOperation(method));
                    break;
                case AccessorDeclarationSyntax accessor:
                    Visit(model.GetOperation(accessor));
                    break;
                case PropertyDeclarationSyntax property when (property.ExpressionBody?.Expression ?? property.Initializer?.Value) is { } value:
                    Visit(model.GetOperation(value));
                    break;
                case IndexerDeclarationSyntax { ExpressionBody.Expression: { } expression }:
                    Visit(model.GetOperation(expression));
                    break;
                case VariableDeclaratorSyntax { Initializer.Value: { } value }:
                    Visit(model.GetOperation(value));
                    break;
                case TypeDeclarationSyntax { ParameterList: not null } when symbol is IMethodSymbol:
                    // A primary constructor's explicit base call is outside a method body.
                    uncertain ??= symbol.ToDisplayString();
                    break;
            }
        }
    }

    private void Call(IMethodSymbol? method, bool virtualCall, ITypeSymbol? receiver)
    {
        if (method is null) return;
        Add(method);
        var owner = method.ContainingType;
        if (method.MethodKind is MethodKind.DelegateInvoke or MethodKind.FunctionPointerSignature ||
            owner.ContainingNamespace.ToDisplayString().StartsWith("System.Reflection", StringComparison.Ordinal) ||
            owner.ToDisplayString() is "System.Activator" or "System.Type" or "System.Runtime.CompilerServices.RuntimeHelpers" ||
            (virtualCall && !method.IsSealed && receiver is { IsSealed: false } &&
             (owner.TypeKind == TypeKind.Interface || SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, compilation.Assembly))))
            uncertain ??= $"{current!.ToDisplayString()} -> {method.ToDisplayString()}";
    }

    public override void Visit(IOperation? operation)
    {
        switch (operation)
        {
            case IInvocationOperation call:
                Call(call.TargetMethod, call.IsVirtual, call.Instance?.Type);
                break;
            case IObjectCreationOperation creation:
                Call(creation.Constructor, false, null);
                break;
            case IMethodReferenceOperation method:
                Call(method.Method, method.IsVirtual, method.Instance?.Type);
                break;
            case IFieldReferenceOperation field:
                Add(field.Field);
                break;
            case IPropertyReferenceOperation property:
                Add(property.Property);
                Call(property.Property.GetMethod, true, property.Instance?.Type);
                Call(property.Property.SetMethod, true, property.Instance?.Type);
                break;
            case IEventReferenceOperation signal:
                Call(signal.Event.AddMethod, true, signal.Instance?.Type);
                Call(signal.Event.RemoveMethod, true, signal.Instance?.Type);
                break;
            case IConversionOperation conversion:
                Call(conversion.OperatorMethod, false, null);
                break;
            case IBinaryOperation binary:
                Call(binary.OperatorMethod, false, null);
                break;
            case IUnaryOperation unary:
                Call(unary.OperatorMethod, false, null);
                break;
            case IIncrementOrDecrementOperation increment:
                Call(increment.OperatorMethod, false, null);
                break;
            case ICompoundAssignmentOperation compound:
                Call(compound.OperatorMethod, false, null);
                Call(compound.InConversion.MethodSymbol, false, null);
                Call(compound.OutConversion.MethodSymbol, false, null);
                break;
            case IForEachLoopOperation { Syntax: CommonForEachStatementSyntax loop }:
                var info = compilation.GetSemanticModel(loop.SyntaxTree).GetForEachStatementInfo(loop);
                Call(info.GetEnumeratorMethod, false, null);
                Call(info.MoveNextMethod, false, null);
                Call(info.CurrentProperty?.GetMethod, false, null);
                Call(info.DisposeMethod, false, null);
                Call(info.ElementConversion.MethodSymbol, false, null);
                break;
            case IInvalidOperation or IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicMemberReferenceOperation
                or IFunctionPointerInvocationOperation or IUsingOperation or IUsingDeclarationOperation or IAwaitOperation or IDeconstructionAssignmentOperation:
                uncertain ??= current!.ToDisplayString();
                break;
        }
        base.Visit(operation);
    }
}
