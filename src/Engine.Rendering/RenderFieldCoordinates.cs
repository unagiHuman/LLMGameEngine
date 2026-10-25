using System.Numerics;

namespace Engine.Rendering;

/// <summary>Ordinary typed C# construction shared by Compute and Fragment. No Native,
/// Resource, Pass, hidden cache or History is created by coordinate conversion.</summary>
public static class RenderFieldCoordinates
{
    public static ShaderExpr<ShaderFloat2> WorldToSample(ShaderGraphBuilder g, RenderFieldDomain2D domain, ShaderExpr<ShaderFloat2> point)
    {
        ArgumentNullException.ThrowIfNull(g); ArgumentNullException.ThrowIfNull(domain); Own(g, point);
        return g.Vector2(Map(g, domain.X, g.Component(point, 0), false), Map(g, domain.Y, g.Component(point, 1), false));
    }
    public static ShaderExpr<ShaderFloat2> SampleToWorld(ShaderGraphBuilder g, RenderFieldDomain2D domain, ShaderExpr<ShaderFloat2> sample)
    {
        ArgumentNullException.ThrowIfNull(g); ArgumentNullException.ThrowIfNull(domain); Own(g, sample);
        return g.Vector2(Map(g, domain.X, g.Component(sample, 0), true), Map(g, domain.Y, g.Component(sample, 1), true));
    }
    public static ShaderExpr<ShaderFloat2> WorldToUv(ShaderGraphBuilder g, RenderFieldLayout layout, RenderFieldSlot slot, ShaderExpr<ShaderFloat2> point)
    {
        ArgumentNullException.ThrowIfNull(layout);
        int index = layout.SlotIndex(slot);
        var sample = WorldToSample(g, layout.Domain, point);
        var x = g.Divide(g.Add(g.Component(sample, 0), g.Constant(.5f)), g.Constant((float)layout.Width));
        var y = g.Min(g.Max(g.Component(sample, 1), g.Constant(layout.SliceBorderInsetTexels)),
            g.Constant(layout.SliceHeight - 1 - layout.SliceBorderInsetTexels));
        y = g.Divide(g.Add(y, g.Constant(.5f + index * layout.SliceHeight)), g.Constant((float)layout.Height));
        return g.Vector2(x, y);
    }
    /// <summary>Decode the row-major invocation's sample point. UV is clamped and
    /// floored to a pixel; different slots return the same world sample position.</summary>
    public static ShaderExpr<ShaderFloat2> WorldFromAtlasUv(ShaderGraphBuilder g, RenderFieldLayout layout, ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(layout); Own(g, uv);
        var x = g.Min(g.Floor(g.Multiply(g.Saturate(g.Component(uv, 0)), g.Constant((float)layout.Width))), g.Constant((float)(layout.Width - 1)));
        var y = g.Min(g.Floor(g.Multiply(g.Saturate(g.Component(uv, 1)), g.Constant((float)layout.Height))), g.Constant((float)(layout.Height - 1)));
        var slice = g.Floor(g.Divide(y, g.Constant((float)layout.SliceHeight)));
        y = g.Subtract(y, g.Multiply(slice, g.Constant((float)layout.SliceHeight)));
        return SampleToWorld(g, layout.Domain, g.Vector2(x, y));
    }
    private static ShaderExpr<ShaderFloat> Map(ShaderGraphBuilder g, RenderFieldAxis axis, ShaderExpr<ShaderFloat> coordinate, bool inverse)
    {
        var knots = axis.Knots;
        ShaderExpr<ShaderFloat> Segment(int i)
        {
            var a = knots[i]; var b = knots[i + 1];
            float low = inverse ? a.SampleIndex : a.Position, high = inverse ? b.SampleIndex : b.Position;
            float resultLow = inverse ? a.Position : a.SampleIndex, resultHigh = inverse ? b.Position : b.SampleIndex;
            // Every eagerly emitted branch is bounded on its own interval. A
            // far coordinate cannot overflow an unselected steep segment.
            var local = g.Min(g.Max(coordinate, g.Constant(low)), g.Constant(high));
            return g.Add(g.Multiply(g.Subtract(local, g.Constant(low)), g.Constant((resultHigh - resultLow) / (high - low))), g.Constant(resultLow));
        }
        var value = Segment(knots.Length - 2);
        for (int i = knots.Length - 3; i >= 0; i--)
            value = g.Select(g.Less(coordinate, g.Constant(inverse ? knots[i + 1].SampleIndex : knots[i + 1].Position)), Segment(i), value);
        return value;
    }
    private static void Own(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> value)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (!ReferenceEquals(value.Builder, g) || value.Semantic != ShaderSemantic.None)
            throw new RenderContractException("FIELD_COORDINATE_OWNER_OR_SEMANTIC");
    }
}
