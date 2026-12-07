using System.Numerics;

namespace Engine.Rendering;

/// <summary>Display tonemap operator. Reinhard is the existing default; ACES is an explicit approximation.</summary>
public enum ToneMapOperator { Reinhard = 0, AcesFilmic = 1, None = 2, AgX = 3, Neutral = 4, Linear = 5, Cineon = 6, AcesDisplayFit = 7 }

/// <summary>Reusable typed Color shader for ACES filmic tonemap from linear HDR to encoded sRGB.</summary>
public static partial class RenderToneMapping
{
    /// <summary>Build an explicitly exposed profile tone shader. Exposure is finite and in [0.01,16].
    /// This replaces, rather than multiplies, the legacy tone pass exposure/contrast/saturation settings.</summary>
    public static ShaderProgram WithExposure(ToneMapOperator toneOperator, float exposure)
    {
        if (!Enum.IsDefined(toneOperator)) throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED");
        if (!float.IsFinite(exposure) || exposure is < .01f or > 16f) throw new RenderContractException("TONEMAP_EXPOSURE_RANGE");
        var b = new ShaderGraphBuilder();
        var s = new ShaderSourceSpan("<standard-profile-tonemap-v1>", 1, 0, "WithExposure");
        var color = b.Rgb(b.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor, s), s);
        if (toneOperator is ToneMapOperator.Linear or ToneMapOperator.Cineon or ToneMapOperator.AcesDisplayFit)
        {
            var display = MapDisplayLinear(b, color, toneOperator, exposure);
            return b.Build(toneOperator switch
            {
                ToneMapOperator.Linear => "targetLinearV1",
                ToneMapOperator.Cineon => "targetCineonV1",
                _ => "targetAcesDisplayFitV1"
            }, b.Compose(b.Saturate(b.LinearToSrgb(display), s), b.Constant(1f, s), s));
        }
        var exposed = b.Scale(color, b.Constant(exposure, s), s);
        var x = toneOperator is ToneMapOperator.AgX or ToneMapOperator.Neutral
            ? exposed : b.Max(exposed, b.Constant(Vector3.Zero, source: s), s);
        ShaderExpr<ShaderFloat3> mapped;
        if (toneOperator == ToneMapOperator.Reinhard)
            mapped = b.Divide(x, b.Add(b.Constant(Vector3.One, source: s), x, s), s);
        else if (toneOperator == ToneMapOperator.None)
            mapped = b.Saturate(x, s);
        else if (toneOperator == ToneMapOperator.AgX)
            mapped = AgX(b, x, s);
        else if (toneOperator == ToneMapOperator.Neutral)
            mapped = Neutral(b, x, s);
        else
        {
            var numerator = b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.51f, s), s), b.Constant(new Vector3(.03f), source: s), s), s);
            var denominator = b.Add(b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.43f, s), s), b.Constant(new Vector3(.59f), source: s), s), s), b.Constant(new Vector3(.14f), source: s), s);
            mapped = b.Saturate(b.Divide(numerator, denominator, s), s);
        }
        return b.Build(toneOperator switch { ToneMapOperator.Reinhard => "targetReinhardV1", ToneMapOperator.AcesFilmic => "targetAcesFilmicV1", ToneMapOperator.AgX => "targetAgxV1", ToneMapOperator.Neutral => "targetNeutralV1", _ => "targetNoneV1" },
            b.Compose(b.Saturate(b.LinearToSrgb(mapped, s), s), b.Constant(1f, s), s));
    }

    private static ShaderExpr<ShaderFloat3> AgX(ShaderGraphBuilder b, ShaderExpr<ShaderFloat3> color, ShaderSourceSpan source, bool labelLinear = true)
    {
        ShaderExpr<ShaderFloat3> Matrix(ShaderExpr<ShaderFloat3> value, Vector3 row0, Vector3 row1, Vector3 row2)
            => b.Vector3(b.Dot(value, b.Constant(row0, source: source), source),
                b.Dot(value, b.Constant(row1, source: source), source),
                b.Dot(value, b.Constant(row2, source: source), source));
        ShaderExpr<ShaderFloat3> V(float value) => b.Constant(new Vector3(value), source: source);
        ShaderExpr<ShaderFloat3> Scale(ShaderExpr<ShaderFloat3> value, float factor)
            => b.Scale(value, b.Constant(factor, source), source);

        // Three.js r187 uses Rec.2020 primaries and the Filament inset and outset.
        var rec2020 = Matrix(color, new(.6274f, .3293f, .0433f), new(.0691f, .9195f, .0113f), new(.0164f, .0880f, .8956f));
        var inset = Matrix(rec2020, new(.8566271533f, .09512124054f, .04825160615f),
            new(.1373189729f, .7612419906f, .1014390365f), new(.1118982130f, .07679941860f, .8113023684f));
        const float minEv = -12.47393f, maxEv = 4.026069f;
        var log2 = Scale(b.Log(b.Max(inset, V(1e-10f), source), source), 1f / MathF.Log(2f));
        var x = b.Saturate(Scale(b.Subtract(log2, V(minEv), source), 1f / (maxEv - minEv)), source);
        var contrast = AgXContrast(b, x, source);
        var outset = Matrix(contrast, new(1.127100582f, -.1106066431f, -.01649393872f),
            new(-.1413297635f, 1.157823702f, -.01649393872f), new(-.1413297635f, -.1106066431f, 1.251936407f));
        var linear = b.Pow(b.Max(outset, V(0f), source), b.Constant(2.2f, source), source);
        var srgb = Matrix(linear, new(1.6605f, -.5876f, -.0728f), new(-.1246f, 1.1329f, -.0083f), new(-.0182f, -.1006f, 1.1187f));
        return b.Saturate(labelLinear ? b.Add(srgb, b.Constant(Vector3.Zero, ShaderSemantic.LinearColor, source), source) : srgb, source);
    }

    private static ShaderExpr<ShaderFloat3> AgXContrast(ShaderGraphBuilder b, ShaderExpr<ShaderFloat3> x, ShaderSourceSpan source)
    {
        ShaderExpr<ShaderFloat3> Scale(ShaderExpr<ShaderFloat3> value, float factor)
            => b.Scale(value, b.Constant(factor, source), source);
        var x2 = b.Multiply(x, x, source);
        var x4 = b.Multiply(x2, x2, source);
        var contrast = b.Subtract(Scale(b.Multiply(x4, x2, source), 15.5f), Scale(b.Multiply(x4, x, source), 40.14f), source);
        contrast = b.Add(contrast, Scale(x4, 31.96f), source);
        contrast = b.Subtract(contrast, Scale(b.Multiply(x2, x, source), 6.868f), source);
        contrast = b.Add(contrast, Scale(x2, .4298f), source);
        return b.Subtract(b.Add(contrast, Scale(x, .1191f), source), b.Constant(new Vector3(.00232f), source: source), source);
    }

    private static ShaderExpr<ShaderFloat3> Neutral(ShaderGraphBuilder b, ShaderExpr<ShaderFloat3> color, ShaderSourceSpan source)
    {
        ShaderExpr<ShaderFloat> F(float value) => b.Constant(value, source);
        var r = b.Dot(color, b.Constant(Vector3.UnitX, source: source), source);
        var g = b.Dot(color, b.Constant(Vector3.UnitY, source: source), source);
        var blue = b.Dot(color, b.Constant(Vector3.UnitZ, source: source), source);
        var minimum = b.Min(r, b.Min(g, blue, source), source);
        var offset = b.Select(b.Less(minimum, F(.08f), source),
            b.Subtract(minimum, b.Multiply(F(6.25f), b.Multiply(minimum, minimum, source), source), source), F(.04f), source);
        var adjusted = b.Subtract(color, b.Scale(b.Constant(Vector3.One, source: source), offset, source), source);
        var peak = b.Subtract(b.Max(r, b.Max(g, blue, source), source), offset, source);
        const float start = .76f, distance = 1f - start;
        // Keep both branches finite for the shader's per-node validation.
        var compressedPeak = b.Max(peak, F(start), source);
        var newPeak = b.Subtract(F(1f), b.Divide(F(distance * distance),
            b.Subtract(b.Add(compressedPeak, F(distance), source), F(start), source), source), source);
        var compressed = b.Scale(adjusted, b.Divide(newPeak, compressedPeak, source), source);
        var saturationDenominator = b.Add(F(1f),
            b.Multiply(F(.15f), b.Subtract(compressedPeak, newPeak, source), source), source);
        var desaturate = b.Subtract(F(1f), b.Divide(F(1f), saturationDenominator, source), source);
        var gray = b.Scale(b.Constant(Vector3.One, source: source), newPeak, source);
        return b.Select(b.Less(peak, F(start), source), adjusted, b.Lerp(compressed, gray, desaturate, source), source);
    }
    /// <summary>
    /// Narkowicz's pre-exposed ACES filmic fit, applied per channel after clamping negative input.
    /// The input is already exposed; this graph does not use the legacy exposure, contrast or saturation settings.
    /// See https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/ .
    /// </summary>
    public static ShaderProgram AcesFilmic()
    {
        var b = new ShaderGraphBuilder();
        var color = b.Rgb(b.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor));
        var x = b.Max(color, b.Constant(Vector3.Zero));
        var numerator = b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.51f)), b.Constant(new Vector3(.03f))));
        var denominator = b.Add(b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.43f)), b.Constant(new Vector3(.59f)))), b.Constant(new Vector3(.14f)));
        var mapped = b.Saturate(b.Divide(numerator, denominator));
        return b.Build("acesFilmicToneMap", b.Compose(b.LinearToSrgb(mapped), b.Constant(1f)));
    }
}

public sealed partial class RenderAuthoringBuilder
{
    /// <summary>Choose Reinhard (legacy settings) or ACES filmic tonemap (input already exposed). Rejects unknown operators.</summary>
    public RenderAuthoringColor ToneMap(string id, RenderAuthoringColor input, ToneMapOperator toneOperator)
        => toneOperator switch
        {
            ToneMapOperator.Reinhard => ToneMap(id, input),
            ToneMapOperator.AcesFilmic => Shader(id, input, RenderToneMapping.AcesFilmic()),
            ToneMapOperator.None or ToneMapOperator.AgX or ToneMapOperator.Neutral or ToneMapOperator.Linear or
                ToneMapOperator.Cineon or ToneMapOperator.AcesDisplayFit => Shader(id, input, RenderToneMapping.WithExposure(toneOperator, 1f)),
            _ => throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED")
        };
}
