using System.Runtime.InteropServices;
namespace Microsoft.JavaScript.NodeApi;

public enum JSTypedArrayType { None, Float32, Int32, Float64 }
public enum Kind { Undefined, Null, Number, Object, Array, Other }

public readonly unsafe struct JSValue(int handle)
{
    [DllImport("__Internal")] static extern int fish_get(int h, char* name);
    [DllImport("__Internal")] static extern int fish_index(int h, int i);
    [DllImport("__Internal")] static extern int fish_number(double value);
    [DllImport("__Internal")] static extern void fish_put(int h, char* name, int value);
    [DllImport("__Internal")] static extern void fish_invoke(int h, char* name, int a, int b, int c);
    [DllImport("__Internal")] static extern double fish_num(int h);
    [DllImport("__Internal")] static extern int fish_kind(int h);
    [DllImport("__Internal")] static extern int fish_array_type(int h);
    [DllImport("__Internal")] static extern int fish_length(int h);
    [DllImport("__Internal")] static extern nint fish_pointer(int h, int elementType);

    private readonly int id = handle;
    public static JSValue Undefined => default;
    public JSValue this[string name]
    {
        get { fixed (char* p = name) return new(fish_get(id, p)); }
        set { fixed (char* p = name) fish_put(id, p, value.id); }
    }
    public JSValue this[int i] => new(fish_index(id, i));
    public void CallMethod(string name, JSValue a, JSValue b = default, JSValue c = default)
    {
        fixed (char* p = name) fish_invoke(id, p, a.id, b.id, c.id);
    }
    public static explicit operator JSValue(double v) => new(fish_number(v));
    public static explicit operator bool(JSValue v) => Engine.Js.Offload.JsNum.Truthy(v.GetValueDouble());
    public Kind TypeOf() => (Kind)fish_kind(id);
    public bool IsObject() => TypeOf() is Kind.Object or Kind.Array;
    public bool IsNumber() => TypeOf() == Kind.Number;
    public bool IsUndefined() => id == 0 || TypeOf() == Kind.Undefined;
    public bool IsNullOrUndefined() => TypeOf() is Kind.Undefined or Kind.Null;
    public JSValue CoerceToNumber() => (JSValue)GetValueDouble();
    public double GetValueDouble() => fish_num(id);
    public bool IsArray() => TypeOf() == Kind.Array;
    public int GetArrayLength() => fish_length(id);
    public bool IsTypedArray() => fish_array_type(id) != 0;
    public int GetTypedArrayLength(out JSTypedArrayType type)
    {
        type = (JSTypedArrayType)fish_array_type(id);
        return fish_length(id);
    }
    public Span<T> GetTypedArrayData<T>() where T : unmanaged
    {
        int type = typeof(T) == typeof(float) ? 1 : typeof(T) == typeof(int) ? 2 : 3;
        return new Span<T>((void*)fish_pointer(id, type), fish_length(id));
    }
}
