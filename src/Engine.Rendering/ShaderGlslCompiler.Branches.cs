using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        // Cheap arithmetic arms keep the existing select lowering. Count scalar syntax operations and expand
        // helper calls for the estimate, independently of the graph's numeric-check policy.
        private const int BranchOperationThreshold = 48;
        private static readonly HashSet<string> SamplingBuiltins = new(StringComparer.Ordinal)
        {
            "texture", "texture2D", "textureCube", "texture2DLod", "textureCubeLod", "textureLod", "textureGrad",
            "textureOffset", "textureLodOffset", "textureGradOffset", "textureProj", "textureProjLod", "texelFetch", "texelFetchOffset"
        };
        private readonly Dictionary<string, bool> functionSamples = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> functionControlCosts = new(StringComparer.Ordinal);
        private readonly HashSet<ShaderSourceSpan> eagerBranchSites = [];
        private int eagerControlDepth;
        internal bool KeepLegacyControl { get; init; }
        internal bool PreferRuntimeBranches { get; init; }
        internal bool ThreeControlFlow { get; init; }
        internal string? ThreeFullscreenVarying { get; init; }

        private bool WantsRuntimeBranch(If branch)
        {
            if (ThreeControlFlow && eagerControlDepth == 0)
                return loopDepth == 0 || !ContainsLoopExit(branch.Yes) && (branch.No is null || !ContainsLoopExit(branch.No));
            if (runtimeConstructionDepth != 0 || eagerControlDepth != 0) return false;
            if (PreferRuntimeBranches && !KeepLegacyControl && !forceUnrollForTest)
                return loopDepth == 0 || !ContainsLoopExit(branch.Yes) && (branch.No is null || !ContainsLoopExit(branch.No));
            if (loopDepth != 0) return false;
            if (KeepLegacyControl || forceUnrollForTest || unit.HasDiscard) return WasRuntimeSampleBranch(branch);
            return ControlCost(branch.Yes) >= BranchOperationThreshold ||
                branch.No is not null && ControlCost(branch.No) >= BranchOperationThreshold;
        }

        private bool WasRuntimeSampleBranch(If branch)
            => !ContainsLoopExit(branch.Yes) && (branch.No is null || !ContainsLoopExit(branch.No)) &&
               (Samples(branch.Yes) || branch.No is not null && Samples(branch.No));

        private int ControlCost(Statement statement) => statement switch
        {
            For or While => BranchOperationThreshold,
            Block block => block.Statements.Sum(ControlCost),
            Sequence sequence => sequence.Statements.Sum(ControlCost),
            Variable { Initial: { } value } => ControlCost(value),
            Assignment assignment => 1 + ControlCost(assignment.Target) + ControlCost(assignment.Value),
            ExpressionStatement expression => ControlCost(expression.Value),
            If branch => 1 + ControlCost(branch.Condition) + ControlCost(branch.Yes) + (branch.No is null ? 0 : ControlCost(branch.No)),
            Jump { Value: { } value } => ControlCost(value),
            _ => 0
        };

        private int ControlCost(Expression expression) => expression switch
        {
            Call call => Math.Min(BranchOperationThreshold, FunctionControlCost(call.Identifier.Text) + call.Arguments.Sum(ControlCost)),
            Unary unary => 1 + ControlCost(unary.Value),
            Postfix postfix => 1 + ControlCost(postfix.Value),
            Binary binary => 1 + ControlCost(binary.Left) + ControlCost(binary.Right),
            Conditional conditional => 1 + ControlCost(conditional.Condition) + ControlCost(conditional.Yes) + ControlCost(conditional.No),
            Member member => ControlCost(member.Target),
            Subscript subscript => 1 + ControlCost(subscript.Target) + ControlCost(subscript.Index),
            _ => 0
        };

        private int FunctionControlCost(string name)
        {
            if (SamplingBuiltins.Contains(name)) return BranchOperationThreshold;
            if (!functions.TryGetValue(name, out var function)) return 1;
            if (functionControlCosts.TryGetValue(name, out int cost)) return cost;
            functionControlCosts[name] = 1; // Recursion is rejected when the function is lowered.
            return functionControlCosts[name] = Math.Min(BranchOperationThreshold, ControlCost(function.Body));
        }

        // x = c ? a : b; and T x = c ? a : b; where an arm reads a texture become the equivalent if/else.
        private Statement? RuntimeTernary(Statement statement)
        {
            if (ThreeControlFlow) return null;
            if (runtimeConstructionDepth != 0 || loopDepth != 0 || eagerControlDepth != 0) return null;
            if (statement is Variable { Constant: false, Initial: Conditional declared } variable && (Samples(declared.Yes) || Samples(declared.No)))
            {
                var name = new Name(variable.Identifier);
                var assign = new Token("=", declared.Operator.Span);
                return new Sequence(variable.Type, [variable with { Initial = null },
                    new If(declared.Operator, declared.Condition, new Assignment(assign, name, declared.Yes), new Assignment(assign, name, declared.No))]);
            }
            if (statement is Assignment { Operator.Text: "=", Value: Conditional assigned } assignment && (Samples(assigned.Yes) || Samples(assigned.No)))
                return new If(assigned.Operator, assigned.Condition, assignment with { Value = assigned.Yes }, assignment with { Value = assigned.No });
            return null;
        }

        private bool Samples(Expression expression) => expression switch
        {
            Call call => SamplingBuiltins.Contains(call.Identifier.Text) || FunctionSamples(call.Identifier.Text) || call.Arguments.Any(Samples),
            Unary unary => Samples(unary.Value),
            Postfix postfix => Samples(postfix.Value),
            Binary binary => Samples(binary.Left) || Samples(binary.Right),
            Conditional conditional => Samples(conditional.Condition) || Samples(conditional.Yes) || Samples(conditional.No),
            Member member => Samples(member.Target),
            Subscript subscript => Samples(subscript.Target) || Samples(subscript.Index),
            _ => false
        };

        private bool Samples(Statement statement) => statement switch
        {
            Block block => block.Statements.Any(Samples),
            Sequence sequence => sequence.Statements.Any(Samples),
            Variable variable => variable.Initial is not null && Samples(variable.Initial),
            Assignment assignment => Samples(assignment.Target) || Samples(assignment.Value),
            ExpressionStatement expression => Samples(expression.Value),
            If branch => Samples(branch.Condition) || Samples(branch.Yes) || branch.No is not null && Samples(branch.No),
            For loop => Samples(loop.Initial) || Samples(loop.Condition) || Samples(loop.Increment) || Samples(loop.Body),
            While loop => Samples(loop.Condition) || Samples(loop.Body),
            Jump jump => jump.Value is not null && Samples(jump.Value),
            _ => false
        };

        private bool FunctionSamples(string name)
        {
            if (!functions.TryGetValue(name, out var function)) return false;
            if (functionSamples.TryGetValue(name, out bool known)) return known;
            functionSamples[name] = false; // recursion is rejected elsewhere; this only stops the walk
            bool samples = Samples(function.Body);
            functionSamples[name] = samples;
            return samples;
        }

        private static bool ContainsLoopExit(Statement statement) => statement switch
        {
            Jump => true,
            Block block => block.Statements.Any(ContainsLoopExit),
            Sequence sequence => sequence.Statements.Any(ContainsLoopExit),
            If branch => ContainsLoopExit(branch.Yes) || branch.No is not null && ContainsLoopExit(branch.No),
            _ => false
        };
    }
}
