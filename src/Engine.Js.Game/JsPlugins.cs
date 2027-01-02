using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>One argument of a plugin's function: a typed array of the page (Data, Length in elements) or a number. One more slot
/// after the last argument takes a failure's text: Data has room for Number bytes, Length is what the plugin wrote.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct JsPluginSlot { public nint Data; public long Length; public double Number; }

/// <summary>The C# half of js/engine/plugins.js: a game's own libraries (plugins/&lt;name&gt; of the game; the SDK's plugins.ps1 builds
/// them). Every function has one native shape, double engine_plugin_&lt;name&gt;(JsPluginSlot* slots, int count), around what the
/// author wrote. The arrays are the page's own memory, valid during the call only.
/// A development build has C# as an ordinary .dll; products have native libraries.</summary>
internal sealed unsafe class JsPlugins : IJsPageExtension
{
    internal const int MaxArguments = 16;
    private const int FailureBytes = 400;
    private static readonly Dictionary<string, Func<string, nint>> opened = []; // one process keeps a library through all reloads
    /// <summary>--plugin-check: every call also runs the TypeScript version and compares.</summary>
    internal static bool Compare;

    private static string Folder(string root)
    {
        string beside = Path.Combine(root, "plugins");
        return Directory.Exists(beside) || !OperatingSystem.IsMacOS() ? beside : Path.Combine(AppContext.BaseDirectory, "../Resources/plugins"); // a Mac app
    }
    // Apple wants code in Frameworks/, as one framework each on an iPhone.
    private static string Library(string folder, string name, string file)
    {
        if (OperatingSystem.IsIOS()) return Path.Combine(AppContext.BaseDirectory, "Frameworks", name + ".framework", name);
        string beside = Path.Combine(folder, file);
        return File.Exists(beside) || !OperatingSystem.IsMacOS() ? beside : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../Frameworks", file));
    }

    public void Setup(JsPageExtensionContext context)
    {
        string folder = Folder(context.Root), list = Path.Combine(folder, "plugins.json");
        if (!File.Exists(list)) return; // js/engine/plugins.js then runs the TypeScript versions, as in a browser
        var shapes = new Dictionary<(string, string), (string[] Shape, string File)>();
        var tolerances = JSValue.CreateObject();
        using (var json = JsonDocument.Parse(File.ReadAllBytes(list)))
            foreach (var plugin in json.RootElement.EnumerateObject())
            {
                tolerances[plugin.Name] = plugin.Value.GetProperty("tolerance").GetDouble();
                string file = Library(folder, plugin.Name, plugin.Value.GetProperty("library").GetString());
                foreach (var f in plugin.Value.GetProperty("functions").EnumerateObject())
                    shapes[(plugin.Name, f.Name)] = (f.Value.EnumerateArray().Select(x => x.GetString()).ToArray(), file);
            }
        var host = JSValue.CreateObject();
        host["compare"] = Compare;
        host["tolerances"] = tolerances;
        host["bind"] = JSValue.CreateFunction("bind", a =>
        {
            string plugin = (string)a[0], function = (string)a[1];
            if (!shapes.TryGetValue((plugin, function), out var found)) throw new JsGameException($"JS_PLUGIN_FUNCTION: plugins/{plugin}/plugin.json does not name {function}");
            return Bind(plugin, function, found.Shape, Open(plugin, found.File)(function));
        });
        var global = context.Global;
        global["__enginePlugins"] = host;
    }

    private static JSValue Bind(string plugin, string function, string[] shape, nint entry)
    {
        var call = (delegate* unmanaged<JsPluginSlot*, int, double>)entry;
        return JSValue.CreateFunction(function, args =>
        {
            if (args.Length != shape.Length) throw new JsGameException($"JS_PLUGIN_ARGUMENTS: {plugin}.{function} takes {shape.Length}, not {args.Length}");
            var slots = stackalloc JsPluginSlot[MaxArguments + 1];
            byte* failure = stackalloc byte[FailureBytes];
            for (int i = 0; i < shape.Length; i++)
                slots[i] = shape[i] switch
                {
                    "number" when args[i].TypeOf() == JSValueType.Number => new() { Number = (double)args[i] },
                    "f32" when args[i].Is<JSTypedArray<float>>() => Slot<float>(args[i]),
                    "f64" when args[i].Is<JSTypedArray<double>>() => Slot<double>(args[i]),
                    "i32" when args[i].Is<JSTypedArray<int>>() => Slot<int>(args[i]),
                    "u32" when args[i].Is<JSTypedArray<uint>>() => Slot<uint>(args[i]),
                    "u8" when args[i].Is<JSTypedArray<byte>>() => Slot<byte>(args[i]),
                    _ => throw new JsGameException($"JS_PLUGIN_ARGUMENTS: {plugin}.{function}: argument {i + 1} is not {shape[i]}"),
                };
            slots[shape.Length] = new() { Data = (nint)failure, Number = FailureBytes };
            double result = call(slots, shape.Length);
            long length = slots[shape.Length].Length;
            if (length > 0) throw new JsGameException($"JS_PLUGIN_FAILED: {plugin}.{function}: {Encoding.UTF8.GetString(failure, (int)Math.Min(length, FailureBytes))}");
            return result;
        });
    }
    private static JsPluginSlot Slot<T>(JSValue value) where T : struct
    {
        var data = value.GetTypedArrayData<T>(); // the page's own memory: no garbage collector moves it
        return new() { Data = (nint)Unsafe.AsPointer(ref MemoryMarshal.GetReference(data)), Length = data.Length };
    }

    private static Func<string, nint> Open(string plugin, string file)
    {
        if (opened.TryGetValue(file, out var open)) return open;
        if (!File.Exists(file)) throw new JsGameException($"JS_PLUGIN_LOAD: {plugin}: its library is not in the product");
        return opened[file] = file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsWindows() ? Managed(plugin, file) : Native(plugin, file);
    }
    private static Func<string, nint> Native(string plugin, string file)
    {
        nint library;
        try { library = NativeLibrary.Load(file); }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException) { throw new JsGameException($"JS_PLUGIN_LOAD: {plugin}: {e.Message}"); }
        return f => NativeLibrary.TryGetExport(library, "engine_plugin_" + f, out nint entry) ? entry : throw new JsGameException($"JS_PLUGIN_FUNCTION: the library of {plugin} has no {f}: build again");
    }
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Development builds only: nothing is trimmed there.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Development builds only: nothing is trimmed there.")]
    private static Func<string, nint> Managed(string plugin, string file)
    {
        if (!RuntimeFeature.IsDynamicCodeSupported) throw new JsGameException($"JS_PLUGIN_LOAD: {plugin}: a product needs the native library");
        using var bytes = new MemoryStream(File.ReadAllBytes(file)); // the file stays free for the next build
        var exports = new AssemblyLoadContext("plugin " + plugin).LoadFromStream(bytes).GetType("EnginePluginExports", true);
        return f => exports.GetMethod("engine_plugin_" + f) is { } m ? m.MethodHandle.GetFunctionPointer() : throw new JsGameException($"JS_PLUGIN_FUNCTION: the library of {plugin} has no {f}: build again");
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;
}
