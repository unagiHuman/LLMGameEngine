using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

// Geometry built from curves and shapes: flat shapes, extrusions with rounded bevels, surfaces of revolution
// and tubes. Normals come from the surfaces themselves: caps are flat, side walls are smoothed along the
// outline except at sharp corners, so lit extrusions show crisp edges and round curves.
public static partial class THREE
{
    /// <summary>Flat triangulated shapes in the XY plane facing +Z; uv equals the shape coordinates.</summary>
    public sealed class ShapeGeometry : BufferGeometry
    {
        public ShapeGeometry(Shape shape, double curveSegments = 12) : this([shape], curveSegments) { }

        public ShapeGeometry(IReadOnlyList<Shape> shapes, double curveSegments = 12)
        {
            ArgumentNullException.ThrowIfNull(shapes);
            int divisions = Segments(curveSegments, 1);
            var b = new ShapeBuilder();
            var groups = new List<GeometryGroup>();
            for (int s = 0; s < shapes.Count; s++)
            {
                var outline = ShapeOutline.From(shapes[s], divisions);
                int start = b.Index.Count, first = b.Count;
                foreach (var p in outline.All) b.Add(new(p, 0), N.Vector3.UnitZ, p.X, p.Y);
                foreach (int i in outline.Triangles) b.Index.Add(first + i);
                groups.Add(new(start, b.Index.Count - start, s));
            }
            b.Apply(this);
            this.groups = groups.AsReadOnly();
        }
    }

    /// <summary>ExtrudeGeometry options with the Three.js names and defaults.</summary>
    public class ExtrudeGeometryOptions
    {
        public double curveSegments { get; set; } = 12;
        public double steps { get; set; } = 1;
        public double depth { get; set; } = 1;
        public bool bevelEnabled { get; set; } = true;
        public double bevelThickness { get; set; } = .2;
        /// <summary>How far the bevel grows the outline; defaults to bevelThickness − 0.1.</summary>
        public double? bevelSize { get; set; }
        public double bevelOffset { get; set; }
        public double bevelSegments { get; set; } = 3;
        /// <summary>A 3D curve to sweep the shape along instead of +Z; the bevel is then off.</summary>
        public Curve<Vector3>? extrudePath { get; set; }
    }

    /// <summary>
    /// Shapes swept along +Z from 0 to depth (or along extrudePath), closed by flat caps. With a bevel the caps sit
    /// bevelThickness beyond each end and the walls bulge out by bevelSize on a quarter-circle profile.
    /// Group 0 holds the caps and group 1 the side walls of each shape.
    /// </summary>
    public class ExtrudeGeometry : BufferGeometry
    {
        public ExtrudeGeometry(Shape shape, ExtrudeGeometryOptions? options = null) : this([shape], options) { }

        public ExtrudeGeometry(IReadOnlyList<Shape> shapes, ExtrudeGeometryOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(shapes);
            options ??= new ExtrudeGeometryOptions();
            var b = new ShapeBuilder();
            var groups = new List<GeometryGroup>();
            var sweep = Sweep.Create(options);
            foreach (var shape in shapes)
            {
                ArgumentNullException.ThrowIfNull(shape);
                var outline = ShapeOutline.From(shape, Segments(options.curveSegments, 1), sweep.Bevel);
                int start = b.Index.Count;
                Caps(b, outline, sweep);
                groups.Add(new(start, b.Index.Count - start, 0));
                start = b.Index.Count;
                foreach (var contour in outline.Contours) Walls(b, contour, sweep);
                groups.Add(new(start, b.Index.Count - start, 1));
            }
            b.Apply(this);
            this.groups = groups.AsReadOnly();
        }

        private static void Caps(ShapeBuilder b, ShapeOutline outline, Sweep sweep)
        {
            var points = outline.All;
            var miters = outline.AllMiters;
            foreach (var (layer, back) in new[] { (0, false), (sweep.Layers - 1, true) })
            {
                int first = b.Count;
                var normal = sweep.Axis(layer) * (back ? 1 : -1);
                float offset = sweep.Offset(layer);
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i] + miters[i] * offset;
                    b.Add(sweep.Map(p, layer), normal, p.X, p.Y);
                }
                var t = outline.Triangles;
                for (int i = 0; i < t.Count; i += 3)
                {
                    if (back) b.Triangle(first + t[i], first + t[i + 1], first + t[i + 2]);
                    else b.Triangle(first + t[i], first + t[i + 2], first + t[i + 1]);
                }
            }
        }

        private static void Walls(ShapeBuilder b, Contour contour, Sweep sweep)
        {
            int n = contour.Points.Count, layers = sweep.Layers;
            if (n < 2) return;
            // Normal keys: a sharp corner has separate keys for the wall before and after it.
            var keyIn = new int[n];
            var keyOut = new int[n];
            int keys = 0;
            for (int i = 0; i < n; i++)
            {
                keyIn[i] = keys++;
                keyOut[i] = contour.Sharp[i] ? keys++ : keyIn[i];
            }
            var position = new N.Vector3[n, layers];
            for (int i = 0; i < n; i++)
            for (int l = 0; l < layers; l++)
                position[i, l] = sweep.Map(contour.Points[i] + contour.Miters[i] * sweep.Offset(l), l);
            var normals = new N.Vector3[keys, layers];
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                for (int l = 0; l + 1 < layers; l++)
                {
                    N.Vector3 a = position[i, l], c = position[j, l], d = position[j, l + 1], e = position[i, l + 1];
                    var face = N.Vector3.Cross(c - a, d - a) + N.Vector3.Cross(d - a, e - a);
                    normals[keyOut[i], l] += face;
                    normals[keyOut[i], l + 1] += face;
                    normals[keyIn[j], l] += face;
                    normals[keyIn[j], l + 1] += face;
                }
            }
            N.Vector3 Normal(int key, int vertex, int l)
            {
                var v = normals[key, l];
                if (v.LengthSquared() > 1e-20f) return N.Vector3.Normalize(v);
                var fallback = sweep.Direction(contour.Miters[vertex], l);
                return fallback.LengthSquared() > 0 ? N.Vector3.Normalize(fallback) : N.Vector3.UnitX;
            }
            // Each edge gets its own pair of vertex columns so uv.u (distance along the outline) never wraps.
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float u0 = contour.Distance[i], u1 = contour.Distance[i] + N.Vector2.Distance(contour.Points[i], contour.Points[j]);
                int columnA = b.Count;
                for (int l = 0; l < layers; l++) b.Add(position[i, l], Normal(keyOut[i], i, l), u0, sweep.V(l));
                int columnB = b.Count;
                for (int l = 0; l < layers; l++) b.Add(position[j, l], Normal(keyIn[j], j, l), u1, sweep.V(l));
                for (int l = 0; l + 1 < layers; l++)
                {
                    b.Triangle(columnA + l, columnB + l, columnB + l + 1);
                    b.Triangle(columnA + l, columnB + l + 1, columnA + l + 1);
                }
            }
        }

        /// <summary>The layers of the sweep: where each outline copy sits and how far it is pushed outward.</summary>
        private sealed class Sweep
        {
            private readonly float[] z, offset;
            private readonly N.Vector3[]? point, tangent, normal, binormal;
            internal int Layers => z.Length;
            internal float Bevel => offset.Length == 0 ? 0 : offset.Max(MathF.Abs);

            private Sweep(float[] z, float[] offset, N.Vector3[]? point = null, N.Vector3[]? tangent = null,
                N.Vector3[]? normal = null, N.Vector3[]? binormal = null)
            {
                this.z = z;
                this.offset = offset;
                this.point = point;
                this.tangent = tangent;
                this.normal = normal;
                this.binormal = binormal;
            }

            internal static Sweep Create(ExtrudeGeometryOptions o)
            {
                int steps = Segments(o.steps, 1);
                if (o.extrudePath is { } path)
                {
                    var (t, n, bn) = FrenetFrames.ComputeRaw(path, steps, false);
                    var p = new N.Vector3[steps + 1];
                    var along = new float[steps + 1];
                    for (int s = 0; s <= steps; s++)
                    {
                        p[s] = path.PointRaw(path.getUtoTmapping((double)s / steps));
                        along[s] = s == 0 ? 0 : along[s - 1] + N.Vector3.Distance(p[s], p[s - 1]);
                    }
                    if (p.Any(v => !RenderMath.Finite(v)))
                        throw new RenderContractException("THREE_CURVE_NONFINITE", "ExtrudeGeometry: extrudePath produced a non-finite point.");
                    return new(along, new float[steps + 1], p, t, n, bn);
                }
                float depth = ToFloat(o.depth);
                if (!float.IsFinite(depth))
                    throw new RenderContractException("THREE_GEOMETRY_POSITION", "ExtrudeGeometry: depth must be finite.");
                var zs = new List<float>();
                var offsets = new List<float>();
                if (o.bevelEnabled)
                {
                    int segments = Segments(o.bevelSegments, 1);
                    float thickness = ToFloat(o.bevelThickness), size = ToFloat(o.bevelSize ?? o.bevelThickness - .1), shift = ToFloat(o.bevelOffset);
                    // Front bevel: from the cap (pushed out by bevelOffset) to the full wall (bevelSize + bevelOffset)
                    // on a quarter ellipse, so the bevel meets the cap and the wall without a crease.
                    for (int k = 0; k < segments; k++)
                    {
                        float a = (float)k / segments * MathF.PI / 2;
                        zs.Add(-thickness * MathF.Cos(a));
                        offsets.Add(size * MathF.Sin(a) + shift);
                    }
                    for (int s = 0; s <= steps; s++)
                    {
                        zs.Add(depth * s / steps);
                        offsets.Add(size + shift);
                    }
                    for (int k = segments - 1; k >= 0; k--)
                    {
                        float a = (float)k / segments * MathF.PI / 2;
                        zs.Add(depth + thickness * MathF.Cos(a));
                        offsets.Add(size * MathF.Sin(a) + shift);
                    }
                }
                else
                {
                    for (int s = 0; s <= steps; s++)
                    {
                        zs.Add(depth * s / steps);
                        offsets.Add(0);
                    }
                }
                return new(zs.ToArray(), offsets.ToArray());
            }

            internal float Offset(int layer) => offset[layer];
            internal float V(int layer) => z[layer];

            internal N.Vector3 Map(N.Vector2 p, int layer) => point is null
                ? new(p, z[layer])
                : point[layer] + normal![layer] * p.X + binormal![layer] * p.Y;

            internal N.Vector3 Direction(N.Vector2 d, int layer) => point is null
                ? new(d, 0)
                : normal![layer] * d.X + binormal![layer] * d.Y;

            /// <summary>The sweep direction at a layer (+Z without a path).</summary>
            internal N.Vector3 Axis(int layer) => tangent is null ? N.Vector3.UnitZ : tangent[layer];
        }
    }

    /// <summary>One closed outline with the solid on its left: points, outward miter vectors, corners, distances.</summary>
    private sealed class Contour
    {
        internal readonly List<N.Vector2> Points;
        internal readonly N.Vector2[] Miters;
        internal readonly bool[] Sharp;
        internal readonly float[] Distance;
        private const float SharpCosine = .766f; // corners turning more than 40 degrees keep separate wall normals

        internal Contour(List<N.Vector2> points)
        {
            Points = points;
            int n = points.Count;
            Miters = new N.Vector2[n];
            Sharp = new bool[n];
            Distance = new float[n];
            for (int i = 0; i < n; i++)
            {
                var previous = points[(i - 1 + n) % n];
                var next = points[(i + 1) % n];
                var inDirection = Unit(points[i] - previous);
                var outDirection = Unit(next - points[i]);
                // Outward normals are on the right of travel; the miter shifts both adjacent edges by one unit.
                var n1 = new N.Vector2(inDirection.Y, -inDirection.X);
                var n2 = new N.Vector2(outDirection.Y, -outDirection.X);
                float denominator = 1 + N.Vector2.Dot(n1, n2);
                var miter = denominator > 1e-3f ? (n1 + n2) / denominator : n2;
                if (miter.Length() > 4) miter = N.Vector2.Normalize(miter) * 4;
                Miters[i] = miter;
                Sharp[i] = N.Vector2.Dot(inDirection, outDirection) < SharpCosine;
                if (i > 0) Distance[i] = Distance[i - 1] + N.Vector2.Distance(points[i - 1], points[i]);
            }
        }

        private static N.Vector2 Unit(N.Vector2 v) => v.LengthSquared() > 0 ? N.Vector2.Normalize(v) : v;
    }

    /// <summary>The sampled outline and holes of one shape with its cap triangulation.</summary>
    private sealed class ShapeOutline
    {
        internal readonly List<N.Vector2> All = [];
        internal readonly List<N.Vector2> AllMiters = [];
        internal readonly List<int> Triangles;
        internal readonly List<Contour> Contours = [];

        private ShapeOutline(List<N.Vector2> outer, List<List<N.Vector2>> holes)
        {
            foreach (var p in outer.Concat(holes.SelectMany(h => h)))
                if (!RenderMath.Finite(new N.Vector3(p, 0)))
                    throw new RenderContractException("THREE_GEOMETRY_POSITION", "Shape: every point must be finite.");
            All.AddRange(outer);
            foreach (var hole in holes) All.AddRange(hole);
            Triangles = Triangulator.Triangulate(outer, holes);
            // Walls: the outline counter-clockwise and holes clockwise, so the solid is always on the left.
            var miters = new Dictionary<int, N.Vector2>();
            int offset = 0;
            AddContour(outer, true);
            foreach (var hole in holes) AddContour(hole, false);
            for (int i = 0; i < All.Count; i++) AllMiters.Add(miters.GetValueOrDefault(i));

            void AddContour(List<N.Vector2> points, bool counterClockwise)
            {
                var order = new List<int>();
                for (int i = 0; i < points.Count; i++)
                    if (order.Count == 0 || points[order[^1]] != points[i]) order.Add(i);
                while (order.Count > 1 && points[order[^1]] == points[order[0]]) order.RemoveAt(order.Count - 1);
                if (order.Count >= 3)
                {
                    double area = Triangulator.Area(order.Select(i => points[i]).ToList());
                    if (area > 0 != counterClockwise && area != 0) order.Reverse();
                    var contour = new Contour(order.Select(i => points[i]).ToList());
                    Contours.Add(contour);
                    for (int k = 0; k < order.Count; k++) miters[offset + order[k]] = contour.Miters[k];
                    // Duplicate points share the miter of the point they repeat.
                    for (int i = 0; i < points.Count; i++)
                        if (!miters.ContainsKey(offset + i))
                        {
                            int same = order.FindIndex(k => points[k] == points[i]);
                            if (same >= 0) miters[offset + i] = contour.Miters[same];
                        }
                }
                offset += points.Count;
            }
        }

        internal static ShapeOutline From(Shape shape, int divisions, float bevel = 0)
        {
            ArgumentNullException.ThrowIfNull(shape);
            var extracted = shape.extractPoints(divisions);
            var outer = extracted.shape.Select(v => v.value).ToList();
            var holes = extracted.holes.Select(h => h.Select(v => v.value).ToList()).ToList();
            float extent = 0;
            foreach (var p in outer) extent = MathF.Max(extent, MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)));
            // Points closer than this are one point (for example where a full arc ends on its start after rounding).
            // With a bevel, edges much shorter than the bevel would fold over when pushed out, so they merge too.
            float tolerance = MathF.Max(MathF.Max(extent, 1e-30f) * 1e-5f, bevel * .25f);
            return new(Clean(outer, tolerance), holes.Select(h => Clean(h, tolerance)).ToList());
        }

        private static List<N.Vector2> Clean(List<N.Vector2> points, float tolerance)
        {
            var result = new List<N.Vector2>(points.Count);
            foreach (var p in points)
                if (result.Count == 0 || N.Vector2.Distance(result[^1], p) > tolerance) result.Add(p);
            while (result.Count > 1 && N.Vector2.Distance(result[^1], result[0]) <= tolerance) result.RemoveAt(result.Count - 1);
            return result;
        }
    }

    /// <summary>Points in the XY plane (x = radius, y = height) revolved around +Y.</summary>
    public sealed class LatheGeometry : BufferGeometry
    {
        public LatheGeometry(IReadOnlyList<Vector2>? points = null, double segments = 12, double phiStart = 0, double phiLength = Math.PI * 2)
        {
            var profile = points?.Select(p => p.value).ToArray()
                ?? [new(0, -.5f), new(.5f, 0), new(0, .5f)];
            if (profile.Length < 2)
                throw new RenderContractException("THREE_GEOMETRY_POSITION", "LatheGeometry needs at least two profile points.");
            if (profile.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y)))
                throw new RenderContractException("THREE_GEOMETRY_POSITION", "LatheGeometry: every profile point must be finite.");
            int around = Segments(segments, 1), count = profile.Length;
            float start = ToFloat(phiStart), length = Math.Clamp(ToFloat(phiLength), 0, MathF.Tau);
            // Profile normals: right of the travel direction in the (radius, height) plane, averaged at inner points.
            var profileNormal = new N.Vector2[count];
            for (int j = 0; j < count; j++)
            {
                var sum = N.Vector2.Zero;
                if (j > 0) sum += Right(profile[j] - profile[j - 1]);
                if (j + 1 < count) sum += Right(profile[j + 1] - profile[j]);
                profileNormal[j] = sum.LengthSquared() > 0 ? N.Vector2.Normalize(sum) : N.Vector2.UnitX;
            }
            var b = new ShapeBuilder();
            for (int i = 0; i <= around; i++)
            {
                float u = (float)i / around;
                var (sin, cos) = MathF.SinCos(start + u * length);
                for (int j = 0; j < count; j++)
                {
                    var p = profile[j];
                    var n = profileNormal[j];
                    b.Add(new(p.X * sin, p.Y, p.X * cos), N.Vector3.Normalize(new(n.X * sin, n.Y, n.X * cos)), u, (float)j / (count - 1));
                }
            }
            for (int i = 0; i < around; i++)
            for (int j = 0; j + 1 < count; j++)
            {
                int a = j + i * count, c = j + (i + 1) * count, d = j + 1 + (i + 1) * count, e = j + 1 + i * count;
                b.Triangle(a, c, e);
                b.Triangle(d, e, c);
            }
            b.Apply(this);
        }

        private static N.Vector2 Right(N.Vector2 d) => d.LengthSquared() > 0 ? N.Vector2.Normalize(new(d.Y, -d.X)) : N.Vector2.Zero;
    }

    /// <summary>A round tube of the given radius around a 3D curve, with frames carried along without twisting.</summary>
    public sealed class TubeGeometry : BufferGeometry
    {
        public Vector3[] tangents { get; }
        public Vector3[] normals { get; }
        public Vector3[] binormals { get; }

        public TubeGeometry(Curve<Vector3>? path = null, double tubularSegments = 64, double radius = 1, double radialSegments = 8, bool closed = false)
        {
            path ??= new QuadraticBezierCurve3(new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0));
            int along = Segments(tubularSegments, 1), around = Segments(radialSegments, 2);
            float r = ToFloat(radius);
            var (t, n, bn) = FrenetFrames.ComputeRaw(path, along, closed);
            tangents = Array.ConvertAll(t, v => new Vector3().set(v));
            normals = Array.ConvertAll(n, v => new Vector3().set(v));
            binormals = Array.ConvertAll(bn, v => new Vector3().set(v));
            var b = new ShapeBuilder();
            for (int i = 0; i <= along; i++)
            {
                int k = closed && i == along ? 0 : i;
                var center = path.PointRaw(path.getUtoTmapping((double)k / along));
                if (!RenderMath.Finite(center))
                    throw new RenderContractException("THREE_CURVE_NONFINITE", "TubeGeometry: the path produced a non-finite point.");
                for (int j = 0; j <= around; j++)
                {
                    var (sin, cos) = MathF.SinCos((float)j / around * MathF.Tau);
                    // Starting opposite the normal makes the triangles below face outward.
                    var direction = n[k] * -cos + bn[k] * sin;
                    b.Add(center + direction * r, direction, (float)i / along, (float)j / around);
                }
            }
            for (int i = 1; i <= along; i++)
            for (int j = 1; j <= around; j++)
            {
                int a = (around + 1) * (i - 1) + j - 1, c = (around + 1) * i + j - 1, d = (around + 1) * i + j, e = (around + 1) * (i - 1) + j;
                b.Triangle(a, c, e);
                b.Triangle(c, d, e);
            }
            b.Apply(this);
        }
    }

    public partial class BufferGeometry
    {
        public BufferGeometry translate(double x, double y, double z)
            => Transform(N.Matrix4x4.CreateTranslation(ToFloat(x), ToFloat(y), ToFloat(z)));

        public BufferGeometry scale(double x, double y, double z)
            => Transform(N.Matrix4x4.CreateScale(ToFloat(x), ToFloat(y), ToFloat(z)));

        public BufferGeometry rotateY(double radians) => Transform(N.Matrix4x4.CreateRotationY(ToFloat(radians)));
        public BufferGeometry rotateZ(double radians) => Transform(N.Matrix4x4.CreateRotationZ(ToFloat(radians)));

        /// <summary>Moves the geometry so its bounding box is centered on the origin.</summary>
        public BufferGeometry center()
        {
            computeBoundingBox();
            if (boundingBox is not { } box || getAttribute("position") is not { count: > 0 }) return this;
            return translate(-(box.min.x + box.max.x) / 2, -(box.min.y + box.max.y) / 2, -(box.min.z + box.max.z) / 2);
        }

        private BufferGeometry Transform(N.Matrix4x4 matrix)
        {
            if (getAttribute("position") is { } positions)
            {
                for (int i = 0; i < positions.count; i++)
                {
                    var v = N.Vector3.Transform(positions.XYZ(i), matrix);
                    positions.setXYZ(i, v.X, v.Y, v.Z);
                }
                positions.needsUpdate = true;
            }
            if (getAttribute("normal") is { } normalAttribute && N.Matrix4x4.Invert(matrix, out var inverse))
            {
                var normalMatrix = N.Matrix4x4.Transpose(inverse);
                for (int i = 0; i < normalAttribute.count; i++)
                {
                    var v = N.Vector3.TransformNormal(normalAttribute.XYZ(i), normalMatrix);
                    if (v.LengthSquared() > 0) v = N.Vector3.Normalize(v);
                    normalAttribute.setXYZ(i, v.X, v.Y, v.Z);
                }
                normalAttribute.needsUpdate = true;
            }
            if (boundingBox is not null) computeBoundingBox();
            if (boundingSphere is not null) computeBoundingSphere();
            return this;
        }
    }
}
