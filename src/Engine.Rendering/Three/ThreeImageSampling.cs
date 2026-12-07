using System.Numerics;
using THREE = Engine.Three.THREE;
using Uv = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat2>;
using Scalar = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat>;
using Rgba = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat4>;

namespace Engine.Rendering;

internal sealed class ThreeImageSampling(ShaderGraphBuilder graph, ShaderSampled2D resource, THREE.ThreeImageLayout image, ShaderSourceSpan source)
{
    internal Uv Transform(Uv uv, bool gradient = false)
    {
        if (image.Rotation == 0 && image.Repeat == Vector2.One)
            return gradient || image.Offset == Vector2.Zero ? uv : graph.Add(uv, graph.Constant(image.Offset, source), source);
        var (sin, cos) = MathF.SinCos(image.Rotation);
        if (!gradient) uv = graph.Subtract(uv, graph.Constant(image.Center, source), source);
        var x = graph.Multiply(graph.Constant(image.Repeat.X, source),
            graph.Add(graph.Multiply(graph.Component(uv, 0), graph.Constant(cos, source), source),
                graph.Multiply(graph.Component(uv, 1), graph.Constant(sin, source), source), source), source);
        var y = graph.Multiply(graph.Constant(image.Repeat.Y, source),
            graph.Add(graph.Multiply(graph.Component(uv, 0), graph.Constant(-sin, source), source),
                graph.Multiply(graph.Component(uv, 1), graph.Constant(cos, source), source), source), source);
        var result = graph.Vector2(x, y, source);
        return gradient ? result : graph.Add(result, graph.Constant(image.Center + image.Offset, source), source);
    }

    internal Rgba SampleWithGradients(Uv uv, Uv dx, Uv dy)
    {
        var size = graph.BufferExtent(resource, source);
        dx = Transform(dx, gradient: true);
        dy = Transform(dy, gradient: true);
        var x = SquaredLength(graph.Multiply(dx, size, source));
        var y = SquaredLength(graph.Multiply(dy, size, source));
        var major = graph.Max(x, y, source);
        if (image.Anisotropy == 1) return Sample(uv, FromFootprint(major));

        // A bounded box filter along the longest screen derivative. The minor
        // footprint chooses the mip, limited by the author's maximum anisotropy.
        var minor = graph.Min(x, y, source);
        float spacing = 1f / image.Anisotropy;
        var footprint = graph.Max(minor, graph.Multiply(major, F(spacing * spacing), source), source);
        var step = graph.Select(graph.Less(x, y, source), dy, dx, source);
        var span = graph.Subtract(F(1), graph.Sqrt(graph.Divide(graph.Max(footprint, F(1), source),
            graph.Max(major, F(1), source), source), source), source);
        step = graph.Scale(step, span, source);
        var lod = FromFootprint(footprint);
        Rgba sum = graph.Constant(Vector4.Zero, source: source);
        for (int tap = 0; tap < image.Anisotropy; tap++)
        {
            var position = graph.Add(uv, graph.Scale(step, F((tap + .5f) * spacing - .5f), source), source);
            sum = graph.Add(sum, Sample(position, lod), source);
        }
        return graph.Scale(sum, F(spacing), source);
    }

    private Scalar SquaredLength(Uv vector)
    {
        var square = graph.Multiply(vector, vector, source);
        return graph.Add(graph.Component(square, 0), graph.Component(square, 1), source);
    }

    private Scalar FromFootprint(Scalar lengthSquared) =>
        graph.Scale(graph.Log(graph.Max(lengthSquared, F(1), source), source), F(.5f / MathF.Log(2f)), source);

    internal Rgba Sample(Uv uv, Scalar lod)
    {
        if (image.UsesFieldSampler) return graph.Sample(resource, uv, image.Sampler.Mip ? lod : F(0), source);
        var min = image.Sampler.Min;
        bool minLinear = min is THREE.LinearFilter or THREE.LinearMipmapNearestFilter or THREE.LinearMipmapLinearFilter;
        bool magLinear = image.Sampler.Mag == THREE.LinearFilter;
        var baseLevel = F(0);
        var magnified = SampleLevel(uv, baseLevel, magLinear);
        Rgba minified;
        if (!image.Sampler.Mip || min is THREE.NearestFilter or THREE.LinearFilter)
            minified = minLinear == magLinear ? magnified : SampleLevel(uv, baseLevel, minLinear);
        else if (min is THREE.NearestMipmapNearestFilter or THREE.LinearMipmapNearestFilter)
            minified = SampleLevel(uv, graph.Floor(graph.Add(lod, F(.5f), source), source), minLinear);
        else
        {
            var floor = graph.Floor(lod, source);
            minified = graph.Lerp(SampleLevel(uv, floor, minLinear), SampleLevel(uv, graph.Add(floor, F(1), source), minLinear),
                graph.Frac(lod, source), source);
        }
        return graph.Select(graph.Less(baseLevel, lod, source), minified, magnified, source);
    }

    private Rgba SampleLevel(Uv uv, Scalar level, bool linear)
    {
        var size = image.Sampler.Mip ? graph.BufferExtent(resource, level, source) : graph.BufferExtent(resource, source);
        var pixel = graph.Multiply(uv, size, source);
        var w = graph.Component(size, 0);
        var h = graph.Component(size, 1);
        if (linear) pixel = graph.Subtract(pixel, graph.Constant(new Vector2(.5f), source), source);
        var low = graph.Floor(pixel, source);
        var x = graph.Component(low, 0);
        var y = graph.Component(low, 1);
        var x0 = Wrap(x, w, image.Sampler.S);
        var y0 = Wrap(y, h, image.Sampler.T);
        var first = Fetch(x0, y0);
        if (!linear) return first;
        var x1 = Wrap(graph.Add(x, F(1), source), w, image.Sampler.S);
        var y1 = Wrap(graph.Add(y, F(1), source), h, image.Sampler.T);
        var fx = graph.Frac(graph.Component(pixel, 0), source);
        var fy = graph.Frac(graph.Component(pixel, 1), source);
        return graph.Lerp(graph.Lerp(first, Fetch(x1, y0), fx, source), graph.Lerp(Fetch(x0, y1), Fetch(x1, y1), fx, source), fy, source);

        Rgba Fetch(Scalar ix, Scalar iy) => image.Sampler.Mip
            ? graph.LoadBufferTexel(resource, graph.Vector2(ix, iy, source), level, source)
            : graph.LoadBufferTexel(resource, graph.Vector2(ix, iy, source), source);
    }

    private Scalar Wrap(Scalar index, Scalar size, THREE.Wrapping wrapping)
    {
        var last = graph.Subtract(size, F(1), source);
        if (wrapping == THREE.ClampToEdgeWrapping) return graph.Clamp(index, F(0), last, source);
        var period = wrapping == THREE.RepeatWrapping ? size : graph.Multiply(size, F(2), source);
        var phase = graph.Subtract(index, graph.Multiply(period, graph.Floor(graph.Divide(index, period, source), source), source), source);
        return wrapping == THREE.RepeatWrapping ? phase : graph.Min(phase, graph.Subtract(graph.Add(size, last, source), phase, source), source);
    }

    private Scalar F(float value) => graph.Constant(value, source);
}
