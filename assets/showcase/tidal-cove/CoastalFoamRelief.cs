using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    internal const float ReferenceFoamTailMaximumHeight = .035f;
    private static readonly WaterCoastMaterialReliefOptions FoamTailRelief = new()
    { MaximumHeight = ReferenceFoamTailMaximumHeight, AgeFadeStartSeconds = 1.5f, AgeFadeEndSeconds = 8 };

    // This is a spatial modifier of the current frame's transported Coast state. The
    // renderer's previous successful vertices provide Motion; no continuous time rate
    // of the discrete advection/injection recurrence is fabricated or exported.
    private OceanSurfaceExpressions ApplyFoamTailRelief(RenderShaderBuilder b, OceanSurfaceExpressions surface,
        WorldTerrainHeightBinding terrain, ShaderExpr<ShaderFloat>? clock)
    {
        if (!scene.ReferenceCoastQuality || !usesSpectralTime || !usesGeometryDetail || materialCoast is null)
            return surface;
        if (clock is null) throw new InvalidOperationException("Foam tail relief requires the current Geometry clock.");
        var g = b.Graph;
        var relief = WaterFoamAuthoring.SampleMaterialRelief(b, materialCoast, surface.Position,
            FoamTailRelief, clock, "tidalFoamTailMaterial");
        // Reuse the already declared exact terrain atlas resource and its Native helpers.
        var ground = terrain.SampleWithGradient(surface.Position);
        var depth = g.Subtract(g.Dot(surface.Position, g.Constant(Vector3.UnitY)), ground.Height);
        var (wet, wetDerivative) = WhitewaterSmoothDerivative(b, depth,
            ReferenceWhitewaterMinimumDepth, ReferenceWhitewaterFullDepth);

        ShaderExpr<ShaderFloat> Axis(ShaderExpr<ShaderFloat3> vector, Vector3 axis)
            => g.Dot(vector, g.Constant(axis));
        var xx = Axis(surface.TangentX, Vector3.UnitX); var xz = Axis(surface.TangentX, Vector3.UnitZ);
        var zx = Axis(surface.TangentZ, Vector3.UnitX); var zz = Axis(surface.TangentZ, Vector3.UnitZ);
        var xy = Axis(surface.TangentX, Vector3.UnitY); var zy = Axis(surface.TangentZ, Vector3.UnitY);
        var jacobian = g.Subtract(g.Multiply(xx, zz), g.Multiply(xz, zx));
        // The continuous incoming recipe already guards its positive horizontal map.
        // This modifier leaves that map unchanged and retains numeric division guards.
        var waterX = g.Divide(g.Subtract(g.Multiply(xy, zz), g.Multiply(zy, xz)), jacobian);
        var waterZ = g.Divide(g.Subtract(g.Multiply(zy, xx), g.Multiply(xy, zx)), jacobian);
        var depthX = g.Subtract(waterX, Axis(ground.WorldGradient, Vector3.UnitX));
        var depthZ = g.Subtract(waterZ, Axis(ground.WorldGradient, Vector3.UnitZ));
        var height = g.Multiply(relief.Height, wet);
        var gx = g.Add(g.Multiply(Axis(relief.WorldGradient, Vector3.UnitX), wet),
            g.Multiply(g.Multiply(relief.Height, wetDerivative), depthX));
        var gz = g.Add(g.Multiply(Axis(relief.WorldGradient, Vector3.UnitZ), wet),
            g.Multiply(g.Multiply(relief.Height, wetDerivative), depthZ));
        var gradient = g.Add(g.Scale(g.Constant(Vector2.UnitX), gx), g.Scale(g.Constant(Vector2.UnitY), gz));
        return OceanSurfaceAuthoring.AddWorldHeight(b, surface, height, gradient);
    }
}
