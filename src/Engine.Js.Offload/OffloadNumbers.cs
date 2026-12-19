using System.Runtime.CompilerServices;

namespace Engine.Js.Offload;

/// <summary>JS operators on numbers for converted code (number = double), the rules of tools/ts2cs's runtime: ToInt32 /
/// ToUint32 for the bit operators and Math.imul, JS truthiness, Math with JS's NaN, -0 and round rules.</summary>
public static class JsNum
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToInt32(double x) => x >= int.MinValue && x <= int.MaxValue ? (int)x : ToInt32Wide(x);

    private static int ToInt32Wide(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
        double t = Math.Truncate(x);
        if (t >= int.MinValue && t <= int.MaxValue) return (int)t;
        double m = t % 4294967296.0;
        if (m < 0) m += 4294967296.0;
        return unchecked((int)(uint)m);
    }

    public static uint ToUint32(double x) => unchecked((uint)ToInt32(x));
    public static int Shl(int a, double b) => a << (int)(ToUint32(b) & 31);
    public static int Sar(int a, double b) => a >> (int)(ToUint32(b) & 31);
    /// <summary><c>a &gt;&gt;&gt; b</c>: an unsigned 32-bit result (a number, not an int).</summary>
    public static double Shr(int a, double b) => unchecked((uint)a) >> (int)(ToUint32(b) & 31);
    public static int Imul(int a, int b) => unchecked(a * b);
    public static bool Truthy(double x) => x != 0 && !double.IsNaN(x);

    /// <summary>A JS property key from a number: the array index it names, or -1 when it names no index (not an integer,
    /// negative, NaN or too large): such an access reads undefined and a write does nothing on a typed array.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Index(double d)
    {
        if (!(d >= 0 && d <= int.MaxValue)) return -1;
        int i = (int)d;
        return i == d ? i : -1;
    }
}

/// <summary>JS Math (number = double). Transcendental functions are the .NET ones: they can differ from V8's in the last
/// bit (spec/js-ts-offload-v1.md: the match is checked tick by tick with a tolerance).</summary>
public static class JsMath
{
    public const double PI = Math.PI, E = Math.E, LN2 = 0.6931471805599453, LN10 = 2.302585092994046,
        LOG2E = 1.4426950408889634, LOG10E = 0.4342944819032518, SQRT2 = 1.4142135623730951, SQRT1_2 = 0.7071067811865476;
    public static double sin(double x) => Math.Sin(x);
    public static double cos(double x) => Math.Cos(x);
    public static double tan(double x) => Math.Tan(x);
    public static double asin(double x) => Math.Asin(x);
    public static double acos(double x) => Math.Acos(x);
    public static double atan(double x) => Math.Atan(x);
    public static double atan2(double y, double x) => Math.Atan2(y, x);
    public static double sinh(double x) => Math.Sinh(x);
    public static double cosh(double x) => Math.Cosh(x);
    public static double tanh(double x) => Math.Tanh(x);
    public static double abs(double x) => Math.Abs(x);
    public static double sqrt(double x) => Math.Sqrt(x);
    public static double cbrt(double x) => Math.Cbrt(x);
    public static double exp(double x) => Math.Exp(x);
    public static double log(double x) => Math.Log(x);
    public static double log2(double x) => Math.Log2(x);
    public static double log10(double x) => Math.Log10(x);
    public static double pow(double x, double y) => double.IsNaN(y) || ((x == 1 || x == -1) && double.IsInfinity(y)) ? double.NaN : Math.Pow(x, y);
    public static double floor(double x) => Math.Floor(x);
    public static double ceil(double x) => Math.Ceiling(x);
    public static double trunc(double x) => Math.Truncate(x);
    public static double sign(double x) => double.IsNaN(x) ? double.NaN : x > 0 ? 1 : x < 0 ? -1 : x;
    public static double fround(double x) => (float)x;
    /// <summary>JS rounds .5 toward +Infinity and keeps -0 for (-0.5, -0].</summary>
    public static double round(double x)
    {
        if (double.IsNaN(x) || double.IsInfinity(x) || x == Math.Floor(x)) return x;
        if (x < 0 && x >= -0.5) return -0.0;
        double f = Math.Floor(x);
        return x - f >= 0.5 ? f + 1 : f;
    }
    public static double hypot(double a, double b) => double.Hypot(a, b);
    public static double hypot(double a, double b, double c) => Math.Sqrt(a * a + b * b + c * c);
    public static double min(double a, double b) => Math.Min(a, b);
    public static double min(double a, double b, double c) => Math.Min(Math.Min(a, b), c);
    public static double min(double a, double b, double c, double d) => Math.Min(Math.Min(a, b), Math.Min(c, d));
    public static double max(double a, double b) => Math.Max(a, b);
    public static double max(double a, double b, double c) => Math.Max(Math.Max(a, b), c);
    public static double max(double a, double b, double c, double d) => Math.Max(Math.Max(a, b), Math.Max(c, d));
    public static int imul(int a, int b) => unchecked(a * b);
}
