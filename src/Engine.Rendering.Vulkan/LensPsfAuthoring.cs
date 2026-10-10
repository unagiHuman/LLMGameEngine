using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum LensPsfQuality { Low, Balanced, High }
public readonly record struct LensPsfTap(Vector2 OffsetPixels, Vector3 Weight);

/// <summary>Bounded numerical polygon pupil. Pixel frequency is an authored camera scale, not a focal-length calibration.</summary>
public sealed record LensPupilSettings
{
    public int Blades { get; init; } = 4;
    public int SamplesPerAxis { get; init; } = 24;
    public float RotationRadians { get; init; } = MathF.PI / 4;
    public float FrequencyPerPixel { get; init; } = .22f;
    public Vector3 WavelengthsNanometres { get; init; } = new(650, 550, 450);
    public void Validate()
    {
        if (Blades is < 3 or > 8 || SamplesPerAxis is < 8 or > 32 || !float.IsFinite(RotationRadians)
            || MathF.Abs(RotationRadians) > 1000 || !float.IsFinite(FrequencyPerPixel) || FrequencyPerPixel is < .01f or > 1
            || !float.IsFinite(WavelengthsNanometres.X) || !float.IsFinite(WavelengthsNanometres.Y) || !float.IsFinite(WavelengthsNanometres.Z)
            || WavelengthsNanometres.X is < 380 or > 780 || WavelengthsNanometres.Y is < 380 or > 780 || WavelengthsNanometres.Z is < 380 or > 780)
            throw new RenderContractException("LENS_PUPIL_SETTINGS");
    }
}

/// <summary>Immutable finite, nonnegative RGB PSF. Each channel is normalized to unit weight over this
/// declared support. Offsets are unique integer pixels. Truncated pupil diffraction is an appearance approximation.</summary>
public sealed class LensPsfKernel
{
    public const int MaximumTaps = 64, MaximumRadius = 32;
    private readonly LensPsfTap[] taps;
    public IReadOnlyList<LensPsfTap> Taps => Array.AsReadOnly(taps);
    public int TapCount => taps.Length;
    public int Radius { get; }
    public Vector3 ChannelWeightSum { get; }
    public string ContentSha256 { get; }
    public string SourceDescription { get; }
    public LensPsfKernel(IEnumerable<LensPsfTap> source, string sourceDescription = "authored finite PSF")
    {
        ArgumentNullException.ThrowIfNull(source);
        var owned = source.Take(MaximumTaps + 1).ToArray();
        if (owned.Length is < 1 or > MaximumTaps || sourceDescription is null || sourceDescription.Length is < 1 or > 256)
            throw new RenderContractException("LENS_PSF_SHAPE");
        var seen = new HashSet<Vector2>(); double[] totals = new double[3];
        foreach (var tap in owned)
        {
            var p = tap.OffsetPixels; var w = tap.Weight;
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || p.X != MathF.Truncate(p.X) || p.Y != MathF.Truncate(p.Y)
                || MathF.Abs(p.X) > MaximumRadius || MathF.Abs(p.Y) > MaximumRadius || !seen.Add(p))
                throw new RenderContractException("LENS_PSF_OFFSET");
            if (!float.IsFinite(w.X) || !float.IsFinite(w.Y) || !float.IsFinite(w.Z)
                || w.X is < 0 or > 1000000 || w.Y is < 0 or > 1000000 || w.Z is < 0 or > 1000000)
                throw new RenderContractException("LENS_PSF_WEIGHT");
            totals[0] += w.X; totals[1] += w.Y; totals[2] += w.Z;
        }
        if (totals.Any(v => v <= 0)) throw new RenderContractException("LENS_PSF_WEIGHT");
        taps = owned.Select(t => new LensPsfTap(t.OffsetPixels,
            new((float)(t.Weight.X / totals[0]), (float)(t.Weight.Y / totals[1]), (float)(t.Weight.Z / totals[2])))).ToArray();
        Radius = (int)taps.Max(t => MathF.Max(MathF.Abs(t.OffsetPixels.X), MathF.Abs(t.OffsetPixels.Y)));
        ChannelWeightSum = new((float)taps.Sum(t => (double)t.Weight.X), (float)taps.Sum(t => (double)t.Weight.Y), (float)taps.Sum(t => (double)t.Weight.Z));
        SourceDescription = sourceDescription;
        var bytes = new byte[8 + taps.Length * 20]; "LPS1"u8.CopyTo(bytes); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), taps.Length);
        for (int i = 0; i < taps.Length; i++)
        {
            int start = 8 + i * 20; BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(start), (int)taps[i].OffsetPixels.X);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(start + 4), (int)taps[i].OffsetPixels.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(start + 8), taps[i].Weight.X);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(start + 12), taps[i].Weight.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(start + 16), taps[i].Weight.Z);
        }
        ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>CPU Fraunhofer DFT of a finite polygon pupil, sampled on a compact dense core and
    /// contiguous optical wings. This does not FFT-convolve the image or simulate a complete calibrated lens.</summary>
    public static LensPsfKernel FromPupil(LensPsfQuality quality = LensPsfQuality.Balanced, LensPupilSettings? settings = null)
    {
        settings ??= new(); settings.Validate();
        if (!Enum.IsDefined(quality)) throw new RenderContractException("LENS_PSF_QUALITY");
        int core = quality == LensPsfQuality.Low ? 1 : 2, radius = quality switch { LensPsfQuality.Low => 3, LensPsfQuality.Balanced => 5, _ => 6 };
        var support = new List<Vector2>();
        for (int y = -core; y <= core; y++) for (int x = -core; x <= core; x++) support.Add(new(x, y));
        for (int distance = core + 1; distance <= radius; distance++)
            foreach (var direction in new Vector2[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY,
                new(1, 1), new(-1, 1), new(1, -1), new(-1, -1) }) support.Add(direction * distance);
        var pupil = new List<Vector2>(); double halfSector = Math.PI / settings.Blades;
        for (int y = 0; y < settings.SamplesPerAxis; y++) for (int x = 0; x < settings.SamplesPerAxis; x++)
        {
            double px = (x + .5) * 2 / settings.SamplesPerAxis - 1, py = (y + .5) * 2 / settings.SamplesPerAxis - 1;
            double angle = Math.Atan2(py, px) - settings.RotationRadians;
            double sector = angle - Math.Floor((angle + halfSector) / (2 * halfSector)) * (2 * halfSector);
            double edge = Math.Cos(halfSector) / Math.Cos(sector);
            if (Math.Sqrt(px * px + py * py) <= edge) pupil.Add(new((float)px, (float)py));
        }
        double Intensity(Vector2 offset, float wavelength)
        {
            double real = 0, imaginary = 0, frequency = settings.FrequencyPerPixel * 550 / wavelength;
            foreach (var point in pupil)
            {
                double phase = -2 * Math.PI * frequency * (offset.X * point.X + offset.Y * point.Y);
                real += Math.Cos(phase); imaginary += Math.Sin(phase);
            }
            return (real * real + imaginary * imaginary) / ((double)pupil.Count * pupil.Count);
        }
        return new(support.Select(p => new LensPsfTap(p, new((float)Intensity(p, settings.WavelengthsNanometres.X),
            (float)Intensity(p, settings.WavelengthsNanometres.Y), (float)Intensity(p, settings.WavelengthsNanometres.Z)))),
            "finite polygon pupil Fraunhofer DFT; three authored RGB wavelength samples; normalized truncated core/wing support; " + quality);
    }
}

public sealed record LensPsfOptions
{
    public Vector3 Threshold { get; init; } = new(.65f);
    /// <summary>Fraction of bright radiance redirected through the PSF. Zero is identity; no additive energy gain.</summary>
    public float ScatteredFraction { get; init; } = .32f;
    public void Validate()
    {
        if (!float.IsFinite(Threshold.X) || !float.IsFinite(Threshold.Y) || !float.IsFinite(Threshold.Z)
            || Threshold.X is < 0 or > 65504 || Threshold.Y is < 0 or > 65504 || Threshold.Z is < 0 or > 65504
            || !float.IsFinite(ScatteredFraction) || ScatteredFraction is < 0 or > 1)
            throw new RenderContractException("LENS_PSF_OPTIONS");
    }
}

/// <summary>One bounded HDR pass redistributes every visible bright source pixel through an explicit PSF.
/// Offscreen sources are zero; no depth clips the resulting lens response. All real sampled HDR values are checked eagerly.</summary>
public static class LensPsfAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<LensPsfAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    private static void Require<T>(ShaderGraphBuilder g, ShaderExpr<T> value, ShaderValueType type, ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(value.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Lens expressions belong to the supplied builder.");
        var node = g.Node(value.NodeId);
        if (node.Type != type || node.Semantic != semantic) throw ShaderErrors.Fail("LENS_PSF_MEANING", "Lens convolution requires numerical UV/texel and linear HDR color.", node);
    }
    public static RenderColor Build(RenderAuthoringComposer composer, string id, RenderColor input,
        LensPsfKernel kernel, LensPsfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(input);
        RenderCompositionDeclaration.Id(id);
        var b = new RenderShaderBuilder(); b.Graph.OutlineComputeValidation(); b.Graph.ReuseComputeConstantProofs();
        var uv = b.Graph.Input<ShaderFloat2>("uv"); var incoming = b.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var output = Convolve(b, b.Color("lensPsfHdr", input, TextureFilter.Nearest), incoming, uv, RenderViewShader.TexelSize(b.Graph), kernel, options);
        return composer.Color(id, input, b.Build("lensPsfConvolutionMain", output));
    }
    public static ShaderExpr<ShaderFloat4> Convolve(RenderShaderBuilder shader, ShaderSampled2D hdr,
        ShaderExpr<ShaderFloat4> incoming, ShaderExpr<ShaderFloat2> uv, ShaderExpr<ShaderFloat2> texel,
        LensPsfKernel kernel, LensPsfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(hdr); ArgumentNullException.ThrowIfNull(kernel);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("LENS_PSF_STAGE");
        options ??= new(); options.Validate(); var g = shader.Graph;
        if (!ReferenceEquals(hdr.Owner, g)) throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Lens source belongs to the supplied builder.");
        if (hdr.Type != ShaderValueType.Float4 || hdr.Semantic != ShaderSemantic.LinearColor)
            throw ShaderErrors.Fail("LENS_PSF_MEANING", "Lens source must provide linear HDR Float4 radiance.");
        Require(g, incoming, ShaderValueType.Float4, ShaderSemantic.LinearColor); Require(g, uv, ShaderValueType.Float2, ShaderSemantic.None);
        Require(g, texel, ShaderValueType.Float2, ShaderSemantic.None);
        string coordinateValid = Finite("uv") + "&&all(uv>=0.0)&&all(uv<1.0)&&" + Finite("texel") + "&&all(texel>0.0)&&all(texel<=1.0)";
        Native(g, "lensPsfTapUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "(" + coordinateValid + "?saturate(uv-offset*texel):float2(0.5))");
        Native(g, "lensPsfInside", ShaderValueType.Bool, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            coordinateValid + "&&all(uv-offset*texel>=0.0)&&all(uv-offset*texel<1.0)");
        Native(g, "lensPsfContribution", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("v", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("threshold", ShaderValueType.Float3),
             new("weight", ShaderValueType.Float3), new("inside", ShaderValueType.Bool)],
            "(" + Finite("v") + "&&all(v.rgb>=0.0)&&all(v.rgb<=65504.0)&&v.a>=0.0&&v.a<=1.0?"
            + "(inside?max(v.rgb-threshold,0.0)*weight:float3(0.0)):float3(" + Invalid + "))");
        var threshold = g.Constant(options.Threshold); var values = new List<ShaderExpr<ShaderFloat3>>();
        foreach (var tap in kernel.Taps)
        {
            var offset = g.Constant(tap.OffsetPixels); var weight = g.Constant(tap.Weight);
            var inside = g.Call<ShaderBool>("lensPsfInside", Source, ShaderValue.From(uv), ShaderValue.From(texel), ShaderValue.From(offset));
            var coordinate = g.Call<ShaderFloat2>("lensPsfTapUv", Source, ShaderValue.From(uv), ShaderValue.From(texel), ShaderValue.From(offset));
            var source = tap.OffsetPixels == Vector2.Zero ? incoming : g.Sample(hdr, coordinate, g.Constant(0f));
            values.Add(g.Call<ShaderFloat3>("lensPsfContribution", Source, ShaderValue.From(source), ShaderValue.From(threshold), ShaderValue.From(weight), ShaderValue.From(inside)));
        }
        while (values.Count > 1)
        {
            var next = new List<ShaderExpr<ShaderFloat3>>();
            for (int i = 0; i < values.Count; i += 2) next.Add(i + 1 < values.Count ? g.Add(values[i], values[i + 1], Source) : values[i]);
            values = next;
        }
        Native(g, "lensPsfComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("source", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("blur", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("uv", ShaderValueType.Float2), new("texel", ShaderValueType.Float2), new("threshold", ShaderValueType.Float3), new("fraction", ShaderValueType.Float)],
            "(" + coordinateValid + "&&" + Finite("source") + "&&all(source.rgb>=0.0)&&all(source.rgb<=65504.0)&&source.a>=0.0&&source.a<=1.0&&"
            + Finite("blur") + "?float4(source.rgb-fraction*max(source.rgb-threshold,0.0)+fraction*blur,source.a):float4(" + Invalid + "))");
        return g.Call<ShaderFloat4>("lensPsfComposite", Source, ShaderValue.From(incoming), ShaderValue.From(values[0]), ShaderValue.From(uv),
            ShaderValue.From(texel), ShaderValue.From(threshold), ShaderValue.From(g.Constant(options.ScatteredFraction)));
    }

    /// <summary>Independent full-source CPU scatter oracle. Sources leaving the finite destination lose
    /// their deposited energy; border mass is never renormalized. Alpha remains exactly the current input.</summary>
    public static float[] Evaluate(IReadOnlyList<float> rgba, int width, int height, LensPsfKernel kernel, LensPsfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rgba); ArgumentNullException.ThrowIfNull(kernel); options ??= new(); options.Validate();
        if (width is < 1 or > 4096 || height is < 1 or > 4096 || (long)width * height * 4 != rgba.Count)
            throw new RenderContractException("LENS_PSF_IMAGE");
        var source = rgba.ToArray(); var result = new double[source.Length]; float[] threshold = [options.Threshold.X, options.Threshold.Y, options.Threshold.Z];
        for (int i = 0; i < source.Length; i++)
            if (!float.IsFinite(source[i]) || source[i] < 0 || source[i] > (i % 4 == 3 ? 1 : 65504)) throw new RenderContractException("LENS_PSF_SOURCE");
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int index = (y * width + x) * 4; result[index + 3] = source[index + 3];
            for (int channel = 0; channel < 3; channel++)
            {
                double bright = Math.Max(source[index + channel] - threshold[channel], 0), flux = options.ScatteredFraction * bright;
                result[index + channel] += source[index + channel] - flux;
                foreach (var tap in kernel.Taps)
                {
                    int dx = x + (int)tap.OffsetPixels.X, dy = y + (int)tap.OffsetPixels.Y;
                    if (dx < 0 || dy < 0 || dx >= width || dy >= height) continue;
                    float weight = channel == 0 ? tap.Weight.X : channel == 1 ? tap.Weight.Y : tap.Weight.Z;
                    result[(dy * width + dx) * 4 + channel] += flux * weight;
                }
            }
        }
        return result.Select(v => (float)v).ToArray();
    }
}
