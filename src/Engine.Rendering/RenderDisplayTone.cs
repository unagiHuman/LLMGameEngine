using System.Numerics;
using Rgb = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat3>;

namespace Engine.Rendering;

public static partial class RenderToneMapping
{
    // Stephen Hill's analytical ACES RRT/ODT fit, with the brighter display exposure.
    // https://github.com/selfshadow/ltc_code/blob/master/webgl/shaders/ltc/ltc_blit.fs
    private static readonly Matrix4x4 AcesInset = Rows(
        new(.59719f, .35458f, .04823f), new(.076f, .90834f, .01566f), new(.0284f, .13383f, .83777f));
    private static readonly Matrix4x4 AcesOutset = Rows(
        new(1.60475f, -.53108f, -.07367f), new(-.10208f, 1.10813f, -.00605f), new(-.00327f, -.07276f, 1.07602f));
    private static readonly Matrix4x4 InverseAcesInset = Inverse(AcesInset);
    private static readonly Matrix4x4 InverseAcesOutset = Inverse(AcesOutset);

    /// <summary>Map unexposed linear RGB to display-linear RGB. The None operator leaves exposure unused.</summary>
    internal static Rgb MapDisplayLinear(ShaderGraphBuilder graph, Rgb color, ToneMapOperator op, float exposure)
    {
        if (op == ToneMapOperator.None) return color;
        var b = new DisplayMath(graph);
        var x = b.Scale(color, exposure);
        switch (op)
        {
            case ToneMapOperator.Linear:
                return graph.Saturate(x);
            case ToneMapOperator.Reinhard:
                x = graph.Max(x, b.V(0));
                return graph.Divide(x, graph.Add(x, b.V(1)));
            case ToneMapOperator.Cineon:
                x = graph.Max(graph.Subtract(x, b.V(.004f)), b.V(0));
                return graph.Pow(b.Rational(x, 6.2f, .5f, 0, 6.2f, 1.7f, .06f), graph.Constant(2.2f));
            case ToneMapOperator.AcesDisplayFit:
                x = b.Transform(b.Scale(x, 1 / .6f), AcesInset);
                var fit = b.Rational(x, 1, .0245786f, -.000090537f, .983729f, .432951f, .238081f);
                return graph.Saturate(b.Transform(fit, AcesOutset));
            case ToneMapOperator.AgX:
                return AgX(graph, x, new("<display-tone>", 1, 0, "AgX"), labelLinear: false);
            case ToneMapOperator.Neutral:
                return Neutral(graph, x, new("<display-tone>", 1, 0, "Neutral"));
            default:
                throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED", op.ToString());
        }
    }

    // Display values at the clipped shoulder have many possible preimages. Choose
    // a finite one, or the nearest point on the monotonic branch of the fit.
    internal static Rgb UndoDisplayLinear(ShaderGraphBuilder graph, Rgb color, ToneMapOperator op, float exposure)
    {
        if (op == ToneMapOperator.None) return color;
        var b = new DisplayMath(graph);
        var y = graph.Saturate(color);
        Rgb x = op switch
        {
            ToneMapOperator.Linear => y,
            ToneMapOperator.Reinhard => graph.Divide(y, graph.Max(graph.Subtract(b.V(1), y), b.V(.00001f))),
            ToneMapOperator.Cineon => graph.Add(b.V(.004f), b.UndoRational(
                graph.Min(graph.Pow(y, graph.Constant(1 / 2.2f)), b.V(.99999f)), 6.2f, .5f, 0, 6.2f, 1.7f, .06f)),
            ToneMapOperator.AcesDisplayFit => b.Scale(b.Transform(b.UndoRational(
                graph.Min(b.Transform(y, InverseAcesOutset), b.V(1.0165f)),
                1, .0245786f, -.000090537f, .983729f, .432951f, .238081f), InverseAcesInset), .6f),
            ToneMapOperator.AgX => b.UndoAgX(y),
            ToneMapOperator.Neutral => b.UndoNeutral(y),
            _ => throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED", op.ToString())
        };
        return b.Scale(x, 1 / exposure);
    }

    private static Matrix4x4 Rows(Vector3 r, Vector3 g, Vector3 b) => new(
        r.X, r.Y, r.Z, 0, g.X, g.Y, g.Z, 0, b.X, b.Y, b.Z, 0, 0, 0, 0, 1);

    private static Matrix4x4 Inverse(Matrix4x4 matrix)
        => Matrix4x4.Invert(matrix, out var inverse) ? inverse : throw new InvalidOperationException("Display color matrix is singular.");

    private sealed class DisplayMath(ShaderGraphBuilder graph)
    {
        internal Rgb V(float value) => graph.Constant(new Vector3(value));
        internal Rgb Scale(Rgb color, float factor) => graph.Scale(color, graph.Constant(factor));

        internal Rgb Transform(Rgb value, Matrix4x4 m) => graph.Vector3(
            graph.Dot(value, graph.Constant(new Vector3(m.M11, m.M12, m.M13))),
            graph.Dot(value, graph.Constant(new Vector3(m.M21, m.M22, m.M23))),
            graph.Dot(value, graph.Constant(new Vector3(m.M31, m.M32, m.M33))));

        internal Rgb Rational(Rgb x, float n2, float n1, float n0, float d2, float d1, float d0)
        {
            var numerator = graph.Add(graph.Multiply(x, graph.Add(Scale(x, n2), V(n1))), V(n0));
            var denominator = graph.Add(graph.Multiply(x, graph.Add(Scale(x, d2), V(d1))), V(d0));
            return graph.Divide(numerator, denominator);
        }

        internal Rgb UndoRational(Rgb y, float n2, float n1, float n0, float d2, float d1, float d0)
        {
            var a = graph.Max(graph.Subtract(V(n2), Scale(y, d2)), V(.000001f));
            var b = graph.Subtract(V(n1), Scale(y, d1));
            var c = graph.Subtract(V(n0), Scale(y, d0));
            var discriminant = graph.Max(graph.Subtract(graph.Multiply(b, b), Scale(graph.Multiply(a, c), 4)), V(0));
            return graph.Divide(graph.Subtract(graph.Sqrt(discriminant), b), Scale(a, 2));
        }

        internal Rgb UndoNeutral(Rgb y)
        {
            var r = graph.Component(y, 0);
            var g = graph.Component(y, 1);
            var b = graph.Component(y, 2);
            var peak = graph.Max(r, graph.Max(g, b));
            ShaderExpr<ShaderFloat> F(float value) => graph.Constant(value);
            var knee = F(.76f);
            var belowKnee = graph.Less(peak, knee);
            var originalPeak = graph.Add(F(.52f), graph.Divide(F(.0576f),
                graph.Max(graph.Subtract(F(1f), peak), F(.00001f))));
            var saturation = graph.Add(F(1f), graph.Multiply(F(.15f), graph.Subtract(originalPeak, peak)));
            var gray = graph.Scale(V(1), peak);
            var adjusted = graph.Scale(graph.Add(gray, graph.Scale(graph.Subtract(y, gray), saturation)),
                graph.Divide(originalPeak, graph.Max(peak, knee)));
            adjusted = graph.Select(belowKnee, y, adjusted);
            var minimum = graph.Min(graph.Component(adjusted, 0), graph.Min(graph.Component(adjusted, 1), graph.Component(adjusted, 2)));
            var restored = graph.Sqrt(graph.Multiply(graph.Max(minimum, F(0)), F(.16f)));
            var offset = graph.Select(graph.Less(minimum, F(.04f)), graph.Subtract(restored, minimum), F(.04f));
            return graph.Add(adjusted, graph.Scale(V(1), offset));
        }

        internal Rgb UndoAgX(Rgb y)
        {
            var srgbTo2020 = Rows(new(.6274f, .3293f, .0433f), new(.0691f, .9195f, .0113f), new(.0164f, .0880f, .8956f));
            var inset = Rows(new(.8566271533f, .09512124054f, .04825160615f),
                new(.1373189729f, .7612419906f, .1014390365f), new(.1118982130f, .07679941860f, .8113023684f));
            var outset = Rows(new(1.127100582f, -.1106066431f, -.01649393872f),
                new(-.1413297635f, 1.157823702f, -.01649393872f), new(-.1413297635f, -.1106066431f, 1.251936407f));
            var toSrgb = Rows(new(1.6605f, -.5876f, -.0728f), new(-.1246f, 1.1329f, -.0083f), new(-.0182f, -.1006f, 1.1187f));
            var rec = graph.Pow(graph.Max(Transform(y, Inverse(toSrgb)), V(0)), graph.Constant(1 / 2.2f));
            var contrast = Transform(rec, Inverse(outset));
            var low = V(0);
            var high = V(1);
            var source = new ShaderSourceSpan("<display-tone>", 1, 0, "AgX inverse");
            for (int i = 0; i < 12; i++)
            {
                var mid = Scale(graph.Add(low, high), .5f);
                var below = graph.Subtract(AgXContrast(graph, mid, source), contrast);
                var moveLow = graph.Vector3(ChooseSide(0, low, mid), ChooseSide(1, low, mid), ChooseSide(2, low, mid));
                high = graph.Vector3(ChooseSide(0, mid, high), ChooseSide(1, mid, high), ChooseSide(2, mid, high));
                low = moveLow;

                ShaderExpr<ShaderFloat> ChooseSide(int lane, Rgb above, Rgb under) => graph.Select(
                    graph.Less(graph.Component(below, lane), graph.Constant(0f)),
                    graph.Component(under, lane), graph.Component(above, lane));
            }
            var x = Scale(graph.Add(low, high), .5f);
            var logarithm = graph.Add(Scale(x, (4.026069f + 12.47393f) * MathF.Log(2)), V(-12.47393f * MathF.Log(2)));
            return Transform(Transform(graph.Exp(logarithm), Inverse(inset)), Inverse(srgbTo2020));
        }
    }
}
