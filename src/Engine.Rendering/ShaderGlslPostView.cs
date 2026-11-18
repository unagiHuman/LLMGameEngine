namespace Engine.Rendering;

internal static class ShaderGlslPostView
{
    internal const int Schema = 48;
    internal const string DepthResource = "glslOpaqueViewDepth";
    internal const string PassDiagnostic = "SHADER_GLSL_PASS_SCENE_INPUT";
    internal const string PassMessage = "GLSL passes run before raster. Sample a numerical target or data texture; sample scene color and depth after raster.";

    internal static bool IsPassSceneName(string name) => name is MaterialSceneSampling.Color or MaterialSceneSampling.Depth
        or "iChannel0" or "vViewDepth" or "vWorldPosition" or "vSurfaceValid" or "cameraPosition";

    internal static bool ReadsOpaqueDepth(ShaderProgram program) => program.UsesGlslPostView &&
        program.Resources.Any(resource => resource is { Name: DepthResource, Kind: "depth2D" });

    internal static ShaderExpr<ShaderFloat4> Sample(ShaderGraphBuilder graph, ShaderSampled2D resource,
        ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat> lod, ShaderSourceSpan source)
    {
        if (graph.Node(lod.NodeId) is not { Operation: ShaderOperation.Constant, Values: [0f] })
            throw ShaderErrors.Fail("MATERIAL_SCENE_READ_LOD", "The operation does not match its explicit operands and result.", source: source);

        var center = RenderViewShader.TexelUv(graph, uv, source);
        var deviceDepth = graph.SampleDepth(resource, center, source);
        var surface = RenderViewShader.Reconstruct(graph, center, deviceDepth, source);
        var zero = graph.Constant(0f, source);
        var one = graph.Constant(1f, source);
        var viewDepth = graph.Select(surface.Valid, graph.Max(surface.ViewDepth, zero, source), surface.ViewDepth, source);
        var depth = graph.Select(graph.Equal(deviceDepth, one, source),
            graph.Constant(MaterialSceneSampling.BackgroundViewDepth, source), viewDepth, source);
        return graph.Vector4(depth, zero, zero, one, source);
    }
}
