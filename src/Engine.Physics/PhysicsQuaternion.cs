using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Signed Q32.32 XYZW quaternion. Right-handed active rotations map local column
/// vectors to world; left * right applies right first. Arithmetic never implicitly
/// normalizes or canonicalizes a quaternion. Scalar scaling and division retain
/// the existing Fix64 nearest-even checked contract independently per component.
/// </summary>
public readonly record struct PhysicsQuaternion(long XRaw, long YRaw, long ZRaw, long WRaw)
{
    public const string ContractId = "physics-q32.32-rotation-rne-checked-v0";
    public const long UnitSquaredNormToleranceRaw = 64;
    public static PhysicsQuaternion Zero => new(0, 0, 0, 0);
    public static PhysicsQuaternion Identity => new(0, 0, 0, Fix64.Scale);

    public static PhysicsQuaternion operator +(PhysicsQuaternion left, PhysicsQuaternion right) => new(
        checked(left.XRaw + right.XRaw), checked(left.YRaw + right.YRaw), checked(left.ZRaw + right.ZRaw), checked(left.WRaw + right.WRaw));
    public static PhysicsQuaternion operator -(PhysicsQuaternion left, PhysicsQuaternion right) => new(
        checked(left.XRaw - right.XRaw), checked(left.YRaw - right.YRaw), checked(left.ZRaw - right.ZRaw), checked(left.WRaw - right.WRaw));
    public static PhysicsQuaternion operator -(PhysicsQuaternion value) => new(
        checked(-value.XRaw), checked(-value.YRaw), checked(-value.ZRaw), checked(-value.WRaw));
    public static PhysicsQuaternion operator *(PhysicsQuaternion value, Fix64 scale) => new(
        (Fix64.FromRaw(value.XRaw) * scale).Raw, (Fix64.FromRaw(value.YRaw) * scale).Raw,
        (Fix64.FromRaw(value.ZRaw) * scale).Raw, (Fix64.FromRaw(value.WRaw) * scale).Raw);
    public static PhysicsQuaternion operator *(Fix64 scale, PhysicsQuaternion value) => value * scale;
    public static PhysicsQuaternion operator /(PhysicsQuaternion value, Fix64 divisor) => new(
        (Fix64.FromRaw(value.XRaw) / divisor).Raw, (Fix64.FromRaw(value.YRaw) / divisor).Raw,
        (Fix64.FromRaw(value.ZRaw) / divisor).Raw, (Fix64.FromRaw(value.WRaw) / divisor).Raw);

    /// <summary>
    /// Hamilton product. Each component accumulates its four signed raw products
    /// from left to right in the displayed equation, then rounds once to nearest-even.
    /// Intermediate overflow is rejected even if a later term would cancel it.
    /// </summary>
    public static PhysicsQuaternion operator *(PhysicsQuaternion left, PhysicsQuaternion right) => new(
        // X = lw*rx + lx*rw + ly*rz - lz*ry
        SumFour((Int128)left.WRaw * right.XRaw, (Int128)left.XRaw * right.WRaw,
            (Int128)left.YRaw * right.ZRaw, -((Int128)left.ZRaw * right.YRaw)),
        // Y = lw*ry - lx*rz + ly*rw + lz*rx
        SumFour((Int128)left.WRaw * right.YRaw, -((Int128)left.XRaw * right.ZRaw),
            (Int128)left.YRaw * right.WRaw, (Int128)left.ZRaw * right.XRaw),
        // Z = lw*rz + lx*ry - ly*rx + lz*rw
        SumFour((Int128)left.WRaw * right.ZRaw, (Int128)left.XRaw * right.YRaw,
            -((Int128)left.YRaw * right.XRaw), (Int128)left.ZRaw * right.WRaw),
        // W = lw*rw - lx*rx - ly*ry - lz*rz
        SumFour((Int128)left.WRaw * right.WRaw, -((Int128)left.XRaw * right.XRaw),
            -((Int128)left.YRaw * right.YRaw), -((Int128)left.ZRaw * right.ZRaw)));

    private static long SumFour(Int128 first, Int128 second, Int128 third, Int128 fourth) =>
        PhysicsMath.RoundProductSum(checked(checked(checked(first + second) + third) + fourth));

    public PhysicsQuaternion Conjugate() => new(checked(-XRaw), checked(-YRaw), checked(-ZRaw), WRaw);

    /// <summary>First nonzero W, X, Y, Z becomes positive; zero is unchanged. Sign reversal is checked.</summary>
    public PhysicsQuaternion Canonicalize()
    {
        long first = WRaw != 0 ? WRaw : XRaw != 0 ? XRaw : YRaw != 0 ? YRaw : ZRaw;
        return first < 0 ? -this : this;
    }

    /// <summary>Accumulates four exact raw squares in X, Y, Z, W order and rounds once.</summary>
    public long SquaredNormRaw() => SumFour((Int128)XRaw * XRaw, (Int128)YRaw * YRaw, (Int128)ZRaw * ZRaw, (Int128)WRaw * WRaw);

    /// <summary>
    /// Zero returns false with zero output. Otherwise rescale by maximum absolute
    /// component before the unquantized four-square root and component nearest-even
    /// division. Sign is retained. Any long.MinValue component explicitly overflows.
    /// </summary>
    public bool TryNormalize(out PhysicsQuaternion normalized)
    {
        if (this == Zero) { normalized = Zero; return false; }
        long maximum = Math.Max(Math.Max(Absolute(XRaw), Absolute(YRaw)), Math.Max(Absolute(ZRaw), Absolute(WRaw)));
        PhysicsQuaternion scaled = this / Fix64.FromRaw(maximum);
        UInt128 squareX = (UInt128)((Int128)scaled.XRaw * scaled.XRaw), squareY = (UInt128)((Int128)scaled.YRaw * scaled.YRaw);
        UInt128 squareZ = (UInt128)((Int128)scaled.ZRaw * scaled.ZRaw), squareW = (UInt128)((Int128)scaled.WRaw * scaled.WRaw);
        long length = PhysicsMath.SqrtNearest(checked(checked(checked(squareX + squareY) + squareZ) + squareW));
        normalized = scaled / Fix64.FromRaw(length);
        return true;
    }

    private static long Absolute(long value)
    {
        if (value == long.MinValue) throw new OverflowException("Quaternion maximum-component rescaling cannot represent abs(Int64.MinValue).");
        return value < 0 ? -value : value;
    }

    /// <summary>
    /// Requires one-round squared norm within inclusive 64 raw of one. Every complete
    /// right-handed active rotation polynomial rounds once from exact raw products.
    /// Nonunit inputs are rejected, rather than normalized by this operation.
    /// </summary>
    public PhysicsMatrix3 ToMatrix3()
    {
        // Both exact unit identity signs produce this matrix with no rounding
        // or overflow for any polynomial term. Other inputs keep the old checks.
        if (this == Identity || this == new PhysicsQuaternion(0, 0, 0, -Fix64.Scale)) return PhysicsMatrix3.Identity;
        if (Int128.Abs((Int128)SquaredNormRaw() - Fix64.Scale) > UnitSquaredNormToleranceRaw)
            throw new ArgumentOutOfRangeException("quaternion", "Rotation requires a quaternion with squared norm within 64 raw of one.");
        Int128 x = XRaw, y = YRaw, z = ZRaw, w = WRaw, one = (Int128)Fix64.Scale * Fix64.Scale;
        return new(
            PhysicsMath.RoundProductSum(checked(one - 2 * checked(y * y + z * z))),
            PhysicsMath.RoundProductSum(checked(2 * checked(x * y - z * w))),
            PhysicsMath.RoundProductSum(checked(2 * checked(x * z + y * w))),
            PhysicsMath.RoundProductSum(checked(2 * checked(x * y + z * w))),
            PhysicsMath.RoundProductSum(checked(one - 2 * checked(x * x + z * z))),
            PhysicsMath.RoundProductSum(checked(2 * checked(y * z - x * w))),
            PhysicsMath.RoundProductSum(checked(2 * checked(x * z - y * w))),
            PhysicsMath.RoundProductSum(checked(2 * checked(y * z + x * w))),
            PhysicsMath.RoundProductSum(checked(one - 2 * checked(x * x + y * y))));
    }

    public PhysicsVector3 Rotate(PhysicsVector3 vector) => ToMatrix3().Transform(vector);
}
