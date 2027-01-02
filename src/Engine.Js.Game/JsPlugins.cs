using System.Runtime.InteropServices;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>One argument of a plugin's function: a typed array of the page (Data, Length in elements) or a number.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct JsPluginSlot { public nint Data; public long Length; public double Number; }

/// <summary>A game's own native libraries (C# compiled ahead of time, or C). Every exported function has one shape:
/// double name(JsPluginSlot* slots, int count). The arrays are the page's own memory, valid during the call only.</summary>
internal sealed unsafe class JsPlugins : IJsPageExtension
{
    private const int MaxArguments = 16;
    private static readonly string[] kinds = ["f32", "f64", "i32", "u32", "u8"];

    // <product>/plugins/<name>.dylib (.dll) beside a desktop game's page; an iPhone app keeps code in Frameworks/ only.
    private static string File(string root, string name) => OperatingSystem.IsIOS()
        ? Path.Combine(AppContext.BaseDirectory, "Frameworks", name + ".framework", name)
        : Path.Combine(root, "plugins", name + (OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so"));

    public void Setup(JsPageExtensionContext context)
    {
        var plugins = JSValue.CreateObject();
        string root = context.Root;
        plugins["has"] = JSValue.CreateFunction("has", a => System.IO.File.Exists(File(root, Name(a[0]))));
        // bind(plugin, function, "f32,f32,number") gives the function for the page.
        plugins["bind"] = JSValue.CreateFunction("bind", a =>
        {
            string plugin = Name(a[0]), function = (string)a[1];
            string[] shape = ((string)a[2]).Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (shape.Length > MaxArguments) throw new JsGameException($"JS_PLUGIN_ARGUMENTS: {plugin}.{function} has more than {MaxArguments}");
            foreach (string s in shape) if (s != "number" && !kinds.Contains(s)) throw new JsGameException($"JS_PLUGIN_ARGUMENTS: {plugin}.{function}: \"{s}\" is not number, {string.Join(", ", kinds)}");
            string file = File(root, plugin);
            if (!NativeLibrary.TryLoad(file, out nint library)) throw new JsGameException($"JS_PLUGIN_LOAD: {plugin} ({(System.IO.File.Exists(file) ? "it does not fit this machine, or is not signed" : "no such library")})");
            if (!NativeLibrary.TryGetExport(library, function, out nint entry)) throw new JsGameException($"JS_PLUGIN_FUNCTION: {plugin} does not export {function}");
            var call = (delegate* unmanaged<JsPluginSlot*, int, double>)entry;
            return JSValue.CreateFunction(function, args =>
            {
                if (args.Length != shape.Length) throw new JsGameException($"JS_PLUGIN_ARGUMENTS: {plugin}.{function} takes {shape.Length}, not {args.Length}");
                var slots = stackalloc JsPluginSlot[MaxArguments];
                for (int i = 0; i < shape.Length; i++)
                    slots[i] = shape[i] switch
                    {
                        "number" => new() { Number = (double)args[i] },
                        "f32" => Slot<float>(args[i]), "f64" => Slot<double>(args[i]), "i32" => Slot<int>(args[i]), "u32" => Slot<uint>(args[i]),
                        _ => Slot<byte>(args[i]),
                    };
                return call(slots, shape.Length);
            });
        });
        var global = context.Global;
        global["__enginePlugins"] = plugins;
    }

    private static string Name(JSValue value)
    {
        string name = (string)value;
        return name.Length is > 0 and <= 40 && name.All(c => char.IsAsciiLetterOrDigit(c)) ? name : throw new JsGameException("JS_PLUGIN_NAME: letters and digits only");
    }
    private static JsPluginSlot Slot<T>(JSValue value) where T : struct
    {
        var data = value.GetTypedArrayData<T>(); // the page's own memory: no garbage collector moves it
        return new() { Data = (nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref MemoryMarshal.GetReference(data)), Length = data.Length };
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;
}
