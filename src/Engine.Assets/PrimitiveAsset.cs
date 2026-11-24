using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Core.Numerics.Prototypes;
using Engine.Rendering;

namespace Engine.Assets;

public enum PrimitiveKind { Box, Sphere, Capsule, Plane, Cylinder, Cone, Torus, Circle, Ring, Lathe, Extrude, Tube, Icosahedron, Octahedron, Dodecahedron, Tetrahedron }

/// <summary>Canonical Q32.32 metre dimensions. Box=(half X,Y,Z), Sphere=(radius,0,0), Capsule=(radius,half segment,0), Plane=(half X,0,half Z).</summary>
public readonly record struct PrimitiveDimensions(long XRaw, long YRaw, long ZRaw);

/// <summary>Owned visual geometry plus the exact dimensions from which an existing physics shape can be authored.</summary>
public sealed class PrimitiveAsset
{
    private readonly ForwardMesh mesh;
    public PrimitiveKind Kind { get; }
    public PrimitiveDimensions Dimensions { get; }
    public string Id => mesh.Id;
    public string GeometrySha256 => mesh.AssetSha256;
    public int VertexCount => mesh.Vertices.Length;
    public int IndexCount => mesh.Indices.Length;
    public ForwardMesh Mesh => mesh with { Vertices = mesh.Vertices.ToArray(), Indices = mesh.Indices.ToArray() };
    internal PrimitiveAsset(string id, PrimitiveKind kind, PrimitiveDimensions dimensions, ForwardVertex[] vertices, uint[] indices)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || id.Any(char.IsControl)) throw new AssetImportException("PRIMITIVE_ID", "id");
        try { _ = new System.Text.UTF8Encoding(false, true).GetByteCount(id); }
        catch (System.Text.EncoderFallbackException) { throw new AssetImportException("PRIMITIVE_ID", "id"); }
        Kind = kind; Dimensions = dimensions;
        byte[] payload = [..MemoryMarshal.AsBytes(vertices.AsSpan()), ..MemoryMarshal.AsBytes(indices.AsSpan())];
        mesh = new(id, vertices.ToArray(), indices.ToArray(), AssetInput.Hash(payload), "PrimitiveFactory." + kind);
        mesh.Validate();
    }
    // Both instances keep the same immutable, private mesh; Mesh always exports fresh arrays.
    private PrimitiveAsset(PrimitiveAsset validated) { mesh=validated.mesh;Kind=validated.Kind;Dimensions=validated.Dimensions; }
    internal PrimitiveAsset DuplicateValidated() => new(this);
    internal long PrivateGeometryBytes => (long)mesh.Vertices.Length * 32 + (long)mesh.Indices.Length * sizeof(uint);
}

/// <summary>Centred, metre-sized meshes with outward winding, unit normals and UVs. Does not alter the legacy ForwardGeometry shapes.</summary>
public static partial class PrimitiveFactory
{
    private const long S = Fix64.Scale;
    private readonly record struct SphereKey(string Id,long Radius,int Segments,int Rings);
    private sealed record CachedSphere(SphereKey Key,PrimitiveAsset Asset);
    private static readonly object SphereCacheLock=new();
    private static readonly Dictionary<SphereKey,LinkedListNode<CachedSphere>> SphereCache=[];
    private static readonly LinkedList<CachedSphere> SphereLru=[];
    private const long SphereCacheByteLimit=8L*1024*1024;
    private const int SphereCacheEntryLimit=128;
    private static long sphereCacheBytes,sphereCacheHits,sphereCacheMisses;
    private static PrimitiveAsset? Cached(SphereKey key)
    {
        lock(SphereCacheLock)
        {
            if(!SphereCache.TryGetValue(key,out var node)){sphereCacheMisses++;return null;}
            SphereLru.Remove(node);SphereLru.AddFirst(node);sphereCacheHits++;
            return node.Value.Asset.DuplicateValidated();
        }
    }
    private static void Remember(SphereKey key,PrimitiveAsset asset)
    {
        long bytes=asset.PrivateGeometryBytes;if(bytes>SphereCacheByteLimit)return;
        lock(SphereCacheLock)
        {
            if(SphereCache.ContainsKey(key))return;
            while(SphereLru.Count>=SphereCacheEntryLimit||sphereCacheBytes+bytes>SphereCacheByteLimit)
            {
                var last=SphereLru.Last!;SphereLru.RemoveLast();SphereCache.Remove(last.Value.Key);
                sphereCacheBytes-=last.Value.Asset.PrivateGeometryBytes;
            }
            var node=SphereLru.AddFirst(new CachedSphere(key,asset));SphereCache.Add(key,node);sphereCacheBytes+=bytes;
        }
    }
    private static float Metres(long value) => (float)(value / (double)S);
    private static long Positive(Fix64 value, string name)
        => value.Raw > 0 ? value.Raw : throw new AssetImportException("PRIMITIVE_DIMENSION", name, "Expected positive metres.");
    private static long Half(Fix64 value, string name)
    {
        _ = Positive(value, name); long half = (value / Fix64.FromInt64(2)).Raw;
        return half > 0 ? half : throw new AssetImportException("PRIMITIVE_DIMENSION", name, "Half extent quantizes to zero.");
    }
    public static PrimitiveAsset Box(string id, Fix64 width, Fix64 height, Fix64 depth)
    {
        long x = Half(width, nameof(width)), y = Half(height, nameof(height)), z = Half(depth, nameof(depth));
        // Reuse the legacy cube's independent faces/UV topology; its original +/-1 dimensions stay unchanged.
        var mesh = ForwardGeometry.Cube(id); var scale = new Vector3(Metres(x), Metres(y), Metres(z));
        for (int i = 0; i < mesh.Vertices.Length; i++) mesh.Vertices[i].Position *= scale;
        return new(id, PrimitiveKind.Box, new(x, y, z), mesh.Vertices, mesh.Indices);
    }
    public static PrimitiveAsset Plane(string id, Fix64 width, Fix64 depth)
    {
        long x = Half(width, nameof(width)), z = Half(depth, nameof(depth)); float a = Metres(x), b = Metres(z);
        ForwardVertex[] vertices = [new(new(-a, 0, -b), Vector3.UnitY, new(0, 0)), new(new(a, 0, -b), Vector3.UnitY, new(1, 0)),
            new(new(a, 0, b), Vector3.UnitY, new(1, 1)), new(new(-a, 0, b), Vector3.UnitY, new(0, 1))];
        return new(id, PrimitiveKind.Plane, new(x, 0, z), vertices, [0, 2, 1, 0, 3, 2]);
    }
    public static PrimitiveAsset Sphere(string id, Fix64 radius, int segments = 32, int rings = 16)
    {
        long r = Positive(radius, nameof(radius));
        ValidateTessellation(segments, rings, (long)rings + 1);
        // Exact immutable inputs are the whole key. A hit reuses only an earlier successful
        // geometry/identity validation; changed inputs take the original construction path.
        var key=new SphereKey(id,r,segments,rings);if(Cached(key) is {} cached)return cached;
        var profile = new ProfileRing[rings + 1]; float rm = Metres(r);
        for (int row = 0; row <= rings; row++)
        {
            float angle = MathF.PI * row / rings, sine = MathF.Sin(angle), cosine = MathF.Cos(angle);
            if (row == 0) { sine = 0; cosine = 1; }
            if (row == rings) { sine = 0; cosine = -1; }
            profile[row] = new(rm * sine, rm * cosine, sine, cosine, (float)row / rings);
        }
        var result=Lathe(id, PrimitiveKind.Sphere, new(r, 0, 0), segments, profile);Remember(key,result);return result;
    }
    /// <summary>Total tip-to-tip height. Y-up. Height/2 uses the existing fixed nearest-even division.</summary>
    public static PrimitiveAsset Capsule(string id, Fix64 radius, Fix64 height, int segments = 32, int capRings = 8)
    {
        long r = Positive(radius, nameof(radius)), halfHeight = Half(height, nameof(height));
        if (halfHeight < r) throw new AssetImportException("PRIMITIVE_CAPSULE_HEIGHT", nameof(height), "Height must be at least two radii after quantization.");
        long h = halfHeight - r; long rows = 2L * capRings + (h > 0 ? 2 : 1);
        ValidateTessellation(segments, capRings, rows, minimumRings: 1);
        float rm = Metres(r), hm = Metres(h), total = MathF.PI * rm + 2 * hm;
        var profile = new List<ProfileRing>();
        for (int row = 0; row <= capRings; row++)
        {
            float angle = MathF.PI * .5f * row / capRings, sine = row == 0 ? 0 : row == capRings ? 1 : MathF.Sin(angle);
            float cosine = row == 0 ? 1 : row == capRings ? 0 : MathF.Cos(angle);
            profile.Add(new(rm * sine, hm + rm * cosine, sine, cosine, rm * angle / total));
        }
        if (h > 0) profile.Add(new(rm, -hm, 1, 0, (rm * MathF.PI * .5f + 2 * hm) / total));
        for (int row = 1; row <= capRings; row++)
        {
            float angle = MathF.PI * .5f * row / capRings, radial = row == capRings ? 0 : MathF.Cos(angle);
            float ny = row == capRings ? -1 : -MathF.Sin(angle);
            profile.Add(new(rm * radial, -hm + rm * ny, radial, ny, (rm * (MathF.PI * .5f + angle) + 2 * hm) / total));
        }
        return Lathe(id, PrimitiveKind.Capsule, new(r, h, 0), segments, profile.ToArray());
    }
    private readonly record struct ProfileRing(float Radius, float Y, float NormalRadius, float NormalY, float V);
    private static void ValidateTessellation(int segments, int rings, long rows, int minimumRings = 2)
    {
        if (segments is < 3 or > 65535 || rings < minimumRings || rows is < 3 or > 65536
            || ((long)segments + 1) * rows > 65536 || (rows - 1) * segments * 6 > 196608)
            throw new AssetImportException("PRIMITIVE_TESSELLATION", "segments/rings", "Requires valid subdivisions within existing Mesh capacities.");
    }
    private static PrimitiveAsset Lathe(string id, PrimitiveKind kind, PrimitiveDimensions dimensions, int segments, ProfileRing[] profile)
    {
        var vertices = new ForwardVertex[(segments + 1) * profile.Length]; var indices = new List<uint>();
        for (int row = 0; row < profile.Length; row++) for (int column = 0; column <= segments; column++)
        {
            float angle = 2 * MathF.PI * column / segments;
            float cosine = column == segments || column == 0 ? 1 : MathF.Cos(angle), sine = column == segments || column == 0 ? 0 : MathF.Sin(angle);
            var ring = profile[row];
            vertices[row * (segments + 1) + column] = new(new(ring.Radius * cosine, ring.Y, ring.Radius * sine),
                new(ring.NormalRadius * cosine, ring.NormalY, ring.NormalRadius * sine), new((float)column / segments, ring.V));
        }
        for (int row = 0; row < profile.Length - 1; row++) for (int column = 0; column < segments; column++)
        {
            uint a = (uint)(row * (segments + 1) + column), b = a + (uint)segments + 1;
            if (row != 0) indices.AddRange([a, a + 1, b]);
            if (row != profile.Length - 2) indices.AddRange([a + 1, b + 1, b]);
        }
        return new(id, kind, dimensions, vertices, indices.ToArray());
    }
}
