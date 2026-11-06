using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Rings of water around a finite <see cref="OceanGridDefinition"/>. Ring 0 is the grid's exact
/// boundary; ring r lies on the rectangle expanded by <see cref="Distance(int)"/> metres, with each perimeter
/// vertex keeping its relative position along its side. Distances grow geometrically from
/// <see cref="FirstDistance"/> to <see cref="OuterDistance"/>.</summary>
public sealed record OceanFarFieldDefinition
{
    public const int MaximumRings = 32, MaximumVertices = 65536;
    public required OceanGridDefinition Grid { get; init; }
    public int Rings { get; init; } = 8;
    public float FirstDistance { get; init; } = 2;
    public float OuterDistance { get; init; } = 400;
    /// <summary>Over this distance beyond the grid edge the far surface replaces the copied edge surface.</summary>
    public float BlendDistance { get; init; } = 40;
    public int PerimeterVertexCount => 2 * (Grid.Width - 1) + 2 * (Grid.Height - 1);
    public int VertexCount => PerimeterVertexCount * (Rings + 1);
    public RenderBufferExtent BufferExtent => new(2 * PerimeterVertexCount, Rings + 1);
    public void Validate()
    {
        Grid.Validate();
        if (Rings is < 1 or > MaximumRings || VertexCount > MaximumVertices || !float.IsFinite(FirstDistance) || !float.IsFinite(OuterDistance)
            || FirstDistance is < .001f or > 100000 || OuterDistance <= FirstDistance || OuterDistance > 100000
            || !float.IsFinite(BlendDistance) || BlendDistance is < .001f or > 100000)
            throw new RenderContractException("OCEAN_FAR_FIELD_DEFINITION");
    }
    /// <summary>Metres beyond the grid edge of ring <paramref name="ring"/>; ring 0 is the edge itself.</summary>
    public float Distance(int ring)
    {
        if (ring < 0 || ring > Rings) throw new RenderContractException("OCEAN_FAR_FIELD_VERTEX");
        if (ring == 0) return 0;
        if (Rings == 1) return OuterDistance;
        return FirstDistance * MathF.Pow(OuterDistance / FirstDistance, (ring - 1f) / (Rings - 1f));
    }
    /// <summary>Grid vertex (x,z) of perimeter vertex k, counter-clockwise from the minimum corner along +X.</summary>
    public (int X, int Z) BoundaryVertex(int k)
    {
        int w = Grid.Width - 1, h = Grid.Height - 1;
        if (k < 0 || k >= PerimeterVertexCount) throw new RenderContractException("OCEAN_FAR_FIELD_VERTEX");
        if (k < w) return (k, 0);
        if (k < w + h) return (w, k - w);
        if (k < 2 * w + h) return (w - (k - w - h), h);
        return (0, h - (k - 2 * w - h));
    }
    /// <summary>Flat rest position of ring vertex (ring, k) at the grid's Origin.Y.</summary>
    public Vector3 RestPosition(int ring, int k)
    {
        var (x, z) = BoundaryVertex(k); float d = Distance(ring);
        var t = new Vector2(x / (Grid.Width - 1f), z / (Grid.Height - 1f));
        var min = new Vector2(Grid.Origin.X, Grid.Origin.Z) - Grid.Size * .5f - new Vector2(d);
        var max = new Vector2(Grid.Origin.X, Grid.Origin.Z) + Grid.Size * .5f + new Vector2(d);
        var p = min + (max - min) * t;
        return new(p.X, Grid.Origin.Y, p.Y);
    }
    /// <summary>Weight of the far surface at ring <paramref name="ring"/>: smoothstep(0, BlendDistance, Distance).</summary>
    public float FarWeight(int ring)
    {
        float u = Math.Clamp(Distance(ring) / BlendDistance, 0, 1); return u * u * (3 - 2 * u);
    }
}

public sealed class OceanFarFieldComposition
{
    public OceanFarFieldDefinition Definition { get; }
    public string MeshId { get; }
    public string PassId { get; }
    public RenderGeometryBounds Bounds { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderStorageBuffer Vertices { get; }
    internal OceanFarFieldComposition(OceanFarFieldDefinition definition, string meshId, string passId, RenderGeometryBounds bounds,
        RenderShaderDefinition shader, RenderStorageBuffer vertices)
    { Definition = definition; MeshId = meshId; PassId = passId; Bounds = bounds; Shader = shader; Vertices = vertices; }
    public ForwardMesh CreateGeometry() => OceanFarFieldAuthoring.CreateGeometry(Definition, MeshId);
}

/// <summary>Continue a finite ocean surface to a far distance. Ring 0 copies the near geometry's computed
/// boundary vertices exactly (position and normal), so the two meshes share every edge and leave no crack.
/// Ring r copies its boundary vertex displaced by the flat rest offset, then blends to the author's far surface
/// (default: the flat plane at Grid.Origin.Y) by <see cref="OceanFarFieldDefinition.FarWeight"/>. UV continues the
/// near grid UV linearly outside [0,1]. The mesh is an ordinary instance: put it in the same water layer
/// selection as the near water. This is a visual continuation, not a larger simulation domain.</summary>
public static class OceanFarFieldAuthoring
{
    public static OceanFarFieldComposition Build(RenderAuthoringComposer composer, OceanGeometryComposition near,
        OceanFarFieldDefinition definition, string meshId, string id, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, OceanSurfaceExpressions>? farSurface = null)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(near); ArgumentNullException.ThrowIfNull(definition);
        definition.Validate(); bounds.Validate();
        if (definition.Grid != near.Grid) throw new RenderContractException("OCEAN_FAR_FIELD_GRID");
        if (near.Vertices.Format != RenderBufferFormat.Rgba32Float || near.Vertices.Extent != near.Grid.BufferExtent)
            throw new RenderContractException("OCEAN_FAR_FIELD_NEAR_LAYOUT");
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128 || meshId == near.MeshId) throw new RenderContractException("GEOMETRY_BUFFER_MESH_ID");
        if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("OCEAN_GEOMETRY_ID");
        var grid = definition.Grid; int n = definition.PerimeterVertexCount;
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, id); var g = b.Graph;
        void Native(string name, ShaderValueType result, ShaderNativeParameter[] parameters, string expression, ShaderSemantic semantic = ShaderSemantic.None)
            => g.RegisterNative(new(name, result, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanFarFieldAuthoring>", Symbol: name) });
        var invocation = g.Input<ShaderFloat2>("uv");
        // (k, ring) from the texel; lane is resolved by the pack.
        Native("oceanFarVertex", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "float2(floor(floor(uv.x*extent.x)*0.5),floor(uv.y*extent.y))");
        var vertex = g.Call<ShaderFloat2>("oceanFarVertex", null, ShaderValue.From(invocation),
            ShaderValue.From(g.Constant(new Vector2(definition.BufferExtent.Width, definition.BufferExtent.Height))));
        // Boundary grid vertex (x, z) of perimeter index k; grid=(W-1, H-1).
        Native("oceanFarBoundary", ShaderValueType.Float2, [new("k", ShaderValueType.Float), new("grid", ShaderValueType.Float2)],
            "(k<grid.x?float2(k,0.0):(k<grid.x+grid.y?float2(grid.x,k-grid.x):(k<2.0*grid.x+grid.y?float2(grid.x-(k-grid.x-grid.y),grid.y)"
            + ":float2(0.0,grid.y-(k-2.0*grid.x-grid.y)))))");
        var boundary = g.Call<ShaderFloat2>("oceanFarBoundary", null, ShaderValue.From(g.Component(vertex, 0)),
            ShaderValue.From(g.Constant(new Vector2(grid.Width - 1, grid.Height - 1))));
        // Ring distance: 0, then geometric from first to outer.
        Native("oceanFarDistance", ShaderValueType.Float, [new("ring", ShaderValueType.Float), new("settings", ShaderValueType.Float4)],
            "(ring<0.5?0.0:(settings.z<1.5?settings.y:settings.x*pow(settings.y/settings.x,(ring-1.0)/(settings.z-1.0))))");
        var distance = g.Call<ShaderFloat>("oceanFarDistance", null, ShaderValue.From(g.Component(vertex, 1)),
            ShaderValue.From(g.Constant(new Vector4(definition.FirstDistance, definition.OuterDistance, definition.Rings, definition.BlendDistance))));
        var gridMin = new Vector2(grid.Origin.X, grid.Origin.Z) - grid.Size * .5f;
        Native("oceanFarRest", ShaderValueType.Float3,
            [new("ij", ShaderValueType.Float2), new("grid", ShaderValueType.Float2), new("lo", ShaderValueType.Float2), new("size", ShaderValueType.Float2),
             new("d", ShaderValueType.Float), new("y", ShaderValueType.Float)],
            "float3((lo.x-d)+(size.x+2.0*d)*(ij.x/grid.x),y,(lo.y-d)+(size.y+2.0*d)*(ij.y/grid.y))", ShaderSemantic.WorldPosition);
        ShaderExpr<ShaderFloat3> Rest(ShaderExpr<ShaderFloat> d) => g.Call<ShaderFloat3>("oceanFarRest", null, ShaderValue.From(boundary),
            ShaderValue.From(g.Constant(new Vector2(grid.Width - 1, grid.Height - 1))), ShaderValue.From(g.Constant(gridMin)),
            ShaderValue.From(g.Constant(grid.Size)), ShaderValue.From(d), ShaderValue.From(g.Constant(grid.Origin.Y)));
        var rest = Rest(distance); var edgeRest = Rest(g.Constant(0f));
        // Exact near boundary vertex: position lane and normal lane of the near stream.
        var nearBuffer = b.Buffer("oceanFarNear", near.Vertices, TextureFilter.Nearest, TextureAddress.Clamp);
        Native("oceanFarNearUv", ShaderValueType.Float2, [new("ij", ShaderValueType.Float2), new("lane", ShaderValueType.Float), new("grid", ShaderValueType.Float2)],
            "float2((2.0*ij.x+lane+0.5)/(2.0*grid.x),(ij.y+0.5)/grid.y)");
        ShaderExpr<ShaderFloat4> Near(float lane) => g.Sample(nearBuffer, g.Call<ShaderFloat2>("oceanFarNearUv", null, ShaderValue.From(boundary),
            ShaderValue.From(g.Constant(lane)), ShaderValue.From(g.Constant(new Vector2(grid.Width, grid.Height)))), g.Constant(0f));
        var lane0 = Near(0); var lane1 = Near(1);
        // The factory receives a typed world position; surface positions themselves carry no semantic.
        Native("oceanFarPlain", ShaderValueType.Float3, [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p");
        OceanSurfaceExpressions far = farSurface is null
            ? new(g.Call<ShaderFloat3>("oceanFarPlain", null, ShaderValue.From(rest)), g.Constant(Vector3.UnitX), g.Constant(Vector3.UnitZ))
            : farSurface(b, rest);
        if (!ReferenceEquals(far.Position.Builder, g)) throw new RenderContractException("OCEAN_FAR_FIELD_SURFACE");
        Native("oceanFarNormal", ShaderValueType.Float3, [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "dot(cross(tz,tx),cross(tz,tx))>1e-12?normalize(cross(tz,tx)):float3(asfloat(2143289344))");
        var farNormal = g.Call<ShaderFloat3>("oceanFarNormal", null, ShaderValue.From(far.TangentX), ShaderValue.From(far.TangentZ));
        // Ring 0 has weight exactly 0, so lerp returns the copied near vertex bit for bit.
        Native("oceanFarBlend", ShaderValueType.Float4,
            [new("lane0", ShaderValueType.Float4), new("lane1", ShaderValueType.Float4), new("rest", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("edge", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("farPosition", ShaderValueType.Float3), new("farNormal", ShaderValueType.Float3), new("d", ShaderValueType.Float), new("blend", ShaderValueType.Float),
             new("lo", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("lane", ShaderValueType.Float)],
            "(d<=0.0?(lane<0.5?lane0:lane1):(lane<0.5?float4(lerp(lane0.xyz+float3(rest.x-edge.x,0.0,rest.z-edge.z),farPosition,smoothstep(0.0,blend,d)),"
            + "normalize(lerp(float3(lane0.w,lane1.xy),farNormal,smoothstep(0.0,blend,d))).x)"
            + ":float4(normalize(lerp(float3(lane0.w,lane1.xy),farNormal,smoothstep(0.0,blend,d))).yz,(rest.xz-lo)/size)))");
        Native("oceanFarLane", ShaderValueType.Float, [new("uv", ShaderValueType.Float2), new("width", ShaderValueType.Float)],
            "(frac(floor(uv.x*width)*0.5)<0.25?0.0:1.0)");
        var lane = g.Call<ShaderFloat>("oceanFarLane", null, ShaderValue.From(invocation), ShaderValue.From(g.Constant((float)definition.BufferExtent.Width)));
        var packed = g.Call<ShaderFloat4>("oceanFarBlend", null, ShaderValue.From(lane0), ShaderValue.From(lane1), ShaderValue.From(rest),
            ShaderValue.From(edgeRest), ShaderValue.From(far.Position), ShaderValue.From(farNormal), ShaderValue.From(distance),
            ShaderValue.From(g.Constant(definition.BlendDistance)), ShaderValue.From(g.Constant(gridMin)), ShaderValue.From(g.Constant(grid.Size)),
            ShaderValue.From(lane));
        var shader = b.Build("oceanFarVertices", packed);
        var vertices = composer.Resources.StorageBuffer(id + "-vertices", definition.BufferExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead, RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        composer.Compute(id, vertices, shader); composer.Resources.GeometryVertices(meshId, vertices, bounds);
        return new(definition, meshId, id, bounds, shader, vertices);
    }

    /// <summary>Flat ring topology with the same winding as the near grid. Vertex (ring, k) is index ring*N+k.</summary>
    public static ForwardMesh CreateGeometry(OceanFarFieldDefinition definition, string meshId)
    {
        ArgumentNullException.ThrowIfNull(definition); definition.Validate();
        int n = definition.PerimeterVertexCount; var grid = definition.Grid;
        var gridMin = new Vector2(grid.Origin.X, grid.Origin.Z) - grid.Size * .5f;
        var vertices = new ForwardVertex[definition.VertexCount];
        for (int r = 0; r <= definition.Rings; r++) for (int k = 0; k < n; k++)
        {
            var p = definition.RestPosition(r, k);
            vertices[r * n + k] = new(p, Vector3.UnitY, (new Vector2(p.X, p.Z) - gridMin) / grid.Size);
        }
        var indices = new uint[definition.Rings * n * 6]; int offset = 0;
        for (int r = 0; r < definition.Rings; r++) for (int k = 0; k < n; k++)
        {
            uint a = (uint)(r * n + k), c = (uint)(r * n + (k + 1) % n), b = a + (uint)n, d = c + (uint)n;
            indices[offset++] = a; indices[offset++] = c; indices[offset++] = b;
            indices[offset++] = c; indices[offset++] = d; indices[offset++] = b;
        }
        byte[] vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray(), indexBytes = MemoryMarshal.AsBytes(indices.AsSpan()).ToArray();
        var mesh = new ForwardMesh(meshId, vertices, indices, Convert.ToHexStringLower(SHA256.HashData(vertexBytes.Concat(indexBytes).ToArray())),
            "OceanFarFieldAuthoring.CreateGeometry"); mesh.Validate(); return mesh;
    }
}
