using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A same-grid, bounded source-to-destination map. UVs refer to texel centres; the source
/// emits nonnegative mass, and a separable unit tent deposits that mass onto destination texel centres.
/// NominalOffsetUv handles a constant translation; MaximumResidualCells bounds each remaining axis.
/// Flux outside the finite destination is discarded, without clamp or boundary renormalization.</summary>
public sealed partial record GridSplatOptions
{
    public int Width { get; init; } = 64;
    public int Height { get; init; } = 64;
    public Vector2 NominalOffsetUv { get; init; }
    public int MaximumResidualCells { get; init; } = 3;
    public float MaximumMass { get; init; } = 16;
    /// <summary>Explicit mass-to-density scale. One keeps the same source/destination cell area;
    /// use a declared area conversion when the callback's mass has different units.</summary>
    public float MassToDensity { get; init; } = 1;
    /// <summary>Opt-in common destination-to-source base coordinate. Keeps the same candidate
    /// order, tent weights and record guards; false preserves the original generated graph.</summary>
    public bool ReuseGatherCoordinates { get; init; }
    public RenderResourceLifetime MappingLifetime { get; init; } = RenderResourceLifetime.FrameTransient;
    public RenderResourceLifetime DensityLifetime { get; init; } = RenderResourceLifetime.Retained;
    /// <summary>R32 saves storage for screen/Compute consumers. RGBA32 explicitly permits the existing
    /// Material field contract; both store density in x, with all other authored channels zero.</summary>
    public RenderBufferFormat DensityFormat { get; init; } = RenderBufferFormat.R32Float;
    public RenderBufferExtent Extent => new(Width, Height);
    public int CandidateReadCount => (2 * MaximumResidualCells + 3) * (2 * MaximumResidualCells + 3);
    public long LogicalBufferBytes => (long)Width * Height * (16 + 4 * (int)DensityFormat);
    public float MaximumDensity => CandidateReadCount * MaximumMass * MassToDensity;
    public void Validate()
    {
        if (Width is < 8 or > 256 || Height is < 8 or > 256 || MaximumResidualCells is < 0 or > 8
            || !float.IsFinite(NominalOffsetUv.X) || !float.IsFinite(NominalOffsetUv.Y)
            || MathF.Abs(NominalOffsetUv.X) > 1 || MathF.Abs(NominalOffsetUv.Y) > 1
            || !float.IsFinite(MaximumMass) || MaximumMass is <= 0 or > 1024
            || !float.IsFinite(MassToDensity) || MassToDensity is < 0 or > 10000
            || !Enum.IsDefined(MappingLifetime) || !Enum.IsDefined(DensityLifetime)
            || DensityFormat is not (RenderBufferFormat.R32Float or RenderBufferFormat.Rgba32Float) || !Enum.IsDefined(Filter))
            throw new RenderContractException("GRID_SPLAT_OPTIONS");
    }
}

/// <summary>Same-builder source-to-destination point map. TargetUv and Mass have numerical meaning None.
/// Disabled points still require finite coordinates, nonnegative bounded mass, and the declared residual envelope.</summary>
public readonly record struct ShaderGridSplatPoint(ShaderExpr<ShaderFloat2> TargetUv,
    ShaderExpr<ShaderFloat> Mass, ShaderExpr<ShaderBool> Enabled);

public readonly record struct GridSplatPoint(Vector2 TargetUv, float Mass, bool Enabled = true);
public delegate ShaderGridSplatPoint GridSplatSource(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> sourceUv);

/// <summary>Public Compute producers and ordinary owned resources. Mapping RGBA=(targetU,targetV,mass,active),
/// Density R32=additive mass density. There is no hidden cache, atomic write, camera binding or History.</summary>
public sealed class GridSplatComposition
{
    public GridSplatOptions Options { get; }
    public RenderStorageBuffer Mapping { get; }
    public RenderStorageBuffer Density { get; }
    /// <summary>Null when the author supplied a mapping producer through BuildFromMapping.</summary>
    public RenderShaderDefinition? MappingShader { get; }
    public RenderShaderDefinition DensityShader { get; }
    public string? MappingPassId { get; }
    public string DensityPassId { get; }
    internal GridSplatComposition(GridSplatOptions options, RenderStorageBuffer mapping, RenderStorageBuffer density,
        RenderShaderDefinition? mappingShader, RenderShaderDefinition densityShader, string? mappingPassId, string densityPassId)
    { Options = options; Mapping = mapping; Density = density; MappingShader = mappingShader; DensityShader = densityShader;
        MappingPassId = mappingPassId; DensityPassId = densityPassId; }
    public ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> destinationUv,
        string bindingName = "gridSplatDensity", TextureFilter filter = TextureFilter.Linear)
        => GridSplatAuthoring.Sample(shader, this, destinationUv, bindingName, filter);
}

/// <summary>Deterministic finite gather of genuinely forward-mapped source points. It permits overlapping
/// footprints and empty destination regions. This is a discrete point-deposition recipe, not triangle rasterization,
/// a general unbounded scatter, or a continuous caustics solver. All stages use the existing public Shader/Pass/Resource APIs.</summary>
public static partial class GridSplatAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<GridSplatAuthoring>");
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, bool fragment = false)
        => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            fragment ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });
    private static void Compute(RenderShaderBuilder shader)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("GRID_SPLAT_STAGE");
    }
    private static void Require<T>(ShaderGraphBuilder g, ShaderExpr<T> value, ShaderValueType type) where T : struct
    {
        if (!ReferenceEquals(value.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Splat expressions must belong to the supplied builder.");
        var node = g.Node(value.NodeId);
        if (node.Type != type || node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("GRID_SPLAT_MEANING", "Splat UV, mass and enabled expressions require numerical meaning None.", node);
    }
    private static void Id(string id)
    {
        RenderCompositionDeclaration.Id(id);
        if (id.Length > 32) throw new RenderContractException("GRID_SPLAT_ID");
    }

    public static GridSplatComposition Build(RenderAuthoringComposer composer, string id, GridSplatSource source,
        GridSplatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        options ??= new(); options.Validate(); Id(id);
        var mapping = composer.Resources.StorageBuffer(id + "-map", options.Extent, lifetime: options.MappingLifetime);
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var uv = shader.Graph.Input<ShaderFloat2>("uv");
        var definition = shader.Build("gridSplatMappingMain", Pack(shader, uv, source(shader, uv), options));
        composer.Compute(id + "-map", mapping, definition);
        return BuildFromMappingCore(composer, id, mapping, options, definition, "user-" + id + "-map");
    }

    /// <summary>Attach accumulation to an already declared RGBA32F same-extent source mapping. Its producer
    /// must use Pack (or preserve its complete runtime contract). This permits a mapping as an existing ComputePair
    /// output and adds only one accumulation Pass. Existing ownership/producer checks refuse unrelated buffers.</summary>
    public static GridSplatComposition BuildFromMapping(RenderAuthoringComposer composer, string id,
        RenderStorageBuffer mapping, GridSplatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(mapping);
        options ??= new(); options.Validate(); Id(id);
        return BuildFromMappingCore(composer, id, mapping, options, null, null);
    }
    private static GridSplatComposition BuildFromMappingCore(RenderAuthoringComposer composer, string id,
        RenderStorageBuffer mapping, GridSplatOptions options, RenderShaderDefinition? mappingShader, string? mappingPassId)
    {
        if (mapping.Format != RenderBufferFormat.Rgba32Float || mapping.Extent != options.Extent)
            throw new RenderContractException("GRID_SPLAT_MAPPING_LAYOUT");
        var density = composer.Resources.StorageBuffer(id + "-density", options.Extent,
            lifetime: options.DensityLifetime, format: options.DensityFormat);
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var g = shader.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var uv = g.Input<ShaderFloat2>("uv");
        var mass = Accumulate(shader, shader.Buffer("gridSplatMapping", mapping, TextureFilter.Nearest), uv, options);
        Native(g, "gridSplatDensityRecord", ShaderValueType.Float4, [new("density", ShaderValueType.Float)], "float4(density,0.0,0.0,0.0)");
        var definition = shader.Build("gridSplatDensityMain", g.Call<ShaderFloat4>("gridSplatDensityRecord", Source, ShaderValue.From(mass)));
        composer.Compute(id + "-density", density, definition);
        return new(options, mapping, density, mappingShader, definition, mappingPassId, "user-" + id + "-density");
    }

    /// <summary>Pack one source texel. Source UV must be its resolved texel centre. Every input remains
    /// eager and is validated even when Enabled=false; an envelope violation rejects the whole candidate.
    /// Time/Scene changes are declared Uniform/resource dependencies of the calling producer.</summary>
    public static ShaderExpr<ShaderFloat4> Pack(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> sourceUv,
        ShaderGridSplatPoint point, GridSplatOptions? options = null)
    {
        Compute(shader); options ??= new(); options.Validate(); var g = shader.Graph;
        Require(g, sourceUv, ShaderValueType.Float2); Require(g, point.TargetUv, ShaderValueType.Float2);
        Require(g, point.Mass, ShaderValueType.Float); Require(g, point.Enabled, ShaderValueType.Bool);
        Native(g, "gridSplatMappingRecord", ShaderValueType.Float4,
            [new("sourceUv", ShaderValueType.Float2), new("targetUv", ShaderValueType.Float2), new("mass", ShaderValueType.Float),
                new("enabled", ShaderValueType.Bool), new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2),
                new("bound", ShaderValueType.Float), new("maximumMass", ShaderValueType.Float)],
            "(" + Finite("sourceUv") + "&&all(sourceUv>=0.0)&&all(sourceUv<1.0)"
            + "&&all(abs(sourceUv*dimensions-float2(0.5)-floor(sourceUv*dimensions))<=0.0001)&&" + Finite("targetUv")
            + "&&all(abs((targetUv-sourceUv-offset)*dimensions)<=bound+0.0001)&&" + Finite("mass")
            + "&&mass>=0.0&&mass<=maximumMass?float4(targetUv,mass,enabled?1.0:0.0):float4(" + Invalid + "))");
        return g.Call<ShaderFloat4>("gridSplatMappingRecord", Source, ShaderValue.From(sourceUv), ShaderValue.From(point.TargetUv),
            ShaderValue.From(point.Mass), ShaderValue.From(point.Enabled), ShaderValue.From(g.Constant(new Vector2(options.Width, options.Height))),
            ShaderValue.From(g.Constant(options.NominalOffsetUv)), ShaderValue.From(g.Constant((float)options.MaximumResidualCells)),
            ShaderValue.From(g.Constant(options.MaximumMass)));
    }

    /// <summary>Gather all possible source centres under the declared residual bound. For each destination
    /// at most (2*MaximumResidualCells+3)^2 source texels are considered. Virtual out-of-domain candidates read
    /// a valid edge address and contribute zero; source-address clamping never duplicates edge mass.</summary>
    public static ShaderExpr<ShaderFloat> Accumulate(RenderShaderBuilder shader, ShaderSampled2D mapping,
        ShaderExpr<ShaderFloat2> destinationUv, GridSplatOptions? options = null)
    {
        Compute(shader); ArgumentNullException.ThrowIfNull(mapping); options ??= new(); options.Validate(); var g = shader.Graph;
        Require(g, destinationUv, ShaderValueType.Float2);
        var dimensions = g.Constant(new Vector2(options.Width, options.Height)); var offset = g.Constant(options.NominalOffsetUv);
        ShaderExpr<ShaderFloat2>? baseIndex = null;
        if (options.ReuseGatherCoordinates)
        {
            Native(g, "gridSplatBaseIndex", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
                "floor(uv*dimensions-float2(0.5)-offset*dimensions)");
            Native(g, "gridSplatIndexFromBase", ShaderValueType.Float2,
                [new("baseIndex", ShaderValueType.Float2), new("delta", ShaderValueType.Float2)], "baseIndex+delta");
            baseIndex = g.Call<ShaderFloat2>("gridSplatBaseIndex", Source, ShaderValue.From(destinationUv),
                ShaderValue.From(dimensions), ShaderValue.From(offset));
        }
        else
            Native(g, "gridSplatSourceIndex", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("delta", ShaderValueType.Float2)],
                "floor(uv*dimensions-float2(0.5)-offset*dimensions)+delta");
        Native(g, "gridSplatInside", ShaderValueType.Bool,
            [new("index", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)],
            "all(index>=0.0)&&all(index<dimensions)");
        Native(g, "gridSplatReadIndex", ShaderValueType.Float2,
            [new("index", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)],
            "clamp(index,float2(0.0),dimensions-float2(1.0))");
        if (options.Filter == GridSplatFilter.NormalizedQuadratic) QuadraticContribution(g); else Native(g, "gridSplatContribution", ShaderValueType.Float,
            [new("record", ShaderValueType.Float4), new("index", ShaderValueType.Float2), new("uv", ShaderValueType.Float2),
                new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("bound", ShaderValueType.Float), new("maximumMass", ShaderValueType.Float)],
            "(" + Finite("record") + "&&record.z>=0.0&&record.z<=maximumMass&&(record.w==0.0||record.w==1.0)"
            + "&&all(abs((record.xy-(index+float2(0.5))/dimensions-offset)*dimensions)<=bound+0.0001)?"
            + "record.z*record.w*max(0.0,1.0-abs((record.x-uv.x)*dimensions.x))*max(0.0,1.0-abs((record.y-uv.y)*dimensions.y)):" + Invalid + ")");
        var bound = g.Constant((float)options.MaximumResidualCells); var maximum = g.Constant(options.MaximumMass);
        var values = new List<ShaderExpr<ShaderFloat>>(); int radius = options.MaximumResidualCells + 1;
        for (int y = -radius; y <= radius; y++) for (int x = -radius; x <= radius; x++)
        {
            var index = baseIndex is { } common
                ? g.Call<ShaderFloat2>("gridSplatIndexFromBase", Source, ShaderValue.From(common), ShaderValue.From(g.Constant(new Vector2(x, y))))
                : g.Call<ShaderFloat2>("gridSplatSourceIndex", Source, ShaderValue.From(destinationUv), ShaderValue.From(dimensions),
                    ShaderValue.From(offset), ShaderValue.From(g.Constant(new Vector2(x, y))));
            var inside = g.Call<ShaderBool>("gridSplatInside", Source, ShaderValue.From(index), ShaderValue.From(dimensions));
            // Keep each read in bounds without creating hundreds of successive GPU control-flow blocks.
            // The real record is checked eagerly; the virtual candidate contributes zero outside the domain.
            var readIndex = g.Call<ShaderFloat2>("gridSplatReadIndex", Source, ShaderValue.From(index), ShaderValue.From(dimensions));
            var record = g.LoadBufferTexel(mapping, readIndex, Source);
            var contribution = g.Call<ShaderFloat>(options.Filter == GridSplatFilter.NormalizedQuadratic ? "gridSplatQuadraticContribution" : "gridSplatContribution", Source, ShaderValue.From(record), ShaderValue.From(readIndex),
                ShaderValue.From(destinationUv), ShaderValue.From(dimensions), ShaderValue.From(offset), ShaderValue.From(bound), ShaderValue.From(maximum));
            values.Add(g.Select(inside, contribution, g.Constant(0f), Source));
        }
        // A balanced tree bounds compiler expression depth even for the maximum gather window.
        // Source order is deterministic; the odd last value advances without an extra zero add.
        while (values.Count > 1)
        {
            var next = new List<ShaderExpr<ShaderFloat>>((values.Count + 1) / 2);
            for (int i = 0; i < values.Count; i += 2)
                next.Add(i + 1 < values.Count ? g.Add(values[i], values[i + 1], Source) : values[i]);
            values = next;
        }
        return g.Multiply(values[0], g.Constant(options.MassToDensity), Source);
    }

    /// <summary>Sample destination density at an explicitly supplied destination-domain UV. Outside the
    /// finite destination returns zero, rather than clamping its last bright texel. Linear filtering is visual
    /// reconstruction; it does not change the discrete mass deposited by the Compute pass.</summary>
    public static ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, GridSplatComposition source,
        ShaderExpr<ShaderFloat2> destinationUv, string bindingName = "gridSplatDensity", TextureFilter filter = TextureFilter.Linear)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Material or RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("GRID_SPLAT_SAMPLE_STAGE");
        if (filter is not (TextureFilter.Nearest or TextureFilter.Linear)) throw new RenderContractException("GRID_SPLAT_SAMPLE_FILTER");
        var g = shader.Graph; Require(g, destinationUv, ShaderValueType.Float2);
        var record = g.Sample(shader.Buffer(bindingName, source.Density, filter), destinationUv, g.Constant(0f));
        Native(g, "gridSplatSampleDensity", ShaderValueType.Float,
            [new("record", ShaderValueType.Float4), new("uv", ShaderValueType.Float2), new("maximum", ShaderValueType.Float)],
            "(" + Finite("uv") + "&&" + Finite("record.x") + "&&record.x>=0.0&&record.x<=maximum?"
            + "(all(uv>=0.0)&&all(uv<1.0)?record.x:0.0):" + Invalid + ")", fragment: true);
        var density = g.Call<ShaderFloat>("gridSplatSampleDensity", Source, ShaderValue.From(record), ShaderValue.From(destinationUv),
            ShaderValue.From(g.Constant(source.Options.MaximumDensity)));
        // Checked arithmetic makes the guard observable before an author's min/max can mask NaN.
        return g.Divide(density, g.Constant(1f), Source);
    }

    /// <summary>Independent full-source CPU deposit oracle. It visits every source and deposits to up to
    /// four destination cells, rather than using the GPU's bounded gather window. Cell sums are accumulated in
    /// double and converted once. Input arrays are copied by the caller's enumeration; no mutable state is retained.</summary>
    public static float[] Evaluate(IReadOnlyList<GridSplatPoint> points, GridSplatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(points); options ??= new(); options.Validate();
        if (points.Count != options.Width * options.Height) throw new RenderContractException("GRID_SPLAT_POINT_COUNT");
        var sum = new double[points.Count];
        for (int sy = 0; sy < options.Height; sy++) for (int sx = 0; sx < options.Width; sx++)
        {
            var point = points[sy * options.Width + sx];
            double ux = ((double)sx + .5) / options.Width, uy = ((double)sy + .5) / options.Height;
            if (!float.IsFinite(point.TargetUv.X) || !float.IsFinite(point.TargetUv.Y)
                || !float.IsFinite(point.Mass) || point.Mass < 0 || point.Mass > options.MaximumMass
                || Math.Abs((point.TargetUv.X - ux - options.NominalOffsetUv.X) * options.Width) > options.MaximumResidualCells + .0001
                || Math.Abs((point.TargetUv.Y - uy - options.NominalOffsetUv.Y) * options.Height) > options.MaximumResidualCells + .0001)
                throw new RenderContractException("GRID_SPLAT_POINT");
            if (!point.Enabled) continue;
            double tx = point.TargetUv.X * (double)options.Width - .5, ty = point.TargetUv.Y * (double)options.Height - .5;
            int ix = (int)Math.Floor(tx), iy = (int)Math.Floor(ty);
            for (int dy = 0; dy <= 1; dy++) for (int dx = 0; dx <= 1; dx++)
            {
                int x = ix + dx, y = iy + dy;
                if (x < 0 || y < 0 || x >= options.Width || y >= options.Height) continue;
                sum[y * options.Width + x] += options.Filter == GridSplatFilter.NormalizedQuadratic ? point.Mass * QuadraticWeight(tx - x) * QuadraticWeight(ty - y) : point.Mass * Math.Max(0, 1 - Math.Abs(tx - x)) * Math.Max(0, 1 - Math.Abs(ty - y));
            }
        }
        return sum.Select(v => (float)(v * options.MassToDensity)).ToArray();
    }
}

/// <summary>Explicit finite source-point reconstruction. Both modes have nonnegative unit mass
/// over their four neighbours. Quadratic changes the barycentric first moment and is a visual filter.</summary>
public enum GridSplatFilter { LinearTent, NormalizedQuadratic }

// Keep new declarations below the legacy authoring implementation: existing caller source-line
// metadata is part of the old Shader IR, so inserting options above those calls would change its hash.
public sealed partial record GridSplatOptions
{
    public GridSplatFilter Filter { get; init; } = GridSplatFilter.LinearTent;
}

public static partial class GridSplatAuthoring
{
    private static double QuadraticWeight(double distance)
    {
        double r = Math.Min(Math.Abs(distance), 1), a = 1 - r;
        return a * a / (a * a + r * r);
    }
    private static void QuadraticContribution(ShaderGraphBuilder g)
    {
        // For r in [0,1], (1-r)^2+r^2 >= 1/2. The denominator cannot be zero.
        // Clamp only the footprint distance, never target coordinates or source mass.
        string Weight(string axis)
        {
            string distance = "abs((record." + axis + "-uv." + axis + ")*dimensions." + axis + ")";
            string a = "pow(max(0.0,1.0-" + distance + "),2.0)", r = "pow(min(1.0," + distance + "),2.0)";
            return "(" + a + "/(" + a + "+" + r + "))";
        }
        Native(g, "gridSplatQuadraticContribution", ShaderValueType.Float,
            [new("record", ShaderValueType.Float4), new("index", ShaderValueType.Float2), new("uv", ShaderValueType.Float2),
                new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("bound", ShaderValueType.Float), new("maximumMass", ShaderValueType.Float)],
            "(" + Finite("record") + "&&record.z>=0.0&&record.z<=maximumMass&&(record.w==0.0||record.w==1.0)"
            + "&&all(abs((record.xy-(index+float2(0.5))/dimensions-offset)*dimensions)<=bound+0.0001)?"
            + "(record.w==0.0||!all(abs((record.xy-uv)*dimensions)<1.0)?0.0:record.z*" + Weight("x") + "*" + Weight("y") + "):" + Invalid + ")");
    }
}
