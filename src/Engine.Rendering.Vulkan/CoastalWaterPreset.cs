using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>The ordinary, inspectable temporal FFT and generated geometry produced by the coastal recipe.</summary>
public sealed record CoastalGeometryComposition(OceanFftTemporalFieldComposition Waves, OceanGeometryComposition Geometry);

/// <summary>Public convenience composition over the ordinary FFT, runup, film and geometry authoring APIs.
/// The caller owns the static terrain, conservative bounds and world-position correspondence. Source
/// height and tangents must already be absolute world Y and world X/Z derivatives; this helper does not
/// transform geometry or derivatives. No implicit engine pass or hidden replacement is installed.</summary>
public static class CoastalWaterPreset
{
    public static CoastalGeometryComposition BuildGeometry(RenderAuthoringComposer composer, OceanFftDefinition ocean,
        string fftId, string meshId, string geometryId, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>> worldPosition,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient)> terrain,
        CoastalRunupOptions? runup = null, WaterFilmOptions? film = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(worldPosition); ArgumentNullException.ThrowIfNull(terrain);
        var waves = ocean.ComposeTemporalFields(composer, fftId);
        var geometry = OceanGeometryAuthoring.Build(composer, ocean.Grid, meshId, geometryId, bounds, (shader, uv) =>
        {
            var source = waves.SampleTemporalSurface(shader, uv, "coastalWave");
            var world = worldPosition(shader, source.Surface.Position);
            var ground = terrain(shader, world);
            return OceanCoastalSurfaceAuthoring.SampleExpressions(shader, source, world, ground.Height, ground.Gradient, runup, film).Surface.Surface;
        });
        return new(waves, geometry);
    }
}
