using System.Globalization;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit current/parameter-time-derivative FFT fields in two adjacent N by N atlas slots.
/// The left slot keeps the existing spatial layout, the right slot transforms its exact modal time
/// derivative. Both use the same absolute clock and butterflies. No History or extra Pass is allocated;
/// each ordinary RGBA32F buffer is twice as wide as a non-temporal field.</summary>
public sealed class OceanFftTemporalFieldComposition
{
    private readonly OceanFftStage[] stages;
    private readonly RenderShaderParameter<ShaderFloat> time;
    public OceanFftDefinition Recipe { get; }
    public RenderStorageBuffer SpatialBuffer { get; }
    public OceanFftSpatialLayout SpatialLayout => Recipe.Settings.Choppiness == 0
        ? OceanFftSpatialLayout.HeightAndSlopes : OceanFftSpatialLayout.HeightAndHorizontalDisplacement;
    public IReadOnlyList<OceanFftStage> Stages => Array.AsReadOnly(stages.ToArray());
    public string TimePassId => stages[0].PassId;
    /// <summary>Logical authored FFT buffers; excludes source textures and consumer resources.</summary>
    public long LogicalFieldBufferBytes => (long)stages.Length * Recipe.Settings.Resolution * Recipe.Settings.Resolution * 32;
    internal OceanFftTemporalFieldComposition(OceanFftDefinition recipe, OceanFftStage[] stages,
        RenderStorageBuffer spatial, RenderShaderParameter<ShaderFloat> time)
    { Recipe = recipe; this.stages = stages.ToArray(); SpatialBuffer = spatial; this.time = time; }
    public RenderShaderDefinition WithTime(float seconds)
    { OceanWaveAuthoring.ValidateTime(seconds); return stages[0].Shader.WithParameter(time, seconds); }
}

public sealed partial class OceanFftDefinition
{
    /// <summary>Opt-in current and exact temporal spectrum in one 2N by N atlas per producer.
    /// Existing ComposeFields and its Shader products are unchanged. The two periodic slots are read
    /// explicitly by SampleTemporalSurface; whole-atlas linear/repeat sampling mixes their seams.
    /// Includes evolution and grouped row/column butterflies, without Jacobian or Geometry producers.</summary>
    public OceanFftTemporalFieldComposition ComposeTemporalFields(RenderAuthoringComposer composer, string prefix)
    {
        ArgumentNullException.ThrowIfNull(composer);
        if (prefix is not { Length: > 0 and <= 32 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("OCEAN_FFT_PREFIX");
        int n = Settings.Resolution;
        var evolution = OceanFftTemporalAuthoring.Evolution(this, composer, prefix + "-spectrum");
        var current = composer.Resources.StorageBuffer(prefix + "-spectrum", new(2 * n, n));
        var stages = new List<OceanFftStage>();
        composer.Compute(prefix + "-spectrum", current, evolution.Shader);
        stages.Add(new(prefix + "-spectrum", current, evolution.Shader));
        for (int axis = 0; axis < 2; axis++) for (int span = 2; span <= n;)
        {
            int group = 1;
            while (group < MaximumButterflyStagesPerPass && span * (1 << group) <= n) group++;
            int finalSpan = span * (1 << (group - 1));
            string id = prefix + (axis == 0 ? "-row-" : "-column-") + finalSpan;
            var next = composer.Resources.StorageBuffer(id, new(2 * n, n));
            var shader = OceanFftTemporalAuthoring.Butterfly(current, n, span, axis, group, composer, id);
            composer.Compute(id, next, shader); stages.Add(new(id, next, shader)); current = next;
            span = finalSpan * 2;
        }
        return new(this, stages.ToArray(), current, evolution.Time);
    }

    /// <summary>Independent O(N squared) double-complex DFT diagnostic of dPosition/dTime at fixed
    /// undeformed parameter UV, including Choppiness and the signed TimeScale. This continuous modal
    /// diagnostic differs from the GPU's knot-to-bilinear reconstruction away from lattice knots.
    /// It is neither normal-frame CPU synthesis nor physical water-particle velocity.</summary>
    public Vector3 EvaluateParameterTimeDerivative(Vector2 uv, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_GRID_UV");
        int n = Settings.Resolution; double height = 0, displacementX = 0, displacementZ = 0;
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
        {
            int sx = Signed(x, n), sz = Signed(z, n);
            double kx = 2 * Math.PI * sx / Settings.Size.X, kz = 2 * Math.PI * sz / Settings.Size.Y;
            double length = Math.Sqrt(kx * kx + kz * kz); if (length == 0) continue;
            float omega = MathF.Sqrt(9.81f * MathF.Sqrt((float)(kx * kx + kz * kz))) * Settings.TimeScale;
            var phase = Complex.FromPolarCoordinates(1, omega * (double)seconds);
            var positive = coefficients[z * n + x] * phase;
            var negative = Complex.Conjugate(coefficients[((n - z) % n) * n + (n - x) % n]) * Complex.Conjugate(phase);
            var rate = Complex.ImaginaryOne * omega * (positive - negative);
            var spatial = rate * Complex.FromPolarCoordinates(1, 2 * Math.PI * (sx * (double)uv.X + sz * (double)uv.Y));
            height += spatial.Real;
            displacementX -= kx / length * spatial.Imaginary;
            displacementZ -= kz / length * spatial.Imaginary;
        }
        double scale = 1d / (n * n);
        var result = new Vector3((float)(Settings.Choppiness * displacementX * scale),
            (float)(height * scale), (float)(Settings.Choppiness * displacementZ * scale));
        if (!float.IsFinite(result.X) || !float.IsFinite(result.Y) || !float.IsFinite(result.Z))
            throw new RenderContractException("OCEAN_FFT_TEMPORAL_RATE");
        return result;
    }
}

internal static class OceanFftTemporalAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanFftTemporalAuthoring>");
    private static string F(int value) => value.ToString(CultureInfo.InvariantCulture) + ".0";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    internal static (RenderShaderDefinition Shader, RenderShaderParameter<ShaderFloat> Time) Evolution(OceanFftDefinition recipe, RenderAuthoringComposer composer, string passId)
    {
        int n = recipe.Settings.Resolution;
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        var time = b.HistoryClockUniform("oceanFftTime", recipe.Shader.Uniforms[recipe.Time.Name][0]);
        var invocation = g.Input<ShaderFloat2>("uv");
        string Reverse(string axis) => string.Join("+", Enumerable.Range(0, BitOperations.Log2((uint)n)).Select(bit =>
            "frac(floor(floor(uv." + axis + "*" + F(n) + ")/" + F(1 << bit) + ")*0.5)*" + F(n >> bit)));
        Native(g, "oceanFftTemporalLocalUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], "float2(frac(uv.x*2.0),uv.y)");
        var localUv = g.Call<ShaderFloat2>("oceanFftTemporalLocalUv", Source, ShaderValue.From(invocation));
        Native(g, "oceanFftTemporalReversedIndex", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], "float2(" + Reverse("x") + "," + Reverse("y") + ")");
        var index = g.Call<ShaderFloat2>("oceanFftTemporalReversedIndex", Source, ShaderValue.From(localUv));
        Native(g, "oceanFftTemporalCoefficientUv", ShaderValueType.Float2, [new("index", ShaderValueType.Float2)], "(index+0.5)/" + F(n));
        Native(g, "oceanFftTemporalMirrorUv", ShaderValueType.Float2, [new("index", ShaderValueType.Float2)], "(frac((" + F(n) + "-index)/" + F(n) + ")*" + F(n) + "+0.5)/" + F(n));
        Native(g, "oceanFftTemporalDecode", ShaderValueType.Float2,
            [new("texel", ShaderValueType.Float4), new("scale", ShaderValueType.Float)],
            "(float2(dot(texel.xy,float2(65280.0,255.0)),dot(texel.zw,float2(65280.0,255.0)))/65535.0*2.0-1.0)*scale");
        var seed = b.Texture("initialSpectrum", recipe.InitialSpectrum);
        ShaderExpr<ShaderFloat2> Decode(string coordinate) => g.Call<ShaderFloat2>("oceanFftTemporalDecode", Source,
            ShaderValue.From(g.Sample(seed, g.Call<ShaderFloat2>(coordinate, Source, ShaderValue.From(index)), g.Constant(0f))),
            ShaderValue.From(g.Constant(recipe.SeedCoefficientScale)));
        var a = Decode("oceanFftTemporalCoefficientUv"); var mirror = Decode("oceanFftTemporalMirrorUv");
        Native(g, "oceanFftTemporalWaveVector", ShaderValueType.Float2, [new("index", ShaderValueType.Float2), new("size", ShaderValueType.Float2)],
            "float2(index.x<" + F(n / 2) + "?index.x:index.x-" + F(n) + ",index.y<" + F(n / 2) + "?index.y:index.y-" + F(n) + ")*6.283185307179586/size");
        var k = g.Call<ShaderFloat2>("oceanFftTemporalWaveVector", Source, ShaderValue.From(index), ShaderValue.From(g.Constant(recipe.Settings.Size)));
        string phase = "(sqrt(9.81*length(k))*time*speed)", omega = "(sqrt(9.81*length(k))*speed)";
        Native(g, "oceanFftTemporalEvolve", ShaderValueType.Float2,
            [new("a", ShaderValueType.Float2), new("b", ShaderValueType.Float2), new("k", ShaderValueType.Float2),
                new("time", ShaderValueType.Float), new("speed", ShaderValueType.Float), new("atlasUv", ShaderValueType.Float2)],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("k") + "&&" + Finite("time") + "&&abs(time)<=86400.0?"
            + "(atlasUv.x<0.5?float2((a.x+b.x)*cos(" + phase + ")-(a.y+b.y)*sin(" + phase + "),"
            + "(a.x-b.x)*sin(" + phase + ")+(a.y-b.y)*cos(" + phase + ")):"
            + omega + "*float2(-(a.x+b.x)*sin(" + phase + ")-(a.y+b.y)*cos(" + phase + "),"
            + "(a.x-b.x)*cos(" + phase + ")-(a.y-b.y)*sin(" + phase + "))):float2(" + Invalid + "))");
        var h = g.Call<ShaderFloat2>("oceanFftTemporalEvolve", Source, ShaderValue.From(a), ShaderValue.From(mirror),
            ShaderValue.From(k), ShaderValue.From(time.Expression), ShaderValue.From(g.Constant(recipe.Settings.TimeScale)), ShaderValue.From(invocation));
        string packed = recipe.Settings.Choppiness == 0
            ? "float4(h,-k.x*h.y-k.y*h.x,k.x*h.x-k.y*h.y)"
            : "float4(h*(1.0-k.x/max(length(k),1e-20)),-k.y*h.y/max(length(k),1e-20),k.y*h.x/max(length(k),1e-20))";
        Native(g, "oceanFftTemporalPack", ShaderValueType.Float4,
            [new("h", ShaderValueType.Float2), new("k", ShaderValueType.Float2), new("index", ShaderValueType.Float2)],
            "(index.x==" + F(n / 2) + "||index.y==" + F(n / 2) + "||(index.x==0.0&&index.y==0.0))?float4(0.0):" + packed);
        return (b.Build("oceanFftTemporalEvolution", g.Call<ShaderFloat4>("oceanFftTemporalPack", Source,
            ShaderValue.From(h), ShaderValue.From(k), ShaderValue.From(index))), time);
    }

    internal static RenderShaderDefinition Butterfly(RenderStorageBuffer previous, int n, int span, int axis, int group, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        string component = axis == 0 ? "frac(uv.x*2.0)" : "uv.y";
        string Modulo(int period) => "frac(floor((" + component + ")*" + F(n) + ")/" + F(period) + ")*" + F(period);
        int finalPeriod = span * (1 << (group - 1));
        string block = "floor(floor((" + component + ")*" + F(n) + ")/" + F(finalPeriod) + ")*" + F(finalPeriod);
        int count = 1 << group;
        for (int tap = 0; tap < count; tap++)
        {
            string index = block + "+" + Modulo(span / 2) + "+" + F(tap * span / 2);
            string coordinate = axis == 0
                ? "float2((floor(uv.x*2.0)*" + F(n) + "+(" + index + ")+0.5)/" + F(2 * n) + ",(floor(uv.y*" + F(n) + ")+0.5)/" + F(n) + ")"
                : "float2((floor(uv.x*" + F(2 * n) + ")+0.5)/" + F(2 * n) + ",((" + index + ")+0.5)/" + F(n) + ")";
            Native(g, "oceanFftTemporalTap" + tap, ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], coordinate);
        }
        for (int stage = 0; stage < group; stage++)
        {
            int period = span * (1 << stage);
            Native(g, "oceanFftTemporalTwiddle" + stage, ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
                "float2(cos((" + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "),sin(("
                + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "))*((" + Modulo(period) + ")<" + F(period / 2) + "?1.0:-1.0)");
        }
        Native(g, "oceanFftTemporalButterfly", ShaderValueType.Float4,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("w", ShaderValueType.Float2)],
            "(a+float4(b.x*w.x-b.y*w.y,b.x*w.y+b.y*w.x,b.z*w.x-b.w*w.y,b.z*w.y+b.w*w.x))*0.5");
        var uv = g.Input<ShaderFloat2>("uv"); var input = b.Buffer("previousStage", previous, TextureFilter.Nearest);
        var values = Enumerable.Range(0, count).Select(tap => g.Sample(input,
            g.Call<ShaderFloat2>("oceanFftTemporalTap" + tap, Source, ShaderValue.From(uv)), g.Constant(0f))).ToArray();
        for (int stage = 0; stage < group; stage++)
        {
            var twiddle = g.Call<ShaderFloat2>("oceanFftTemporalTwiddle" + stage, Source, ShaderValue.From(uv));
            values = Enumerable.Range(0, values.Length / 2).Select(i => g.Call<ShaderFloat4>("oceanFftTemporalButterfly", Source,
                ShaderValue.From(values[i * 2]), ShaderValue.From(values[i * 2 + 1]), ShaderValue.From(twiddle))).ToArray();
        }
        return b.Build("oceanFftTemporalButterflyStage", values[0]);
    }
}
