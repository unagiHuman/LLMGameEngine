// JS number semantics kept by ts2cs output. Generated file content: copied unchanged by ts2cs.
#nullable enable
using System.Globalization;

namespace Ts2Cs;

/// <summary>JS operators on numbers (number = double).</summary>
public static class Js
{
    public static int ToInt32(double x)
    {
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
        double a = Math.Abs(x);
        if (a >= 1e21 || a < 1e-6) return x.ToString("R", CultureInfo.InvariantCulture).Replace("E+", "e+").Replace("E-", "e-");
        return x.ToString("R", CultureInfo.InvariantCulture);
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
    public static V? get<K, V>(this Dictionary<K, V> m, K k) where K : notnull => m.TryGetValue(k, out var v) ? v : default;
    public static Dictionary<K, V> set<K, V>(this Dictionary<K, V> m, K k, V v) where K : notnull { m[k] = v; return m; }
    public static bool delete<K, V>(this Dictionary<K, V> m, K k) where K : notnull => m.Remove(k);
    public static void clear<K, V>(this Dictionary<K, V> m) where K : notnull => m.Clear();
}
