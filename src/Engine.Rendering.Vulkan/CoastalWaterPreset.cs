using Engine.Rendering;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

/// <summary>The ordinary, inspectable temporal FFT and generated geometry produced by the coastal recipe.</summary>
public sealed record CoastalGeometryComposition(OceanFftTemporalFieldComposition Waves, OceanGeometryComposition Geometry)
{
    private sealed record ContactInputs(
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient)> Terrain,
        CoastalRunupOptions? Runup, WaterFilmOptions? Film);
    // The recipe is associated with its waves rather than stored in the positional record,
    // preserving the record's existing constructor, equality and deconstruction semantics.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<OceanFftTemporalFieldComposition, ContactInputs> Contacts = new();
    internal static void Register(OceanFftTemporalFieldComposition waves,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient)> terrain,
        CoastalRunupOptions? runup, WaterFilmOptions? film) => Contacts.Add(waves, new(terrain, runup, film));

    /// <summary>Read the recipe's runup contact and flow at an explicit FFT parameter UV and world position.
    /// The caller supplies the same source parameter and corresponding world position as the geometry;
    /// no inversion of choppy displacement or instance transform is implied. A composition constructed
    /// without BuildGeometry's recipe reports COASTAL_CONTACT_RECIPE_REQUIRED.</summary>
    public ShaderCoastalRunupSample SampleContact(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> sourceUv,
        ShaderExpr<ShaderFloat3> worldPosition)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (!Contacts.TryGetValue(Waves, out var inputs)) throw new RenderContractException("COASTAL_CONTACT_RECIPE_REQUIRED");
        var ground = inputs.Terrain(shader, worldPosition);
        var source = Waves.SampleTemporalSurface(shader, sourceUv, "shoreWave");
        return OceanCoastalSurfaceAuthoring.SampleExpressions(shader, source, worldPosition, ground.Height, ground.Gradient,
            inputs.Runup, inputs.Film).Contact;
    }
}

/// <summary>Public convenience composition over the ordinary FFT, runup, film and geometry authoring APIs.
/// The caller owns the static terrain, conservative bounds and world-position correspondence. Source
/// height and tangents must already be absolute world Y and world X/Z derivatives; this helper does not
/// transform geometry or derivatives. No implicit engine pass or hidden replacement is installed.</summary>
public static class CoastalWaterPreset
{
    /// <summary>Map a uniform drawing grid into the same periodic FFT domain while allocating more
    /// vertices between the chosen output bounds. Inputs and outputs are normalized UV breakpoints;
    /// both axes remain continuous, increasing, and preserve endpoints 0 and 1.</summary>
    public static ShaderExpr<ShaderFloat2> WarpGrid(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> uv,
        Vector2 inputLow, Vector2 inputHigh, Vector2 outputLow, Vector2 outputHigh)
    {
        ArgumentNullException.ThrowIfNull(shader);
        static bool Ordered(float a, float b) => float.IsFinite(a) && float.IsFinite(b) && a > 0 && a < b && b < 1;
        if (!Ordered(inputLow.X, inputHigh.X) || !Ordered(inputLow.Y, inputHigh.Y)
            || !Ordered(outputLow.X, outputHigh.X) || !Ordered(outputLow.Y, outputHigh.Y))
            throw new RenderContractException("COASTAL_GRID_WARP_RANGE");
        var g=shader.Graph;
        g.EnsureNative(new("coastalGridWarpAxis", ShaderValueType.Float, ShaderSemantic.None,
            [new("value",ShaderValueType.Float),new("a",ShaderValueType.Float),new("b",ShaderValueType.Float),
             new("c",ShaderValueType.Float),new("d",ShaderValueType.Float)],
            "value<=a?value*c/a:(value<=b?c+(value-a)*(d-c)/(b-a):d+(value-b)*(1.0-d)/(1.0-b))",
            [ShaderStage.Compute], ["float32"]));
        ShaderExpr<ShaderFloat> Axis(int axis, float a, float b, float c, float d) => g.Call<ShaderFloat>("coastalGridWarpAxis",null,
            ShaderValue.From(g.Component(uv,axis)), ShaderValue.From(g.Constant(a)), ShaderValue.From(g.Constant(b)),
            ShaderValue.From(g.Constant(c)), ShaderValue.From(g.Constant(d)));
        return g.Vector2(Axis(0,inputLow.X,inputHigh.X,outputLow.X,outputHigh.X),
            Axis(1,inputLow.Y,inputHigh.Y,outputLow.Y,outputHigh.Y));
    }

    /// <summary>Build accumulated foam from squared FFT slopes on the same periodic domain. The
    /// clamped smoothstep enforces the foam source's [0,1] contract despite float roundoff.</summary>
    public static WaterFoamComposition BuildSlopeFoam(RenderAuthoringComposer composer, OceanFftTemporalFieldComposition waves,
        string id, float minimumSquaredSlope = .001f, float maximumSquaredSlope = .008f,
        WaterFoamOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(waves);
        if (!float.IsFinite(minimumSquaredSlope) || !float.IsFinite(maximumSquaredSlope)
            || minimumSquaredSlope < 0 || maximumSquaredSlope <= minimumSquaredSlope)
            throw new RenderContractException("COASTAL_FOAM_SLOPE_RANGE");
        var settings = waves.Recipe.Settings;
        if (settings.Choppiness != 0) throw new RenderContractException("COASTAL_FOAM_SLOPE_LAYOUT");
        var origin = settings.Origin - new Vector3(settings.Size.X / 2, 0, settings.Size.Y / 2);
        options ??= new WaterFoamOptions { Resolution = settings.Resolution,
            Size = settings.Size, Origin = origin,
            Boundary = WaterFoamBoundary.Repeat, ProductionRate = 1f, DecayRate = 1.25f };
        if (options.Size != settings.Size || options.Origin != origin || options.AxisU != Vector3.UnitX || options.AxisV != Vector3.UnitZ)
            throw new RenderContractException("COASTAL_FOAM_DOMAIN");
        return WaterFoamAuthoring.Build(composer, id, (shader, uv, world) =>
        {
            var g = shader.Graph;
            var gradient = OceanSurfaceTemporalAuthoring.ToWorldHeight(shader, waves.SampleTemporalSurface(shader, uv, "coastalFoamWave")).Gradient;
            var x = g.Component(gradient, 0); var z = g.Component(gradient, 1);
            return g.Saturate(g.Smoothstep(g.Constant(minimumSquaredSlope), g.Constant(maximumSquaredSlope),
                g.Add(g.Multiply(x, x), g.Multiply(z, z))));
        }, options);
    }

    public static CoastalGeometryComposition BuildGeometry(RenderAuthoringComposer composer, OceanFftDefinition ocean,
        string fftId, string meshId, string geometryId, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>> worldPosition,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient)> terrain,
        CoastalRunupOptions? runup = null, WaterFilmOptions? film = null)
        => BuildGeometry(composer, ocean, ocean?.Grid ?? throw new ArgumentNullException(nameof(ocean)), fftId, meshId, geometryId, bounds, worldPosition, terrain, runup, film);

    /// <summary>Choose a drawing grid independently of FFT resolution. It must cover the same
    /// origin and size as the periodic FFT domain; use the same grid for the scene mesh.</summary>
    public static CoastalGeometryComposition BuildGeometry(RenderAuthoringComposer composer, OceanFftDefinition ocean,
        OceanGridDefinition grid, string fftId, string meshId, string geometryId, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>> worldPosition,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient)> terrain,
        CoastalRunupOptions? runup = null, WaterFilmOptions? film = null,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, ShaderExpr<ShaderFloat2>>? parameterUv = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(worldPosition); ArgumentNullException.ThrowIfNull(terrain);
        grid.Validate();
        if (grid.Size != ocean.Grid.Size || grid.Origin != ocean.Grid.Origin)
            throw new RenderContractException("COASTAL_GEOMETRY_GRID_DOMAIN");
        var waves = ocean.ComposeTemporalFields(composer, fftId);
        var geometry = OceanGeometryAuthoring.Build(composer, grid, meshId, geometryId, bounds, (shader, uv) =>
        {
            var source = waves.SampleTemporalSurface(shader, parameterUv is null ? uv : parameterUv(shader, uv), "coastalWave");
            var world = worldPosition(shader, source.Surface.Position);
            var ground = terrain(shader, world);
            return OceanCoastalSurfaceAuthoring.SampleExpressions(shader, source, world, ground.Height, ground.Gradient, runup, film).Surface.Surface;
        });
        CoastalGeometryComposition.Register(waves, terrain, runup, film);
        return new(waves, geometry);
    }
}
