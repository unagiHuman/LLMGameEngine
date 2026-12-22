using System.Diagnostics;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js;

/// <summary>Runs one ES module without a page, in its own runtime on the process's libnode: a development tool written in
/// JavaScript (the converter of *.compute.ts) needs no Node.js installation. The module reads the string
/// <c>globalThis.__toolInput</c> and leaves a string in <c>globalThis.__toolOutput</c>.</summary>
public static class JsTool
{
    public static string Run(string libnodePath, string module, string input, TimeSpan? timeout = null)
    {
        if (!File.Exists(module)) throw new FileNotFoundException("JS_TOOL_MISSING: " + module, module);
        using var runtime = JsWebGl2Host.CreateRuntime(libnodePath);
        using var scopes = new JsPageScopes(runtime);
        using (scopes.Enter())
        {
            var global = JSValue.Global;
            global["__toolInput"] = JSValue.CreateStringUtf16(input);
            JSValue.RunScript(JsWebGl2Host.ImportScript(new Uri(Path.GetFullPath(module)).AbsoluteUri));
        }
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            if (deadline.Elapsed > (timeout ?? TimeSpan.FromMinutes(1))) throw new InvalidOperationException("JS_TOOL_TIMEOUT: " + module);
            using var scope = scopes.Enter();
            runtime.RunEventLoopOnce();
            var state = JSValue.Global["__engineLoad"];
            if (state.IsUndefined()) continue;
            string text = (string)state.CoerceToString();
            if (text != "ok") throw new InvalidOperationException("JS_TOOL_FAILED: " + module + "\n" + text);
            return (string)JSValue.Global["__toolOutput"].CoerceToString();
        }
    }
}
