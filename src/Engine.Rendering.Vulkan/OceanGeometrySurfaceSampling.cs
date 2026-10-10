using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Current generated triangle position and normalized interpolated vertex normal.
/// The normal follows raster shading, not the triangle's flat geometric cross product.</summary>
public readonly record struct ShaderOceanRenderedSurfaceSample(ShaderExpr<ShaderFloat3> Position,
    ShaderExpr<ShaderFloat3> Normal);

public readonly record struct OceanRenderedSurfaceSample(Vector3 Position, Vector3 Normal);

/// <summary>Generated mesh coordinates, or an explicit author assertion that the instance World is identity.</summary>
public enum OceanGeometrySampleSpace { Generated, IdentityWorld }

/// <summary>Read the existing current generated grid without recomputing its displacement recipe.
/// Uses the published a,b,a+1 / a+1,b,b+1 topology and 32-byte Position/Normal/UV stream.</summary>
public static class OceanGeometrySurfaceSampling
{
    /// <summary>Parameter UV is the undeformed grid's [0,1] coordinate, not the displaced world XZ.
    /// One explicit same-frame buffer dependency is added; no Pass, History, clock or CPU readback is created.
    /// Generated coordinates carry no world semantic. IdentityWorld explicitly asserts an identity instance
    /// transform; other transforms must be applied by the author. Invalid UV produces a rejected nonfinite result.</summary>
    public static ShaderOceanRenderedSurfaceSample SampleRenderedSurface(this OceanGeometryComposition geometry,
        RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> parameterUv, string bindingPrefix = "renderedOcean",
        OceanGeometrySampleSpace space = OceanGeometrySampleSpace.Generated)
    {
        ArgumentNullException.ThrowIfNull(geometry); ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("OCEAN_RENDERED_SURFACE_SHADER_KIND");
        if (!ReferenceEquals(parameterUv.Builder, shader.Graph)) throw new RenderContractException("OCEAN_RENDERED_SURFACE_EXPRESSION_OWNER");
        if (parameterUv.Semantic != ShaderSemantic.None) throw new RenderContractException("OCEAN_RENDERED_SURFACE_EXPRESSION_SEMANTIC");
        if (!Enum.IsDefined(space)) throw new RenderContractException("OCEAN_RENDERED_SURFACE_SPACE");
        geometry.Grid.Validate();
        var vertices = geometry.Vertices;
        if (vertices.Extent != geometry.Grid.BufferExtent || vertices.Format != RenderBufferFormat.Rgba32Float
            || vertices.Lifetime != RenderResourceLifetime.Retained)
            throw new RenderContractException("OCEAN_RENDERED_SURFACE_LAYOUT");
        if (bindingPrefix is not { Length: > 0 and <= 24 }
            || !(char.IsAsciiLetter(bindingPrefix[0]) || bindingPrefix[0] == '_')
            || !bindingPrefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("OCEAN_RENDERED_SURFACE_PREFIX");
        var g = shader.Graph;
        var buffer = shader.Buffer(bindingPrefix, vertices, TextureFilter.Nearest, TextureAddress.Clamp);
        void Native(string suffix, ShaderValueType type, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression)
            => g.EnsureNative(new("oceanRendered" + suffix, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanGeometrySurfaceSampling>", Symbol: "oceanRendered" + suffix) });
        // Safe loads are separate from result validity: invalid author coordinates cannot index outside the stream.
        Native("Cell", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2)],
            "all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)?"
            + "float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),"
            + "clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)");
        Native("Texel", ShaderValueType.Float2, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float4), new("corner", ShaderValueType.Float), new("lane", ShaderValueType.Float)],
            "(cell.xy+(corner==1.0?float2(0.0,1.0):(cell.z+cell.w<=1.0?"
            + "(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)+float2(lane,0.0)");
        var cells = g.Constant(new Vector2(geometry.Grid.Width - 1, geometry.Grid.Height - 1));
        var cell = g.Call<ShaderFloat4>("oceanRenderedCell", null, ShaderValue.From(parameterUv), ShaderValue.From(cells));
        ShaderExpr<ShaderFloat4> Read(int corner, int lane) => g.LoadBufferTexel(buffer,
            g.Call<ShaderFloat2>("oceanRenderedTexel", null, ShaderValue.From(cell),
                ShaderValue.From(g.Constant((float)corner)), ShaderValue.From(g.Constant((float)lane))));
        var a = Read(0, 0); var b = Read(1, 0); var c = Read(2, 0);
        const string valid = "all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)";
        var positionName = space == OceanGeometrySampleSpace.IdentityWorld ? "PositionWorld" : "Position";
        var normalName = space == OceanGeometrySampleSpace.IdentityWorld ? "NormalWorld" : "Normal";
        Native(positionName, ShaderValueType.Float3, space == OceanGeometrySampleSpace.IdentityWorld ? ShaderSemantic.WorldPosition : ShaderSemantic.None,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("c", ShaderValueType.Float4),
                new("cell", ShaderValueType.Float4), new("uv", ShaderValueType.Float2)],
            valid + "?(cell.z+cell.w<=1.0?a.xyz*(1.0-cell.z-cell.w)+b.xyz*cell.w+c.xyz*cell.z:"
            + "a.xyz*(1.0-cell.w)+b.xyz*(1.0-cell.z)+c.xyz*(cell.z+cell.w-1.0)):float3(asfloat(2143289344))");
        // Explicit sums avoid target-dependent matrix row/column conventions.
        const string mix = "(cell.z+cell.w<=1.0?"
            + "float3(a.w,aa.xy)*(1.0-cell.z-cell.w)+float3(b.w,bb.xy)*cell.w+float3(c.w,cc.xy)*cell.z:"
            + "float3(a.w,aa.xy)*(1.0-cell.w)+float3(b.w,bb.xy)*(1.0-cell.z)+float3(c.w,cc.xy)*(cell.z+cell.w-1.0))";
        Native("NormalBlend", ShaderValueType.Float3, ShaderSemantic.None,
            [new("a", ShaderValueType.Float4), new("aa", ShaderValueType.Float4), new("b", ShaderValueType.Float4),
                new("bb", ShaderValueType.Float4), new("c", ShaderValueType.Float4), new("cc", ShaderValueType.Float4),
                new("cell", ShaderValueType.Float4)], mix);
        var blendedNormal = g.Call<ShaderFloat3>("oceanRenderedNormalBlend", null, ShaderValue.From(a), ShaderValue.From(Read(0, 1)),
            ShaderValue.From(b), ShaderValue.From(Read(1, 1)), ShaderValue.From(c), ShaderValue.From(Read(2, 1)), ShaderValue.From(cell));
        Native(normalName, ShaderValueType.Float3, space == OceanGeometrySampleSpace.IdentityWorld ? ShaderSemantic.WorldNormal : ShaderSemantic.None,
            [new("n", ShaderValueType.Float3), new("uv", ShaderValueType.Float2)],
            valid + "&&all((asuint(n)&2139095040)!=2139095040)&&(asuint(dot(n,n))&2139095040)!=2139095040"
            + "&&dot(n,n)>1e-12?normalize(n):float3(asfloat(2143289344))");
        return new(g.Call<ShaderFloat3>("oceanRendered" + positionName, null, ShaderValue.From(a), ShaderValue.From(b),
                ShaderValue.From(c), ShaderValue.From(cell), ShaderValue.From(parameterUv)),
            g.Call<ShaderFloat3>("oceanRendered" + normalName, null, ShaderValue.From(blendedNormal), ShaderValue.From(parameterUv)));
    }

    /// <summary>Independent CPU diagnostic over actual completed vertices. Not an authoritative simulation query.</summary>
    public static OceanRenderedSurfaceSample Interpolate(IReadOnlyList<ForwardVertex> vertices, OceanGridDefinition grid, Vector2 uv)
    {
        ArgumentNullException.ThrowIfNull(vertices); grid.Validate();
        if (vertices.Count != grid.Width * grid.Height || !float.IsFinite(uv.X) || !float.IsFinite(uv.Y)
            || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_RENDERED_SURFACE_REFERENCE_INPUT");
        double x = (double)uv.X * (grid.Width - 1), z = (double)uv.Y * (grid.Height - 1);
        int ix = Math.Min((int)Math.Floor(x), grid.Width - 2), iz = Math.Min((int)Math.Floor(z), grid.Height - 2);
        double fx = x - ix, fz = z - iz; int a = iz * grid.Width + ix, b = a + grid.Width;
        int ia, ib, ic; double wa, wb, wc;
        if (fx + fz <= 1) { ia = a; ib = b; ic = a + 1; wa = 1 - fx - fz; wb = fz; wc = fx; }
        else { ia = a + 1; ib = b; ic = b + 1; wa = 1 - fz; wb = 1 - fx; wc = fx + fz - 1; }
        static Vector3 Mix(Vector3 a, Vector3 b, Vector3 c, double wa, double wb, double wc)
            => new((float)(a.X * wa + b.X * wb + c.X * wc), (float)(a.Y * wa + b.Y * wb + c.Y * wc),
                (float)(a.Z * wa + b.Z * wb + c.Z * wc));
        var position = Mix(vertices[ia].Position, vertices[ib].Position, vertices[ic].Position, wa, wb, wc);
        var normal = Mix(vertices[ia].Normal, vertices[ib].Normal, vertices[ic].Normal, wa, wb, wc);
        if (!Finite(position) || !Finite(normal) || !float.IsFinite(normal.LengthSquared()) || normal.LengthSquared() <= 1e-12f)
            throw new RenderContractException("OCEAN_RENDERED_SURFACE_REFERENCE_INPUT");
        return new(position, Vector3.Normalize(normal));
    }

    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
