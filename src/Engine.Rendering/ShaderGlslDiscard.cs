namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    private readonly Dictionary<int, ShaderExpr<ShaderFloat>> glslFragmentDepths = [];
    internal void NoteGlslFragmentDepth(ShaderExpr<ShaderFloat4> color, ShaderExpr<ShaderFloat> depth)
    {
        _ = Own(depth);
        glslFragmentDepths.Add(Own(color).Id, depth);
    }
    internal ShaderExpr<ShaderFloat>? GlslFragmentDepth(ShaderExpr<ShaderFloat4> color)
        => glslFragmentDepths.TryGetValue(Own(color).Id, out var depth) ? depth : null;
    private readonly Dictionary<int, ShaderExpr<ShaderFloat>> glslCoverage = [];

    internal void NoteGlslCoverage(ShaderExpr<ShaderFloat4> color, ShaderExpr<ShaderFloat> coverage)
        => glslCoverage.Add(Own(color).Id, coverage);

    internal ShaderExpr<ShaderFloat>? GlslCoverage(ShaderExpr<ShaderFloat4> color)
        => glslCoverage.TryGetValue(Own(color).Id, out var coverage) ? coverage : null;

    internal ShaderExpr<ShaderBool> GlslFinite(int id, ShaderSourceSpan source) =>
        new(this, AppendNode(ShaderOperation.GlslTypedNumeric, ShaderValueType.Bool, ShaderSemantic.None, [id], [], "finiteCoverageOperand", source));

    // A comparison can turn NaN into a finite false mask. Check its floating point operands
    // before accepting coverage; earlier arithmetic follows the shader's FinalOutput policy.
    internal ShaderExpr<ShaderBool>? GlslDiscardOperandsFinite(ShaderExpr<ShaderBool> condition, ShaderSourceSpan source)
    {
        HashSet<int> visited = [];
        Stack<int> pending = new();
        pending.Push(Own(condition).Id);
        ShaderExpr<ShaderBool>? finite = null;
        while (pending.TryPop(out int id))
        {
            if (!visited.Add(id)) continue;
            var node = Node(id);
            if (node.Operation == ShaderOperation.Constant) continue;
            if (ShaderTypes.Numeric(node.Type))
            {
                var operand = GlslFinite(id, source);
                finite = finite is { } previous ? And(previous, operand, source) : operand;
            }
            else
            {
                foreach (int argument in node.Arguments) pending.Push(argument);
            }
        }
        return finite;
    }

    internal void ValidateGlslDiscardCondition(ShaderExpr<ShaderBool> condition, ShaderSourceSpan discard,
        IReadOnlyDictionary<int, (string Name, ShaderSourceSpan Source)> inputs,
        IReadOnlyDictionary<ShaderSourceSpan, string> calls)
    {
        HashSet<(string? Function, int Node)> visited = [];
        Stack<(ShaderGraphFunction? Function, int Node)> pending = new();
        pending.Push((null, Own(condition).Id));
        while (pending.TryPop(out var item))
        {
            var (function, id) = item;
            if (!visited.Add((function?.Name, id))) continue;
            var node = function is null ? Node(id) : function.NodeData[id];
            string? kind = node.Operation switch
            {
                ShaderOperation.TextureFootprintLod or ShaderOperation.SampleImageImplicit => "implicit texture LOD",
                ShaderOperation.GlslGradientLod => "texture gradient",
                ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY or
                    ShaderOperation.GlslDerivativeX or ShaderOperation.GlslDerivativeY => "screen-space derivative",
                ShaderOperation.SampleCube => "cube texture",
                ShaderOperation.SampleBufferTexel => "buffer texel",
                ShaderOperation.Sample2D when !resources.TryGetValue(node.Name!, out var resource) || resource.Kind != "texture2D"
                    => resource?.Kind ?? "unsupported sampler",
                ShaderOperation.Input when function is null && !glslVaryings.Any(varying => varying.NodeId == id)
                    => MaterialShaderAuthoring.ShadowInputKind(node.Name!, node.Type, node.Semantic),
                _ => null
            };
            if (kind is not null)
            {
                string name = calls.GetValueOrDefault(node.Source) ?? node.Name ?? node.Operation.ToString();
                var at = node.Source;
                if (function is null && node.Operation == ShaderOperation.Input && inputs.TryGetValue(id, out var input))
                    (name, at) = input;
                throw MaterialShaderAuthoring.DiscardShadowError(name, kind, at.Line > 0 && at.Column > 0 ? at : discard);
            }
            foreach (int argument in node.Arguments) pending.Push((function, argument));
            if (node.Operation == ShaderOperation.Call && graphFunctions.TryGetValue(node.Name!, out var called))
                pending.Push((called, called.OutputNodeId));
        }
    }
}
