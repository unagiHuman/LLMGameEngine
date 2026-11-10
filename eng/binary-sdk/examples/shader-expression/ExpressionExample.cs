using Engine.Rendering;

/// <summary>Build a Compute graph from explicitly typed inputs; no reflection or native functions.</summary>
public static class ExpressionExample
{
    public static ShaderProgram Build()
    {
        var graph = new ShaderGraphBuilder();
        var expression = new ShaderExpressionCompiler(graph);
        expression.Bind("uv", graph.Input<ShaderFloat2>("uv"));
        var output = expression.Compile<ShaderFloat4>("""
            let x = uv.x * 2.0 + 0.25;
            let y = saturate(uv.y);
            let gain = x > 1.0 ? 0.5 : 1.0;
            float4(x, y, gain, 1.0)
            """, "ExpressionExample.shader");
        return graph.Build("expressionMain", output);
    }
}
