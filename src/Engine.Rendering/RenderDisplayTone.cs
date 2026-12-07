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
    // Use the existing CoreCLR coefficients as float32 constants. Matrix4x4.Invert can
    // round differently across runtimes, but Cook and product must regenerate identical Slang.
    private static readonly Matrix4x4 InverseAcesInset = Rows(
        new(1.7647407f, -.67577755f, -.088963285f), new(-.14702782f, 1.1602514f, -.013223657f), new(-.036336828f, -.16243643f, 1.198773f));
    private static readonly Matrix4x4 InverseAcesOutset = Rows(
        new(.64303815f, .31118676f, .045775454f), new(.059268687f, .9314364f, .009294915f), new(.0059619006f, .063929014f, .9301183f));
    private static readonly Matrix4x4 InverseAgXToSrgb = Rows(
        new(.62740934f, .3292602f, .043271888f), new(.069124825f, .91954845f, .011320766f), new(.016423356f, .08804783f, .8956166f));
    private static readonly Matrix4x4 InverseAgXOutset = Rows(
        new(.89979696f, .08719961f, .013003426f), new(.11142099f, .8755756f, .013003426f), new(.11142099f, .08719961f, .8013794f));
    private static readonly Matrix4x4 InverseAgXInset = Rows(
        new(1.197441f, -.14426151f, -.05317956f), new(-.19647461f, 1.3540951f, -.1576205f), new(-.14655742f, -.10828405f, 1.2548414f));
    private static readonly Matrix4x4 InverseAgXSrgbTo2020 = Rows(
        new(1.6605122f, -.5877046f, -.07286636f), new(-.12456346f, 1.132949f, -.008272362f), new(-.018167503f, -.10055958f, 1.118717f));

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
            var rec = graph.Pow(graph.Max(Transform(y, InverseAgXToSrgb), V(0)), graph.Constant(1 / 2.2f));
            var contrast = Transform(rec, InverseAgXOutset);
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
            const float ln2 = .6931472f;
            var logarithm = graph.Add(Scale(x, (4.026069f + 12.47393f) * ln2), V(-12.47393f * ln2));
            return Transform(Transform(graph.Exp(logarithm), InverseAgXInset), InverseAgXSrgbTo2020);
        }
    }
}
