namespace Engine.Physics.SoftStep;

/// <summary>
/// One shape of a <see cref="SoftCompoundShape"/>: the shape as in <see cref="SoftBodyDefinition"/> (box half extents; sphere
/// radius in HalfExtents.X; cylinder radii and half height; a convex polyhedron's <see cref="Convex"/>), placed in the body by
/// an offset and a rotation. A convex polyhedron's offset is the place of its centre of mass.
/// </summary>
public readonly record struct SoftCompoundPart(SoftShapeKind Shape, SoftVector3 HalfExtents, SoftVector3 Offset, SoftQuaternion Rotation)
{
    /// <summary>Sides of a cylinder (3..32); 0 for other shapes.</summary>
    public byte Segments { get; init; }
    /// <summary>The shape of a convex polyhedron (null for other shapes).</summary>
    public SoftConvexShape? Convex { get; init; }
    /// <summary>Material class of this shape for the pair table (see <see cref="SoftBodyDefinition.MaterialClass"/>).</summary>
    public byte MaterialClass { get; init; }
    /// <summary>This shape only reports overlaps (see <see cref="SoftBodyDefinition.IsSensor"/>); the others of the body push.</summary>
    public bool IsSensor { get; init; }
}

/// <summary>
/// Several shapes of one body, each at an offset and rotation of its own (spec §20). Shared by any number of bodies. The body
/// turns about its position, wherever the shapes are (an author moves the shapes to move the centre of mass), and its inertia is
/// that of the box around all shapes, as cannon-es computes it.
/// </summary>
public sealed class SoftCompoundShape
{
    /// <summary>Most shapes of one body.</summary>
    public const int MaxParts = 1024;

    private readonly SoftCompoundPart[] parts;
    internal readonly SoftMatrix3[] Turn;   // rotation of each part

    /// <summary>Number of shapes.</summary>
    public int Count => parts.Length;
    /// <summary>Shape <paramref name="i"/> (its rotation normalised).</summary>
    public ref readonly SoftCompoundPart Part(int i) => ref parts[i];
    /// <summary>The box around all shapes in the body's axes.</summary>
    public SoftVector3 Min { get; }
    /// <inheritdoc cref="Min"/>
    public SoftVector3 Max { get; }
    /// <summary>Largest distance of a shape from the body position, per axis.</summary>
    public SoftVector3 HalfExtents { get; }
    /// <summary>Moments of inertia about the body's axes for mass 1 (the box around all shapes).</summary>
    public SoftVector3 UnitInertia { get; }

    private SoftCompoundShape(SoftCompoundPart[] parts)
    {
        this.parts = parts;
        Turn = new SoftMatrix3[parts.Length];
        SoftVector3 lo = new(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
        for (int i = 0; i < parts.Length; i++)
        {
            Turn[i] = SoftMatrix3.FromRotation(parts[i].Rotation);
            SoftVector3 e = Extent(parts[i].Shape, parts[i].HalfExtents, Turn[i]), c = parts[i].Offset;
            lo = Min3(lo, c - e); hi = Max3(hi, c + e);
        }
        Min = lo; Max = hi;
        HalfExtents = Max3(lo.Abs(), hi.Abs());
        SoftVector3 s = hi - lo;
        const float twelfth = 1f / 12f;
        UnitInertia = new(twelfth * (s.Y * s.Y + s.Z * s.Z), twelfth * (s.X * s.X + s.Z * s.Z), twelfth * (s.X * s.X + s.Y * s.Y));
    }

    internal static SoftVector3 Min3(SoftVector3 a, SoftVector3 b) => new(SoftMath.Min(a.X, b.X), SoftMath.Min(a.Y, b.Y), SoftMath.Min(a.Z, b.Z));
    internal static SoftVector3 Max3(SoftVector3 a, SoftVector3 b) => new(SoftMath.Max(a.X, b.X), SoftMath.Max(a.Y, b.Y), SoftMath.Max(a.Z, b.Z));

    // Half size of the axis-aligned box around a shape with rotation r.
    internal static SoftVector3 Extent(SoftShapeKind kind, SoftVector3 h, in SoftMatrix3 r)
    {
        if (kind == SoftShapeKind.Sphere) return new(h.X, h.X, h.X);
        if (kind == SoftShapeKind.Cylinder) { float x = SoftMath.Max(h.X, h.Z); h = new(x, h.Y, x); }
        return new(
            SoftMath.Abs(r.M00) * h.X + SoftMath.Abs(r.M01) * h.Y + SoftMath.Abs(r.M02) * h.Z,
            SoftMath.Abs(r.M10) * h.X + SoftMath.Abs(r.M11) * h.Y + SoftMath.Abs(r.M12) * h.Z,
            SoftMath.Abs(r.M20) * h.X + SoftMath.Abs(r.M21) * h.Y + SoftMath.Abs(r.M22) * h.Z);
    }

    /// <summary>Checks the shapes (the rules of a body of that shape; SOFT_COMPOUND_COUNT, SOFT_SHAPE_RANGE,
    /// SOFT_INPUT_NOT_FINITE, SOFT_ROTATION_NOT_UNIT, SOFT_MATERIAL_RANGE, SOFT_SOLVER_UNSUPPORTED_SHAPE) and copies them.</summary>
    public static SoftCompoundShape Create(ReadOnlySpan<SoftCompoundPart> parts) => Create(parts, true);

    // Load: the rotations keep their saved bits.
    internal static SoftCompoundShape Restore(ReadOnlySpan<SoftCompoundPart> parts) => Create(parts, false);

    private static SoftCompoundShape Create(ReadOnlySpan<SoftCompoundPart> parts, bool normalize)
    {
        if (parts.Length < 1 || parts.Length > MaxParts)
            throw new SoftPhysicsException("SOFT_COMPOUND_COUNT", $"a compound has 1..{MaxParts} shapes (got {parts.Length}).");
        var list = parts.ToArray();
        for (int i = 0; i < list.Length; i++)
        {
            ref SoftCompoundPart p = ref list[i];
            if (p.Shape is not (SoftShapeKind.Box or SoftShapeKind.Sphere or SoftShapeKind.Cylinder or SoftShapeKind.Convex))
                throw new SoftPhysicsException("SOFT_SOLVER_UNSUPPORTED_SHAPE", $"compound shape {i}: shape {(int)p.Shape} is not supported (box, sphere, cylinder, convex).");
            if ((p.Shape == SoftShapeKind.Convex) != (p.Convex is not null))
                throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"compound shape {i}: a convex shape has a SoftConvexShape (Convex), others none.");
            if (p.Convex is not null) p = p with { HalfExtents = p.Convex.HalfExtents };
            SoftVector3 h = p.HalfExtents;
            if (!h.IsFinite() || !p.Offset.IsFinite() || !p.Rotation.IsFinite())
                throw new SoftPhysicsException("SOFT_INPUT_NOT_FINITE", $"compound shape {i}: every value must be finite.");
            bool ok = p.Shape == SoftShapeKind.Sphere ? h.X >= 0.01f && h.X <= 100f && h.Y == 0f && h.Z == 0f
                : p.Shape == SoftShapeKind.Convex || (h.X >= 0.005f && h.Y >= 0.005f && h.Z >= 0.005f && h.X <= 100f && h.Y <= 100f && h.Z <= 100f);
            if (!ok) throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"compound shape {i}: half extents and radii must be 0.005..100 m, a sphere radius 0.01..100 m.");
            if (p.Shape == SoftShapeKind.Cylinder ? p.Segments < 3 || p.Segments > SoftHull.MaxSegments : p.Segments != 0)
                throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"compound shape {i}: a cylinder has 3..{SoftHull.MaxSegments} segments, other shapes 0 (got {p.Segments}).");
            SoftVector3 o = p.Offset.Abs();
            if (o.X > 1000f || o.Y > 1000f || o.Z > 1000f) throw new SoftPhysicsException("SOFT_SHAPE_RANGE", $"compound shape {i}: the offset must be within 1000 m.");
            float q2 = p.Rotation.LengthSquared();
            if (!(q2 > 0.998f && q2 < 1.002f)) throw new SoftPhysicsException("SOFT_ROTATION_NOT_UNIT", $"compound shape {i}: the rotation must be a unit quaternion.");
            if (p.MaterialClass >= SoftWorld.PairClasses) throw new SoftPhysicsException("SOFT_MATERIAL_RANGE", $"compound shape {i}: material class must be 0..{SoftWorld.PairClasses - 1}.");
            if (normalize) p = p with { Rotation = p.Rotation.Normalize() };
        }
        return new SoftCompoundShape(list);
    }
}
