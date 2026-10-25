using System.Numerics;
using System.Threading;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public enum RigidGeometryKind : uint { Sphere = 1, Box = 2, Capsule = 3, Compound = 4, ConvexHull = 5 }
public readonly record struct RigidShapeChild(uint Id, RigidGeometry Geometry, PhysicsVector3 LocalPosition,
    PhysicsQuaternion LocalOrientation, long WeightRaw);

/// <summary>Owned immutable primitive/flat-compound geometry, with cached unit-mass tensors.</summary>
public sealed class RigidGeometry : IEquatable<RigidGeometry>
{
    public const string ContractId = "physics-owned-capsule-flatcompound-centroid64-q32.32-v2";
    private const long S = Fix64.Scale;
    private readonly RigidShapeChild[] _children;
    private sealed record InverseInertiaMemo(long MassRaw, PhysicsMatrix3 Tensor);
    private InverseInertiaMemo? _inverseInertiaMemo;
    private sealed record OrientationMatrixMemo(PhysicsQuaternion Orientation, PhysicsMatrix3 Matrix);
    private OrientationMatrixMemo? _orientationMatrixMemo;
    public RigidGeometryKind ShapeKind { get; }
    public PhysicsVector3 Dimensions { get; }
    public RigidConvexHull? Hull { get; }
    /// <summary>True for a single hull or a flat compound with at least one hull child.</summary>
    public bool ContainsConvexHull => Hull is not null || _children.Any(c=>c.Geometry.Hull is not null);
    public RigidShapeChild[] Children => (RigidShapeChild[])_children.Clone();
    internal ReadOnlySpan<RigidShapeChild> ChildSpan => _children;
    public PhysicsMatrix3 UnitInertia { get; }
    public PhysicsMatrix3 UnitInverseInertia { get; }

    internal PhysicsMatrix3 InverseInertiaForMass(long massRaw)
    {
        // Geometry is immutable and may be shared by independent World owners.
        // Publish one complete successful result; it is not a Body validation receipt.
        var memo = Volatile.Read(ref _inverseInertiaMemo);
        if (memo is not null && memo.MassRaw == massRaw) return memo.Tensor;
        var tensor = RigidShapeMassProperties.ScaleInverseInertia(this, massRaw);
        Volatile.Write(ref _inverseInertiaMemo, new InverseInertiaMemo(massRaw, tensor));
        return tensor;
    }

    internal PhysicsMatrix3 MatrixForOrientation(PhysicsQuaternion orientation)
    {
        // An ordinary position phase owns bounded struct receipts. Replacing
        // its latest exact orientation needs no heap memo or shared write.
        // The matrix receipt never certifies any other Body state field.
        var phase = RigidSolverPreparationPolicy.Legacy ? null : RigidBodyValidationReceipt.Current;
        if (phase is not null)
        {
            if (phase.TryReadOrientationMatrix(this, orientation, out var held, out bool canRemember)) return held;
            if (canRemember)
            {
                var shared = Volatile.Read(ref _orientationMatrixMemo);
                var computed = shared is not null && shared.Orientation == orientation
                    ? shared.Matrix : orientation.ToMatrix3();
                phase.RememberOrientationMatrix(this, orientation, computed);
                return computed;
            }
        }

        // The complete raw quaternion is the key. A hit certifies only the
        // same successful ToMatrix3 calculation, never Body validation.
        var memo = Volatile.Read(ref _orientationMatrixMemo);
        if (memo is not null && memo.Orientation == orientation) return memo.Matrix;
        var matrix = orientation.ToMatrix3();
        Volatile.Write(ref _orientationMatrixMemo, new OrientationMatrixMemo(orientation, matrix));
        return matrix;
    }

    /// <summary>Preflight Sphere/Box/Capsule dimensions before constructing geometry or a Primitive mesh.
    /// Dimensions are Q32.32 metres: Sphere=(radius,0,0), Box=(halfX,halfY,halfZ), Capsule=(radius,halfSegment,0).
    /// Uses the constructor's unchanged checks and returns its first Code/Message; does not validate a body/world.</summary>
    public static RigidProfileValidation ValidatePrimitiveDimensions(RigidGeometryKind shapeKind, PhysicsVector3 dimensions)
    {
        try { RequirePrimitiveDimensions(shapeKind, dimensions); return new(true, null, null); }
        catch (RigidBodyException error) { return new(false, error.Code, error.Message); }
    }
    private static string DimensionDetail(RigidGeometryKind kind, PhysicsVector3 d) =>
        $"shape={kind}; dimensions metres=({Fix64.FromRaw(d.XRaw)},{Fix64.FromRaw(d.YRaw)},{Fix64.FromRaw(d.ZRaw)}); raw Q32.32=({d.XRaw},{d.YRaw},{d.ZRaw}); " +
        "Sphere: radius X=0.125..4, Y=Z=0; Box: half extents X/Y/Z=0.125..4; Capsule: radius X=0.125..4, half-segment Y=0..4, Z=0; units=metres; primitive children=0";
    private static void RequirePrimitiveDimensions(RigidGeometryKind kind, PhysicsVector3 d)
    {
        bool Extent(long value) => value >= S / 8 && value <= 4 * S;
        if (!Extent(d.XRaw)
            || kind == RigidGeometryKind.Sphere && (d.YRaw != 0 || d.ZRaw != 0)
            || kind == RigidGeometryKind.Box && (!Extent(d.YRaw) || !Extent(d.ZRaw))
            || kind == RigidGeometryKind.Capsule && (d.YRaw < 0 || d.YRaw > 4 * S || d.ZRaw != 0)
            || kind is not (RigidGeometryKind.Sphere or RigidGeometryKind.Box or RigidGeometryKind.Capsule))
            throw new RigidBodyException("SHAPE_DIMENSIONS", DimensionDetail(kind, d));
    }

    public RigidGeometry(RigidGeometryKind shapeKind, PhysicsVector3 dimensions, IEnumerable<RigidShapeChild>? children = null)
    {
        ShapeKind = shapeKind; Dimensions = dimensions;
        _children = (children ?? []).Take(9).OrderBy(c => c.Id).ToArray();
        if (shapeKind != RigidGeometryKind.Compound)
        {
            RequirePrimitiveDimensions(shapeKind, dimensions);
            if (_children.Length != 0)
                throw new RigidBodyException("SHAPE_DIMENSIONS", DimensionDetail(shapeKind, dimensions) + $"; primitive children={_children.Length}, required=0");
        }
        else
        {
            if (dimensions != default || _children.Length is < 1 or > 8) throw new RigidBodyException("SHAPE_CHILD_COUNT");
            BigInteger weight = 0, x = 0, y = 0, z = 0; uint previous = 0;
            for (int i = 0; i < _children.Length; i++)
            {
                var child = _children[i];
                if (child.Id <= previous || child.Geometry is null || child.Geometry.ShapeKind == RigidGeometryKind.Compound)
                    throw new RigidBodyException("SHAPE_CHILD_ID_KIND");
                previous = child.Id;
                if (child.WeightRaw < S / 8 || child.WeightRaw > 8 * S) throw new RigidBodyException("SHAPE_WEIGHT");
                DynamicsMath.Bound(child.LocalPosition, 8 * S);
                try { child = child with { LocalOrientation = child.LocalOrientation.Canonicalize() }; _ = child.LocalOrientation.ToMatrix3(); }
                catch (ArgumentException) { throw new RigidBodyException("SHAPE_CHILD_ORIENTATION"); }
                catch (OverflowException) { throw new RigidBodyException("SHAPE_CHILD_ORIENTATION"); }
                _children[i] = child;
                long radius = RigidShapeGeometry.BoundingRadiusRaw(child.Geometry);
                if ((Int128)RigidShapeGeometry.LengthCeiling(child.LocalPosition) + radius > 16 * S)
                    throw new RigidBodyException("SHAPE_RADIAL_BOUNDS");
                weight += child.WeightRaw;
                x += (BigInteger)child.WeightRaw * child.LocalPosition.XRaw;
                y += (BigInteger)child.WeightRaw * child.LocalPosition.YRaw;
                z += (BigInteger)child.WeightRaw * child.LocalPosition.ZRaw;
            }
            // The authored root remains the COM origin. Only the explicitly
            // bounded quantization residual is snapped; child poses stay owned.
            if (BigInteger.Abs(RigidShapeGeometry.Round(x, weight)) > 64 || BigInteger.Abs(RigidShapeGeometry.Round(y, weight)) > 64
                || BigInteger.Abs(RigidShapeGeometry.Round(z, weight)) > 64) throw new RigidBodyException("SHAPE_CENTROID");
            var bounds = RigidShapeGeometry.BoundsAuthoring(this);
            if (bounds.Min.XRaw < -16 * S || bounds.Min.YRaw < -16 * S || bounds.Min.ZRaw < -16 * S
                || bounds.Max.XRaw > 16 * S || bounds.Max.YRaw > 16 * S || bounds.Max.ZRaw > 16 * S)
                throw new RigidBodyException("SHAPE_LOCAL_BOUNDS");
        }
        UnitInertia = RigidShapeMassProperties.ComputeUnitInertia(this);
        UnitInverseInertia = RigidShapeMassProperties.Inverse(UnitInertia);
    }

    private RigidGeometry(RigidConvexHull hull)
    {
        ArgumentNullException.ThrowIfNull(hull); ShapeKind=RigidGeometryKind.ConvexHull; Dimensions=default; Hull=hull; _children=[];
        UnitInertia=hull.UnitInertia; UnitInverseInertia=RigidShapeMassProperties.Inverse(UnitInertia);
    }
    public static RigidGeometry ConvexHull(RigidConvexHull hull) => new(hull);
    public static RigidGeometry Sphere(long radiusRaw) => new(RigidGeometryKind.Sphere, new(radiusRaw, 0, 0));
    public static RigidGeometry Box(PhysicsVector3 halfExtents) => new(RigidGeometryKind.Box, halfExtents);
    public static RigidGeometry Capsule(long radiusRaw, long halfSegmentRaw) => new(RigidGeometryKind.Capsule, new(radiusRaw, halfSegmentRaw, 0));
    public static RigidGeometry Compound(IEnumerable<RigidShapeChild> children)
    { ArgumentNullException.ThrowIfNull(children); return new(RigidGeometryKind.Compound, default, children); }

    public bool Equals(RigidGeometry? other) => ReferenceEquals(this, other) || other is not null && ShapeKind == other.ShapeKind
        && Dimensions == other.Dimensions && Equals(Hull,other.Hull) && _children.AsSpan().SequenceEqual(other._children);
    public override bool Equals(object? obj) => obj is RigidGeometry geometry && Equals(geometry);
    public override int GetHashCode()
    {
        // Hashes are not simulation IDs. A fixed integer combination nevertheless
        // avoids runtime-randomized object hashing for structural authoring values.
        uint hash = 2166136261;
        void Add(long value) { unchecked { hash = (hash ^ (uint)value) * 16777619; hash = (hash ^ (uint)(value >> 32)) * 16777619; } }
        Add((long)ShapeKind); if(Hull is not null) Add(Hull.GetHashCode()); Add(Dimensions.XRaw); Add(Dimensions.YRaw); Add(Dimensions.ZRaw);
        foreach (var c in _children)
        {
            Add(c.Id); Add(c.Geometry.GetHashCode()); Add(c.LocalPosition.XRaw); Add(c.LocalPosition.YRaw); Add(c.LocalPosition.ZRaw);
            Add(c.LocalOrientation.XRaw); Add(c.LocalOrientation.YRaw); Add(c.LocalOrientation.ZRaw); Add(c.LocalOrientation.WRaw); Add(c.WeightRaw);
        }
        return unchecked((int)hash);
    }
}

public static class RigidShapeGeometry
{
    private const long S = Fix64.Scale;
    public static PhysicsAabb BoundsAuthoring(RigidGeometry geometry)
    { ArgumentNullException.ThrowIfNull(geometry); return TransformedBounds(geometry, default, PhysicsQuaternion.Identity); }

    internal static PhysicsAabb TransformedBounds(RigidGeometry geometry, PhysicsVector3 position, PhysicsQuaternion orientation)
    {
        var r = RigidSolverPreparationPolicy.Legacy ? orientation.ToMatrix3() : geometry.MatrixForOrientation(orientation);
        if (geometry.ShapeKind == RigidGeometryKind.Compound)
        {
            bool first = true; PhysicsAabb bound = default;
            foreach (var child in geometry.ChildSpan)
            {
                var q = orientation * child.LocalOrientation;
                if (!q.TryNormalize(out q)) throw new RigidBodyException("SHAPE_CHILD_ORIENTATION");
                var current = TransformedBounds(child.Geometry, position + r.Transform(child.LocalPosition), q.Canonicalize());
                bound = first ? current : Union(bound, current); first = false;
            }
            return bound;
        }
        if(geometry.Hull is {} hull)
        {
            var points=hull.VertexData.Select(v=>position+r.Transform(v)).ToArray();
            // Matrix transform rounds once; reserve one raw outward for affine rounding.
            return new(new(points.Min(v=>v.XRaw)-1,points.Min(v=>v.YRaw)-1,points.Min(v=>v.ZRaw)-1),
                new(points.Max(v=>v.XRaw)+1,points.Max(v=>v.YRaw)+1,points.Max(v=>v.ZRaw)+1));
        }
        return RigidSolverPreparationPolicy.Legacy
            ? PrimitiveBounds(geometry.ShapeKind, geometry.Dimensions, position, orientation)
            : PrimitiveBounds(geometry.ShapeKind, geometry.Dimensions, position, r);
    }

    internal static PhysicsAabb PrimitiveBounds(RigidGeometryKind kind, PhysicsVector3 d, PhysicsVector3 position, PhysicsQuaternion orientation)
    {
        if(kind==RigidGeometryKind.ConvexHull)throw new RigidBodyException("HULL_GEOMETRY_REQUIRED");
        return PrimitiveBounds(kind, d, position, orientation.ToMatrix3());
    }

    private static PhysicsAabb PrimitiveBounds(RigidGeometryKind kind, PhysicsVector3 d, PhysicsVector3 position, PhysicsMatrix3 r)
    {
        PhysicsVector3 extent;
        if (kind == RigidGeometryKind.Sphere) extent = new(d.XRaw, d.XRaw, d.XRaw);
        else if (kind == RigidGeometryKind.Capsule)
            extent = new(checked(d.XRaw + ProductCeiling(Abs(r.M12Raw), d.YRaw)), checked(d.XRaw + ProductCeiling(Abs(r.M22Raw), d.YRaw)),
                checked(d.XRaw + ProductCeiling(Abs(r.M32Raw), d.YRaw)));
        else extent = new(RowExtent(r.M11Raw, r.M12Raw, r.M13Raw, d), RowExtent(r.M21Raw, r.M22Raw, r.M23Raw, d), RowExtent(r.M31Raw, r.M32Raw, r.M33Raw, d));
        return new(position - extent, position + extent);
    }

    internal static PhysicsAabb Union(PhysicsAabb a, PhysicsAabb b) => new(new(Math.Min(a.Min.XRaw, b.Min.XRaw), Math.Min(a.Min.YRaw, b.Min.YRaw), Math.Min(a.Min.ZRaw, b.Min.ZRaw)),
        new(Math.Max(a.Max.XRaw, b.Max.XRaw), Math.Max(a.Max.YRaw, b.Max.YRaw), Math.Max(a.Max.ZRaw, b.Max.ZRaw)));
    internal static long BoundingRadiusRaw(RigidGeometry geometry) => geometry.ShapeKind switch
    { RigidGeometryKind.Sphere => geometry.Dimensions.XRaw, RigidGeometryKind.Box => LengthCeiling(geometry.Dimensions),
        RigidGeometryKind.Capsule => checked(geometry.Dimensions.XRaw + geometry.Dimensions.YRaw), RigidGeometryKind.ConvexHull => geometry.Hull!.RadiusRaw, _ => throw new RigidBodyException("SHAPE_CHILD_KIND") };
    internal static long LengthCeiling(PhysicsVector3 vector)
    {
        UInt128 square = checked(checked((UInt128)((Int128)vector.XRaw * vector.XRaw) + (UInt128)((Int128)vector.YRaw * vector.YRaw))
            + (UInt128)((Int128)vector.ZRaw * vector.ZRaw));
        long root = PhysicsMath.SqrtNearest(square);
        return (UInt128)root * (UInt128)root < square ? checked(root + 1) : root;
    }
    private static long RowExtent(long x, long y, long z, PhysicsVector3 d)
    {
        Int128 sum = checked(checked((Int128)Abs(x) * d.XRaw + (Int128)Abs(y) * d.YRaw) + (Int128)Abs(z) * d.ZRaw);
        return checked((long)((sum + S - 1) / S));
    }
    private static long ProductCeiling(long a, long b) => checked((long)(((Int128)a * b + S - 1) / S));
    private static long Abs(long value) => value < 0 ? checked(-value) : value;
    internal static long Round(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0) throw new DivideByZeroException();
        var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var remainder);
        if (remainder > denominator - remainder || remainder == denominator - remainder && !q.IsEven) q++;
        return checked((long)(numerator.Sign < 0 ? -q : q));
    }
}
