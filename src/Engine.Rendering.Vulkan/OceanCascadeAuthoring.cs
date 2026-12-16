using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One explicitly windowed periodic band. The optional smooth XZ distance fade is evaluated on the
/// undeformed common plane. A zero LodEndDistance disables the fade; Weight remains constant.</summary>
public sealed record OceanCascadeBand(OceanFftDefinition Recipe, float Weight = 1,
    float LodStartDistance = 0, float LodEndDistance = 0);

/// <summary>A diagnostic at a parameter point of the common fixed grid. Metrics are
/// (det(J),Jxx,Jzz,Jxz*Jzx) of the combined horizontal mapping, including fade gradients.</summary>
public readonly record struct OceanCascadeEvaluation(ForwardVertex Vertex, Vector3 TangentX, Vector3 TangentZ,
    Vector4 Metrics, Vector2 HorizontalDisplacement);

/// <summary>Two independent windowed spectral fields and one fixed mesh. This first bounded composition supports
/// FFT N8..64 and at most 128 cells per grid axis. It is not a clipmap or a dynamic-topology LOD system.</summary>
public sealed class OceanCascadeDefinition
{
    private readonly OceanCascadeBand[] bands;
    public OceanGridDefinition Grid { get; }
    public IReadOnlyList<OceanCascadeBand> Bands => Array.AsReadOnly(bands.ToArray());
    public Vector3 InitialLodEye { get; }
    public long MaximumLogicalBufferBytes { get; }
    public long LogicalBufferBytes { get; }
    public long SeedTextureBytes => bands.Sum(b => b.Recipe.SeedTextureBytes);
    /// <summary>Fields omit their individual Jacobian passes; two final passes pack vertices and combined metrics.</summary>
    public int ComputePassCount => bands.Sum(b => OceanCascadeAuthoring.FieldPassCount(b.Recipe)) + 2;
    public RenderGeometryBounds Bounds { get; }
    public float HeightBound { get; }
    public float HorizontalDisplacementBound { get; }
    /// <summary>Conservative all-eye horizontal derivative bound, including the optional fade product rule.
    /// This is diagnostic; folded mappings remain possible when it reaches one.</summary>
    public float HorizontalDisplacementLipschitzBound { get; }
    internal OceanCascadeDefinition(OceanGridDefinition grid, OceanCascadeBand[] bands, Vector3 eye, long budget,
        long bytes, RenderGeometryBounds bounds, float height, float horizontal, float lipschitz)
    {
        Grid = grid; this.bands = bands.ToArray(); InitialLodEye = eye; MaximumLogicalBufferBytes = budget;
        LogicalBufferBytes = bytes; Bounds = bounds; HeightBound = height;
        HorizontalDisplacementBound = horizontal; HorizontalDisplacementLipschitzBound = lipschitz;
    }
    public ForwardMesh CreateGeometry(string id)
        => OceanWaveAuthoring.BuildUnreduced(Grid, [new(Vector2.UnitX, 0f, 1f)]).CreateGeometry(id);

    /// <summary>Every producer uses the ordinary public Compute/Buffer contract. Extended capacity is selected
    /// by the author, and normal resource/descriptor/save budgets still validate the entire resulting plan.</summary>
    public OceanCascadeComposition Compose(RenderAuthoringComposer composer, string prefix, string meshId)
    {
        ArgumentNullException.ThrowIfNull(composer); RenderCompositionDeclaration.Id(prefix);
        if (prefix.Length > 24) throw new RenderContractException("OCEAN_CASCADE_PREFIX");
        var fields = bands.Select((b, i) => b.Recipe.ComposeFields(composer, prefix + "-band" + i, includeChoppyMetrics: false)).ToArray();
        var vertices = composer.Resources.StorageBuffer(prefix + "-vertices", Grid.BufferExtent, RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        var metrics = composer.Resources.StorageBuffer(prefix + "-metrics", new(Grid.Width - 1, Grid.Height - 1));
        var packed = OceanCascadeAuthoring.CreateShader(this, fields, vertexOutput: true, composer, prefix + "-vertices");
        var measured = OceanCascadeAuthoring.CreateShader(this, fields, vertexOutput: false, composer, prefix + "-metrics");
        composer.Compute(prefix + "-vertices", vertices, packed.Shader);
        composer.Compute(prefix + "-metrics", metrics, measured.Shader);
        composer.Resources.GeometryVertices(meshId, vertices, Bounds);
        return new(this, fields, vertices, metrics, "user-" + prefix + "-vertices", "user-" + prefix + "-metrics",
            packed.Shader, packed.Eye, measured.Shader, measured.Eye);
    }

    /// <summary>Independent seeded double-DFT diagnostics reconstruct the GPU's periodic bilinear field from knots.
    /// Slow diagnostic work only; simulation and normal rendering never evaluate this on the CPU.</summary>
    public OceanCascadeEvaluation Evaluate(Vector2 uv, float seconds, Vector3? lodEye = null)
        => OceanCascadeAuthoring.Evaluate(this, uv, seconds, lodEye ?? InitialLodEye);
    public OceanCascadeEvaluation EvaluateVertex(int x, int z, float seconds, Vector3? lodEye = null)
    {
        if (x < 0 || x >= Grid.Width || z < 0 || z >= Grid.Height) throw new RenderContractException("OCEAN_GRID_VERTEX");
        return Evaluate(new((float)x / (Grid.Width - 1), (float)z / (Grid.Height - 1)), seconds, lodEye);
    }
}

/// <summary>Named public producers and owned parameters. WithTime/WithLodEye return actual user-* Pass IDs for
/// a complete set of shader candidates. Eye is an ordinary Uniform and can change without discarding authored History.
/// Clock declarations remain scalar clocks and are never used to hide camera/LOD changes.</summary>
public sealed class OceanCascadeComposition
{
    private readonly OceanFftFieldComposition[] bands;
    public OceanCascadeDefinition Recipe { get; }
    public IReadOnlyList<OceanFftFieldComposition> Bands => Array.AsReadOnly(bands.ToArray());
    public RenderStorageBuffer Vertices { get; }
    /// <summary>Common parameter lattice x/(Grid.Width-1), z/(Grid.Height-1), excluding duplicate upper endpoints.
    /// The distance fade is not periodic; these metrics must not be sampled as an individual periodic FFT source.</summary>
    public RenderStorageBuffer Metrics { get; }
    public string VertexPassId { get; }
    public string MetricsPassId { get; }
    public RenderShaderDefinition VertexShader { get; }
    public RenderShaderDefinition MetricsShader { get; }
    public RenderShaderParameter<ShaderFloat3> VertexLodEye { get; }
    public RenderShaderParameter<ShaderFloat3> MetricsLodEye { get; }
    internal OceanCascadeComposition(OceanCascadeDefinition recipe, OceanFftFieldComposition[] bands,
        RenderStorageBuffer vertices, RenderStorageBuffer metrics, string vertexPassId, string metricsPassId,
        RenderShaderDefinition vertexShader, RenderShaderParameter<ShaderFloat3> vertexEye,
        RenderShaderDefinition metricsShader, RenderShaderParameter<ShaderFloat3> metricsEye)
    {
        Recipe = recipe; this.bands = bands.ToArray(); Vertices = vertices; Metrics = metrics;
        VertexPassId = vertexPassId; MetricsPassId = metricsPassId; VertexShader = vertexShader;
        VertexLodEye = vertexEye; MetricsShader = metricsShader; MetricsLodEye = metricsEye;
    }
    public IReadOnlyDictionary<string, RenderShaderDefinition> WithTime(float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        return bands.ToDictionary(b => "user-" + b.TimePassId, b => b.WithTime(seconds), StringComparer.Ordinal);
    }
    /// <summary>Apply both candidates together. This changes a fixed-grid fade/filter, not indices or simulation geometry.</summary>
    public IReadOnlyDictionary<string, RenderShaderDefinition> WithLodEye(Vector3 eye)
    {
        OceanCascadeAuthoring.ValidateEye(eye);
        return new Dictionary<string, RenderShaderDefinition>(StringComparer.Ordinal)
        {
            [VertexPassId] = VertexShader.WithParameter(VertexLodEye, eye),
            [MetricsPassId] = MetricsShader.WithParameter(MetricsLodEye, eye)
        };
    }
}

/// <summary>A reusable bounded public-C# composition. Wavelength windows, a fixed sampling footprint,
/// independent seeds and explicit budgets are author choices; there is no hidden global ocean pipeline.</summary>
public static class OceanCascadeAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanCascadeAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter F(string n) => new(n, ShaderValueType.Float);
    private static ShaderNativeParameter V2(string n) => new(n, ShaderValueType.Float2);
    private static ShaderNativeParameter V3(string n, ShaderSemantic semantic = ShaderSemantic.None) => new(n, ShaderValueType.Float3, semantic);
    private static ShaderNativeParameter V4(string n) => new(n, ShaderValueType.Float4);
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderNativeParameter[] parameters,
        string expression, ShaderSemantic semantic = ShaderSemantic.None)
        => g.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    internal static int FieldPassCount(OceanFftDefinition recipe)
        => recipe.FieldComputePassCount - (recipe.Settings.Choppiness == 0 ? 0 : 1);
    internal static void ValidateEye(Vector3 eye)
    {
        if (!float.IsFinite(eye.X) || !float.IsFinite(eye.Y) || !float.IsFinite(eye.Z) || eye.Length() > 1000000)
            throw new RenderContractException("OCEAN_CASCADE_EYE");
    }

    public static OceanCascadeDefinition Build(OceanGridDefinition grid, IReadOnlyList<OceanCascadeBand> bands,
        long maximumLogicalBufferBytes, Vector3 initialLodEye = default)
    {
        ArgumentNullException.ThrowIfNull(bands); grid.Validate(); ValidateEye(initialLodEye);
        if (bands.Count != 2 || bands.Any(b => b is null || b.Recipe is null)) throw new RenderContractException("OCEAN_CASCADE_BANDS");
        if (grid.Width > 129 || grid.Height > 129 || !BitOperations.IsPow2((uint)(grid.Width - 1)) || !BitOperations.IsPow2((uint)(grid.Height - 1)))
            throw new RenderContractException("OCEAN_CASCADE_GRID");
        float nyquist = 2 * MathF.Max(grid.Size.X / (grid.Width - 1), grid.Size.Y / (grid.Height - 1));
        foreach (var b in bands)
        {
            if (b.Recipe.Settings.Resolution > 64) throw new RenderContractException("OCEAN_CASCADE_RESOLUTION");
            if (!float.IsFinite(b.Weight) || b.Weight is < 0 or > 4
                || !float.IsFinite(b.LodStartDistance) || b.LodStartDistance is < 0 or > 100000
                || !float.IsFinite(b.LodEndDistance) || b.LodEndDistance is < 0 or > 100000
                || b.LodEndDistance != 0 && b.LodEndDistance - b.LodStartDistance < .001f)
                throw new RenderContractException("OCEAN_CASCADE_BAND_OPTIONS");
            if (b.Recipe.Settings.MinimumWavelength < nyquist) throw new RenderContractException("OCEAN_CASCADE_NYQUIST");
        }
        var sorted = bands.OrderBy(b => b.Recipe.Settings.MinimumWavelength).ToArray();
        if (sorted[0].Recipe.Settings.MaximumWavelength == 0
            || sorted[0].Recipe.Settings.MaximumWavelength > sorted[1].Recipe.Settings.MinimumWavelength)
            throw new RenderContractException("OCEAN_CASCADE_BAND_OVERLAP");
        long bytes = checked(bands.Sum(b => FieldPassCount(b.Recipe) * b.Recipe.SpectralBufferBytes)
            + grid.VertexBufferBytes + (long)(grid.Width - 1) * (grid.Height - 1) * 16);
        if (maximumLogicalBufferBytes <= 0 || bytes > maximumLogicalBufferBytes) throw new RenderContractException("OCEAN_CASCADE_BUDGET");
        float height = bands.Sum(b => b.Weight * b.Recipe.HeightBound);
        float horizontal = bands.Sum(b => b.Weight * b.Recipe.Settings.Choppiness * b.Recipe.HeightBound);
        double lipschitz = bands.Sum(b => b.Weight * (double)b.Recipe.HorizontalDisplacementLipschitzBound
            + (b.LodEndDistance == 0 ? 0 : 1.5 * b.Weight / (b.LodEndDistance - b.LodStartDistance)
                * b.Recipe.Settings.Choppiness * b.Recipe.HeightBound * Math.Sqrt(2)));
        float padding = .0001f + MathF.Max(grid.Size.X, grid.Size.Y) * .00001f + MathF.Max(height, horizontal) * .001f;
        var radius = new Vector3(grid.Size.X * .5f + horizontal + padding, height + padding, grid.Size.Y * .5f + horizontal + padding);
        var bounds = new RenderGeometryBounds(grid.Origin - radius, grid.Origin + radius); bounds.Validate();
        return new(grid, bands.ToArray(), initialLodEye, maximumLogicalBufferBytes, bytes, bounds,
            height, horizontal, (float)(lipschitz * 1.0001 + (lipschitz == 0 ? 0 : 1e-5)));
    }

    internal static (RenderShaderDefinition Shader, RenderShaderParameter<ShaderFloat3> Eye) CreateShader(
        OceanCascadeDefinition recipe, OceanFftFieldComposition[] fields, bool vertexOutput, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph; var grid = recipe.Grid;
        var invocation = g.Input<ShaderFloat2>("uv"); var eye = b.Uniform("oceanCascadeLodEye", recipe.InitialLodEye);
        Native(g, "oceanCascadeVertexUv", ShaderValueType.Float2, [V2("uv"), V2("grid")],
            "float2(floor(floor(uv.x*grid.x*2.0)*0.5)/(grid.x-1.0),floor(uv.y*grid.y)/(grid.y-1.0))");
        Native(g, "oceanCascadeMetricUv", ShaderValueType.Float2, [V2("uv"), V2("cells")], "floor(uv*cells)/cells");
        var uv = vertexOutput
            ? g.Call<ShaderFloat2>("oceanCascadeVertexUv", Source, ShaderValue.From(invocation), ShaderValue.From(g.Constant(new Vector2(grid.Width, grid.Height))))
            : g.Call<ShaderFloat2>("oceanCascadeMetricUv", Source, ShaderValue.From(invocation), ShaderValue.From(g.Constant(new Vector2(grid.Width - 1, grid.Height - 1))));
        Native(g, "oceanCascadePlane", ShaderValueType.Float3, [V2("uv"), V2("size"), V3("origin")],
            "origin+float3((uv.x-0.5)*size.x,0.0,(uv.y-0.5)*size.y)", ShaderSemantic.WorldPosition);
        var point = g.Call<ShaderFloat3>("oceanCascadePlane", Source, ShaderValue.From(uv), ShaderValue.From(g.Constant(grid.Size)), ShaderValue.From(g.Constant(grid.Origin)));
        Native(g, "oceanCascadeBandUv", ShaderValueType.Float2, [V3("point", ShaderSemantic.WorldPosition), V3("origin"), V2("size")],
            "(point.xz-origin.xz)/size+0.5");
        Native(g, "oceanCascadeChoppyData", ShaderValueType.Float3, [V4("v"), F("lambda")],
            "(" + Finite("v") + "?float3(v.x,lambda*v.yz):float3(" + Invalid + "))");
        Native(g, "oceanCascadeHeightData", ShaderValueType.Float3, [V4("v"), F("lambda")],
            "(" + Finite("v") + "?float3(v.x,0.0,0.0):float3(" + Invalid + "))");
        Native(g, "oceanCascadeDifference", ShaderValueType.Float3, [V3("plus"), V3("minus"), F("scale")], "(plus-minus)*scale");
        string distance = "length(point.xz-eye.xz)", t = "saturate((" + distance + "-start)/max(end-start,1e-20))";
        Native(g, "oceanCascadeFade", ShaderValueType.Float4,
            [V3("point", ShaderSemantic.WorldPosition), V3("eye"), F("weight"), F("start"), F("end")],
            "end==0.0?float4(weight,0.0,0.0,0.0):float4(weight*(1.0-(" + t + ")*(" + t + ")*(3.0-2.0*(" + t + "))),"
            + "(-6.0*weight*(" + t + ")*(1.0-(" + t + "))/max((end-start)*(" + distance + "),1e-20))*(point.xz-eye.xz),0.0)");
        Native(g, "oceanCascadeWeighted", ShaderValueType.Float3, [V3("data"), V4("fade")], "data*fade.x");
        Native(g, "oceanCascadeDerivativeX", ShaderValueType.Float3, [V3("data"), V3("delta"), V4("fade")],
            "float3(delta.y,delta.x,delta.z)*fade.x+float3(data.y,data.x,data.z)*fade.y");
        Native(g, "oceanCascadeDerivativeZ", ShaderValueType.Float3, [V3("data"), V3("delta"), V4("fade")],
            "float3(delta.y,delta.x,delta.z)*fade.x+float3(data.y,data.x,data.z)*fade.z");
        var data = g.Constant(Vector3.Zero); var tx = g.Constant(Vector3.UnitX); var tz = g.Constant(Vector3.UnitZ);
        for (int index = 0; index < fields.Length; index++)
        {
            var field = fields[index]; var settings = field.Recipe.Settings; var band = recipe.Bands[index]; int n = settings.Resolution;
            var bandUv = g.Call<ShaderFloat2>("oceanCascadeBandUv", Source, ShaderValue.From(point),
                ShaderValue.From(g.Constant(settings.Origin)), ShaderValue.From(g.Constant(settings.Size)));
            var input = b.Buffer("oceanCascadeBand" + index, field.SpatialBuffer, TextureFilter.Linear, TextureAddress.Repeat);
            string decode = field.SpatialLayout == OceanFftSpatialLayout.HeightAndHorizontalDisplacement ? "oceanCascadeChoppyData" : "oceanCascadeHeightData";
            ShaderExpr<ShaderFloat3> Read(Vector2 offset) => g.Call<ShaderFloat3>(decode, Source,
                ShaderValue.From(g.Sample(input, g.Add(bandUv, g.Constant(offset + new Vector2(.5f / n))), g.Constant(0f))),
                ShaderValue.From(g.Constant(settings.Choppiness)));
            var center = Read(Vector2.Zero);
            var dx = g.Call<ShaderFloat3>("oceanCascadeDifference", Source, ShaderValue.From(Read(new(1f / n, 0))),
                ShaderValue.From(Read(new(-1f / n, 0))), ShaderValue.From(g.Constant(n / (2f * settings.Size.X))));
            var dz = g.Call<ShaderFloat3>("oceanCascadeDifference", Source, ShaderValue.From(Read(new(0, 1f / n))),
                ShaderValue.From(Read(new(0, -1f / n))), ShaderValue.From(g.Constant(n / (2f * settings.Size.Y))));
            var fade = g.Call<ShaderFloat4>("oceanCascadeFade", Source, ShaderValue.From(point), ShaderValue.From(eye.Expression),
                ShaderValue.From(g.Constant(band.Weight)), ShaderValue.From(g.Constant(band.LodStartDistance)), ShaderValue.From(g.Constant(band.LodEndDistance)));
            data = g.Add(data, g.Call<ShaderFloat3>("oceanCascadeWeighted", Source, ShaderValue.From(center), ShaderValue.From(fade)));
            tx = g.Add(tx, g.Call<ShaderFloat3>("oceanCascadeDerivativeX", Source, ShaderValue.From(center), ShaderValue.From(dx), ShaderValue.From(fade)));
            tz = g.Add(tz, g.Call<ShaderFloat3>("oceanCascadeDerivativeZ", Source, ShaderValue.From(center), ShaderValue.From(dz), ShaderValue.From(fade)));
        }
        Native(g, "oceanCascadeJacobian", ShaderValueType.Float4, [V3("x"), V3("z")],
            "(" + Finite("x") + "&&" + Finite("z") + "?float4(x.x*z.z-z.x*x.z,x.x,z.z,z.x*x.z):float4(" + Invalid + "))");
        if (!vertexOutput) return (b.Build("oceanCascadeMetrics", g.Call<ShaderFloat4>("oceanCascadeJacobian", Source, ShaderValue.From(tx), ShaderValue.From(tz))), eye);
        Native(g, "oceanCascadeNormal", ShaderValueType.Float3, [V3("x"), V3("z")],
            "(" + Finite("x") + "&&" + Finite("z") + "&&" + Finite("cross(z,x)")
            + "&&dot(cross(z,x),cross(z,x))>1e-12?normalize(cross(z,x)):float3(" + Invalid + "))");
        var normal = g.Call<ShaderFloat3>("oceanCascadeNormal", Source, ShaderValue.From(tx), ShaderValue.From(tz));
        Native(g, "oceanCascadeVertex", ShaderValueType.Float4,
            [V2("invocation"), V2("uv"), V3("point", ShaderSemantic.WorldPosition), V3("data"), V3("normal"), F("width")],
            "frac(floor(invocation.x*width*2.0)*0.5)<0.25?float4(point.x+data.y,point.y+data.x,point.z+data.z,normal.x):float4(normal.yz,uv)");
        return (b.Build("oceanCascadeVertices", g.Call<ShaderFloat4>("oceanCascadeVertex", Source, ShaderValue.From(invocation), ShaderValue.From(uv),
            ShaderValue.From(point), ShaderValue.From(data), ShaderValue.From(normal), ShaderValue.From(g.Constant((float)grid.Width)))), eye);
    }

    private readonly record struct Diagnostic(Vector3 Data, Vector3 X, Vector3 Z);
    private static Diagnostic Knot(OceanFftDefinition recipe, int x, int z, float seconds)
    {
        int n = recipe.Settings.Resolution; var uv = new Vector2((float)((x % n + n) % n) / n, (float)((z % n + n) % n) / n);
        if (recipe.Settings.Choppiness != 0)
        {
            var value = recipe.EvaluateChoppy(uv, seconds);
            return new(new(value.Height, value.HorizontalDisplacement.X, value.HorizontalDisplacement.Y),
                value.TangentX - Vector3.UnitX, value.TangentZ - Vector3.UnitZ);
        }
        float Height(Vector2 q) => recipe.EvaluateHeight(new(q.X - MathF.Floor(q.X), q.Y - MathF.Floor(q.Y)), seconds);
        float dx = (Height(uv + new Vector2(1f / n, 0)) - Height(uv - new Vector2(1f / n, 0))) * n / (2f * recipe.Settings.Size.X);
        float dz = (Height(uv + new Vector2(0, 1f / n)) - Height(uv - new Vector2(0, 1f / n))) * n / (2f * recipe.Settings.Size.Y);
        return new(new(Height(uv), 0, 0), new(0, dx, 0), new(0, dz, 0));
    }
    private static Diagnostic Sample(OceanFftDefinition recipe, Vector3 point, float seconds)
    {
        int n = recipe.Settings.Resolution;
        double u = ((double)point.X - recipe.Settings.Origin.X) / recipe.Settings.Size.X + .5;
        double v = ((double)point.Z - recipe.Settings.Origin.Z) / recipe.Settings.Size.Y + .5;
        u = (u - Math.Floor(u)) * n; v = (v - Math.Floor(v)) * n;
        int x = (int)Math.Floor(u), z = (int)Math.Floor(v); float a = (float)(u - x), c = (float)(v - z);
        var aa = Knot(recipe, x, z, seconds); var ba = Knot(recipe, x + 1, z, seconds);
        var ac = Knot(recipe, x, z + 1, seconds); var bc = Knot(recipe, x + 1, z + 1, seconds);
        Vector3 Blend(Vector3 av, Vector3 bv, Vector3 cv, Vector3 dv) => Vector3.Lerp(Vector3.Lerp(av, bv, a), Vector3.Lerp(cv, dv, a), c);
        return new(Blend(aa.Data, ba.Data, ac.Data, bc.Data), Blend(aa.X, ba.X, ac.X, bc.X), Blend(aa.Z, ba.Z, ac.Z, bc.Z));
    }
    internal static OceanCascadeEvaluation Evaluate(OceanCascadeDefinition recipe, Vector2 uv, float seconds, Vector3 eye)
    {
        OceanWaveAuthoring.ValidateTime(seconds); ValidateEye(eye);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1) throw new RenderContractException("OCEAN_GRID_UV");
        var grid = recipe.Grid; var point = grid.Origin + new Vector3((uv.X - .5f) * grid.Size.X, 0, (uv.Y - .5f) * grid.Size.Y);
        var data = Vector3.Zero; var tx = Vector3.UnitX; var tz = Vector3.UnitZ;
        foreach (var band in recipe.Bands)
        {
            var value = Sample(band.Recipe, point, seconds); double weight = band.Weight, gx = 0, gz = 0;
            if (band.LodEndDistance != 0)
            {
                double x = (double)point.X - eye.X, z = (double)point.Z - eye.Z, distance = Math.Sqrt(x * x + z * z);
                double range = band.LodEndDistance - band.LodStartDistance, t = Math.Clamp((distance - band.LodStartDistance) / range, 0, 1);
                weight *= 1 - t * t * (3 - 2 * t);
                double derivative = distance == 0 ? 0 : -6 * band.Weight * t * (1 - t) / (range * distance);
                gx = derivative * x; gz = derivative * z;
            }
            data += value.Data * (float)weight;
            var reorder = new Vector3(value.Data.Y, value.Data.X, value.Data.Z);
            tx += value.X * (float)weight + reorder * (float)gx;
            tz += value.Z * (float)weight + reorder * (float)gz;
        }
        var cross = Vector3.Cross(tz, tx); float square = cross.LengthSquared();
        if (!float.IsFinite(square) || square <= 1e-12f) throw new RenderContractException("OCEAN_CASCADE_TANGENT");
        var normal = cross / MathF.Sqrt(square); var horizontal = new Vector2(data.Y, data.Z);
        return new(new(new(point.X + data.Y, point.Y + data.X, point.Z + data.Z), normal, uv), tx, tz,
            new(tx.X * tz.Z - tz.X * tx.Z, tx.X, tz.Z, tz.X * tx.Z), horizontal);
    }
}
