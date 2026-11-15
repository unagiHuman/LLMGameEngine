using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit, neutral GLSL input bundles. Values and resources must belong to the supplied graph.</summary>
public static class GlslInputs
{
    /// <summary>Bind surface UV, world normal and caller-supplied time. A data or linear-color texture can be bound explicitly.</summary>
    public static ShaderGlslCompiler Material(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> time,ShaderSampled2D? colorMap=null)
    {
        ArgumentNullException.ThrowIfNull(graph);var compiler=new ShaderGlslCompiler(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);compiler.Bind("vUv",uv);compiler.Bind("uv",uv);
        compiler.Bind("vNormal",graph.ReuseInput<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal));
        compiler.Bind("time",time);compiler.Bind("iTime",time);if(colorMap is not null)compiler.BindResource("colorMap",colorMap);return compiler;
    }
    /// <summary>Bind a caller-supplied clock and output extent. UV is the current output pixel center;
    /// fragCoord uses a lower-left origin, while the existing output UV uses upper-left row order.</summary>
    public static ShaderGlslCompiler Post(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat> time,
        ShaderExpr<ShaderFloat2> resolution,ShaderSampled2D? sceneColor=null)
    {
        ArgumentNullException.ThrowIfNull(graph);var compiler=new ShaderGlslCompiler(graph);
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var x=graph.Component(uv,0);var y=graph.Component(uv,1);var width=graph.Component(resolution,0);var height=graph.Component(resolution,1);
        var fragCoord=graph.Vector2(graph.Multiply(x,width),graph.Multiply(graph.Subtract(graph.Constant(1f),y),height));
        compiler.Bind("fragCoord",fragCoord);compiler.Bind("vUv",uv);compiler.Bind("uv",uv);compiler.Bind("resolution",resolution);
        compiler.Bind("iResolution",graph.Vector3(width,height,graph.Constant(1f)));
        compiler.Bind("time",time);compiler.Bind("iTime",time);
        if(sceneColor is not null)compiler.BindResource("iChannel0",sceneColor);return compiler;
    }
}

/// <summary>Connect a numerical GLSL RGBA result to existing opaque Material and linear Color outputs.</summary>
public static class GlslOutputs
{
    /// <summary>Base RGB is zero and Emission is the result RGB. Existing opaque Surface validation rejects alpha other than one.</summary>
    public static ShaderMaterialSurface Material(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var zero=graph.Constant(0f);var alpha=graph.Component(rgba,3);
        var baseColor=graph.Add(graph.Vector4(zero,zero,zero,alpha),graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor));
        var emission=graph.Add(graph.Rgb(rgba),graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
        var normal=graph.ReuseInput<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        return new(baseColor,zero,graph.Constant(1f),emission,normal);
    }
    /// <summary>Declare numerical GLSL output as linear color at the explicit Color-pass boundary.</summary>
    public static ShaderExpr<ShaderFloat4> Color(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> rgba)
    {ArgumentNullException.ThrowIfNull(graph);return graph.Add(rgba,graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor));}
}
