using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>RelativeSourceCellFlux uses mass 1 for one unit source-cell flux; same-area density is 1.
/// IntegratedWorldFlux uses integrated flux and divides it by the tile's world cell area.</summary>
public enum GridSplatMassUnits { RelativeSourceCellFlux, IntegratedWorldFlux }

/// <summary>One fixed X/Z world domain. Source and destination use the same pixel grid and cell area.
/// Residual bounds and offsets are local to this tile, never to the packed atlas.</summary>
public sealed record GridSplatTileOptions
{
    public int Width { get; init; } = 128;
    public int Height { get; init; } = 128;
    public Vector2 Origin { get; init; } = new(-8);
    public Vector2 Size { get; init; } = new(16);
    public Vector2 NominalOffsetUv { get; init; }
    public int MaximumResidualCells { get; init; } = 8;
    public float MaximumMass { get; init; } = 1;
    public float MassToDensity { get; init; } = 1;
    public GridSplatMassUnits Units { get; init; } = GridSplatMassUnits.RelativeSourceCellFlux;
    public GridSplatFilter Filter { get; init; } = GridSplatFilter.LinearTent;
    public Vector2 WorldCellSize => Size / new Vector2(Width, Height);
    public float WorldCellArea => Size.X * Size.Y / ((float)Width * Height);
    public float DensityScale => MassToDensity * (Units == GridSplatMassUnits.IntegratedWorldFlux ? 1 / WorldCellArea : 1);
    public int CandidateReadCount => (2 * MaximumResidualCells + 3) * (2 * MaximumResidualCells + 3);
    public float MaximumDensity => CandidateReadCount * MaximumMass * DensityScale;
    public void Validate()
    {
        if (Width is < 8 or > 256 || Height is < 8 or > 256 || MaximumResidualCells is < 0 or > 16
            || !float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || MathF.Abs(Origin.X) > 1000000 || MathF.Abs(Origin.Y) > 1000000
            || !float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is < .001f or > 100000 || Size.Y is < .001f or > 100000
            || MathF.Abs(Origin.X + Size.X) > 1000000 || MathF.Abs(Origin.Y + Size.Y) > 1000000
            || !float.IsFinite(NominalOffsetUv.X) || !float.IsFinite(NominalOffsetUv.Y)
            || MathF.Abs(NominalOffsetUv.X) > 1 || MathF.Abs(NominalOffsetUv.Y) > 1
            || !float.IsFinite(MaximumMass) || MaximumMass is <= 0 or > 1024
            || !float.IsFinite(MassToDensity) || MassToDensity is < 0 or > 10000 || !Enum.IsDefined(Units) || !Enum.IsDefined(Filter)
            || !float.IsFinite(WorldCellArea) || WorldCellArea <= 0 || !float.IsFinite(DensityScale)
            || !float.IsFinite(MaximumDensity)) throw new RenderContractException("GRID_TILED_TILE_OPTIONS");
    }
}

/// <summary>Two independent equal-pixel tiles packed side by side. Near lies completely inside Coarse.
/// The density fields are alternative resolutions of the same quantity, not additive flux sources.</summary>
public sealed record GridTiledOptions
{
    public GridSplatTileOptions Coarse { get; init; } = new();
    public GridSplatTileOptions Near { get; init; } = new() { Origin = new(-4), Size = new(8), MaximumResidualCells = 16 };
    public float NearBlendWidth { get; init; } = .5f;
    public RenderResourceLifetime MappingLifetime { get; init; } = RenderResourceLifetime.Retained;
    public RenderResourceLifetime DensityLifetime { get; init; } = RenderResourceLifetime.Retained;
    public RenderBufferFormat DensityFormat { get; init; } = RenderBufferFormat.Rgba32Float;
    public RenderBufferExtent Extent => new(Coarse.Width * 2, Coarse.Height);
    public long LogicalBufferBytes => (long)Extent.Width * Extent.Height * (16 + 4 * (int)DensityFormat);
    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Coarse); ArgumentNullException.ThrowIfNull(Near);
        Coarse.Validate(); Near.Validate();
        if (Coarse.Width != Near.Width || Coarse.Height != Near.Height
            || Near.Origin.X < Coarse.Origin.X || Near.Origin.Y < Coarse.Origin.Y
            || Near.Origin.X + Near.Size.X > Coarse.Origin.X + Coarse.Size.X
            || Near.Origin.Y + Near.Size.Y > Coarse.Origin.Y + Coarse.Size.Y
            || !float.IsFinite(NearBlendWidth) || NearBlendWidth <= 0 || NearBlendWidth > MathF.Min(Near.Size.X, Near.Size.Y) * .5f
            || Coarse.Units != Near.Units || Coarse.MassToDensity != Near.MassToDensity
            || !Enum.IsDefined(MappingLifetime) || !Enum.IsDefined(DensityLifetime)
            || DensityFormat is not (RenderBufferFormat.R32Float or RenderBufferFormat.Rgba32Float))
            throw new RenderContractException("GRID_TILED_OPTIONS");
    }
}

/// <summary>Runtime tile selection for one authored callback. Every UV is local to the selected tile.
/// Domain vectors, cell measures and offset have numerical meaning None; callers construct WorldPosition explicitly.</summary>
public readonly record struct ShaderGridSplatTileContext(ShaderExpr<ShaderFloat2> SourceUv,
    ShaderExpr<ShaderBool> IsNear, ShaderExpr<ShaderFloat> TileIndex, ShaderExpr<ShaderFloat2> WorldOrigin,
    ShaderExpr<ShaderFloat2> WorldSize, ShaderExpr<ShaderFloat2> WorldCellSize,
    ShaderExpr<ShaderFloat> WorldCellArea, ShaderExpr<ShaderFloat2> NominalOffsetUv);
public delegate ShaderGridSplatPoint GridTiledSource(RenderShaderBuilder shader, ShaderGridSplatTileContext source);

/// <summary>One mapping atlas and one density atlas, each produced by one Compute Pass. No camera,
/// History, private producer, hidden texture or cross-tile deposition is introduced.</summary>
public sealed class GridTiledComposition
{
    public GridTiledOptions Options { get; }
    public RenderStorageBuffer Mapping { get; }
    public RenderStorageBuffer Density { get; }
    public RenderShaderDefinition MappingShader { get; }
    public RenderShaderDefinition DensityShader { get; }
    public string MappingPassId { get; }
    public string DensityPassId { get; }
    internal GridTiledComposition(GridTiledOptions options, RenderStorageBuffer mapping, RenderStorageBuffer density,
        RenderShaderDefinition mappingShader, RenderShaderDefinition densityShader, string mappingPassId, string densityPassId)
    { Options = options; Mapping = mapping; Density = density; MappingShader = mappingShader; DensityShader = densityShader;
        MappingPassId = mappingPassId; DensityPassId = densityPassId; }
    /// <summary>Declare one same-owner sampler and reuse this binding for both tile reads and repeated samples.</summary>
    public GridTiledDensityBinding Bind(RenderShaderBuilder shader, string bindingName = "gridTiledDensity", TextureFilter filter = TextureFilter.Linear)
        => GridSplatAuthoring.BindTiledDensity(shader, this, bindingName, filter);
}

/// <summary>Explicit shared sampler. SampleBlended adds only one density-validation/blend Native;
/// SampleWorld additionally declares one reusable World-to-local-UV Native.</summary>
public sealed class GridTiledDensityBinding
{
    internal RenderShaderBuilder Shader { get; }
    internal ShaderSampled2D Sampler { get; }
    public GridTiledComposition Source { get; }
    internal GridTiledDensityBinding(RenderShaderBuilder shader, ShaderSampled2D sampler, GridTiledComposition source)
    { Shader = shader; Sampler = sampler; Source = source; }
    public ShaderExpr<ShaderFloat> SampleBlended(ShaderExpr<ShaderFloat2> coarseUv, ShaderExpr<ShaderFloat2> nearUv)
        => GridSplatAuthoring.SampleTiledBlended(this, coarseUv, nearUv);
    public ShaderExpr<ShaderFloat> SampleWorld(ShaderExpr<ShaderFloat3> worldPosition)
        => GridSplatAuthoring.SampleTiledWorld(this, worldPosition);
}

public static partial class GridSplatAuthoring
{
    private static void TiledSelection(ShaderGraphBuilder g, bool includeCoarse = false)
    {
        Native(g, "gridTiledNear", ShaderValueType.Bool, [new("uv", ShaderValueType.Float2)], "uv.x>=0.5");
        if (includeCoarse) Native(g, "gridTiledCoarse", ShaderValueType.Bool, [new("uv", ShaderValueType.Float2)], "uv.x<0.5");
        Native(g, "gridTiledLocalUv", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("near", ShaderValueType.Bool)],
            "float2(uv.x*2.0-(near?1.0:0.0),uv.y)");
    }

    /// <summary>Author the source callback exactly once with runtime tile expressions. Its resource bindings
    /// are shared. Both fixed gather sizes use scoped FoldRange, so Coarse never executes Near's extra reads.</summary>
    public static GridTiledComposition BuildTiled(RenderAuthoringComposer composer, string id, GridTiledSource source,
        GridTiledOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        options ??= new(); options.Validate(); Id(id);
        var mapping = composer.Resources.StorageBuffer(id + "-map", options.Extent, lifetime: options.MappingLifetime);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        g.OutlineComputeValidation(); g.ReuseComputeConstantProofs();
        var uv = g.Input<ShaderFloat2>("uv"); TiledSelection(g);
        var near = g.Call<ShaderBool>("gridTiledNear", Source, ShaderValue.From(uv));
        var local = g.Call<ShaderFloat2>("gridTiledLocalUv", Source, ShaderValue.From(uv), ShaderValue.From(near));
        ShaderExpr<ShaderFloat2> Choose(Vector2 coarse, Vector2 detail) => g.Select(near, g.Constant(detail), g.Constant(coarse), Source);
        ShaderExpr<ShaderFloat> ChooseScalar(float coarse, float detail) => g.Select(near, g.Constant(detail), g.Constant(coarse), Source);
        var context = new ShaderGridSplatTileContext(local, near, ChooseScalar(0, 1), Choose(options.Coarse.Origin, options.Near.Origin),
            Choose(options.Coarse.Size, options.Near.Size), Choose(options.Coarse.WorldCellSize, options.Near.WorldCellSize),
            ChooseScalar(options.Coarse.WorldCellArea, options.Near.WorldCellArea), Choose(options.Coarse.NominalOffsetUv, options.Near.NominalOffsetUv));
        var point = source(b, context);
        var definition = b.Build("gridTiledMappingMain", PackTiled(b, context, point, options));
        composer.Compute(id + "-map", mapping, definition);

        var density = composer.Resources.StorageBuffer(id + "-density", options.Extent,
            lifetime: options.DensityLifetime, format: options.DensityFormat);
        var d = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = d.Graph;
        dg.OutlineComputeValidation(); dg.ReuseComputeConstantProofs();
        var duv = dg.Input<ShaderFloat2>("uv"); TiledSelection(dg, includeCoarse: true);
        var dnear = dg.Call<ShaderBool>("gridTiledNear", Source, ShaderValue.From(duv));
        var dcoarse = dg.Call<ShaderBool>("gridTiledCoarse", Source, ShaderValue.From(duv));
        var dlocal = dg.Call<ShaderFloat2>("gridTiledLocalUv", Source, ShaderValue.From(duv), ShaderValue.From(dnear));
        var sampler = d.Buffer("gridTiledMapping", mapping, TextureFilter.Nearest);
        var zero = dg.Constant(0f);
        var coarseMass = dg.When(dcoarse, zero, () => AccumulateTiled(d, sampler, dlocal, options.Coarse, 0), Source);
        var nearMass = dg.When(dnear, zero, () => AccumulateTiled(d, sampler, dlocal, options.Near, 1), Source);
        Native(dg, "gridTiledDensityRecord", ShaderValueType.Float4, [new("v", ShaderValueType.Float)], "float4(v,0.0,0.0,0.0)");
        var densityDefinition = d.Build("gridTiledDensityMain", dg.Call<ShaderFloat4>("gridTiledDensityRecord", Source,
            ShaderValue.From(dg.Add(coarseMass, nearMass, Source))));
        composer.Compute(id + "-density", density, densityDefinition);
        return new(options, mapping, density, definition, densityDefinition, "user-" + id + "-map", "user-" + id + "-density");
    }

    /// <summary>Validate the entire selected source record even when Enabled=false. Atlas coordinates are
    /// never stored in the record: target coordinates and residual limits remain local to that source tile.</summary>
    public static ShaderExpr<ShaderFloat4> PackTiled(RenderShaderBuilder shader, ShaderGridSplatTileContext context,
        ShaderGridSplatPoint point, GridTiledOptions options)
    {
        Compute(shader); ArgumentNullException.ThrowIfNull(options); options.Validate(); var g = shader.Graph;
        Require(g, context.SourceUv, ShaderValueType.Float2); Require(g, context.IsNear, ShaderValueType.Bool);
        Require(g, point.TargetUv, ShaderValueType.Float2); Require(g, point.Mass, ShaderValueType.Float); Require(g, point.Enabled, ShaderValueType.Bool);
        // Pack retains the legacy record guard and same-centre requirement, with a new explicit R16 option.
        Native(g, "gridTiledMappingRecord", ShaderValueType.Float4,
            [new("sourceUv", ShaderValueType.Float2), new("targetUv", ShaderValueType.Float2), new("mass", ShaderValueType.Float),
                new("enabled", ShaderValueType.Bool), new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2),
                new("bound", ShaderValueType.Float), new("maximumMass", ShaderValueType.Float)],
            "(" + Finite("sourceUv") + "&&all(sourceUv>=0.0)&&all(sourceUv<1.0)"
            + "&&all(abs(sourceUv*dimensions-float2(0.5)-floor(sourceUv*dimensions))<=0.0001)&&" + Finite("targetUv")
            + "&&all(abs((targetUv-sourceUv-offset)*dimensions)<=bound+0.0001)&&" + Finite("mass")
            + "&&mass>=0.0&&mass<=maximumMass?float4(targetUv,mass,enabled?1.0:0.0):float4(" + Invalid + "))");
        var offset = g.Select(context.IsNear, g.Constant(options.Near.NominalOffsetUv), g.Constant(options.Coarse.NominalOffsetUv), Source);
        var bound = g.Select(context.IsNear, g.Constant((float)options.Near.MaximumResidualCells), g.Constant((float)options.Coarse.MaximumResidualCells), Source);
        var maximum = g.Select(context.IsNear, g.Constant(options.Near.MaximumMass), g.Constant(options.Coarse.MaximumMass), Source);
        return g.Call<ShaderFloat4>("gridTiledMappingRecord", Source, ShaderValue.From(context.SourceUv), ShaderValue.From(point.TargetUv),
            ShaderValue.From(point.Mass), ShaderValue.From(point.Enabled), ShaderValue.From(g.Constant(new Vector2(options.Coarse.Width, options.Coarse.Height))),
            ShaderValue.From(offset), ShaderValue.From(bound), ShaderValue.From(maximum));
    }

    private static ShaderExpr<ShaderFloat> AccumulateTiled(RenderShaderBuilder b, ShaderSampled2D mapping,
        ShaderExpr<ShaderFloat2> uv, GridSplatTileOptions tile, int tileIndex)
    {
        var g = b.Graph; var dimensions = g.Constant(new Vector2(tile.Width, tile.Height)); var offset = g.Constant(tile.NominalOffsetUv);
        Native(g, "gridTiledGatherBase", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "floor(uv*dimensions-float2(0.5)-offset*dimensions)");
        Native(g, "gridTiledGatherIndex", ShaderValueType.Float2,
            [new("baseIndex", ShaderValueType.Float2), new("i", ShaderValueType.Float), new("side", ShaderValueType.Float), new("radius", ShaderValueType.Float)],
            "baseIndex+float2(i-floor((i+0.25)/side)*side,floor((i+0.25)/side))-radius");
        Native(g, "gridTiledInside", ShaderValueType.Bool,
            [new("index", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)], "all(index>=0.0)&&all(index<dimensions)");
        Native(g, "gridTiledReadIndex", ShaderValueType.Float2,
            [new("index", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)], "clamp(index,float2(0.0),dimensions-float2(1.0))");
        TiledContribution(g);
        var baseIndex = g.Call<ShaderFloat2>("gridTiledGatherBase", Source, ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(offset));
        int radius = tile.MaximumResidualCells + 1;
        var side = g.Constant((float)(2 * radius + 1)); var radiusValue = g.Constant((float)radius);
        var atlasOffset = g.Constant(new Vector2(tileIndex * tile.Width, 0));
        var bound = g.Constant((float)tile.MaximumResidualCells); var maximum = g.Constant(tile.MaximumMass);
        var filter = g.Constant((float)tile.Filter);
        var result = g.FoldRange(tile.CandidateReadCount, g.Constant(0f), (indexValue, accumulator) =>
        {
            var index = g.Call<ShaderFloat2>("gridTiledGatherIndex", Source, ShaderValue.From(baseIndex),
                ShaderValue.From(indexValue), ShaderValue.From(side), ShaderValue.From(radiusValue));
            var inside = g.Call<ShaderBool>("gridTiledInside", Source, ShaderValue.From(index), ShaderValue.From(dimensions));
            var readIndex = g.Call<ShaderFloat2>("gridTiledReadIndex", Source, ShaderValue.From(index), ShaderValue.From(dimensions));
            var record = g.LoadBufferTexel(mapping, g.Add(readIndex, atlasOffset, Source), Source);
            // Clamped virtual reads still validate a real record. Only their contribution is disabled.
            var value = g.Call<ShaderFloat>("gridTiledContribution", Source, ShaderValue.From(record), ShaderValue.From(readIndex),
                ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(offset), ShaderValue.From(bound), ShaderValue.From(maximum), ShaderValue.From(filter));
            return g.Add(accumulator, g.Select(inside, value, g.Constant(0f), Source), Source);
        }, Source);
        return g.Multiply(result, g.Constant(tile.DensityScale), Source);
    }

    private static void TiledContribution(ShaderGraphBuilder g)
    {
        static string Linear(string axis) => "max(0.0,1.0-abs((record." + axis + "-uv." + axis + ")*dimensions." + axis + "))";
        static string Quadratic(string axis)
        {
            string distance = "abs((record." + axis + "-uv." + axis + ")*dimensions." + axis + ")";
            string a = "pow(max(0.0,1.0-" + distance + "),2.0)", r = "pow(min(1.0," + distance + "),2.0)";
            return "(" + a + "/(" + a + "+" + r + "))";
        }
        Native(g, "gridTiledContribution", ShaderValueType.Float,
            [new("record", ShaderValueType.Float4), new("index", ShaderValueType.Float2), new("uv", ShaderValueType.Float2),
                new("dimensions", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("bound", ShaderValueType.Float),
                new("maximumMass", ShaderValueType.Float), new("filter", ShaderValueType.Float)],
            "(" + Finite("record") + "&&record.z>=0.0&&record.z<=maximumMass&&(record.w==0.0||record.w==1.0)"
            + "&&all(abs((record.xy-(index+float2(0.5))/dimensions-offset)*dimensions)<=bound+0.0001)?"
            + "(record.w==0.0||!all(abs((record.xy-uv)*dimensions)<1.0)?0.0:record.z*(filter==0.0?"
            + Linear("x") + "*" + Linear("y") + ":" + Quadratic("x") + "*" + Quadratic("y") + ")):" + Invalid + ")");
    }

    public static GridTiledDensityBinding BindTiledDensity(RenderShaderBuilder shader, GridTiledComposition source,
        string bindingName = "gridTiledDensity", TextureFilter filter = TextureFilter.Linear)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Material or RenderShaderKind.Color or RenderShaderKind.Compute))
            throw new RenderContractException("GRID_TILED_SAMPLE_STAGE");
        if (filter is not (TextureFilter.Nearest or TextureFilter.Linear)) throw new RenderContractException("GRID_TILED_SAMPLE_FILTER");
        if (shader.Kind == RenderShaderKind.Material && source.Density.Format != RenderBufferFormat.Rgba32Float)
            throw new RenderContractException("GRID_TILED_MATERIAL_FORMAT");
        // Preserve finite/division observations before tile-local coordinate clamping.
        // The verified compiler's inline form lost overflow rejection in an actual
        // dynamic-UV candidate; this new tiled contract requires guarded function calls.
        if (shader.Kind is RenderShaderKind.Color or RenderShaderKind.Compute)
            shader.Graph.OutlineComputeValidation();
        return new(shader, shader.Buffer(bindingName, source.Density, filter, TextureAddress.Clamp), source);
    }

    private static ShaderExpr<ShaderFloat4> ReadTiledDensity(GridTiledDensityBinding binding, int tile, ShaderExpr<ShaderFloat2> localUv)
    {
        var g = binding.Shader.Graph; Require(g, localUv, ShaderValueType.Float2);
        var options = binding.Source.Options; var dimensions = new Vector2(options.Coarse.Width, options.Coarse.Height);
        // Validate before Min/Max: neither invalid UV nor inactive pixels may be hidden by the clamp.
        var checkedUv = g.Divide(localUv, g.Constant(Vector2.One), Source);
        var clamped = g.Min(g.Max(checkedUv, g.Constant(new Vector2(.5f) / dimensions)), g.Constant(Vector2.One - new Vector2(.5f) / dimensions), Source);
        var atlasUv = g.Divide(g.Add(g.Multiply(clamped, g.Constant(dimensions), Source), g.Constant(new Vector2(tile * options.Coarse.Width, 0)), Source),
            g.Constant(new Vector2(options.Extent.Width, options.Extent.Height)), Source);
        return g.Sample(binding.Sampler, atlasUv, g.Constant(0f), Source);
    }

    /// <summary>Independent normalized UVs into Coarse and Near, normally derived from the same World point.
    /// The same sampler is used twice. Tile centres are clamped separately, and coverage selects zero outside Coarse.</summary>
    public static ShaderExpr<ShaderFloat> SampleTiledBlended(GridTiledDensityBinding binding,
        ShaderExpr<ShaderFloat2> coarseUv, ShaderExpr<ShaderFloat2> nearUv)
    {
        ArgumentNullException.ThrowIfNull(binding); var g = binding.Shader.Graph; var o = binding.Source.Options;
        var coarse = ReadTiledDensity(binding, 0, coarseUv); var near = ReadTiledDensity(binding, 1, nearUv);
        Native(g, "gridTiledSampleBlendDensity", ShaderValueType.Float,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("uv", ShaderValueType.Float2),
                new("nu", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("maximum", ShaderValueType.Float2), new("blend", ShaderValueType.Float)],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("uv") + "&&" + Finite("nu")
            + "&&a.x>=0.0&&a.x<=maximum.x&&b.x>=0.0&&b.x<=maximum.y&&all(a.yzw==0.0)&&all(b.yzw==0.0)?"
            + "(all(uv>=0.0)&&all(uv<1.0)?lerp(a.x,b.x,smoothstep(0.0,blend,"
            + "min(min(nu.x*size.x,nu.y*size.y),min((1.0-nu.x)*size.x,(1.0-nu.y)*size.y)))):0.0):" + Invalid + ")", fragment: true);
        var result = g.Call<ShaderFloat>("gridTiledSampleBlendDensity", Source, ShaderValue.From(coarse), ShaderValue.From(near),
            ShaderValue.From(coarseUv), ShaderValue.From(nearUv), ShaderValue.From(g.Constant(o.Near.Size)),
            ShaderValue.From(g.Constant(new Vector2(o.Coarse.MaximumDensity, o.Near.MaximumDensity))), ShaderValue.From(g.Constant(o.NearBlendWidth)));
        return g.Divide(result, g.Constant(1f), Source);
    }

    public static ShaderExpr<ShaderFloat> SampleTiledWorld(GridTiledDensityBinding binding, ShaderExpr<ShaderFloat3> worldPosition)
    {
        ArgumentNullException.ThrowIfNull(binding); var g = binding.Shader.Graph;
        if (!ReferenceEquals(worldPosition.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Tiled world position must belong to the sampler's builder.");
        Native(g, "gridTiledWorldUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("o", ShaderValueType.Float2), new("s", ShaderValueType.Float2)],
            "(" + Finite("p") + "&&all(abs(p)<=1000000.0)?(p.xz-o)/s:float2(" + Invalid + "))", fragment: true);
        ShaderExpr<ShaderFloat2> Uv(GridSplatTileOptions tile) => g.Call<ShaderFloat2>("gridTiledWorldUv", Source,
            ShaderValue.From(worldPosition), ShaderValue.From(g.Constant(tile.Origin)), ShaderValue.From(g.Constant(tile.Size)));
        return SampleTiledBlended(binding, Uv(binding.Source.Options.Coarse), Uv(binding.Source.Options.Near));
    }

    /// <summary>Independent CPU full-source scatter into two local grids. Sources never deposit into the
    /// adjacent atlas tile. Boundary flux is discarded and the supplied mass units are converted explicitly.</summary>
    public static float[] EvaluateTiled(IReadOnlyList<GridSplatPoint> coarsePoints, IReadOnlyList<GridSplatPoint> nearPoints, GridTiledOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(coarsePoints); ArgumentNullException.ThrowIfNull(nearPoints);
        options ??= new(); options.Validate();
        var coarse = EvaluateTile(coarsePoints, options.Coarse); var near = EvaluateTile(nearPoints, options.Near);
        var atlas = new float[options.Extent.Width * options.Extent.Height];
        for (int row = 0; row < options.Coarse.Height; row++)
        {
            coarse.AsSpan(row * options.Coarse.Width, options.Coarse.Width).CopyTo(atlas.AsSpan(row * options.Extent.Width, options.Coarse.Width));
            near.AsSpan(row * options.Near.Width, options.Near.Width).CopyTo(atlas.AsSpan(row * options.Extent.Width + options.Coarse.Width, options.Near.Width));
        }
        return atlas;
    }

    private static float[] EvaluateTile(IReadOnlyList<GridSplatPoint> points, GridSplatTileOptions tile)
    {
        if (points.Count != tile.Width * tile.Height) throw new RenderContractException("GRID_TILED_POINT_COUNT");
        var sum = new double[points.Count];
        for (int sy = 0; sy < tile.Height; sy++) for (int sx = 0; sx < tile.Width; sx++)
        {
            var point = points[sy * tile.Width + sx]; double ux = ((double)sx + .5) / tile.Width, uy = ((double)sy + .5) / tile.Height;
            if (!float.IsFinite(point.TargetUv.X) || !float.IsFinite(point.TargetUv.Y) || !float.IsFinite(point.Mass)
                || point.Mass < 0 || point.Mass > tile.MaximumMass
                || Math.Abs((point.TargetUv.X - ux - tile.NominalOffsetUv.X) * tile.Width) > tile.MaximumResidualCells + .0001
                || Math.Abs((point.TargetUv.Y - uy - tile.NominalOffsetUv.Y) * tile.Height) > tile.MaximumResidualCells + .0001)
                throw new RenderContractException("GRID_TILED_POINT");
            if (!point.Enabled) continue;
            double tx = point.TargetUv.X * (double)tile.Width - .5, ty = point.TargetUv.Y * (double)tile.Height - .5;
            int ix = (int)Math.Floor(tx), iy = (int)Math.Floor(ty);
            for (int dy = 0; dy <= 1; dy++) for (int dx = 0; dx <= 1; dx++)
            {
                int x = ix + dx, y = iy + dy;
                if (x < 0 || y < 0 || x >= tile.Width || y >= tile.Height) continue;
                double Weight(double r) => tile.Filter == GridSplatFilter.NormalizedQuadratic ? QuadraticWeight(r) : Math.Max(0, 1 - Math.Abs(r));
                sum[y * tile.Width + x] += point.Mass * Weight(tx - x) * Weight(ty - y);
            }
        }
        return sum.Select(v => (float)(v * tile.DensityScale)).ToArray();
    }
}
