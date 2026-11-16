using System.Numerics;

namespace Engine.Rendering;

/// <summary>Display tonemap operator. Reinhard is the existing default; ACES is an explicit approximation.</summary>
public enum ToneMapOperator { Reinhard = 0, AcesFilmic = 1, None = 2 }

/// <summary>Reusable typed Color shader for ACES filmic tonemap from linear HDR to encoded sRGB.</summary>
public static class RenderToneMapping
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
        var x = b.Max(b.Scale(color, b.Constant(exposure, s), s), b.Constant(Vector3.Zero, source: s), s);
        ShaderExpr<ShaderFloat3> mapped;
        if (toneOperator == ToneMapOperator.Reinhard)
            mapped = b.Divide(x, b.Add(b.Constant(Vector3.One, source: s), x, s), s);
        else if (toneOperator == ToneMapOperator.None)
            mapped = b.Saturate(x, s);
        else
        {
            var numerator = b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.51f, s), s), b.Constant(new Vector3(.03f), source: s), s), s);
            var denominator = b.Add(b.Multiply(x, b.Add(b.Scale(x, b.Constant(2.43f, s), s), b.Constant(new Vector3(.59f), source: s), s), s), b.Constant(new Vector3(.14f), source: s), s);
            mapped = b.Saturate(b.Divide(numerator, denominator, s), s);
        }
        return b.Build(toneOperator switch { ToneMapOperator.Reinhard => "targetReinhardV1", ToneMapOperator.AcesFilmic => "targetAcesFilmicV1", _ => "targetNoneV1" },
            b.Compose(b.Saturate(b.LinearToSrgb(mapped, s), s), b.Constant(1f, s), s));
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
            ToneMapOperator.None => Shader(id, input, RenderToneMapping.WithExposure(ToneMapOperator.None, 1f)),
            _ => throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED")
        };
}
