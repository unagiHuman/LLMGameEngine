using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Local-space surface position and two authored derivatives with respect to base-grid world X and Z.
/// A modifier must update the tangents together with the position; these are rendering expressions, not simulation state.</summary>
public readonly record struct OceanSurfaceExpressions(ShaderExpr<ShaderFloat3> Position,
    ShaderExpr<ShaderFloat3> TangentX, ShaderExpr<ShaderFloat3> TangentZ);

/// <summary>One ordinary Compute producer and the explicit generated-geometry consumer. Its Shader is saved through the existing owned pipeline.</summary>
public sealed class OceanGeometryComposition
{
    public OceanGridDefinition Grid { get; }
    public string MeshId { get; }
    public string PassId { get; }
    public RenderGeometryBounds Bounds { get; }
    public RenderShaderDefinition Shader { get; }
    public RenderStorageBuffer Vertices { get; }
    public long VertexBufferBytes => Grid.VertexBufferBytes;
    internal OceanGeometryComposition(OceanGridDefinition grid, string meshId, string passId, RenderGeometryBounds bounds,
        RenderShaderDefinition shader, RenderStorageBuffer vertices)
    { Grid = grid; MeshId = meshId; PassId = passId; Bounds = bounds; Shader = shader; Vertices = vertices; }
    /// <summary>Flat initial vertices and the published indexed-grid topology; the authored Compute supplies every displayed deformation.</summary>
    public ForwardMesh CreateGeometry() => OceanGeometryAuthoring.CreateGeometry(Grid, MeshId);
}

/// <summary>Sample a reusable FFT field before its final geometry producer. No mesh registration or hidden rendering pass is performed.</summary>
public static class OceanFftSurfaceSampling
{
    /// <summary>Sample at periodic parametric lattice UV (x/N,z/N). A half texel maps lattice knots to storage centers.
    /// Linear/Nearest is an explicit field reconstruction choice: positions and tangent fields are interpolated independently.
    /// Height-only tangents use the analytic spectral slope; choppy tangents use periodic FFT-lattice central differences.
    /// Returned position includes the recipe origin and size. This helper is for numerical Compute.</summary>
    public static OceanSurfaceExpressions SampleSurface(this OceanFftFieldComposition field, RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat2> paramUv, string bindingPrefix = "fftField", TextureFilter filter = TextureFilter.Linear)
    {
        ArgumentNullException.ThrowIfNull(field); ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("OCEAN_SURFACE_SHADER_KIND");
        if (bindingPrefix is not { Length: > 0 and <= 24 } || !(char.IsAsciiLetter(bindingPrefix[0]) || bindingPrefix[0] == '_')
            || !bindingPrefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("OCEAN_SURFACE_BINDING_PREFIX");
        if (filter is not (TextureFilter.Nearest or TextureFilter.Linear)) throw new RenderContractException("OCEAN_SURFACE_FILTER");
        var settings = field.Recipe.Settings; int n = settings.Resolution;
        if (field.SpatialBuffer.Format != RenderBufferFormat.Rgba32Float || field.SpatialBuffer.Extent.Width != n || field.SpatialBuffer.Extent.Height != n)
            throw new RenderContractException("OCEAN_SURFACE_BUFFER_LAYOUT");
        var g = shader.Graph; var input = shader.Buffer(bindingPrefix + "Spatial", field.SpatialBuffer, filter, TextureAddress.Repeat);
        string prefix = "oceanSurface_" + bindingPrefix + "_";
        void Native(string name, ShaderValueType result, ShaderNativeParameter[] parameters, string expression)
            => g.RegisterNative(new(prefix + name, result, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanFftSurfaceSampling>", Symbol: prefix + name) });
        Native("tap", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)], "uv+offset");
        ShaderExpr<ShaderFloat4> Read(Vector2 offset) => g.Sample(input, g.Call<ShaderFloat2>(prefix + "tap", null,
            ShaderValue.From(paramUv), ShaderValue.From(g.Constant(offset + new Vector2(.5f / n)))), g.Constant(0f));
        var center = Read(Vector2.Zero);
        ShaderExpr<ShaderFloat3> tx, tz;
        if (field.SpatialLayout == OceanFftSpatialLayout.HeightAndHorizontalDisplacement)
        {
            Native("difference", ShaderValueType.Float4,
                [new("plus", ShaderValueType.Float4), new("minus", ShaderValueType.Float4), new("scale", ShaderValueType.Float)], "(plus-minus)*scale");
            var dx = g.Call<ShaderFloat4>(prefix + "difference", null, ShaderValue.From(Read(new(1f / n, 0))),
                ShaderValue.From(Read(new(-1f / n, 0))), ShaderValue.From(g.Constant(n / (2f * settings.Size.X))));
            var dz = g.Call<ShaderFloat4>(prefix + "difference", null, ShaderValue.From(Read(new(0, 1f / n))),
                ShaderValue.From(Read(new(0, -1f / n))), ShaderValue.From(g.Constant(n / (2f * settings.Size.Y))));
            Native("tangentX", ShaderValueType.Float3, [new("delta", ShaderValueType.Float4), new("lambda", ShaderValueType.Float)],
                "float3(1.0+lambda*delta.y,delta.x,lambda*delta.z)");
            Native("tangentZ", ShaderValueType.Float3, [new("delta", ShaderValueType.Float4), new("lambda", ShaderValueType.Float)],
                "float3(lambda*delta.y,delta.x,1.0+lambda*delta.z)");
            tx = g.Call<ShaderFloat3>(prefix + "tangentX", null, ShaderValue.From(dx), ShaderValue.From(g.Constant(settings.Choppiness)));
            tz = g.Call<ShaderFloat3>(prefix + "tangentZ", null, ShaderValue.From(dz), ShaderValue.From(g.Constant(settings.Choppiness)));
            Native("position", ShaderValueType.Float3,
                [new("uv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3), new("lambda", ShaderValueType.Float)],
                "origin+float3((uv.x-0.5)*size.x+lambda*data.y,data.x,(uv.y-0.5)*size.y+lambda*data.z)");
        }
        else
        {
            Native("tangentX", ShaderValueType.Float3, [new("data", ShaderValueType.Float4)], "float3(1.0,data.z,0.0)");
            Native("tangentZ", ShaderValueType.Float3, [new("data", ShaderValueType.Float4)], "float3(0.0,data.w,1.0)");
            tx = g.Call<ShaderFloat3>(prefix + "tangentX", null, ShaderValue.From(center));
            tz = g.Call<ShaderFloat3>(prefix + "tangentZ", null, ShaderValue.From(center));
            Native("position", ShaderValueType.Float3,
                [new("uv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3), new("lambda", ShaderValueType.Float)],
                "origin+float3((uv.x-0.5)*size.x,data.x,(uv.y-0.5)*size.y)");
        }
        var position = g.Call<ShaderFloat3>(prefix + "position", null, ShaderValue.From(paramUv), ShaderValue.From(center),
            ShaderValue.From(g.Constant(settings.Size)), ShaderValue.From(g.Constant(settings.Origin)), ShaderValue.From(g.Constant(settings.Choppiness)));
        return new(position, tx, tz);
    }
}

/// <summary>Pack an authored local surface into the general Position/Normal/UV geometry stream.
/// Coastal factors, interaction displacement and combined bands can use the same factory without backend effect branches.</summary>
public static class OceanGeometryAuthoring
{
    /// <summary>The factory receives exact base-grid vertex UV. Bounds must cover every position for every allowed Uniform value.
    /// The existing generated-geometry GPU guard checks finite positions, bounds, normals and UV after the normal frame Fence.
    /// Degenerate tangents produce a nonfinite sentinel and reject the frame; no replacement surface is chosen.</summary>
    public static OceanGeometryComposition Build(RenderAuthoringComposer composer, OceanGridDefinition grid, string meshId,
        string id, RenderGeometryBounds bounds, Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceExpressions> factory)
        => Build(composer, grid, meshId, id, bounds, factory, null);

    /// <summary>Optional generic distance quality. The existing factory, fixed UV and complete output
    /// layout remain authoritative; an explicit target policy may evaluate only distant vertices sparsely.</summary>
    public static OceanGeometryComposition Build(RenderAuthoringComposer composer, OceanGridDefinition grid, string meshId,
        string id, RenderGeometryBounds bounds, Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>, OceanSurfaceExpressions> factory,
        GeometryDistanceLodDeclaration? distanceLod)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(factory); grid.Validate(); bounds.Validate();
        bool distanceEnabled = ValidateDistanceLod(distanceLod);
        grid = OceanGeometryGridLod.ResolveGrid(grid);
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128) throw new RenderContractException("GEOMETRY_BUFFER_MESH_ID");
        if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("OCEAN_GEOMETRY_ID");
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        void Native(string name, ShaderValueType result, ShaderNativeParameter[] parameters, string expression)
            => g.RegisterNative(new(name, result, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanGeometryAuthoring>", Symbol: name) });
        var invocation = g.Input<ShaderFloat2>("uv");
        Native("oceanAuthoredGridUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("grid", ShaderValueType.Float2)],
            "float2(floor(floor(uv.x*grid.x*2.0)*0.5)/(grid.x-1.0),floor(uv.y*grid.y)/(grid.y-1.0))");
        var uv = g.Call<ShaderFloat2>("oceanAuthoredGridUv", null, ShaderValue.From(invocation), ShaderValue.From(g.Constant(new Vector2(grid.Width, grid.Height))));
        var surface = factory(b, uv);
        Native("oceanAuthoredNormal", ShaderValueType.Float3, [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "dot(cross(tz,tx),cross(tz,tx))>1e-12?normalize(cross(tz,tx)):float3(asfloat(2143289344))");
        var normal = g.Call<ShaderFloat3>("oceanAuthoredNormal", null, ShaderValue.From(surface.TangentX), ShaderValue.From(surface.TangentZ));
        var packed = BuildVertexPack(b, invocation, surface.Position, normal, uv, grid.Width,
            distanceEnabled ? distanceLod : null);
        var shader = b.Build("oceanAuthoredVertices", packed);
        var vertices = composer.Resources.StorageBuffer(id + "-vertices", grid.BufferExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead, RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        OceanGeometryGridLod.RegisterBuffer(vertices, grid);
        composer.Compute(id, vertices, shader); composer.Resources.GeometryVertices(meshId, vertices, bounds);
        return new(grid, meshId, id, bounds, shader, vertices);
    }

    /// <summary>Produce the ordinary geometry stream and an authored Float4/None vertex field in one ComputePair.
    /// The factory receives the same exact base-grid UV and supplies both the final local surface and numerical data
    /// belonging to that surface. Field values are duplicated in the two vertex lanes; no UV/normal channel is repurposed.
    /// Adds one retained buffer with the geometry's extent and lifetime, without a new Pass, History or vertex ABI.
    /// Bounds and geometry guards retain the ordinary Build contract; nonfinite field values reject the GPU candidate.</summary>
    public static OceanGeometryVertexFieldComposition BuildWithVertexField(RenderAuthoringComposer composer,
        OceanGridDefinition grid, string meshId, string id, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>,
            (OceanSurfaceExpressions Surface, ShaderExpr<ShaderFloat4> Field)> factory)
        => BuildWithVertexField(composer, grid, meshId, id, bounds, factory, null);

    /// <summary>Optional distance quality applied together to geometry and its same-frame field.
    /// Both final buffers retain every authored vertex and the published regular parameter coordinates.</summary>
    public static OceanGeometryVertexFieldComposition BuildWithVertexField(RenderAuthoringComposer composer,
        OceanGridDefinition grid, string meshId, string id, RenderGeometryBounds bounds,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat2>,
            (OceanSurfaceExpressions Surface, ShaderExpr<ShaderFloat4> Field)> factory,
        GeometryDistanceLodDeclaration? distanceLod)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(factory); grid.Validate(); bounds.Validate();
        bool distanceEnabled = ValidateDistanceLod(distanceLod);
        grid = OceanGeometryGridLod.ResolveGrid(grid);
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128) throw new RenderContractException("GEOMETRY_BUFFER_MESH_ID");
        if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("OCEAN_GEOMETRY_ID");
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        void Native(string name, ShaderValueType result, ShaderNativeParameter[] parameters, string expression)
            => g.RegisterNative(new(name, result, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<OceanGeometryAuthoring>", Symbol: name) });
        var invocation = g.Input<ShaderFloat2>("uv");
        Native("oceanAuthoredGridUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("grid", ShaderValueType.Float2)],
            "float2(floor(floor(uv.x*grid.x*2.0)*0.5)/(grid.x-1.0),floor(uv.y*grid.y)/(grid.y-1.0))");
        var uv = g.Call<ShaderFloat2>("oceanAuthoredGridUv", null, ShaderValue.From(invocation), ShaderValue.From(g.Constant(new Vector2(grid.Width, grid.Height))));
        var result = factory(b, uv); var surface = result.Surface;
        if (!ReferenceEquals(surface.Position.Builder, g) || !ReferenceEquals(surface.TangentX.Builder, g)
            || !ReferenceEquals(surface.TangentZ.Builder, g) || !ReferenceEquals(result.Field.Builder, g))
            throw new RenderContractException("OCEAN_VERTEX_FIELD_EXPRESSION_OWNER");
        if (surface.Position.Semantic != ShaderSemantic.None || surface.TangentX.Semantic != ShaderSemantic.None
            || surface.TangentZ.Semantic != ShaderSemantic.None || result.Field.Semantic != ShaderSemantic.None)
            throw new RenderContractException("OCEAN_VERTEX_FIELD_EXPRESSION_SEMANTIC");
        Native("oceanAuthoredNormal", ShaderValueType.Float3, [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "dot(cross(tz,tx),cross(tz,tx))>1e-12?normalize(cross(tz,tx)):float3(asfloat(2143289344))");
        var normal = g.Call<ShaderFloat3>("oceanAuthoredNormal", null, ShaderValue.From(surface.TangentX), ShaderValue.From(surface.TangentZ));
        var packed = BuildVertexPack(b, invocation, surface.Position, normal, uv, grid.Width,
            distanceEnabled ? distanceLod : null);
        // ComputePair's ordinary output guard checks both complete Float4 results.
        // Do not add a writer-only Native guard to the geometry recipe's budget.
        var shader = b.BuildComputePair("oceanAuthoredVerticesWithField", new("vertices", packed), new("field", result.Field));
        var vertices = composer.Resources.StorageBuffer(id + "-vertices", grid.BufferExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead, RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        OceanGeometryGridLod.RegisterBuffer(vertices, grid);
        var fieldBuffer = composer.Resources.StorageBuffer(id + "-field", grid.BufferExtent,
            RenderBufferUsage.All, RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        composer.ComputePair(id, shader, new("vertices", vertices), new("field", fieldBuffer));
        composer.Resources.GeometryVertices(meshId, vertices, bounds);
        var geometry = new OceanGeometryComposition(grid, meshId, id, bounds, shader, vertices);
        return new(geometry, new OceanGeometryVertexField(geometry, fieldBuffer));
    }

    private static bool ValidateDistanceLod(GeometryDistanceLodDeclaration? declaration)
    {
        declaration?.Validate();
        bool enabled = RenderBuildConfiguration.UseGeometryDistanceLod;
        if (enabled && RenderBuildConfiguration.GeometryGridDownsampleLevel != 0)
            throw new RenderContractException("GEOMETRY_DISTANCE_LOD_STATIC_CONFLICT");
        return enabled && declaration is not null;
    }

    private static ShaderExpr<ShaderFloat3> BuildDistanceReference(RenderShaderBuilder builder,
        ShaderExpr<ShaderFloat2> uv, GeometryDistanceLodDeclaration declaration)
    {
        var reference = declaration.ReferencePosition(builder.Graph, uv);
        if (!ReferenceEquals(reference.Builder, builder.Graph) || reference.Semantic != ShaderSemantic.None)
            throw new RenderContractException("GEOMETRY_DISTANCE_LOD_REFERENCE");
        return reference;
    }

    private static ShaderExpr<ShaderFloat4> BuildVertexPack(RenderShaderBuilder builder, ShaderExpr<ShaderFloat2> invocation,
        ShaderExpr<ShaderFloat3> position, ShaderExpr<ShaderFloat3> normal, ShaderExpr<ShaderFloat2> uv, int width,
        GeometryDistanceLodDeclaration? declaration)
    {
        var graph = builder.Graph;
        const string marker = "engineGeometryDistanceLodRecord";
        string name = declaration is null ? "oceanAuthoredVertexPack" : marker;
        ShaderNativeParameter[] parameters = [new("invocation", ShaderValueType.Float2), new("position", ShaderValueType.Float3),
            new("normal", ShaderValueType.Float3), new("uv", ShaderValueType.Float2), new("width", ShaderValueType.Float)];
        ShaderValue[] values = [ShaderValue.From(invocation), ShaderValue.From(position), ShaderValue.From(normal),
            ShaderValue.From(uv), ShaderValue.From(graph.Constant((float)width))];
        if (declaration is not null)
        {
            var reference = BuildDistanceReference(builder, uv, declaration);
            var settings = graph.Constant(new Vector4(declaration.NearDistance, declaration.TransitionDistance,
                declaration.MaximumDisplacementRadius, declaration.FarStride));
            parameters = [.. parameters, new("reference", ShaderValueType.Float3), new("settings", ShaderValueType.Float4)];
            values = [.. values, ShaderValue.From(reference), ShaderValue.From(settings)];
        }
        graph.RegisterNative(new(name, ShaderValueType.Float4, ShaderSemantic.None, parameters,
            "frac(floor(invocation.x*width*2.0)*0.5)<0.25?float4(position,normal.x):float4(normal.yz,uv)",
            [ShaderStage.Compute], ["float32"])
        { Source = new(declaration is null ? "<OceanGeometryAuthoring>" : "<GeometryDistanceLodDeclaration>", Symbol: name) });
        return graph.Call<ShaderFloat4>(name, null, values);
    }

    /// <summary>Create the fixed indexed topology independently of the displacement producer.</summary>
    public static ForwardMesh CreateGeometry(OceanGridDefinition grid, string meshId)
    { grid.Validate(); return OceanWaveAuthoring.Build(grid, [new(Vector2.UnitX, 0f, 1f)]).CreateGeometry(meshId); }
}
