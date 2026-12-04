using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Engine.Reload.CoreClr;

internal sealed class DevelopmentSetupAnalysis(CSharpCompilation compilation, bool fingerprint = false) : OperationWalker
{
    private readonly Queue<ISymbol> pending = new();
    private readonly HashSet<ISymbol> seen = new(SymbolEqualityComparer.Default);
    private string? uncertain;
    private ISymbol? current;
    private readonly Dictionary<SyntaxTree, SemanticModel> models = new();
    private readonly Dictionary<INamespaceSymbol, bool> reflectionNamespaces = new(SymbolEqualityComparer.Default);
    private readonly SortedSet<string> dependencies = new(StringComparer.Ordinal);
    private ILookup<ISymbol, StaticWrite>? writesByTarget;
    private readonly Dictionary<IParameterSymbol, List<DelegateSource>> delegateArguments = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<IParameterSymbol, string> delegateCalls = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IParameterSymbol> unresolvedParameters = new(SymbolEqualityComparer.Default);
    private HashSet<INamedTypeSymbol>? sourceDispatchContracts;

    private readonly record struct DelegateSource(bool Known, IParameterSymbol? Forwarded);

    private void ResetWalk()
    {
        pending.Clear(); seen.Clear(); dependencies.Clear(); uncertain = null;
        delegateArguments.Clear(); delegateCalls.Clear(); unresolvedParameters.Clear();
    }

    internal SemanticModel Model(SyntaxTree tree)
    {
        if (!models.TryGetValue(tree, out var model)) models.Add(tree, model = compilation.GetSemanticModel(tree));
        return model;
    }

    internal (string? Hash, string Reason) Fingerprint(IMethodSymbol method)
    {
        ResetWalk();
        Add(method);
        while (pending.TryDequeue(out var symbol)) Scan(symbol);
        if (UnresolvedDependency() is { } reason) return (null, reason);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', dependencies))));
        return (hash, method.ToDisplayString());
    }

    internal string? StaticStateChange(DevelopmentSetupAnalysis candidate,
        IReadOnlyDictionary<ISymbol, string> oldMethods, IReadOnlyDictionary<ISymbol, string> newMethods, string? timing)
    {
        if (oldMethods.Count == 0) return null;
        long started = timing is null ? 0 : Stopwatch.GetTimestamp();
        bool full = timing == "full";
        StaticWrite[] oldWrites = [], newWrites = [];
        // Both compilations are immutable and each analysis owns its semantic
        // models. Join before comparing writes in their original source order.
        Parallel.Invoke(() => oldWrites = StaticWrites(full).ToArray(),
            () => newWrites = candidate.StaticWrites(full).ToArray());
        if (started != 0)
            Console.WriteLine(FormattableString.Invariant($"GAME_DEV_DEPENDENCY_TIMING static-writes ms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F3} old={oldWrites.Length} new={newWrites.Length} full={full}"));
        foreach (var (old, next) in oldWrites.Zip(newWrites))
        {
            if (old.Target.ToDisplayString() != next.Target.ToDisplayString() ||
                !SyntaxFactory.AreEquivalent(old.Value.Syntax, next.Value.Syntax))
                return $"Static state write changed: {old.Target.ToDisplayString()} in {old.Writer.ToDisplayString()}";
        }
        if (oldWrites.Length != newWrites.Length)
        {
            var changed = oldWrites.Length > newWrites.Length ? oldWrites[newWrites.Length] : newWrites[oldWrites.Length];
            return $"Static state write changed: {changed.Target.ToDisplayString()} in {changed.Writer.ToDisplayString()}";
        }

        // The diagnostic still prefers a concrete dependency on either side,
        // then the old side's first unresolved write.
        (string? Match, string? Unresolved) oldResult = default, newResult = default;
        Parallel.Invoke(() => oldResult = Check(this, oldWrites, oldMethods),
            () => newResult = Check(candidate, newWrites, newMethods));
        return oldResult.Match ?? newResult.Match ?? oldResult.Unresolved ?? newResult.Unresolved;

        static (string? Match, string? Unresolved) Check(DevelopmentSetupAnalysis analysis,
            StaticWrite[] writes, IReadOnlyDictionary<ISymbol, string> changes)
        {
            string? unresolved = null;
            foreach (var write in writes)
            {
                analysis.ResetWalk();
                analysis.current = write.Writer;
                analysis.uncertain = write.Unknown;
                analysis.Visit(write.Value);
                while (analysis.pending.TryDequeue(out var symbol))
                {
                    if (changes.TryGetValue(symbol, out string? name))
                        return ($"Static state {write.Target.ToDisplayString()} depends on {name}", unresolved);
                    analysis.Scan(symbol);
                }
                if (analysis.UnresolvedDependency() is { } detail)
                    unresolved ??= $"Static state {write.Target.ToDisplayString()} has unresolved dependencies in {write.Writer.ToDisplayString()}: {detail}";
            }
            return (null, unresolved);
        }
    }

    private sealed record StaticWrite(ISymbol Target, ISymbol Writer, IOperation Value, string? Unknown);

    private IEnumerable<StaticWrite> StaticWrites(bool full = true)
    {
        // A reference to source static state must name a source member, or
        // reach one through a receiver (for example, a field of a static struct).
        // Keep other syntax conservative, including the contextual `field`
        // expression, and let Roslyn decide what it binds to.
        var roots = compilation.SyntaxTrees.Select(tree => tree.GetRoot()).ToArray();
        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        if (!full)
        {
            foreach (var root in roots)
                foreach (var node in root.DescendantNodes(descendIntoChildren: node =>
                    node is not (BlockSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax)))
                    switch (node)
                    {
                        case VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax field } variable
                            when field.Modifiers.Any(SyntaxKind.StaticKeyword) || field.Modifiers.Any(SyntaxKind.ConstKeyword):
                            memberNames.Add(variable.Identifier.ValueText);
                            break;
                        case PropertyDeclarationSyntax property when property.Modifiers.Any(SyntaxKind.StaticKeyword):
                            memberNames.Add(property.Identifier.ValueText);
                            break;
                        case EnumMemberDeclarationSyntax member:
                            memberNames.Add(member.Identifier.ValueText);
                            break;
                    }
        }

        foreach (var root in roots)
        {
            var model = Model(root.SyntaxTree);
            foreach (var node in root.DescendantNodes())
            {
                switch (node)
                {
                    case ConstructorDeclarationSyntax constructor when constructor.Modifiers.Any(SyntaxKind.StaticKeyword):
                        if (model.GetDeclaredSymbol(constructor) is IMethodSymbol initializer && model.GetOperation(constructor) is { } body)
                        {
                            var fields = body.Descendants().OfType<IAssignmentOperation>().SelectMany(assignment => StaticTargets(assignment.Target))
                                .Where(field => SymbolEqualityComparer.Default.Equals(field.ContainingAssembly, compilation.Assembly))
                                .Distinct(SymbolEqualityComparer.Default).ToArray();
                            foreach (var writtenField in fields.Length == 0 ? [initializer.ContainingType] : fields)
                                yield return new(writtenField, initializer, body, null);
                        }
                        break;
                    case VariableDeclaratorSyntax { Initializer.Value: { } value, Parent.Parent: FieldDeclarationSyntax field }
                        when field.Modifiers.Any(SyntaxKind.StaticKeyword) && model.GetDeclaredSymbol(node) is IFieldSymbol { IsConst: false } declared:
                        if (model.GetOperation(value) is { } fieldValue) yield return new(declared, declared, fieldValue, null);
                        break;
                    case PropertyDeclarationSyntax { Initializer.Value: { } value } property when property.Modifiers.Any(SyntaxKind.StaticKeyword):
                        if (model.GetDeclaredSymbol(property) is { } member && model.GetOperation(value) is { } initial)
                            yield return new(member, member, initial, null);
                        break;
                    case AssignmentExpressionSyntax or ArgumentSyntax { RefKindKeyword.RawKind: not 0 } or RefExpressionSyntax:
                    case PrefixUnaryExpressionSyntax prefix when prefix.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    case PostfixUnaryExpressionSyntax postfix when postfix.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
                        if (!full && !MayTargetSourceMember(node switch
                        {
                            AssignmentExpressionSyntax assignment => assignment.Left,
                            ArgumentSyntax argument => argument.Expression,
                            RefExpressionSyntax reference => reference.Expression,
                            PrefixUnaryExpressionSyntax unary => unary.Operand,
                            PostfixUnaryExpressionSyntax unary => unary.Operand,
                            _ => throw new InvalidOperationException("Expected a writable expression")
                        })) break;
                        var operation = model.GetOperation(node);
                        var (target, input, alias) = operation switch
                        {
                            IAssignmentOperation assignment => (assignment.Target, assignment.Value, false),
                            IIncrementOrDecrementOperation increment => (increment.Target, operation, false),
                            IArgumentOperation argument when argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out => (argument.Value, operation, true),
                            _ when node is RefExpressionSyntax reference => (model.GetOperation(reference.Expression), operation, true),
                            _ => (null, null, false)
                        };
                        if (target is null || model.GetEnclosingSymbol(node.SpanStart) is not { } writer) break;
                        foreach (var destination in StaticTargets(target))
                        {
                            if (!SymbolEqualityComparer.Default.Equals(destination.ContainingAssembly, compilation.Assembly)) continue;
                            var writtenValue = input ?? target;
                            string? unknown = alias ? "Static state escapes by reference" :
                                writtenValue.DescendantsAndSelf().Any(op => op is ILocalReferenceOperation or IParameterReferenceOperation)
                                    ? "Written value depends on a local or a parameter" : null;
                            yield return new(destination, writer, writtenValue, unknown);
                        }
                        break;
                }
            }
        }

        bool MayTargetSourceMember(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax name => memberNames.Contains(name.Identifier.ValueText),
            MemberAccessExpressionSyntax access => memberNames.Contains(access.Name.Identifier.ValueText) || MayTargetSourceMember(access.Expression),
            ParenthesizedExpressionSyntax parentheses => MayTargetSourceMember(parentheses.Expression),
            TupleExpressionSyntax tuple => tuple.Arguments.Any(argument => MayTargetSourceMember(argument.Expression)),
            ThisExpressionSyntax or BaseExpressionSyntax or DeclarationExpressionSyntax => false,
            _ => true
        };
    }

    private static IEnumerable<ISymbol> StaticTargets(IOperation target) => target switch
    {
        IFieldReferenceOperation { Field.IsStatic: true } field => [field.Field],
        IPropertyReferenceOperation { Property.IsStatic: true } property => [property.Property],
        IFieldReferenceOperation { Instance: { Type.IsValueType: true } receiver } => StaticTargets(receiver),
        ITupleOperation tuple => tuple.Elements.SelectMany(StaticTargets),
        IConversionOperation conversion => StaticTargets(conversion.Operand),
        _ => []
    };

    internal (string Decision, string Reason) Compare(IReadOnlyDictionary<ISymbol, string> changed,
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

        ResetWalk();
        Add(root);
        // Instance initialization can supply values subsequently read by SetupScene.
        foreach (var constructor in rules.InstanceConstructors)
            Add(constructor);
        while (pending.TryDequeue(out var symbol))
        {
            if (changed.TryGetValue(symbol, out string? name)) return new("affected", name);
            Scan(symbol);
        }
        if (!sameShape || structural.Count != 0) return Unknown();
        return UnresolvedDependency() is { } reason ? new("unknown", reason)
            : new("unaffected", string.Join(", ", changed.Values.Order(StringComparer.Ordinal)));

        (string, string) Unknown() => new("unknown", structural.Count == 0 ? "C# declaration shape" : string.Join(", ", structural.Distinct().Order(StringComparer.Ordinal)));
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
        if (symbol is null) return;
        if (fingerprint) dependencies.Add(SymbolIdentity(symbol));
        if (!SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)) return;
        symbol = symbol.OriginalDefinition;
        if (seen.Add(symbol)) pending.Enqueue(symbol);
    }

    private static string SymbolIdentity(ISymbol symbol)
        => $"{symbol.ContainingAssembly?.Identity}|{symbol.Kind}|{symbol.GetDocumentationCommentId()}|{symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}";

    private void Scan(ISymbol symbol)
    {
        current = symbol;
        Add(symbol.ContainingType);
        if (fingerprint && symbol.IsStatic && symbol is IFieldSymbol or IPropertySymbol)
        {
            writesByTarget ??= StaticWrites().ToLookup<StaticWrite, ISymbol>(write => write.Target.OriginalDefinition, SymbolEqualityComparer.Default);
            foreach (var write in writesByTarget[symbol])
            {
                uncertain ??= write.Unknown;
                dependencies.Add("write|" + TokenIdentity(write.Value.Syntax));
                Visit(write.Value);
            }
        }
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
            var model = Model(reference.SyntaxTree);
            if (fingerprint)
            {
                var syntax = declaration is TypeDeclarationSyntax typeSyntax && symbol is INamedTypeSymbol
                    ? typeSyntax.WithMembers(default) : declaration;
                dependencies.Add(SymbolIdentity(symbol) + "|" + TokenIdentity(syntax));
            }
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
                case AnonymousFunctionExpressionSyntax lambda when fingerprint:
                    Visit(model.GetOperation(lambda));
                    break;
                case LocalFunctionStatementSyntax local when fingerprint:
                    Visit(model.GetOperation(local));
                    break;
                case TypeDeclarationSyntax { ParameterList: not null, BaseList: { } bases } when symbol is IMethodSymbol:
                    foreach (var baseCall in bases.Types.OfType<PrimaryConstructorBaseTypeSyntax>())
                    {
                        if (model.GetOperation(baseCall) is { } call) Visit(call);
                        else uncertain ??= symbol.ToDisplayString();
                    }
                    break;
            }
        }
    }

    // Length prefixes preserve token boundaries, including inside raw strings.
    private static string TokenIdentity(SyntaxNode syntax) => string.Concat(syntax.DescendantTokens()
        .Select(token => $"{token.RawKind}:{token.Text.Length}:{token.Text}"));

    private void Call(IMethodSymbol? method, bool virtualCall, ITypeSymbol? receiver)
    {
        if (method is null) return;
        Add(method);
        var owner = method.ContainingType;
        if (method.MethodKind is MethodKind.DelegateInvoke or MethodKind.FunctionPointerSignature ||
            IsReflectionNamespace(owner.ContainingNamespace) ||
            (owner.Name is "Activator" or "Type" or "RuntimeHelpers" &&
                owner.ToDisplayString() is "System.Activator" or "System.Type" or "System.Runtime.CompilerServices.RuntimeHelpers") ||
            (virtualCall && !method.IsSealed && receiver is { IsSealed: false } &&
             (method.IsVirtual || method.IsAbstract || method.IsOverride || owner.TypeKind == TypeKind.Interface) &&
             (SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, compilation.Assembly) ||
              MayDispatchToSource(owner))))
            uncertain ??= $"{current!.ToDisplayString()} -> {method.ToDisplayString()}";
    }

    private bool IsReflectionNamespace(INamespaceSymbol ns)
    {
        if (!reflectionNamespaces.TryGetValue(ns, out bool reflection))
            reflectionNamespaces.Add(ns, reflection = ns.ToDisplayString().StartsWith("System.Reflection", StringComparison.Ordinal));
        return reflection;
    }

    private bool MayDispatchToSource(INamedTypeSymbol owner)
    {
        if (sourceDispatchContracts is null)
        {
            sourceDispatchContracts = new(SymbolEqualityComparer.Default);
            foreach (var type in SourceTypes(compilation.Assembly.GlobalNamespace))
            {
                foreach (var contract in type.AllInterfaces) sourceDispatchContracts.Add(contract.OriginalDefinition);
                for (var parent = type.BaseType; parent is not null; parent = parent.BaseType)
                    sourceDispatchContracts.Add(parent.OriginalDefinition);
            }
        }
        return sourceDispatchContracts.Contains(owner.OriginalDefinition);

        static IEnumerable<INamedTypeSymbol> SourceTypes(INamespaceOrTypeSymbol container)
        {
            foreach (var type in container.GetTypeMembers())
            {
                yield return type;
                foreach (var nested in SourceTypes(type)) yield return nested;
            }
            if (container is INamespaceSymbol scope)
                foreach (var child in scope.GetNamespaceMembers())
                    foreach (var type in SourceTypes(child)) yield return type;
        }
    }

    private static IOperation? StripConversion(IOperation? value)
    {
        while (value is IConversionOperation { OperatorMethod: null } conversion) value = conversion.Operand;
        if (value is IConditionalAccessInstanceOperation)
        {
            for (var ancestor = value.Parent; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor is IConditionalAccessOperation access) return StripConversion(access.Operation);
        }
        return value;
    }

    private void FollowInvocation(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.MethodKind == MethodKind.DelegateInvoke && StripConversion(call.Instance) is IParameterReferenceOperation reference)
        {
            Add(method);
            delegateCalls.TryAdd(reference.Parameter.OriginalDefinition, $"{current!.ToDisplayString()} -> {method.ToDisplayString()}");
            return;
        }
        Call(method, call.IsVirtual, call.Instance?.Type);
        if (!SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly)) return;
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter is not { Type.TypeKind: TypeKind.Delegate } parameter) continue;
            var source = StripConversion(argument.Value) switch
            {
                IDelegateCreationOperation { Target: IAnonymousFunctionOperation or IMethodReferenceOperation } => new DelegateSource(true, null),
                IParameterReferenceOperation forwarded => new(false, forwarded.Parameter.OriginalDefinition),
                { ConstantValue: { HasValue: true, Value: null } } => new(true, null),
                _ => default
            };
            var original = parameter.OriginalDefinition;
            if (!delegateArguments.TryGetValue(original, out var origins)) delegateArguments.Add(original, origins = []);
            origins.Add(source);
        }
    }

    private string? UnresolvedDependency()
    {
        if (uncertain is not null) return uncertain;
        foreach (var (parameter, reason) in delegateCalls)
        {
            var active = new HashSet<IParameterSymbol>(SymbolEqualityComparer.Default);
            if (!Proven(parameter)) return reason;

            bool Proven(IParameterSymbol input)
            {
                if (unresolvedParameters.Contains(input) || !delegateArguments.TryGetValue(input, out var sources) || !active.Add(input)) return false;
                bool known = sources.All(source => source.Known || source.Forwarded is { } other && Proven(other));
                active.Remove(input);
                return known;
            }
        }
        return null;
    }

    public override void Visit(IOperation? operation)
    {
        var writable = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument => argument.Value,
            IVariableDeclaratorOperation { Symbol.RefKind: RefKind.Ref } variable => variable.Initializer?.Value,
            _ => null
        };
        if (writable is not null)
            foreach (var target in writable.DescendantsAndSelf().OfType<IParameterReferenceOperation>())
                if (target.Parameter.Type.TypeKind == TypeKind.Delegate) unresolvedParameters.Add(target.Parameter.OriginalDefinition);
        switch (operation)
        {
            case IInvocationOperation call:
                FollowInvocation(call);
                break;
            case IObjectCreationOperation creation:
                Call(creation.Constructor, false, null);
                break;
            case IMethodReferenceOperation method:
                Call(method.Method, method.IsVirtual, method.Instance?.Type);
                foreach (var parameter in method.Method.OriginalDefinition.Parameters)
                    if (parameter.Type.TypeKind == TypeKind.Delegate) unresolvedParameters.Add(parameter);
                break;
            case IFieldReferenceOperation field:
                Add(field.Field);
                if (fingerprint && !field.Field.IsStatic && field.Instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
                    && current is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
                    uncertain ??= $"Captured instance field {field.Field.ToDisplayString()}";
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
                var info = Model(loop.SyntaxTree).GetForEachStatementInfo(loop);
                Call(info.GetEnumeratorMethod, false, null);
                Call(info.MoveNextMethod, false, null);
                Call(info.CurrentProperty?.GetMethod, false, null);
                Call(info.DisposeMethod, false, null);
                Call(info.ElementConversion.MethodSymbol, false, null);
                break;
            case IUsingOperation usingScope:
                CheckDispose(usingScope.Resources, usingScope.IsAsynchronous);
                break;
            case IUsingDeclarationOperation usingDeclaration:
                CheckDispose(usingDeclaration.DeclarationGroup, usingDeclaration.IsAsynchronous);
                break;
            case IDeconstructionAssignmentOperation { Syntax: AssignmentExpressionSyntax deconstruction }:
                FollowDeconstruction(Model(deconstruction.SyntaxTree).GetDeconstructionInfo(deconstruction));
                break;
            case IInvalidOperation or IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicMemberReferenceOperation
                or IFunctionPointerInvocationOperation or IAwaitOperation or IDeconstructionAssignmentOperation:
                uncertain ??= current!.ToDisplayString();
                break;
            case ILocalReferenceOperation local when fingerprint && local.Local.ContainingSymbol is { } localOwner &&
                !seen.Contains(localOwner.OriginalDefinition) && !SymbolEqualityComparer.Default.Equals(localOwner, Model(local.Syntax.SyntaxTree).GetEnclosingSymbol(local.Syntax.SpanStart)):
                uncertain ??= $"Captured local {local.Local.Name}";
                break;
            case IParameterReferenceOperation parameter when fingerprint && parameter.Parameter.ContainingSymbol is { } parameterOwner &&
                !seen.Contains(parameterOwner.OriginalDefinition) && !SymbolEqualityComparer.Default.Equals(parameterOwner, Model(parameter.Syntax.SyntaxTree).GetEnclosingSymbol(parameter.Syntax.SpanStart)):
                uncertain ??= $"Captured parameter {parameter.Parameter.Name}";
                break;
        }
        base.Visit(operation);
    }

    private void FollowDeconstruction(DeconstructionInfo info)
    {
        Call(info.Method, true, info.Method?.ContainingType);
        Call(info.Conversion?.MethodSymbol, false, null);
        foreach (var nested in info.Nested) FollowDeconstruction(nested);
    }

    private void CheckDispose(IOperation resources, bool asynchronous)
    {
        IEnumerable<ITypeSymbol> types = resources is IVariableDeclarationGroupOperation declarations
            ? declarations.Declarations.SelectMany(declaration => declaration.Declarators.Select(variable => variable.Symbol.Type))
            : resources.Type is { } resourceType ? [resourceType] : [];
        if (asynchronous || resources is not IVariableDeclarationGroupOperation && resources.Type is null)
        {
            uncertain ??= $"{current!.ToDisplayString()} -> dispose";
            return;
        }
        var contract = compilation.GetSpecialType(SpecialType.System_IDisposable);
        var dispose = contract.GetMembers("Dispose").SingleOrDefault();
        foreach (var type in types)
        {
            if (type is INamedTypeSymbol named && (named.IsSealed || named.IsValueType) &&
                dispose is not null && named.FindImplementationForInterfaceMember(dispose) is IMethodSymbol method)
                Add(method);
            else uncertain ??= $"{current!.ToDisplayString()} -> dispose {type.ToDisplayString()}";
        }
    }
}
