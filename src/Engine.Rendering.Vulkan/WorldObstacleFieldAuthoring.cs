using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One obstacle's world X/Z footprint: an ellipse with half extents along its own X and Z axes,
/// rotated by Yaw about world +Y with the same sign as <see cref="Matrix4x4.CreateRotationY(float)"/>.</summary>
public readonly record struct WorldObstacleFootprint(Vector2 Center, Vector2 HalfExtents, float Yaw = 0)
{
    /// <summary>Approximate footprint of an object whose local shape fits the ellipsoid radius
    /// <paramref name="localRadius"/>, placed by <paramref name="world"/>. The local X and Z axes are
    /// projected onto world X/Z; tilt toward Y shortens them. This is a bounded footprint, not a mesh hull.</summary>
    public static WorldObstacleFootprint FromWorld(Matrix4x4 world, Vector3 localRadius)
    {
        if (!float.IsFinite(localRadius.X) || !float.IsFinite(localRadius.Z) || localRadius.X <= 0 || localRadius.Z <= 0)
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_FOOTPRINT");
        var u = Vector3.TransformNormal(Vector3.UnitX * localRadius.X, world);
        var v = Vector3.TransformNormal(Vector3.UnitZ * localRadius.Z, world);
        var a = new Vector2(u.X, u.Z); var b = new Vector2(v.X, v.Z);
        // Yaw follows the projected local X axis: CreateRotationY maps +X to (cos, -sin).
        return new(new(world.Translation.X, world.Translation.Z), new(a.Length(), b.Length()), MathF.Atan2(-a.Y, a.X));
    }
}

/// <summary>The lee of the obstacles for waves travelling along <see cref="Direction"/> (world X/Z, normalized
/// on use). Behind each obstacle the transmission falls to <see cref="Floor"/> over the obstacle's own depth
/// and recovers to one at <see cref="Length"/> metres downstream. The shadow widens by <see cref="Spread"/>
/// metres per metre and its strength falls by the same widening ratio. This is an authored shelter field,
/// not diffraction, refraction or a wave solver.</summary>
public sealed record WorldObstacleShelter
{
    public Vector2 Direction { get; init; } = Vector2.UnitY;
    public float Length { get; init; } = 12;
    public float Spread { get; init; } = .15f;
    public float Floor { get; init; } = .1f;
    public void Validate()
    {
        if (!float.IsFinite(Direction.X) || !float.IsFinite(Direction.Y) || Direction.Length() < 1e-6f
            || !float.IsFinite(Length) || Length is < .01f or > 10000 || !float.IsFinite(Spread) || Spread is < 0 or > 2
            || !float.IsFinite(Floor) || Floor is < 0 or > 1)
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_SHELTER");
    }
}

/// <summary>Fixed Y-up world X/Z domain of the baked field. Reads outside clamp to the edge knots and have
/// zero derivative on the outside axis; author the domain over every obstacle and every reader.</summary>
public sealed record WorldObstacleFieldDomain
{
    public Vector2 Origin { get; init; }
    public Vector2 Size { get; init; } = new(8);
    public void Validate()
    {
        if (!float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || Origin.Length() > 1000000
            || !float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is < .001f or > 100000 || Size.Y is < .001f or > 100000)
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_DOMAIN");
    }
}

/// <summary>Signed distance in metres to the nearest footprint (negative inside) and the wave transmission
/// in [Floor, 1], each with its world (d/dX, d/dZ) covector of the bilinear field.</summary>
public readonly record struct WorldObstacleSample(float Distance, Vector2 DistanceGradient, float Transmission, Vector2 TransmissionGradient);
public sealed record ShaderWorldObstacleSample(ShaderExpr<ShaderFloat> Distance, ShaderExpr<ShaderFloat2> DistanceGradient,
    ShaderExpr<ShaderFloat> Transmission, ShaderExpr<ShaderFloat2> TransmissionGradient);

/// <summary>Immutable obstacle field baked on the CPU from footprints: 2..129 row-major knots per axis for
/// each of two channels, signed distance then transmission. Each exact f32 is packed as four Data bytes in
/// a Width x (2*Height) nearest/clamp texture with no mip generation; reads are bilinear over four decoded knots.</summary>
public sealed class WorldObstacleField
{
    public const int MaximumResolution = 129, MaximumObstacles = 4096, HeaderBytes = 64,
        MaximumBytes = HeaderBytes + 2 * MaximumResolution * MaximumResolution * 4;
    public const float MaximumDistance = 100000;
    public WorldObstacleFieldDomain Domain { get; }
    public WorldObstacleShelter Shelter { get; }
    public int Width { get; }
    public int Height { get; }
    public int ObstacleCount { get; }
    public Texture2DAsset Texture { get; }
    public string ContentSha256 { get; }
    public float MinimumTransmission { get; }
    private readonly float[] distance, transmission;
    private readonly byte[] payload;
    private WorldObstacleField(WorldObstacleFieldDomain domain, WorldObstacleShelter shelter, int width, int height, int count,
        float[] distance, float[] transmission)
    {
        Domain = domain; Shelter = shelter; Width = width; Height = height; ObstacleCount = count;
        this.distance = distance; this.transmission = transmission;
        if (distance.Any(v => !float.IsFinite(v) || MathF.Abs(v) > MaximumDistance)
            || transmission.Any(v => !float.IsFinite(v) || v < shelter.Floor - 1e-6f || v > 1))
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_VALUE");
        payload = new byte[HeaderBytes + 2 * width * height * 4]; "WOF1"u8.CopyTo(payload);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), height);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), count);
        float[] frame = [domain.Origin.X, domain.Origin.Y, domain.Size.X, domain.Size.Y,
            shelter.Direction.X, shelter.Direction.Y, shelter.Length, shelter.Spread, shelter.Floor];
        for (int i = 0; i < frame.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16 + i * 4), frame[i]);
        for (int i = 0; i < distance.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(HeaderBytes + i * 4), distance[i]);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(HeaderBytes + (distance.Length + i) * 4), transmission[i]);
        }
        Texture = new Texture2DAsset(width, height * 2, payload.AsSpan(HeaderBytes).ToArray(),
            TextureColorSpace.Data, TextureFilter.Nearest, TextureAddress.Clamp);
        MinimumTransmission = transmission.Min();
        ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
    }

    public static WorldObstacleField Create(int width, int height, IReadOnlyList<WorldObstacleFootprint> obstacles,
        WorldObstacleFieldDomain domain, WorldObstacleShelter? shelter = null)
    {
        ArgumentNullException.ThrowIfNull(obstacles); ArgumentNullException.ThrowIfNull(domain);
        shelter ??= new(); domain.Validate(); shelter.Validate();
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution)
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_SHAPE");
        var owned = obstacles.ToArray();
        if (owned.Length is < 1 or > MaximumObstacles || owned.Any(o => !float.IsFinite(o.Center.X) || !float.IsFinite(o.Center.Y)
                || o.Center.Length() > 1000000 || !float.IsFinite(o.Yaw) || !float.IsFinite(o.HalfExtents.X) || !float.IsFinite(o.HalfExtents.Y)
                || o.HalfExtents.X is < .001f or > 10000 || o.HalfExtents.Y is < .001f or > 10000))
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_FOOTPRINT");
        var d = new float[width * height]; var t = new float[width * height];
        for (int z = 0; z < height; z++) for (int x = 0; x < width; x++)
        {
            var p = domain.Origin + domain.Size * new Vector2(x / (width - 1f), z / (height - 1f));
            var bake = Bake(owned, shelter, new(p.X, p.Y));
            d[z * width + x] = (float)Math.Clamp(bake.Distance, -MaximumDistance, MaximumDistance);
            t[z * width + x] = (float)Math.Clamp(bake.Transmission, shelter.Floor, 1);
        }
        return new(domain, shelter, width, height, owned.Length, d, t);
    }

    /// <summary>The exact CPU bake at one world X/Z point, before knot quantization. Distance is the
    /// first-order ellipse distance f/|grad f| with f=|q|-1 in each footprint's normalized frame.</summary>
    public static (double Distance, double Transmission) Bake(IReadOnlyList<WorldObstacleFootprint> obstacles,
        WorldObstacleShelter shelter, Vector2 point)
    {
        ArgumentNullException.ThrowIfNull(obstacles); ArgumentNullException.ThrowIfNull(shelter);
        var dir = Vector2.Normalize(shelter.Direction); double dx = dir.X, dz = dir.Y, nx = -dz, nz = dx;
        double best = double.PositiveInfinity, keep = 1;
        foreach (var o in obstacles)
        {
            double c = Math.Cos(o.Yaw), s = Math.Sin(o.Yaw);
            // CreateRotationY: local +X -> (c, -s), local +Z -> (s, c) in world X/Z.
            double ex = c, ez = -s, fx = s, fz = c, a = o.HalfExtents.X, b = o.HalfExtents.Y;
            double px = point.X - o.Center.X, pz = point.Y - o.Center.Y;
            double lx = px * ex + pz * ez, lz = px * fx + pz * fz, qx = lx / a, qz = lz / b, k = Math.Sqrt(qx * qx + qz * qz);
            double distance;
            if (k < 1e-9) distance = -Math.Min(a, b);
            else
            {
                double grad = Math.Sqrt(qx * qx / (a * a) + qz * qz / (b * b)) / k;
                distance = (k - 1) / grad;
            }
            best = Math.Min(best, distance);
            // Footprint half width across, and half depth along, the wave direction.
            double across = Math.Sqrt(Math.Pow(a * (nx * ex + nz * ez), 2) + Math.Pow(b * (nx * fx + nz * fz), 2));
            double along = Math.Sqrt(Math.Pow(a * (dx * ex + dz * ez), 2) + Math.Pow(b * (dx * fx + dz * fz), 2));
            double downstream = px * dx + pz * dz, lateral = Math.Abs(px * nx + pz * nz);
            double half = across + shelter.Spread * Math.Max(downstream, 0);
            double lee = (1 - Smooth(half * .7, half * 1.15, lateral)) * Smooth(-along, 0, downstream)
                * (1 - Smooth(0, shelter.Length, downstream)) * (across / half);
            if (distance < 0) lee = 1;
            keep *= 1 - (1 - shelter.Floor) * lee;
        }
        return (best, keep);
    }
    private static double Smooth(double a, double b, double x) { double u = Math.Clamp((x - a) / (b - a), 0, 1); return u * u * (3 - 2 * u); }

    public byte[] Save() => payload.ToArray();
    public static WorldObstacleField Load(byte[] bytes)
    {
        if (bytes is null || bytes.Length is < HeaderBytes or > MaximumBytes || !bytes.AsSpan(0, 4).SequenceEqual("WOF1"u8))
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_PAYLOAD");
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)), height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8)),
            count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution || count is < 1 or > MaximumObstacles
            || bytes.Length != HeaderBytes + 2 * width * height * 4)
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_SHAPE");
        float F(int i) => BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(16 + i * 4));
        var domain = new WorldObstacleFieldDomain { Origin = new(F(0), F(1)), Size = new(F(2), F(3)) };
        var shelter = new WorldObstacleShelter { Direction = new(F(4), F(5)), Length = F(6), Spread = F(7), Floor = F(8) };
        domain.Validate(); shelter.Validate();
        var d = new float[width * height]; var t = new float[width * height];
        for (int i = 0; i < d.Length; i++)
        {
            d[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(HeaderBytes + i * 4));
            t[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(HeaderBytes + (d.Length + i) * 4));
        }
        return new(domain, shelter, width, height, count, d, t);
    }

    /// <summary>Independent CPU bilinear reference of the baked knots, in f32 like the GPU reader.</summary>
    public WorldObstacleSample Sample(Vector3 worldPosition)
    {
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z))
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_POSITION");
        var uv = (new Vector2(worldPosition.X, worldPosition.Z) - Domain.Origin) / Domain.Size;
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) throw new RenderContractException("WORLD_OBSTACLE_FIELD_POSITION");
        var clamped = Vector2.Clamp(uv, Vector2.Zero, Vector2.One);
        float x = clamped.X * (Width - 1), z = clamped.Y * (Height - 1);
        int ix = Math.Min((int)MathF.Floor(x), Width - 2), iz = Math.Min((int)MathF.Floor(z), Height - 2);
        float tx = Math.Clamp(x - ix, 0, 1), tz = Math.Clamp(z - iz, 0, 1);
        var scale = new Vector2((Width - 1) / Domain.Size.X, (Height - 1) / Domain.Size.Y);
        (float Value, Vector2 Gradient) Read(float[] values)
        {
            float a = values[iz * Width + ix], b = values[iz * Width + ix + 1], c = values[(iz + 1) * Width + ix], d = values[(iz + 1) * Width + ix + 1];
            float value = (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * tz;
            var gradient = new Vector2(((b - a) + ((d - c) - (b - a)) * tz) * scale.X, ((c - a) + ((d - b) - (c - a)) * tx) * scale.Y);
            if (uv.X < 0 || uv.X > 1) gradient.X = 0;
            if (uv.Y < 0 || uv.Y > 1) gradient.Y = 0;
            return (value, gradient);
        }
        var dist = Read(distance); var trans = Read(transmission);
        return new(dist.Value, dist.Gradient, trans.Value, trans.Gradient);
    }
    /// <summary>Smooth contact support 1 - smoothstep(0, band, distance): one inside and on the footprint,
    /// zero at <paramref name="band"/> metres outside. Matches <see cref="WorldObstacleFieldAuthoring.ContactSupport"/>.</summary>
    public static float ContactSupport(float distance, float band)
    {
        if (!float.IsFinite(band) || band <= 0) throw new RenderContractException("WORLD_OBSTACLE_FIELD_CONTACT");
        float u = Math.Clamp(distance / band, 0, 1); return 1 - u * u * (3 - 2 * u);
    }
}

/// <summary>One owned resource declaration reused by any number of positions on that same Shader builder.</summary>
public sealed class WorldObstacleFieldBinding
{
    public WorldObstacleField Source { get; }
    internal RenderShaderBuilder Shader { get; }
    internal ShaderSampled2D Texture { get; }
    internal WorldObstacleFieldBinding(WorldObstacleField source, RenderShaderBuilder shader, ShaderSampled2D texture)
    { Source = source; Shader = shader; Texture = texture; }
    public ShaderWorldObstacleSample Sample(ShaderExpr<ShaderFloat3> worldPosition) => WorldObstacleFieldAuthoring.Sample(this, worldPosition);
}

/// <summary>Public typed obstacle-field reads for Compute and Material/Color Fragment. A wave recipe
/// multiplies its height by Transmission (adding Height*TransmissionGradient to its own gradient) and may
/// drive contact foam from Distance. Invalid positions or corrupt decoded knots produce a NaN sentinel.</summary>
public static class WorldObstacleFieldAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WorldObstacleFieldAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
    public static WorldObstacleFieldBinding Bind(RenderShaderBuilder shader, WorldObstacleField source, string bindingName = "worldObstacleField")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Material))
            throw new RenderContractException("WORLD_OBSTACLE_FIELD_STAGE");
        return new(source, shader, shader.Texture(bindingName, source.Texture));
    }
    public static ShaderWorldObstacleSample Sample(RenderShaderBuilder shader, WorldObstacleField source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldObstacleField")
        => Sample(Bind(shader, source, bindingName), worldPosition);
    public static ShaderWorldObstacleSample Sample(WorldObstacleFieldBinding binding, ShaderExpr<ShaderFloat3> worldPosition)
    {
        ArgumentNullException.ThrowIfNull(binding); var g = binding.Shader.Graph; var field = binding.Source; var domain = field.Domain;
        if (!ReferenceEquals(worldPosition.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Obstacle-field positions must belong to the bound Shader graph.");
        var node = g.Node(worldPosition.NodeId);
        if (node.Type != ShaderValueType.Float3 || node.Semantic != ShaderSemantic.WorldPosition)
            throw ShaderErrors.Fail("WORLD_OBSTACLE_FIELD_MEANING", "Obstacle-field reads require a typed world position.", node);
        const string coordinate = "((p.xz-o)/extent)";
        Native(g, "obstacleFieldWorldUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("o", ShaderValueType.Float2), new("extent", ShaderValueType.Float2)],
            "(" + Finite("p") + "&&" + Finite(coordinate) + "?" + coordinate + ":float2(" + Invalid + "))");
        var uv = g.Call<ShaderFloat2>("obstacleFieldWorldUv", Source, ShaderValue.From(worldPosition),
            ShaderValue.From(g.Constant(domain.Origin)), ShaderValue.From(g.Constant(domain.Size)));
        // size=(W,H) knots per channel. weights==1 returns the cell fraction; otherwise the texel centre of
        // tap offset in channel row block 'row' of the Width x 2H texture.
        Native(g, "obstacleFieldTapUv", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("offset", ShaderValueType.Float2),
             new("row", ShaderValueType.Float), new("weights", ShaderValueType.Float)],
            "(" + Finite("uv") + "?(weights==1.0?clamp(saturate(uv)*(size-1.0)-min(floor(saturate(uv)*(size-1.0)),size-2.0),0.0,1.0)"
            + ":(min(floor(saturate(uv)*(size-1.0)),size-2.0)+offset+float2(0.0,row*size.y)+0.5)/float2(size.x,2.0*size.y)):float2(0.5)/size)");
        string Bytes(string component) => "uint3(round(v." + component + "*255.0),0,0).x";
        string decoded = "asfloat(" + Bytes("x") + "|(" + Bytes("y") + "<<8)|(" + Bytes("z") + "<<16)|(" + Bytes("w") + "<<24))";
        Native(g, "obstacleFieldDecode", ShaderValueType.Float, [new("v", ShaderValueType.Float4)],
            "(" + Finite(decoded) + "&&abs(" + decoded + ")<=100000.0?" + decoded + ":" + Invalid + ")");
        // Bilinear value and its (d/dX, d/dZ); an outside axis has zero derivative.
        Native(g, "obstacleFieldBilinear", ShaderValueType.Float3,
            [new("uv", ShaderValueType.Float2), new("w", ShaderValueType.Float2), new("a", ShaderValueType.Float), new("b", ShaderValueType.Float),
             new("c", ShaderValueType.Float), new("d", ShaderValueType.Float), new("scale", ShaderValueType.Float2)],
            "(" + Finite("uv") + "&&" + Finite("w") + "&&" + Finite("float4(a,b,c,d)")
            + "?float3((a+(b-a)*w.x)+((c+(d-c)*w.x)-(a+(b-a)*w.x))*w.y,"
            + "uv.x>=0.0&&uv.x<=1.0?((b-a)+((d-c)-(b-a))*w.y)*scale.x:0.0,"
            + "uv.y>=0.0&&uv.y<=1.0?((c-a)+((d-b)-(c-a))*w.x)*scale.y:0.0):float3(" + Invalid + "))");
        var size = g.Constant(new Vector2(field.Width, field.Height));
        var weights = g.Call<ShaderFloat2>("obstacleFieldTapUv", Source, ShaderValue.From(uv), ShaderValue.From(size),
            ShaderValue.From(g.Constant(Vector2.Zero)), ShaderValue.From(g.Constant(0f)), ShaderValue.From(g.Constant(1f)));
        var scale = g.Constant(new Vector2((field.Width - 1) / domain.Size.X, (field.Height - 1) / domain.Size.Y));
        Vector2[] offsets = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One];
        ShaderExpr<ShaderFloat3> Channel(float row)
        {
            var taps = new ShaderExpr<ShaderFloat>[4];
            for (int i = 0; i < 4; i++)
            {
                var tapUv = g.Call<ShaderFloat2>("obstacleFieldTapUv", Source, ShaderValue.From(uv), ShaderValue.From(size),
                    ShaderValue.From(g.Constant(offsets[i])), ShaderValue.From(g.Constant(row)), ShaderValue.From(g.Constant(0f)));
                taps[i] = g.Call<ShaderFloat>("obstacleFieldDecode", Source, ShaderValue.From(g.Sample(binding.Texture, tapUv, g.Constant(0f))));
            }
            return g.Call<ShaderFloat3>("obstacleFieldBilinear", Source, ShaderValue.From(uv), ShaderValue.From(weights),
                ShaderValue.From(taps[0]), ShaderValue.From(taps[1]), ShaderValue.From(taps[2]), ShaderValue.From(taps[3]), ShaderValue.From(scale));
        }
        var distance = Channel(0); var transmission = Channel(1);
        return new(g.Component(distance, 0), g.Components<ShaderFloat2>(distance, 1, 2),
            g.Component(transmission, 0), g.Components<ShaderFloat2>(transmission, 1, 2));
    }
    /// <summary>1 - smoothstep(0, band, distance), the same polynomial as <see cref="WorldObstacleField.ContactSupport"/>.</summary>
    public static ShaderExpr<ShaderFloat> ContactSupport(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> distance, float band)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!float.IsFinite(band) || band <= 0) throw new RenderContractException("WORLD_OBSTACLE_FIELD_CONTACT");
        Native(graph, "obstacleFieldContact", ShaderValueType.Float, [new("d", ShaderValueType.Float), new("band", ShaderValueType.Float)],
            "(1.0-smoothstep(0.0,band,d))");
        return graph.Call<ShaderFloat>("obstacleFieldContact", Source, ShaderValue.From(distance), ShaderValue.From(graph.Constant(band)));
    }
}
