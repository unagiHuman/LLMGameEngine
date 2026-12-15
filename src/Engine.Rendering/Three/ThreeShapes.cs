using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

// Parametric primitives with the Three.js constructor parameters. Positions, normals, uv and triangle
// winding (counter-clockwise seen from outside) follow from the surface equations written here.
public static partial class THREE
{
    /// <summary>Collects vertices and triangles, then assigns position/normal/uv and the index.</summary>
    private sealed class ShapeBuilder
    {
        internal readonly List<float> Position = [], Normal = [], Uv = [];
        internal readonly List<int> Index = [];
        internal int Count => Position.Count / 3;

        internal int Add(N.Vector3 p, N.Vector3 n, float u, float v)
        {
            Position.Add(p.X); Position.Add(p.Y); Position.Add(p.Z);
            Normal.Add(n.X); Normal.Add(n.Y); Normal.Add(n.Z);
            Uv.Add(u); Uv.Add(v);
            return Count - 1;
        }

        internal void Triangle(int a, int b, int c) { Index.Add(a); Index.Add(b); Index.Add(c); }

        internal void Apply(BufferGeometry geometry)
        {
            RenderDeclarationBudget.Check(checked((long)Count * 32 + (long)Index.Count * 4), InputLimit);
            geometry.setAttribute("position", new Float32BufferAttribute(Position.ToArray(), 3));
            geometry.setAttribute("normal", new Float32BufferAttribute(Normal.ToArray(), 3));
            geometry.setAttribute("uv", new Float32BufferAttribute(Uv.ToArray(), 2));
            geometry.setIndex(Index.ToArray());
        }
    }

    private static int Segments(double value, int minimum) => Math.Max(minimum, FloorToInt(value));

    /// <summary>A (possibly truncated) cone around +Y centered on the origin, with optional end caps.</summary>
    public class CylinderGeometry : BufferGeometry
    {
        public CylinderGeometry(double radiusTop = 1, double radiusBottom = 1, double height = 1, double radialSegments = 32,
            double heightSegments = 1, bool openEnded = false, double thetaStart = 0, double thetaLength = Math.PI * 2)
        {
            int radial = Segments(radialSegments, 3), rows = Segments(heightSegments, 1);
            float top = ToFloat(radiusTop), bottom = ToFloat(radiusBottom), h = ToFloat(height);
            float start = ToFloat(thetaStart), length = ToFloat(thetaLength), half = h / 2;
            var b = new ShapeBuilder();
            // Side: rows from the top (v = 1) down; the normal leans by the radius change per unit height.
            float slope = h == 0 ? 0 : (bottom - top) / h;
            var grid = new int[rows + 1, radial + 1];
            for (int y = 0; y <= rows; y++)
            {
                float t = (float)y / rows, radius = top + t * (bottom - top);
                for (int x = 0; x <= radial; x++)
                {
                    float u = (float)x / radial;
                    var (sin, cos) = MathF.SinCos(start + u * length);
                    grid[y, x] = b.Add(new(radius * sin, half - t * h, radius * cos),
                        N.Vector3.Normalize(new(sin, slope, cos)), u, 1 - t);
                }
            }
            for (int x = 0; x < radial; x++)
            for (int y = 0; y < rows; y++)
            {
                int a = grid[y, x], below = grid[y + 1, x], next = grid[y + 1, x + 1], right = grid[y, x + 1];
                // A zero-radius end collapses one triangle of the quad; keep only the non-degenerate one.
                if (top > 0 || y != 0) b.Triangle(a, below, right);
                if (bottom > 0 || y != rows - 1) b.Triangle(below, next, right);
            }
            if (!openEnded)
            {
                if (top > 0) Cap(b, radial, start, length, top, half, 1);
                if (bottom > 0) Cap(b, radial, start, length, bottom, -half, -1);
            }
            b.Apply(this);
        }

        private static void Cap(ShapeBuilder b, int radial, float start, float length, float radius, float y, float sign)
        {
            var normal = new N.Vector3(0, sign, 0);
            int centers = b.Count;
            for (int x = 0; x < radial; x++) b.Add(new(0, y, 0), normal, .5f, .5f);
            int ring = b.Count;
            for (int x = 0; x <= radial; x++)
            {
                var (sin, cos) = MathF.SinCos(start + (float)x / radial * length);
                b.Add(new(radius * sin, y, radius * cos), normal, cos * .5f + .5f, sin * .5f * sign + .5f);
            }
            for (int x = 0; x < radial; x++)
            {
                if (sign > 0) b.Triangle(ring + x, ring + x + 1, centers + x);
                else b.Triangle(ring + x + 1, ring + x, centers + x);
            }
        }
    }

    /// <summary>A cone with its apex at +height/2 and base at −height/2.</summary>
    public sealed class ConeGeometry(double radius = 1, double height = 1, double radialSegments = 32, double heightSegments = 1,
        bool openEnded = false, double thetaStart = 0, double thetaLength = Math.PI * 2)
        : CylinderGeometry(0, radius, height, radialSegments, heightSegments, openEnded, thetaStart, thetaLength);

    /// <summary>A flat disc (or sector) in the XY plane facing +Z.</summary>
    public sealed class CircleGeometry : BufferGeometry
    {
        public CircleGeometry(double radius = 1, double segments = 32, double thetaStart = 0, double thetaLength = Math.PI * 2)
        {
            int count = Segments(segments, 3);
            float r = ToFloat(radius), start = ToFloat(thetaStart), length = ToFloat(thetaLength);
            var b = new ShapeBuilder();
            b.Add(N.Vector3.Zero, N.Vector3.UnitZ, .5f, .5f);
            for (int s = 0; s <= count; s++)
            {
                var (sin, cos) = MathF.SinCos(start + (float)s / count * length);
                b.Add(new(r * cos, r * sin, 0), N.Vector3.UnitZ, (cos + 1) / 2, (sin + 1) / 2);
            }
            for (int i = 1; i <= count; i++) b.Triangle(i, i + 1, 0);
            b.Apply(this);
        }
    }

    /// <summary>A flat annulus (or sector) in the XY plane facing +Z; uv maps the outer square.</summary>
    public sealed class RingGeometry : BufferGeometry
    {
        public RingGeometry(double innerRadius = .5, double outerRadius = 1, double thetaSegments = 32, double phiSegments = 1,
            double thetaStart = 0, double thetaLength = Math.PI * 2)
        {
            int around = Segments(thetaSegments, 3), across = Segments(phiSegments, 1);
            float inner = ToFloat(innerRadius), outer = ToFloat(outerRadius), start = ToFloat(thetaStart), length = ToFloat(thetaLength);
            var b = new ShapeBuilder();
            for (int j = 0; j <= across; j++)
            {
                float radius = inner + j * (outer - inner) / across;
                for (int i = 0; i <= around; i++)
                {
                    var (sin, cos) = MathF.SinCos(start + (float)i / around * length);
                    b.Add(new(radius * cos, radius * sin, 0), N.Vector3.UnitZ, (radius * cos / outer + 1) / 2, (radius * sin / outer + 1) / 2);
                }
            }
            for (int j = 0; j < across; j++)
            for (int i = 0; i < around; i++)
            {
                int a = j * (around + 1) + i, next = a + around + 1;
                b.Triangle(a, next, a + 1);
                b.Triangle(next, next + 1, a + 1);
            }
            b.Apply(this);
        }
    }

    /// <summary>A ring tube in the XY plane: radius to the tube center, tube radius, sweep arc.</summary>
    public sealed class TorusGeometry : BufferGeometry
    {
        public TorusGeometry(double radius = 1, double tube = .4, double radialSegments = 12, double tubularSegments = 48, double arc = Math.PI * 2)
        {
            int around = Segments(radialSegments, 2), along = Segments(tubularSegments, 3);
            float r = ToFloat(radius), t = ToFloat(tube), sweep = ToFloat(arc);
            var b = new ShapeBuilder();
            for (int j = 0; j <= around; j++)
            for (int i = 0; i <= along; i++)
            {
                var (sinU, cosU) = MathF.SinCos((float)i / along * sweep);
                var (sinV, cosV) = MathF.SinCos((float)j / around * MathF.Tau);
                var center = new N.Vector3(r * cosU, r * sinU, 0);
                var p = new N.Vector3((r + t * cosV) * cosU, (r + t * cosV) * sinU, t * sinV);
                var n = p - center;
                b.Add(p, n.LengthSquared() == 0 ? N.Vector3.UnitZ : N.Vector3.Normalize(n), (float)i / along, (float)j / around);
            }
            for (int j = 1; j <= around; j++)
            for (int i = 1; i <= along; i++)
            {
                int a = (along + 1) * j + i - 1, c0 = (along + 1) * (j - 1) + i - 1, c1 = (along + 1) * (j - 1) + i, d = (along + 1) * j + i;
                b.Triangle(a, c0, d);
                b.Triangle(c0, c1, d);
            }
            b.Apply(this);
        }
    }

    /// <summary>A tube swept along the (p, q) torus knot; p turns around the axis, q through the hole.</summary>
    public sealed class TorusKnotGeometry : BufferGeometry
    {
        public TorusKnotGeometry(double radius = 1, double tube = .4, double tubularSegments = 64, double radialSegments = 8, double p = 2, double q = 3)
        {
            int along = Segments(tubularSegments, 3), around = Segments(radialSegments, 3);
            float r = ToFloat(radius), t = ToFloat(tube), pp = ToFloat(p), qq = ToFloat(q);
            N.Vector3 Knot(float u)
            {
                var (su, cu) = MathF.SinCos(u);
                float w = qq / pp * u, cw = MathF.Cos(w);
                return new(r * (2 + cw) * .5f * cu, r * (2 + cw) * .5f * su, r * MathF.Sin(w) * .5f);
            }
            var b = new ShapeBuilder();
            for (int i = 0; i <= along; i++)
            {
                float u = (float)i / along * pp * MathF.Tau;
                var p1 = Knot(u);
                var p2 = Knot(u + .01f);
                // Frame from the tangent and the sum of neighbouring points (points away from the knot center).
                var tangent = p2 - p1;
                var binormal = N.Vector3.Normalize(N.Vector3.Cross(tangent, p2 + p1));
                var normal = N.Vector3.Normalize(N.Vector3.Cross(binormal, tangent));
                for (int j = 0; j <= around; j++)
                {
                    var (sinV, cosV) = MathF.SinCos((float)j / around * MathF.Tau);
                    var vertex = p1 + normal * (-t * cosV) + binormal * (t * sinV);
                    var n = vertex - p1;
                    b.Add(vertex, n.LengthSquared() == 0 ? normal : N.Vector3.Normalize(n), (float)i / along, (float)j / around);
                }
            }
            for (int i = 1; i <= along; i++)
            for (int j = 1; j <= around; j++)
            {
                int a = (around + 1) * (i - 1) + j - 1, c0 = (around + 1) * i + j - 1, c1 = (around + 1) * i + j, d = (around + 1) * (i - 1) + j;
                b.Triangle(a, c0, d);
                b.Triangle(c0, c1, d);
            }
            b.Apply(this);
        }
    }

    /// <summary>A cylinder of the given middle height closed by two hemispheres, around +Y. uv.v follows profile arc length.</summary>
    public sealed class CapsuleGeometry : BufferGeometry
    {
        public CapsuleGeometry(double radius = 1, double height = 1, double capSegments = 4, double radialSegments = 8, double heightSegments = 1)
        {
            int cap = Segments(capSegments, 1), radial = Segments(radialSegments, 3), rows = Segments(heightSegments, 1);
            float r = ToFloat(radius), half = ToFloat(height) / 2;
            // Profile from the top pole down: (distance from axis, y, profile normal in the r-y plane).
            var profile = new List<(float R, float Y, N.Vector2 Normal)>();
            for (int i = 0; i <= cap; i++)
            {
                var (sin, cos) = MathF.SinCos((float)i / cap * MathF.PI / 2);
                profile.Add((r * sin, half + r * cos, new(sin, cos)));
            }
            for (int i = 1; i < rows; i++) profile.Add((r, half - 2 * half * i / rows, new(1, 0)));
            for (int i = 0; i <= cap; i++)
            {
                var (sin, cos) = MathF.SinCos((float)i / cap * MathF.PI / 2);
                profile.Add((r * cos, -half - r * sin, new(cos, -sin)));
            }
            var arc = new float[profile.Count];
            for (int i = 1; i < profile.Count; i++)
                arc[i] = arc[i - 1] + N.Vector2.Distance(new(profile[i].R, profile[i].Y), new(profile[i - 1].R, profile[i - 1].Y));
            float total = arc[^1] == 0 ? 1 : arc[^1];
            var b = new ShapeBuilder();
            for (int y = 0; y < profile.Count; y++)
            {
                var (pr, py, pn) = profile[y];
                for (int x = 0; x <= radial; x++)
                {
                    float u = (float)x / radial;
                    var (sin, cos) = MathF.SinCos(u * MathF.Tau);
                    b.Add(new(pr * sin, py, pr * cos), N.Vector3.Normalize(new(pn.X * sin, pn.Y, pn.X * cos)), u, 1 - arc[y] / total);
                }
            }
            for (int y = 0; y < profile.Count - 1; y++)
            for (int x = 0; x < radial; x++)
            {
                int a = y * (radial + 1) + x, below = a + radial + 1;
                if (profile[y].R > 0) b.Triangle(a, below, a + 1);
                if (profile[y + 1].R > 0) b.Triangle(below, below + 1, a + 1);
            }
            b.Apply(this);
        }
    }

    /// <summary>
    /// Triangular faces (flattened xyz vertex list and index triples) projected onto a sphere of the given radius.
    /// Each face edge is split into detail + 1 parts. detail 0 gives flat normals, otherwise smooth sphere normals.
    /// </summary>
    public class PolyhedronGeometry : BufferGeometry
    {
        public PolyhedronGeometry(IReadOnlyList<double> vertices, IReadOnlyList<int> indices, double radius = 1, double detail = 0)
        {
            ArgumentNullException.ThrowIfNull(vertices);
            ArgumentNullException.ThrowIfNull(indices);
            if (vertices.Count % 3 != 0 || indices.Count % 3 != 0 || indices.Any(i => i < 0 || i * 3 >= vertices.Count))
                throw new RenderContractException("THREE_POLYHEDRON", "PolyhedronGeometry requires xyz vertex triples and index triples into them.");
            float r = ToFloat(radius);
            int divisions = checked(Math.Max(0, FloorToInt(detail)) + 1);
            long count = checked(indices.Count / 3 * 3L * divisions * divisions);
            RenderDeclarationBudget.Check(checked(count * 32), InputLimit);
            var position = new float[checked((int)(count * 3))];
            var uv = new float[checked((int)(count * 2))];
            int row = 0;
            N.Vector3 Corner(int i) => new(ToFloat(vertices[i * 3]), ToFloat(vertices[i * 3 + 1]), ToFloat(vertices[i * 3 + 2]));
            for (int f = 0; f < indices.Count; f += 3)
            {
                var x = Corner(indices[f]); var y = Corner(indices[f + 1]); var z = Corner(indices[f + 2]);
                N.Vector3 Vertex(int i, int j) => N.Vector3.Normalize((x * (divisions - i - j) + y * i + z * j) / divisions);
                for (int i = 0; i < divisions; i++)
                for (int j = 0; j < divisions - i; j++)
                {
                    Add(Vertex(i, j)); Add(Vertex(i + 1, j)); Add(Vertex(i, j + 1));
                    if (i + j + 1 < divisions) { Add(Vertex(i + 1, j)); Add(Vertex(i + 1, j + 1)); Add(Vertex(i, j + 1)); }
                }
            }
            setAttribute("position", new Float32BufferAttribute(position, 3));
            setAttribute("uv", new Float32BufferAttribute(uv, 2));
            if (divisions > 1) setAttribute("normal", new Float32BufferAttribute(position.Select(c => r == 0 ? 0 : c / r).ToArray(), 3));
            else computeVertexNormals();

            void Add(N.Vector3 direction)
            {
                var p = direction * r;
                (position[row * 3], position[row * 3 + 1], position[row * 3 + 2]) = (p.X, p.Y, p.Z);
                uv[row * 2] = MathF.Atan2(direction.Z, -direction.X) / MathF.Tau + .5f;
                uv[row * 2 + 1] = MathF.Asin(Math.Clamp(direction.Y, -1, 1)) / MathF.PI + .5f;
                row++;
            }
        }

        // Orient each triangle counter-clockwise seen from outside a convex solid centered at the origin.
        private protected static int[] Outward(N.Vector3[] points, IEnumerable<(int A, int B, int C)> faces)
        {
            var result = new List<int>();
            foreach (var (a, bb, c) in faces)
            {
                bool outward = N.Vector3.Dot(N.Vector3.Cross(points[bb] - points[a], points[c] - points[a]), points[a] + points[bb] + points[c]) > 0;
                result.AddRange(outward ? [a, bb, c] : [a, c, bb]);
            }
            return [.. result];
        }

        private protected static double[] Flatten(N.Vector3[] points) => points.SelectMany(p => new double[] { p.X, p.Y, p.Z }).ToArray();
    }

    public sealed class TetrahedronGeometry(double radius = 1, double detail = 0)
        : PolyhedronGeometry(Flatten(Points), Faces, radius, detail)
    {
        private static readonly N.Vector3[] Points = [new(1, 1, 1), new(-1, -1, 1), new(-1, 1, -1), new(1, -1, -1)];
        private static readonly int[] Faces = Outward(Points, [(0, 1, 2), (0, 1, 3), (0, 2, 3), (1, 2, 3)]);
    }

    public sealed class OctahedronGeometry(double radius = 1, double detail = 0)
        : PolyhedronGeometry(Flatten(Points), Faces, radius, detail)
    {
        private static readonly N.Vector3[] Points = [N.Vector3.UnitX, -N.Vector3.UnitX, N.Vector3.UnitY, -N.Vector3.UnitY, N.Vector3.UnitZ, -N.Vector3.UnitZ];
        private static readonly int[] Faces = Outward(Points,
            from x in new[] { 0, 1 } from y in new[] { 2, 3 } from z in new[] { 4, 5 } select (x, y, z));
    }

    /// <summary>Twelve regular pentagons, each split into three triangles from one corner.</summary>
    public sealed class DodecahedronGeometry(double radius = 1, double detail = 0)
        : PolyhedronGeometry(Flatten(Points), Faces, radius, detail)
    {
        private static readonly N.Vector3[] Points = CreatePoints();
        private static readonly int[] Faces = CreateFaces();

        private static N.Vector3[] CreatePoints()
        {
            float phi = (1 + MathF.Sqrt(5)) / 2, inv = 1 / phi;
            var points = new List<N.Vector3>();
            foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -1f, 1f })
            {
                foreach (float c in new[] { -1f, 1f }) points.Add(new(a, b, c));
                points.Add(new(0, a * inv, b * phi));
                points.Add(new(a * inv, b * phi, 0));
                points.Add(new(a * phi, 0, b * inv));
            }
            return [.. points];
        }

        private static int[] CreateFaces()
        {
            // Pentagon centers point along the dual icosahedron vertices (0, ±φ, ±1), (±φ, ±1, 0), (±1, 0, ±φ).
            float phi = (1 + MathF.Sqrt(5)) / 2;
            var centers = new List<N.Vector3>();
            foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -phi, phi })
            {
                centers.Add(new(0, b, a)); centers.Add(new(b, a, 0)); centers.Add(new(a, 0, b));
            }
            var faces = new List<(int, int, int)>();
            foreach (var center in centers)
            {
                var n = N.Vector3.Normalize(center);
                float best = Points.Max(p => N.Vector3.Dot(p, n));
                var ring = Enumerable.Range(0, Points.Length).Where(i => N.Vector3.Dot(Points[i], n) > best - 1e-3f).ToArray();
                var u = N.Vector3.Normalize(Points[ring[0]] - n * N.Vector3.Dot(Points[ring[0]], n));
                var v = N.Vector3.Cross(n, u);
                ring = ring.OrderBy(i => MathF.Atan2(N.Vector3.Dot(Points[i], v), N.Vector3.Dot(Points[i], u))).ToArray();
                for (int k = 1; k + 1 < ring.Length; k++) faces.Add((ring[0], ring[k], ring[k + 1]));
            }
            return Outward(Points, faces);
        }
    }
}

public static partial class THREE
{
    public partial class BufferGeometry
    {
        /// <summary>The local-space box of the position attribute; null until computeBoundingBox().</summary>
        public Box3? boundingBox { get; private set; }

        public void computeBoundingBox()
        {
            var box = boundingBox ?? new Box3();
            box.min.set(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            box.max.set(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            if (getAttribute("position") is { count: > 0 } positions)
            {
                var lower = positions.XYZ(0);
                var upper = lower;
                for (int i = 1; i < positions.count; i++)
                {
                    lower = N.Vector3.Min(lower, positions.XYZ(i));
                    upper = N.Vector3.Max(upper, positions.XYZ(i));
                }
                if (!RenderMath.Finite(lower) || !RenderMath.Finite(upper))
                    throw new RenderContractException("THREE_GEOMETRY_POSITION", "computeBoundingBox requires finite positions.");
                box.min.set(lower);
                box.max.set(upper);
            }
            boundingBox = box;
        }
    }

    public sealed partial class InstancedMesh
    {
        private Box3? instanceBox;
        private Sphere? instanceSphere;
        /// <summary>Bounds of the active instances (count) in the mesh's local space; null until computed.</summary>
        public Box3? boundingBox => instanceBox;
        public Sphere? boundingSphere => instanceSphere;

        public void computeBoundingBox()
        {
            var box = new Box3();
            if (geometry.getAttribute("position") is { count: > 0 } positions)
            {
                var lower = new N.Vector3(float.PositiveInfinity);
                var upper = new N.Vector3(float.NegativeInfinity);
                foreach (var row in LocalRows[..count])
                    for (int i = 0; i < positions.count; i++)
                    {
                        var p = N.Vector3.Transform(positions.XYZ(i), row);
                        (lower, upper) = (N.Vector3.Min(lower, p), N.Vector3.Max(upper, p));
                    }
                if (count != 0) { box.min.set(lower); box.max.set(upper); }
            }
            instanceBox = box;
        }

        public void computeBoundingSphere()
        {
            computeBoundingBox();
            var box = instanceBox!;
            if (box.isEmpty()) { instanceSphere = new(new(), -1); return; }
            var center = (box.min.value + box.max.value) * .5f;
            double radius = 0;
            if (geometry.getAttribute("position") is { } positions)
                foreach (var row in LocalRows[..count])
                    for (int i = 0; i < positions.count; i++)
                        radius = Math.Max(radius, N.Vector3.DistanceSquared(N.Vector3.Transform(positions.XYZ(i), row), center));
            instanceSphere = new(new(center.X, center.Y, center.Z), Math.Sqrt(radius));
        }
    }
}
