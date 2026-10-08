using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Row-major signed Q32.32 3x3 matrix acting on column vectors. Transform and each
/// matrix product component use one nearest-even rounding after three checked raw
/// products, with the PhysicsVector3 X, Y, Z accumulation order.
/// </summary>
public readonly record struct PhysicsMatrix3(
    long M11Raw, long M12Raw, long M13Raw,
    long M21Raw, long M22Raw, long M23Raw,
    long M31Raw, long M32Raw, long M33Raw)
{
    public static PhysicsMatrix3 Zero => default;
    public static PhysicsMatrix3 Identity => Diagonal(Fix64.Scale, Fix64.Scale, Fix64.Scale);
    public static PhysicsMatrix3 Diagonal(long xRaw, long yRaw, long zRaw) => new(xRaw, 0, 0, 0, yRaw, 0, 0, 0, zRaw);

    private PhysicsVector3 Row1 => new(M11Raw, M12Raw, M13Raw);
    private PhysicsVector3 Row2 => new(M21Raw, M22Raw, M23Raw);
    private PhysicsVector3 Row3 => new(M31Raw, M32Raw, M33Raw);
    private PhysicsVector3 Column1 => new(M11Raw, M21Raw, M31Raw);
    private PhysicsVector3 Column2 => new(M12Raw, M22Raw, M32Raw);
    private PhysicsVector3 Column3 => new(M13Raw, M23Raw, M33Raw);

    public PhysicsVector3 Transform(PhysicsVector3 vector)
    {
        if (vector == default) return default;
        if (this == Identity) return vector;
        if (M12Raw == 0 && M13Raw == 0 && M21Raw == 0 && M23Raw == 0 && M31Raw == 0 && M32Raw == 0)
            return new((Fix64.FromRaw(M11Raw) * Fix64.FromRaw(vector.XRaw)).Raw,
                (Fix64.FromRaw(M22Raw) * Fix64.FromRaw(vector.YRaw)).Raw,
                (Fix64.FromRaw(M33Raw) * Fix64.FromRaw(vector.ZRaw)).Raw);
        return new(PhysicsVector3.Dot(Row1, vector).Raw, PhysicsVector3.Dot(Row2, vector).Raw, PhysicsVector3.Dot(Row3, vector).Raw);
    }
    public static PhysicsVector3 operator *(PhysicsMatrix3 matrix, PhysicsVector3 vector) => matrix.Transform(vector);

    public PhysicsMatrix3 Transpose() => new(M11Raw, M21Raw, M31Raw, M12Raw, M22Raw, M32Raw, M13Raw, M23Raw, M33Raw);

    /// <summary>Left * right applies right first; each row/column dot rounds once.</summary>
    public static PhysicsMatrix3 operator *(PhysicsMatrix3 left, PhysicsMatrix3 right) => new(
        PhysicsVector3.Dot(left.Row1, right.Column1).Raw, PhysicsVector3.Dot(left.Row1, right.Column2).Raw, PhysicsVector3.Dot(left.Row1, right.Column3).Raw,
        PhysicsVector3.Dot(left.Row2, right.Column1).Raw, PhysicsVector3.Dot(left.Row2, right.Column2).Raw, PhysicsVector3.Dot(left.Row2, right.Column3).Raw,
        PhysicsVector3.Dot(left.Row3, right.Column1).Raw, PhysicsVector3.Dot(left.Row3, right.Column2).Raw, PhysicsVector3.Dot(left.Row3, right.Column3).Raw);

    public PhysicsMatrix3 Multiply(PhysicsMatrix3 right) => this * right;
}
