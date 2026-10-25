using System.Numerics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Physics.RiceProbe")]

namespace Engine.Physics.Grains;

/// <summary>Bounded grain kernel, signed Q16.16. Checked Int64 intermediates and nearest-even arithmetic.
/// 1 LSB is 0.0001526 mm at the centimetre unit scale. This is a separate experimental contract.</summary>
internal readonly record struct GrainScalar(long Raw)
{
    internal const long Scale = 65536;
    internal static GrainScalar Zero => new(0);
    internal static GrainScalar One => new(Scale);
    internal static GrainScalar FromRaw(long raw) => new(raw);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long Round(long value)
    {
        long floor = value >> 16, remainder = value & (Scale - 1);
        // floor is in [-2^47,2^47-1], remainder in [0,65535].
        // Carry becomes one above half, or at half with an odd floor.
        // Its numerator is in [32767,98303], so no addition can overflow.
        long carry = unchecked((remainder + Scale / 2 - 1 + (floor & 1)) >> 16);
        return checked(floor + carry);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainScalar operator +(GrainScalar a, GrainScalar b) => new(checked(a.Raw + b.Raw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainScalar operator -(GrainScalar a, GrainScalar b) => new(checked(a.Raw - b.Raw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainScalar operator -(GrainScalar a) => new(checked(-a.Raw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainScalar operator *(GrainScalar a, GrainScalar b) => new(Round(checked(a.Raw * b.Raw)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainScalar operator /(GrainScalar a, GrainScalar b)
    {
        if (b.Raw == 0) throw new DivideByZeroException();
        long numerator = checked(a.Raw * Scale), denominator = b.Raw;
        bool negative = (numerator < 0) != (denominator < 0);
        numerator = Math.Abs(numerator); denominator = Math.Abs(denominator);
        long q = Math.DivRem(numerator, denominator, out long r);
        if (r > denominator - r || r == denominator - r && (q & 1) != 0) q++;
        return new(negative ? -q : q);
    }
}

internal readonly record struct GrainVector(long XRaw, long YRaw, long ZRaw)
{
    internal static GrainVector UnitX => new(GrainScalar.Scale, 0, 0);
    internal static GrainVector UnitY => new(0, GrainScalar.Scale, 0);
    internal static GrainVector UnitZ => new(0, 0, GrainScalar.Scale);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainVector operator +(GrainVector a, GrainVector b) => new(checked(a.XRaw + b.XRaw), checked(a.YRaw + b.YRaw), checked(a.ZRaw + b.ZRaw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainVector operator -(GrainVector a, GrainVector b) => new(checked(a.XRaw - b.XRaw), checked(a.YRaw - b.YRaw), checked(a.ZRaw - b.ZRaw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainVector operator -(GrainVector a) => new(checked(-a.XRaw), checked(-a.YRaw), checked(-a.ZRaw));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainVector operator *(GrainVector a, GrainScalar scale) => new(
        GrainScalar.Round(checked(a.XRaw * scale.Raw)), GrainScalar.Round(checked(a.YRaw * scale.Raw)), GrainScalar.Round(checked(a.ZRaw * scale.Raw)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GrainVector operator /(GrainVector a, GrainScalar scale) => new(
        (new GrainScalar(a.XRaw) / scale).Raw, (new GrainScalar(a.YRaw) / scale).Raw, (new GrainScalar(a.ZRaw) / scale).Raw);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static GrainScalar Dot(GrainVector a, GrainVector b) => new(GrainScalar.Round(checked(checked(a.XRaw * b.XRaw + a.YRaw * b.YRaw) + a.ZRaw * b.ZRaw)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static GrainVector Cross(GrainVector a, GrainVector b) => new(
        GrainScalar.Round(checked(a.YRaw * b.ZRaw - a.ZRaw * b.YRaw)),
        GrainScalar.Round(checked(a.ZRaw * b.XRaw - a.XRaw * b.ZRaw)),
        GrainScalar.Round(checked(a.XRaw * b.YRaw - a.YRaw * b.XRaw)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal long LengthRaw() => Root(checked(checked((ulong)(XRaw * XRaw) + (ulong)(YRaw * YRaw)) + (ulong)(ZRaw * ZRaw)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static long Root(ulong value)
        => PhysicsMath.SqrtNearestUInt64(value);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryNormalize(out GrainVector normal)
    {
        long length = LengthRaw(); normal = length == 0 ? default : this / new GrainScalar(length); return length != 0;
    }
    internal PhysicsVector3 Export() => new(checked(XRaw << 16), checked(YRaw << 16), checked(ZRaw << 16));
}

internal readonly record struct GrainBowlPose(GrainVector Position, long CosRaw, long SinRaw,
    GrainVector LinearVelocity, GrainVector AngularVelocity)
{
    internal GrainVector Rotate(GrainVector vector) => new(
        GrainScalar.Round(checked(CosRaw * vector.XRaw - SinRaw * vector.YRaw)),
        GrainScalar.Round(checked(SinRaw * vector.XRaw + CosRaw * vector.YRaw)), vector.ZRaw);
    internal GrainVector InverseRotate(GrainVector vector) => new(
        GrainScalar.Round(checked(CosRaw * vector.XRaw + SinRaw * vector.YRaw)),
        GrainScalar.Round(checked(-SinRaw * vector.XRaw + CosRaw * vector.YRaw)), vector.ZRaw);
    internal RiceBowlPose Export()
    {
        // Quaternion conversion is exact fixed arithmetic, once per authority publication.
        var q = new PhysicsQuaternion(0, 0, SinRaw << 16, (GrainScalar.Scale + CosRaw) << 16);
        if (!q.TryNormalize(out q)) q = new(0, 0, Engine.Core.Numerics.Prototypes.Fix64.Scale, 0);
        return new(Position.Export(), q.Canonicalize(), LinearVelocity.Export(), AngularVelocity.Export());
    }
}
