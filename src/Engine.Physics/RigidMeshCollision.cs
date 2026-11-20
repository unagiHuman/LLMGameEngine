using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Finite static triangle witnesses, exact rational predicates, stable owned feature IDs.</summary>
public static class RigidMeshCollision
{
    public const string ContractId = "physics-finitetri-sphere-capsuleprism-coplanar2-finitepatch-owner-or-certified-exit-boxsat13-clip4-areacentre-zerofacet-frontwitness-seams-v2";
    public const int MaximumContacts = 8192;
    private const long S = Fix64.Scale, Skin = RigidCollision.ContactMarginRaw;
    private const ulong FeaturePrefix = 0xD5UL << 56;
    private readonly record struct Leaf(uint Body, uint Child, RigidGeometryKind Kind, PhysicsVector3 Dimensions, PhysicsVector3 Position, PhysicsQuaternion Orientation, RigidConvexHull? Hull = null);
    private readonly record struct Fraction(BigInteger N, BigInteger D) : IComparable<Fraction>
    {
        public static Fraction Make(BigInteger n, BigInteger d)
        {
            if (d < 0) { n = -n; d = -d; } if (d == 0) throw new RigidBodyException("MESH_GEOMETRY");
            var g = BigInteger.GreatestCommonDivisor(BigInteger.Abs(n), d); return new(n / g, d / g);
        }
        public static Fraction Zero => new(0, 1);
        public static Fraction One => new(1, 1);
        public Fraction Clamp() => N <= 0 ? Zero : N >= D ? One : this;
        public int CompareTo(Fraction other) => (N * other.D).CompareTo(other.N * D);
        public uint Location => N <= 0 ? 0u : N >= D ? 1u : 2u;
        public static Fraction operator +(Fraction a, Fraction b) => Make(a.N * b.D + b.N * a.D, a.D * b.D);
        public static Fraction operator -(Fraction a, Fraction b) => Make(a.N * b.D - b.N * a.D, a.D * b.D);
        public static Fraction operator *(Fraction a, Fraction b) => Make(a.N * b.N, a.D * b.D);
    }
    private readonly record struct Bary(BigInteger A, BigInteger B, BigInteger C, BigInteger D, uint Region);
    private readonly record struct RationalPoint(BigInteger X, BigInteger Y, BigInteger Z, BigInteger D)
    {
        public PhysicsVector3 Rounded => new(Round(X, D), Round(Y, D), Round(Z, D));
        public BigInteger Square => X * X + Y * Y + Z * Z;
    }
    private readonly record struct Pair(Fraction T, RationalPoint Axis, RationalPoint Triangle, uint Region)
    {
        public RationalPoint Difference => Subtract(Axis, Triangle);
    }
    private readonly record struct ClipVertex(PhysicsVector3 Point, byte VertexMask, byte PlaneMask);
    private readonly record struct Sat(int Index, PhysicsVector3 Normal, long Gap);
    private readonly record struct Box(Leaf Leaf, PhysicsMatrix3 Rotation)
    {
        public PhysicsVector3 Axis(int i) => i switch { 0 => new(Rotation.M11Raw, Rotation.M21Raw, Rotation.M31Raw), 1 => new(Rotation.M12Raw, Rotation.M22Raw, Rotation.M32Raw), _ => new(Rotation.M13Raw, Rotation.M23Raw, Rotation.M33Raw) };
        public long Extent(int i) => Component(Leaf.Dimensions, i);
        public PhysicsVector3 Vertex(int bits) => Leaf.Position + Rotation.Transform(new((bits & 1) == 0 ? -Extent(0) : Extent(0), (bits & 2) == 0 ? -Extent(1) : Extent(1), (bits & 4) == 0 ? -Extent(2) : Extent(2)));
    }

    public static void ValidateCollider(RigidStaticMeshCollider collider)
    {
        if (collider.Id == 0 || collider.Mesh is null) throw new RigidBodyException("MESH_COLLIDER_ID");
        for (int axis = 0; axis < 3; axis++)
        {
            long position = Component(collider.Position, axis);
            if (position < -1024 * S || position > 1024 * S) throw new RigidBodyException("MESH_COLLIDER_BOUNDS");
            Int128 lo = (Int128)Component(collider.Position, axis) + Component(collider.Mesh.Bounds.Min, axis);
            Int128 hi = (Int128)Component(collider.Position, axis) + Component(collider.Mesh.Bounds.Max, axis);
            if (lo < -1024 * (Int128)S || hi > 1024 * (Int128)S) throw new RigidBodyException("MESH_COLLIDER_BOUNDS");
        }
    }
    public static PhysicsAabb Bounds(RigidStaticMeshCollider collider)
    {
        ValidateCollider(collider); return new(collider.Mesh.Bounds.Min + collider.Position, collider.Mesh.Bounds.Max + collider.Position);
    }
    public static RigidContact[] AgainstMesh(ContactBody body, RigidStaticMeshCollider collider,bool continuousSeams=false)
    {
        RigidContactSolver.Validate(body); ValidateCollider(collider);
        if (body.State.Definition.Id == collider.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        var result = new List<RigidContact>(); var margin = new PhysicsVector3(Skin, Skin, Skin);
        foreach (var leaf in Leaves(body))
        {
            var bounds = leaf.Hull is {} hull ? RigidQueryGeometry.Bounds(new(leaf.Child,leaf.Kind,leaf.Dimensions,leaf.Position,leaf.Orientation,hull))
                : RigidShapeGeometry.PrimitiveBounds(leaf.Kind, leaf.Dimensions, leaf.Position, leaf.Orientation);
            var local = new PhysicsAabb(bounds.Min - collider.Position - margin, bounds.Max - collider.Position + margin);
            var attemptedPatches = new HashSet<int>(); var handledPatches = new HashSet<int>();
            foreach (uint id in collider.Mesh.CandidateTriangleIds(local))
            {
                var authored = collider.Mesh.GetTriangle(id);
                if (leaf.Kind == RigidGeometryKind.Capsule)
                {
                    int patch = collider.Mesh.CoplanarPatchId(id); if (handledPatches.Contains(patch)) continue;
                    if (attemptedPatches.Add(patch) && TryCapsulePatch(leaf, collider, id, out var patchContacts))
                    {
                        handledPatches.Add(patch);
                        foreach (var c in patchContacts) { if (result.Count == MaximumContacts) throw new RigidBodyException("MESH_CONTACT_COUNT"); result.Add(c); }
                        continue;
                    }
                }
                var triangle = authored with { A = authored.A + collider.Position, B = authored.B + collider.Position, C = authored.C + collider.Position };
                var contacts = leaf.Kind switch
                {
                    RigidGeometryKind.Sphere => Sphere(leaf, collider, triangle,continuousSeams),
                    RigidGeometryKind.Capsule => Capsule(leaf, collider, triangle,continuousSeams),
                    RigidGeometryKind.Box => BoxTriangle(new(leaf, leaf.Orientation.ToMatrix3()), collider, triangle),
                    RigidGeometryKind.ConvexHull => RigidConvexCollision.Mesh(leaf.Body,new(leaf.Child,leaf.Kind,leaf.Dimensions,leaf.Position,leaf.Orientation,leaf.Hull),collider,triangle,Skin).Select(c=>c with{ChildA=leaf.Child}).ToArray(),
                    _ => throw new RigidBodyException("MESH_SHAPE",
                        $"Static mesh collider {collider.Id}, body {body.State.Definition.Id}, child {leaf.Child}: shape={leaf.Kind}. Use a sphere, capsule, box or convex hull for mesh contacts.")
                };
                foreach (var c in contacts)
                {
                    if (result.Count == MaximumContacts) throw new RigidBodyException("MESH_CONTACT_COUNT"); result.Add(c);
                }
            }
        }
        return result.OrderBy(c => c.BodyA).ThenBy(c => c.BodyB).ThenBy(c => c.ChildA).ThenBy(c => c.FeatureId).ToArray();
    }
    private static bool TryCapsulePatch(Leaf leaf, RigidStaticMeshCollider collider, uint seed, out RigidContact[] contacts)
    {
        contacts = []; var authored = collider.Mesh.CoplanarPatch(seed); if (authored.Length < 2) return false;
        var patch = authored.Select(t => t with { A = t.A + collider.Position, B = t.B + collider.Position, C = t.C + collider.Position }).ToArray();
        var reference = patch[0]; var n = RigidStaticMesh.Cross(reference.B - reference.A, reference.C - reference.A);
        var offset = leaf.Orientation.Rotate(new(0, leaf.Dimensions.YRaw, 0)); var start = leaf.Position - offset; var end = leaf.Position + offset;
        BigInteger first = RawSide(n, start - reference.A), last = RawSide(n, end - reference.A);
        if (first == last) return false; // Coplanar finite intervals retain two contacts in the primitive path.
        var parameter = Fraction.Make(first, first - last);
        if (parameter.CompareTo(Fraction.Zero) < 0 || parameter.CompareTo(Fraction.One) > 0) return false;
        var crossing = At(start, end, parameter);
        if (!patch.Any(t => InsideTriangle(crossing, t, n))) return false;
        bool front = collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly || SignedSide(reference, leaf.Position) >= 0;
        bool useStart = front ? first <= last : first >= last; var endpoint = useStart ? start : end; BigInteger side = useStart ? first : last;
        BigInteger square = n.X * n.X + n.Y * n.Y + n.Z * n.Z;
        var projected = new RationalPoint(endpoint.XRaw * square - n.X * side, endpoint.YRaw * square - n.Y * side, endpoint.ZRaw * square - n.Z * side, square);
        RigidMeshTriangle? owner = null;
        foreach (var t in patch) if (InsideTriangle(projected, t, n)) { owner = t; break; }
        if (owner is null)
        {
            contacts = CapsulePatchBoundary(leaf, collider, patch, start, end);
            return true;
        }
        var winding = Winding(reference); var normal = front ? -winding : winding;
        long gap = checked((front ? Dot(endpoint - reference.A, winding) : -Dot(endpoint - reference.A, winding)) - leaf.Dimensions.XRaw);
        uint code = (1u << 14) | (front ? 1u << 10 : 0) | (useStart ? 0u : 1u);
        // The owning finite triangle need not be a BVH candidate of the original
        // body AABB on an oblique plane. Emit it from this component operation.
        contacts = [Contact(leaf, collider.Id, Feature(2, code, owner.Value.Id), endpoint + normal * Fix64.FromRaw(leaf.Dimensions.XRaw), projected.Rounded, normal, gap)];
        return true;
    }
    private static RigidContact[] CapsulePatchBoundary(Leaf leaf, RigidStaticMeshCollider collider, RigidMeshTriangle[] patch, PhysicsVector3 start, PhysicsVector3 end)
    {
        // A supporting finite facet certifies an exit from the complete patch,
        // not just one triangle prism. Internal seams are never candidates.
        RigidContact? selected = null; long selectedDepth = long.MaxValue;
        var plane = RigidStaticMesh.Cross(patch[0].B - patch[0].A, patch[0].C - patch[0].A);
        var endpoints = RawSide(plane, start - patch[0].A) <= RawSide(plane, end - patch[0].A) ? new[] { start, end } : new[] { end, start };
        void Consider(RigidMeshTriangle owner, PhysicsVector3[] axes, PhysicsVector3[] targets, uint code)
        {
            var vertices = new[] { axes[0] - targets[0], axes[1] - targets[1], axes[2] - targets[2] };
            var m = RigidStaticMesh.Cross(vertices[1] - vertices[0], vertices[2] - vertices[0]);
            if (m.X == 0 && m.Y == 0 && m.Z == 0) return;
            BigInteger insideX = (BigInteger)3 * leaf.Position.XRaw - owner.A.XRaw - owner.B.XRaw - owner.C.XRaw - (BigInteger)3 * vertices[0].XRaw;
            BigInteger insideY = (BigInteger)3 * leaf.Position.YRaw - owner.A.YRaw - owner.B.YRaw - owner.C.YRaw - (BigInteger)3 * vertices[0].YRaw;
            BigInteger insideZ = (BigInteger)3 * leaf.Position.ZRaw - owner.A.ZRaw - owner.B.ZRaw - owner.C.ZRaw - (BigInteger)3 * vertices[0].ZRaw;
            BigInteger inside = m.X * insideX + m.Y * insideY + m.Z * insideZ;
            if (inside.IsZero) return;
            if (inside.Sign > 0) m = (-m.X, -m.Y, -m.Z);
            if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && m.X * plane.X + m.Y * plane.Y + m.Z * plane.Z > 0) return;
            var bary = ClosestTriangle(default, vertices[0], vertices[1], vertices[2]);
            var p = BaryPoint(axes[0], axes[1], axes[2], bary); var q = BaryPoint(targets[0], targets[1], targets[2], bary); var d = Subtract(p, q);
            // A perpendicular finite witness is required. A clamped point on a
            // remote facet edge does not establish this supporting contact.
            if (m.Y * d.Z != m.Z * d.Y || m.Z * d.X != m.X * d.Z || m.X * d.Y != m.Y * d.X || m.X * d.X + m.Y * d.Y + m.Z * d.Z < 0) return;
            BigInteger height = RawSide(m, vertices[0]); if (height < 0) return;
            foreach (var triangle in patch)
            {
                foreach (var axis in new[] { start, end }) foreach (var vertex in new[] { triangle.A, triangle.B, triangle.C })
                    if (RawSide(m, axis - vertex) > height) return;
            }
            var normal = Unit(m.X, m.Y, m.Z); BigInteger square = m.X * m.X + m.Y * m.Y + m.Z * m.Z;
            BigInteger root = SqrtFloor(square); if (root * root < square) root++;
            BigInteger denominator = RawSide(m, normal); if (denominator <= 0) return;
            BigInteger target = height + leaf.Dimensions.XRaw * root;
            long depth = checked((long)Ceiling(target * S, denominator));
            bool ProvesExit(long proposed)
            {
                var displacement = normal * Fix64.FromRaw(proposed); BigInteger clearance = RawSide(m, displacement) - height;
                return clearance >= 0 && clearance * clearance >= (BigInteger)leaf.Dimensions.XRaw * leaf.Dimensions.XRaw * square;
            }
            if (!ProvesExit(depth))
            {
                // Enclose the actual component-wise RNE translation error.
                BigInteger error = Ceiling(BigInteger.Abs(m.X) + BigInteger.Abs(m.Y) + BigInteger.Abs(m.Z), 2);
                depth = checked((long)Ceiling((target + error) * S, denominator));
                if (!ProvesExit(depth)) return;
            }
            if (depth >= selectedDepth) return;
            selectedDepth = depth;
            var parameter = PointParameter(p, start, end);
            selected = Contact(leaf, collider.Id, Feature(2, (1u << 15) | code << 4 | parameter.Location, owner.Id),
                p.Rounded + normal * Fix64.FromRaw(leaf.Dimensions.XRaw), q.Rounded, normal, -depth);
        }
        foreach (var triangle in patch)
        {
            PhysicsVector3[] points = [triangle.A, triangle.B, triangle.C];
            for (int endFace = 0; endFace < endpoints.Length; endFace++)
            {
                var endpoint = endpoints[endFace]; Consider(triangle, [endpoint, endpoint, endpoint], points, (uint)endFace);
            }
            for (int edge = 0; edge < 3; edge++)
            {
                if (collider.Mesh.InternalEdge(triangle.Id, edge)) continue;
                var a = points[edge]; var b = points[(edge + 1) % 3];
                Consider(triangle, [start, start, end], [a, b, b], (uint)(2 + 2 * edge));
                Consider(triangle, [start, end, end], [a, b, a], (uint)(3 + 2 * edge));
            }
        }
        if (selected is null) throw new RigidBodyException("MESH_CAPSULE_PATCH_SUPPORT");
        return [selected.Value];
    }

    internal static (PhysicsVector3 Axis, PhysicsVector3 Triangle, uint Feature) CurveTriangleWitness(RigidGeometryKind kind, PhysicsVector3 dimensions, PhysicsVector3 position, PhysicsQuaternion orientation, RigidMeshTriangle worldTriangle)
    {
        if (kind == RigidGeometryKind.Sphere || kind == RigidGeometryKind.Capsule && dimensions.YRaw == 0)
        {
            var bary = ClosestTriangle(position, worldTriangle.A, worldTriangle.B, worldTriangle.C);
            return (position, BaryPoint(worldTriangle.A, worldTriangle.B, worldTriangle.C, bary).Rounded, bary.Region);
        }
        if (kind != RigidGeometryKind.Capsule) throw new RigidBodyException("MESH_CURVE_WITNESS_SHAPE");
        var offset = orientation.Rotate(new(0, dimensions.YRaw, 0));
        var minima = SegmentTriangle(position - offset, position + offset, worldTriangle); var pair = minima[0];
        // A parallel closest interval must not seed a one-ended angular impulse.
        // Average exact witnesses before their sole presentation to the sweep.
        static RationalPoint Midpoint(RationalPoint a, RationalPoint b) => new(a.X * b.D + b.X * a.D, a.Y * b.D + b.Y * a.D, a.Z * b.D + b.Z * a.D, 2 * a.D * b.D);
        var axis = minima.Count == 1 ? pair.Axis : Midpoint(pair.Axis, minima[^1].Axis);
        var triangle = minima.Count == 1 ? pair.Triangle : Midpoint(pair.Triangle, minima[^1].Triangle);
        return (axis.Rounded, triangle.Rounded, pair.Region | pair.T.Location << 4);
    }
    internal static bool CurveTriangleFront(RigidGeometryKind kind, PhysicsVector3 dimensions, PhysicsVector3 position, PhysicsQuaternion orientation, RigidMeshTriangle worldTriangle)
    {
        if (kind == RigidGeometryKind.Sphere || kind == RigidGeometryKind.Capsule && dimensions.YRaw == 0) return SignedSide(worldTriangle, position) >= 0;
        if (kind != RigidGeometryKind.Capsule) throw new RigidBodyException("MESH_CURVE_WITNESS_SHAPE");
        var offset = orientation.Rotate(new(0, dimensions.YRaw, 0));
        var minima = SegmentTriangle(position - offset, position + offset, worldTriangle); var axis = minima[0].Axis;
        if (minima.Count > 1)
        {
            var last = minima[^1].Axis;
            axis = new(axis.X * last.D + last.X * axis.D, axis.Y * last.D + last.Y * axis.D, axis.Z * last.D + last.Z * axis.D, 2 * axis.D * last.D);
        }
        // Eligibility uses the same exact midpoint as the rounded witness API.
        return SignedSide(worldTriangle, axis) >= 0;
    }
    private static Leaf[] Leaves(ContactBody body)
    {
        var state = body.State;
        if (body.Geometry is not { } geometry) return [new(state.Definition.Id, 0, (RigidGeometryKind)state.Definition.Shape, state.Definition.Dimensions, state.Position, state.Orientation)];
        Leaf Make(uint child, RigidGeometry g, PhysicsVector3 p, PhysicsQuaternion q) => new(state.Definition.Id, child,
            g.ShapeKind == RigidGeometryKind.Capsule && g.Dimensions.YRaw == 0 ? RigidGeometryKind.Sphere : g.ShapeKind, g.Dimensions, p, q, g.Hull);
        if (geometry.ShapeKind != RigidGeometryKind.Compound) return [Make(0, geometry, state.Position, state.Orientation)];
        var result = new Leaf[geometry.ChildSpan.Length]; int i = 0;
        foreach (var child in geometry.ChildSpan)
        {
            var q = state.Orientation * child.LocalOrientation;
            if (!q.TryNormalize(out q)) throw new RigidBodyException("SHAPE_CHILD_ORIENTATION");
            result[i++] = Make(child.Id, child.Geometry, state.Position + state.Orientation.Rotate(child.LocalPosition), q.Canonicalize());
        }
        return result;
    }

    private static bool Lateral(RationalPoint d,RigidMeshTriangle t)
    {
        var n=RigidStaticMesh.Cross(t.B-t.A,t.C-t.A);
        return n.Y*d.Z!=n.Z*d.Y||n.Z*d.X!=n.X*d.Z||n.X*d.Y!=n.Y*d.X;
    }
    internal static bool CurveTriangleInternalLateral(RigidStaticMesh mesh,RigidGeometryKind kind,PhysicsVector3 dimensions,PhysicsVector3 position,PhysicsQuaternion orientation,RigidMeshTriangle t)
    {
        if(kind==RigidGeometryKind.Sphere||dimensions.YRaw==0)
        {
            var bary=ClosestTriangle(position,t.A,t.B,t.C);
            return InternalFeature(mesh,t.Id,bary.Region)&&Lateral(Subtract(BaryPoint(t.A,t.B,t.C,bary),Integer(position)),t);
        }
        var offset=orientation.Rotate(new(0,dimensions.YRaw,0));var pairs=SegmentTriangle(position-offset,position+offset,t);
        // Equal minima have the same rational difference (strict convexity of
        // squared distance), so either exact pair supplies the lateral proof.
        return pairs.All(p=>InternalFeature(mesh,t.Id,p.Region))&&Lateral(pairs[0].Difference,t);
    }
    private static RigidContact[] Sphere(Leaf leaf, RigidStaticMeshCollider collider, RigidMeshTriangle t,bool continuousSeams)
    {
        var winding = Winding(t);
        if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && SignedSide(t, leaf.Position) < 0) return [];
        var bary = ClosestTriangle(leaf.Position, t.A, t.B, t.C); var point = BaryPoint(t.A, t.B, t.C, bary);
        var difference = Subtract(point, Integer(leaf.Position)); long distance = Length(difference), gap = checked(distance - leaf.Dimensions.XRaw);
        if (gap > Skin) return [];
        var normal = difference.Square == 0 ? SideNormal(t, leaf.Position, winding) : Unit(difference.X, difference.Y, difference.Z);
        if (InternalFeature(collider.Mesh, t.Id, bary.Region) && (continuousSeams?Lateral(difference,t):!PlaneNormal(normal, winding))) return [];
        return [Contact(leaf, collider.Id, Feature(1, bary.Region, t.Id), leaf.Position + normal * Fix64.FromRaw(leaf.Dimensions.XRaw), point.Rounded, normal, gap)];
    }
    private static RigidContact[] Capsule(Leaf leaf, RigidStaticMeshCollider collider, RigidMeshTriangle t,bool continuousSeams)
    {
        var offset = leaf.Orientation.Rotate(new(0, leaf.Dimensions.YRaw, 0)); var start = leaf.Position - offset; var end = leaf.Position + offset;
        var pairs = SegmentTriangle(start, end, t); var best = pairs[0].Difference;
        if (best.Square.IsZero)
        {
            var plane = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A);
            if (RawSide(plane, end - start) == 0)
            {
                // A coplanar segment has no three-dimensional prism interior.
                // Its finite clipped face interval, not remote endpoints or
                // suppressed internal side facets, supplies the witnesses.
                var coplanarWinding = Winding(t); var normal = SideNormal(t, leaf.Position, coplanarWinding); var coplanar = new List<RigidContact>(2);
                foreach (var pair in pairs)
                {
                    if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && SignedSide(t, pair.Axis) < 0) continue;
                    coplanar.Add(Contact(leaf, collider.Id, Feature(2, (1u << 13) | pair.T.Location << 4 | (uint)coplanar.Count << 6, t.Id),
                        pair.Axis.Rounded + normal * Fix64.FromRaw(leaf.Dimensions.XRaw), pair.Triangle.Rounded, normal, -leaf.Dimensions.XRaw));
                }
                return Unique(coplanar);
            }
            // Segment-triangle intersection is inside the Minkowski prism. Find
            // its nearest finite boundary, not radius-minus-zero: the whole
            // capsule must leave the surface, matching a plane on large faces.
            return CapsuleInterior(leaf, collider, t, start, end, pairs[0]);
        }
        var winding = Winding(t); var contacts = new List<RigidContact>(2);
        foreach (var pair in pairs)
        {
            if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && SignedSide(t, pair.Axis) < 0) continue;
            var d = pair.Difference; long distance = Length(d), gap = checked(distance - leaf.Dimensions.XRaw); if (gap > Skin) continue;
            var normal = Unit(-d.X, -d.Y, -d.Z);
            if (InternalFeature(collider.Mesh, t.Id, pair.Region) && (continuousSeams?Lateral(d,t):!PlaneNormal(normal, winding))) continue;
            contacts.Add(Contact(leaf, collider.Id, Feature(2, pair.Region | pair.T.Location << 4 | (uint)contacts.Count << 6, t.Id),
                pair.Axis.Rounded + normal * Fix64.FromRaw(leaf.Dimensions.XRaw), pair.Triangle.Rounded, normal, gap));
        }
        return Unique(contacts);
    }
    private static RigidContact[] CapsuleInterior(Leaf leaf, RigidStaticMeshCollider collider, RigidMeshTriangle t, PhysicsVector3 start, PhysicsVector3 end, Pair intersection)
    {
        if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && SignedSide(t, intersection.Axis) < 0) return [];
        PhysicsVector3[] points = [t.A, t.B, t.C]; var winding = Winding(t);
        Pair? selected = null; uint selectedCode = 0; PhysicsVector3 selectedNormal = default;
        void Consider(PhysicsVector3[] axes, PhysicsVector3[] targets, uint code)
        {
            var vertices = new[] { axes[0] - targets[0], axes[1] - targets[1], axes[2] - targets[2] };
            if (RigidStaticMesh.Cross(vertices[1] - vertices[0], vertices[2] - vertices[0]) is var cross && cross.X == 0 && cross.Y == 0 && cross.Z == 0) return;
            var bary = ClosestTriangle(default, vertices[0], vertices[1], vertices[2]);
            var p = BaryPoint(axes[0], axes[1], axes[2], bary); var q = BaryPoint(targets[0], targets[1], targets[2], bary);
            var difference = Subtract(p, q); PhysicsVector3 normal;
            if (difference.Square.IsZero)
            {
                // The prism's six-vertex centroid is COM minus triangle centroid.
                // Keep the factor of three exact when orienting this selected
                // finite facet away from the strictly interior reference point.
                BigInteger insideX = (BigInteger)3 * leaf.Position.XRaw - t.A.XRaw - t.B.XRaw - t.C.XRaw - (BigInteger)3 * vertices[0].XRaw;
                BigInteger insideY = (BigInteger)3 * leaf.Position.YRaw - t.A.YRaw - t.B.YRaw - t.C.YRaw - (BigInteger)3 * vertices[0].YRaw;
                BigInteger insideZ = (BigInteger)3 * leaf.Position.ZRaw - t.A.ZRaw - t.B.ZRaw - t.C.ZRaw - (BigInteger)3 * vertices[0].ZRaw;
                BigInteger insideSide = cross.X * insideX + cross.Y * insideY + cross.Z * insideZ;
                if (insideSide.IsZero) throw new RigidBodyException("MESH_CAPSULE_WITNESS");
                normal = insideSide.Sign > 0 ? Unit(-cross.X, -cross.Y, -cross.Z) : Unit(cross.X, cross.Y, cross.Z);
            }
            else normal = Unit(difference.X, difference.Y, difference.Z);
            if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && ExactDot(normal, winding) > 0) return;
            var parameter = PointParameter(p, start, end); var candidate = new Pair(parameter, p, q, code);
            if (selected is null || CompareDistance(candidate.Difference, selected.Value.Difference) < 0) { selected = candidate; selectedCode = code; selectedNormal = normal; }
        }
        // The exact tie order selects the front end face. No unordered hull cook.
        bool startFront = SignedSide(t, start) <= SignedSide(t, end);
        foreach (var endpoint in startFront ? new[] { start, end } : new[] { end, start }) Consider([endpoint, endpoint, endpoint], points, 0);
        for (int edge = 0; edge < 3; edge++)
        {
            if (collider.Mesh.InternalEdge(t.Id, edge)) continue;
            var a = points[edge]; var b = points[(edge + 1) % 3];
            Consider([start, start, end], [a, b, b], (uint)(1 + 2 * edge));
            Consider([start, end, end], [a, b, a], (uint)(2 + 2 * edge));
        }
        if (selected is null) throw new RigidBodyException("MESH_CAPSULE_WITNESS");
        var chosen = selected.Value; var d = chosen.Difference; long depth = checked(leaf.Dimensions.XRaw + Length(d));
        var n = selectedNormal;
        return [Contact(leaf, collider.Id, Feature(2, (1u << 12) | selectedCode << 4 | chosen.T.Location, t.Id),
            chosen.Axis.Rounded + n * Fix64.FromRaw(leaf.Dimensions.XRaw), chosen.Triangle.Rounded, n, -depth)];
    }

    private static RigidContact[] BoxTriangle(Box box, RigidStaticMeshCollider collider, RigidMeshTriangle t)
    {
        var winding = Winding(t);
        if (collider.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && SignedSide(t, box.Leaf.Position) < 0) return [];
        PhysicsVector3[] vertices = [t.A, t.B, t.C]; var best = new Sat(-1, default, long.MinValue);
        // Fixed triangle-normal, box X/Y/Z, edge0xX/Y/Z ... edge2xZ order.
        for (int index = 0; index < 13; index++)
        {
            PhysicsVector3 axis;
            if (index == 0) axis = winding;
            else if (index < 4) axis = Normalize(box.Axis(index - 1));
            else { int pair = index - 4, edge = pair / 3; if (!CrossUnit(vertices[(edge + 1) % 3] - vertices[edge], box.Axis(pair % 3), out axis)) continue; }
            long minimum = long.MaxValue, maximum = long.MinValue;
            foreach (var vertex in vertices) { long p = Dot(vertex - box.Leaf.Position, axis); minimum = Math.Min(minimum, p); maximum = Math.Max(maximum, p); }
            long radius = BoxRadius(box, axis), positive = checked(minimum - radius), negative = checked(-maximum - radius);
            bool towardPositive = positive > negative;
            // Exact centre-side ties select the triangle's authored front side.
            if (positive == negative) towardPositive = Dot(axis, winding) < 0;
            long gap = Math.Max(positive, negative); var normal = towardPositive ? axis : -axis;
            if (gap > Skin) return [];
            // These axes still reject separation; internal seams cannot become
            // the shallowest artificial side wall in an otherwise flat floor.
            bool seam = index >= 4 && collider.Mesh.InternalEdge(t.Id, (index - 4) / 3);
            if (index is >= 1 and < 4) seam = SupportInternal(collider.Mesh, t.Id, vertices, normal);
            if (!seam && gap > best.Gap) best = new(index, normal, gap);
        }
        if (best.Index == 0) return TriangleFace(box, collider, t, best);
        if (best.Index < 4) return BoxFace(box, collider, t, best);
        return BoxEdge(box, collider, t, best);
    }
    private static RigidContact[] TriangleFace(Box box, RigidStaticMeshCollider collider, RigidMeshTriangle t, Sat sat)
    {
        int selected = 0; long largest = Math.Abs(Dot(sat.Normal, box.Axis(0)));
        for (int i = 1; i < 3; i++) { long value = Math.Abs(Dot(sat.Normal, box.Axis(i))); if (value > largest) { largest = value; selected = i; } }
        int sign = Dot(sat.Normal, box.Axis(selected)) < 0 ? -1 : 1;
        var others = OtherAxes(selected); int baseBits = sign > 0 ? 1 << selected : 0;
        int[] corners = [baseBits, baseBits | 1 << others.A, baseBits | 1 << others.A | 1 << others.B, baseBits | 1 << others.B];
        var polygon = corners.Select(bits => new ClipVertex(box.Vertex(bits), (byte)(1 << bits), 0)).ToList();
        PhysicsVector3[] triangle = [t.A, t.B, t.C]; var winding = Winding(t);
        for (int edge = 0; edge < 3 && polygon.Count != 0; edge++)
        {
            CrossUnit(triangle[(edge + 1) % 3] - triangle[edge], winding, out var outward);
            polygon = Clip(polygon, triangle[edge], outward, edge);
        }
        var contacts = new List<RigidContact>(); var gaps = new List<long>();
        foreach (var vertex in polygon)
        {
            long gap = Dot(t.A - vertex.Point, sat.Normal); if (gap > Skin) continue;
            var surface = vertex.Point + sat.Normal * Fix64.FromRaw(gap);
            uint code = (uint)(selected * 2 + (sign > 0 ? 1 : 0)) << 14 | (uint)vertex.VertexMask << 6 | vertex.PlaneMask;
            contacts.Add(Contact(box.Leaf, collider.Id, Feature(3, code, t.Id), vertex.Point, surface, sat.Normal, gap));
            gaps.Add(gap);
        }
        return EqualDepthFace(contacts, gaps);
    }
    private static RigidContact[] BoxFace(Box box, RigidStaticMeshCollider collider, RigidMeshTriangle t, Sat sat)
    {
        int selected = sat.Index - 1, sign = Dot(sat.Normal, box.Axis(selected)) < 0 ? -1 : 1;
        var center = box.Leaf.Position + box.Axis(selected) * Fix64.FromRaw(sign * box.Extent(selected));
        var polygon = new List<ClipVertex> { new(t.A, 1, 0), new(t.B, 2, 0), new(t.C, 4, 0) };
        var others = OtherAxes(selected); int[] axes = [others.A, others.A, others.B, others.B];
        for (int side = 0; side < 4 && polygon.Count != 0; side++)
        {
            int direction = (side & 1) == 0 ? -1 : 1; var normal = Normalize(box.Axis(axes[side])) * Fix64.FromInt64(direction);
            polygon = Clip(polygon, center + box.Axis(axes[side]) * Fix64.FromRaw(direction * box.Extent(axes[side])), normal, side);
        }
        var contacts = new List<RigidContact>(); var gaps = new List<long>();
        foreach (var vertex in polygon)
        {
            long gap = Dot(vertex.Point - center, sat.Normal); if (gap > Skin) continue;
            var boxWitness = vertex.Point - sat.Normal * Fix64.FromRaw(gap);
            uint code = (1u << 20) | (uint)(selected * 2 + (sign > 0 ? 1 : 0)) << 14 | (uint)vertex.VertexMask << 6 | vertex.PlaneMask;
            contacts.Add(Contact(box.Leaf, collider.Id, Feature(3, code, t.Id), boxWitness, vertex.Point, sat.Normal, gap));
            gaps.Add(gap);
        }
        return EqualDepthFace(contacts, gaps);
    }
    private static RigidContact[] BoxEdge(Box box, RigidStaticMeshCollider collider, RigidMeshTriangle t, Sat sat)
    {
        int pair = sat.Index - 4, boxAxis = pair % 3;
        long[] coordinate = [0, 0, 0]; int signs = 0;
        for (int i = 0; i < 3; i++) if (i != boxAxis)
        {
            long dot = Dot(sat.Normal, box.Axis(i)); coordinate[i] = dot > 0 ? box.Extent(i) : dot < 0 ? -box.Extent(i) : 0;
            if (dot > 0) signs |= 1 << i;
        }
        coordinate[boxAxis] = -box.Extent(boxAxis); var start = box.Leaf.Position + box.Rotation.Transform(new(coordinate[0], coordinate[1], coordinate[2]));
        coordinate[boxAxis] = box.Extent(boxAxis); var end = box.Leaf.Position + box.Rotation.Transform(new(coordinate[0], coordinate[1], coordinate[2]));
        PhysicsVector3[] vertices = [t.A, t.B, t.C]; long minimum = vertices.Min(v => Dot(v, sat.Normal));
        var support = vertices.Where(v => Dot(v, sat.Normal) == minimum).ToArray();
        PhysicsVector3 a = support[0], b = support.Length == 2 ? support[1] : support[0];
        if (support.Length == 3) a = b = new(Round((BigInteger)t.A.XRaw + t.B.XRaw + t.C.XRaw, 3), Round((BigInteger)t.A.YRaw + t.B.YRaw + t.C.YRaw, 3), Round((BigInteger)t.A.ZRaw + t.B.ZRaw + t.C.ZRaw, 3));
        var parameters = SegmentParameters(start, end, a, b); var p = At(start, end, parameters.A).Rounded; var q = At(a, b, parameters.B).Rounded;
        uint code = (2u << 19) | (uint)pair << 10 | (uint)signs << 6 | parameters.A.Location << 2 | parameters.B.Location;
        return [Contact(box.Leaf, collider.Id, Feature(3, code, t.Id), p, q, sat.Normal, sat.Gap)];
    }

    private static List<Pair> SegmentTriangle(PhysicsVector3 start, PhysicsVector3 end, RigidMeshTriangle t)
    {
        var candidates = new List<Pair>();
        void Endpoint(PhysicsVector3 p, Fraction parameter) { var bary = ClosestTriangle(p, t.A, t.B, t.C); candidates.Add(new(parameter, Integer(p), BaryPoint(t.A, t.B, t.C, bary), bary.Region)); }
        Endpoint(start, Fraction.Zero); Endpoint(end, Fraction.One);
        PhysicsVector3[] vertices = [t.A, t.B, t.C];
        for (int edge = 0; edge < 3; edge++)
        {
            var pair = SegmentParameters(start, end, vertices[edge], vertices[(edge + 1) % 3]);
            uint region = pair.B.Location == 0 ? (uint)edge : pair.B.Location == 1 ? (uint)((edge + 1) % 3) : (uint)(3 + edge);
            candidates.Add(new(pair.A, At(start, end, pair.A), At(vertices[edge], vertices[(edge + 1) % 3], pair.B), region));
        }
        var n = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A); BigInteger first = RawSide(n, start - t.A), last = RawSide(n, end - t.A);
        if (first != last)
        {
            var parameter = Fraction.Make(first, first - last);
            if (parameter.CompareTo(Fraction.Zero) >= 0 && parameter.CompareTo(Fraction.One) <= 0)
            {
                var p = At(start, end, parameter);
                if (InsideTriangle(p, t, n)) candidates.Add(new(parameter, p, p, 6));
            }
        }
        else
        {
            // Parallel segments can attain a continuum of closest face points.
            // Clip their face projections, preserving its two extreme witnesses.
            Fraction lo = Fraction.Zero, hi = Fraction.One; bool valid = true;
            for (int edge = 0; edge < 3 && valid; edge++)
            {
                var e = vertices[(edge + 1) % 3] - vertices[edge];
                BigInteger a = EdgeSide(e, start - vertices[edge], n), b = EdgeSide(e, end - vertices[edge], n);
                if (a < 0 && b < 0) { valid = false; break; }
                if (a < 0) { var cut = Fraction.Make(a, a - b); if (cut.CompareTo(lo) > 0) lo = cut; }
                if (b < 0) { var cut = Fraction.Make(a, a - b); if (cut.CompareTo(hi) < 0) hi = cut; }
                if (lo.CompareTo(hi) > 0) valid = false;
            }
            if (valid)
            {
                BigInteger square = n.X * n.X + n.Y * n.Y + n.Z * n.Z;
                foreach (var parameter in lo.CompareTo(hi) == 0 ? new[] { lo } : new[] { lo, hi })
                {
                    var p = At(start, end, parameter); BigInteger side = n.X * (p.X - t.A.XRaw * p.D) + n.Y * (p.Y - t.A.YRaw * p.D) + n.Z * (p.Z - t.A.ZRaw * p.D);
                    var q = new RationalPoint(p.X * square - n.X * side, p.Y * square - n.Y * side, p.Z * square - n.Z * side, p.D * square);
                    candidates.Add(new(parameter, p, q, 6));
                }
            }
        }
        var best = candidates[0].Difference;
        foreach (var candidate in candidates) if (CompareDistance(candidate.Difference, best) < 0) best = candidate.Difference;
        var minima = candidates.Where(c => CompareDistance(c.Difference, best) == 0).ToArray();
        var faces = minima.Where(c => c.Region == 6).ToArray(); if (faces.Length != 0) minima = faces;
        var ordered = minima.OrderBy(c => c.T).ThenBy(c => c.Region).ToArray(); var result = new List<Pair> { ordered[0] };
        if (ordered.Length > 1 && ordered[^1].Axis.Rounded != ordered[0].Axis.Rounded) result.Add(ordered[^1]); return result;
    }
    private static Bary ClosestTriangle(PhysicsVector3 p, PhysicsVector3 a, PhysicsVector3 b, PhysicsVector3 c)
    {
        var ab = b - a; var ac = c - a; var ap = p - a; var bp = p - b; var cp = p - c;
        BigInteger d1 = ExactDot(ab, ap), d2 = ExactDot(ac, ap); if (d1 <= 0 && d2 <= 0) return new(1, 0, 0, 1, 0);
        BigInteger d3 = ExactDot(ab, bp), d4 = ExactDot(ac, bp); if (d3 >= 0 && d4 <= d3) return new(0, 1, 0, 1, 1);
        BigInteger vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return new(-d3, d1, 0, d1 - d3, 3);
        BigInteger d5 = ExactDot(ab, cp), d6 = ExactDot(ac, cp); if (d6 >= 0 && d5 <= d6) return new(0, 0, 1, 1, 2);
        BigInteger vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return new(-d6, 0, d2, d2 - d6, 5);
        BigInteger va = d3 * d6 - d5 * d4; if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return new(0, d5 - d6, d4 - d3, d4 - d3 + d5 - d6, 4);
        BigInteger denominator = va + vb + vc; if (denominator <= 0) throw new RigidBodyException("MESH_GEOMETRY"); return new(va, vb, vc, denominator, 6);
    }
    private static (Fraction A, Fraction B) SegmentParameters(PhysicsVector3 p, PhysicsVector3 pEnd, PhysicsVector3 q, PhysicsVector3 qEnd)
    {
        var d = pEnd - p; var e = qEnd - q; var r = p - q;
        BigInteger dd = ExactDot(d, d), ee = ExactDot(e, e), de = ExactDot(d, e), dr = ExactDot(d, r), er = ExactDot(e, r);
        if (dd == 0 && ee == 0) return (Fraction.Zero, Fraction.Zero);
        if (dd == 0) return (Fraction.Zero, Fraction.Make(er, ee).Clamp());
        if (ee == 0) return (Fraction.Make(-dr, dd).Clamp(), Fraction.Zero);
        BigInteger determinant = dd * ee - de * de;
        var s = determinant > 0 ? Fraction.Make(de * er - dr * ee, determinant).Clamp() : Fraction.Zero;
        var t = Fraction.Make(de * s.N + er * s.D, ee * s.D);
        if (t.N < 0) { t = Fraction.Zero; s = Fraction.Make(-dr, dd).Clamp(); }
        else if (t.N > t.D) { t = Fraction.One; s = Fraction.Make(de - dr, dd).Clamp(); }
        return (s, t);
    }
    private static Fraction PointParameter(RationalPoint p, PhysicsVector3 start, PhysicsVector3 end)
    {
        var d = end - start; BigInteger square = ExactDot(d, d); if (square == 0) return Fraction.Zero;
        return Fraction.Make(d.XRaw * (p.X - start.XRaw * p.D) + d.YRaw * (p.Y - start.YRaw * p.D) + d.ZRaw * (p.Z - start.ZRaw * p.D), square * p.D).Clamp();
    }
    private static bool InsideTriangle(RationalPoint p, RigidMeshTriangle t, (BigInteger X, BigInteger Y, BigInteger Z) n)
    {
        PhysicsVector3[] vertices = [t.A, t.B, t.C];
        for (int edge = 0; edge < 3; edge++)
        {
            var e = vertices[(edge + 1) % 3] - vertices[edge]; var a = vertices[edge];
            BigInteger x = p.X - a.XRaw * p.D, y = p.Y - a.YRaw * p.D, z = p.Z - a.ZRaw * p.D;
            if ((e.YRaw * z - e.ZRaw * y) * n.X + (e.ZRaw * x - e.XRaw * z) * n.Y + (e.XRaw * y - e.YRaw * x) * n.Z < 0) return false;
        }
        return true;
    }
    private static BigInteger EdgeSide(PhysicsVector3 edge, PhysicsVector3 p, (BigInteger X, BigInteger Y, BigInteger Z) n)
    { var cross = RigidStaticMesh.Cross(edge, p); return cross.X * n.X + cross.Y * n.Y + cross.Z * n.Z; }
    private static BigInteger RawSide((BigInteger X, BigInteger Y, BigInteger Z) n, PhysicsVector3 p) => n.X * p.XRaw + n.Y * p.YRaw + n.Z * p.ZRaw;
    private static BigInteger SignedSide(RigidMeshTriangle t, PhysicsVector3 p) => RawSide(RigidStaticMesh.Cross(t.B - t.A, t.C - t.A), p - t.A);
    private static BigInteger SignedSide(RigidMeshTriangle t, RationalPoint p)
    { var n = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A); return n.X * (p.X - t.A.XRaw * p.D) + n.Y * (p.Y - t.A.YRaw * p.D) + n.Z * (p.Z - t.A.ZRaw * p.D); }
    private static bool InternalFeature(RigidStaticMesh mesh, uint id, uint region) => region switch
    {
        3 => mesh.InternalEdge(id, 0), 4 => mesh.InternalEdge(id, 1), 5 => mesh.InternalEdge(id, 2),
        0 => mesh.InternalEdge(id, 2) && mesh.InternalEdge(id, 0), 1 => mesh.InternalEdge(id, 0) && mesh.InternalEdge(id, 1),
        2 => mesh.InternalEdge(id, 1) && mesh.InternalEdge(id, 2), _ => false
    };
    private static bool SupportInternal(RigidStaticMesh mesh, uint id, PhysicsVector3[] vertices, PhysicsVector3 normal)
    {
        long minimum = vertices.Min(v => Dot(v, normal)); var selected = Enumerable.Range(0, 3).Where(i => Dot(vertices[i], normal) == minimum).ToArray();
        if (selected.Length == 1) return InternalFeature(mesh, id, (uint)selected[0]);
        if (selected.Length != 2) return false;
        int a = selected[0], b = selected[1], edge = a == 0 && b == 2 ? 2 : a; return mesh.InternalEdge(id, edge);
    }
    private static List<ClipVertex> Clip(List<ClipVertex> input, PhysicsVector3 planePoint, PhysicsVector3 normal, int plane)
    {
        var output = new List<ClipVertex>(); var previous = input[^1]; BigInteger previousDistance = ExactDot(previous.Point - planePoint, normal);
        foreach (var current in input)
        {
            BigInteger distance = ExactDot(current.Point - planePoint, normal); bool before = previousDistance <= 0, inside = distance <= 0;
            if (before != inside)
            {
                var fraction = Fraction.Make(previousDistance, previousDistance - distance);
                output.Add(new(At(previous.Point, current.Point, fraction).Rounded, (byte)(previous.VertexMask | current.VertexMask), (byte)((previous.PlaneMask & current.PlaneMask) | 1 << plane)));
            }
            if (inside) output.Add(distance == 0 ? current with { PlaneMask = (byte)(current.PlaneMask | 1 << plane) } : current);
            previous = current; previousDistance = distance;
        }
        return output;
    }
    private static RigidContact[] Unique(List<RigidContact> contacts) => contacts.OrderBy(c => c.FeatureId).DistinctBy(c => c.Point).ToArray();
    private static RigidContact[] EqualDepthFace(List<RigidContact> contacts, List<long> gaps)
    {
        var points = Unique(contacts);
        if (points.Length > 1 && gaps.All(g => g == gaps[0]))
        {
            // Preserve clipping's cyclic order for exact signed-area integration.
            // An unweighted vertex mean biases an asymmetrically clipped face:
            // reactions of its two triangle partitions can then share one side
            // of the COM. Area centroids retain the face's geometric balance.
            var polygon = contacts.DistinctBy(c => c.Point).ToArray(); var origin = polygon[0].Point;
            var normal = polygon[0].Normal; int axis = 0;
            for (int i = 1; i < 3; i++) if (Math.Abs(Component(normal, i)) > Math.Abs(Component(normal, axis))) axis = i;
            BigInteger x = 0, y = 0, z = 0, area = 0; ulong provenance = 0;
            foreach (var p in points) provenance |= p.FeatureId;
            for (int i = 1; i + 1 < polygon.Length; i++)
            {
                var a = polygon[i].Point; var b = polygon[i + 1].Point; var cross = RigidStaticMesh.Cross(a - origin, b - origin);
                BigInteger weight = axis == 0 ? cross.X : axis == 1 ? cross.Y : cross.Z;
                area += weight; x += weight * ((BigInteger)origin.XRaw + a.XRaw + b.XRaw);
                y += weight * ((BigInteger)origin.YRaw + a.YRaw + b.YRaw); z += weight * ((BigInteger)origin.ZRaw + a.ZRaw + b.ZRaw);
            }
            PhysicsVector3 center;
            if (area != 0)
            {
                if (area < 0) { area = -area; x = -x; y = -y; z = -z; }
                center = new(Round(x, 3 * area), Round(y, 3 * area), Round(z, 3 * area));
            }
            else
            {
                int first = 0, last = 1; BigInteger largest = -1;
                for (int i = 0; i < points.Length; i++) for (int j = i + 1; j < points.Length; j++)
                { var d = points[j].Point - points[i].Point; var square = ExactDot(d, d); if (square > largest) { largest = square; first = i; last = j; } }
                center = new(Round((BigInteger)points[first].Point.XRaw + points[last].Point.XRaw, 2), Round((BigInteger)points[first].Point.YRaw + points[last].Point.YRaw, 2), Round((BigInteger)points[first].Point.ZRaw + points[last].Point.ZRaw, 2));
            }
            return [points[0] with { Point = center, FeatureId = provenance | (1UL << 51) }];
        }
        return Reduce(contacts);
    }
    private static RigidContact[] Reduce(List<RigidContact> contacts)
    {
        var remaining = Unique(contacts).ToList(); if (remaining.Count <= 4) return remaining.ToArray();
        var selected = new List<RigidContact>(4); var deepest = remaining.OrderByDescending(c => c.PenetrationRaw).ThenBy(c => c.FeatureId).First(); selected.Add(deepest); remaining.Remove(deepest);
        while (selected.Count < 4)
        {
            int winner = 0; BigInteger largest = -1;
            for (int i = 0; i < remaining.Count; i++)
            {
                BigInteger minimum = selected.Min(c => ExactDot(remaining[i].Point - c.Point, remaining[i].Point - c.Point));
                if (minimum > largest) { largest = minimum; winner = i; }
            }
            selected.Add(remaining[winner]); remaining.RemoveAt(winner);
        }
        return selected.OrderBy(c => c.FeatureId).ToArray();
    }
    private static RigidContact Contact(Leaf leaf, uint mesh, ulong feature, PhysicsVector3 bodyPoint, PhysicsVector3 trianglePoint, PhysicsVector3 normal, long gap)
        => new(leaf.Body, mesh, feature, new(Round((BigInteger)bodyPoint.XRaw + trianglePoint.XRaw, 2), Round((BigInteger)bodyPoint.YRaw + trianglePoint.YRaw, 2), Round((BigInteger)bodyPoint.ZRaw + trianglePoint.ZRaw, 2)), normal, gap < 0 ? checked(-gap) : 0, leaf.Child, 0);
    private static ulong Feature(uint kind, uint code, uint triangle) => FeaturePrefix | (ulong)kind << 53 | (ulong)code << 32 | triangle;
    private static PhysicsVector3 Winding(RigidMeshTriangle t) { var c = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A); return Unit(c.X, c.Y, c.Z); }
    private static PhysicsVector3 SideNormal(RigidMeshTriangle t, PhysicsVector3 p, PhysicsVector3 winding) => SignedSide(t, p) < 0 ? winding : -winding;
    private static bool PlaneNormal(PhysicsVector3 n, PhysicsVector3 winding) => Math.Abs(Dot(n, winding)) >= S - 8;
    private static PhysicsVector3 Normalize(PhysicsVector3 v) => Unit(v.XRaw, v.YRaw, v.ZRaw);
    private static bool CrossUnit(PhysicsVector3 a, PhysicsVector3 b, out PhysicsVector3 normal)
    { var c = RigidStaticMesh.Cross(a, b); if (c.X == 0 && c.Y == 0 && c.Z == 0) { normal = default; return false; } normal = Unit(c.X, c.Y, c.Z); return true; }
    private static PhysicsVector3 Unit(BigInteger x, BigInteger y, BigInteger z)
    {
        BigInteger maximum = BigInteger.Max(BigInteger.Abs(x), BigInteger.Max(BigInteger.Abs(y), BigInteger.Abs(z))); if (maximum == 0) throw new RigidBodyException("MESH_CONTACT_NORMAL");
        var scaled = new PhysicsVector3(Round(x * S, maximum), Round(y * S, maximum), Round(z * S, maximum)); var result = scaled / Fix64.FromRaw(scaled.LengthRaw());
        if (Int128.Abs((Int128)Dot(result, result) - S) > 8) throw new RigidBodyException("MESH_CONTACT_NORMAL"); return result;
    }
    private static long BoxRadius(Box box, PhysicsVector3 axis) => Round((BigInteger)Math.Abs(Dot(axis, box.Axis(0))) * box.Extent(0) + (BigInteger)Math.Abs(Dot(axis, box.Axis(1))) * box.Extent(1) + (BigInteger)Math.Abs(Dot(axis, box.Axis(2))) * box.Extent(2), S);
    private static long Length(RationalPoint p)
    {
        BigInteger square = p.Square, floor = SqrtFloor(square) / p.D;
        BigInteger difference = 4 * square - p.D * p.D * (2 * floor + 1) * (2 * floor + 1);
        if (difference > 0 || difference == 0 && !floor.IsEven) floor++; return checked((long)floor);
    }
    private static BigInteger SqrtFloor(BigInteger value)
    {
        if (value == 0) return 0; var x = BigInteger.One << checked((int)((value.GetBitLength() + 1) / 2));
        while (true) { var next = (x + value / x) / 2; if (next >= x) return x; x = next; }
    }
    private static int CompareDistance(RationalPoint a, RationalPoint b) => (a.Square * b.D * b.D).CompareTo(b.Square * a.D * a.D);
    private static RationalPoint Integer(PhysicsVector3 p) => new(p.XRaw, p.YRaw, p.ZRaw, 1);
    private static RationalPoint At(PhysicsVector3 a, PhysicsVector3 b, Fraction t) => new(a.XRaw * t.D + ((BigInteger)b.XRaw - a.XRaw) * t.N, a.YRaw * t.D + ((BigInteger)b.YRaw - a.YRaw) * t.N, a.ZRaw * t.D + ((BigInteger)b.ZRaw - a.ZRaw) * t.N, t.D);
    private static RationalPoint BaryPoint(PhysicsVector3 a, PhysicsVector3 b, PhysicsVector3 c, Bary bary) => new(a.XRaw * bary.A + b.XRaw * bary.B + c.XRaw * bary.C, a.YRaw * bary.A + b.YRaw * bary.B + c.YRaw * bary.C, a.ZRaw * bary.A + b.ZRaw * bary.B + c.ZRaw * bary.C, bary.D);
    private static RationalPoint Subtract(RationalPoint a, RationalPoint b) => new(a.X * b.D - b.X * a.D, a.Y * b.D - b.Y * a.D, a.Z * b.D - b.Z * a.D, a.D * b.D);
    private static long Dot(PhysicsVector3 a, PhysicsVector3 b) => PhysicsVector3.Dot(a, b).Raw;
    private static BigInteger ExactDot(PhysicsVector3 a, PhysicsVector3 b) => RigidStaticMesh.ExactDot(a, b);
    private static long Component(PhysicsVector3 v, int axis) => RigidStaticMesh.Component(v, axis);
    private static long Round(BigInteger n, BigInteger d) => RigidShapeGeometry.Round(n, d);
    private static BigInteger Ceiling(BigInteger n, BigInteger d) => BigInteger.DivRem(n, d, out var remainder) + (remainder > 0 ? 1 : 0);
    private static (int A, int B) OtherAxes(int axis) => axis switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };
}
