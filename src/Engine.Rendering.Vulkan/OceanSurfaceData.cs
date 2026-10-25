using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Reconstruction domains are deliberately distinct. A continuous recipe is not its raster approximation.</summary>
public enum OceanSurfaceDataDomain { ParametricRecipe, GeneratedTriangles, RasterPixel }
public enum OceanSurfaceQuerySpace { GridUv, WorldRestXZ }
public enum OceanSurfaceCoordinateSpace { Generated, World }

[Flags]
public enum OceanSurfaceDataChannels
{
    Position = 1, DeformationBasis = 2, ParameterTimeDerivative = 4, RenderedNormal = 8,
    AuthoredContact = 16, FoamMaterial = 32, OpticalShading = 64
}

/// <summary>A query is either normalized undeformed grid UV or a Y-up world rest position.
/// Neither is transported foam material coordinates. It declares no inverse mapping.</summary>
public sealed class OceanSurfaceQuery
{
    internal ShaderValue Value { get; }
    public OceanSurfaceQuerySpace Space { get; }
    public int NodeId => Value.NodeId;
    private OceanSurfaceQuery(ShaderValue value, OceanSurfaceQuerySpace space) { Value = value; Space = space; }
    public static OceanSurfaceQuery GridUv(ShaderExpr<ShaderFloat2> uv) => new(ShaderValue.From(uv), OceanSurfaceQuerySpace.GridUv);
    public static OceanSurfaceQuery WorldRest(ShaderExpr<ShaderFloat3> rest) => new(ShaderValue.From(rest), OceanSurfaceQuerySpace.WorldRestXZ);
    public ShaderExpr<ShaderFloat2> RequireGridUv(RenderShaderBuilder shader)
    {
        OceanSurfaceData.RequireQuery(shader, this);
        if (Space != OceanSurfaceQuerySpace.GridUv) throw new RenderContractException("OCEAN_DATA_QUERY_SPACE");
        return new(shader.Graph, NodeId);
    }
    public ShaderExpr<ShaderFloat3> RequireWorldRest(RenderShaderBuilder shader)
    {
        OceanSurfaceData.RequireQuery(shader, this);
        if (Space != OceanSurfaceQuerySpace.WorldRestXZ) throw new RenderContractException("OCEAN_DATA_QUERY_SPACE");
        return new(shader.Graph, NodeId);
    }
}

/// <summary>Pre-Film, pre-relief authored water/ground contact. Thickness is the runup model's
/// water thickness, not post-fold raster depth or an optical ray length. Flow is authored XZ foam
/// advection in metres/second, not physical fluid velocity. Terrain is sampled at the contact point.</summary>
public sealed record OceanSurfaceAuthoredContact(ShaderCoastalRunupSample Water, ShaderWorldTerrainHeightSample Ground);

/// <summary>Development inspection only; IDs are author labels, not proof of equal GPU generations.</summary>
public sealed record OceanSurfaceDataDescription(string Id, OceanSurfaceDataDomain Domain,
    OceanSurfaceCoordinateSpace Coordinates, OceanSurfaceQuerySpace? QuerySpace,
    OceanSurfaceDataChannels Channels, string? VertexResourceId, bool HasRasterView);

/// <summary>Immutable same-graph C# data contract. Bundles existing expressions without allocating
/// nodes, Native functions, resources, passes or clocks. Missing channels fail explicitly. Parameter
/// dPosition/dTime, authored contact and transported material state keep their different meanings.
/// This object is build-time data, not simulation state or a GPU snapshot.</summary>
public sealed class OceanSurfaceData
{
    private readonly RenderShaderBuilder owner;
    private readonly OceanSurfaceExpressions? parametric;
    private readonly OceanSurfaceTemporalExpressions? temporal;
    private readonly ShaderOceanRenderedSurfaceSample? rendered;
    private readonly OceanSurfaceAuthoredContact? contact;
    private readonly ShaderWaterFoamMaterialSample? material;
    private readonly ShaderWaterSurfaceShading? shading;
    public string Id { get; }
    public OceanSurfaceDataDomain Domain { get; }
    public OceanSurfaceCoordinateSpace Coordinates { get; }
    public OceanSurfaceQuery? Query { get; }
    public ShaderExpr<ShaderFloat3> Position { get; }
    /// <summary>Actual declared current generated vertex resource, when this is a triangle sample.</summary>
    public OceanGeometryComposition? Geometry { get; }
    /// <summary>Actual current View used for raster Position/Normal, when this is a raster sample.</summary>
    public IRenderScreenOutputs? RasterView { get; }
    public OceanSurfaceDataChannels Channels => OceanSurfaceDataChannels.Position
        | (parametric.HasValue ? OceanSurfaceDataChannels.DeformationBasis : 0)
        | (temporal.HasValue ? OceanSurfaceDataChannels.ParameterTimeDerivative : 0)
        | (rendered.HasValue ? OceanSurfaceDataChannels.RenderedNormal : 0)
        | (contact is not null ? OceanSurfaceDataChannels.AuthoredContact : 0)
        | (material is not null ? OceanSurfaceDataChannels.FoamMaterial : 0)
        | (shading is not null ? OceanSurfaceDataChannels.OpticalShading : 0);

    private OceanSurfaceData(RenderShaderBuilder owner, string id, OceanSurfaceDataDomain domain,
        OceanSurfaceCoordinateSpace coordinates, OceanSurfaceQuery? query, ShaderExpr<ShaderFloat3> position,
        OceanSurfaceExpressions? parametric = null, OceanSurfaceTemporalExpressions? temporal = null,
        ShaderOceanRenderedSurfaceSample? rendered = null, OceanGeometryComposition? geometry = null,
        IRenderScreenOutputs? rasterView = null, OceanSurfaceAuthoredContact? contact = null,
        ShaderWaterFoamMaterialSample? material = null, ShaderWaterSurfaceShading? shading = null)
    {
        this.owner = owner; Id = id; Domain = domain; Coordinates = coordinates; Query = query; Position = position;
        this.parametric = parametric; this.temporal = temporal; this.rendered = rendered; Geometry = geometry;
        RasterView = rasterView; this.contact = contact; this.material = material; this.shading = shading;
    }

    public static OceanSurfaceData FromParametric(RenderShaderBuilder shader, string id, OceanSurfaceQuery query,
        OceanSurfaceExpressions surface)
    {
        Header(shader, id); RequireQuery(shader, query); OceanSurfaceAuthoring.RequireSurface(shader, surface);
        return new(shader, id, OceanSurfaceDataDomain.ParametricRecipe, Space(surface.Position), query,
            surface.Position, parametric: surface);
    }

    /// <summary>Derivative is at fixed undeformed parameter. It is neither material velocity nor Motion.</summary>
    public static OceanSurfaceData FromTemporal(RenderShaderBuilder shader, string id, OceanSurfaceQuery query,
        OceanSurfaceTemporalExpressions surface)
    {
        Header(shader, id); RequireQuery(shader, query); OceanSurfaceTemporalAuthoring.Require(shader, surface);
        return new(shader, id, OceanSurfaceDataDomain.ParametricRecipe, Space(surface.Surface.Position), query,
            surface.Surface.Position, parametric: surface.Surface, temporal: surface);
    }

    /// <summary>Current triangle interpolation and its normalized interpolated vertex Normal. The author
    /// supplies the result from the actual Geometry sampler and the same query; construction validates
    /// graph ownership/space and retains the real resource, but cannot prove arbitrary author's formulas equal.</summary>
    public static OceanSurfaceData FromRendered(RenderShaderBuilder shader, string id, OceanGeometryComposition geometry,
        OceanSurfaceQuery query, ShaderOceanRenderedSurfaceSample surface)
    {
        Header(shader, id); ArgumentNullException.ThrowIfNull(geometry); RequireQuery(shader, query);
        var space = RequireRendered(shader, surface);
        bool Vertex(ColorSampleBinding binding) => ReferenceEquals(binding.BufferProducer, geometry.Vertices);
        if (!shader.HasSampleDependency(surface.Position, Vertex) || !shader.HasSampleDependency(surface.Normal, Vertex))
            throw new RenderContractException("OCEAN_DATA_GEOMETRY_DEPENDENCY");
        return new(shader, id, OceanSurfaceDataDomain.GeneratedTriangles, space, query,
            surface.Position, rendered: surface, geometry: geometry);
    }

    /// <summary>Current same-View pixel position and geometric Normal already reconstructed by the caller.
    /// No UV, depth read or inverse map is introduced. Optical shading remains a separate optional channel.</summary>
    public static OceanSurfaceData FromRaster(RenderShaderBuilder shader, string id, IRenderScreenOutputs view,
        ShaderExpr<ShaderFloat3> position, ShaderExpr<ShaderFloat3> geometricNormal)
    {
        Header(shader, id); ArgumentNullException.ThrowIfNull(view);
        Require(shader, position, ShaderSemantic.WorldPosition); Require(shader, geometricNormal, ShaderSemantic.WorldNormal);
        if (!shader.HasSampleDependency(position, binding => ReferenceEquals(binding.DepthProducer, view.Depth))
            || !shader.HasSampleDependency(geometricNormal, binding => ReferenceEquals(binding.NormalProducer, view.Normal)))
            throw new RenderContractException("OCEAN_DATA_VIEW_DEPENDENCY");
        return new(shader, id, OceanSurfaceDataDomain.RasterPixel, OceanSurfaceCoordinateSpace.World, null,
            position, rendered: new(position, geometricNormal), rasterView: view);
    }

    public OceanSurfaceData WithAuthoredContact(RenderShaderBuilder shader, ShaderCoastalRunupSample water,
        ShaderWorldTerrainHeightSample ground)
    {
        RequireOwner(shader); ArgumentNullException.ThrowIfNull(water); ArgumentNullException.ThrowIfNull(ground);
        if (Domain != OceanSurfaceDataDomain.ParametricRecipe) throw new RenderContractException("OCEAN_DATA_CONTACT_DOMAIN");
        Require(shader, water.Signal, ShaderSemantic.None); Require(shader, water.SurfaceHeight, ShaderSemantic.None);
        Require(shader, water.HeightGradient, ShaderSemantic.None); Require(shader, water.Thickness, ShaderSemantic.None);
        Require(shader, water.Flow, ShaderSemantic.None); Require(shader, water.Contact, ShaderSemantic.None);
        Require(shader, water.CoastalWeight, ShaderSemantic.None); Require(shader, ground.Height, ShaderSemantic.None);
        Require(shader, ground.WorldGradient, ShaderSemantic.None);
        return Copy(contact: new(water, ground));
    }

    /// <summary>Attach existing mass-mean age/birth coordinates, without creating or sampling History.</summary>
    public OceanSurfaceData WithFoamMaterial(RenderShaderBuilder shader, ShaderWaterFoamMaterialSample value)
    {
        RequireOwner(shader); ArgumentNullException.ThrowIfNull(value);
        Require(shader, value.Coverage, ShaderSemantic.None); Require(shader, value.Age, ShaderSemantic.None);
        Require(shader, value.MaterialCoordinate, ShaderSemantic.None);
        return Copy(material: value);
    }

    /// <summary>Optical Normal (including explicitly authored residual detail) and world filter width,
    /// distinct from the geometric Normal. Does not recompute either field.</summary>
    public OceanSurfaceData WithOpticalShading(RenderShaderBuilder shader, ShaderWaterSurfaceShading value)
    {
        RequireOwner(shader); ArgumentNullException.ThrowIfNull(value);
        if (Coordinates != OceanSurfaceCoordinateSpace.World) throw new RenderContractException("OCEAN_DATA_SHADING_SPACE");
        Require(shader, value.Normal, ShaderSemantic.WorldNormal); Require(shader, value.Footprint, ShaderSemantic.None);
        return Copy(shading: value);
    }

    public OceanSurfaceExpressions RequireParametric(RenderShaderBuilder shader)
    { RequireOwner(shader); return parametric ?? throw new RenderContractException("OCEAN_DATA_PARAMETRIC_UNAVAILABLE"); }
    public OceanSurfaceTemporalExpressions RequireTemporal(RenderShaderBuilder shader)
    { RequireOwner(shader); return temporal ?? throw new RenderContractException("OCEAN_DATA_TEMPORAL_UNAVAILABLE"); }
    public ShaderOceanRenderedSurfaceSample RequireRendered(RenderShaderBuilder shader)
    { RequireOwner(shader); return rendered ?? throw new RenderContractException("OCEAN_DATA_RENDERED_UNAVAILABLE"); }
    public OceanSurfaceAuthoredContact RequireAuthoredContact(RenderShaderBuilder shader)
    { RequireOwner(shader); return contact ?? throw new RenderContractException("OCEAN_DATA_CONTACT_UNAVAILABLE"); }
    public ShaderWaterFoamMaterialSample RequireFoamMaterial(RenderShaderBuilder shader)
    { RequireOwner(shader); return material ?? throw new RenderContractException("OCEAN_DATA_MATERIAL_UNAVAILABLE"); }
    public ShaderWaterSurfaceShading RequireOpticalShading(RenderShaderBuilder shader)
    { RequireOwner(shader); return shading ?? throw new RenderContractException("OCEAN_DATA_SHADING_UNAVAILABLE"); }
    public OceanSurfaceDataDescription Inspect() => new(Id, Domain, Coordinates, Query?.Space, Channels,
        Geometry?.Vertices.ResourceId, RasterView is not null);

    private OceanSurfaceData Copy(OceanSurfaceAuthoredContact? contact = null,
        ShaderWaterFoamMaterialSample? material = null, ShaderWaterSurfaceShading? shading = null)
        => new(owner, Id, Domain, Coordinates, Query, Position, parametric, temporal, rendered, Geometry, RasterView,
            contact ?? this.contact, material ?? this.material, shading ?? this.shading);

    internal void RequireOwner(RenderShaderBuilder shader)
    { if (!ReferenceEquals(owner, shader)) throw new RenderContractException("OCEAN_DATA_OWNER"); }
    private static OceanSurfaceCoordinateSpace Space(ShaderExpr<ShaderFloat3> position)
        => position.Semantic == ShaderSemantic.WorldPosition ? OceanSurfaceCoordinateSpace.World : OceanSurfaceCoordinateSpace.Generated;
    private static OceanSurfaceCoordinateSpace RequireRendered(RenderShaderBuilder shader, ShaderOceanRenderedSurfaceSample surface)
    {
        if (!ReferenceEquals(surface.Position.Builder, shader.Graph)) throw new RenderContractException("OCEAN_DATA_EXPRESSION_OWNER");
        if (surface.Position.Semantic is not (ShaderSemantic.None or ShaderSemantic.WorldPosition))
            throw new RenderContractException("OCEAN_DATA_POSITION_SEMANTIC");
        Require(shader, surface.Position, surface.Position.Semantic);
        var space = Space(surface.Position);
        Require(shader, surface.Normal, space == OceanSurfaceCoordinateSpace.World ? ShaderSemantic.WorldNormal : ShaderSemantic.None);
        return space;
    }
    private static void Header(RenderShaderBuilder shader, string id)
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("OCEAN_DATA_SHADER_KIND");
        if (id is not { Length: > 0 and <= 48 } || !char.IsAsciiLetter(id[0])
            || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("OCEAN_DATA_ID");
    }
    internal static void RequireQuery(RenderShaderBuilder shader, OceanSurfaceQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!ReferenceEquals(query.Value.Builder, shader.Graph)) throw new RenderContractException("OCEAN_DATA_QUERY_OWNER");
        var node = shader.Graph.Node(query.NodeId);
        if (query.Space == OceanSurfaceQuerySpace.GridUv
            ? node.Type != ShaderValueType.Float2 || node.Semantic != ShaderSemantic.None
            : node.Type != ShaderValueType.Float3 || node.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("OCEAN_DATA_QUERY_SEMANTIC");
    }
    private static void Require<T>(RenderShaderBuilder shader, ShaderExpr<T> expression, ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(expression.Builder, shader.Graph)) throw new RenderContractException("OCEAN_DATA_EXPRESSION_OWNER");
        if (expression.Semantic != semantic) throw new RenderContractException("OCEAN_DATA_EXPRESSION_SEMANTIC");
    }
}

/// <summary>Replaceable pure public C# factory. Call once on a builder and reuse the returned record
/// among consumers. Sampling never invents missing channels or implicitly memoizes a mutable closure.</summary>
public sealed class OceanSurfaceDataRecipe
{
    private readonly Func<RenderShaderBuilder, OceanSurfaceQuery, OceanSurfaceData> sample;
    public OceanSurfaceDataRecipe(Func<RenderShaderBuilder, OceanSurfaceQuery, OceanSurfaceData> sample)
    { ArgumentNullException.ThrowIfNull(sample); this.sample = sample; }
    public OceanSurfaceData Sample(RenderShaderBuilder shader, OceanSurfaceQuery query)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(query);
        OceanSurfaceData.RequireQuery(shader, query);
        var result = sample(shader, query) ?? throw new RenderContractException("OCEAN_DATA_RECIPE_NULL");
        result.RequireOwner(shader);
        if (!ReferenceEquals(result.Query, query)) throw new RenderContractException("OCEAN_DATA_RECIPE_QUERY");
        return result;
    }
}
