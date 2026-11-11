using System.Globalization;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A bounded periodic height-field spectrum. World units match the local XZ grid; this is rendering data.</summary>
public sealed record OceanFftSettings
{
    public int Resolution { get; init; } = 16;
    /// <summary>Periodic drawing-grid cells per axis. Zero selects min(Resolution,128); an explicit power of two may coarsen the grid without changing the spectrum. Coarse geometry samples exact spectral knots; it is not an antialiasing or cascade filter.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int GridResolution { get; init; }
    /// <summary>Zero preserves the original one/two-stage grouping. Explicit 1..3 changes dispatch grouping, not the spectrum or transform.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ButterflyStagesPerPass { get; init; }
    public Vector2 Size { get; init; } = new(8f, 8f);
    public Vector3 Origin { get; init; }
    public float MaximumAmplitude { get; init; } = .4f;
    /// <summary>Nonnegative strength of the spectral horizontal displacement. Zero preserves the height/slope transform and original Shader products.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float Choppiness { get; init; }
    public Vector2 WindDirection { get; init; } = new(1f, .3f);
    /// <summary>Mix the original squared wind alignment with an isotropic spectrum. Zero preserves the original spectrum; one uses equal directional energy.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float DirectionalSpread { get; init; }
    public float WindSpeed { get; init; } = 12f;
    public float ShortWaveDamping { get; init; } = .03f;
    /// <summary>Optional smooth wavelength window in world units. Zero leaves that edge unbounded; both zeros preserve the original seeded spectrum.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float MinimumWavelength { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float MaximumWavelength { get; init; }
    public float TimeScale { get; init; } = 1f;
    public int Seed { get; init; } = 1;
    internal void Validate()
    {
        if (Resolution is not (8 or 16 or 32 or 64 or 128 or 256)) throw new RenderContractException("OCEAN_FFT_RESOLUTION");
        if (ButterflyStagesPerPass is < 0 or > 3) throw new RenderContractException("OCEAN_FFT_STAGE_GROUP");
        if (GridResolution != 0 && (GridResolution is < 2 or > 128 || !BitOperations.IsPow2((uint)GridResolution) || GridResolution > Resolution))
            throw new RenderContractException("OCEAN_FFT_GRID_RESOLUTION");
        if (!float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is < .1f or > 10000 || Size.Y is < .1f or > 10000
            || !float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || !float.IsFinite(Origin.Z) || Origin.Length() > 100000
            || !float.IsFinite(MaximumAmplitude) || MaximumAmplitude is < 0 or > 100
            || !float.IsFinite(Choppiness) || Choppiness is < 0 or > 10
            || !float.IsFinite(WindDirection.X) || !float.IsFinite(WindDirection.Y) || !float.IsFinite(WindDirection.LengthSquared()) || WindDirection.LengthSquared() < 1e-8f
            || !float.IsFinite(DirectionalSpread) || DirectionalSpread is < 0 or > 1
            || !float.IsFinite(WindSpeed) || WindSpeed is < .1f or > 100
            || !float.IsFinite(ShortWaveDamping) || ShortWaveDamping is < 0 or > 10
            || !float.IsFinite(MinimumWavelength) || MinimumWavelength is < 0 or > 100000
            || !float.IsFinite(MaximumWavelength) || MaximumWavelength is < 0 or > 100000
            || MinimumWavelength != 0 && MaximumWavelength != 0 && MinimumWavelength >= MaximumWavelength
            || !float.IsFinite(TimeScale) || MathF.Abs(TimeScale) > 10)
            throw new RenderContractException("OCEAN_FFT_DOMAIN");
    }
}

public sealed record OceanFftStage(string PassId, RenderStorageBuffer Buffer, RenderShaderDefinition Shader);
public enum OceanFftSpatialLayout { HeightAndSlopes, HeightAndHorizontalDisplacement }

/// <summary>The reusable spectral fields before attaching a mesh. Producers are normal public Compute passes;
/// the caller may combine fields in its own typed geometry expression.</summary>
public sealed class OceanFftFieldComposition
{
    private readonly OceanFftStage[] stages;
    public OceanFftDefinition Recipe { get; }
    public RenderStorageBuffer SpatialBuffer { get; }
    public RenderStorageBuffer? ChoppyMetrics { get; }
    public OceanFftSpatialLayout SpatialLayout => Recipe.Settings.Choppiness == 0 ? OceanFftSpatialLayout.HeightAndSlopes : OceanFftSpatialLayout.HeightAndHorizontalDisplacement;
    public IReadOnlyList<OceanFftStage> Stages => Array.AsReadOnly(stages.ToArray());
    public string TimePassId => stages[0].PassId;
    public RenderShaderDefinition WithTime(float seconds) { OceanWaveAuthoring.ValidateTime(seconds); return stages[0].Shader.WithParameter(Recipe.Time, seconds); }
    internal OceanFftFieldComposition(OceanFftDefinition recipe, OceanFftStage[] stages, RenderStorageBuffer spatial, RenderStorageBuffer? metrics)
    { Recipe = recipe; this.stages = stages.ToArray(); SpatialBuffer = spatial; ChoppyMetrics = metrics; }
}

/// <summary>Explicit producer stages and final retained stream; no hidden pipeline or authoring-only CPU deformation.</summary>
public sealed class OceanFftComposition
{
    private readonly OceanFftStage[] stages;
    public OceanFftDefinition Recipe { get; }
    public RenderStorageBuffer Vertices { get; }
    /// <summary>Normalized inverse FFT. HeightAndSlopes: height real/imaginary, slope X/Z.
    /// HeightAndHorizontalDisplacement: height, unscaled displacement X/Z, residual imaginary displacement Z.</summary>
    public RenderStorageBuffer SpatialBuffer { get; }
    public OceanFftSpatialLayout SpatialLayout => Recipe.Settings.Choppiness == 0 ? OceanFftSpatialLayout.HeightAndSlopes : OceanFftSpatialLayout.HeightAndHorizontalDisplacement;
    /// <summary>Optional RGBA=(det(J),Jxx,Jzz,Jxz*Jzx) over the periodic FFT lattice. J includes the declared Choppiness.
    /// Jxx=1+lambda*dDx/dx, Jzz=1+lambda*dDz/dz; off-diagonal derivatives use the same periodic central differences as the geometry Normal.</summary>
    public RenderStorageBuffer? ChoppyMetrics { get; }
    public IReadOnlyList<OceanFftStage> Stages => Array.AsReadOnly(stages.ToArray());
    public string TimePassId => stages[0].PassId;
    public RenderShaderDefinition WithTime(float seconds) { OceanWaveAuthoring.ValidateTime(seconds); return stages[0].Shader.WithParameter(Recipe.Time, seconds); }
    internal OceanFftComposition(OceanFftDefinition recipe, OceanFftStage[] stages, RenderStorageBuffer spatial, RenderStorageBuffer vertices, RenderStorageBuffer? choppyMetrics = null)
    { Recipe = recipe; this.stages = stages.ToArray(); SpatialBuffer = spatial; Vertices = vertices; ChoppyMetrics = choppyMetrics; }
}

/// <summary>Owned seeded Phillips spectrum and typed seed evolution. DFT evaluation is an independent diagnostic oracle only.</summary>
public sealed partial class OceanFftDefinition
{
    private readonly Complex[] coefficients;
    public OceanFftSettings Settings { get; }
    public int GridResolution => Settings.GridResolution == 0 ? Math.Min(Settings.Resolution, 128) : Settings.GridResolution;
    public OceanGridDefinition Grid => new(GridResolution + 1, GridResolution + 1, Settings.Size, Settings.Origin);
    public Texture2DAsset InitialSpectrum { get; }
    /// <summary>Diagnostic decoder multiplier for the owned RGBA8 signed-16-bit seed coefficients.
    /// Decode each real/imaginary component with the existing float32 seed expression; DC and Nyquist
    /// axes are zero. This is an immutable authoring value, not per-frame CPU synthesis.</summary>
    public float SeedCoefficientScale { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    public RenderGeometryBounds Bounds { get; }
    public float HeightBound { get; }
    /// <summary>All-time mathematical operator-norm bound for the declared horizontal displacement derivative, including Choppiness.
    /// Based on the owned quantized Fourier coefficients with numerical headroom; below one is a sufficient contraction condition, not a local determinant test.</summary>
    public float HorizontalDisplacementLipschitzBound { get; }
    /// <summary>Zero preserves legacy one/two-stage grouping. Explicit one to three stages use two, four or eight source taps.</summary>
    public int MaximumButterflyStagesPerPass => Settings.ButterflyStagesPerPass == 0
        ? Settings.Resolution <= 16 ? 1 : 2 : Settings.ButterflyStagesPerPass;
    public int FieldComputePassCount => 1 + 2 * ((BitOperations.Log2((uint)Settings.Resolution) + MaximumButterflyStagesPerPass - 1) / MaximumButterflyStagesPerPass) + (Settings.Choppiness == 0 ? 0 : 1);
    public int ComputePassCount => FieldComputePassCount + 1;
    public long SeedTextureBytes => (long)Settings.Resolution * Settings.Resolution * 4;
    public long SpectralBufferBytes => (long)Settings.Resolution * Settings.Resolution * 16;
    public long LogicalFieldBufferBytes => FieldComputePassCount * SpectralBufferBytes;
    public long LogicalBufferBytes => LogicalFieldBufferBytes + Grid.VertexBufferBytes;
    internal OceanFftDefinition(OceanFftSettings settings, Texture2DAsset texture, Complex[] coefficients,
        RenderShaderDefinition shader, RenderShaderParameter<ShaderFloat> time, RenderGeometryBounds bounds, float heightBound, float horizontalDisplacementLipschitzBound = 0, float seedCoefficientScale = 0)
    { Settings = settings; InitialSpectrum = texture; SeedCoefficientScale = seedCoefficientScale; this.coefficients = coefficients.ToArray(); Shader = shader; Time = time; Bounds = bounds; HeightBound = heightBound; HorizontalDisplacementLipschitzBound = horizontalDisplacementLipschitzBound; }
    public RenderShaderDefinition WithTime(float seconds)
    { OceanWaveAuthoring.ValidateTime(seconds); return Shader.WithParameter(Time, seconds); }
    public ForwardMesh CreateGeometry(string id) => OceanWaveAuthoring.BuildUnreduced(Grid, [new(Vector2.UnitX, 0f, 1f)]).CreateGeometry(id);

    /// <summary>Declare bit-reversed spectral evolution, row/column radix-2 butterflies and vertex packing in ordinary public Compute.</summary>
    public OceanFftComposition Compose(RenderAuthoringComposer composer, string prefix, string meshId)
    {
        var fields = ComposeFields(composer, prefix); var current = fields.SpatialBuffer;
        var stages = fields.Stages.ToList(); int n = Settings.Resolution;
        var vertices = composer.Resources.StorageBuffer(prefix + "-vertices", Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        var pack = Settings.Choppiness == 0 ? OceanFftAuthoring.Pack(current, Grid, n, composer, prefix + "-vertices") : OceanChoppyAuthoring.Pack(current, Grid, n, Settings.Choppiness, composer, prefix + "-vertices");
        composer.Compute(prefix + "-vertices", vertices, pack);
        stages.Add(new(prefix + "-vertices", vertices, pack)); composer.Resources.GeometryVertices(meshId, vertices, Bounds);
        return new(this, stages.ToArray(), current, vertices, fields.ChoppyMetrics);
    }

    /// <summary>Declare the current spectral field without claiming a Geometry input. Set includeChoppyMetrics=false when an explicit combined producer will build its own metrics.</summary>
    public OceanFftFieldComposition ComposeFields(RenderAuthoringComposer composer, string prefix, bool includeChoppyMetrics = true)
    {
        ArgumentNullException.ThrowIfNull(composer);
        if (prefix is not { Length: > 0 and <= 32 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("OCEAN_FFT_PREFIX");
        var stages = new List<OceanFftStage>(); int n = Settings.Resolution;
        var current = composer.Resources.StorageBuffer(prefix + "-spectrum", new(n, n));
        var spectrumShader = composer.Resources.ResourceProfile == RenderResourceProfile.DeviceBudget ? Shader.WithSceneDeviceBudget() : Shader;
        composer.Compute(prefix + "-spectrum", current, spectrumShader); stages.Add(new(prefix + "-spectrum", current, spectrumShader));
        for (int axis = 0; axis < 2; axis++) for (int span = 2; span <= n;)
        {
            int group = 1;
            while (group < MaximumButterflyStagesPerPass && span * (1 << group) <= n) group++;
            int finalSpan = span * (1 << (group - 1));
            string id = prefix + (axis == 0 ? "-row-" : "-column-") + finalSpan;
            var next = composer.Resources.StorageBuffer(id, new(n, n));
            var definition = group == 3 ? OceanFftAuthoring.ButterflyTriple(current, n, span, axis, composer, id)
                : group == 2 ? OceanFftAuthoring.ButterflyPair(current, n, span, axis, composer, id) : OceanFftAuthoring.Butterfly(current, n, span, axis, composer, id);
            composer.Compute(id, next, definition); stages.Add(new(id, next, definition)); current = next;
            span = finalSpan * 2;
        }
        RenderStorageBuffer? metrics = null;
        if (Settings.Choppiness != 0 && includeChoppyMetrics)
        {
            string metricsId = prefix + "-choppy-metrics";
            metrics = composer.Resources.StorageBuffer(metricsId, new(n, n));
            var definition = OceanChoppyAuthoring.Metrics(current, n, Settings.Size, Settings.Choppiness, composer, metricsId);
            composer.Compute(metricsId, metrics, definition); stages.Add(new(metricsId, metrics, definition));
        }
        return new(this, stages.ToArray(), current, metrics);
    }

    /// <summary>Independent O(N²) double complex DFT at one grid vertex. Runtime animation always uses GPU radix-2 FFT.</summary>
    public ForwardVertex EvaluateVertex(int x, int z, float seconds)
    {
        if (x < 0 || z < 0 || x > GridResolution || z > GridResolution) throw new RenderContractException("OCEAN_GRID_VERTEX");
        return Evaluate(new((float)x / GridResolution, (float)z / GridResolution), seconds);
    }
    public ForwardVertex Evaluate(Vector2 uv, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1) throw new RenderContractException("OCEAN_GRID_UV");
        if (Settings.Choppiness != 0) return EvaluateChoppy(uv, seconds).Vertex;
        int n = Settings.Resolution; double height = 0, dx = 0, dz = 0;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            double kx = 2 * Math.PI * Signed(x, n) / Settings.Size.X, kz = 2 * Math.PI * Signed(y, n) / Settings.Size.Y;
            // Match the published f32 dispersion coefficient; the transform, evolution and derivative accumulation use independent double arithmetic.
            float omega = MathF.Sqrt(9.81f * MathF.Sqrt((float)(kx * kx + kz * kz))) * Settings.TimeScale;
            var phase = Complex.FromPolarCoordinates(1, omega * (double)seconds);
            var h = coefficients[y * n + x] * phase + Complex.Conjugate(coefficients[((n - y) % n) * n + (n - x) % n]) * Complex.Conjugate(phase);
            var spatial = h * Complex.FromPolarCoordinates(1, 2 * Math.PI * (Signed(x, n) * uv.X + Signed(y, n) * uv.Y));
            height += spatial.Real; dx -= kx * spatial.Imaginary; dz -= kz * spatial.Imaginary;
        }
        double scale = 1d / (n * n); var normal = Vector3.Normalize(new((float)(-dx * scale), 1f, (float)(-dz * scale)));
        return new(new(Settings.Origin.X + (uv.X - .5f) * Settings.Size.X, Settings.Origin.Y + (float)(height * scale),
            Settings.Origin.Z + (uv.Y - .5f) * Settings.Size.Y), normal, uv);
    }
    private static int Signed(int value, int n) => value < n / 2 ? value : value - n;
}

/// <summary>Deterministic bounded spectral ocean using public resources. No full-spectrum per-frame CPU synthesis or direct-DFT runtime shader.</summary>
public static partial class OceanFftAuthoring
{
    public static OceanFftDefinition Build(OceanFftSettings settings, float initialTime = 0f)
    {
        ArgumentNullException.ThrowIfNull(settings); settings.Validate(); OceanWaveAuthoring.ValidateTime(initialTime);
        // Retain authoring settings so Build(recipe.Settings) reproduces the same spectrum.
        // Re-normalizing an already rounded unit vector can change its bits and recipe bounds.
        Vector2 windDirection = Vector2.Normalize(settings.WindDirection);
        int n = settings.Resolution; var raw = new Complex[n * n]; uint state = unchecked((uint)settings.Seed) ^ 0xa341316cu;
        double total = 0, maximum = 0, length = settings.WindSpeed * settings.WindSpeed / 9.81;
        double Random()
        { state ^= state << 13; state ^= state >> 17; state ^= state << 5; return (state + .5d) / 4294967296d; }
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            // DC and Nyquist axes are exactly zero: a signed derivative at an aliased Nyquist knot is otherwise ambiguous.
            if (x == n / 2 || y == n / 2 || x == 0 && y == 0) continue;
            double kx = 2 * Math.PI * (x < n / 2 ? x : x - n) / settings.Size.X;
            double kz = 2 * Math.PI * (y < n / 2 ? y : y - n) / settings.Size.Y;
            double k2 = kx * kx + kz * kz, alignment = (kx * windDirection.X + kz * windDirection.Y) / Math.Sqrt(k2);
            double spectrum = Math.Exp(-1 / (k2 * length * length)) * alignment * alignment * Math.Exp(-k2 * settings.ShortWaveDamping * settings.ShortWaveDamping) / (k2 * k2);
            if (settings.DirectionalSpread != 0)
            {
                double direction = (1 - settings.DirectionalSpread) * alignment * alignment + settings.DirectionalSpread * .5;
                spectrum = Math.Exp(-1 / (k2 * length * length)) * direction * Math.Exp(-k2 * settings.ShortWaveDamping * settings.ShortWaveDamping) / (k2 * k2);
            }
            if (settings.MinimumWavelength != 0 || settings.MaximumWavelength != 0)
            {
                static double Smooth(double value, double start, double end)
                { double t = Math.Clamp((value - start) / (end - start), 0d, 1d); return t * t * (3 - 2 * t); }
                double wavelength = 2 * Math.PI / Math.Sqrt(k2);
                double window = (settings.MinimumWavelength == 0 ? 1 : Smooth(wavelength, settings.MinimumWavelength, settings.MinimumWavelength * 1.25))
                    * (settings.MaximumWavelength == 0 ? 1 : 1 - Smooth(wavelength, settings.MaximumWavelength * .8, settings.MaximumWavelength));
                spectrum *= window * window;
            }
            double magnitude = Math.Sqrt(-2 * Math.Log(Random())) * Math.Sqrt(spectrum * .5);
            var value = Complex.FromPolarCoordinates(magnitude, 2 * Math.PI * Random()); raw[y * n + x] = value;
            total += value.Magnitude; maximum = Math.Max(maximum, Math.Max(Math.Abs(value.Real), Math.Abs(value.Imaginary)));
        }
        // 10% headroom includes signed-16-bit quantization. Coefficients are decoded once for the independent oracle and on GPU for evolution.
        float coefficientScale = maximum == 0 || total == 0 ? 0f : (float)(maximum * settings.MaximumAmplitude * n * n / (2 * total) * .9);
        var pixels = new byte[n * n * 4]; var owned = new Complex[n * n]; double envelope = 0, derivativeEnvelope = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            int real = maximum == 0 ? 32768 : Math.Clamp((int)Math.Round((raw[i].Real / maximum * .5 + .5) * 65535), 0, 65535);
            int imaginary = maximum == 0 ? 32768 : Math.Clamp((int)Math.Round((raw[i].Imaginary / maximum * .5 + .5) * 65535), 0, 65535);
            pixels[i * 4] = (byte)(real >> 8); pixels[i * 4 + 1] = (byte)real; pixels[i * 4 + 2] = (byte)(imaginary >> 8); pixels[i * 4 + 3] = (byte)imaginary;
            int x = i % n, y = i / n;
            if (x == n / 2 || y == n / 2 || x == 0 && y == 0) continue;
            // Reproduce the RGBA8 f32 decode and pure native coefficient math; DFT below does not share the FFT algorithm.
            float Decode(byte high, byte low) => ((high / 255f * 65280f + low / 255f * 255f) / 65535f * 2f - 1f) * coefficientScale;
            owned[i] = new(Decode(pixels[i * 4], pixels[i * 4 + 1]), Decode(pixels[i * 4 + 2], pixels[i * 4 + 3])); envelope += owned[i].Magnitude * 2 / (n * n);
            double kx = 2 * Math.PI * (x < n / 2 ? x : x - n) / settings.Size.X;
            double kz = 2 * Math.PI * (y < n / 2 ? y : y - n) / settings.Size.Y;
            derivativeEnvelope += owned[i].Magnitude * 2 * Math.Sqrt(kx * kx + kz * kz) / (n * n);
        }
        if (envelope > settings.MaximumAmplitude + 1e-6) throw new RenderContractException("OCEAN_FFT_ENVELOPE");
        var texture = new Texture2DAsset(n, n, pixels, TextureColorSpace.Data, TextureFilter.Nearest, TextureAddress.Clamp);
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = builder.Graph; RegisterSeed(graph, n);
        var time = builder.HistoryClockUniform("oceanFftTime", initialTime); var invocation = graph.Input<ShaderFloat2>("uv");
        var index = graph.Call<ShaderFloat2>("oceanFftReversedIndex", null, ShaderValue.From(invocation));
        var coefficientUv = graph.Call<ShaderFloat2>("oceanFftCoefficientUv", null, ShaderValue.From(index));
        var mirrorUv = graph.Call<ShaderFloat2>("oceanFftMirrorUv", null, ShaderValue.From(index));
        var resource = builder.Texture("initialSpectrum", texture);
        var h0 = graph.Call<ShaderFloat2>("oceanFftDecode", null, ShaderValue.From(graph.Sample(resource, coefficientUv, graph.Constant(0f))), ShaderValue.From(graph.Constant(coefficientScale)));
        var mirrored = graph.Call<ShaderFloat2>("oceanFftDecode", null, ShaderValue.From(graph.Sample(resource, mirrorUv, graph.Constant(0f))), ShaderValue.From(graph.Constant(coefficientScale)));
        var k = graph.Call<ShaderFloat2>("oceanFftWaveVector", null, ShaderValue.From(index), ShaderValue.From(graph.Constant(settings.Size)));
        var h = graph.Call<ShaderFloat2>("oceanFftEvolve", null, ShaderValue.From(h0), ShaderValue.From(mirrored), ShaderValue.From(k), ShaderValue.From(time.Expression), ShaderValue.From(graph.Constant(settings.TimeScale)));
        var packed = settings.Choppiness == 0
            ? graph.Call<ShaderFloat4>("oceanFftPackSpectrum", null, ShaderValue.From(h), ShaderValue.From(k), ShaderValue.From(index))
            : OceanChoppyAuthoring.Spectrum(graph, h, k, index, n);
        var definition = builder.Build("oceanFftEvolution", packed);
        float padding = 1e-5f * (1 + settings.Origin.Length() + settings.Size.Length() + settings.MaximumAmplitude);
        float horizontalBound = settings.Choppiness * (float)envelope;
        var radius = new Vector3(settings.Size.X * .5f + padding + horizontalBound, (float)envelope + padding, settings.Size.Y * .5f + padding + horizontalBound);
        var bounds = new RenderGeometryBounds(settings.Origin - radius, settings.Origin + radius); bounds.Validate();
        float lipschitz = settings.Choppiness == 0 || derivativeEnvelope == 0 ? 0
            : MathF.BitIncrement((float)(settings.Choppiness * derivativeEnvelope * 1.0001 + 1e-6));
        return new(settings, texture, owned, definition, time, bounds, (float)envelope, lipschitz, coefficientScale);
    }

    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType result, ShaderNativeParameter[] arguments, string expression)
        => graph.RegisterNative(new(name, result, ShaderSemantic.None, arguments, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanFftAuthoring>", Symbol: name) });
    private static string F(int value) => value.ToString(CultureInfo.InvariantCulture) + ".0";
    private static void RegisterSeed(ShaderGraphBuilder g, int n)
    {
        string Reverse(string axis) => string.Join("+", Enumerable.Range(0, BitOperations.Log2((uint)n)).Select(bit =>
            "frac(floor(floor(uv." + axis + "*" + F(n) + ")/" + F(1 << bit) + ")*0.5)*" + F(n >> bit)));
        Native(g, "oceanFftReversedIndex", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], "float2(" + Reverse("x") + "," + Reverse("y") + ")");
        Native(g, "oceanFftCoefficientUv", ShaderValueType.Float2, [new("index", ShaderValueType.Float2)], "(index+0.5)/" + F(n));
        Native(g, "oceanFftMirrorUv", ShaderValueType.Float2, [new("index", ShaderValueType.Float2)], "(frac((" + F(n) + "-index)/" + F(n) + ")*" + F(n) + "+0.5)/" + F(n));
        Native(g, "oceanFftDecode", ShaderValueType.Float2, [new("texel", ShaderValueType.Float4), new("scale", ShaderValueType.Float)],
            "(float2(dot(texel.xy,float2(65280.0,255.0)),dot(texel.zw,float2(65280.0,255.0)))/65535.0*2.0-1.0)*scale");
        Native(g, "oceanFftWaveVector", ShaderValueType.Float2, [new("index", ShaderValueType.Float2), new("size", ShaderValueType.Float2)],
            "float2(index.x<" + F(n / 2) + "?index.x:index.x-" + F(n) + ",index.y<" + F(n / 2) + "?index.y:index.y-" + F(n) + ")*6.283185307179586/size");
        Native(g, "oceanFftEvolve", ShaderValueType.Float2,
            [new("a", ShaderValueType.Float2), new("b", ShaderValueType.Float2), new("k", ShaderValueType.Float2), new("time", ShaderValueType.Float), new("speed", ShaderValueType.Float)],
            "float2((a.x+b.x)*cos(sqrt(9.81*length(k))*time*speed)-(a.y+b.y)*sin(sqrt(9.81*length(k))*time*speed),(a.x-b.x)*sin(sqrt(9.81*length(k))*time*speed)+(a.y-b.y)*cos(sqrt(9.81*length(k))*time*speed))");
        Native(g, "oceanFftPackSpectrum", ShaderValueType.Float4, [new("h", ShaderValueType.Float2), new("k", ShaderValueType.Float2), new("index", ShaderValueType.Float2)],
            "(index.x==" + F(n / 2) + "||index.y==" + F(n / 2) + "||(index.x==0.0&&index.y==0.0))?float4(0.0):float4(h,-k.x*h.y-k.y*h.x,k.x*h.x-k.y*h.y)");
    }

    internal static RenderShaderDefinition Butterfly(RenderStorageBuffer previous, int n, int span, int axis, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph; string component = axis == 0 ? "x" : "y", other = axis == 0 ? "y" : "x";
        string Modulo(int period) => "frac(floor(uv." + component + "*" + F(n) + ")/" + F(period) + ")*" + F(period);
        string Base() => "floor(floor(uv." + component + "*" + F(n) + ")/" + F(span) + ")*" + F(span) + "+" + Modulo(span / 2);
        string Coordinate(bool right)
        {
            string index = "(" + Base() + (right ? "+" + F(span / 2) : "") + "+0.5)/" + F(n);
            string fixedOther = "(floor(uv." + other + "*" + F(n) + ")+0.5)/" + F(n);
            return axis == 0 ? "float2(" + index + "," + fixedOther + ")" : "float2(" + fixedOther + "," + index + ")";
        }
        Native(g, "oceanFftLeftUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], Coordinate(false));
        Native(g, "oceanFftRightUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], Coordinate(true));
        Native(g, "oceanFftTwiddle", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
            "float2(cos((" + Modulo(span / 2) + ")*6.283185307179586/" + F(span) + "),sin((" + Modulo(span / 2) + ")*6.283185307179586/" + F(span) + "))*((" + Modulo(span) + ")<" + F(span / 2) + "?1.0:-1.0)");
        Native(g, "oceanFftButterfly", ShaderValueType.Float4, [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("w", ShaderValueType.Float2)],
            "(a+float4(b.x*w.x-b.y*w.y,b.x*w.y+b.y*w.x,b.z*w.x-b.w*w.y,b.z*w.y+b.w*w.x))*0.5");
        var uv = g.Input<ShaderFloat2>("uv"); var source = b.Buffer("previousStage", previous, TextureFilter.Nearest);
        var leftUv = g.Call<ShaderFloat2>("oceanFftLeftUv", null, ShaderValue.From(uv)); var rightUv = g.Call<ShaderFloat2>("oceanFftRightUv", null, ShaderValue.From(uv));
        var a = g.Sample(source, leftUv, g.Constant(0f)); var right = g.Sample(source, rightUv, g.Constant(0f));
        var twiddle = g.Call<ShaderFloat2>("oceanFftTwiddle", null, ShaderValue.From(uv));
        return b.Build("oceanFftButterflyStage", g.Call<ShaderFloat4>("oceanFftButterfly", null, ShaderValue.From(a), ShaderValue.From(right), ShaderValue.From(twiddle)));
    }

    /// <summary>Fuse two adjacent radix-2 stages. Each output reads four preceding-stage elements; no direct Fourier sum, hidden shared state or new backend ABI.</summary>
    internal static RenderShaderDefinition ButterflyPair(RenderStorageBuffer previous, int n, int span, int axis, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        string component = axis == 0 ? "x" : "y", other = axis == 0 ? "y" : "x";
        string Modulo(int period) => "frac(floor(uv." + component + "*" + F(n) + ")/" + F(period) + ")*" + F(period);
        string block = "floor(floor(uv." + component + "*" + F(n) + ")/" + F(span * 2) + ")*" + F(span * 2);
        string Coordinate(int tap)
        {
            string index = "(" + block + "+" + Modulo(span / 2) + "+" + F(tap * span / 2) + "+0.5)/" + F(n);
            string fixedOther = "(floor(uv." + other + "*" + F(n) + ")+0.5)/" + F(n);
            return axis == 0 ? "float2(" + index + "," + fixedOther + ")" : "float2(" + fixedOther + "," + index + ")";
        }
        for (int tap = 0; tap < 4; tap++)
            Native(g, "oceanFftPairUv" + tap, ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], Coordinate(tap));
        string Twiddle(int period) => "float2(cos((" + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "),sin((" + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "))*((" + Modulo(period) + ")<" + F(period / 2) + "?1.0:-1.0)";
        Native(g, "oceanFftPairFirstTwiddle", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], Twiddle(span));
        Native(g, "oceanFftPairSecondTwiddle", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], Twiddle(span * 2));
        Native(g, "oceanFftPairButterfly", ShaderValueType.Float4,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("w", ShaderValueType.Float2)],
            "(a+float4(b.x*w.x-b.y*w.y,b.x*w.y+b.y*w.x,b.z*w.x-b.w*w.y,b.z*w.y+b.w*w.x))*0.5");
        var uv = g.Input<ShaderFloat2>("uv"); var source = b.Buffer("previousStage", previous, TextureFilter.Nearest);
        var values = Enumerable.Range(0, 4).Select(tap => g.Sample(source,
            g.Call<ShaderFloat2>("oceanFftPairUv" + tap, null, ShaderValue.From(uv)), g.Constant(0f))).ToArray();
        var firstTwiddle = g.Call<ShaderFloat2>("oceanFftPairFirstTwiddle", null, ShaderValue.From(uv));
        var secondTwiddle = g.Call<ShaderFloat2>("oceanFftPairSecondTwiddle", null, ShaderValue.From(uv));
        var left = g.Call<ShaderFloat4>("oceanFftPairButterfly", null, ShaderValue.From(values[0]), ShaderValue.From(values[1]), ShaderValue.From(firstTwiddle));
        var right = g.Call<ShaderFloat4>("oceanFftPairButterfly", null, ShaderValue.From(values[2]), ShaderValue.From(values[3]), ShaderValue.From(firstTwiddle));
        return b.Build("oceanFftButterflyPairStage", g.Call<ShaderFloat4>("oceanFftPairButterfly", null,
            ShaderValue.From(left), ShaderValue.From(right), ShaderValue.From(secondTwiddle)));
    }

    internal static RenderShaderDefinition ButterflyTriple(RenderStorageBuffer previous, int n, int span, int axis, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        string component = axis == 0 ? "x" : "y", other = axis == 0 ? "y" : "x";
        string Modulo(int period) => "frac(floor(uv." + component + "*" + F(n) + ")/" + F(period) + ")*" + F(period);
        string block = "floor(floor(uv." + component + "*" + F(n) + ")/" + F(span * 4) + ")*" + F(span * 4);
        for (int tap = 0; tap < 8; tap++)
        {
            string index = "(" + block + "+" + Modulo(span / 2) + "+" + F(tap * span / 2) + "+0.5)/" + F(n);
            string fixedOther = "(floor(uv." + other + "*" + F(n) + ")+0.5)/" + F(n);
            Native(g, "oceanFftTripleUv" + tap, ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
                axis == 0 ? "float2(" + index + "," + fixedOther + ")" : "float2(" + fixedOther + "," + index + ")");
        }
        for (int stage = 0; stage < 3; stage++)
        {
            int period = span * (1 << stage);
            Native(g, "oceanFftTripleTwiddle" + stage, ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
                "float2(cos((" + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "),sin(("
                + Modulo(period / 2) + ")*6.283185307179586/" + F(period) + "))*((" + Modulo(period) + ")<" + F(period / 2) + "?1.0:-1.0)");
        }
        Native(g, "oceanFftTripleButterfly", ShaderValueType.Float4,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("w", ShaderValueType.Float2)],
            "(a+float4(b.x*w.x-b.y*w.y,b.x*w.y+b.y*w.x,b.z*w.x-b.w*w.y,b.z*w.y+b.w*w.x))*0.5");
        var uv = g.Input<ShaderFloat2>("uv"); var source = b.Buffer("previousStage", previous, TextureFilter.Nearest);
        var values = Enumerable.Range(0, 8).Select(tap => g.Sample(source,
            g.Call<ShaderFloat2>("oceanFftTripleUv" + tap, null, ShaderValue.From(uv)), g.Constant(0f))).ToArray();
        for (int stage = 0; stage < 3; stage++)
        {
            var twiddle = g.Call<ShaderFloat2>("oceanFftTripleTwiddle" + stage, null, ShaderValue.From(uv));
            values = Enumerable.Range(0, values.Length / 2).Select(i => g.Call<ShaderFloat4>("oceanFftTripleButterfly", null,
                ShaderValue.From(values[i * 2]), ShaderValue.From(values[i * 2 + 1]), ShaderValue.From(twiddle))).ToArray();
        }
        return b.Build("oceanFftButterflyTripleStage", values[0]);
    }

    internal static RenderShaderDefinition Pack(RenderStorageBuffer spatial, OceanGridDefinition grid, int spectrumResolution, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph; int n = spectrumResolution == 0 ? grid.Width - 1 : spectrumResolution;
        Native(g, "oceanFftGridUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)],
            "float2(floor(floor(uv.x*" + F(grid.Width * 2) + ")*0.5)/" + F(grid.Width - 1) + ",floor(uv.y*" + F(grid.Height) + ")/" + F(grid.Height - 1) + ")");
        Native(g, "oceanFftSpatialUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2)], "(frac(floor(uv*" + F(n) + ")/" + F(n) + ")*" + F(n) + "+0.5)/" + F(n));
        Native(g, "oceanFftNormal", ShaderValueType.Float3, [new("data", ShaderValueType.Float4)], "normalize(float3(-data.z,1.0,-data.w))");
        Native(g, "oceanFftVertexPack", ShaderValueType.Float4,
            [new("invocation", ShaderValueType.Float2), new("uv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("normal", ShaderValueType.Float3), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3)],
            "frac(floor(invocation.x*" + F(grid.Width * 2) + ")*0.5)<0.25?float4(origin.x+(uv.x-0.5)*size.x,origin.y+data.x,origin.z+(uv.y-0.5)*size.y,normal.x):float4(normal.yz,uv)");
        var invocation = g.Input<ShaderFloat2>("uv"); var uv = g.Call<ShaderFloat2>("oceanFftGridUv", null, ShaderValue.From(invocation));
        var tap = g.Call<ShaderFloat2>("oceanFftSpatialUv", null, ShaderValue.From(uv));
        var value = g.Sample(b.Buffer("spatialHeightSlopes", spatial, TextureFilter.Nearest), tap, g.Constant(0f));
        var normal = g.Call<ShaderFloat3>("oceanFftNormal", null, ShaderValue.From(value));
        return b.Build("oceanFftVertices", g.Call<ShaderFloat4>("oceanFftVertexPack", null, ShaderValue.From(invocation), ShaderValue.From(uv),
            ShaderValue.From(value), ShaderValue.From(normal), ShaderValue.From(g.Constant(grid.Size)), ShaderValue.From(g.Constant(grid.Origin))));
    }
}
