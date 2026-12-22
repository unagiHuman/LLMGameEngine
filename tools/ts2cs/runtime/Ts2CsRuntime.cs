// JS number semantics kept by ts2cs output. Generated file content: copied unchanged by ts2cs.
#nullable enable
using System.Runtime.CompilerServices;
using System.Globalization;

namespace Ts2Cs;

/// <summary>JS operators on numbers (number = double).</summary>
public static class Js
{
    public static int ToInt32(double x)
    {
        int small = (int)x;
        if (small == x) return small;
        if (Math.Abs(x) < 9e18) return unchecked((int)(long)x);
        if (double.IsNaN(x) || double.IsInfinity(x)) return 0;
        double t = Math.Truncate(x);
        double m = t % 4294967296.0;
        if (m < 0) m += 4294967296.0;
        return unchecked((int)(uint)m);
    }

    /// <summary>The index of a[i] op= x when calculating it changes something: calculated once, used for the write and the read.</summary>
    public static int once(int i, out int at) => at = i;
    public static uint ToUint32(double x) => unchecked((uint)ToInt32(x));
    public static double band(double a, double b) => ToInt32(a) & ToInt32(b);
    public static double bor(double a, double b) => ToInt32(a) | ToInt32(b);
    public static double bxor(double a, double b) => ToInt32(a) ^ ToInt32(b);
    public static double bnot(double a) => ~ToInt32(a);
    public static double shl(double a, double b) => ToInt32(a) << (int)(ToUint32(b) & 31);
    public static double sar(double a, double b) => ToInt32(a) >> (int)(ToUint32(b) & 31);
    public static double shr(double a, double b) => ToUint32(a) >> (int)(ToUint32(b) & 31);
    public static double imul(double a, double b) => unchecked(ToInt32(a) * ToInt32(b));

    /// <summary>JS truthiness of a number: 0 and NaN are false.</summary>
    public static bool truthy(double x) => x != 0 && !double.IsNaN(x);
    public static bool truthy(string? s) => !string.IsNullOrEmpty(s);
    public static bool truthy(double? x) => x is { } v && truthy(v);
    public static double or(double? a, double b) => truthy(a) ? a!.Value : b;
    /// <summary><c>a || b</c> and <c>a &amp;&amp; b</c> on strings.</summary>
    public static string or(string? a, string b) => truthy(a) ? a! : b;
    public static string? and(string? a, string? b) => truthy(a) ? b : a;
    /// <summary><c>a || b</c> on numbers.</summary>
    public static double or(double a, double b) => truthy(a) ? a : b;
    /// <summary><c>a &amp;&amp; b</c> on numbers.</summary>
    public static double and(double a, double b) => truthy(a) ? b : a;
    public static double num(bool b) => b ? 1 : 0;
    public static bool isInteger(double x) => double.IsFinite(x) && Math.Truncate(x) == x;
    public static bool isSafeInteger(double x) => isInteger(x) && Math.Abs(x) <= 9007199254740991;
    public static string fromCharCode(params ReadOnlySpan<double> codes)
    {
        Span<char> r = codes.Length <= 64 ? stackalloc char[codes.Length] : new char[codes.Length];
        for (int i = 0; i < r.Length; i++) r[i] = unchecked((char)ToUint32(codes[i]));
        return new(r);
    }
    /// <summary>/pattern/im.test(s).</summary>
    public static bool test(string pattern, string flags, string s) => System.Text.RegularExpressions.Regex.IsMatch(s, pattern, Options(flags));
    private static System.Text.RegularExpressions.RegexOptions Options(string flags)
        => System.Text.RegularExpressions.RegexOptions.ECMAScript
            | (flags.Contains('i') ? System.Text.RegularExpressions.RegexOptions.IgnoreCase : 0)
            | (flags.Contains('m') ? System.Text.RegularExpressions.RegexOptions.Multiline : 0);
    /// <summary>(a.slice() as B[]): every element is cast, in a new array.</summary>
    public static List<T> castList<T>(System.Collections.IEnumerable a) { var r = new List<T>(); foreach (object? x in a) r.Add((T)x!); return r; }
    public static T[] castArray<T>(System.Collections.IEnumerable a) => [.. castList<T>(a)];

    public static int idx(double x) => (int)x;

    /// <summary>Index data for BufferGeometry.setIndex (Engine.Three takes int[]).</summary>
    public static int[] indices(List<double>? a) => a is null ? null! : ints(a);
    public static int[] indices(double[]? a) => a is null ? null! : ints(a);
    public static int[] indices(uint[] a)
    {
        var r = new int[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = checked((int)a[i]);
        return r;
    }

    /// <summary>geometry.index.array: Engine.Three gives a read-only int list; this is a copy to read.</summary>
    public static int[] indexArray(IReadOnlyList<int>? a)
    {
        var r = new int[a!.Count];
        for (int i = 0; i < r.Length; i++) r[i] = a[i];
        return r;
    }

    /// <summary>new Array(n) for number[] that grows; the holes read as 0 until written.</summary>
    public static List<double> numbers(double n) => filled<double>(n);
    public static List<T> filled<T>(double n)
    {
        var r = new List<T>();
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(r, (int)n);
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(r).Clear();
        return r;
    }

    public static List<double> list(double[] a) => new(a);
    public static List<double> list(float[] a) { var r = new List<double>(a.Length); foreach (float x in a) r.Add(x); return r; }
    public static List<T> list<T>(IEnumerable<T> a) => new(a);

    /// <summary>Array.from({ length: n }, f).</summary>
    public static List<T> from<T>(double n, Func<T> f) { var r = new List<T>((int)n); for (int i = 0; i < (int)n; i++) r.Add(f()); return r; }
    public static List<T> from<T>(double n, Func<object?, double, T> f) { var r = new List<T>((int)n); for (int i = 0; i < (int)n; i++) r.Add(f(null, i)); return r; }

    /// <summary>Number(text || n) and Number(text ?? n).</summary>
    public static double numberOrEmpty(string? s, double n) => string.IsNullOrEmpty(s) ? n : toNumber(s);
    public static double numberOrNull(string? s, double n) => s is null ? n : toNumber(s);
    /// <summary>map[key] ??= make().</summary>
    public static V getOrSet<V>(Dictionary<string, V> map, string key, Func<V> make)
    {
        if (map.TryGetValue(key, out var v) && v is not null) return v;
        return map[key] = make();
    }
    /// <summary>Object.keys and Object.values of a Record, in insertion order (until a key is removed).</summary>
    public static List<string> keys<V>(Dictionary<string, V> map) => [.. map.Keys];
    public static List<V> values<V>(Dictionary<string, V> map) => [.. map.Values];

    /// <summary>{ ...a, ...b } on dictionaries: later sources win. The values stay the same objects.</summary>
    public static D merge<D>(D into, params ReadOnlySpan<D> sources) where D : System.Collections.IDictionary
    {
        foreach (var source in sources)
            foreach (System.Collections.DictionaryEntry e in source) into[e.Key] = e.Value;
        return into;
    }

    // new Float32Array(list) and the other typed arrays, with the JS conversion of each element.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static float[] floats(params ReadOnlySpan<double> a) { var r = new float[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = (float)a[i]; return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static byte[] bytes(params ReadOnlySpan<double> a) { var r = new byte[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = unchecked((byte)ToInt32(a[i])); return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static sbyte[] sbytes(params ReadOnlySpan<double> a) { var r = new sbyte[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = unchecked((sbyte)ToInt32(a[i])); return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static short[] shorts(params ReadOnlySpan<double> a) { var r = new short[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = unchecked((short)ToInt32(a[i])); return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static ushort[] ushorts(params ReadOnlySpan<double> a) { var r = new ushort[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = unchecked((ushort)ToInt32(a[i])); return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static uint[] uints(params ReadOnlySpan<double> a) { var r = new uint[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = ToUint32(a[i]); return r; }
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static int[] ints(params ReadOnlySpan<double> a) { var r = new int[a.Length]; for (int i = 0; i < r.Length; i++) r[i] = ToInt32(a[i]); return r; }
    private static ReadOnlySpan<double> Span(List<double> a) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a);
    public static float[] floats(List<double> a) => floats(Span(a));
    public static byte[] bytes(List<double> a) => bytes(Span(a));
    public static ushort[] ushorts(List<double> a) => ushorts(Span(a));
    public static uint[] uints(List<double> a) => uints(Span(a));
    public static int[] ints(List<double> a) => ints(Span(a));
    public static float[] floats(float[] a) => (float[])a.Clone();
    public static uint[] uints(uint[] a) => (uint[])a.Clone();
    public static int[] ints(int[] a) => (int[])a.Clone();

    /// <summary>s.replace(/pattern/flags, text). $1 and $&amp; keep their JS meaning.</summary>
    public static string replace(string s, string pattern, string flags, string to)
    {
        return new System.Text.RegularExpressions.Regex(pattern, Options(flags)).Replace(s, to, flags.Contains('g') ? -1 : 1);
    }

    public static string str(double? x) => x is { } v ? str(v) : "undefined";
    /// <summary>JS Number#toString for concatenation and template strings.</summary>
    public static string str(double x)
    {
        if (double.IsNaN(x)) return "NaN";
        if (double.IsPositiveInfinity(x)) return "Infinity";
        if (double.IsNegativeInfinity(x)) return "-Infinity";
        if (x == 0) return "0";
        if (x == (int)x) return ((int)x).ToString(CultureInfo.InvariantCulture);
        string text = x.ToString("R", CultureInfo.InvariantCulture);
        int e = text.IndexOf('E');
        if (e < 0) return text;
        // .NET writes 1E+20 and 1E-06 where JS writes all digits (1e-6 to 1e21) or 1e+21 and 1e-7.
        int power = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (power is >= 21 or < -6) return text[..e] + (power < 0 ? "e-" : "e+") + Math.Abs(power).ToString(CultureInfo.InvariantCulture);
        string sign = x < 0 ? "-" : "", digits = text[..e].Replace("-", "").Replace(".", "");
        return power < 0 ? sign + "0." + new string('0', -power - 1) + digits : sign + digits.PadRight(power + 1, '0');
    }

    public static string str(string? s) => s ?? "undefined";
    public static string str(bool b) => b ? "true" : "false";

    public static string toFixed(double x, double digits)
        => x.ToString("F" + ((int)digits).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    public static double parseInt(string? s)
    {
        if (s is null) return double.NaN;
        s = s.Trim();
        int i = 0; bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) { neg = s[i] == '-'; i++; }
        int start = i; double v = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') { v = v * 10 + (s[i] - '0'); i++; }
        if (i == start) return double.NaN;
        return neg ? -v : v;
    }

    public static double parseFloat(string? s)
        => s is not null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

    /// <summary>Unary plus on a string (Number(s)).</summary>
    public static double toNumber(string? s)
    {
        if (s is null) return 0;
        s = s.Trim();
        if (s.Length == 0) return 0;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
    }
}

/// <summary>JS Math with the same names (number = double).</summary>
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
    public static double log1p(double x) { double u = 1 + x; return u == 1 || double.IsInfinity(u) ? x : Math.Log(u) * (x / (u - 1)); }
    public static double expm1(double x) { double u = Math.Exp(x), v = u - 1; return u == 1 ? x : v == -1 || double.IsInfinity(u) ? v : v * x / Math.Log(u); }
    public static double log2(double x) => Math.Log2(x);
    public static double log10(double x) => Math.Log10(x);
    public static double pow(double x, double y) => Math.Pow(x, y);
    public static double floor(double x) => Math.Floor(x);
    public static double ceil(double x) => Math.Ceiling(x);
    public static double trunc(double x) => Math.Truncate(x);
    public static double sign(double x) => double.IsNaN(x) ? double.NaN : x > 0 ? 1 : x < 0 ? -1 : x;
    public static double fround(double x) => (float)x;
    /// <summary>JS rounds .5 up (toward +Infinity).</summary>
    public static double round(double x) => double.IsNaN(x) || double.IsInfinity(x) ? x : Math.Floor(x + 0.5);
    public static double hypot(double a, double b) => double.Hypot(a, b);
    public static double hypot(double a, double b, double c) => Math.Sqrt(a * a + b * b + c * c);
    public static double min(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? double.NaN : Math.Min(a, b);
    public static double min(double a, double b, double c) => min(min(a, b), c);
    public static double max(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? double.NaN : Math.Max(a, b);
    public static double max(double a, double b, double c) => max(max(a, b), c);
    public static double imul(double a, double b) => Js.imul(a, b);
    public static double min(params ReadOnlySpan<double> a) { double r = double.PositiveInfinity; foreach (double x in a) r = min(r, x); return r; }
    public static double max(params ReadOnlySpan<double> a) { double r = double.NegativeInfinity; foreach (double x in a) r = max(r, x); return r; }
    public static double hypot(params ReadOnlySpan<double> a) { double r = 0; foreach (double x in a) r += x * x; return Math.Sqrt(r); }
    [ThreadStatic] private static Random? random0;
    public static double random() => (random0 ??= new Random(0)).NextDouble();
}

/// <summary>JS Array methods on double[] and List&lt;T&gt;. Callbacks get the index as a number.</summary>
public static class JsArray
{
    public static double[] map(this double[] a, Func<double, double, double> f)
    {
        var r = new double[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = f(a[i], i);
        return r;
    }

    public static double[] map(this double[] a, Func<double, double> f)
    {
        var r = new double[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = f(a[i]);
        return r;
    }

    public static List<R> map<R>(this double[] a, Func<double, double, R> f)
    {
        var r = new List<R>(a.Length);
        for (int i = 0; i < a.Length; i++) r.Add(f(a[i], i));
        return r;
    }

    public static List<R> map<R>(this double[] a, Func<double, R> f)
    {
        var r = new List<R>(a.Length);
        for (int i = 0; i < a.Length; i++) r.Add(f(a[i]));
        return r;
    }

    /// <summary>number[] results stay double[] (TS number[]).</summary>
    public static double[] map<T>(this List<T> a, Func<T, double, double> f)
    {
        var r = new double[a.Count];
        for (int i = 0; i < a.Count; i++) r[i] = f(a[i], i);
        return r;
    }

    public static double[] map<T>(this List<T> a, Func<T, double> f)
    {
        var r = new double[a.Count];
        for (int i = 0; i < a.Count; i++) r[i] = f(a[i]);
        return r;
    }

    public static List<R> map<T, R>(this List<T> a, Func<T, double, R> f)
    {
        var r = new List<R>(a.Count);
        for (int i = 0; i < a.Count; i++) r.Add(f(a[i], i));
        return r;
    }

    public static List<R> map<T, R>(this List<T> a, Func<T, R> f)
    {
        var r = new List<R>(a.Count);
        for (int i = 0; i < a.Count; i++) r.Add(f(a[i]));
        return r;
    }

    public static void forEach<T>(this List<T> a, Action<T> f) { for (int i = 0; i < a.Count; i++) f(a[i]); }
    public static void forEach<T>(this List<T> a, Action<T, double> f) { for (int i = 0; i < a.Count; i++) f(a[i], i); }
    public static void forEach(this double[] a, Action<double> f) { for (int i = 0; i < a.Length; i++) f(a[i]); }
    public static void forEach(this double[] a, Action<double, double> f) { for (int i = 0; i < a.Length; i++) f(a[i], i); }
    public static bool some<T>(this List<T> a, Func<T, bool> f) { for (int i = 0; i < a.Count; i++) if (f(a[i])) return true; return false; }
    public static bool every<T>(this List<T> a, Func<T, bool> f) { for (int i = 0; i < a.Count; i++) if (!f(a[i])) return false; return true; }
    public static bool some<T>(this List<T> a, Func<T, double, bool> f) { for (int i = 0; i < a.Count; i++) if (f(a[i], i)) return true; return false; }
    public static bool every<T>(this List<T> a, Func<T, double, bool> f) { for (int i = 0; i < a.Count; i++) if (!f(a[i], i)) return false; return true; }
    public static double findIndex<T>(this List<T> a, Func<T, bool> f) { for (int i = 0; i < a.Count; i++) if (f(a[i])) return i; return -1; }
    public static bool some(this double[] a, Func<double, bool> f) { for (int i = 0; i < a.Length; i++) if (f(a[i])) return true; return false; }
    public static double reduce(this double[] a, Func<double, double, double> f, double initial)
    {
        double v = initial;
        for (int i = 0; i < a.Length; i++) v = f(v, a[i]);
        return v;
    }

    public static R reduce<T, R>(this List<T> a, Func<R, T, R> f, R initial)
    {
        R v = initial;
        for (int i = 0; i < a.Count; i++) v = f(v, a[i]);
        return v;
    }

    /// <summary>reduce without a start value begins with the first element.</summary>
    public static T reduce<T>(this List<T> a, Func<T, T, T> f)
    {
        if (a.Count == 0) throw new InvalidOperationException("Reduce of empty array with no initial value");
        T v = a[0];
        for (int i = 1; i < a.Count; i++) v = f(v, a[i]);
        return v;
    }
    public static double reduce(this double[] a, Func<double, double, double> f)
    {
        if (a.Length == 0) throw new InvalidOperationException("Reduce of empty array with no initial value");
        double v = a[0];
        for (int i = 1; i < a.Length; i++) v = f(v, a[i]);
        return v;
    }

    public static List<T> filter<T>(this List<T> a, Func<T, bool> f)
    {
        var r = new List<T>();
        for (int i = 0; i < a.Count; i++) if (f(a[i])) r.Add(a[i]);
        return r;
    }

    /// <summary>map whose result is a number[] that is a List&lt;double&gt; in this program.</summary>
    public static List<double> mapNumbers<T>(this IReadOnlyList<T> a, Func<T, double> f) { var r = new List<double>(a.Count); for (int i = 0; i < a.Count; i++) r.Add(f(a[i])); return r; }
    public static List<double> mapNumbers<T>(this IReadOnlyList<T> a, Func<T, double, double> f) { var r = new List<double>(a.Count); for (int i = 0; i < a.Count; i++) r.Add(f(a[i], i)); return r; }
    // Object3D.children is a read-only list in Engine.Three.
    public static double[] map<T>(this IReadOnlyList<T> a, Func<T, double> f) { var r = new double[a.Count]; for (int i = 0; i < r.Length; i++) r[i] = f(a[i]); return r; }
    public static List<R> map<T, R>(this IReadOnlyList<T> a, Func<T, R> f) { var r = new List<R>(a.Count); for (int i = 0; i < a.Count; i++) r.Add(f(a[i])); return r; }
    public static void forEach<T>(this IReadOnlyList<T> a, Action<T> f) { for (int i = 0; i < a.Count; i++) f(a[i]); }
    public static T? find<T>(this List<T> a, Func<T, bool> f) { for (int i = 0; i < a.Count; i++) if (f(a[i])) return a[i]; return default; }
    // number | undefined
    public static T? popValue<T>(this List<T> a) where T : struct { if (a.Count == 0) return null; T v = a[^1]; a.RemoveAt(a.Count - 1); return v; }
    public static T? shiftValue<T>(this List<T> a) where T : struct { if (a.Count == 0) return null; T v = a[0]; a.RemoveAt(0); return v; }
    public static T? findValue<T>(this List<T> a, Func<T, bool> f) where T : struct { for (int i = 0; i < a.Count; i++) if (f(a[i])) return a[i]; return null; }
    public static T? atValue<T>(this List<T> a, double i) where T : struct { int k = (int)(i < 0 ? a.Count + i : i); return k >= 0 && k < a.Count ? a[k] : null; }
    /// <summary>a.push(...items).</summary>
    public static double pushAll<T>(this List<T> a, List<T> items) { a.AddRange(items); return a.Count; }
    /// <summary>a.length = n.</summary>
    public static void setLength<T>(this List<T> a, double n)
    {
        int count = (int)n, before = a.Count;
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(a, count);
        if (count > before) System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a)[before..].Clear();
    }

    public static List<T> splice<T>(this List<T> a, double start, double deleteCount, params ReadOnlySpan<T> items)
    {
        int s = (int)start; if (s < 0) s = Math.Max(0, a.Count + s); s = Math.Min(s, a.Count);
        int n = (int)Math.Clamp(deleteCount, 0, a.Count - s);
        var removed = a.GetRange(s, n);
        a.RemoveRange(s, n);
        a.InsertRange(s, items);
        return removed;
    }

    public static List<T> fill<T>(this List<T> a, T v) { System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a).Fill(v); return a; }
    public static float[] fill(this float[] a, double v) { Array.Fill(a, (float)v); return a; }
    public static int[] fill(this int[] a, double v) { Array.Fill(a, Js.ToInt32(v)); return a; }
    public static uint[] fill(this uint[] a, double v) { Array.Fill(a, Js.ToUint32(v)); return a; }
    public static byte[] fill(this byte[] a, double v) { Array.Fill(a, unchecked((byte)Js.ToInt32(v))); return a; }
    public static float[] slice(this float[] a, double start = 0) => a[(int)start..];
    public static float[] slice(this float[] a, double start, double end) => a[(int)start..(int)end];
    public static string join(this List<double> a, string sep = ",") => string.Join(sep, a.ConvertAll(Js.str));
    public static double push<T>(this List<T> a, params ReadOnlySpan<T> v) { a.AddRange(v); return a.Count; }
    public static List<T> filter<T>(this List<T> a, Func<T, double, bool> f)
    {
        var r = new List<T>();
        for (int i = 0; i < a.Count; i++) if (f(a[i], i)) r.Add(a[i]);
        return r;
    }

    public static List<T> splice<T>(this List<T> a, double start) => a.splice(start, double.PositiveInfinity);
    public static double push<T>(this List<T> a, T v) { a.Add(v); return a.Count; }
    public static double push<T>(this List<T> a, T v, T w) { a.Add(v); a.Add(w); return a.Count; }
    public static double unshift<T>(this List<T> a, T v) { a.Insert(0, v); return a.Count; }
    public static T pop<T>(this List<T> a) { var v = a[^1]; a.RemoveAt(a.Count - 1); return v; }
    public static T shift<T>(this List<T> a) { var v = a[0]; a.RemoveAt(0); return v; }
    public static double indexOf<T>(this List<T> a, T v) => a.IndexOf(v);
    public static bool includes<T>(this List<T> a, T v) => a.Contains(v);
    public static double indexOf(this double[] a, double v) => Array.IndexOf(a, v);
    public static bool includes(this double[] a, double v) => Array.IndexOf(a, v) >= 0;
    public static List<T> slice<T>(this IReadOnlyList<T> a, double start = 0, double end = double.PositiveInfinity)
    {
        int n = a.Count, s = At(start), e = At(end);
        var r = new List<T>(Math.Max(0, e - s));
        for (int i = s; i < e; i++) r.Add(a[i]);
        return r;
        int At(double x) => (int)Math.Clamp(Math.Truncate(x < 0 ? n + x : x), 0, n);
    }
    public static List<T> slice<T>(this List<T> a, double start = 0) => a.GetRange((int)start, a.Count - (int)start);
    public static List<T> slice<T>(this List<T> a, double start, double end) => a.GetRange((int)start, (int)end - (int)start);
    public static double[] slice(this double[] a, double start = 0) => a[(int)start..];
    public static double[] slice(this double[] a, double start, double end) => a[(int)start..(int)end];
    public static List<T> concat<T>(this List<T> a, List<T> b) { var r = new List<T>(a); r.AddRange(b); return r; }
    public static string join<T>(this List<T> a, string sep = ",") => string.Join(sep, a);
    public static List<T> sort<T>(this List<T> a, Func<T, T, double> f) { a.Sort((x, y) => Math.Sign(f(x, y))); return a; }
    public static double[] fill(this double[] a, double v) { Array.Fill(a, v); return a; }
    public static double[] fill(this double[] a, double v, double start, double end = double.PositiveInfinity) { Part<double>(a, start, end).Fill(v); return a; }
    public static float[] fill(this float[] a, double v, double start, double end = double.PositiveInfinity) { Part<float>(a, start, end).Fill((float)v); return a; }
    public static byte[] fill(this byte[] a, double v, double start, double end = double.PositiveInfinity) { Part<byte>(a, start, end).Fill(unchecked((byte)Js.ToInt32(v))); return a; }
    public static ushort[] fill(this ushort[] a, double v) { Array.Fill(a, unchecked((ushort)Js.ToInt32(v))); return a; }
    public static short[] fill(this short[] a, double v) { Array.Fill(a, unchecked((short)Js.ToInt32(v))); return a; }
    public static sbyte[] fill(this sbyte[] a, double v) { Array.Fill(a, unchecked((sbyte)Js.ToInt32(v))); return a; }
    private static Span<T> Part<T>(Span<T> a, double start, double end)
    {
        int n = a.Length, s = At(start), e = At(end);
        return a.Slice(s, Math.Max(0, e - s));
        int At(double x) => (int)Math.Clamp(Math.Truncate(x < 0 ? n + x : x), 0, n);
    }
    public static T[] copyWithin<T>(this T[] a, double target, double start = 0, double end = double.PositiveInfinity) { Move<T>(a, target, start, end); return a; }
    public static List<T> copyWithin<T>(this List<T> a, double target, double start = 0, double end = double.PositiveInfinity)
    {
        Move(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(a), target, start, end);
        return a;
    }
    private static void Move<T>(Span<T> a, double target, double start, double end)
    {
        Span<T> to = Part(a, target, double.PositiveInfinity), from = Part(a, start, end);
        from[..Math.Min(from.Length, to.Length)].CopyTo(to);
    }
    public static float[] subarray(this float[] a, double start, double end) => a[(int)start..(int)end];
    public static uint[] subarray(this uint[] a, double start, double end) => a[(int)start..(int)end];
    public static void set(this float[] a, float[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this uint[] a, uint[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this byte[] a, byte[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this ushort[] a, ushort[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this int[] a, int[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this short[] a, short[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this sbyte[] a, sbyte[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
}

/// <summary>JS String methods. Comparisons are ordinal, as in JS.</summary>
public static class JsString
{
    public static string replace(this string s, string from, string to)
    {
        int i = s.IndexOf(from, StringComparison.Ordinal);
        return i < 0 ? s : string.Concat(s.AsSpan(0, i), to, s.AsSpan(i + from.Length));
    }
    public static string replaceAll(this string s, string from, string to) => s.Replace(from, to, StringComparison.Ordinal);
    public static List<string> split(this string s, string by) => by.Length == 0 ? [.. s.Select(c => c.ToString())] : [.. s.Split(by)];
    public static string trim(this string s) => s.Trim();
    public static bool startsWith(this string s, string v) => s.StartsWith(v, StringComparison.Ordinal);
    public static bool endsWith(this string s, string v) => s.EndsWith(v, StringComparison.Ordinal);
    public static bool includes(this string s, string v) => s.Contains(v, StringComparison.Ordinal);
    public static double indexOf(this string s, string v) => s.IndexOf(v, StringComparison.Ordinal);
    public static string padStart(this string s, double n, string fill = " ") { while (s.Length < n) s = fill[..Math.Min(fill.Length, (int)n - s.Length)] + s; return s; }
    public static string padEnd(this string s, double n, string fill = " ") { while (s.Length < n) s += fill[..Math.Min(fill.Length, (int)n - s.Length)]; return s; }
    public static string toUpperCase(this string s) => s.ToUpperInvariant();
    public static string toLowerCase(this string s) => s.ToLowerInvariant();
    public static string slice(this string s, double start, double end = double.PositiveInfinity)
    {
        int from = At(start, s.Length), to = At(end, s.Length);
        return from < to ? s[from..to] : "";
        static int At(double x, int n) => (int)Math.Clamp(x < 0 ? n + x : x, 0, n);
    }
    public static double charCodeAt(this string s, double i) => i >= 0 && i < s.Length ? s[(int)i] : double.NaN;
}

/// <summary>JS Set and Map methods on HashSet and Dictionary.</summary>
public static class JsCollections
{
    public static bool has<T>(this HashSet<T> s, T v) => s.Contains(v);
    public static HashSet<T> add<T>(this HashSet<T> s, T v) { s.Add(v); return s; }
    public static bool delete<T>(this HashSet<T> s, T v) => s.Remove(v);
    public static void clear<T>(this HashSet<T> s) => s.Clear();
    public static bool has<K, V>(this Dictionary<K, V> m, K k) where K : notnull => m.ContainsKey(k);
    public static V? get<K, V>(this Dictionary<K, V> m, K k) where K : notnull where V : class? => m.TryGetValue(k, out var v) ? v : null;
    /// <summary>Map.get on numbers and booleans: null when the key is missing, where get would give 0.</summary>
    public static V? getValue<K, V>(this Dictionary<K, V> m, K k) where K : notnull where V : struct => m.TryGetValue(k, out var v) ? v : null;
    public static Dictionary<K, V> set<K, V>(this Dictionary<K, V> m, K k, V v) where K : notnull { m[k] = v; return m; }
    public static bool delete<K, V>(this Dictionary<K, V> m, K k) where K : notnull => m.Remove(k);
    public static void clear<K, V>(this Dictionary<K, V> m) where K : notnull => m.Clear();
}

/// <summary>Map.get of numbers and other values: a missing key is undefined (null), not 0.</summary>
public static class JsValueMap
{
    public static V? get<K, V>(this Dictionary<K, V> m, K k) where K : notnull where V : struct => m.TryGetValue(k, out var v) ? v : null;
}

/// <summary>JS WeakMap: a key is compared by identity and does not stay alive because of the map.</summary>
public static class JsWeakMap
{
    public static bool has<K, V>(this ConditionalWeakTable<K, V> m, K k) where K : class where V : class? => m.TryGetValue(k, out _);
    public static V? get<K, V>(this ConditionalWeakTable<K, V> m, K k) where K : class where V : class? => m.TryGetValue(k, out var v) ? v : null;
    public static ConditionalWeakTable<K, V> set<K, V>(this ConditionalWeakTable<K, V> m, K k, V v) where K : class where V : class? { m.AddOrUpdate(k, v); return m; }
    public static bool delete<K, V>(this ConditionalWeakTable<K, V> m, K k) where K : class where V : class? => m.Remove(k);
}

/// <summary>JSON.parse into the type the TypeScript declares. A value of another type throws, naming the place.</summary>
public readonly struct JsJson(System.Text.Json.JsonElement value, string at)
{
    public static T parse<T>(string text, Func<JsJson, T> read)
    {
        using var document = System.Text.Json.JsonDocument.Parse(text, new System.Text.Json.JsonDocumentOptions { MaxDepth = 512 });
        return read(new(document.RootElement, "value"));
    }
    /// <summary>null, or a field that is missing.</summary>
    public bool None => value.ValueKind is System.Text.Json.JsonValueKind.Undefined or System.Text.Json.JsonValueKind.Null;
    public JsJson this[string name] => new(value.TryGetProperty(name, out var v) ? v : default, at + "." + name);
    private System.Text.Json.JsonElement As(System.Text.Json.JsonValueKind kind) => value.ValueKind == kind ? value
        : throw new InvalidOperationException($"JSON.parse: {at} is {value.ValueKind}, and the TypeScript type says {kind}.");
    public double Number() => As(System.Text.Json.JsonValueKind.Number).GetDouble();
    public string String() => As(System.Text.Json.JsonValueKind.String).GetString()!;
    public bool Bool() => value.ValueKind == System.Text.Json.JsonValueKind.True || !(As(System.Text.Json.JsonValueKind.False).ValueKind == System.Text.Json.JsonValueKind.False);
    public double[] Numbers() { var a = As(System.Text.Json.JsonValueKind.Array); var r = new double[a.GetArrayLength()]; for (int i = 0; i < r.Length; i++) r[i] = Entry(a, i).Number(); return r; }
    public List<T> Items<T>(Func<JsJson, T> read) { var a = As(System.Text.Json.JsonValueKind.Array); int n = a.GetArrayLength(); var r = new List<T>(n); for (int i = 0; i < n; i++) r.Add(read(Entry(a, i))); return r; }
    public Dictionary<string, T> Record<T>(Func<JsJson, T> read) { var r = new Dictionary<string, T>(); foreach (var p in As(System.Text.Json.JsonValueKind.Object).EnumerateObject()) r[p.Name] = read(new(p.Value, at + "." + p.Name)); return r; }
    public T Object<T>(Func<JsJson, T> read) { As(System.Text.Json.JsonValueKind.Object); return read(this); }
    private JsJson Entry(System.Text.Json.JsonElement a, int i) => new(a[i], $"{at}[{i}]");
}
