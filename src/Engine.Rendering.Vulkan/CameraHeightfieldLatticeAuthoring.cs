using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum CameraHeightfieldLatticeDeformation { HeightOnly, Choppy }
public enum CameraHeightfieldLatticeTopology { Rectangle, StitchedRings }
/// <summary>Snapped retains the original integer-cell placement. SmoothCell continuously translates
/// the same indexed rectangle through each smallest cell with a monotone C1 cubic. This is not a
/// topology/ring morph, wave clock change, or a guarantee of exact sampled-height continuity.</summary>
public enum CameraHeightfieldLatticeTracking { Snapped, SmoothCell }

/// <summary>Three nested density bands in one indexed rectangle. Shared vertices and unchanged
/// indices join the bands; this is not independently stitched clipmap rings. Each axis uses cell
/// scales .5 / 1 / 2 in the central half, the next quarter and the outer quarter of parameter UV.</summary>
public sealed record CameraHeightfieldLatticeLod
{
    public float NearCellScale => .5f;
    public float MiddleCellScale => 1f;
    public float FarCellScale => 2f;
}

/// <summary>Bounded camera-following height field on the existing fixed rectangular index/UV layout.
/// Placement is anchored in world space. Camera offset positions the grid's centre, not the wave phase.</summary>
public sealed record CameraHeightfieldLatticeDefinition(OceanGridDefinition Grid,
    Vector2 MinimumCorner, Vector2 MaximumCorner, float MinimumHeight, float MaximumHeight)
{
    public Vector2 SnapAnchor { get; init; }
    public Vector2 CameraOffset { get; init; }
    public CameraHeightfieldLatticeDeformation Deformation { get; init; }
    public CameraHeightfieldLatticeTopology Topology { get; init; }
    public CameraHeightfieldLatticeLod? Lod { get; init; }
    public CameraHeightfieldLatticeTracking Tracking { get; init; }
    /// <summary>Smallest cell and world snap step. LOD retains the same complete world extent.</summary>
    public Vector2 CellSize => Grid.Size / new Vector2(Grid.Width - 1, Grid.Height - 1) * (Lod is null ? 1 : .5f);
    public RenderGeometryBounds Bounds => new(new(MinimumCorner.X, MinimumHeight, MinimumCorner.Y),
        new(MaximumCorner.X + Grid.Size.X, MaximumHeight, MaximumCorner.Y + Grid.Size.Y));
    public void Validate()
    {
        Grid.Validate();
        if (Deformation != CameraHeightfieldLatticeDeformation.HeightOnly)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_CHOPPY_UNSUPPORTED");
        if (Topology != CameraHeightfieldLatticeTopology.Rectangle)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_RING_TOPOLOGY_UNSUPPORTED");
        if (!Enum.IsDefined(Tracking))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_TRACKING");
        if (Lod is not null && ((Grid.Width - 1) % 8 != 0 || (Grid.Height - 1) % 8 != 0))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_LOD_GRID_SHAPE");
        static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
        if (!Finite(MinimumCorner) || !Finite(MaximumCorner) || !Finite(SnapAnchor) || !Finite(CameraOffset)
            || MinimumCorner.X > MaximumCorner.X || MinimumCorner.Y > MaximumCorner.Y
            || !float.IsFinite(MinimumHeight) || !float.IsFinite(MaximumHeight) || MinimumHeight > MaximumHeight
            || MathF.Max(MathF.Abs(MinimumHeight), MathF.Abs(MaximumHeight)) > 1000000
            || MathF.Max(MathF.Abs(MinimumCorner.X), MathF.Abs(MinimumCorner.Y)) > 100000
            || MathF.Max(MathF.Abs(MaximumCorner.X), MathF.Abs(MaximumCorner.Y)) > 100000
            || MathF.Max(MathF.Abs(SnapAnchor.X), MathF.Abs(SnapAnchor.Y)) > 100000
            || MathF.Max(MathF.Abs(CameraOffset.X), MathF.Abs(CameraOffset.Y)) > 100000
            || Grid.Origin.Y != 0 || Grid.Size.X < .01f || Grid.Size.Y < .01f)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_DOMAIN");
        for (int axis = 0; axis < 2; axis++)
        {
            double step = axis == 0 ? CellSize.X : CellSize.Y, anchor = axis == 0 ? SnapAnchor.X : SnapAnchor.Y;
            double low = axis == 0 ? MinimumCorner.X : MinimumCorner.Y, high = axis == 0 ? MaximumCorner.X : MaximumCorner.Y;
            // The saved GPU stream is f32. Refuse a placement domain where cancellation/rounding can
            // exceed the common 0.002-cell alignment check; this API does not implement a floating origin.
            if ((Math.Abs(anchor) + Math.Max(Math.Abs(low), Math.Abs(high))) / step > 4096)
                throw new RenderContractException("CAMERA_HEIGHTFIELD_SNAP_PRECISION");
            if (Math.Ceiling((low - anchor) / step) > Math.Floor((high - anchor) / step))
                throw new RenderContractException("CAMERA_HEIGHTFIELD_EMPTY_SNAP_DOMAIN");
        }
        Bounds.Validate();
    }
    /// <summary>Map fixed indexed-grid parameter UV to undeformed world offset from the accepted
    /// corner. Piecewise affine within every cell, so raster UV and rendered world XZ agree.</summary>
    public Vector2 ParameterToWorldOffset(Vector2 parameterUv)
    {
        Validate();
        if (!float.IsFinite(parameterUv.X) || !float.IsFinite(parameterUv.Y)
            || parameterUv.X is < 0 or > 1 || parameterUv.Y is < 0 or > 1)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_PARAMETER_UV");
        if (Lod is null) return parameterUv * Grid.Size;
        static float Axis(float uv)
        {
            double p = uv - .5, a = Math.Abs(p);
            double mapped = .5 * a + .5 * Math.Max(a - .25, 0) + Math.Max(a - .375, 0);
            return (float)(.5 + Math.Sign(p) * mapped);
        }
        return new Vector2(Axis(parameterUv.X), Axis(parameterUv.Y)) * Grid.Size;
    }
    /// <summary>Inverse world-offset map. Finite offsets outside the rectangle are deliberately
    /// extrapolated to parameter UV outside [0,1], allowing Motion to invalidate new exposure.</summary>
    public Vector2 WorldOffsetToParameter(Vector2 worldOffset)
    {
        Validate();
        if (!float.IsFinite(worldOffset.X) || !float.IsFinite(worldOffset.Y))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_WORLD_OFFSET");
        var normalized = worldOffset / Grid.Size;
        if (!float.IsFinite(normalized.X) || !float.IsFinite(normalized.Y))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_WORLD_OFFSET");
        if (Lod is null) return normalized;
        static float Axis(float offset)
        {
            double p = offset - .5, a = Math.Abs(p);
            double mapped = 2 * Math.Min(a, .125) + Math.Min(Math.Max(a - .125, 0), .125)
                + .5 * Math.Max(a - .25, 0);
            return (float)(.5 + Math.Sign(p) * mapped);
        }
        return new(Axis(normalized.X), Axis(normalized.Y));
    }
    /// <summary>Bounded world placement using the declared tracking policy. SmoothCell evaluates
    /// floor(q)+smoothstep(frac(q)): corner position and its Camera derivative are continuous at cell
    /// boundaries, with maximum speed 1.5 times the Camera speed. Away from domain clamping the
    /// tracking error is at most sqrt(3)/18 of one smallest cell. No frame state or time input is used.</summary>
    public CameraHeightfieldLatticePlacement SnapCamera(Vector3 eye)
    {
        Validate();
        if (!float.IsFinite(eye.X) || !float.IsFinite(eye.Y) || !float.IsFinite(eye.Z)
            || MathF.Max(MathF.Abs(eye.X), MathF.Abs(eye.Z)) > 100000)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_CAMERA");
        Vector2 requested = new(eye.X + CameraOffset.X - Grid.Size.X / 2, eye.Z + CameraOffset.Y - Grid.Size.Y / 2);
        float Axis(float value, float anchor, float step, float low, float high, out bool clamped)
        {
            double q = ((double)value - anchor) / step;
            double cell = Math.Floor(q), minimum = Math.Ceiling(((double)low - anchor) / step);
            if (Tracking == CameraHeightfieldLatticeTracking.SmoothCell)
            {
                double t = q - cell;
                cell += t * t * (3 - 2 * t);
            }
            double maximum = Math.Floor(((double)high - anchor) / step), accepted = Math.Clamp(cell, minimum, maximum);
            clamped = accepted != cell; return (float)(anchor + accepted * step);
        }
        float x = Axis(requested.X, SnapAnchor.X, CellSize.X, MinimumCorner.X, MaximumCorner.X, out bool cx);
        float z = Axis(requested.Y, SnapAnchor.Y, CellSize.Y, MinimumCorner.Y, MaximumCorner.Y, out bool cz);
        var placement = new CameraHeightfieldLatticePlacement(new(x, z), requested, cx || cz);
        ValidateCorner(placement.Corner); return placement;
    }
    public void ValidateCorner(Vector2 corner)
    {
        Validate();
        bool Axis(float p, float a, float step, float low, float high)
        {
            if (!float.IsFinite(p) || p < low || p > high) return false;
            if (Tracking == CameraHeightfieldLatticeTracking.SmoothCell) return true;
            double index = ((double)p - a) / step;
            return Math.Abs(index - Math.Round(index)) <= .002;
        }
        if (!Axis(corner.X, SnapAnchor.X, CellSize.X, MinimumCorner.X, MaximumCorner.X)
            || !Axis(corner.Y, SnapAnchor.Y, CellSize.Y, MinimumCorner.Y, MaximumCorner.Y))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_CORNER");
    }
}

public readonly record struct CameraHeightfieldLatticePlacement(Vector2 Corner, Vector2 RequestedCorner, bool WasClamped);
/// <summary>Absolute world Y and its derivatives in world X/Z. Horizontal positions belong to the lattice.</summary>
public readonly record struct ShaderCameraHeightfieldSurface(ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat2> Gradient);
public readonly record struct CameraHeightfieldPreviousPoint(Vector3 WorldPosition, Vector2 PreviousParameterUv, bool Valid);

public sealed class CameraHeightfieldLatticeComposition
{
    public CameraHeightfieldLatticeDefinition Definition { get; }
    public OceanGeometryComposition Geometry { get; }
    /// <summary>The single last-successful geometry History. BuildMotion reuses this owner; no second vertex History is created.</summary>
    public RenderHistory PreviousVertices { get; }
    public RenderShaderParameter<ShaderFloat2> Corner { get; }
    public CameraHeightfieldLatticePlacement InitialPlacement { get; }
    internal CameraHeightfieldLatticeComposition(CameraHeightfieldLatticeDefinition definition, OceanGeometryComposition geometry,
        RenderHistory previous, RenderShaderParameter<ShaderFloat2> corner, CameraHeightfieldLatticePlacement placement)
    { Definition = definition; Geometry = geometry; PreviousVertices = previous; Corner = corner; InitialPlacement = placement; }
    public RenderShaderDefinition WithCorner(Vector2 value)
    { Definition.ValidateCorner(value); return Geometry.Shader.WithParameter(Corner, value); }
    public RenderShaderDefinition WithCameraEye(Vector3 eye) => WithCorner(Definition.SnapCamera(eye).Corner);
    /// <summary>Current world-rest XZ to this lattice's parameter coordinates. Reads the current corner from
    /// the retained stream, so consumers use the actual accepted producer rather than a second CPU origin.
    /// Coordinates outside the current rectangle are explicitly rejected by the ordinary rendered-surface reader.</summary>
    public ShaderOceanRenderedSurfaceSample SampleRenderedSurfaceAtWorldRest(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldRest, string bindingPrefix = "cameraLattice")
    {
        ArgumentNullException.ThrowIfNull(shader);
        if (shader.Kind != RenderShaderKind.Compute || !ReferenceEquals(worldRest.Builder, shader.Graph)
            || worldRest.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_READER_CONTRACT");
        if (bindingPrefix is not { Length: > 0 and <= 18 } || !(char.IsAsciiLetter(bindingPrefix[0]) || bindingPrefix[0] == '_')
            || !bindingPrefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_READER_PREFIX");
        var g = shader.Graph;
        var origin = g.LoadBufferTexel(shader.Buffer(bindingPrefix + "Origin", Geometry.Vertices, TextureFilter.Nearest), g.Constant(Vector2.Zero));
        CameraHeightfieldLatticeAuthoring.Native(g, "cameraHeightfieldWorldUv", ShaderValueType.Float2, ShaderSemantic.None,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("corner", ShaderValueType.Float4), new("size", ShaderValueType.Float2)],
            "all((asuint(world)&2139095040)!=2139095040)&&all((asuint(corner)&2139095040)!=2139095040)?(world.xz-corner.xz)/size:float2(asfloat(2143289344))");
        var uv = g.Call<ShaderFloat2>("cameraHeightfieldWorldUv", null, ShaderValue.From(worldRest), ShaderValue.From(origin), ShaderValue.From(g.Constant(Definition.Grid.Size)));
        if (Definition.Lod is not null) uv = CameraHeightfieldLatticeAuthoring.MapLodInverse(g, uv);
        return Geometry.SampleRenderedSurface(shader, uv, bindingPrefix, OceanGeometrySampleSpace.IdentityWorld);
    }
}

/// <summary>Public rectangular, height-only camera lattice. A moving grid is an author choice and never
/// substitutes for choppy surfaces/rings. One vertex producer, one previous-vertex History and one optional
/// Motion producer replace the corresponding fixed-grid declarations. No backend, ABI or capacity changes.</summary>
public static class CameraHeightfieldLatticeAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    // Separate small graph calls keep each Native inside the existing expression bound. The null-LOD
    // path never declares these functions and retains the old serialized shader source exactly.
    private static string LodForward(string uv)
    {
        string p = "(" + uv + "-float2(0.5))", a = "abs(" + p + ")";
        return "(float2(0.5)+sign(" + p + ")*(0.5*" + a + "+0.5*max(" + a
            + "-float2(0.25),float2(0.0))+max(" + a + "-float2(0.375),float2(0.0))))";
    }
    private static string LodInverse(string offset)
    {
        string p = "(" + offset + "-float2(0.5))", a = "abs(" + p + ")";
        return "(float2(0.5)+sign(" + p + ")*(2.0*min(" + a + ",float2(0.125))"
            + "+min(max(" + a + "-float2(0.125),float2(0.0)),float2(0.125))"
            + "+0.5*max(" + a + "-float2(0.25),float2(0.0))))";
    }
    internal static ShaderExpr<ShaderFloat2> MapLodForward(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> uv)
    {
        Native(g, "cameraLodForward", ShaderValueType.Float2, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2)], LodForward("uv"));
        return g.Call<ShaderFloat2>("cameraLodForward", null, ShaderValue.From(uv));
    }
    internal static ShaderExpr<ShaderFloat2> MapLodInverse(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> offset)
    {
        Native(g, "cameraLodInverse", ShaderValueType.Float2, ShaderSemantic.None,
            [new("offset", ShaderValueType.Float2)], LodInverse("offset"));
        return g.Call<ShaderFloat2>("cameraLodInverse", null, ShaderValue.From(offset));
    }
    private const string HistoryMetadataValid = "(all(a==0.0)&&all(b==0.0))||(all((asuint(a)&2139095040)!=2139095040)"
        + "&&all((asuint(b)&2139095040)!=2139095040)&&all(a.xz>=domain.xy)&&all(a.xz<=domain.zw)"
        + "&&a.y>=heights.x&&a.y<=heights.y&&dot(float3(a.w,b.xy),float3(a.w,b.xy))>=0.5"
        + "&&dot(float3(a.w,b.xy),float3(a.w,b.xy))<=1.5&&all(b.zw==0.0)";
    private static string AlignmentValid(CameraHeightfieldLatticeDefinition d, string position)
        => d.Tracking == CameraHeightfieldLatticeTracking.SmoothCell ? ""
            : "&&all(abs((" + position + "-anchor)/step-round((" + position + "-anchor)/step))<=0.002)";
    private static string HistoryValid(CameraHeightfieldLatticeDefinition d)
        => HistoryMetadataValid + AlignmentValid(d, "a.xz") + ")";
    internal static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = new("<CameraHeightfieldLatticeAuthoring>", Symbol: name) });
    private static ShaderNativeParameter[] HistoryParameters => [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4),
        new("domain", ShaderValueType.Float4), new("heights", ShaderValueType.Float2), new("anchor", ShaderValueType.Float2), new("step", ShaderValueType.Float2)];
    private static ShaderValue[] HistoryValues(ShaderGraphBuilder g, CameraHeightfieldLatticeDefinition d,
        ShaderExpr<ShaderFloat4> a, ShaderExpr<ShaderFloat4> b) => [ShaderValue.From(a), ShaderValue.From(b),
        ShaderValue.From(g.Constant(new Vector4(d.MinimumCorner.X, d.MinimumCorner.Y, d.MaximumCorner.X, d.MaximumCorner.Y))),
        ShaderValue.From(g.Constant(new Vector2(d.MinimumHeight, d.MaximumHeight))), ShaderValue.From(g.Constant(d.SnapAnchor)), ShaderValue.From(g.Constant(d.CellSize))];

    /// <summary>Factory receives undeformed world XZ on the accepted lattice, with Y=0. It returns a height
    /// and gradient, not horizontal displacement. Bounds cover the complete declared placement domain.
    /// Previous zero initialization and actual prior corner/normal/UV are checked in the vertex producer.
    /// NumericHistoryInputUniform keeps this state warm without disguising Camera as an animation clock.</summary>
    public static CameraHeightfieldLatticeComposition Build(RenderAuthoringComposer composer, CameraHeightfieldLatticeDefinition definition,
        string meshId, string id, Vector3 initialEye, Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderCameraHeightfieldSurface> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return BuildCore(composer, definition, meshId, id, initialEye, factory, null);
    }

    /// <summary>Factory receives the same world-rest point and the accepted world corner (X,0,Z).
    /// Local layout filters can use that corner without deriving a second origin from the Camera.
    /// The corner shares the producer's typed uniform and previous-History checks. No new Native or
    /// History is declared; the original two-argument factory retains its exact graph when unused.</summary>
    public static CameraHeightfieldLatticeComposition Build(RenderAuthoringComposer composer, CameraHeightfieldLatticeDefinition definition,
        string meshId, string id, Vector3 initialEye,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>, ShaderCameraHeightfieldSurface> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return BuildCore(composer, definition, meshId, id, initialEye, null, factory);
    }

    private static CameraHeightfieldLatticeComposition BuildCore(RenderAuthoringComposer composer, CameraHeightfieldLatticeDefinition definition,
        string meshId, string id, Vector3 initialEye,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderCameraHeightfieldSurface>? factory,
        Func<RenderShaderBuilder, ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>, ShaderCameraHeightfieldSurface>? contextualFactory)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        var effectiveGrid = OceanGeometryGridLod.ResolveGrid(definition.Grid);
        if (effectiveGrid != definition.Grid)
        {
            // Placement, prior History and Motion must all own the same grid. Existing
            // three-band LOD requires eight aligned cells; refuse unsupported reductions.
            if (definition.Lod is not null && ((effectiveGrid.Width - 1) % 8 != 0 || (effectiveGrid.Height - 1) % 8 != 0))
                throw new RenderContractException("CAMERA_HEIGHTFIELD_TARGET_LOD_ALIGNMENT");
            definition = definition with { Grid = effectiveGrid };
            definition.Validate();
        }
        if (id is not { Length: > 0 and <= 24 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("CAMERA_HEIGHTFIELD_ID");
        var placement = definition.SnapCamera(initialEye);
        var previous = composer.Resources.NumericHistory(id + "-previous", definition.Grid.BufferExtent);
        RenderShaderParameter<ShaderFloat2>? corner = null;
        var geometry = OceanGeometryAuthoring.Build(composer, definition.Grid, meshId, id, definition.Bounds, (b, uv) =>
        {
            var g = b.Graph;
            corner = b.NumericHistoryInputUniform("cameraHeightfieldCorner", placement.Corner);
            var prior = b.NumericHistory("cameraHeightfieldPrevious", previous);
            var a = g.LoadBufferTexel(prior, g.Constant(Vector2.Zero));
            var bb = g.LoadBufferTexel(prior, g.Constant(Vector2.UnitX));
            var restUv = definition.Lod is null ? uv : MapLodForward(g, uv);
            Native(g, "cameraHeightfieldRest", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                [new("uv", ShaderValueType.Float2), new("corner", ShaderValueType.Float2), new("size", ShaderValueType.Float2), .. HistoryParameters],
                "(" + HistoryValid(definition) + ")&&all((asuint(corner)&2139095040)!=2139095040)&&all(corner>=domain.xy)&&all(corner<=domain.zw)"
                + AlignmentValid(definition, "corner") + "?float3(corner.x+uv.x*size.x,0.0,corner.y+uv.y*size.y):float3(" + Invalid + ")");
            var rest = g.Divide(g.Call<ShaderFloat3>("cameraHeightfieldRest", null,
                [ShaderValue.From(restUv), ShaderValue.From(corner.Expression), ShaderValue.From(g.Constant(definition.Grid.Size)), .. HistoryValues(g, definition, a, bb)]), g.Constant(Vector3.One));
            ShaderCameraHeightfieldSurface surface;
            if (contextualFactory is null)
                surface = factory!(b, rest);
            else
            {
                // Reuse the same guarded Native at parameter zero. Unlike reconstructing an origin
                // from the current Camera, this has the identical accepted uniform/History contract.
                var worldCorner = g.Divide(g.Call<ShaderFloat3>("cameraHeightfieldRest", null,
                    [ShaderValue.From(g.Constant(Vector2.Zero)), ShaderValue.From(corner.Expression),
                        ShaderValue.From(g.Constant(definition.Grid.Size)), .. HistoryValues(g, definition, a, bb)]), g.Constant(Vector3.One));
                surface = contextualFactory(b, rest, worldCorner);
            }
            if (!ReferenceEquals(surface.Height.Builder, g) || !ReferenceEquals(surface.Gradient.Builder, g)
                || surface.Height.Semantic != ShaderSemantic.None || surface.Gradient.Semantic != ShaderSemantic.None)
                throw new RenderContractException("CAMERA_HEIGHTFIELD_FACTORY_CONTRACT");
            Native(g, "cameraHeightfieldSurface", ShaderValueType.Float3, ShaderSemantic.None,
                [new("height", ShaderValueType.Float), new("gradient", ShaderValueType.Float2), new("bounds", ShaderValueType.Float2)],
                "(asuint(height)&2139095040)!=2139095040&&all((asuint(gradient)&2139095040)!=2139095040)"
                + "&&height>=bounds.x&&height<=bounds.y&&all(abs(gradient)<=10000.0)?float3(height,gradient):float3(" + Invalid + ")");
            var packed = g.Divide(g.Call<ShaderFloat3>("cameraHeightfieldSurface", null, ShaderValue.From(surface.Height), ShaderValue.From(surface.Gradient),
                ShaderValue.From(g.Constant(new Vector2(definition.MinimumHeight, definition.MaximumHeight)))), g.Constant(Vector3.One));
            var position = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Dot(rest, g.Constant(Vector3.UnitX))),
                g.Scale(g.Constant(Vector3.UnitZ), g.Dot(rest, g.Constant(Vector3.UnitZ)))), g.Scale(g.Constant(Vector3.UnitY), g.Dot(packed, g.Constant(Vector3.UnitX))));
            var tx = g.Add(g.Constant(Vector3.UnitX), g.Scale(g.Constant(Vector3.UnitY), g.Dot(packed, g.Constant(Vector3.UnitY))));
            var tz = g.Add(g.Constant(Vector3.UnitZ), g.Scale(g.Constant(Vector3.UnitY), g.Dot(packed, g.Constant(Vector3.UnitZ))));
            return new(position, tx, tz);
        });
        composer.Resources.StoreHistory(previous, geometry.Vertices);
        return new(definition, geometry, previous, corner!, placement);
    }

    /// <summary>Current rest world XZ maps to the previous successful lattice, not the same screen/vertex index.
    /// Newly exposed points get validity zero. Fixed UV/index, one identity instance and full-precision SurfaceUv
    /// are still enforced by the existing plan and GPU guard. Prior Camera and History commit only after success.
    /// Non-target objects retain rigid Motion; this validity is correspondence, not a disocclusion proof.</summary>
    public static GeometryDeformationMotionComposition BuildMotion(RenderAuthoringComposer composer, RenderDeferredOutputs view,
        CameraHeightfieldLatticeComposition lattice, string id, uint objectId,
        RenderResourceLifetime motionLifetime = RenderResourceLifetime.Retained, string surfaceUvAttachment = "surface-uv")
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(view); ArgumentNullException.ThrowIfNull(lattice);
        var d = lattice.Definition; d.Validate();
        if (!Enum.IsDefined(motionLifetime)) throw new RenderContractException("RENDER_RESOURCE_LIFETIME");
        if (id is not { Length: > 0 and <= 32 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("GEOMETRY_MOTION_ID");
        if (lattice.Geometry.Vertices.Owner != composer.Resources || lattice.PreviousVertices.Owner != composer.Resources || view.Color.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        var attachment = view.Layout.Attachments.SingleOrDefault(a => a.Id == surfaceUvAttachment)
            ?? throw new RenderContractException("GEOMETRY_MOTION_UV_ATTACHMENT");
        if (attachment.Channel(0) != RenderGBufferChannel.SurfaceUvX || attachment.Channel(1) != RenderGBufferChannel.SurfaceUvY
            || attachment.StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float)
            throw new RenderContractException("GEOMETRY_MOTION_FULL_PRECISION_UV");
        composer.Resources.RequireWorldSpaceFixedGrid(lattice.Geometry.MeshId, lattice.Geometry.Vertices, d.Grid.Width, d.Grid.Height, objectId);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var screen = RenderViewShader.TexelUv(g, g.Input<ShaderFloat2>("uv"));
        var uvRecord = g.Sample(b.Image("currentSurfaceUv", view.Attachment(surfaceUvAttachment)), screen, g.Constant(0f));
        var previous = b.NumericHistory("previousVertices", lattice.PreviousVertices);
        var current = b.Buffer("currentVertices", lattice.Geometry.Vertices, TextureFilter.Nearest);
        var camera = b.Motion("sceneMotion", view.Motion);
        var a = g.LoadBufferTexel(previous, g.Constant(Vector2.Zero));
        var bb = g.LoadBufferTexel(previous, g.Constant(Vector2.UnitX));
        var currentCorner = g.LoadBufferTexel(current, g.Constant(Vector2.Zero));
        string mapped = "(current.xz-a.xz)/size+parameter.xy", mappedFinite = "";
        ShaderNativeParameter[] remapParameters = [new("parameter", ShaderValueType.Float4), new("current", ShaderValueType.Float4),
            new("size", ShaderValueType.Float2), .. HistoryParameters];
        ShaderValue[] remapValues = [ShaderValue.From(uvRecord), ShaderValue.From(currentCorner), ShaderValue.From(g.Constant(d.Grid.Size)),
            .. HistoryValues(g, d, a, bb)];
        if (d.Lod is not null)
        {
            var offset = g.Add(g.Divide(g.Subtract(g.Components<ShaderFloat2>(currentCorner, 0, 2),
                g.Components<ShaderFloat2>(a, 0, 2)), g.Constant(d.Grid.Size)), MapLodForward(g, g.Components<ShaderFloat2>(uvRecord, 0, 1)));
            var mappedUv = MapLodInverse(g, offset);
            remapParameters = [.. remapParameters, new("mapped", ShaderValueType.Float2)];
            remapValues = [.. remapValues, ShaderValue.From(mappedUv)];
            mapped = "mapped"; mappedFinite = "&&all((asuint(mapped)&2139095040)!=2139095040)";
        }
        Native(g, "cameraHeightfieldPreviousUv", ShaderValueType.Float4, ShaderSemantic.None,
            remapParameters,
            "(" + HistoryValid(d) + ")&&all((asuint(parameter)&2139095040)!=2139095040)&&all((asuint(current)&2139095040)!=2139095040)" + mappedFinite + "?"
            + "float4(clamp(all(current.xz==a.xz)?parameter.xy:" + mapped + ",0.0,1.0),"
            + "!(all(a==0.0)&&all(b==0.0))&&all(parameter.xy>=0.0)&&all(parameter.xy<=1.0)"
            + "&&all(" + mapped + ">=0.0)&&all(" + mapped + "<=1.0)?1.0:0.0,0.0):float4(" + Invalid + ")");
        var remap = g.Divide(g.Call<ShaderFloat4>("cameraHeightfieldPreviousUv", null,
            remapValues), g.Constant(Vector4.One));
        var uv = g.Components<ShaderFloat2>(remap, 0, 1);
        Native(g, "cameraHeightfieldCell", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("cells", ShaderValueType.Float2)],
            "float4(floor(clamp(uv*cells,0.0,cells-1.0)),clamp(uv*cells-floor(clamp(uv*cells,0.0,cells-1.0)),0.0,1.0))");
        var cell = g.Call<ShaderFloat4>("cameraHeightfieldCell", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(new Vector2(d.Grid.Width - 1, d.Grid.Height - 1))));
        Native(g, "cameraHeightfieldTexel", ShaderValueType.Float2, ShaderSemantic.None,
            [new("cell", ShaderValueType.Float4), new("corner", ShaderValueType.Float)],
            "(cell.xy+(corner==1.0?float2(0.0,1.0):(cell.z+cell.w<=1.0?(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)");
        ShaderExpr<ShaderFloat4> Read(int corner) => g.LoadBufferTexel(previous, g.Call<ShaderFloat2>("cameraHeightfieldTexel", null, ShaderValue.From(cell), ShaderValue.From(g.Constant((float)corner))));
        Native(g, "cameraHeightfieldPriorWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("c", ShaderValueType.Float4), new("cell", ShaderValueType.Float4)],
            "cell.z+cell.w<=1.0?a.xyz*(1.0-cell.z-cell.w)+b.xyz*cell.w+c.xyz*cell.z:a.xyz*(1.0-cell.w)+b.xyz*(1.0-cell.z)+c.xyz*(cell.z+cell.w-1.0)");
        var position = g.Call<ShaderFloat3>("cameraHeightfieldPriorWorld", null, ShaderValue.From(Read(0)), ShaderValue.From(Read(1)), ShaderValue.From(Read(2)), ShaderValue.From(cell));
        var projected = RenderPreviousViewShader.Project(g, camera, position);
        var identity = RenderMotionShader.SurfaceIdentity(g, camera, screen); var rigid = RenderMotionShader.Sample(g, camera, screen);
        Native(g, "cameraHeightfieldMotionRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("identity", ShaderValueType.Float4), new("target", ShaderValueType.Float2), new("mapped", ShaderValueType.Float4),
                new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("valid", ShaderValueType.Bool),
                new("rigidUv", ShaderValueType.Float2), new("rigidDepth", ShaderValueType.Float), new("rigidValid", ShaderValueType.Bool)],
            "identity.w==1.0&&all(identity.xy==target)?float4(uv,depth,valid&&mapped.z==1.0?1.0:0.0):float4(rigidUv,rigidDepth,rigidValid?1.0:0.0)");
        var record = g.Call<ShaderFloat4>("cameraHeightfieldMotionRecord", null,
            ShaderValue.From(identity), ShaderValue.From(g.Constant(new Vector2(objectId & 65535u, objectId >> 16))), ShaderValue.From(remap),
            ShaderValue.From(projected.Uv), ShaderValue.From(projected.DeviceDepth), ShaderValue.From(projected.Valid),
            ShaderValue.From(rigid.PreviousUv), ShaderValue.From(rigid.PreviousDeviceDepth), ShaderValue.From(rigid.Valid));
        var shader = b.Build("cameraHeightfieldMotion", CpuDeformationMotionAuthoring.Merge(b,view,screen,camera,record));
        var output = composer.Resources.StorageBuffer(id + "-motion", RenderBufferExtent.Render, lifetime: motionLifetime);
        composer.Compute(id, output, shader);
        return new(lattice.Geometry.MeshId, new(d.Grid.Width, d.Grid.Height, objectId), id, lattice.PreviousVertices, output, shader);
    }

    /// <summary>CPU correspondence over completed vertices for diagnostics. No CPU FFT or simulation query.
    /// Invalid/corrupt previous metadata is rejected; a zero initialized History and new exposure return Valid=false.</summary>
    public static CameraHeightfieldPreviousPoint InterpolatePrevious(CameraHeightfieldLatticeDefinition definition,
        IReadOnlyList<ForwardVertex> previous, Vector2 currentCorner, Vector2 currentParameterUv)
    {
        ArgumentNullException.ThrowIfNull(definition); ArgumentNullException.ThrowIfNull(previous); definition.ValidateCorner(currentCorner);
        if (previous.Count != definition.Grid.VertexCount || !float.IsFinite(currentParameterUv.X) || !float.IsFinite(currentParameterUv.Y)
            || currentParameterUv.X is < 0 or > 1 || currentParameterUv.Y is < 0 or > 1)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_PREVIOUS_INPUT");
        var first = previous[0];
        if (first.Position == Vector3.Zero && first.Normal == Vector3.Zero && first.Uv == Vector2.Zero) return new(default, default, false);
        var old = new Vector2(first.Position.X, first.Position.Z); definition.ValidateCorner(old);
        if (!float.IsFinite(first.Position.Y) || first.Position.Y < definition.MinimumHeight || first.Position.Y > definition.MaximumHeight
            || !float.IsFinite(first.Normal.LengthSquared()) || first.Normal.LengthSquared() is < .5f or > 1.5f || first.Uv != Vector2.Zero)
            throw new RenderContractException("CAMERA_HEIGHTFIELD_PREVIOUS_METADATA");
        var uv = currentCorner == old ? currentParameterUv : definition.Lod is null
            ? (currentCorner - old) / definition.Grid.Size + currentParameterUv
            : definition.WorldOffsetToParameter(currentCorner - old + definition.ParameterToWorldOffset(currentParameterUv));
        if (uv.X is < 0 or > 1 || uv.Y is < 0 or > 1) return new(default, uv, false);
        return new(GeometryDeformationMotionAuthoring.InterpolatePrevious(previous, definition.Grid.Width, definition.Grid.Height, uv), uv, true);
    }
}
