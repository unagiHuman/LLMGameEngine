using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

// Query geometry is independent of solver skin/depth limits. A box is the
// exact affine hull of its Q32 matrix columns; a curve uses its raw rotated
// axis segment plus the authored Euclidean radius.
internal static class RigidQueryGeometry
{
    private const long S = Fix64.Scale;
    internal readonly record struct Fraction(BigInteger N, BigInteger D) : IComparable<Fraction>
    {
        internal static Fraction Zero => new(0, 1);
        internal static Fraction One => new(1, 1);
        internal static Fraction Make(BigInteger n, BigInteger d)
        {
            if (d.IsZero) throw new RigidBodyException("QUERY_GEOMETRY");
            if (d.Sign < 0) { n = -n; d = -d; }
            var gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(n), d); return new(n / gcd, d / gcd);
        }
        internal static Fraction Of(long n) => new(n, 1);
        public int CompareTo(Fraction b) => (N * b.D).CompareTo(b.N * D);
        public static Fraction operator +(Fraction a, Fraction b) => Make(a.N * b.D + b.N * a.D, a.D * b.D);
        public static Fraction operator -(Fraction a, Fraction b) => Make(a.N * b.D - b.N * a.D, a.D * b.D);
        public static Fraction operator -(Fraction a) => new(-a.N, a.D);
        public static Fraction operator *(Fraction a, Fraction b) => Make(a.N * b.N, a.D * b.D);
        public static Fraction operator /(Fraction a, Fraction b) => Make(a.N * b.D, a.D * b.N);
        internal Fraction Clamp() => CompareTo(Zero) < 0 ? Zero : CompareTo(One) > 0 ? One : this;
    }
    internal readonly record struct Point(Fraction X, Fraction Y, Fraction Z)
    {
        internal static Point Of(PhysicsVector3 p) => new(Fraction.Of(p.XRaw), Fraction.Of(p.YRaw), Fraction.Of(p.ZRaw));
        internal static Point Zero => Of(default);
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point operator -(Point a) => new(-a.X, -a.Y, -a.Z);
        public static Point operator *(Point a, Fraction t) => new(a.X * t, a.Y * t, a.Z * t);
        internal PhysicsVector3 Rounded => new(RigidShapeGeometry.Round(X.N, X.D), RigidShapeGeometry.Round(Y.N, Y.D), RigidShapeGeometry.Round(Z.N, Z.D));
    }
    internal readonly record struct Primitive(uint ChildId, RigidGeometryKind Kind, PhysicsVector3 Dimensions, PhysicsVector3 Position, PhysicsQuaternion Orientation, RigidConvexHull? Hull = null);
    internal readonly record struct RayResult(Fraction Fraction, bool Inside, PhysicsVector3 Normal);
    internal static Fraction Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    internal static Point Cross(Point a, Point b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static bool IsZero(Point p) => p.X.N.IsZero && p.Y.N.IsZero && p.Z.N.IsZero;
    private static Fraction Square(Point p) => Dot(p, p);
    private static bool Less(Fraction a, Fraction b) => a.CompareTo(b) < 0;
    private static bool Leq(Fraction a, Fraction b) => a.CompareTo(b) <= 0;
    internal static PhysicsVector3 Unit(Point p)
    {
        var denominator = p.X.D * p.Y.D * p.Z.D;
        BigInteger x = p.X.N * (denominator / p.X.D), y = p.Y.N * (denominator / p.Y.D), z = p.Z.N * (denominator / p.Z.D);
        var maximum = BigInteger.Max(BigInteger.Abs(x), BigInteger.Max(BigInteger.Abs(y), BigInteger.Abs(z)));
        if (maximum.IsZero) return default;
        var scaled = new PhysicsVector3(RigidShapeGeometry.Round(x * S, maximum), RigidShapeGeometry.Round(y * S, maximum), RigidShapeGeometry.Round(z * S, maximum));
        return scaled / scaled.Length();
    }
    internal static Primitive[] Leaves(ContactBody body)
    {
        RigidContactSolver.Validate(body with { State = body.State with { Velocity = default, AngularMomentum = default } });
        var state = body.State;
        if (body.Geometry is not { } geometry)
            return [new(0, (RigidGeometryKind)state.Definition.Shape, state.Definition.Dimensions, state.Position, state.Orientation)];
        if (geometry.ShapeKind != RigidGeometryKind.Compound) return [new(0, geometry.ShapeKind, geometry.Dimensions, state.Position, state.Orientation, geometry.Hull)];
        return geometry.Children.Select(c =>
        {
            var q = state.Orientation * c.LocalOrientation;
            if (!q.TryNormalize(out q)) throw new RigidBodyException("QUERY_ORIENTATION");
            return new Primitive(c.Id, c.Geometry.ShapeKind, c.Geometry.Dimensions, state.Position + state.Orientation.Rotate(c.LocalPosition), q.Canonicalize(),c.Geometry.Hull);
        }).ToArray();
    }
    internal static (Point A, Point B) Segment(Primitive p)
    {
        var offset = p.Kind == RigidGeometryKind.Capsule ? p.Orientation.Rotate(new(0, p.Dimensions.YRaw, 0)) : default;
        return (Point.Of(p.Position - offset), Point.Of(p.Position + offset));
    }
    internal static Point[] Vertices(Primitive p)
    {
        var m = p.Orientation.ToMatrix3();
        if(p.Hull is {} hull)return hull.VertexData.Select(v=>Point.Of(p.Position)+new Point(
            Fraction.Make((BigInteger)m.M11Raw*v.XRaw+(BigInteger)m.M12Raw*v.YRaw+(BigInteger)m.M13Raw*v.ZRaw,S),
            Fraction.Make((BigInteger)m.M21Raw*v.XRaw+(BigInteger)m.M22Raw*v.YRaw+(BigInteger)m.M23Raw*v.ZRaw,S),
            Fraction.Make((BigInteger)m.M31Raw*v.XRaw+(BigInteger)m.M32Raw*v.YRaw+(BigInteger)m.M33Raw*v.ZRaw,S))).ToArray();
        var result = new Point[8];
        for (int i = 0; i < 8; i++)
        {
            BigInteger x = (i & 1) == 0 ? -p.Dimensions.XRaw : p.Dimensions.XRaw;
            BigInteger y = (i & 2) == 0 ? -p.Dimensions.YRaw : p.Dimensions.YRaw;
            BigInteger z = (i & 4) == 0 ? -p.Dimensions.ZRaw : p.Dimensions.ZRaw;
            result[i] = Point.Of(p.Position) + new Point(Fraction.Make(m.M11Raw * x + m.M12Raw * y + m.M13Raw * z, S),
                Fraction.Make(m.M21Raw * x + m.M22Raw * y + m.M23Raw * z, S), Fraction.Make(m.M31Raw * x + m.M32Raw * y + m.M33Raw * z, S));
        }
        return result;
    }
    private static readonly int[][] Faces = [[0, 4, 6, 2], [1, 3, 7, 5], [0, 1, 5, 4], [2, 6, 7, 3], [0, 2, 3, 1], [4, 5, 7, 6]];
    private static bool Clip(Fraction start, Fraction travel, ref Fraction lo, ref Fraction hi)
    {
        if (travel.N.IsZero) return start.N.Sign <= 0;
        var t = -start / travel;
        if (travel.N.Sign < 0) { if (Less(lo, t)) lo = t; }
        else if (Less(t, hi)) hi = t;
        return Leq(lo, hi);
    }
    private static bool SegmentBox(Point a, Point b, Point[] vertices)
    {
        var lo = Fraction.Zero; var hi = Fraction.One;
        foreach (var face in Faces)
        {
            var n = Cross(vertices[face[1]] - vertices[face[0]], vertices[face[2]] - vertices[face[0]]);
            if (!Clip(Dot(n, a - vertices[face[0]]), Dot(n, b - a), ref lo, ref hi)) return false;
        }
        return true;
    }
    private static bool InsideTriangle(Point p, Point a, Point b, Point c)
    {
        var n = Cross(b - a, c - a);
        return Dot(Cross(b - a, p - a), n).N.Sign >= 0 && Dot(Cross(c - b, p - b), n).N.Sign >= 0 && Dot(Cross(a - c, p - c), n).N.Sign >= 0;
    }
    private static Fraction PointSegmentSquare(Point p, Point a, Point b)
    {
        var d = b - a; var square = Square(d);
        var t = square.N.IsZero ? Fraction.Zero : (Dot(p - a, d) / square).Clamp();
        return Square(p - a - d * t);
    }
    private static Fraction SegmentSegmentSquare(Point a, Point ae, Point b, Point be)
    {
        var d = ae - a; var e = be - b; var r = a - b;
        var dd = Square(d); var ee = Square(e); var de = Dot(d, e); var dr = Dot(d, r); var er = Dot(e, r); var determinant = dd * ee - de * de;
        var values = new List<Fraction> { PointSegmentSquare(a, b, be), PointSegmentSquare(ae, b, be), PointSegmentSquare(b, a, ae), PointSegmentSquare(be, a, ae) };
        if (determinant.N.Sign > 0)
        {
            var t = (de * er - ee * dr) / determinant; var u = (dd * er - de * dr) / determinant;
            if (Leq(Fraction.Zero, t) && Leq(t, Fraction.One) && Leq(Fraction.Zero, u) && Leq(u, Fraction.One)) values.Add(Square(r + d * t - e * u));
        }
        return values.Min();
    }
    private static Fraction PointTriangleSquare(Point p, Point a, Point b, Point c)
    {
        var ab = b - a; var ac = c - a; var d = p - a; var aa = Square(ab); var cc = Square(ac); var bc = Dot(ab, ac);
        var determinant = aa * cc - bc * bc;
        var values = new List<Fraction> { PointSegmentSquare(p, a, b), PointSegmentSquare(p, b, c), PointSegmentSquare(p, c, a) };
        if (determinant.N.Sign > 0)
        {
            var u = (Dot(d, ab) * cc - Dot(d, ac) * bc) / determinant; var v = (Dot(d, ac) * aa - Dot(d, ab) * bc) / determinant;
            if (u.N.Sign >= 0 && v.N.Sign >= 0 && Leq(u + v, Fraction.One)) values.Add(Square(d - ab * u - ac * v));
        }
        return values.Min();
    }
    private static Fraction SegmentTriangleSquare(Point a, Point b, Point x, Point y, Point z)
    {
        var n = Cross(y - x, z - x); var side = Dot(n, a - x); var speed = Dot(n, b - a);
        if (!speed.N.IsZero)
        {
            var t = -side / speed;
            if (Leq(Fraction.Zero, t) && Leq(t, Fraction.One) && InsideTriangle(a + (b - a) * t, x, y, z)) return Fraction.Zero;
        }
        else if (side.N.IsZero)
        {
            var lo = Fraction.Zero; var hi = Fraction.One;
            bool valid = true; Point[] points = [x, y, z];
            for (int i = 0; i < 3; i++)
            {
                var inward = Cross(n, points[(i + 1) % 3] - points[i]);
                if (!Clip(-Dot(inward, a - points[i]), -Dot(inward, b - a), ref lo, ref hi)) { valid = false; break; }
            }
            if (valid) return Fraction.Zero;
        }
        return new[] { PointTriangleSquare(a, x, y, z), PointTriangleSquare(b, x, y, z), SegmentSegmentSquare(a, b, x, y), SegmentSegmentSquare(a, b, y, z), SegmentSegmentSquare(a, b, z, x) }.Min();
    }
    private static bool Sat(Point[] a, Point[] b, IEnumerable<Point> axes)
    {
        foreach (var n in axes)
        {
            if (IsZero(n)) continue;
            var pa = a.Select(v => Dot(v, n)).ToArray(); var pb = b.Select(v => Dot(v, n)).ToArray();
            if (Less(pa.Max(), pb.Min()) || Less(pb.Max(), pa.Min())) return false;
        }
        return true;
    }
    private static Point[] Edges(Point[] v) => [v[1] - v[0], v[2] - v[0], v[4] - v[0]];
    private static IEnumerable<Point> FaceAxes(Point[] v) => Faces.Take(1).Concat(Faces.Skip(2).Take(1)).Concat(Faces.Skip(4).Take(1)).Select(f => Cross(v[f[1]] - v[f[0]], v[f[2]] - v[f[0]]));
    internal static bool Intersects(Primitive a, Primitive b)
    {
        if(a.Kind==RigidGeometryKind.ConvexHull||b.Kind==RigidGeometryKind.ConvexHull)
        {
            bool ap=a.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull;
            bool bp=b.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull;
            if(ap&&bp)return RigidConvexGeometry.Intersects(RigidConvexGeometry.Of(a),RigidConvexGeometry.Of(b));
            return RigidConvexGeometry.CurveIntersects(RigidConvexGeometry.Of(ap?a:b),ap?b:a);
        }
        if (a.Kind != RigidGeometryKind.Box && b.Kind != RigidGeometryKind.Box)
        {
            var x = Segment(a); var y = Segment(b); long radius = checked(a.Dimensions.XRaw + b.Dimensions.XRaw);
            return Leq(SegmentSegmentSquare(x.A, x.B, y.A, y.B), Fraction.Make((BigInteger)radius * radius, 1));
        }
        if (a.Kind == RigidGeometryKind.Box && b.Kind == RigidGeometryKind.Box)
        {
            var x = Vertices(a); var y = Vertices(b);
            return Sat(x, y, FaceAxes(x).Concat(FaceAxes(y)).Concat(Edges(x).SelectMany(u => Edges(y).Select(v => Cross(u, v)))));
        }
        var curve = a.Kind == RigidGeometryKind.Box ? b : a; var box = a.Kind == RigidGeometryKind.Box ? a : b;
        var segment = Segment(curve); var vertices = Vertices(box); if (SegmentBox(segment.A, segment.B, vertices)) return true;
        var radiusSquare = Fraction.Make((BigInteger)curve.Dimensions.XRaw * curve.Dimensions.XRaw, 1);
        foreach (var f in Faces)
            if (Leq(SegmentTriangleSquare(segment.A, segment.B, vertices[f[0]], vertices[f[1]], vertices[f[2]]), radiusSquare)
                || Leq(SegmentTriangleSquare(segment.A, segment.B, vertices[f[0]], vertices[f[2]], vertices[f[3]]), radiusSquare)) return true;
        return false;
    }
    internal static bool Intersects(Primitive p, RigidMeshTriangle t)
    {
        if(p.Hull is not null)return RigidConvexGeometry.Intersects(RigidConvexGeometry.Of(p),RigidConvexGeometry.Triangle(t));
        Point[] triangle = [Point.Of(t.A), Point.Of(t.B), Point.Of(t.C)];
        if (p.Kind != RigidGeometryKind.Box)
        {
            var segment = Segment(p); return Leq(SegmentTriangleSquare(segment.A, segment.B, triangle[0], triangle[1], triangle[2]), Fraction.Make((BigInteger)p.Dimensions.XRaw * p.Dimensions.XRaw, 1));
        }
        var vertices = Vertices(p); Point[] edges = [triangle[1] - triangle[0], triangle[2] - triangle[1], triangle[0] - triangle[2]];
        return Sat(vertices, triangle, FaceAxes(vertices).Concat([Cross(edges[0], edges[1])]).Concat(Edges(vertices).SelectMany(u => edges.Select(v => Cross(u, v)))));
    }
    internal static bool Intersects(Primitive p, RigidPlane plane)
    {
        var n = Point.Of(plane.Normal); var offset = Fraction.Make((BigInteger)plane.OffsetRaw * S, 1);
        if (p.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull) return Vertices(p).Any(v => Leq(Dot(n, v), offset));
        var axis = Segment(p); var side = new[] { Dot(n, axis.A) - offset, Dot(n, axis.B) - offset }.Min();
        return side.N.Sign <= 0 || Leq(side * side, Square(n) * Fraction.Make((BigInteger)p.Dimensions.XRaw * p.Dimensions.XRaw, 1));
    }
    internal static PhysicsAabb Bounds(Primitive p)
    {
        Point[] points = p.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull ? Vertices(p) : [Segment(p).A, Segment(p).B];
        long radius = p.Kind is RigidGeometryKind.Box or RigidGeometryKind.ConvexHull ? 0 : p.Dimensions.XRaw;
        long Floor(Fraction value) { var q = BigInteger.DivRem(value.N, value.D, out var r); return checked((long)(r.Sign < 0 ? q - 1 : q)); }
        long Ceil(Fraction value) => checked(-Floor(-value));
        return new(new(checked(Floor(points.Min(v => v.X)) - radius), checked(Floor(points.Min(v => v.Y)) - radius), checked(Floor(points.Min(v => v.Z)) - radius)),
            new(checked(Ceil(points.Max(v => v.X)) + radius), checked(Ceil(points.Max(v => v.Y)) + radius), checked(Ceil(points.Max(v => v.Z)) + radius)));
    }

    private static BigInteger SqrtFloor(BigInteger n)
    {
        if (n.Sign < 0) throw new RigidBodyException("QUERY_GEOMETRY"); if (n.IsZero) return 0;
        var x = BigInteger.One << checked((int)((n.GetBitLength() + 1) / 2));
        while (true) { var next = (x + n / x) >> 1; if (next >= x) return x; x = next; }
    }
    private static Fraction? Quadratic(Fraction a, Fraction b, Fraction c, Fraction lo, Fraction hi)
    {
        if ((a * lo * lo + b * lo + b * lo + c).N.Sign <= 0) return lo;
        if (a.N.IsZero)
        {
            if (b.N.IsZero) return null; var root = -c / (b + b); return Leq(lo, root) && Leq(root, hi) ? root : null;
        }
        BigInteger denominator = a.D * b.D * c.D;
        var aa = a.N * (denominator / a.D); var bb = b.N * (denominator / b.D); var cc = c.N * (denominator / c.D);
        var discriminant = bb * bb - aa * cc; if (discriminant.Sign < 0) return null;
        var scale = BigInteger.One << 128; var rootValue = Fraction.Make(-bb * scale - SqrtFloor(discriminant * scale * scale), aa * scale);
        return Leq(lo, rootValue) && Leq(rootValue, hi) ? rootValue : null;
    }
    internal static RayResult? Ray(Primitive p, PhysicsVector3 origin, PhysicsVector3 travel)
    {
        if(p.Hull is not null)return RigidConvexGeometry.Ray(RigidConvexGeometry.Of(p),origin,travel);
        var a = Point.Of(origin); var v = Point.Of(travel);
        if (p.Kind == RigidGeometryKind.Box)
        {
            var vertices = Vertices(p); var lo = Fraction.Zero; var hi = Fraction.One; var normal = Point.Zero; bool inside = true;
            foreach (var f in Faces)
            {
                var n = Cross(vertices[f[1]] - vertices[f[0]], vertices[f[2]] - vertices[f[0]]); var side = Dot(n, a - vertices[f[0]]); var speed = Dot(n, v);
                inside &= side.N.Sign <= 0; var old = lo;
                if (!Clip(side, speed, ref lo, ref hi)) return null;
                if (Less(old, lo)) normal = n;
            }
            return new(lo, inside, inside ? default : Unit(normal));
        }
        var segment = Segment(p); var axis = segment.B - segment.A; var axisSquare = Square(axis); var r = a - segment.A;
        var radiusSquare = Fraction.Make((BigInteger)p.Dimensions.XRaw * p.Dimensions.XRaw, 1);
        if (Leq(PointSegmentSquare(a, segment.A, segment.B), radiusSquare)) return new(Fraction.Zero, true, default);
        var cuts = new List<Fraction> { Fraction.Zero, Fraction.One }; var projection = Dot(r, axis); var speedAxis = Dot(v, axis);
        if (!speedAxis.N.IsZero) foreach (var side in new[] { Fraction.Zero, axisSquare })
        { var cut = (side - projection) / speedAxis; if (Less(Fraction.Zero, cut) && Less(cut, Fraction.One)) cuts.Add(cut); }
        cuts.Sort();
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            var middle = (cuts[i] + cuts[i + 1]) / Fraction.Of(2); var at = projection + speedAxis * middle;
            Fraction aa, bb, cc;
            if (axisSquare.N.IsZero || at.N.Sign <= 0 || at.CompareTo(axisSquare) >= 0)
            {
                var d = a - (at.CompareTo(axisSquare) >= 0 && !axisSquare.N.IsZero ? segment.B : segment.A);
                aa = Square(v); bb = Dot(d, v); cc = Square(d) - radiusSquare;
            }
            else { aa = Square(v) * axisSquare - speedAxis * speedAxis; bb = Dot(r, v) * axisSquare - projection * speedAxis; cc = (Square(r) - radiusSquare) * axisSquare - projection * projection; }
            if (Quadratic(aa, bb, cc, cuts[i], cuts[i + 1]) is not { } hit) continue;
            var point = a + v * hit; var u = axisSquare.N.IsZero ? Fraction.Zero : (Dot(point - segment.A, axis) / axisSquare).Clamp();
            return new(hit, false, Unit(point - segment.A - axis * u));
        }
        return null;
    }
    internal static RayResult? Ray(RigidPlane plane, PhysicsVector3 origin, PhysicsVector3 travel)
    {
        var n = Point.Of(plane.Normal); var side = Dot(n, Point.Of(origin)) - Fraction.Make((BigInteger)plane.OffsetRaw * S, 1);
        if (side.N.Sign <= 0) return new(Fraction.Zero, true, default);
        var speed = Dot(n, Point.Of(travel)); if (speed.N.Sign >= 0) return null;
        var t = -side / speed; return Leq(t, Fraction.One) ? new(t, false, Unit(n)) : null;
    }
    internal static RayResult? Ray(RigidMeshTriangle t, RigidMeshSidedness sidedness, PhysicsVector3 origin, PhysicsVector3 travel)
    {
        var a = Point.Of(t.A); var b = Point.Of(t.B); var c = Point.Of(t.C); var n = Cross(b - a, c - a);
        var start = Point.Of(origin); var v = Point.Of(travel); var side = Dot(n, start - a); var speed = Dot(n, v);
        if (side.N.IsZero && InsideTriangle(start, a, b, c)) return new(Fraction.Zero, true, default);
        if (sidedness == RigidMeshSidedness.FrontOnly && (side.N.Sign < 0 || speed.N.Sign > 0)) return null;
        if (!speed.N.IsZero)
        {
            var fraction = -side / speed;
            return Leq(Fraction.Zero, fraction) && Leq(fraction, Fraction.One) && InsideTriangle(start + v * fraction, a, b, c)
                ? new(fraction, fraction.N.IsZero, Unit(speed.N.Sign < 0 ? n : -n)) : null;
        }
        if (!side.N.IsZero) return null;
        var lo = Fraction.Zero; var hi = Fraction.One; Point[] points = [a, b, c];
        for (int i = 0; i < 3; i++) { var inward = Cross(n, points[(i + 1) % 3] - points[i]); if (!Clip(-Dot(inward, start - points[i]), -Dot(inward, v), ref lo, ref hi)) return null; }
        return new(lo, lo.N.IsZero, Unit(n));
    }
}
