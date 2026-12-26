// JsAppleNetwork <root folder with page.bundle.js, js/engine/jsc/web.js> <entry> [name=value ...]   The values are globalThis.__given.
// The page's module sets globalThis.__result: "PASS ..." ends with 0, anything else with 1. A frame every 16 ms, as in a game.
using System.Diagnostics;
using Engine.Js;
using Engine.Js.Jsc;
using Microsoft.JavaScript.NodeApi;

string root = Path.GetFullPath(args[0]); JsWebGl2Host.AppRoot = root;
var clock = Stopwatch.StartNew(); string result = null;
string saved = args.FirstOrDefault(a => a.StartsWith("S=", StringComparison.Ordinal))?[2..]; using var storage = new Engine.Js.Game.JsStorage(saved); using var session = new Engine.Js.Game.JsStorage(null);
using (var page = new JscPageRuntime(Path.Combine(root, "page.bundle.js")))
{
    var scopes = new JsPageScopes(page); page.CalledFromOutside(() => scopes.Enter());
    using (scopes.Enter())
    {
        page.Prepare(); var given = JSValue.CreateObject(); foreach (string a in args[2..]) given[a[..a.IndexOf('=')]] = a[(a.IndexOf('=') + 1)..];
        var global = JSValue.Global; global["__given"] = given; global["__storage"] = storage.Bind(); global["__sessionStorage"] = session.Bind(); global["__say"] = JSValue.CreateFunction("say", a => { Console.WriteLine((string)a[0]); return JSValue.Undefined; });
        page.Import(new Uri(Path.Combine(root, args[1])).AbsoluteUri);
    }
    while (result is null)
    {
        using (scopes.Enter())
        {
            page.LoopNoWait(); var load = JSValue.Global["__engineLoad"]; var end = JSValue.Global["__result"];
            if (end.IsString()) result = (string)end; else if (load.IsString() && (string)load != "ok") result = (string)load;
        }
        if (clock.Elapsed.TotalSeconds > 60) result ??= "no result after 60 s"; else if (result is null) Thread.Sleep(16);
    }
    using (scopes.Enter()) { var finish = JSValue.Global["__finish"]; if (finish.IsFunction()) finish.Call(); }
    scopes.Dispose();
}
Console.WriteLine(result); return result.StartsWith("PASS", StringComparison.Ordinal) ? 0 : 1;

namespace Engine.Js.Game { internal sealed class JsGameException(string message) : Exception(message); }
namespace Engine.Js
{
    internal static class JsWebGl2Host { public static string AppRoot = ""; }
    [System.Text.Json.Serialization.JsonSerializable(typeof(string))] internal sealed partial class JsStringContext : System.Text.Json.Serialization.JsonSerializerContext { }
}
