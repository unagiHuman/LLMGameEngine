using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum WorldTerrainHeightBoundary { Clamp, Reject }
public readonly record struct WorldTerrainHeightSample(float Height, Vector3 WorldGradient);
/// <summary>Absolute world Y height and the numerical covector (dH/dX, 0, dH/dZ), not a unit normal.</summary>
public sealed record ShaderWorldTerrainHeightSample(ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat3> WorldGradient);

/// <summary>Fixed Y-up world terrain. Origin and Size describe world X/Z, with positive extents.
/// Values are signed absolute world Y heights; neither camera depth nor mean-water depth is stored.</summary>
public sealed record WorldTerrainHeightDomain
{
    public Vector2 Origin { get; init; }
    public Vector2 Size { get; init; } = new(8);
    public WorldTerrainHeightBoundary Boundary { get; init; } = WorldTerrainHeightBoundary.Clamp;
    public void Validate()
    {
        if (!float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || Origin.Length() > 1000000
            || !float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is < .001f or > 100000
            || Size.Y is < .001f or > 100000 || !Enum.IsDefined(Boundary))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_DOMAIN");
    }
}

public sealed partial class ColorPipelineBuilder
{
    /// <summary>Bind the immutable numerical terrain texture to a declared skeleton post sampler.</summary>
    public ColorSampleBinding BindTerrainHeight(WorldTerrainHeight source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ColorSampleBinding.Texture(source.Texture);
    }
}

/// <summary>Immutable owned signed terrain, 2..129 row-major knots per axis. Each exact f32 height is
/// packed as four Data bytes, nearest/clamp with no mip generation. The reader decodes four knots before
/// triangle interpolation, choosing the h00/h10/h01 triangle when tx+tz&lt;=1 and h11/h10/h01 otherwise.
/// Geometry using this field must use that same cell diagonal and the same world X/Z knot positions.</summary>
public sealed class WorldTerrainHeight
{
    public const int MaximumResolution = 129, HeaderBytes = 32,
        MaximumBytes = HeaderBytes + MaximumResolution * MaximumResolution * 4;
    public const float MaximumAbsoluteHeight = 100000;
    public WorldTerrainHeightDomain Domain { get; }
    public int Width => Texture.Width;
    public int Height => Texture.Height;
    public Texture2DAsset Texture { get; }
    public string ContentSha256 { get; }
    public float MinimumHeight { get; }
    public float MaximumHeight { get; }
    /// <summary>World bounds of this immutable terrain only, before any author's additional displacement.</summary>
    public RenderGeometryBounds Bounds => new(new(Domain.Origin.X, MinimumHeight, Domain.Origin.Y),
        new(Domain.Origin.X + Domain.Size.X, MaximumHeight, Domain.Origin.Y + Domain.Size.Y));
    private readonly float[] heights;
    private readonly byte[] payload;
    private WorldTerrainHeight(WorldTerrainHeightDomain domain, Texture2DAsset texture, float[] values, byte[] payload)
    {
        Domain = domain; Texture = texture; heights = values; this.payload = payload;
        MinimumHeight = values.Min(); MaximumHeight = values.Max();
        ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
    }
    public static WorldTerrainHeight Create(int width, int height, IReadOnlyList<float> values, WorldTerrainHeightDomain? domain = null)
    {
        ArgumentNullException.ThrowIfNull(values); domain ??= new(); domain.Validate();
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution || values.Count != width * height)
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_SHAPE");
        var owned = values.ToArray();
        if (owned.Any(v => !float.IsFinite(v) || MathF.Abs(v) > MaximumAbsoluteHeight))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_VALUE");
        var bytes = new byte[HeaderBytes + owned.Length * 4]; "WTH1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), height);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), (int)domain.Boundary);
        float[] frame = [domain.Origin.X, domain.Origin.Y, domain.Size.X, domain.Size.Y];
        for (int i = 0; i < frame.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16 + i * 4), frame[i]);
        for (int i = 0; i < owned.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(HeaderBytes + i * 4), owned[i]);
        var texture = new Texture2DAsset(width, height, bytes.AsSpan(HeaderBytes).ToArray(),
            TextureColorSpace.Data, TextureFilter.Nearest, TextureAddress.Clamp);
        return new(domain, texture, owned, bytes);
    }
    public byte[] Save() => payload.ToArray();
    public static WorldTerrainHeight Load(byte[] bytes)
    {
        if (bytes is null || bytes.Length is < HeaderBytes or > MaximumBytes || !bytes.AsSpan(0, 4).SequenceEqual("WTH1"u8))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_PAYLOAD");
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)), height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution || bytes.Length != HeaderBytes + width * height * 4)
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_SHAPE");
        var domain = new WorldTerrainHeightDomain
        {
            Boundary = (WorldTerrainHeightBoundary)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)),
            Origin = new(BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(16)), BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(20))),
            Size = new(BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(24)), BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(28)))
        };
        var values = new float[width * height];
        for (int i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(HeaderBytes + i * 4));
        return Create(width, height, values, domain);
    }
    public float Sample(Vector3 worldPosition) => SampleWithGradient(worldPosition).Height;
    /// <summary>Independent CPU triangle reference. The diagonal belongs to the first triangle; the last
    /// outer knot uses the inside one-sided cell. Clamp outside an axis has zero derivative on that axis.
    /// Reject throws outside. World Y is ignored for sampling but all three position components must be finite.</summary>
    public WorldTerrainHeightSample SampleWithGradient(Vector3 worldPosition)
    {
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_POSITION");
        var uv = (new Vector2(worldPosition.X, worldPosition.Z) - Domain.Origin) / Domain.Size;
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) throw new RenderContractException("WORLD_TERRAIN_HEIGHT_POSITION");
        if ((uv.X < 0 || uv.Y < 0 || uv.X > 1 || uv.Y > 1) && Domain.Boundary == WorldTerrainHeightBoundary.Reject)
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_OUTSIDE");
        var original = uv; uv = Vector2.Clamp(uv, Vector2.Zero, Vector2.One);
        float x = uv.X * (Width - 1), z = uv.Y * (Height - 1);
        int ix = Math.Min((int)MathF.Floor(x), Width - 2), iz = Math.Min((int)MathF.Floor(z), Height - 2);
        float tx = Math.Clamp(x - ix, 0, 1), tz = Math.Clamp(z - iz, 0, 1);
        float a = heights[iz * Width + ix], b = heights[iz * Width + ix + 1],
            c = heights[(iz + 1) * Width + ix], d = heights[(iz + 1) * Width + ix + 1];
        bool first = tx + tz <= 1;
        float value = first ? a * (1 - tx - tz) + b * tx + c * tz : d * (tx + tz - 1) + b * (1 - tz) + c * (1 - tx);
        float dx = (first ? b - a : d - c) * (Width - 1) / Domain.Size.X;
        float dz = (first ? c - a : d - b) * (Height - 1) / Domain.Size.Y;
        if (original.X < 0 || original.X > 1) dx = 0;
        if (original.Y < 0 || original.Y > 1) dz = 0;
        return new(value, new(dx, 0, dz));
    }
}

/// <summary>One owned resource declaration reused by any number of positions on that same Shader builder.</summary>
public sealed class WorldTerrainHeightBinding
{
    public WorldTerrainHeight Source { get; }
    /// <summary>The immutable shared Data atlas, or null when Bind owns the source's standalone texture.</summary>
    public Texture2DAsset? Atlas { get; }
    /// <summary>Level-zero texture dimensions. Atlas tile positions are integer texel coordinates.</summary>
    public Vector2 AtlasSize { get; }
    public Vector2 TexelOrigin { get; }
    /// <summary>The existing same-builder typed sampler for the already validated standalone texture
    /// or atlas. Reuse does not declare another resource or change its filter/addressing. Atlas clients
    /// must explicitly select their own validated tile and LOD-zero texel centres; this getter does not
    /// decode data, enforce a different tile contract, or permit use on another Shader builder.</summary>
    public ShaderSampled2D SampledTexture => Texture;
    internal ShaderGraphBuilder Graph { get; }
    internal ShaderSampled2D Texture { get; }
    internal WorldTerrainHeightBinding(WorldTerrainHeight source, ShaderGraphBuilder graph, ShaderSampled2D texture,
        Texture2DAsset? atlas = null, int x = 0, int y = 0)
    {
        Source = source; Graph = graph; Texture = texture; Atlas = atlas;
        AtlasSize = new(atlas?.Width ?? source.Width, atlas?.Height ?? source.Height); TexelOrigin = new(x, y);
    }
    public ShaderWorldTerrainHeightSample SampleWithGradient(ShaderExpr<ShaderFloat3> worldPosition)
        => WorldTerrainHeightAuthoring.SampleWithGradient(this, worldPosition);
    public ShaderExpr<ShaderFloat> Sample(ShaderExpr<ShaderFloat3> worldPosition) => SampleWithGradient(worldPosition).Height;
    /// <summary>Explicitly request height without authoring an unused gradient. The same exact four
    /// decoded knots, triangle, finite/range and Clamp/Reject checks apply. Sample retains its old graph.</summary>
    public ShaderExpr<ShaderFloat> SampleHeightOnly(ShaderExpr<ShaderFloat3> worldPosition)
        => WorldTerrainHeightAuthoring.SampleHeightOnly(this, worldPosition);
}

/// <summary>Public typed terrain reads for Compute and Material Fragment. Five shared Native declarations
/// and four exact decoded taps supply both height and gradient. Invalid positions, rejected outside reads,
/// or corrupt decoded data produce a NaN sentinel rather than an implicit height replacement.</summary>
public static class WorldTerrainHeightAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WorldTerrainHeightAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
    public static WorldTerrainHeightBinding Bind(RenderShaderBuilder shader, WorldTerrainHeight source, string bindingName = "worldTerrainHeight")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Material))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_STAGE");
        return new(source, shader.Graph, shader.Texture(bindingName, source.Texture));
    }

    /// <summary>Declare the terrain sampler on a skeleton material or post graph. Supply the same source texture at binding time.</summary>
    public static WorldTerrainHeightBinding Bind(ShaderGraphBuilder graph, WorldTerrainHeight source, string bindingName = "worldTerrainHeight")
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(source);
        return new(source, graph, graph.Texture2D(bindingName, ShaderSemantic.None));
    }
    /// <summary>Read an exact copy of the source's RGBA float-byte knots inside a shared immutable Data atlas.
    /// The complete tile must match before any Shader resource is declared. Explicit LOD zero texel centres
    /// permit Nearest filtering, or Linear filtering when both atlas dimensions are powers of two.</summary>
    public static WorldTerrainHeightBinding BindAtlas(RenderShaderBuilder shader, WorldTerrainHeight source,
        Texture2DAsset atlas, int x, int y, string bindingName = "worldTerrainHeightAtlas")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(atlas);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Material))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_STAGE");
        if (atlas.ColorSpace != TextureColorSpace.Data)
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_ATLAS_FORMAT");
        if (atlas.Filter is not (TextureFilter.Nearest or TextureFilter.Linear)
            || atlas.Filter == TextureFilter.Linear && (!BitOperations.IsPow2((uint)atlas.Width) || !BitOperations.IsPow2((uint)atlas.Height)))
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_ATLAS_FILTER");
        if (x < 0 || y < 0 || x > atlas.Width - source.Width || y > atlas.Height - source.Height)
            throw new RenderContractException("WORLD_TERRAIN_HEIGHT_ATLAS_BOUNDS");
        var sourceBytes = source.Texture.CopyMip(0); var atlasBytes = atlas.CopyMip(0);
        for (int row = 0; row < source.Height; row++)
            if (!sourceBytes.AsSpan(row * source.Width * 4, source.Width * 4)
                .SequenceEqual(atlasBytes.AsSpan(((y + row) * atlas.Width + x) * 4, source.Width * 4)))
                throw new RenderContractException("WORLD_TERRAIN_HEIGHT_ATLAS_BYTES");
        return new(source, shader.Graph, shader.Texture(bindingName, atlas), atlas, x, y);
    }
    public static ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, WorldTerrainHeight source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldTerrainHeight")
        => SampleWithGradient(shader, source, worldPosition, bindingName).Height;
    public static ShaderWorldTerrainHeightSample SampleWithGradient(RenderShaderBuilder shader, WorldTerrainHeight source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldTerrainHeight")
        => SampleWithGradient(Bind(shader, source, bindingName), worldPosition);
    public static ShaderExpr<ShaderFloat> SampleHeightOnly(RenderShaderBuilder shader, WorldTerrainHeight source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldTerrainHeight")
        => SampleHeightOnly(Bind(shader, source, bindingName), worldPosition);
    /// <summary>Exact height-only entrance. It omits the gradient declaration/output, retaining all
    /// position, decoded-knot, interpolation and boundary guards. Validated immutable terrain bounds
    /// already keep any unrequested derivative finite; this does not accept a weaker terrain asset.</summary>
    public static ShaderExpr<ShaderFloat> SampleHeightOnly(WorldTerrainHeightBinding binding, ShaderExpr<ShaderFloat3> worldPosition)
        => SampleExpressions(binding, worldPosition, includeGradient: false).Height;
    public static ShaderWorldTerrainHeightSample SampleWithGradient(WorldTerrainHeightBinding binding, ShaderExpr<ShaderFloat3> worldPosition)
    {
        var value = SampleExpressions(binding, worldPosition, includeGradient: true);
        return new(value.Height, value.Gradient ?? throw new RenderContractException("WORLD_TERRAIN_HEIGHT_GRADIENT_REQUIRED"));
    }
    private static (ShaderExpr<ShaderFloat> Height, ShaderExpr<ShaderFloat3>? Gradient) SampleExpressions(
        WorldTerrainHeightBinding binding, ShaderExpr<ShaderFloat3> worldPosition, bool includeGradient)
    {
        ArgumentNullException.ThrowIfNull(binding); var g = binding.Graph; var terrain = binding.Source; var domain = terrain.Domain;
        if (!ReferenceEquals(worldPosition.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Terrain positions must belong to the bound Shader graph.");
        var node = g.Node(worldPosition.NodeId);
        if (node.Type != ShaderValueType.Float3 || node.Semantic != ShaderSemantic.WorldPosition)
            throw ShaderErrors.Fail("WORLD_TERRAIN_HEIGHT_MEANING", "Terrain reads require a typed world position.", node);
        var dimensions = g.Constant(new Vector2(terrain.Width, terrain.Height));
        const string coordinate = "((p.xz-o)/extent)";
        Native(g, "terrainHeightWorldUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("o", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "(" + Finite("p") + "&&" + Finite(coordinate) + "?" + coordinate + ":float2(" + Invalid + "))");
        var uv = g.Call<ShaderFloat2>("terrainHeightWorldUv", Source, ShaderValue.From(worldPosition),
            ShaderValue.From(g.Constant(domain.Origin)), ShaderValue.From(g.Constant(domain.Size)));
        if (binding.Atlas is null)
            Native(g, "terrainHeightTapUv", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("weights", ShaderValueType.Float)],
                "(" + Finite("uv") + "?(weights==1.0?clamp(saturate(uv)*(size-1.0)-min(floor(saturate(uv)*(size-1.0)),size-2.0),0.0,1.0)"
                + ":(min(floor(saturate(uv)*(size-1.0)),size-2.0)+offset+0.5)/size):float2(0.5)/size)");
        else
            Native(g, "terrainHeightAtlasTapUv", ShaderValueType.Float2,
                [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("offset", ShaderValueType.Float2),
                 new("atlasSize", ShaderValueType.Float2), new("origin", ShaderValueType.Float2), new("weights", ShaderValueType.Float)],
                "(" + Finite("uv") + "?(weights==1.0?clamp(saturate(uv)*(size-1.0)-min(floor(saturate(uv)*(size-1.0)),size-2.0),0.0,1.0)"
                + ":(min(floor(saturate(uv)*(size-1.0)),size-2.0)+offset+origin+0.5)/atlasSize):(origin+0.5)/atlasSize)");
        string Bytes(string component) => "uint3(round(v." + component + "*255.0),0,0).x";
        string decoded = "asfloat(" + Bytes("x") + "|(" + Bytes("y") + "<<8)|(" + Bytes("z") + "<<16)|(" + Bytes("w") + "<<24))";
        Native(g, "terrainHeightDecode", ShaderValueType.Float, [new("v", ShaderValueType.Float4)],
            "(" + Finite(decoded) + "&&abs(" + decoded + ")<=100000.0?" + decoded + ":" + Invalid + ")");
        var taps = new ShaderExpr<ShaderFloat>[4];
        Vector2[] offsets = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One];
        for (int i = 0; i < 4; i++)
        {
            var tapUv = binding.Atlas is null
                ? g.Call<ShaderFloat2>("terrainHeightTapUv", Source, ShaderValue.From(uv), ShaderValue.From(dimensions),
                    ShaderValue.From(g.Constant(offsets[i])), ShaderValue.From(g.Constant(0f)))
                : g.Call<ShaderFloat2>("terrainHeightAtlasTapUv", Source, ShaderValue.From(uv), ShaderValue.From(dimensions),
                    ShaderValue.From(g.Constant(offsets[i])), ShaderValue.From(g.Constant(binding.AtlasSize)), ShaderValue.From(g.Constant(binding.TexelOrigin)),
                    ShaderValue.From(g.Constant(0f)));
            taps[i] = g.Call<ShaderFloat>("terrainHeightDecode", Source, ShaderValue.From(g.Sample(binding.Texture, tapUv, g.Constant(0f))));
        }
        // Evaluate the cell fraction before normalization to texel centres. Reconstructing it from
        // normalized tap UV can flip the chosen diagonal through an avoidable floating-point round trip.
        var weights = binding.Atlas is null
            ? g.Call<ShaderFloat2>("terrainHeightTapUv", Source, ShaderValue.From(uv), ShaderValue.From(dimensions),
                ShaderValue.From(g.Constant(Vector2.Zero)), ShaderValue.From(g.Constant(1f)))
            : g.Call<ShaderFloat2>("terrainHeightAtlasTapUv", Source, ShaderValue.From(uv), ShaderValue.From(dimensions),
                ShaderValue.From(g.Constant(Vector2.Zero)), ShaderValue.From(g.Constant(binding.AtlasSize)), ShaderValue.From(g.Constant(binding.TexelOrigin)),
                ShaderValue.From(g.Constant(1f)));
        string valid = Finite("uv") + "&&" + Finite("w") + "&&" + Finite("float4(a,b,c,d)")
            + "&&all(abs(float4(a,b,c,d))<=100000.0)&&(all(uv>=0.0)&&all(uv<=1.0)||boundary==0.0)";
        Native(g, "terrainHeightTriangle", ShaderValueType.Float,
            [new("uv", ShaderValueType.Float2), new("w", ShaderValueType.Float2), new("a", ShaderValueType.Float), new("b", ShaderValueType.Float),
             new("c", ShaderValueType.Float), new("d", ShaderValueType.Float), new("boundary", ShaderValueType.Float)],
            "(" + valid + "?(w.x+w.y<=1.0?a*(1.0-w.x-w.y)+b*w.x+c*w.y:d*(w.x+w.y-1.0)+b*(1.0-w.y)+c*(1.0-w.x)):" + Invalid + ")");
        if (includeGradient) Native(g, "terrainHeightGradient", ShaderValueType.Float3,
            [new("uv", ShaderValueType.Float2), new("w", ShaderValueType.Float2), new("a", ShaderValueType.Float), new("b", ShaderValueType.Float),
             new("c", ShaderValueType.Float), new("d", ShaderValueType.Float), new("scale", ShaderValueType.Float2), new("boundary", ShaderValueType.Float)],
            "(" + valid + "?float3(uv.x>=0.0&&uv.x<=1.0?(w.x+w.y<=1.0?b-a:d-c)*scale.x:0.0,0.0,"
            + "uv.y>=0.0&&uv.y<=1.0?(w.x+w.y<=1.0?c-a:d-b)*scale.y:0.0):float3(" + Invalid + "))");
        var height = g.Call<ShaderFloat>("terrainHeightTriangle", Source, ShaderValue.From(uv), ShaderValue.From(weights),
            ShaderValue.From(taps[0]), ShaderValue.From(taps[1]), ShaderValue.From(taps[2]), ShaderValue.From(taps[3]), ShaderValue.From(g.Constant((float)domain.Boundary)));
        if (!includeGradient) return (height, null);
        var gradient = g.Call<ShaderFloat3>("terrainHeightGradient", Source, ShaderValue.From(uv), ShaderValue.From(weights),
            ShaderValue.From(taps[0]), ShaderValue.From(taps[1]), ShaderValue.From(taps[2]), ShaderValue.From(taps[3]),
            ShaderValue.From(g.Constant(new Vector2((terrain.Width - 1) / domain.Size.X, (terrain.Height - 1) / domain.Size.Y))),
            ShaderValue.From(g.Constant((float)domain.Boundary)));
        return (height, gradient);
    }
}
