using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        // GLSL evaluates only the chosen arm of if/else and ?:. Ordinary lowering builds both arms and selects the
        // result, which runs every texture read in both arms and lets a sample in the arm that is not chosen
        // invalidate the pixel. An if/else, or a whole-statement ?: assignment, whose arms read a texture is emitted
        // as real runtime control flow instead, so only the chosen arm runs. Branches without texture reads keep the
        // original lowering, so their IR is unchanged.
        private static readonly HashSet<string> SamplingBuiltins = new(StringComparer.Ordinal)
        {
            "texture", "texture2D", "textureCube", "texture2DLod", "textureCubeLod", "textureLod", "textureGrad",
            "textureOffset", "textureLodOffset", "textureGradOffset", "textureProj", "textureProjLod", "texelFetch", "texelFetchOffset"
        };
        private readonly Dictionary<string, bool> functionSamples = new(StringComparer.Ordinal);

        private bool WantsRuntimeBranch(If branch)
            => runtimeConstructionDepth == 0 && loopDepth == 0 &&
               !EndsOutside(branch.Yes) && (branch.No is null || !EndsOutside(branch.No)) &&
               (Samples(branch.Yes) || branch.No is not null && Samples(branch.No));

        private Flow ExecuteRuntimeBranch(If branch, Mask mask)
        {
            diagnostics.Add(new("SHADER_GLSL_BRANCH_RUNTIME", "info",
                "if/else reads a texture in an arm; it is emitted as a real branch so only the chosen arm runs.", Source: branch.Span));
            return ExecuteRuntimeLoop(branch, mask);
        }

        // x = c ? a : b; and T x = c ? a : b; where an arm reads a texture become the equivalent if/else.
        private Statement? RuntimeTernary(Statement statement)
        {
            if (runtimeConstructionDepth != 0 || loopDepth != 0) return null;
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

        // discard is not supported inside runtime control; break/continue would leave through the branch to an enclosing
        // unrolled loop, and return would leave the function from a branch that has no loop to stop. Such arms keep the
        // ordinary lowering (a nested branch inside them can still be real).
        private static bool EndsOutside(Statement statement) => statement switch
        {
            Discard => true,
            Jump => true,
            Block block => block.Statements.Any(EndsOutside),
            Sequence sequence => sequence.Statements.Any(EndsOutside),
            If branch => EndsOutside(branch.Yes) || branch.No is not null && EndsOutside(branch.No),
            _ => false
        };
    }
}
