using System.Numerics;

namespace Engine.Rendering;

/// <summary>Display tonemap operator. Reinhard is the existing default; ACES is an explicit approximation.</summary>
public enum ToneMapOperator { Reinhard = 0, AcesFilmic = 1 }

/// <summary>Reusable typed Color shader for ACES filmic tonemap from linear HDR to encoded sRGB.</summary>
public static class RenderToneMapping
{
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
            _ => throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED")
        };
}
