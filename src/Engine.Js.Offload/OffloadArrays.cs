using System.Runtime.CompilerServices;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Offload;

/// <summary>A Float32Array of the page, in place (V8 keeps a typed array's memory where it is while the array lives).
/// Reads give a double (NaN outside the array, as JS's undefined in arithmetic); a write rounds to float32 like the typed
/// array's store, and a write outside the array does nothing (as in JS).</summary>
public readonly unsafe struct F32
{
    public readonly float* P;
    public readonly int N;
    public F32(float* p, int n) { P = p; N = n; }
    public double this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => (uint)i < (uint)N ? P[i] : double.NaN;
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set { if ((uint)i < (uint)N) P[i] = (float)value; }
    }
    public double this[double i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => this[JsNum.Index(i)];
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set => this[JsNum.Index(i)] = value;
    }
    public double length => N;
    public nint Address => (nint)P;
    public long Bytes => (long)N * sizeof(float);
    public void fill(double v) => new Span<float>(P, N).Fill((float)v);
}

/// <summary>A Float64Array of the page, in place.</summary>
public readonly unsafe struct F64
{
    public readonly double* P;
    public readonly int N;
    public F64(double* p, int n) { P = p; N = n; }
    public double this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => (uint)i < (uint)N ? P[i] : double.NaN;
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set { if ((uint)i < (uint)N) P[i] = value; }
    }
    public double this[double i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => this[JsNum.Index(i)];
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set => this[JsNum.Index(i)] = value;
    }
    public double length => N;
    public nint Address => (nint)P;
    public long Bytes => (long)N * sizeof(double);
    public void fill(double v) => new Span<double>(P, N).Fill(v);
}

/// <summary>An Int32Array of the page, in place. A read outside the array stops the call (JS_OFFLOAD_RANGE: JS would
/// read undefined, which an int cannot hold); a write outside does nothing (as in JS). A number written is ToInt32.</summary>
public readonly unsafe struct I32
{
    public readonly int* P;
    public readonly int N;
    public I32(int* p, int n) { P = p; N = n; }
    public int this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => (uint)i < (uint)N ? P[i] : Outside(i, N);
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set { if ((uint)i < (uint)N) P[i] = value; }
    }
    public int this[double i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)] get => this[JsNum.Index(i)];
        [MethodImpl(MethodImplOptions.AggressiveInlining)] set => this[JsNum.Index(i)] = value;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Outside(int i, int n) => throw OffloadException.Range(i, n);
    /// <summary>Stores a number (ToInt32, as the typed array does).</summary>
    public void Set(int i, double v) { if ((uint)i < (uint)N) P[i] = JsNum.ToInt32(v); }
    public void Set(double i, double v) => Set(JsNum.Index(i), v);
    /// <summary><c>a[i]++</c>: the old value (the store wraps like ToInt32).</summary>
    public int PostIncrement(int i) { int v = this[i]; this[i] = unchecked(v + 1); return v; }
    public int PostDecrement(int i) { int v = this[i]; this[i] = unchecked(v - 1); return v; }
    public int PostIncrement(double i) => PostIncrement(JsNum.Index(i));
    public int PostDecrement(double i) => PostDecrement(JsNum.Index(i));
    public double length => N;
    public nint Address => (nint)P;
    public long Bytes => (long)N * sizeof(int);
    public void fill(double v) => new Span<int>(P, N).Fill(JsNum.ToInt32(v));
}

/// <summary>Reads from the page (on the JS thread only: never inside a parallel loop).</summary>
public static class JsRead
{
    public static unsafe F32 F32(JSValue v, string what)
    {
        if (!v.IsTypedArray()) throw OffloadException.Type(what, "a Float32Array", v);
        var data = v.GetTypedArrayData<float>();
        int n = v.GetTypedArrayLength(out var type);
        if (type != JSTypedArrayType.Float32) throw OffloadException.Type(what, "a Float32Array", v);
        fixed (float* p = data) return new F32(p, n);
    }

    public static unsafe F64 F64(JSValue v, string what)
    {
        if (!v.IsTypedArray()) throw OffloadException.Type(what, "a Float64Array", v);
        var data = v.GetTypedArrayData<double>();
        int n = v.GetTypedArrayLength(out var type);
        if (type != JSTypedArrayType.Float64) throw OffloadException.Type(what, "a Float64Array", v);
        fixed (double* p = data) return new F64(p, n);
    }

    public static unsafe I32 I32(JSValue v, string what)
    {
        if (!v.IsTypedArray()) throw OffloadException.Type(what, "an Int32Array", v);
        var data = v.GetTypedArrayData<int>();
        int n = v.GetTypedArrayLength(out var type);
        if (type != JSTypedArrayType.Int32) throw OffloadException.Type(what, "an Int32Array", v);
        fixed (int* p = data) return new I32(p, n);
    }

    /// <summary>A number (undefined and other values: ToNumber as JS arithmetic would, NaN for undefined).</summary>
    public static double Num(JSValue v) => v.IsNumber() ? v.GetValueDouble() : v.IsUndefined() ? double.NaN : v.CoerceToNumber().GetValueDouble();
    /// <summary><c>v ?? fallback</c> for an optional number.</summary>
    public static double NumOr(JSValue v, double fallback) => v.IsNullOrUndefined() ? fallback : Num(v);
    public static bool Bool(JSValue v) => (bool)v;

    /// <summary>A plain array of numbers (or a tuple) copied into <paramref name="into"/> (resized only when the length
    /// changes; a hole is NaN).</summary>
    public static void Numbers(JSValue v, ref double[] into, string what)
    {
        if (!v.IsArray()) throw OffloadException.Type(what, "an array of numbers", v);
        int n = v.GetArrayLength();
        if (into == null || into.Length != n) into = new double[n];
        for (int i = 0; i < n; i++) into[i] = Num(v[i]);
    }

    /// <summary>One number property of each object of an array (count from <see cref="Length"/>) into
    /// <paramref name="into"/>: the converted code reads arrays of number-only objects as columns.</summary>
    public static void Column(JSValue array, int count, string field, ref double[] into, string what)
    {
        if (into == null || into.Length != count) into = new double[count];
        for (int i = 0; i < count; i++)
        {
            var o = array[i];
            into[i] = o.IsObject() ? Num(o[field]) : throw OffloadException.Type($"{what}[{i}]", "an object", o);
        }
    }

    public static int Length(JSValue v, string what) => v.IsArray() ? v.GetArrayLength() : throw OffloadException.Type(what, "an array", v);
}

/// <summary>Writes to the page (on the JS thread only). Each returns the value written, as a JS assignment does.</summary>
public static class JsWrite
{
    public static double Num(JSValue o, string name, double v) { o[name] = (JSValue)v; return v; }
    public static int Int(JSValue o, string name, int v) { o[name] = (JSValue)(double)v; return v; }
}

/// <summary>Element reads of a copied number array with JS's answer outside it (NaN).</summary>
public static class JsArrayRead
{
    public static double At(double[] a, int i) => (uint)i < (uint)a.Length ? a[i] : double.NaN;
    public static double At(double[] a, double i) => At(a, JsNum.Index(i));
}

/// <summary>A converted method stopped: the call throws into JS with the code.</summary>
public sealed class OffloadException(string code, string detail) : Exception(code + ": " + detail)
{
    public string Code { get; } = code;
    public static OffloadException Range(int i, int n) => new("JS_OFFLOAD_RANGE", $"an Int32Array read at {i} outside its {n} elements (JS reads undefined there; the converted code stops)");
    public static OffloadException Type(string what, string want, JSValue v) => new("JS_OFFLOAD_TYPE", $"{what} is {Describe(v)}, the converted code needs {want} (the TypeScript type said so)");
    private static string Describe(JSValue v)
    {
        if (v.IsTypedArray()) { v.GetTypedArrayLength(out var t); return "a " + t + " typed array"; }
        return v.TypeOf().ToString().ToLowerInvariant();
    }
}
