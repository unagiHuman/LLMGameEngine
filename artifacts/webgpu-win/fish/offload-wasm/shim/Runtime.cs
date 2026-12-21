using Engine.Simulation.Fast;
using Microsoft.JavaScript.NodeApi;
using System.Runtime.InteropServices;

namespace Engine.Js.Offload;

internal abstract class OffloadMethod
{
    public abstract string Key { get; }
    public abstract string Files { get; }
    public abstract JSValue Call(in OffloadCall call);
}

internal readonly record struct OffloadCall(int Instance)
{
    public JSValue Self => new(1);
    public JSValue Arg(int index) => new JSValue(2)[index];
    public JSValue Module(string file, string name) => new JSValue(3)[file][name];
}

internal static class OffloadRuntime
{
    private static readonly Dictionary<string, OffloadMethod> Methods = new();
    private static readonly string[] Keys = ["deposit", "step", "write"];
    private static bool enabled;
    public static FastJobPool Pool { get; private set; } = null!;
    public static void Enable() => enabled = true;
    public static void Register(OffloadMethod method) => Methods.Add(method.Key, method);

    private static nint error;
    private static int Fail(Exception e)
    {
        Marshal.FreeCoTaskMem(error);
        error = Marshal.StringToCoTaskMemUTF8(e.ToString());
        return -1;
    }

    [UnmanagedCallersOnly(EntryPoint = "fish_error")]
    public static nint Error() => error;

    [UnmanagedCallersOnly(EntryPoint = "fish_init")]
    public static int Init(int threads)
    {
        try
        {
            if (!enabled || Methods.Count != Keys.Length || Pool != null) throw new InvalidOperationException();
            Pool = new FastJobPool(threads);
            return Pool.Threads;
        }
        catch (Exception e) { return Fail(e); }
    }

    [UnmanagedCallersOnly(EntryPoint = "fish_alloc")]
    public static unsafe nint Allocate(int bytes) => (nint)NativeMemory.Alloc((nuint)bytes);

    [UnmanagedCallersOnly(EntryPoint = "fish_call")]
    public static int Call(int method, int instance)
    {
        try
        {
            var result = Methods["ts/school.ts:School." + Keys[method]].Call(new OffloadCall(instance));
            return result.IsUndefined() ? 0 : throw new InvalidOperationException();
        }
        catch (Exception e) { return Fail(e); }
    }
}
