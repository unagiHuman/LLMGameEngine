using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal readonly record struct ShaderBreakerFoamContact(
    ShaderExpr<ShaderFloat4> NormalAndT,
    ShaderExpr<ShaderFloat3> Position,
    ShaderExpr<ShaderBool> Hit,
    ShaderExpr<ShaderFloat2> ParameterUv);

/// <summary>First front-crossing of a segment against the current generated water
/// triangles in one explicit REST-cell neighbourhood. No world-XZ inverse,
/// readback, mean-water substitute, moving-triangle sweep or global collision is implied.</summary>
internal static class BreakerFoamContact
{
    internal const int RadiusX = 5, RadiusZ = 14;
    internal const int TriangleCount = (2 * RadiusX + 1) * (2 * RadiusZ + 1) * 2;

    /// <summary>All coordinates are numerical Generated space; the caller owns the
    /// identity-World assertion and the same-frame final-water dependency. Seed UV
    /// must come from an undeformed REST point, never a folded world-XZ inverse.
    /// NormalAndT.xyz is the triangle's geometric normal, w is segment t in [0,1].
    /// ParameterUv is the winning triangle's barycentrically interpolated REST UV.
    /// A miss has finite normal (0,1,0), t=2, Position=end, Hit=false and UV=(-1,-1).
    /// active gates the entire gather; it is normally false after a witnessed hit.</summary>
    internal static ShaderBreakerFoamContact Sample(RenderShaderBuilder b,
        OceanGeometryComposition water, ShaderExpr<ShaderFloat2> restSeedUv,
        ShaderExpr<ShaderFloat3> segmentStart, ShaderExpr<ShaderFloat3> segmentEnd,
        ShaderExpr<ShaderBool> active, string bindingName = "breakerContactWater")
    {
        ArgumentNullException.ThrowIfNull(b); ArgumentNullException.ThrowIfNull(water);
        var g = b.Graph;
        if (b.Kind != RenderShaderKind.Compute
            || restSeedUv.Semantic != ShaderSemantic.None
            || segmentStart.Semantic != ShaderSemantic.None
            || segmentEnd.Semantic != ShaderSemantic.None)
            throw new InvalidOperationException("BREAKER_CONTACT_NUMERICAL_COMPUTE_REQUIRED");
        // The composition was validated by OceanGeometryAuthoring. Its internal
        // Validate and expression Builder are not part of the game-facing API;
        // Graph operations below enforce expression ownership themselves.
        if (water.Grid.Width < 2 || water.Grid.Height < 2
            || water.Vertices.Extent != water.Grid.BufferExtent
            || water.Vertices.Format != RenderBufferFormat.Rgba32Float
            || water.Vertices.Lifetime != RenderResourceLifetime.Retained)
            throw new InvalidOperationException("BREAKER_CONTACT_WATER_LAYOUT");

        var source = new ShaderSourceSpan("<BreakerFoamContact.Sample>");
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
            => g.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
                [ShaderStage.Compute], ["float32"])
            { Source = source with { Symbol = name } });
        Native("breakerContactSeedCell", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2)],
            "all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)?"
            + "floor(clamp(uv*cells,float2(0.0),cells-1.0)):float2(asfloat(2143289344))");
        Native("breakerContactCell", ShaderValueType.Float4,
            [new("seed", ShaderValueType.Float2), new("i", ShaderValueType.Float)],
            "float4(seed+float2(floor(i/2.0)-floor(floor(i/2.0)/11.0)*11.0-5.0,"
            + "floor(floor(i/2.0)/11.0)-14.0),i-floor(i/2.0)*2.0,0.0)");
        // Published triangles are (a,b,a+1) and (a+1,b,b+1). Safe addresses
        // clamp only the candidate cell, while the kernel rejects that cell if
        // it was outside the real grid. Clamping must never create an edge hit.
        Native("breakerContactVertexTexel", ShaderValueType.Float2,
            [new("cell", ShaderValueType.Float4), new("cells", ShaderValueType.Float2),
                new("corner", ShaderValueType.Float)],
            "(clamp(cell.xy,float2(0.0),cells-1.0)+(corner==1.0?float2(0.0,1.0):"
            + "(corner==0.0?float2(cell.z,0.0):float2(1.0,cell.z))))*float2(2.0,1.0)");
        Native("breakerContactCross", ShaderValueType.Float3,
            [new("a", ShaderValueType.Float3), new("b", ShaderValueType.Float3)],
            "cross(a,b)");
        // Moller-Trumbore quantities are calculated in the typed graph, with a
        // finite signed denominator even for parallel/degenerate candidates.
        // The kernel rejects those cases, back crossings, out-of-grid cells and
        // out-of-triangle barycentrics. Only the lowest accepted t replaces best.
        Native("breakerContactNearest", ShaderValueType.Float4,
            [new("best", ShaderValueType.Float4), new("normal", ShaderValueType.Float3),
                new("normalSq", ShaderValueType.Float), new("motionSq", ShaderValueType.Float),
                new("det", ShaderValueType.Float), new("front", ShaderValueType.Float),
                new("u", ShaderValueType.Float), new("v", ShaderValueType.Float),
                new("t", ShaderValueType.Float), new("cell", ShaderValueType.Float4),
                new("cells", ShaderValueType.Float2)],
            "all((asuint(best)&2139095040)!=2139095040)&&all((asuint(normal)&2139095040)!=2139095040)"
            + "&&all((asuint(float4(normalSq,motionSq,det,front))&2139095040)!=2139095040)"
            + "&&all((asuint(float4(u,v,t,cell.z))&2139095040)!=2139095040)"
            + "&&all((asuint(cell.xy)&2139095040)!=2139095040)?"
            + "(all(cell.xy>=0.0)&&all(cell.xy<cells)&&normalSq>1e-12&&motionSq>1e-12"
            + "&&abs(det)>max(1e-12,sqrt(normalSq)*sqrt(motionSq)*1e-7)&&front<0.0"
            + "&&u>=0.0&&v>=0.0&&u+v<=1.0&&t>=0.0&&t<=1.0&&t<best.w?"
            + "float4(2.0*(cell.y*cells.x+cell.x)+cell.z,u,v,t):best):float4(asfloat(2143289344))");
        // Carry the exact published triangle identity plus its barycentrics,
        // rather than a frozen world point. Decode only an accepted identity
        // for the three final corner loads below; the miss decodes to cell zero.
        Native("breakerContactWinningCell", ShaderValueType.Float4,
            [new("best", ShaderValueType.Float4), new("cells", ShaderValueType.Float2)],
            "float4(floor(max(best.x,0.0)/2.0)-floor(floor(max(best.x,0.0)/2.0)/cells.x)*cells.x,"
            + "floor(floor(max(best.x,0.0)/2.0)/cells.x),max(best.x,0.0)-floor(max(best.x,0.0)/2.0)*2.0,0.0)");
        Native("breakerContactParameterUv", ShaderValueType.Float2,
            [new("best", ShaderValueType.Float4), new("cell", ShaderValueType.Float4),
                new("cells", ShaderValueType.Float2)],
            "all((asuint(best)&2139095040)!=2139095040)?"
            + "(best.w<2.0?(cell.xy+(cell.z<0.5?float2(best.z,best.y):"
            + "float2(1.0-best.y,best.y+best.z)))/cells:float2(-1.0)):float2(asfloat(2143289344))");

        // One public buffer binding and three exact position-lane texel loads
        // per candidate. The 32-byte vertex ABI stores two RGBA32F records.
        var vertices = b.Buffer(bindingName, water.Vertices, TextureFilter.Nearest, TextureAddress.Clamp);
        var cells = g.Constant(new Vector2(water.Grid.Width - 1, water.Grid.Height - 1));
        var noHit = g.Constant(new Vector4(0, 1, 0, 2));
        var noTriangle = g.Constant(new Vector4(-1, 0, 0, 2));
        var direction = g.Subtract(segmentEnd, segmentStart);
        ShaderExpr<ShaderFloat3> Cross(ShaderExpr<ShaderFloat3> a, ShaderExpr<ShaderFloat3> c)
            => g.Call<ShaderFloat3>("breakerContactCross", source, ShaderValue.From(a), ShaderValue.From(c));
        ShaderExpr<ShaderFloat3> Vertex(ShaderExpr<ShaderFloat4> cell, int corner)
        {
            var texel = g.Call<ShaderFloat2>("breakerContactVertexTexel", source,
                ShaderValue.From(cell), ShaderValue.From(cells), ShaderValue.From(g.Constant((float)corner)));
            return g.Components<ShaderFloat3>(g.LoadBufferTexel(vertices, texel), 0, 1, 2);
        }
        var best = g.When(active, noTriangle, () =>
        {
            var seed = g.Call<ShaderFloat2>("breakerContactSeedCell", source,
                ShaderValue.From(restSeedUv), ShaderValue.From(cells));
            var motionSq = g.Dot(direction, direction);
            return g.FoldRange(TriangleCount, noTriangle, (index, accumulated) =>
            {
                var cell = g.Call<ShaderFloat4>("breakerContactCell", source,
                    ShaderValue.From(seed), ShaderValue.From(index));
                var a = Vertex(cell, 0); var edge1 = g.Subtract(Vertex(cell, 1), a);
                var edge2 = g.Subtract(Vertex(cell, 2), a);
                var normal = Cross(edge1, edge2);
                var p = Cross(direction, edge2); var det = g.Dot(edge1, p);
                var absoluteDet = g.Max(det, g.Scale(det, g.Constant(-1f)));
                var magnitude = g.Max(absoluteDet, g.Constant(1e-12f));
                var denominator = g.Select(g.Less(det, g.Constant(0f)),
                    g.Scale(magnitude, g.Constant(-1f)), magnitude);
                var relative = g.Subtract(segmentStart, a); var q = Cross(relative, edge1);
                var u = g.Divide(g.Dot(relative, p), denominator);
                var v = g.Divide(g.Dot(direction, q), denominator);
                var t = g.Divide(g.Dot(edge2, q), denominator);
                return g.Call<ShaderFloat4>("breakerContactNearest", source,
                    ShaderValue.From(accumulated), ShaderValue.From(normal), ShaderValue.From(g.Dot(normal, normal)),
                    ShaderValue.From(motionSq), ShaderValue.From(det), ShaderValue.From(g.Dot(direction, normal)),
                    ShaderValue.From(u), ShaderValue.From(v), ShaderValue.From(t),
                    ShaderValue.From(cell), ShaderValue.From(cells));
            }, source);
        }, source);
        var hit = g.Less(g.Component(best, 3), g.Constant(2f));
        var winningCell = g.Call<ShaderFloat4>("breakerContactWinningCell", source,
            ShaderValue.From(best), ShaderValue.From(cells));
        var normalAndT = g.When(hit, noHit, () =>
        {
            var a = Vertex(winningCell, 0);
            var normal = Cross(g.Subtract(Vertex(winningCell, 1), a), g.Subtract(Vertex(winningCell, 2), a));
            var inverseLength = g.Pow(g.Max(g.Dot(normal, normal), g.Constant(1e-12f)), g.Constant(-.5f));
            return g.Compose(g.Scale(normal, inverseLength), g.Component(best, 3));
        }, source);
        var parameterUv = g.Call<ShaderFloat2>("breakerContactParameterUv", source,
            ShaderValue.From(best), ShaderValue.From(winningCell), ShaderValue.From(cells));
        var position = g.Lerp(segmentStart, segmentEnd, g.Min(g.Component(best, 3), g.Constant(1f)));
        return new(normalAndT, position, hit, parameterUv);
    }
}
