using System.Numerics;

namespace Engine.Rendering;

/// <summary>Per-call limits for output rows, candidate evaluations, and input triangles.</summary>
public readonly record struct SurfaceScatterBudget(int MaxInstances, int MaxAttempts, int MaxSurfaceTriangles);

/// <summary>Bounds of the object being placed, with its base centered on the local Y axis.</summary>
public readonly record struct SurfaceScatterObject(float MinimumY, float Height, float FootprintRadius);

/// <summary>Count or DensityPerSquareMetre is required. All world distances are in metres.</summary>
public sealed record SurfaceScatterOptions(uint Seed, SurfaceScatterBudget Budget, SurfaceScatterObject Object)
{
    public int? Count { get; init; }
    public double? DensityPerSquareMetre { get; init; }
    public float MinimumDistance { get; init; }
    public float MinimumScale { get; init; } = 1;
    public float MaximumScale { get; init; } = 1;
    public float NormalAlignment { get; init; } = 1;
    public float MaximumTiltRadians { get; init; }
    public float MaximumSpinRadians { get; init; } = MathF.Tau;
    public float MinimumEmbed { get; init; }
    public float MaximumEmbed { get; init; }
    /// <summary>Return true to accept the unshifted surface sample. Use a deterministic mask.</summary>
    public Func<Vector3, Vector3, bool>? Mask { get; init; }
}

/// <summary>Unshifted contact position and the scaled radius of an approximate ground footprint.</summary>
public readonly record struct SurfaceScatterFootprint(Vector3 Position, float Radius);

/// <summary>One footprint per world transform, in acceptance order.</summary>
public sealed class SurfaceScatterResult
{
    /// <summary>A mask or spacing can leave fewer rows than requested after exhausting the attempt budget.</summary>
    public int RequestedCount { get; }
    public int Attempts { get; }
    public ReadOnlyMemory<Matrix4x4> Transforms { get; }
    public ReadOnlyMemory<SurfaceScatterFootprint> Footprints { get; }

    internal SurfaceScatterResult(int requested, int attempts, Matrix4x4[] transforms, SurfaceScatterFootprint[] footprints, int count)
    {
        RequestedCount = requested;
        Attempts = attempts;
        Transforms = transforms.AsMemory(0, count);
        Footprints = footprints.AsMemory(0, count);
    }
}

/// <summary>Seeded, area-weighted placement on static triangles for rendering.</summary>
public static class SurfaceScatter
{
    /// <summary>Sample the same triangles and diagonal as the level-zero terrain mesh.</summary>
    public static SurfaceScatterResult Scatter(TerrainHeightfield terrain, SurfaceScatterOptions options)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        int triangleCount = 2 * (terrain.Width - 1) * (terrain.Depth - 1);
        Validate(options, triangleCount);
        var surface = new Surface(triangleCount);
        Vector3 Knot(int x, int z) => new(
            (terrain.OriginXmm + x * terrain.SpacingMm) * .001f,
            terrain.Knot(x, z) * .001f,
            (terrain.OriginZmm + z * terrain.SpacingMm) * .001f);
        for (int z = 0; z < terrain.Depth - 1; z++)
        for (int x = 0; x < terrain.Width - 1; x++)
        {
            var a = Knot(x, z);
            var b = Knot(x + 1, z);
            var c = Knot(x, z + 1);
            var d = Knot(x + 1, z + 1);
            surface.Add(a, c, b);
            surface.Add(b, c, d);
        }
        return Scatter(surface, options);
    }

    /// <summary>Use mesh positions as world coordinates and geometric normals from the index winding.</summary>
    public static SurfaceScatterResult Scatter(ForwardMesh mesh, SurfaceScatterOptions options)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Vertices is null || mesh.Indices is null || mesh.Indices.Length % 3 != 0)
            throw new RenderContractException("SURFACE_SCATTER_MESH", "Supply vertices and complete triangle index triples.");
        int triangleCount = mesh.Indices.Length / 3;
        Validate(options, triangleCount);
        var surface = new Surface(triangleCount);
        for (int i = 0; i < mesh.Indices.Length; i += 3)
            surface.Add(Position(i), Position(i + 1), Position(i + 2));
        return Scatter(surface, options);

        Vector3 Position(int index)
        {
            uint vertex = mesh.Indices[index];
            if (vertex >= mesh.Vertices.Length || !RenderMath.Finite(mesh.Vertices[vertex].Position))
                throw new RenderContractException("SURFACE_SCATTER_MESH", $"Index slot {index} must reference a finite vertex position.");
            return mesh.Vertices[vertex].Position;
        }
    }

    private static void Validate(SurfaceScatterOptions options, int triangleCount)
    {
        ArgumentNullException.ThrowIfNull(options);
        var budget = options.Budget;
        if (budget.MaxInstances <= 0 || budget.MaxAttempts <= 0 || budget.MaxSurfaceTriangles <= 0)
            throw new RenderContractException("SURFACE_SCATTER_BUDGET", "Declare positive MaxInstances, MaxAttempts and MaxSurfaceTriangles.");
        if ((options.Count is null) == (options.DensityPerSquareMetre is null) || options.Count < 0 ||
            options.DensityPerSquareMetre is { } density && (!double.IsFinite(density) || density < 0))
            throw new RenderContractException("SURFACE_SCATTER_OPTIONS", "Specify either a nonnegative Count or a finite nonnegative DensityPerSquareMetre.");
        if (triangleCount > budget.MaxSurfaceTriangles)
            throw OverBudget(triangleCount, budget.MaxSurfaceTriangles, nameof(budget.MaxSurfaceTriangles));
        if (options.Count is { } count) CheckCount(count, budget);
        var item = options.Object;
        if (!float.IsFinite(item.MinimumY) || !float.IsFinite(item.Height) || item.Height <= 0 ||
            !float.IsFinite(item.FootprintRadius) || item.FootprintRadius <= 0)
            throw new RenderContractException("SURFACE_SCATTER_OPTIONS", "Object needs a finite MinimumY and positive finite Height and FootprintRadius.");
        if (!float.IsFinite(options.MinimumDistance) || options.MinimumDistance < 0 ||
            !float.IsFinite(options.MinimumScale) || !float.IsFinite(options.MaximumScale) ||
            options.MinimumScale <= 0 || options.MaximumScale < options.MinimumScale ||
            !InRange(options.NormalAlignment, 1) || !InRange(options.MaximumTiltRadians, MathF.PI) ||
            !InRange(options.MaximumSpinRadians, MathF.Tau) || !InRange(options.MinimumEmbed, 1) ||
            !InRange(options.MaximumEmbed, 1) || options.MinimumEmbed > options.MaximumEmbed)
            throw new RenderContractException("SURFACE_SCATTER_OPTIONS",
                "Use nonnegative distance, ordered positive scales, alignment and ordered embed fractions in [0,1], tilt in [0,pi] and spin in [0,2pi].");

        static bool InRange(float value, float maximum) => value >= 0 && value <= maximum;
    }

    private static void CheckCount(double count, SurfaceScatterBudget budget)
    {
        if (count > budget.MaxInstances)
            throw OverBudget(count, budget.MaxInstances, nameof(budget.MaxInstances));
        if (count > budget.MaxAttempts)
            throw OverBudget(count, budget.MaxAttempts, nameof(budget.MaxAttempts));
    }

    private static RenderContractException OverBudget(double requested, int limit, string name) =>
        new("SURFACE_SCATTER_BUDGET", FormattableString.Invariant($"Requested {requested} exceeds {name}={limit}."));

    private static SurfaceScatterResult Scatter(Surface surface, SurfaceScatterOptions options)
    {
        if (surface.Area == 0)
            throw new RenderContractException("SURFACE_SCATTER_AREA", "The surface must contain a triangle with nonzero area.");
        double target = options.Count ?? Math.Floor(surface.Area * options.DensityPerSquareMetre!.Value);
        CheckCount(target, options.Budget);
        int requested = (int)target;
        var transforms = new Matrix4x4[requested];
        var footprints = new SurfaceScatterFootprint[requested];
        var spacing = options.MinimumDistance > 0 ? new SpacingGrid(footprints, options.MinimumDistance) : null;
        var random = new ScatterRandom(options.Seed);
        int count = 0, attempts = 0;
        while (count < requested && attempts < options.Budget.MaxAttempts)
        {
            attempts++;
            var triangle = surface.Select(random.Next());
            double r = Math.Sqrt(random.Next());
            double v = r * random.Next();
            var point = triangle.At(1 - r, r - v, v);
            if (options.Mask is { } mask && !mask(point, triangle.Normal)) continue;
            if (spacing is not null && !spacing.TryAdd(point, count)) continue;
            float scale = Between(options.MinimumScale, options.MaximumScale, random.Next());
            float embed = Between(options.MinimumEmbed, options.MaximumEmbed, random.Next());
            var rotation = Rotation(triangle.Normal, options, ref random);
            var item = options.Object;
            var position = point - Vector3.Transform(Vector3.UnitY, rotation) * (item.MinimumY * scale)
                - triangle.Normal * (item.Height * scale * embed);
            var world = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation);
            world.Translation = position;
            float radius = item.FootprintRadius * scale;
            if (!float.IsFinite(radius) || radius <= 0 || RenderInstanceDiagnostics.TransformReason(world) is not null)
                throw new RenderContractException("SURFACE_SCATTER_TRANSFORM", "Object bounds and scales must produce finite, invertible transforms and positive finite footprint radii.");
            transforms[count] = world;
            footprints[count++] = new(point, radius);
        }
        return new(requested, attempts, transforms, footprints, count);
    }

    private static float Between(float minimum, float maximum, double unit) =>
        (float)(minimum + ((double)maximum - minimum) * unit);

    private static Quaternion Rotation(Vector3 normal, SurfaceScatterOptions options, ref ScatterRandom random)
    {
        var axis = Vector3.Cross(Vector3.UnitY, normal);
        float sine = axis.Length();
        var alignment = Quaternion.CreateFromAxisAngle(sine > 0 ? axis / sine : Vector3.UnitX,
            MathF.Atan2(sine, normal.Y) * options.NormalAlignment);
        float azimuth = (float)(random.Next() * Math.Tau);
        var tiltAxis = new Vector3(MathF.Cos(azimuth), 0, MathF.Sin(azimuth));
        var tilt = Quaternion.CreateFromAxisAngle(tiltAxis, (float)(random.Next() * options.MaximumTiltRadians));
        var spin = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(random.Next() * options.MaximumSpinRadians));
        return Quaternion.Normalize(alignment * tilt * spin);
    }

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal, double CumulativeArea)
    {
        public Vector3 At(double a, double b, double c) => new(
            (float)(a * A.X + b * B.X + c * C.X),
            (float)(a * A.Y + b * B.Y + c * C.Y),
            (float)(a * A.Z + b * B.Z + c * C.Z));
    }

    private sealed class Surface(int capacity)
    {
        private readonly Triangle[] triangles = new Triangle[capacity];
        private int count;
        public double Area { get; private set; }

        public void Add(Vector3 a, Vector3 b, Vector3 c)
        {
            double ux = (double)b.X - a.X, uy = (double)b.Y - a.Y, uz = (double)b.Z - a.Z;
            double vx = (double)c.X - a.X, vy = (double)c.Y - a.Y, vz = (double)c.Z - a.Z;
            double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
            double length = Math.Sqrt(x * x + y * y + z * z);
            double area = Area + .5 * length;
            if (area == Area) return;
            Area = area;
            triangles[count++] = new(a, b, c, new((float)(x / length), (float)(y / length), (float)(z / length)), area);
        }

        public Triangle Select(double unit)
        {
            double target = unit * Area;
            int lo = 0, hi = count - 1;
            while (lo < hi)
            {
                int middle = lo + (hi - lo) / 2;
                if (target < triangles[middle].CumulativeArea) hi = middle;
                else lo = middle + 1;
            }
            return triangles[lo];
        }
    }

    private sealed class SpacingGrid(SurfaceScatterFootprint[] footprints, float distance)
    {
        private readonly Dictionary<(long X, long Y, long Z), int> heads = new(footprints.Length);
        private readonly int[] previous = new int[footprints.Length];
        private readonly double distanceSquared = (double)distance * distance;

        public bool TryAdd(Vector3 point, int index)
        {
            var cell = (X: Cell(point.X), Y: Cell(point.Y), Z: Cell(point.Z));
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (!heads.TryGetValue((cell.X + x, cell.Y + y, cell.Z + z), out int cursor)) continue;
                for (; cursor >= 0; cursor = previous[cursor])
                {
                    var other = footprints[cursor].Position;
                    double dx = (double)point.X - other.X, dy = (double)point.Y - other.Y, dz = (double)point.Z - other.Z;
                    if (dx * dx + dy * dy + dz * dz < distanceSquared) return false;
                }
            }
            previous[index] = heads.TryGetValue(cell, out int head) ? head : -1;
            heads[cell] = index;
            return true;
        }

        private long Cell(float position)
        {
            double cell = Math.Floor(position / (double)distance);
            if (Math.Abs(cell) >= (1L << 62))
                throw new RenderContractException("SURFACE_SCATTER_DISTANCE", "Use a larger MinimumDistance or place the input surface closer to the world origin.");
            return (long)cell;
        }
    }

    // SplitMix64 with a 53-bit unit interval. The sequence does not depend on System.Random.
    private struct ScatterRandom(uint seed)
    {
        private ulong state = seed;

        public double Next()
        {
            unchecked
            {
                ulong value = state += 0x9e3779b97f4a7c15UL;
                value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
                value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
                return ((value ^ (value >> 31)) >> 11) * (1.0 / (1UL << 53));
            }
        }
    }
}
