using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>
/// Fixed local extraction slots for a world-anchored, changing foam field.
/// Every source triangle owns six low support samples. The current GPU producer
/// constructs their heights from the advected rho/H field, while Fragment
/// reconstructs the true density contour inside that conservative support;
/// no triangle can connect different cells or follow a reassigned front anchor.
/// Index allocation is fixed; unsupported deep/steep primitives collapse locally.
/// </summary>
internal static class ShoreFoamIntegrationGeometry
{
    internal const int TileCount = 6;
    internal const int VerticesPerTriangle = 6, TrianglesPerCell = 2;
    internal const int VerticesPerCell = VerticesPerTriangle * TrianglesPerCell;
    internal const int IndicesPerTriangle = 18, IndicesPerCell = 36;
    internal const int UsedVertices = 64512, UsedIndices = 193536;
    internal const int MaximumVertices = 65536, MaximumIndices = 196608;
    internal const float ContourHeight = .00015f, InteriorHeightFactor = .35f;
    internal const float MinimumRimWidth = .015f, MaximumRimWidth = .030f;
    internal const float MaximumInsetFraction = .35f, MaximumRadialSlope = .65f;

    /// <summary>World XZ rectangle and fixed extraction-cell counts, independent of Camera.</summary>
    internal readonly record struct GridDefinition(Vector2 Minimum, Vector2 Size, int CellsX, int CellsZ)
    {
        internal int CellCount => checked(CellsX * CellsZ);
        internal Vector2 Step => new(Size.X / CellsX, Size.Y / CellsZ);
        internal Vector2 Maximum => Minimum + Size;
    }

    internal static GridDefinition Grid(int tile) => tile switch
    {
        >= 0 and < 4 => new(new(-32 + tile * 16, -6), new(16, 30), 96, 56),
        4 => new(new(-6, -2), new(3, 8), 56, 96),
        5 => new(new(-3, -2), new(3, 8), 56, 96),
        _ => throw new ArgumentOutOfRangeException(nameof(tile))
    };

    /// <summary>
    /// Coarse Z knots exactly include both near-patch borders. The overlapping
    /// coarse cells can therefore be removed without alpha bridges or a seam
    /// crossing unrelated source triangles. Fine tiles keep a linear lattice.
    /// </summary>
    internal static Vector2 NodePosition(int tile, int cellX, int cellZ)
    {
        var grid = Grid(tile);
        if ((uint)cellX > grid.CellsX || (uint)cellZ > grid.CellsZ)
            throw new ArgumentOutOfRangeException(nameof(cellX));
        float x = grid.Minimum.X + grid.Size.X * cellX / grid.CellsX;
        float z = tile < 4
            ? cellZ <= 8 ? -6f + cellZ * .5f
                : cellZ <= 32 ? -2f + (cellZ - 8) * (8f / 24)
                    : 6f + (cellZ - 32) * .75f
            : grid.Minimum.Y + grid.Size.Y * cellZ / grid.CellsZ;
        return new(x, z);
    }

    /// <summary>Exact row-major slot contract shared with the authored Compute decoder.</summary>
    internal static (int CellX, int CellZ, int Triangle, int Slot) DecodeVertex(int tile, int index)
    {
        var grid = Grid(tile);
        if ((uint)index >= UsedVertices) throw new ArgumentOutOfRangeException(nameof(index));
        int cell = index / VerticesPerCell;
        return (cell % grid.CellsX, cell / grid.CellsX,
            index / VerticesPerTriangle % TrianglesPerCell, index % VerticesPerTriangle);
    }

    /// <summary>
    /// Place a shared edge knot near the current coverage contour. Canonical
    /// endpoint order makes adjacent triangles perform the same operations even
    /// when they traverse their common edge in opposite directions. One bounded
    /// secant estimate and two bracket refinements retain the best actual sample;
    /// a homogeneous or invalid density interval keeps its ordinary midpoint.
    /// The knot stays inside [10%,90%] of the edge, so the four-face support has
    /// positive XZ area without adding vertices, indices, Passes or History.
    /// </summary>
    internal static ShaderExpr<ShaderFloat2> SharedContourKnot(RenderShaderBuilder builder,
        ShaderExpr<ShaderFloat2> a, ShaderExpr<ShaderFloat2> b,
        Func<ShaderExpr<ShaderFloat2>, ShaderExpr<ShaderFloat4>> readState, float iso = .32f)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(readState);
        if (!float.IsFinite(iso) || iso is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(iso));
        var g = builder.Graph;
        ProfileNative(builder,"shoreSupportCanonicalEdge",ShaderValueType.Float4,[P("a"),P("b")],
            "a.x<b.x||(a.x==b.x&&a.y<=b.y)?float4(a,b):float4(b,a)");
        var edge=g.Call<ShaderFloat4>("shoreSupportCanonicalEdge",null,ShaderValue.From(a),ShaderValue.From(b));
        var first=g.Components<ShaderFloat2>(edge,0,1);
        var last=g.Components<ShaderFloat2>(edge,2,3);
        var firstDensity=g.Component(readState(first),0);
        var lastDensity=g.Component(readState(last),0);
        var threshold=g.Constant(iso);
        ProfileNative(builder,"shoreSupportKnotInitial",ShaderValueType.Float4,[F("a"),F("b"),F("iso")],
            "all((asuint(float2(a,b))&2139095040)!=2139095040)&&((a<iso&&b>iso)||(a>iso&&b<iso))&&abs(b-a)>0.000001?"
            +"float4(0.0,1.0,clamp((iso-a)/(b-a),0.1,0.9),2.0):float4(0.0,1.0,0.5,-1.0)");
        var bracket=g.Call<ShaderFloat4>("shoreSupportKnotInitial",null,ShaderValue.From(firstDensity),
            ShaderValue.From(lastDensity),ShaderValue.From(threshold));
        ProfileNative(builder,"shoreSupportKnotTrial",ShaderValueType.Float,[V("bracket"),F("initial")],
            "initial>0.5?bracket.z:clamp(0.5*(bracket.x+bracket.y),0.1,0.9)");
        ProfileNative(builder,"shoreSupportKnotPoint",ShaderValueType.Float2,[P("a"),P("b"),F("t")],
            "lerp(a,b,t)");
        ProfileNative(builder,"shoreSupportKnotRefine",ShaderValueType.Float4,
            [V("bracket"),F("t"),F("density"),F("first"),F("iso")],
            "bracket.w<0.0||((asuint(density)&2139095040)==2139095040)?float4(0.0,1.0,0.5,-1.0):"
            +"float4(abs(density-iso)<=0.000001?t:((first<iso)==(density<iso)?t:bracket.x),"
            +"abs(density-iso)<=0.000001?t:((first<iso)==(density<iso)?bracket.y:t),"
            +"abs(density-iso)<bracket.w?t:bracket.z,min(bracket.w,abs(density-iso)))");
        for(int step=0;step<3;step++)
        {
            var trial=g.Call<ShaderFloat>("shoreSupportKnotTrial",null,ShaderValue.From(bracket),ShaderValue.From(g.Constant(step==0?1f:0f)));
            var p=g.Call<ShaderFloat2>("shoreSupportKnotPoint",null,ShaderValue.From(first),ShaderValue.From(last),ShaderValue.From(trial));
            bracket=g.Call<ShaderFloat4>("shoreSupportKnotRefine",null,ShaderValue.From(bracket),ShaderValue.From(trial),
                ShaderValue.From(g.Component(readState(p),0)),ShaderValue.From(firstDensity),ShaderValue.From(threshold));
        }
        return g.Call<ShaderFloat2>("shoreSupportKnotPoint",null,ShaderValue.From(first),ShaderValue.From(last),ShaderValue.From(g.Component(bracket,2)));
    }

    /// <summary>
    /// Clip one upward-wound world-XZ source triangle against rho&gt;iso. Inputs
    /// are (worldX,worldZ,H,rho), output uses the same layout. The fixed slot
    /// topology above is shared by every mask. This adds three Native function
    /// definitions; it declares no Resource, Pass or History of its own.
    /// </summary>
    internal static ShaderExpr<ShaderFloat4> Clip(RenderShaderBuilder builder,
        ShaderExpr<ShaderFloat> slot, ShaderExpr<ShaderFloat4> a,
        ShaderExpr<ShaderFloat4> b, ShaderExpr<ShaderFloat4> c, float iso = .12f)
    {
        if (!float.IsFinite(iso) || iso is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(iso));
        var g = builder.Graph;
        void Native(string name, ShaderNativeParameter[] parameters, string expression)
            => g.EnsureNative(new(name, ShaderValueType.Float4, ShaderSemantic.None,
                parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = new("<ShoreFoamIntegrationGeometry>", Symbol: name) });
        static ShaderNativeParameter V(string name) => new(name, ShaderValueType.Float4);
        static ShaderNativeParameter F(string name) => new(name, ShaderValueType.Float);
        var threshold = g.Constant(iso);
        Native("shoreEulerianClipEdge", [V("a"), V("b"), F("iso")],
            "b.w!=a.w?lerp(a,b,saturate((iso-a.w)/(b.w-a.w))):a");
        ShaderExpr<ShaderFloat4> Edge(ShaderExpr<ShaderFloat4> start, ShaderExpr<ShaderFloat4> end)
            => g.Call<ShaderFloat4>("shoreEulerianClipEdge", null,
                ShaderValue.From(start), ShaderValue.From(end), ShaderValue.From(threshold));
        var ab = Edge(a, b); var bc = Edge(b, c); var ca = Edge(c, a);
        static string Pick(string edge0, string edge1, string inside0, string inside1)
            => "(slot<0.5||slot==4.0?" + edge0 + ":(slot<1.5||slot==5.0?" + edge1
                + ":(slot<2.5?" + inside0 + ":" + inside1 + ")))";
        string full = "(slot>=4.0?a:(slot<0.5?a:(slot<1.5?b:c)))";
        string empty = "float4((a.xy+b.xy+c.xy)/3.0,0.0,0.0)";
        string upper = "a.w>iso?(b.w>iso?(c.w>iso?" + full + ":" + Pick("bc", "ca", "a", "b")
            + "):(c.w>iso?" + Pick("ab", "bc", "c", "a") + ":" + Pick("ab", "ca", "a", "a")
            + ")):(b.w>iso?(c.w>iso?" + Pick("ca", "ab", "b", "c") + ":" + Pick("bc", "ab", "b", "b")
            + "):(c.w>iso?" + Pick("ca", "bc", "c", "c") + ":" + empty + "))";
        Native("shoreEulerianClipUpper", [F("slot"), V("a"), V("b"), V("c"), V("ab"), V("bc"), V("ca"), F("iso")], upper);
        var top = g.Call<ShaderFloat4>("shoreEulerianClipUpper", null, ShaderValue.From(slot),
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(ab),
            ShaderValue.From(bc), ShaderValue.From(ca), ShaderValue.From(threshold));
        Native("shoreEulerianClipFloor", [F("slot"), V("top"), V("a"), V("b"), V("c"), F("iso")],
            "slot>=4.0&&(a.w>iso||b.w>iso||c.w>iso)&&!(a.w>iso&&b.w>iso&&c.w>iso)?float4(top.xy,-0.0002,top.w):top");
        return g.Call<ShaderFloat4>("shoreEulerianClipFloor", null, ShaderValue.From(slot), ShaderValue.From(top),
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(threshold));
    }

    private static void ProfileNative(RenderShaderBuilder builder,string name,ShaderValueType type,
        ShaderNativeParameter[] parameters,string expression)
        =>builder.Graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,
            [ShaderStage.Compute],["float32"]){Source=new("<ShoreFoamIntegrationGeometry>",Symbol:name)});
    private static ShaderNativeParameter V(string name)=>new(name,ShaderValueType.Float4);
    private static ShaderNativeParameter F(string name)=>new(name,ShaderValueType.Float);
    private static ShaderNativeParameter P(string name)=>new(name,ShaderValueType.Float2);

    /// <summary>
    /// Place a ridge 15-30 mm inward when the polygon has room. Small fragments
    /// limit the inset to 35% of the edge-to-centre distance, retaining winding.
    /// Ridge height comes from the transported local H and is also bounded by
    /// its real inset distance. No random or world-fixed height detail is added.
    /// </summary>
    internal static ShaderExpr<ShaderFloat4> BevelRim(RenderShaderBuilder builder,
        ShaderExpr<ShaderFloat4> edge,ShaderExpr<ShaderFloat2> center,ShaderExpr<ShaderFloat> centerDensity)
    {
        string distance="length(center-edge.xy)";
        string width="clamp(2.5*max(edge.z,0.0),0.015,0.030)";
        string inset="min(0.35*"+distance+","+width+")";
        ProfileNative(builder,"shoreEulerianBevelRim",ShaderValueType.Float4,[V("edge"),P("center"),F("centerDensity")],
            "float4(lerp(edge.xy,center,"+inset+"/max("+distance+",0.000001)),"
            +"min(max(edge.z,0.0),max(min(max(edge.z,0.0),0.00015),0.60*"+inset+")),"
            +"lerp(edge.w,centerDensity,"+inset+"/max("+distance+",0.000001)))");
        return builder.Graph.Call<ShaderFloat4>("shoreEulerianBevelRim",null,ShaderValue.From(edge),ShaderValue.From(center),ShaderValue.From(centerDensity));
    }

    /// <summary>
    /// Six upper vertices: low contour0/1, low interior2/3, raised inset4/5.
    /// Full source triangles keep only A/B/C at the common interior height;
    /// their repeated slots create no internal ridge. Empty polygons stay local.
    /// Every output H is the same physical thickness passed to optical shading.
    /// </summary>
    internal static ShaderExpr<ShaderFloat4> Bevel(RenderShaderBuilder builder,ShaderExpr<ShaderFloat> slot,
        IReadOnlyList<ShaderExpr<ShaderFloat4>> top,ShaderExpr<ShaderFloat4> rim0,
        ShaderExpr<ShaderFloat4> rim1,ShaderExpr<ShaderFloat> full,float iso)
    {
        if(top.Count!=4)throw new ArgumentException("SHORE_BEVEL_TOP_COUNT",nameof(top));
        string Low(string v)=>"float4("+v+".xy,0.35*max("+v+".z,0.0),"+v+".w)";
        string Edge(string v)=>"float4("+v+".xy,min(max("+v+".z,0.0),0.00015),"+v+".w)";
        string fullCase="(slot<0.5||slot>=4.0?"+Low("a")+":(slot<1.5?"+Low("b")+":"+Low("c")+"))";
        string partial="(slot<0.5?"+Edge("a")+":(slot<1.5?"+Edge("b")+":(slot<2.5?"+Low("c")
            +":(slot<3.5?"+Low("d")+":(slot<4.5?r0:r1)))))";
        ProfileNative(builder,"shoreEulerianBevelPick",ShaderValueType.Float4,
            [F("slot"),V("a"),V("b"),V("c"),V("d"),V("r0"),V("r1"),F("full"),F("iso")],
            "max(max(a.w,b.w),max(c.w,d.w))<=iso?float4(a.xy,0.0,0.0):(full>0.5?"+fullCase+":"+partial+")");
        var g=builder.Graph;
        return g.Call<ShaderFloat4>("shoreEulerianBevelPick",null,ShaderValue.From(slot),ShaderValue.From(top[0]),
            ShaderValue.From(top[1]),ShaderValue.From(top[2]),ShaderValue.From(top[3]),ShaderValue.From(rim0),
            ShaderValue.From(rim1),ShaderValue.From(full),ShaderValue.From(g.Constant(iso)));
    }

    /// <summary>Bounded radial slope from actual ridge/edge heights and metric widths.
    /// Outer points follow the rising bevel; the ridge averages rising and falling
    /// slopes. Full/empty/interior points add no artificial radial normal.</summary>
    internal static ShaderExpr<ShaderFloat3> BevelRadial(RenderShaderBuilder builder,ShaderExpr<ShaderFloat> slot,
        ShaderExpr<ShaderFloat> full,ShaderExpr<ShaderFloat4> edge0,ShaderExpr<ShaderFloat4> edge1,
        ShaderExpr<ShaderFloat4> rim0,ShaderExpr<ShaderFloat4> rim1,ShaderExpr<ShaderFloat2> center,
        ShaderExpr<ShaderFloat> interiorHeight)
    {
        var g=builder.Graph;
        ShaderExpr<ShaderFloat4> Pick(ShaderExpr<ShaderFloat4> first,ShaderExpr<ShaderFloat4> second)
            =>g.Select(g.Less(slot,g.Constant(.5f)),first,
                g.Select(g.Less(slot,g.Constant(3.5f)),second,g.Select(g.Less(slot,g.Constant(4.5f)),first,second)));
        var edge=Pick(edge0,edge1);var rim=Pick(rim0,rim1);
        string width="max(length(rim.xy-edge.xy),0.00001)";
        string rise="((rim.z-edge.z)/"+width+")";
        string fall="((interior-rim.z)/max(length(center-rim.xy),0.00001))";
        string slope="clamp(slot>=4.0?0.5*("+rise+"+"+fall+"):"+rise+",-0.65,0.65)";
        ProfileNative(builder,"shoreEulerianBevelRadial",ShaderValueType.Float3,
            [F("slot"),F("full"),V("edge"),V("rim"),P("center"),F("interior")],
            "full>0.5||(slot>=1.5&&slot<3.5)||length(rim.xy-edge.xy)<=0.000001?float3(0.0):"
            +"float3(-(rim.x-edge.x)/"+width+"*"+slope+",0.0,-(rim.y-edge.y)/"+width+"*"+slope+")");
        return g.Call<ShaderFloat3>("shoreEulerianBevelRadial",null,ShaderValue.From(slot),ShaderValue.From(full),
            ShaderValue.From(edge),ShaderValue.From(rim),ShaderValue.From(center),ShaderValue.From(interiorHeight));
    }

    /// <summary>
    /// Six samples A/B/C/midAB/midBC/midCA form four upward faces:
    /// 035,314,542,345. Both unused faces repeat index0, remaining exactly
    /// degenerate even when the sampled surface is curved in 3D. Shared edges
    /// use the same endpoint average; no per-triangle ridge or height bias is added.
    /// </summary>
    internal static ForwardMesh Create(string meshId, int tile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(meshId);
        var grid = Grid(tile);
        if (grid.CellCount * VerticesPerCell != UsedVertices
            || grid.CellCount * IndicesPerCell != UsedIndices
            || UsedVertices > MaximumVertices || UsedIndices > MaximumIndices)
            throw new InvalidOperationException("SHORE_FOAM_EXTRACTION_CAPACITY");

        var vertices = new ForwardVertex[UsedVertices];
        var indices = new uint[UsedIndices];
        // XZ-collinear independently sampled points can form a vertical fin.
        // Explicit repeated indices make the two unused faces zero in 3D,
        // retaining the fixed 18-index allocation and four conforming faces.
        ReadOnlySpan<uint> local = [0,3,5,3,1,4,5,4,2,3,4,5,0,0,0,0,0,0];
        for (int cell = 0; cell < grid.CellCount; cell++)
        {
            // Finite, cell-local zero-area placeholders. A GeometryVertices
            // producer is required before raster; no buried visible triangle,
            // old template, texture metadata or previous morphology is stored.
            int cellX = cell % grid.CellsX, cellZ = cell / grid.CellsX;
            var center = (NodePosition(tile, cellX, cellZ) + NodePosition(tile, cellX + 1, cellZ + 1)) * .5f;
            var placeholder = new ForwardVertex(new(center.X, 0, center.Y), Vector3.UnitY, Vector2.Zero);
            for (int triangle = 0; triangle < TrianglesPerCell; triangle++)
            {
                int vertexBase = cell * VerticesPerCell + triangle * VerticesPerTriangle;
                int indexBase = cell * IndicesPerCell + triangle * IndicesPerTriangle;
                for (int slot = 0; slot < VerticesPerTriangle; slot++) vertices[vertexBase + slot] = placeholder;
                for (int i = 0; i < local.Length; i++) indices[indexBase + i] = (uint)vertexBase + local[i];
            }
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(vertices.AsSpan()));
        hash.AppendData(MemoryMarshal.AsBytes(indices.AsSpan()));
        var mesh = new ForwardMesh(meshId, vertices, indices,
            Convert.ToHexStringLower(hash.GetHashAndReset()),
            "ShoreFoamIntegrationGeometry/eulerian-current-field-midpoints-v4");
        mesh.Validate();
        return mesh;
    }
}
