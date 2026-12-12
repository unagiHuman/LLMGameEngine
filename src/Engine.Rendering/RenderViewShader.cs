namespace Engine.Rendering;

/// <summary>Typed reconstruction from an explicit normalized UV and same-view device depth.</summary>
public sealed record ShaderViewSurface(ShaderExpr<ShaderFloat3> WorldPosition,ShaderExpr<ShaderFloat> ViewDepth,
    ShaderExpr<ShaderFloat> CameraDistance,ShaderExpr<ShaderBool> Valid);
/// <summary>Projection into the current Vulkan view. Invalid finite positions produce zero coordinates.</summary>
public sealed record ShaderViewProjection(ShaderExpr<ShaderFloat2> Uv,ShaderExpr<ShaderFloat> DeviceDepth,ShaderExpr<ShaderBool> Valid);
/// <summary>Current-view projection and signed linear distance along the camera's forward axis, computed from the same world point.</summary>
public sealed record ShaderViewDepthProjection(ShaderExpr<ShaderFloat2> Uv,ShaderExpr<ShaderFloat> DeviceDepth,
    ShaderExpr<ShaderFloat> ViewDepth,ShaderExpr<ShaderBool> Valid);

/// <summary>Camera operations for public Color and numerical Compute declarations; camera values remain runtime-owned.</summary>
public static partial class RenderViewShader
{
    public const string ProjectedViewDepthCapability = "projected-view-depth-v1";
    public static ShaderViewSurface Reconstruct(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat> deviceDepth,ShaderSourceSpan? source=null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ReconstructView(uv,deviceDepth,source);
    }
    public static ShaderViewProjection Project(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> worldPosition,ShaderSourceSpan? source=null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ProjectView(worldPosition,source);
    }
    /// <summary>Project one known world point and obtain its linear View depth without an inverse reconstruction. Invalid finite projections return zero coordinates and depths.</summary>
    public static ShaderViewDepthProjection ProjectWithDepth(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> worldPosition,ShaderSourceSpan? source=null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ProjectViewWithDepth(worldPosition,source);
    }
    public static ShaderExpr<ShaderFloat3> Eye(ShaderGraphBuilder graph,ShaderSourceSpan? source=null)
    {ArgumentNullException.ThrowIfNull(graph);return graph.ViewEye(source);}
    /// <summary>Read a column of the current column-vector view-projection matrix (or its inverse).
    /// Columns correspond to rows of the System.Numerics row-vector matrix.</summary>
    public static ShaderExpr<ShaderFloat4> MatrixColumn(ShaderGraphBuilder graph, int column, bool inverse = false)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (column is < 0 or > 3) throw new RenderContractException("COLOR_VIEW_MATRIX_COLUMN");
        return graph.ViewMatrixColumn(inverse ? column : column + 4);
    }
    /// <summary>Nearest/clamp coordinates at the center of a current Depth texel. Gate offscreen projections before accepting hits.</summary>
    public static ShaderExpr<ShaderFloat2> TexelUv(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source=null)
    {ArgumentNullException.ThrowIfNull(graph);return graph.ViewTexelUv(uv,source);}
    public static ShaderExpr<ShaderFloat2> TexelSize(ShaderGraphBuilder graph,ShaderSourceSpan? source=null)
    {ArgumentNullException.ThrowIfNull(graph);return graph.ViewTexelSize(source);}
    /// <summary>Prove that device depth maps to increasing View depth at this UV throughout [0,1], without a homogeneous pole. False means no such proof.</summary>
    public static ShaderExpr<ShaderBool> DepthIsMonotonic(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source=null)
    {ArgumentNullException.ThrowIfNull(graph);return graph.ViewDepthMonotonic(uv,source);}
    /// <summary>Eye-to-surface direction for perspective, constant View Forward for orthographic. Finite zero-length rays return zero.</summary>
    public static ShaderExpr<ShaderFloat3> IncidentDirection(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> worldPosition,ShaderSourceSpan? source=null)
    {ArgumentNullException.ThrowIfNull(graph);return graph.ViewIncidentDirection(worldPosition,source);}
    internal static bool IsOperation(ShaderOperation operation)=>operation is ShaderOperation.ViewDepthBounds or ShaderOperation.ViewWorldPosition or ShaderOperation.ViewDepth
        or ShaderOperation.ViewDistance or ShaderOperation.ViewValid or ShaderOperation.ViewProjectedUv or ShaderOperation.ViewProjectedDepth
        or ShaderOperation.ViewProjectedValid or ShaderOperation.ViewProjectedViewDepth or ShaderOperation.ViewEye or ShaderOperation.ViewTexelUv or ShaderOperation.ViewIncidentDirection or ShaderOperation.ViewTexelSize or ShaderOperation.ViewDepthMonotonic or ShaderOperation.ViewMatrixColumn;
    internal static bool RequiresMatrix(ShaderProgram program)
        => program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.ViewMatrixColumn);
    public static bool RequiresProjectedViewDepth(ShaderProgram program)
    {ArgumentNullException.ThrowIfNull(program);return program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.ViewProjectedViewDepth);}
    public static bool RequiresCoordinates(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        foreach (var node in program.NodeData)
            if (IsOperation(node.Operation)) return true;
        return false;
    }
}

public sealed partial class ShaderGraphBuilder
{
    internal ShaderExpr<ShaderFloat4> ViewMatrixColumn(int selector)
    {
        var source = new ShaderSourceSpan("<RenderViewShader.MatrixColumn>");
        var column = Constant((float)selector, source);
        return Append<ShaderFloat4>(ShaderOperation.ViewMatrixColumn, ShaderSemantic.None, [column.NodeId], [], null, source);
    }
    internal ShaderExpr<ShaderBool> ViewDepthMonotonic(ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source)=>Append<ShaderBool>(ShaderOperation.ViewDepthMonotonic,ShaderSemantic.None,[Own(uv).Id],[],null,source??new("<RenderViewShader.DepthIsMonotonic>"));
    internal ShaderExpr<ShaderFloat2> ViewTexelSize(ShaderSourceSpan? source)=>Append<ShaderFloat2>(ShaderOperation.ViewTexelSize,ShaderSemantic.None,[],[],null,source??new("<RenderViewShader.TexelSize>"));
    internal ShaderViewSurface ReconstructView(ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat> depth,ShaderSourceSpan? source)
    {
        int[] args=[Own(uv).Id,Own(depth).Id];var span=source??new("<RenderViewShader.Reconstruct>");
        return new(Append<ShaderFloat3>(ShaderOperation.ViewWorldPosition,ShaderSemantic.WorldPosition,args,[],null,span),
            Append<ShaderFloat>(ShaderOperation.ViewDepth,ShaderSemantic.None,args,[],null,span),
            Append<ShaderFloat>(ShaderOperation.ViewDistance,ShaderSemantic.None,args,[],null,span),
            Append<ShaderBool>(ShaderOperation.ViewValid,ShaderSemantic.None,args,[],null,span));
    }
    internal ShaderViewProjection ProjectView(ShaderExpr<ShaderFloat3> position,ShaderSourceSpan? source)
    {
        int[] args=[Own(position).Id];var span=source??new("<RenderViewShader.Project>");
        return new(Append<ShaderFloat2>(ShaderOperation.ViewProjectedUv,ShaderSemantic.None,args,[],null,span),
            Append<ShaderFloat>(ShaderOperation.ViewProjectedDepth,ShaderSemantic.None,args,[],null,span),
            Append<ShaderBool>(ShaderOperation.ViewProjectedValid,ShaderSemantic.None,args,[],null,span));
    }
    internal ShaderViewDepthProjection ProjectViewWithDepth(ShaderExpr<ShaderFloat3> position,ShaderSourceSpan? source)
    {
        int[] args=[Own(position).Id];var span=source??new("<RenderViewShader.ProjectWithDepth>");
        return new(Append<ShaderFloat2>(ShaderOperation.ViewProjectedUv,ShaderSemantic.None,args,[],null,span),
            Append<ShaderFloat>(ShaderOperation.ViewProjectedDepth,ShaderSemantic.None,args,[],null,span),
            Append<ShaderFloat>(ShaderOperation.ViewProjectedViewDepth,ShaderSemantic.None,args,[],null,span),
            Append<ShaderBool>(ShaderOperation.ViewProjectedValid,ShaderSemantic.None,args,[],null,span));
    }
    internal ShaderExpr<ShaderFloat3> ViewEye(ShaderSourceSpan? source)=>Append<ShaderFloat3>(ShaderOperation.ViewEye,ShaderSemantic.WorldPosition,[],[],null,source??new("<RenderViewShader.Eye>"));
    internal ShaderExpr<ShaderFloat2> ViewTexelUv(ShaderExpr<ShaderFloat2> uv,ShaderSourceSpan? source)=>Append<ShaderFloat2>(ShaderOperation.ViewTexelUv,ShaderSemantic.None,[Own(uv).Id],[],null,source??new("<RenderViewShader.TexelUv>"));
    internal ShaderExpr<ShaderFloat3> ViewIncidentDirection(ShaderExpr<ShaderFloat3> position,ShaderSourceSpan? source)=>Append<ShaderFloat3>(ShaderOperation.ViewIncidentDirection,ShaderSemantic.WorldDirection,[Own(position).Id],[],null,source??new("<RenderViewShader.IncidentDirection>"));
}
