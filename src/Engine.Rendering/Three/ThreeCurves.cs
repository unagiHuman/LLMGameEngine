using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

// Parametric curves (2D and 3D), curve paths and 2D shapes with holes. Points are evaluated from the
// curve equations written here; arc-length tables give the uniform-speed getPointAt / getTangentAt.
public static partial class THREE
{
    /// <summary>A curve over t in [0, 1]. Subclasses override getPoint; everything else derives from it.</summary>
    public abstract class Curve<T> where T : class
    {
        private double[]? lengths;
        public int arcLengthDivisions { get; set; } = 200;
        public bool needsUpdate { get; set; }
        public string type => GetType().Name;

        public abstract T getPoint(double t, T? optionalTarget = null);

        /// <summary>The point at the given fraction of arc length.</summary>
        public T getPointAt(double u, T? optionalTarget = null) => getPoint(getUtoTmapping(u), optionalTarget);

        public virtual T[] getPoints(int divisions = 5)
        {
            divisions = Math.Max(1, divisions);
            var points = new T[divisions + 1];
            for (int i = 0; i <= divisions; i++) points[i] = getPoint((double)i / divisions);
            return points;
        }

        public T[] getSpacedPoints(int divisions = 5)
        {
            divisions = Math.Max(1, divisions);
            var points = new T[divisions + 1];
            for (int i = 0; i <= divisions; i++) points[i] = getPointAt((double)i / divisions);
            return points;
        }

        public double getLength()
        {
            var table = getLengths();
            return table[^1];
        }

        /// <summary>Cumulative chord lengths over arcLengthDivisions equal steps of t.</summary>
        public double[] getLengths(int? divisions = null)
        {
            int count = Math.Max(1, divisions ?? arcLengthDivisions);
            if (lengths is not null && lengths.Length == count + 1 && !needsUpdate) return lengths;
            needsUpdate = false;
            var table = new double[count + 1];
            var previous = Raw(getPoint(0));
            for (int i = 1; i <= count; i++)
            {
                var current = Raw(getPoint((double)i / count));
                table[i] = table[i - 1] + N.Vector3.Distance(current, previous);
                previous = current;
            }
            if (!double.IsFinite(table[^1]))
                throw new RenderContractException("THREE_CURVE_NONFINITE", $"{type}: the curve produced a non-finite point.");
            return lengths = table;
        }

        public void updateArcLengths()
        {
            needsUpdate = true;
            getLengths();
        }

        /// <summary>Maps a fraction of arc length u (or an absolute distance) to the curve parameter t.</summary>
        public double getUtoTmapping(double u, double? distance = null)
        {
            var table = getLengths();
            int last = table.Length - 1;
            double target = distance ?? Math.Clamp(u, 0, 1) * table[last];
            if (table[last] <= 0) return Math.Clamp(u, 0, 1);
            int low = 0, high = last;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (table[middle] < target) low = middle + 1;
                else high = middle;
            }
            int index = Math.Max(0, low - 1);
            if (index >= last) return 1;
            double before = table[index], segment = table[index + 1] - before;
            double fraction = segment > 0 ? (target - before) / segment : 0;
            return Math.Clamp((index + fraction) / last, 0, 1);
        }

        /// <summary>The unit direction of travel at t (central difference of getPoint).</summary>
        public virtual T getTangent(double t, T? optionalTarget = null)
        {
            const double delta = 1e-4;
            double t1 = Math.Max(0, t - delta), t2 = Math.Min(1, t + delta);
            var d = Raw(getPoint(t2)) - Raw(getPoint(t1));
            float length = d.Length();
            return Make(length > 0 ? d / length : N.Vector3.Zero, optionalTarget);
        }

        public T getTangentAt(double u, T? optionalTarget = null) => getTangent(getUtoTmapping(u), optionalTarget);

        internal N.Vector3 PointRaw(double t) => Raw(getPoint(t));
        internal N.Vector3 TangentRaw(double t) => Raw(getTangent(t));

        internal static N.Vector3 Raw(T value) => value switch
        {
            Vector3 v => v.value,
            Vector2 v => new(v.value, 0),
            _ => throw new RenderContractException("THREE_CURVE_TYPE", "Curves produce Vector2 or Vector3 points."),
        };

        internal static T Make(N.Vector3 value, T? target)
        {
            if (typeof(T) == typeof(Vector3)) return (T)(object)((target as Vector3) ?? new Vector3()).set(value);
            if (typeof(T) == typeof(Vector2)) return (T)(object)((target as Vector2) ?? new Vector2()).set(value.X, value.Y);
            throw new RenderContractException("THREE_CURVE_TYPE", "Curves produce Vector2 or Vector3 points.");
        }

        /// <summary>Samples per piece used by CurvePath.getPoints for this curve kind.</summary>
        internal virtual int PathResolution(int divisions) => divisions;
    }

    /// <summary>A 3D curve; derive from it and override getPoint for a custom TubeGeometry path.</summary>
    public abstract class Curve : Curve<Vector3>
    {
        /// <summary>Tangent, normal and binormal per segment boundary, transported along the curve without sudden flips.</summary>
        public FrenetFrames computeFrenetFrames(int segments, bool closed = false) => FrenetFrames.Compute(this, segments, closed);
    }

    public sealed class FrenetFrames
    {
        public Vector3[] tangents { get; }
        public Vector3[] normals { get; }
        public Vector3[] binormals { get; }
        private FrenetFrames(N.Vector3[] t, N.Vector3[] n, N.Vector3[] b)
        {
            tangents = Array.ConvertAll(t, v => new Vector3().set(v));
            normals = Array.ConvertAll(n, v => new Vector3().set(v));
            binormals = Array.ConvertAll(b, v => new Vector3().set(v));
        }

        internal static FrenetFrames Compute(Curve<Vector3> curve, int segments, bool closed)
        {
            var (t, n, b) = ComputeRaw(curve, segments, closed);
            return new(t, n, b);
        }

        internal static (N.Vector3[] T, N.Vector3[] N, N.Vector3[] B) ComputeRaw(Curve<Vector3> curve, int segments, bool closed)
        {
            segments = Math.Max(1, segments);
            var tangents = new N.Vector3[segments + 1];
            var normals = new N.Vector3[segments + 1];
            var binormals = new N.Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                var tangent = curve.TangentRaw(curve.getUtoTmapping((double)i / segments));
                tangents[i] = tangent.LengthSquared() > 0 ? N.Vector3.Normalize(tangent) : (i > 0 ? tangents[i - 1] : N.Vector3.UnitZ);
            }
            // Start from the axis least aligned with the first tangent, then carry the normal along by the
            // smallest rotation between successive tangents (parallel transport).
            var t0 = tangents[0];
            var axis = MathF.Abs(t0.X) <= MathF.Abs(t0.Y) && MathF.Abs(t0.X) <= MathF.Abs(t0.Z) ? N.Vector3.UnitX
                : MathF.Abs(t0.Y) <= MathF.Abs(t0.Z) ? N.Vector3.UnitY : N.Vector3.UnitZ;
            var side = N.Vector3.Normalize(N.Vector3.Cross(t0, axis));
            normals[0] = N.Vector3.Normalize(N.Vector3.Cross(t0, side));
            binormals[0] = N.Vector3.Cross(t0, normals[0]);
            for (int i = 1; i <= segments; i++)
            {
                var normal = Transport(normals[i - 1], tangents[i - 1], tangents[i]);
                normals[i] = normal;
                binormals[i] = N.Vector3.Cross(tangents[i], normal);
            }
            if (closed)
            {
                // Spread the leftover twist between the last and first normal evenly over the segments.
                float cos = Math.Clamp(N.Vector3.Dot(normals[0], normals[segments]), -1, 1);
                float twist = MathF.Acos(cos) / segments;
                if (N.Vector3.Dot(tangents[0], N.Vector3.Cross(normals[0], normals[segments])) > 0) twist = -twist;
                for (int i = 1; i <= segments; i++)
                {
                    var rotation = N.Quaternion.CreateFromAxisAngle(tangents[i], twist * i);
                    normals[i] = N.Vector3.Normalize(N.Vector3.Transform(normals[i], rotation));
                    binormals[i] = N.Vector3.Cross(tangents[i], normals[i]);
                }
            }
            return (tangents, normals, binormals);
        }

        private static N.Vector3 Transport(N.Vector3 normal, N.Vector3 from, N.Vector3 to)
        {
            var axis = N.Vector3.Cross(from, to);
            float length = axis.Length();
            if (length > 1e-7f)
            {
                float angle = MathF.Atan2(length, Math.Clamp(N.Vector3.Dot(from, to), -1, 1));
                normal = N.Vector3.Transform(normal, N.Quaternion.CreateFromAxisAngle(axis / length, angle));
            }
            // Remove drift so the frame stays orthonormal.
            normal -= to * N.Vector3.Dot(normal, to);
            return normal.LengthSquared() > 0 ? N.Vector3.Normalize(normal) : normal;
        }
    }

    // ---- 2D curves -------------------------------------------------------------------------------------

    public sealed class LineCurve(Vector2? v1 = null, Vector2? v2 = null) : Curve<Vector2>
    {
        public Vector2 v1 { get; set; } = v1 ?? new Vector2();
        public Vector2 v2 { get; set; } = v2 ?? new Vector2();
        public override Vector2 getPoint(double t, Vector2? optionalTarget = null)
            => Make(new(N.Vector2.Lerp(v1.value, v2.value, (float)t), 0), optionalTarget);
        public override Vector2 getTangent(double t, Vector2? optionalTarget = null)
        {
            var d = v2.value - v1.value;
            return Make(new(d.LengthSquared() > 0 ? N.Vector2.Normalize(d) : d, 0), optionalTarget);
        }
        internal override int PathResolution(int divisions) => 1;
    }

    public sealed class QuadraticBezierCurve(Vector2? v0 = null, Vector2? v1 = null, Vector2? v2 = null) : Curve<Vector2>
    {
        public Vector2 v0 { get; set; } = v0 ?? new Vector2();
        public Vector2 v1 { get; set; } = v1 ?? new Vector2();
        public Vector2 v2 { get; set; } = v2 ?? new Vector2();
        public override Vector2 getPoint(double t, Vector2? optionalTarget = null)
            => Make(Bezier.Quadratic(new(v0.value, 0), new(v1.value, 0), new(v2.value, 0), (float)t), optionalTarget);
    }

    public sealed class CubicBezierCurve(Vector2? v0 = null, Vector2? v1 = null, Vector2? v2 = null, Vector2? v3 = null) : Curve<Vector2>
    {
        public Vector2 v0 { get; set; } = v0 ?? new Vector2();
        public Vector2 v1 { get; set; } = v1 ?? new Vector2();
        public Vector2 v2 { get; set; } = v2 ?? new Vector2();
        public Vector2 v3 { get; set; } = v3 ?? new Vector2();
        public override Vector2 getPoint(double t, Vector2? optionalTarget = null)
            => Make(Bezier.Cubic(new(v0.value, 0), new(v1.value, 0), new(v2.value, 0), new(v3.value, 0), (float)t), optionalTarget);
    }

    /// <summary>An elliptical arc around (aX, aY); angles in radians, optionally clockwise and rotated.</summary>
    public class EllipseCurve(double aX = 0, double aY = 0, double xRadius = 1, double yRadius = 1, double aStartAngle = 0,
        double aEndAngle = Math.PI * 2, bool aClockwise = false, double aRotation = 0) : Curve<Vector2>
    {
        public double aX { get; set; } = aX;
        public double aY { get; set; } = aY;
        public double xRadius { get; set; } = xRadius;
        public double yRadius { get; set; } = yRadius;
        public double aStartAngle { get; set; } = aStartAngle;
        public double aEndAngle { get; set; } = aEndAngle;
        public bool aClockwise { get; set; } = aClockwise;
        public double aRotation { get; set; } = aRotation;

        public override Vector2 getPoint(double t, Vector2? optionalTarget = null)
        {
            const double tau = Math.PI * 2;
            // Sweep from start to end in the requested direction; equal angles mean a full turn counter-clockwise
            // and no sweep clockwise.
            double sweep = aEndAngle - aStartAngle;
            while (sweep < 0) sweep += tau;
            while (sweep > tau) sweep -= tau;
            bool same = sweep < 1e-12;
            if (same) sweep = aClockwise ? 0 : tau;
            if (aClockwise && !same) sweep = sweep == tau ? -tau : sweep - tau;
            double angle = aStartAngle + t * sweep;
            double x = xRadius * Math.Cos(angle), y = yRadius * Math.Sin(angle);
            if (aRotation != 0)
            {
                double c = Math.Cos(aRotation), s = Math.Sin(aRotation);
                (x, y) = (x * c - y * s, x * s + y * c);
            }
            return Make(new((float)(aX + x), (float)(aY + y), 0), optionalTarget);
        }

        internal override int PathResolution(int divisions) => divisions * 2;
    }

    public sealed class ArcCurve(double aX = 0, double aY = 0, double aRadius = 1, double aStartAngle = 0, double aEndAngle = Math.PI * 2,
        bool aClockwise = false) : EllipseCurve(aX, aY, aRadius, aRadius, aStartAngle, aEndAngle, aClockwise);

    /// <summary>A uniform Catmull-Rom spline through 2D points.</summary>
    public sealed class SplineCurve(IReadOnlyList<Vector2>? points = null) : Curve<Vector2>
    {
        public List<Vector2> points { get; set; } = points?.ToList() ?? [];
        public override Vector2 getPoint(double t, Vector2? optionalTarget = null)
        {
            if (points.Count == 0) return Make(N.Vector3.Zero, optionalTarget);
            double p = (points.Count - 1) * Math.Clamp(t, 0, 1);
            int i = Math.Min((int)Math.Floor(p), Math.Max(0, points.Count - 2));
            float w = (float)(p - i);
            N.Vector3 At(int k) => new(points[Math.Clamp(k, 0, points.Count - 1)].value, 0);
            return Make(CatmullRom.Uniform(At(i - 1), At(i), At(i + 1), At(i + 2), w, .5f), optionalTarget);
        }
        internal override int PathResolution(int divisions) => divisions * points.Count;
    }

    // ---- 3D curves -------------------------------------------------------------------------------------

    public sealed class LineCurve3(Vector3? v1 = null, Vector3? v2 = null) : Curve
    {
        public Vector3 v1 { get; set; } = v1 ?? new Vector3();
        public Vector3 v2 { get; set; } = v2 ?? new Vector3();
        public override Vector3 getPoint(double t, Vector3? optionalTarget = null)
            => Make(N.Vector3.Lerp(v1.value, v2.value, (float)t), optionalTarget);
        public override Vector3 getTangent(double t, Vector3? optionalTarget = null)
        {
            var d = v2.value - v1.value;
            return Make(d.LengthSquared() > 0 ? N.Vector3.Normalize(d) : d, optionalTarget);
        }
        internal override int PathResolution(int divisions) => 1;
    }

    public sealed class QuadraticBezierCurve3(Vector3? v0 = null, Vector3? v1 = null, Vector3? v2 = null) : Curve
    {
        public Vector3 v0 { get; set; } = v0 ?? new Vector3();
        public Vector3 v1 { get; set; } = v1 ?? new Vector3();
        public Vector3 v2 { get; set; } = v2 ?? new Vector3();
        public override Vector3 getPoint(double t, Vector3? optionalTarget = null)
            => Make(Bezier.Quadratic(v0.value, v1.value, v2.value, (float)t), optionalTarget);
    }

    public sealed class CubicBezierCurve3(Vector3? v0 = null, Vector3? v1 = null, Vector3? v2 = null, Vector3? v3 = null) : Curve
    {
        public Vector3 v0 { get; set; } = v0 ?? new Vector3();
        public Vector3 v1 { get; set; } = v1 ?? new Vector3();
        public Vector3 v2 { get; set; } = v2 ?? new Vector3();
        public Vector3 v3 { get; set; } = v3 ?? new Vector3();
        public override Vector3 getPoint(double t, Vector3? optionalTarget = null)
            => Make(Bezier.Cubic(v0.value, v1.value, v2.value, v3.value, (float)t), optionalTarget);
    }

    /// <summary>
    /// A Catmull-Rom spline through the points. curveType "centripetal" (default) and "chordal" space the knots by
    /// the square root of / the distance between points; "catmullrom" uses uniform knots with the given tension.
    /// </summary>
    public sealed class CatmullRomCurve3(IReadOnlyList<Vector3>? points = null, bool closed = false, string curveType = "centripetal",
        double tension = .5) : Curve
    {
        public List<Vector3> points { get; set; } = points?.ToList() ?? [];
        public bool closed { get; set; } = closed;
        public string curveType { get; set; } = curveType;
        public double tension { get; set; } = tension;

        public override Vector3 getPoint(double t, Vector3? optionalTarget = null)
        {
            int count = points.Count;
            if (count == 0) return Make(N.Vector3.Zero, optionalTarget);
            if (count == 1) return Make(points[0].value, optionalTarget);
            int spans = closed ? count : count - 1;
            double p = spans * Math.Clamp(t, 0, 1);
            int i = (int)Math.Floor(p);
            float w = (float)(p - i);
            if (i >= spans) { i = spans - 1; w = 1; }
            N.Vector3 p1 = points[i % count].value, p2 = points[(i + 1) % count].value;
            // Open ends get a mirrored phantom point so the end tangent points along the first/last span.
            N.Vector3 p0 = closed || i > 0 ? points[(i - 1 + count) % count].value : 2 * p1 - p2;
            N.Vector3 p3 = closed || i + 2 < count ? points[(i + 2) % count].value : 2 * p2 - p1;
            var result = curveType switch
            {
                "catmullrom" => CatmullRom.Uniform(p0, p1, p2, p3, w, (float)tension),
                "chordal" => CatmullRom.NonUniform(p0, p1, p2, p3, w, .5f),
                "centripetal" => CatmullRom.NonUniform(p0, p1, p2, p3, w, .25f),
                _ => throw new RenderContractException("THREE_CURVE_TYPE",
                    $"CatmullRomCurve3.curveType '{curveType}' is not one of centripetal, chordal or catmullrom."),
            };
            return Make(result, optionalTarget);
        }
    }

    private static class Bezier
    {
        internal static N.Vector3 Quadratic(N.Vector3 a, N.Vector3 b, N.Vector3 c, float t)
        {
            float u = 1 - t;
            return u * u * a + 2 * u * t * b + t * t * c;
        }

        internal static N.Vector3 Cubic(N.Vector3 a, N.Vector3 b, N.Vector3 c, N.Vector3 d, float t)
        {
            float u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }
    }

    private static class CatmullRom
    {
        /// <summary>Cubic Hermite between p1 and p2 with end tangents m1, m2 (per unit parameter).</summary>
        private static N.Vector3 Hermite(N.Vector3 p1, N.Vector3 p2, N.Vector3 m1, N.Vector3 m2, float w)
        {
            float w2 = w * w, w3 = w2 * w;
            return (2 * w3 - 3 * w2 + 1) * p1 + (w3 - 2 * w2 + w) * m1 + (-2 * w3 + 3 * w2) * p2 + (w3 - w2) * m2;
        }

        internal static N.Vector3 Uniform(N.Vector3 p0, N.Vector3 p1, N.Vector3 p2, N.Vector3 p3, float w, float tension)
            => Hermite(p1, p2, tension * (p2 - p0), tension * (p3 - p1), w);

        /// <summary>
        /// Knot intervals d_i = |p_{i+1} − p_i|^(2·power); tangents are the derivatives of the Barry–Goldman pyramid at
        /// the span ends, rescaled from the knot interval to the unit parameter.
        /// </summary>
        internal static N.Vector3 NonUniform(N.Vector3 p0, N.Vector3 p1, N.Vector3 p2, N.Vector3 p3, float w, float power)
        {
            float d0 = MathF.Pow(N.Vector3.DistanceSquared(p0, p1), power);
            float d1 = MathF.Pow(N.Vector3.DistanceSquared(p1, p2), power);
            float d2 = MathF.Pow(N.Vector3.DistanceSquared(p2, p3), power);
            if (d1 < 1e-4f) d1 = 1;
            if (d0 < 1e-4f) d0 = d1;
            if (d2 < 1e-4f) d2 = d1;
            var m1 = ((p1 - p0) / d0 - (p2 - p0) / (d0 + d1) + (p2 - p1) / d1) * d1;
            var m2 = ((p2 - p1) / d1 - (p3 - p1) / (d1 + d2) + (p3 - p2) / d2) * d1;
            return Hermite(p1, p2, m1, m2, w);
        }
    }

    // ---- Paths and shapes ------------------------------------------------------------------------------

    /// <summary>A sequence of connected curves evaluated as one curve by arc length.</summary>
    public class CurvePath<T> : Curve<T> where T : class
    {
        public List<Curve<T>> curves { get; } = [];
        public bool autoClose { get; set; }
        private double[]? cache;

        public void add(Curve<T> curve)
        {
            ArgumentNullException.ThrowIfNull(curve);
            curves.Add(curve);
            cache = null;
            needsUpdate = true;
        }

        public void closePath()
        {
            if (curves.Count == 0) return;
            var start = Raw(curves[0].getPoint(0));
            var end = Raw(curves[^1].getPoint(1));
            if (start == end) return;
            if (typeof(T) == typeof(Vector2))
                add((Curve<T>)(object)new LineCurve(new Vector2(end.X, end.Y), new Vector2(start.X, start.Y)));
            else
                add((Curve<T>)(object)new LineCurve3(new Vector3().set(end), new Vector3().set(start)));
        }

        public double[] getCurveLengths()
        {
            if (cache is not null && cache.Length == curves.Count && !needsUpdate) return cache;
            var sums = new double[curves.Count];
            double total = 0;
            for (int i = 0; i < curves.Count; i++) sums[i] = total += curves[i].getLength();
            return cache = sums;
        }

        public override T getPoint(double t, T? optionalTarget = null)
        {
            if (curves.Count == 0) return Make(N.Vector3.Zero, optionalTarget);
            var sums = getCurveLengths();
            double distance = Math.Clamp(t, 0, 1) * sums[^1];
            for (int i = 0; i < sums.Length; i++)
            {
                if (sums[i] < distance && i < sums.Length - 1) continue;
                double before = i == 0 ? 0 : sums[i - 1], length = sums[i] - before;
                double u = length > 0 ? (distance - before) / length : 0;
                return curves[i].getPointAt(u, optionalTarget);
            }
            return curves[^1].getPoint(1, optionalTarget);
        }

        /// <summary>Samples each curve at its own resolution, dropping repeated joints; closes when autoClose.</summary>
        public override T[] getPoints(int divisions = 12)
        {
            var points = new List<N.Vector3>();
            foreach (var curve in curves)
            {
                int resolution = Math.Max(1, curve.PathResolution(divisions));
                for (int i = 0; i <= resolution; i++)
                {
                    var p = Raw(curve.getPoint((double)i / resolution));
                    if (points.Count > 0 && points[^1] == p) continue;
                    points.Add(p);
                }
            }
            if (autoClose && points.Count > 1 && points[^1] != points[0]) points.Add(points[0]);
            return points.Select(p => Make(p, null)).ToArray();
        }
    }

    /// <summary>A 2D drawing path; the pen starts at the origin.</summary>
    public class Path : CurvePath<Vector2>
    {
        public Vector2 currentPoint { get; } = new();

        public Path(IReadOnlyList<Vector2>? points = null)
        {
            if (points is not null) setFromPoints(points);
        }

        public Path setFromPoints(IReadOnlyList<Vector2> points)
        {
            ArgumentNullException.ThrowIfNull(points);
            if (points.Count == 0) return this;
            moveTo(points[0].x, points[0].y);
            for (int i = 1; i < points.Count; i++) lineTo(points[i].x, points[i].y);
            return this;
        }

        public Path moveTo(double x, double y)
        {
            currentPoint.set(x, y);
            return this;
        }

        public Path lineTo(double x, double y)
        {
            add(new LineCurve(new Vector2(currentPoint.x, currentPoint.y), new Vector2(x, y)));
            currentPoint.set(x, y);
            return this;
        }

        public Path quadraticCurveTo(double aCPx, double aCPy, double aX, double aY)
        {
            add(new QuadraticBezierCurve(new Vector2(currentPoint.x, currentPoint.y), new Vector2(aCPx, aCPy), new Vector2(aX, aY)));
            currentPoint.set(aX, aY);
            return this;
        }

        public Path bezierCurveTo(double aCP1x, double aCP1y, double aCP2x, double aCP2y, double aX, double aY)
        {
            add(new CubicBezierCurve(new Vector2(currentPoint.x, currentPoint.y), new Vector2(aCP1x, aCP1y),
                new Vector2(aCP2x, aCP2y), new Vector2(aX, aY)));
            currentPoint.set(aX, aY);
            return this;
        }

        public Path splineThru(IReadOnlyList<Vector2> pts)
        {
            var all = new List<Vector2> { new(currentPoint.x, currentPoint.y) };
            all.AddRange(pts);
            add(new SplineCurve(all));
            if (pts.Count > 0) currentPoint.set(pts[^1].x, pts[^1].y);
            return this;
        }

        /// <summary>A circular arc centered relative to the current point.</summary>
        public Path arc(double aX, double aY, double aRadius, double aStartAngle, double aEndAngle, bool aClockwise = false)
            => absarc(aX + currentPoint.x, aY + currentPoint.y, aRadius, aStartAngle, aEndAngle, aClockwise);

        public Path absarc(double aX, double aY, double aRadius, double aStartAngle, double aEndAngle, bool aClockwise = false)
            => absellipse(aX, aY, aRadius, aRadius, aStartAngle, aEndAngle, aClockwise);

        public Path ellipse(double aX, double aY, double xRadius, double yRadius, double aStartAngle, double aEndAngle,
            bool aClockwise = false, double aRotation = 0)
            => absellipse(aX + currentPoint.x, aY + currentPoint.y, xRadius, yRadius, aStartAngle, aEndAngle, aClockwise, aRotation);

        /// <summary>An elliptical arc; a straight segment joins the pen to the arc start when they differ.</summary>
        public Path absellipse(double aX, double aY, double xRadius, double yRadius, double aStartAngle, double aEndAngle,
            bool aClockwise = false, double aRotation = 0)
        {
            var curve = new EllipseCurve(aX, aY, xRadius, yRadius, aStartAngle, aEndAngle, aClockwise, aRotation);
            if (curves.Count > 0)
            {
                var first = curve.getPoint(0);
                if (first.x != currentPoint.x || first.y != currentPoint.y) lineTo(first.x, first.y);
            }
            add(curve);
            var last = curve.getPoint(1);
            currentPoint.set(last.x, last.y);
            return this;
        }
    }

    /// <summary>A closed 2D outline with optional holes, for ShapeGeometry and ExtrudeGeometry.</summary>
    public class Shape : Path
    {
        public List<Path> holes { get; } = [];
        public string uuid { get; } = Guid.NewGuid().ToString();

        public Shape(IReadOnlyList<Vector2>? points = null) : base(points) { }

        public Vector2[][] getPointsHoles(int divisions) => holes.Select(h => h.getPoints(divisions)).ToArray();

        public ShapePoints extractPoints(int divisions) => new(getPoints(divisions), getPointsHoles(divisions));
    }

    public sealed record ShapePoints(Vector2[] shape, Vector2[][] holes);

    /// <summary>Polygon helpers: signed area, orientation and triangulation with holes.</summary>
    public static class ShapeUtils
    {
        /// <summary>Signed area; positive for counter-clockwise points (y up).</summary>
        public static double area(IReadOnlyList<Vector2> contour) => Triangulator.Area(contour.Select(v => v.value).ToList());

        public static bool isClockWise(IReadOnlyList<Vector2> pts) => area(pts) < 0;

        /// <summary>
        /// Triangles as index triples into the contour followed by each hole (in order), after dropping a repeated
        /// closing point.
        /// </summary>
        public static int[][] triangulateShape(IReadOnlyList<Vector2> contour, IReadOnlyList<IReadOnlyList<Vector2>> holes)
        {
            var outer = Triangulator.Open(contour.Select(v => v.value).ToList());
            var inner = holes.Select(h => Triangulator.Open(h.Select(v => v.value).ToList())).ToList();
            var triangles = Triangulator.Triangulate(outer, inner);
            var result = new int[triangles.Count / 3][];
            for (int i = 0; i < result.Length; i++) result[i] = [triangles[3 * i], triangles[3 * i + 1], triangles[3 * i + 2]];
            return result;
        }
    }
}
