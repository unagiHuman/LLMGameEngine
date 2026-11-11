using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public readonly record struct CoastalRunupTemporalSample(CoastalRunupSample Surface, float HeightRate);
public readonly record struct ShaderCoastalRunupTemporalSample(ShaderCoastalRunupSample Surface, ShaderExpr<ShaderFloat> HeightRate);
public readonly record struct WaterFilmTemporalSurface(WaterFilmSurface Surface, float HeightRate);
public readonly record struct ShaderWaterFilmTemporalSurface(ShaderWaterFilmSurface Surface, ShaderExpr<ShaderFloat> HeightRate);

/// <summary>Height rate is at fixed world XZ over static terrain. Flow remains the existing capped, authored waterline-speed proxy.
/// It is neither phase speed nor the physical velocity of a water particle.</summary>
public static partial class CoastalRunupAuthoring
{
    public static ShaderCoastalRunupTemporalSample SampleTemporalExpressions(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> groundHeight, ShaderExpr<ShaderFloat2> groundGradient,
        ShaderCoastalRunupWave wave, CoastalRunupOptions? options = null)
    {
        options ??= new();
        var sample = SampleExpressions(shader, worldPoint, groundHeight, groundGradient, wave, options);
        OceanSurfaceAuthoring.RequireExpression(shader, wave.HeightRate, ShaderSemantic.None);
        var g = shader.Graph;
        Native(g, "coastalRunupHeightRate", ShaderValueType.Float,
            [F("height"), F("rate"), F("coastWeight"), V4("shape")],
            "(" + Finite("float4(height,rate,coastWeight,shape.x)")
            + "?rate*(1.0-coastWeight+coastWeight*((height-shape.x)*shape.y>-shape.w&&(height-shape.x)*shape.y<shape.z?shape.y:0.0)):" + Invalid + ")");
        var rate = g.Call<ShaderFloat>("coastalRunupHeightRate", Source, ShaderValue.From(wave.Height), ShaderValue.From(wave.HeightRate),
            ShaderValue.From(sample.CoastalWeight), ShaderValue.From(g.Constant(new Vector4(options.MeanWaterHeight,
                options.RunupGain, options.MaximumRunupHeight, options.MaximumBackwashDepth))));
        return new(sample, rate);
    }

    public static CoastalRunupTemporalSample EvaluateTemporal(Vector3 worldPoint, float groundHeight, Vector2 groundGradient,
        CoastalRunupWave wave, CoastalRunupOptions? options = null)
    {
        options ??= new(); var sample = Evaluate(worldPoint, groundHeight, groundGradient, wave, options);
        double excursion = ((double)wave.Height - options.MeanWaterHeight) * options.RunupGain;
        double gain = excursion > -options.MaximumBackwashDepth && excursion < options.MaximumRunupHeight ? options.RunupGain : 0;
        float rate = (float)(wave.HeightRate * (1 - sample.CoastalWeight + gain * sample.CoastalWeight));
        if (!float.IsFinite(rate)) throw new RenderContractException("COASTAL_RUNUP_TEMPORAL_RATE");
        return new(sample, rate);
    }
}

/// <summary>The geometric film height and its derivative share the same static-ground transition; no History is allocated.</summary>
public static partial class WaterFilmAuthoring
{
    public static ShaderWaterFilmTemporalSurface TemporalSurface(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> height,
        ShaderExpr<ShaderFloat2> gradient, ShaderExpr<ShaderFloat> rate, ShaderExpr<ShaderFloat> groundHeight,
        ShaderExpr<ShaderFloat2> groundGradient, WaterFilmOptions? options = null)
    {
        options ??= new(); var surface = Surface(shader, height, gradient, groundHeight, groundGradient, options);
        OceanSurfaceAuthoring.RequireExpression(shader, rate, ShaderSemantic.None); var g = shader.Graph;
        const string u = "saturate((water-ground)/transition)";
        const string weight = "(" + u + "*" + u + "*(3.0-2.0*" + u + "))";
        const string derivative = "(water>ground&&water-ground<transition?6.0*" + u + "*(1.0-" + u + ")/transition:0.0)";
        const string factor = "(" + weight + "+" + derivative + "*(max(water-ground,0.0)+separation))";
        Native(g, "waterFilmHeightRate", ShaderValueType.Float,
            [new("water", ShaderValueType.Float), new("ground", ShaderValueType.Float), new("rate", ShaderValueType.Float),
                new("transition", ShaderValueType.Float), new("separation", ShaderValueType.Float)],
            "(" + Finite("float3(water,ground,rate)") + "&&" + Finite("rate*" + factor) + "?rate*" + factor + ":" + Invalid + ")");
        return new(surface, g.Call<ShaderFloat>("waterFilmHeightRate", null, ShaderValue.From(height), ShaderValue.From(groundHeight),
            ShaderValue.From(rate), ShaderValue.From(g.Constant(options.TransitionThickness)), ShaderValue.From(g.Constant(options.DrySeparation))));
    }

    public static WaterFilmTemporalSurface EvaluateTemporal(float height, Vector2 gradient, float rate,
        float groundHeight, Vector2 groundGradient, WaterFilmOptions? options = null)
    {
        options ??= new(); var surface = Evaluate(height, gradient, groundHeight, groundGradient, options);
        if (!float.IsFinite(rate)) throw new RenderContractException("WATER_FILM_TEMPORAL_RATE");
        double thickness = Math.Max((double)height - groundHeight, 0), u = Math.Clamp(thickness / options.TransitionThickness, 0, 1);
        double weight = u * u * (3 - 2 * u), dw = thickness > 0 && thickness < options.TransitionThickness ? 6 * u * (1 - u) / options.TransitionThickness : 0;
        float result = (float)(rate * (weight + dw * (thickness + options.DrySeparation)));
        if (!float.IsFinite(result)) throw new RenderContractException("WATER_FILM_TEMPORAL_RATE");
        return new(surface, result);
    }
}

public readonly record struct ShaderOceanCoastalSurface(OceanSurfaceTemporalExpressions Surface,
    ShaderCoastalRunupSample Contact, ShaderWaterFilmSurface Film, ShaderExpr<ShaderFloat> FixedWorldHeightRate);

/// <summary>Convenience composition on the same public surface/runup/film contracts. Static signed terrain is supplied explicitly.</summary>
public static class OceanCoastalSurfaceAuthoring
{
    public static ShaderOceanCoastalSurface SampleExpressions(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions source,
        ShaderExpr<ShaderFloat> signedGroundHeight, ShaderExpr<ShaderFloat2> groundGradientXZ,
        CoastalRunupOptions? runup = null, WaterFilmOptions? film = null)
        => SampleExpressions(shader, source, source.Surface.Position, signedGroundHeight, groundGradientXZ, runup, film);

    /// <summary>Explicit world-space location corresponding to the numerical surface. Its height and
    /// tangents must already be absolute world Y and world X/Z derivatives; supplying a transformed
    /// point alone does not transform those values. Identity instance geometry can declare its numerical
    /// position with ShaderGraphBuilder.DeclareWorldPosition. Geometry output keeps its numerical convention.</summary>
    public static ShaderOceanCoastalSurface SampleExpressions(RenderShaderBuilder shader, OceanSurfaceTemporalExpressions source,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> signedGroundHeight, ShaderExpr<ShaderFloat2> groundGradientXZ,
        CoastalRunupOptions? runup = null, WaterFilmOptions? film = null)
    {
        var world = OceanSurfaceTemporalAuthoring.ToWorldHeight(shader, source);
        var contact = CoastalRunupAuthoring.SampleTemporalExpressions(shader, worldPoint, signedGroundHeight, groundGradientXZ,
            new(world.Height, world.Gradient, world.HeightRate), runup);
        var rendered = WaterFilmAuthoring.TemporalSurface(shader, contact.Surface.SurfaceHeight, contact.Surface.HeightGradient,
            contact.HeightRate, signedGroundHeight, groundGradientXZ, film);
        var surface = OceanSurfaceTemporalAuthoring.SetWorldHeight(shader, source, rendered.Surface.Height,
            rendered.Surface.HeightGradient, rendered.HeightRate);
        return new(surface, contact.Surface, rendered.Surface, rendered.HeightRate);
    }
}
