using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Engine.Numerics.Deterministic;

/// <summary>
/// The only place where deterministic simulation code (the SoftStep solver, the ECS fast path) touches floating-point
/// library functions (spec/physics-softstep-numeric-v1.md). Every operation here is either a single
/// correctly rounded IEEE 754 binary32 operation (add, subtract, multiply, divide, square
/// root, comparison) or a fixed sequence of them, so x64 and ARM64, CoreCLR and NativeAOT
/// produce the same bits. Rules: no fused multiply-add, no library transcendental
/// functions, no estimates, no variable-width vectors. To move to a fixed-point format
/// later (survey risk 1), replace this file and the value types beside it (SoftVector3 etc. in Engine.Physics.SoftStep).
/// </summary>
public static class SoftMath
{
    /// <summary>Pi rounded to binary32.</summary>
    public const float Pi = 3.14159274f;
    /// <summary>2 pi rounded to binary32.</summary>
    public const float TwoPi = 6.28318548f;
    /// <summary>pi / 2 rounded to binary32.</summary>
    public const float HalfPi = 1.57079637f;

    /// <summary>Correctly rounded square root (IEEE 754 requires it). Negative input gives NaN.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sqrt(float x) => MathF.Sqrt(x);

    /// <summary>Two correctly rounded operations: 1 / sqrt(x). Never an estimate instruction.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float InverseSqrt(float x) => 1f / MathF.Sqrt(x);

    /// <summary>Clears the sign bit (also of NaN and -0).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Abs(float x) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(x) & 0x7FFFFFFF);

    /// <summary>a &lt; b ? a : b. With -0/+0 or NaN the result is b (fixed operand order on every machine).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Min(float a, float b) => a < b ? a : b;

    /// <summary>a &gt; b ? a : b. With -0/+0 or NaN the result is b.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Max(float a, float b) => a > b ? a : b;

    /// <summary>Max(lo, Min(x, hi)).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Clamp(float x, float lo, float hi) => Max(lo, Min(x, hi));

    /// <summary>-1, 0 or +1 with +0 for both zeros.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sign(float x) => x > 0f ? 1f : x < 0f ? -1f : 0f;

    /// <summary>+1 for x &gt;= 0 (including -0), -1 otherwise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SignNonZero(float x) => x < 0f ? -1f : 1f;

    /// <summary>True for every value except NaN and the infinities (bit test, no library call).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsFinite(float x) => (BitConverter.SingleToInt32Bits(x) & 0x7F800000) != 0x7F800000;

    /// <summary>The -0 rule: -0 becomes +0, every other value keeps its bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float CanonicalZero(float x) => BitConverter.SingleToInt32Bits(x) == unchecked((int)0x80000000) ? 0f : x;

    /// <summary>The float to int rule: NaN gives 0, values outside int saturate, others truncate toward zero.</summary>
    public static int ToInt32Saturating(float x)
    {
        if ((BitConverter.SingleToInt32Bits(x) & 0x7FFFFFFF) > 0x7F800000) return 0;   // NaN
        if (x >= 2147483648f) return int.MaxValue;
        if (x < -2147483648f) return int.MinValue;
        return (int)x;
    }

    /// <summary>Round half away from zero to int with the saturation rule.</summary>
    public static int RoundToInt32(float x) => ToInt32Saturating(x < 0f ? x - 0.5f : x + 0.5f);

    // Cody-Waite split of pi/2: Hi and Mid have 12 significant bits so k * Hi and k * Mid are exact for |k| < 4096.
    private const float HalfPiHi = 1.5703125f;
    private const float HalfPiMid = 4.838705062866211e-4f;
    private const float HalfPiLo = -4.371139e-8f;
    private const float TwoOverPi = 0.636619747f;

    /// <summary>
    /// Sine by quadrant reduction and fixed polynomials (no library call). Accurate to
    /// about 2 ulp for |x| &lt;= 4096; outside that range the input is clamped to +-4096
    /// first (documented, deterministic).
    /// </summary>
    public static float Sin(float x)
    {
        SinCos(x, out float s, out _);
        return s;
    }

    /// <summary>Cosine with the same rules as <see cref="Sin"/>.</summary>
    public static float Cos(float x)
    {
        SinCos(x, out _, out float c);
        return c;
    }

    /// <summary>Sine and cosine of x with one shared reduction.</summary>
    public static void SinCos(float x, out float sin, out float cos)
    {
        if (!IsFinite(x)) { sin = x - x; cos = sin; return; }
        x = Clamp(x, -4096f, 4096f);
        int k = RoundToInt32(x * TwoOverPi);
        float kf = k;
        float r = ((x - kf * HalfPiHi) - kf * HalfPiMid) - kf * HalfPiLo;
        float r2 = r * r;
        // Taylor coefficients to degree 9 (sin) and 10 (cos) on |r| <= pi/4.
        float ps = r + r * r2 * (-1.66666672e-1f + r2 * (8.33333377e-3f + r2 * (-1.98412701e-4f + r2 * (2.75573188e-6f + r2 * -2.50521079e-8f))));
        float pc = 1f + r2 * (-0.5f + r2 * (4.16666679e-2f + r2 * (-1.38888892e-3f + r2 * (2.48015876e-5f + r2 * -2.75573188e-7f))));
        switch (k & 3)
        {
            case 0: sin = ps; cos = pc; break;
            case 1: sin = pc; cos = -ps; break;
            case 2: sin = -ps; cos = -pc; break;
            default: sin = -pc; cos = ps; break;
        }
        sin = CanonicalZero(sin);
        cos = CanonicalZero(cos);
    }

    // Fixed-width vector helpers (Vector128 only; element-wise IEEE operations give the
    // same bits as the scalar code when the scalar code uses the same order).

    /// <summary>Lane-wise a &lt; b ? a : b, same rule as <see cref="Min(float, float)"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<float> Min(Vector128<float> a, Vector128<float> b) => Vector128.ConditionalSelect(Vector128.LessThan(a, b), a, b);

    /// <summary>Lane-wise correctly rounded square root.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<float> Sqrt(Vector128<float> x) => Vector128.Sqrt(x);
}
