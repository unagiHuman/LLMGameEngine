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

    internal void ValidateGlslDiscardCondition(ShaderExpr<ShaderBool> condition)
    {
        HashSet<(string? Function, int Node)> visited = [];
        Stack<(ShaderGraphFunction? Function, int Node)> pending = new();
        pending.Push((null, Own(condition).Id));
        while (pending.TryPop(out var item))
        {
            var (function, id) = item;
            if (!visited.Add((function?.Name, id))) continue;
            var node = function is null ? Node(id) : function.NodeData[id];
            if (node.Operation is ShaderOperation.SampleCube or ShaderOperation.SampleBufferTexel
                or ShaderOperation.TextureFootprintLod or ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY
                or ShaderOperation.GlslDerivativeX or ShaderOperation.GlslDerivativeY or ShaderOperation.GlslGradientLod
                || node.Operation == ShaderOperation.Input && function is null &&
                    node.Name is not ("uv" or "worldNormal" or "worldPosition" or "sampled" or "surfaceObserver") &&
                    !glslVaryings.Any(varying => varying.NodeId == id)
                || node.Operation == ShaderOperation.Sample2D &&
                    (!resources.TryGetValue(node.Name!, out var resource) || resource.Kind != "texture2D"))
                throw ShaderErrors.Fail("SHADER_GLSL_DISCARD_SHADOW", "The cutout must evaluate identically in the light projection. Use UV, mesh data, linked varyings, uniforms or a 2D texture with an explicit LOD.",
                    source: node.Source, actual: node.Name ?? node.Operation.ToString());
            foreach (int argument in node.Arguments) pending.Push((function, argument));
            if (node.Operation == ShaderOperation.Call && graphFunctions.TryGetValue(node.Name!, out var called))
                pending.Push((called, called.OutputNodeId));
        }
    }
}
