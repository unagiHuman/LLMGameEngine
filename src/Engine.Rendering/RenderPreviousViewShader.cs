namespace Engine.Rendering;

/// <summary>Project an explicit world point through the previous successfully completed camera.
/// This reads camera metadata from the declared Motion context, without sampling ObjectId, Depth or rigid surface Motion.
/// Static-world points are not a model for wind or deformation; the author supplies their previous world position.</summary>
public static class RenderPreviousViewShader
{
    public static ShaderViewProjection Project(ShaderGraphBuilder graph, ShaderSampled2D motion,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderSourceSpan? source = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ProjectPreviousView(motion, worldPosition, source);
    }
    internal static bool IsOperation(ShaderOperation operation) => operation is ShaderOperation.PreviousViewProjectedUv
        or ShaderOperation.PreviousViewProjectedDepth or ShaderOperation.PreviousViewProjectedValid;
    public static bool RequiresPreviousView(ShaderProgram program)
    { ArgumentNullException.ThrowIfNull(program); return program.NodeData.ToArray().Any(n => IsOperation(n.Operation)); }
}

public sealed partial class ShaderGraphBuilder
{
    internal ShaderViewProjection ProjectPreviousView(ShaderSampled2D motion, ShaderExpr<ShaderFloat3> position, ShaderSourceSpan? source)
    {
        var binding = Own(motion);
        if (binding.Kind != RenderMotionSampling.Kind) throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_RESOURCE", "Previous View projection requires a same-owner Motion camera context.");
        var point = Own(position);
        if (point.Semantic != ShaderSemantic.WorldPosition) throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_POSITION", "Previous View projection requires Float3/WorldPosition.", point);
        var args = new[] { point.Id }; var span = source ?? new("<RenderPreviousViewShader.Project>", Symbol: binding.Name);
        return new(Append<ShaderFloat2>(ShaderOperation.PreviousViewProjectedUv, ShaderSemantic.None, args, [], binding.Name, span),
            Append<ShaderFloat>(ShaderOperation.PreviousViewProjectedDepth, ShaderSemantic.None, args, [], binding.Name, span),
            Append<ShaderBool>(ShaderOperation.PreviousViewProjectedValid, ShaderSemantic.None, args, [], binding.Name, span));
    }
}
