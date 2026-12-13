using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        internal bool ThreeCutoutColor { get; init; }
        private bool cutoutColorTail;
        // Shadow-coverage program only: set after the last main statement that can discard.
        private bool coverageTail;
        private bool coverageTailRuntime;
        private readonly Dictionary<Call, Data> preCutoutValues = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<string> functionsWithDiscard = new(StringComparer.Ordinal);
        // Top-level statements of main, including calls in arguments, conditions and initializers.
        private readonly HashSet<Statement> helperCutouts = new(ReferenceEqualityComparer.Instance);
        private readonly List<(ShaderExpr<ShaderBool> Condition, ShaderSourceSpan Source)> helperPredicates = [];

        private bool ContainsDiscard(Statement statement) => helperCutouts.Contains(statement) || statement switch
        {
            Discard => true,
            Block block => block.Statements.Any(ContainsDiscard),
            Sequence sequence => sequence.Statements.Any(ContainsDiscard),
            If branch => ContainsDiscard(branch.Yes) || branch.No is not null && ContainsDiscard(branch.No),
            For loop => ContainsDiscard(loop.Body),
            While loop => ContainsDiscard(loop.Body),
            _ => false
        };

        private static bool IsPlainDiscard(Statement statement) => statement switch
        {
            Discard => true,
            Block { Statements: [var only] } => IsPlainDiscard(only),
            Sequence { Statements: [var only] } => IsPlainDiscard(only),
            _ => false
        };

        private void ExecuteCutoutColor(Block body)
        {
            // The prefix still builds the checked coverage mask in ordinary SSA. After the
            // last statement that can change that mask, runtime locals cannot escape into it.
            int lastDiscard = Array.FindLastIndex(body.Statements, ContainsDiscard);
            Push();
            try { _ = ExecuteSequence(body.Statements, True, lastDiscard < 0 ? -1 : lastDiscard + 1); }
            finally { Pop(); }
        }

        private void ExecuteCoverage(Block body)
        {
            current = body.Span;
            int lastDiscard = Array.FindLastIndex(body.Statements, ContainsDiscard);
            Push();
            try { _ = ExecuteSequence(body.Statements, True, coverageBoundary: lastDiscard < 0 ? -1 : lastDiscard + 1); }
            finally { Pop(); coverageTail = false; }
        }

        private void BeginCutoutColorTail(Statement tail)
        {
            cutoutColorTail = true;
            if (discarded.Constant == false || discardSource is not { } at) return;
            if (!TryPrepareRegion(tail, out _, beforeCutout: true)) return;
            var rejected = Boolean(discarded, at);
            // Linked varyings are registered after main. Coverage() still validates the
            // whole predicate then, including every input sampled by the shadow pass.
            if (graph.NumericChecks != ShaderNumericChecks.ThreeGpu && discarded.Constant is null &&
                graph.GlslDiscardOperandsFinite(discarded.Expression, at) is { } finite)
                rejected = ShaderGlslArithmetic.From(graph.And(discarded.Expression, finite, at));
            Control("discard-coverage", at, rejected);
        }
    }
}
