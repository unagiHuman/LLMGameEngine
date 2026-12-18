using System.Runtime.CompilerServices;

namespace Engine.Physics.SoftStep;

/// <summary>
/// Three binary32 components. Every operator is written out with a fixed evaluation
/// order (C# evaluates left to right and the JIT neither contracts a*b+c nor
/// reassociates float arithmetic), so the bits are the same on every machine.
/// </summary>
public readonly record struct SoftVector3(float X, float Y, float Z)
{
    /// <summary>(0, 0, 0).</summary>
    public static SoftVector3 Zero => default;
    /// <summary>(0, 1, 0).</summary>
    public static SoftVector3 UnitY => new(0f, 1f, 0f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 operator +(SoftVector3 a, SoftVector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 operator -(SoftVector3 a, SoftVector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 operator -(SoftVector3 a) => new(-a.X, -a.Y, -a.Z);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 operator *(SoftVector3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 operator *(float s, SoftVector3 a) => new(s * a.X, s * a.Y, s * a.Z);

    /// <summary>((a.X*b.X + a.Y*b.Y) + a.Z*b.Z).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Dot(SoftVector3 a, SoftVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SoftVector3 Cross(SoftVector3 a, SoftVector3 b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>Squared length.</summary>
    public float LengthSquared() => X * X + Y * Y + Z * Z;
    /// <summary>Correctly rounded length.</summary>
    public float Length() => SoftMath.Sqrt(X * X + Y * Y + Z * Z);

    /// <summary>Unit vector, or <paramref name="fallback"/> when the length is below 1e-12.</summary>
    public SoftVector3 NormalizeOr(SoftVector3 fallback)
    {
        float l2 = X * X + Y * Y + Z * Z;
        if (!(l2 > 1e-24f)) return fallback;
        float inv = 1f / SoftMath.Sqrt(l2);
        return new(X * inv, Y * inv, Z * inv);
    }

    /// <summary>True when every component is finite.</summary>
    public bool IsFinite() => SoftMath.IsFinite(X) && SoftMath.IsFinite(Y) && SoftMath.IsFinite(Z);

    /// <summary>Component-wise absolute value.</summary>
    public SoftVector3 Abs() => new(SoftMath.Abs(X), SoftMath.Abs(Y), SoftMath.Abs(Z));

    /// <summary>Component by index 0..2.</summary>
    public float this[int axis] => axis == 0 ? X : axis == 1 ? Y : Z;
}

/// <summary>Unit quaternion (X, Y, Z vector part, W scalar part) in binary32.</summary>
public readonly record struct SoftQuaternion(float X, float Y, float Z, float W)
{
    /// <summary>No rotation.</summary>
    public static SoftQuaternion Identity => new(0f, 0f, 0f, 1f);

    /// <summary>Squared norm.</summary>
    public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;

    /// <summary>q / |q| with the fixed operation order used by the integrator.</summary>
    public SoftQuaternion Normalize()
    {
        float inv = 1f / SoftMath.Sqrt(X * X + Y * Y + Z * Z + W * W);
        return new(X * inv, Y * inv, Z * inv, W * inv);
    }

    /// <summary>Rotation by <paramref name="angle"/> radians about a unit axis (deterministic sine/cosine).</summary>
    public static SoftQuaternion FromAxisAngle(SoftVector3 axis, float angle)
    {
        SoftMath.SinCos(angle * 0.5f, out float s, out float c);
        return new SoftQuaternion(axis.X * s, axis.Y * s, axis.Z * s, c).Normalize();
    }

    /// <summary>Hamilton product a * b.</summary>
    public static SoftQuaternion operator *(SoftQuaternion a, SoftQuaternion b) => new(
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

    /// <summary>Rotates v by this quaternion through its matrix.</summary>
    public SoftVector3 Rotate(SoftVector3 v) => SoftMatrix3.FromRotation(this).Transform(v);

    /// <summary>True when every component is finite.</summary>
    public bool IsFinite() => SoftMath.IsFinite(X) && SoftMath.IsFinite(Y) && SoftMath.IsFinite(Z) && SoftMath.IsFinite(W);
}

/// <summary>Row-major 3x3 matrix in binary32 (rotations and world inverse inertia).</summary>
public readonly record struct SoftMatrix3(
    float M00, float M01, float M02,
    float M10, float M11, float M12,
    float M20, float M21, float M22)
{
    /// <summary>Rotation matrix of a unit quaternion (fixed order, no normalisation).</summary>
    public static SoftMatrix3 FromRotation(SoftQuaternion q)
    {
        float x2 = q.X + q.X, y2 = q.Y + q.Y, z2 = q.Z + q.Z;
        float xx = q.X * x2, yy = q.Y * y2, zz = q.Z * z2;
        float xy = q.X * y2, xz = q.X * z2, yz = q.Y * z2;
        float wx = q.W * x2, wy = q.W * y2, wz = q.W * z2;
        return new(
            1f - (yy + zz), xy - wz, xz + wy,
            xy + wz, 1f - (xx + zz), yz - wx,
            xz - wy, yz + wx, 1f - (xx + yy));
    }

    /// <summary>M v.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SoftVector3 Transform(SoftVector3 v) => new(
        M00 * v.X + M01 * v.Y + M02 * v.Z,
        M10 * v.X + M11 * v.Y + M12 * v.Z,
        M20 * v.X + M21 * v.Y + M22 * v.Z);

    /// <summary>Mᵀ v.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SoftVector3 TransposeTransform(SoftVector3 v) => new(
        M00 * v.X + M10 * v.Y + M20 * v.Z,
        M01 * v.X + M11 * v.Y + M21 * v.Z,
        M02 * v.X + M12 * v.Y + M22 * v.Z);

    /// <summary>Column <paramref name="axis"/> (the body's local axis in world space for a rotation).</summary>
    public SoftVector3 Column(int axis) => axis == 0 ? new(M00, M10, M20) : axis == 1 ? new(M01, M11, M21) : new(M02, M12, M22);

    /// <summary>R diag(d) Rᵀ, written out in a fixed order (symmetric result).</summary>
    public static SoftMatrix3 RotateDiagonal(SoftMatrix3 r, SoftVector3 d)
    {
        float a00 = r.M00 * d.X, a01 = r.M01 * d.Y, a02 = r.M02 * d.Z;
        float a10 = r.M10 * d.X, a11 = r.M11 * d.Y, a12 = r.M12 * d.Z;
        float a20 = r.M20 * d.X, a21 = r.M21 * d.Y, a22 = r.M22 * d.Z;
        float m00 = a00 * r.M00 + a01 * r.M01 + a02 * r.M02;
        float m01 = a00 * r.M10 + a01 * r.M11 + a02 * r.M12;
        float m02 = a00 * r.M20 + a01 * r.M21 + a02 * r.M22;
        float m11 = a10 * r.M10 + a11 * r.M11 + a12 * r.M12;
        float m12 = a10 * r.M20 + a11 * r.M21 + a12 * r.M22;
        float m22 = a20 * r.M20 + a21 * r.M21 + a22 * r.M22;
        return new(m00, m01, m02, m01, m11, m12, m02, m12, m22);
    }
}
