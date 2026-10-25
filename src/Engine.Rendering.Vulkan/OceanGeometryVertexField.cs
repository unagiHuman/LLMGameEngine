using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>An ordinary generated geometry and its same-dispatch numerical vertex data.
/// Both outputs share one producer and lifetime; the field is current render data, not simulation History.</summary>
public sealed class OceanGeometryVertexFieldComposition
{
    public OceanGeometryComposition Geometry { get; }
    public OceanGeometryVertexField Field { get; }
    internal OceanGeometryVertexFieldComposition(OceanGeometryComposition geometry, OceanGeometryVertexField field)
    { Geometry = geometry; Field = field; }
}

/// <summary>Authored Float4/None values on the published indexed ocean grid. Each vertex occupies two identical
/// RGBA32Float records, matching the geometry producer's extent. This field does not change Position/Normal/UV.</summary>
public sealed class OceanGeometryVertexField
{
    private const string Kernel = "oceanVertexFieldCellOrValue";
    private sealed record Binding(RenderStorageBuffer Buffer, ShaderSampled2D Resource);
    private static readonly ConditionalWeakTable<RenderShaderBuilder, Dictionary<string, Binding>> Bindings = new();
    private readonly OceanGeometryComposition geometry;
    public OceanGridDefinition Grid => geometry.Grid;
    public RenderStorageBuffer Buffer { get; }
    public long LogicalBufferBytes => Grid.VertexBufferBytes;

    internal OceanGeometryVertexField(OceanGeometryComposition geometry, RenderStorageBuffer buffer)
    { this.geometry = geometry; Buffer = buffer; ValidateLayout(); }

    private void ValidateLayout()
    {
        Grid.Validate();
        if (!ReferenceEquals(Buffer.Owner, geometry.Vertices.Owner))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_OWNER");
        if (Buffer.Extent != Grid.BufferExtent || Buffer.Format != RenderBufferFormat.Rgba32Float
            || Buffer.Lifetime != RenderResourceLifetime.Retained
            || (Buffer.Usage & RenderBufferUsage.StorageRead) == 0)
            throw new RenderContractException("OCEAN_VERTEX_FIELD_LAYOUT");
    }

    // Floor and a finite predicate are not graph operations. One shared Native handles only the
    // safe cell (operation=0) and result guard (operation=1); texels, weights and interpolation remain typed.
    // Invalid coordinates yield a safe zero cell before loads, then a nonfinite final result, never a clamped field.
    private static void KernelDeclaration(RenderShaderBuilder shader)
        => shader.Graph.EnsureNative(new(Kernel, ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2),
                new("value", ShaderValueType.Float4), new("operation", ShaderValueType.Float)],
            "operation==0.0?(all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)?"
            + "float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),"
            + "clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)):"
            + "(all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)"
            + "&&all((asuint(value)&2139095040)!=2139095040)?value:float4(asfloat(2143289344)))",
            [ShaderStage.Compute], ["float32"])
        { Source = new("<OceanGeometryVertexField>", Symbol: Kernel) });

    internal static ShaderExpr<ShaderFloat4> CheckedValue(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat2> uv, OceanGridDefinition grid, ShaderExpr<ShaderFloat4> value)
    {
        KernelDeclaration(shader);
        return shader.Graph.Call<ShaderFloat4>(Kernel, null, ShaderValue.From(uv),
            ShaderValue.From(shader.Graph.Constant(new Vector2(grid.Width - 1, grid.Height - 1))),
            ShaderValue.From(value), ShaderValue.From(shader.Graph.Constant(1f)));
    }

    /// <summary>Interpolate the current field using the exact a,b,a+1 / a+1,b,b+1 published triangles.
    /// parameterUv is the perspective-correct raster SurfaceUv of this same generated mesh, not world XZ.
    /// Reads three integer lane-zero texels; no bilinear texture reconstruction, Pass, History or readback is created.
    /// Adds one buffer binding and at most one shared Native declaration. UV outside [0,1] or nonfinite values reject
    /// the complete GPU candidate after safe in-bounds loads. Caller expressions must belong to this builder.</summary>
    public ShaderExpr<ShaderFloat4> Sample(RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> parameterUv,
        string bindingName = "oceanVertexField")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_SHADER_KIND");
        if (!ReferenceEquals(parameterUv.Builder, shader.Graph))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_EXPRESSION_OWNER");
        if (parameterUv.Semantic != ShaderSemantic.None)
            throw new RenderContractException("OCEAN_VERTEX_FIELD_EXPRESSION_SEMANTIC");
        if (bindingName is not { Length: > 0 and <= 24 }
            || !(char.IsAsciiLetter(bindingName[0]) || bindingName[0] == '_')
            || !bindingName.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_BINDING_NAME");
        ValidateLayout();
        var bindings = Bindings.GetOrCreateValue(shader);
        if (bindings.Values.Any(existing => !ReferenceEquals(existing.Buffer.Owner, Buffer.Owner)))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_OWNER");
        if (!bindings.TryGetValue(bindingName, out var binding))
        {
            binding = new(Buffer, shader.Buffer(bindingName, Buffer, TextureFilter.Nearest, TextureAddress.Clamp));
            bindings.Add(bindingName, binding);
        }
        else if (!ReferenceEquals(binding.Buffer, Buffer))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_BINDING_CONFLICT");
        var g = shader.Graph;
        KernelDeclaration(shader);
        var cell = g.Call<ShaderFloat4>(Kernel, null, ShaderValue.From(parameterUv),
            ShaderValue.From(g.Constant(new Vector2(Grid.Width - 1, Grid.Height - 1))),
            ShaderValue.From(g.Constant(Vector4.Zero)), ShaderValue.From(g.Constant(0f)));
        var origin = g.Components<ShaderFloat2>(cell, 0, 1);
        var fx = g.Component(cell, 2); var fz = g.Component(cell, 3); var sum = g.Add(fx, fz);
        var upper = g.Less(g.Constant(1f), sum);
        ShaderExpr<ShaderFloat4> Read(ShaderExpr<ShaderFloat2> offset)
            => g.LoadBufferTexel(binding.Resource, g.Multiply(g.Add(origin, offset), g.Constant(new Vector2(2, 1))));
        var a = Read(g.Select(upper, g.Constant(Vector2.UnitX), g.Constant(Vector2.Zero)));
        var b = Read(g.Constant(Vector2.UnitY));
        var c = Read(g.Select(upper, g.Constant(Vector2.One), g.Constant(Vector2.UnitX)));
        var wa = g.Select(upper, g.Subtract(g.Constant(1f), fz), g.Subtract(g.Constant(1f), sum));
        var wb = g.Select(upper, g.Subtract(g.Constant(1f), fx), fz);
        var wc = g.Select(upper, g.Subtract(sum, g.Constant(1f)), fx);
        var value = g.Add(g.Add(g.Scale(a, wa), g.Scale(b, wb)), g.Scale(c, wc));
        return CheckedValue(shader, parameterUv, Grid, value);
    }

    /// <summary>Independent CPU diagnostic over completed row-major two-lane field records. Not an authoritative
    /// simulation query. Validates the three sampled vertices' duplicate lanes and uses the same published diagonal.</summary>
    public Vector4 Interpolate(IReadOnlyList<Vector4> records, Vector2 parameterUv)
        => Interpolate(records, Grid, parameterUv);

    public static Vector4 Interpolate(IReadOnlyList<Vector4> records, OceanGridDefinition grid, Vector2 parameterUv)
    {
        ArgumentNullException.ThrowIfNull(records); grid.Validate();
        if (records.Count != checked(2 * grid.VertexCount) || !float.IsFinite(parameterUv.X) || !float.IsFinite(parameterUv.Y)
            || parameterUv.X is < 0 or > 1 || parameterUv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_VERTEX_FIELD_REFERENCE_INPUT");
        double x = (double)parameterUv.X * (grid.Width - 1), z = (double)parameterUv.Y * (grid.Height - 1);
        int ix = Math.Min((int)Math.Floor(x), grid.Width - 2), iz = Math.Min((int)Math.Floor(z), grid.Height - 2);
        double fx = x - ix, fz = z - iz; int a = iz * grid.Width + ix, b = a + grid.Width;
        int ia, ib, ic; double wa, wb, wc;
        if (fx + fz <= 1) { ia = a; ib = b; ic = a + 1; wa = 1 - fx - fz; wb = fz; wc = fx; }
        else { ia = a + 1; ib = b; ic = b + 1; wa = 1 - fz; wb = 1 - fx; wc = fx + fz - 1; }
        static bool Finite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);
        Vector4 Read(int index)
        {
            var value = records[2 * index];
            if (!Finite(value) || value != records[2 * index + 1])
                throw new RenderContractException("OCEAN_VERTEX_FIELD_REFERENCE_INPUT");
            return value;
        }
        var va = Read(ia); var vb = Read(ib); var vc = Read(ic);
        var result = new Vector4((float)(va.X * wa + vb.X * wb + vc.X * wc),
            (float)(va.Y * wa + vb.Y * wb + vc.Y * wc), (float)(va.Z * wa + vb.Z * wb + vc.Z * wc),
            (float)(va.W * wa + vb.W * wb + vc.W * wc));
        if (!Finite(result)) throw new RenderContractException("OCEAN_VERTEX_FIELD_REFERENCE_INPUT");
        return result;
    }
}
