namespace Engine.Rendering;

/// <summary>Project an explicit world point through the previous successfully completed camera.
/// This reads camera metadata from the declared Motion context, without sampling ObjectId, Depth or rigid surface Motion.
/// Static-world points are not a model for wind or deformation; the author supplies their previous world position.</summary>
public static class RenderPreviousViewShader
{
    public const string IncidentDirectionCapability = "previous-view-ray-v1";
    /// <summary>Incident camera ray at an explicit UV of the previous successfully completed View.
    /// Cold, cut and finite off-view coordinates are invalid. Does not infer prior geometry or sample Depth.</summary>
    public static ShaderPreviousViewRay IncidentDirectionAtUv(ShaderGraphBuilder graph, ShaderSampled2D motion,
        ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan? source = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.PreviousViewIncidentDirection(motion, uv, source);
    }
    public static ShaderViewProjection Project(ShaderGraphBuilder graph, ShaderSampled2D motion,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderSourceSpan? source = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ProjectPreviousView(motion, worldPosition, source);
    }
    internal static bool IsOperation(ShaderOperation operation) => operation is ShaderOperation.PreviousViewProjectedUv
        or ShaderOperation.PreviousViewProjectedDepth or ShaderOperation.PreviousViewProjectedValid
        or ShaderOperation.PreviousViewIncidentDirection or ShaderOperation.PreviousViewIncidentValid;
    public static bool RequiresIncidentDirection(ShaderProgram program)
    { ArgumentNullException.ThrowIfNull(program); return program.NodeData.ToArray().Any(n => n.Operation is ShaderOperation.PreviousViewIncidentDirection or ShaderOperation.PreviousViewIncidentValid); }
    public static bool RequiresPreviousView(ShaderProgram program)
    { ArgumentNullException.ThrowIfNull(program); return program.NodeData.ToArray().Any(n => IsOperation(n.Operation)); }
}

public sealed record ShaderPreviousViewRay(ShaderExpr<ShaderFloat3> IncidentDirection, ShaderExpr<ShaderBool> Valid);

public sealed partial class ShaderGraphBuilder
{
    internal ShaderPreviousViewRay PreviousViewIncidentDirection(ShaderSampled2D motion, ShaderExpr<ShaderFloat2> uv, ShaderSourceSpan? source)
    {
        var binding = Own(motion);
        if (binding.Kind != RenderMotionSampling.Kind) throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_RESOURCE", "Previous View ray requires a same-owner Motion camera context.");
        var point = Own(uv);
        if (point.Semantic != ShaderSemantic.None) throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_UV", "Previous View ray requires Float2/None UV.", point);
        var args = new[] { point.Id }; var span = source ?? new("<RenderPreviousViewShader.IncidentDirectionAtUv>", Symbol: binding.Name);
        return new(Append<ShaderFloat3>(ShaderOperation.PreviousViewIncidentDirection, ShaderSemantic.WorldDirection, args, [], binding.Name, span),
            Append<ShaderBool>(ShaderOperation.PreviousViewIncidentValid, ShaderSemantic.None, args, [], binding.Name, span));
    }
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
