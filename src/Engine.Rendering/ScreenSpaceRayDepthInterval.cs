using System.Numerics;
namespace Engine.Rendering;
public static class ScreenSpaceRayDepthInterval
{
    /// <summary>Compare a precomputed conservative View-depth range; retain the preceding depth to protect the first bracket.</summary>
    public static ShaderExpr<ShaderBool> CanSkipView(ShaderGraphBuilder g,ShaderExpr<ShaderFloat> low,ShaderExpr<ShaderFloat> high,
        ShaderViewDepthProjection first,ShaderViewDepthProjection last,ShaderExpr<ShaderFloat> thickness,ShaderViewDepthProjection previous)
    {
        var rayLow=g.Min(first.ViewDepth,last.ViewDepth);var rayHigh=g.Max(first.ViewDepth,last.ViewDepth);
        var magnitude=g.Max(g.Abs(rayLow),g.Max(g.Abs(rayHigh),g.Max(g.Abs(previous.ViewDepth),g.Max(g.Abs(low),g.Max(g.Abs(high),g.Abs(thickness))))));
        return g.When(g.Less(magnitude,g.Constant(1e30f)),g.Constant(false),()=>
        {
            var error=g.Max(g.Constant(.001f),g.Scale(magnitude,g.Constant(.0001f)));
            return g.Or(g.Less(g.Add(rayHigh,error),low),g.And(previous.Valid,g.Less(g.Add(high,g.Add(thickness,error)),g.Min(previous.ViewDepth,rayLow))));
        });
    }
    public static ShaderExpr<ShaderBool> CanSkip(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat> scale,ShaderDepthRange range,ShaderViewDepthProjection first,ShaderViewDepthProjection last,ShaderExpr<ShaderFloat> thickness,ShaderViewDepthProjection? previous=null)
    {
        var size=RenderViewShader.TexelSize(g);var extent=g.Floor(g.Add(g.Divide(g.Constant(Vector2.One),size),g.Constant(new Vector2(.5f))));var s=g.Vector2(scale,scale);
        var cell=g.Multiply(g.Floor(g.Divide(g.Multiply(uv,extent),s)),s);
        var lo=g.Multiply(g.Add(cell,g.Constant(new Vector2(.5f))),size);var hi=g.Multiply(g.Subtract(g.Min(g.Add(cell,s),extent),g.Constant(new Vector2(.5f))),size);
        var bounds=RenderViewShader.DepthBounds(g,lo,hi,range.Minimum,range.Maximum);var low=g.Component(bounds,0);var high=g.Component(bounds,1);
        var rayLow=g.Min(first.ViewDepth,last.ViewDepth);var rayHigh=g.Max(first.ViewDepth,last.ViewDepth);
        var error=g.Max(g.Constant(.001f),g.Scale(g.Max(g.Abs(rayLow),g.Max(g.Abs(rayHigh),g.Max(g.Abs(low),g.Abs(high)))),g.Constant(.0001f)));
        var p=previous??first;var behindLow=g.Min(p.ViewDepth,rayLow);
        var front=g.Less(g.Add(rayHigh,error),low);var back=g.And(p.Valid,g.And(g.Less(g.Constant(.5f),g.Component(bounds,3)),g.Less(g.Add(high,g.Add(thickness,error)),behindLow)));
        return g.And(g.Less(g.Constant(.5f),g.Component(bounds,2)),g.Or(front,back));
    }
}
