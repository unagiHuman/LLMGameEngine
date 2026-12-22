// JS number semantics kept by ts2cs output. Generated file content: copied unchanged by ts2cs.
#nullable enable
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
    /// <summary><c>a || b</c> on numbers.</summary>
    public static double or(double a, double b) => truthy(a) ? a : b;
    /// <summary><c>a &amp;&amp; b</c> on numbers.</summary>
    public static double and(double a, double b) => truthy(a) ? b : a;
    public static double num(bool b) => b ? 1 : 0;

    public static int idx(double x) => (int)x;

    /// <summary>Index data for BufferGeometry.setIndex (Engine.Three takes int[]).</summary>
    public static int[] indices(uint[] a)
    {
        var r = new int[a.Length];
        for (int i = 0; i < a.Length; i++) r[i] = checked((int)a[i]);
        return r;
    }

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

    public static string str(double? x) => x is { } v ? str(v) : "undefined";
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
    public static T? find<T>(this List<T> a, Func<T, bool> f) where T : class { for (int i = 0; i < a.Count; i++) if (f(a[i])) return a[i]; return null; }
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

    public static List<T> filter<T>(this List<T> a, Func<T, bool> f)
    {
        var r = new List<T>();
        for (int i = 0; i < a.Count; i++) if (f(a[i])) r.Add(a[i]);
        return r;
    }

    public static List<T> filter<T>(this List<T> a, Func<T, double, bool> f)
    {
        var r = new List<T>();
        for (int i = 0; i < a.Count; i++) if (f(a[i], i)) r.Add(a[i]);
        return r;
    }

    /// <summary>JS splice: a negative start counts from the end; the removed items are returned.</summary>
    public static List<T> splice<T>(this List<T> a, double start) => a.splice(start, double.PositiveInfinity);
    public static List<T> splice<T>(this List<T> a, double start, double count)
    {
        int s = (int)Math.Clamp(Math.Truncate(start < 0 ? a.Count + start : start), 0, a.Count), n = (int)Math.Clamp(Math.Truncate(count), 0, a.Count - s);
        var r = a.GetRange(s, n); a.RemoveRange(s, n); return r;
    }
    public static List<T> splice<T>(this List<T> a, double start, double count, T v)
    {
        int s = (int)Math.Clamp(Math.Truncate(start < 0 ? a.Count + start : start), 0, a.Count);
        var r = a.splice(start, count); a.Insert(s, v); return r;
    }

    public static double push<T>(this List<T> a, T v) { a.Add(v); return a.Count; }
    public static double push<T>(this List<T> a, T v, T w) { a.Add(v); a.Add(w); return a.Count; }
    public static double unshift<T>(this List<T> a, T v) { a.Insert(0, v); return a.Count; }
    public static T pop<T>(this List<T> a) { var v = a[^1]; a.RemoveAt(a.Count - 1); return v; }
    public static T shift<T>(this List<T> a) { var v = a[0]; a.RemoveAt(0); return v; }
    public static double indexOf<T>(this List<T> a, T v) => a.IndexOf(v);
    public static bool includes<T>(this List<T> a, T v) => a.Contains(v);
    public static double indexOf(this double[] a, double v) => Array.IndexOf(a, v);
    public static bool includes(this double[] a, double v) => Array.IndexOf(a, v) >= 0;
    public static List<T> slice<T>(this List<T> a, double start = 0) => a.GetRange((int)start, a.Count - (int)start);
    public static List<T> slice<T>(this List<T> a, double start, double end) => a.GetRange((int)start, (int)end - (int)start);
    public static double[] slice(this double[] a, double start = 0) => a[(int)start..];
    public static double[] slice(this double[] a, double start, double end) => a[(int)start..(int)end];
    public static List<T> concat<T>(this List<T> a, List<T> b) { var r = new List<T>(a); r.AddRange(b); return r; }
    public static string join<T>(this List<T> a, string sep = ",") => string.Join(sep, a);
    public static List<T> sort<T>(this List<T> a, Func<T, T, double> f) { a.Sort((x, y) => Math.Sign(f(x, y))); return a; }
    public static double[] fill(this double[] a, double v) { Array.Fill(a, v); return a; }
    public static double[] fill(this double[] a, double v, double start, double end = double.PositiveInfinity) { Part(a, start, end).Fill(v); return a; }
    public static float[] fill(this float[] a, double v) { Array.Fill(a, (float)v); return a; }
    public static float[] fill(this float[] a, double v, double start, double end = double.PositiveInfinity) { Part(a, start, end).Fill((float)v); return a; }
    public static byte[] fill(this byte[] a, double v) { Array.Fill(a, unchecked((byte)Js.ToInt32(v))); return a; }
    public static byte[] fill(this byte[] a, double v, double start, double end = double.PositiveInfinity) { Part(a, start, end).Fill(unchecked((byte)Js.ToInt32(v))); return a; }
    public static ushort[] fill(this ushort[] a, double v) { Array.Fill(a, unchecked((ushort)Js.ToInt32(v))); return a; }
    public static uint[] fill(this uint[] a, double v) { Array.Fill(a, Js.ToUint32(v)); return a; }
    public static int[] fill(this int[] a, double v) { Array.Fill(a, Js.ToInt32(v)); return a; }
    private static Span<T> Part<T>(T[] a, double start, double end)
    {
        int At(double x) => (int)Math.Clamp(Math.Truncate(x < 0 ? a.Length + x : x), 0, a.Length);
        int s = At(start);
        return a.AsSpan(s, Math.Max(0, At(end) - s));
    }
    public static float[] subarray(this float[] a, double start, double end) => a[(int)start..(int)end];
    public static uint[] subarray(this uint[] a, double start, double end) => a[(int)start..(int)end];
    public static void set(this float[] a, float[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
    public static void set(this uint[] a, uint[] from, double offset = 0) => Array.Copy(from, 0, a, (int)offset, from.Length);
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
    public static Dictionary<K, V> set<K, V>(this Dictionary<K, V> m, K k, V v) where K : notnull { m[k] = v; return m; }
    public static bool delete<K, V>(this Dictionary<K, V> m, K k) where K : notnull => m.Remove(k);
    public static void clear<K, V>(this Dictionary<K, V> m) where K : notnull => m.Clear();
}

/// <summary>Map.get of numbers and other values: a missing key is undefined (null), not 0.</summary>
public static class JsValueMap
{
    public static V? get<K, V>(this Dictionary<K, V> m, K k) where K : notnull where V : struct => m.TryGetValue(k, out var v) ? v : null;
}
