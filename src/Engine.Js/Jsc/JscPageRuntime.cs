#nullable enable
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js.Jsc;

/// <summary>The system's JavaScriptCore (macOS, iOS): js/engine/jsc/web.js gives the browser surface Node gives elsewhere, and
/// the page's modules come from one file (bundle.mjs).</summary>
internal sealed class JscPageRuntime : JsPageRuntime
{
    private readonly JscRuntime js;
    private readonly string bundle;
    private readonly JscPhysics physics = new();
    private readonly JscNetwork network = new();
    private JSReference? timer;

    public JscPageRuntime(string bundle)
    {
        this.bundle = Path.GetFullPath(bundle);
        if (!File.Exists(this.bundle)) throw new FileNotFoundException("JS_BUNDLE_MISSING: " + this.bundle, this.bundle);
        js = new JscRuntime();
    }

    public override JSRuntime Api => js;
    public override void CalledFromOutside(Func<IDisposable> enter) => js.Outside = enter;
    public override Action Open(out JSRuntime.napi_env env)
    {
        int depth = js.Enter(); env = js.Env;
        return () => js.Leave(depth);
    }

    private static JSValue Bytes(byte[] b) => JSValue.CreateExternalArrayBuffer(b.AsMemory());
    public override void Prepare()
    {
        var n = JSValue.CreateObject();
        n["now"] = JSValue.CreateFunction("now", a => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        n["read"] = JSValue.CreateFunction("read", a => (string)a[0] is var p && File.Exists(p) ? Bytes(File.ReadAllBytes(p)) : JSValue.Null);
        n["exists"] = JSValue.CreateFunction("exists", a => Path.Exists((string)a[0]));
        n["write"] = JSValue.CreateFunction("write", a =>
        {
            string p = (string)a[0]; Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p))!);
            File.WriteAllBytes(p, a[1].GetTypedArrayData<byte>().ToArray()); return JSValue.Undefined;
        });
        n["evaluate"] = JSValue.CreateFunction("evaluate", a => { js.Evaluate((string)a[0], (string)a[1]); return JSValue.Undefined; });
        n["utf8"] = JSValue.CreateFunction("utf8", a => JSValue.CreateStringUtf16(Encoding.UTF8.GetString(a[0].GetTypedArrayData<byte>())));
        n["encode"] = JSValue.CreateFunction("encode", a => Bytes(Encoding.UTF8.GetBytes((string)a[0])));
        n["base64"] = JSValue.CreateFunction("base64", a =>
        {
            string s = ((string)a[0]).TrimEnd('=');
            try { return Bytes(Convert.FromBase64String(s.PadRight((s.Length + 3) & ~3, '='))); } catch (FormatException) { return JSValue.Null; }
        });
        n["deflate"] = JSValue.CreateFunction("deflate", a =>
        {
            using var to = new MemoryStream();
            using (var z = new ZLibStream(to, CompressionLevel.Optimal, true)) z.Write(a[0].GetTypedArrayData<byte>());
            return Bytes(to.ToArray());
        });
        n["crc32"] = JSValue.CreateFunction("crc32", a => (double)Crc32(a[0].GetTypedArrayData<byte>()));
        n["random"] = JSValue.CreateFunction("random", a => Bytes(RandomNumberGenerator.GetBytes(a[0].GetValueInt32())));
        n["network"] = network.Functions();
        n["physics"] = JSValue.CreateFunction("physics", args => physics.Open((string)args[0]));
        var global = JSValue.Global; global["__native"] = n;
        string web = Path.Combine(JsWebGl2Host.AppRoot, "js", "engine", "jsc", "web.js");
        js.Evaluate(File.ReadAllText(web), "engine/web.js");
        timer = new JSReference(JSValue.Global["__engineTimer"]);
    }
    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = ~0u;
        foreach (byte b in data) { c ^= b; for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320u & (uint)-(int)(c & 1)); }
        return ~c;
    }

    public override void Import(string url)
    {
        js.Evaluate(File.ReadAllText(bundle), "page.bundle.js");
        // The bundle names its modules from the app's folder.
        string root = new Uri(Path.TrimEndingDirectorySeparator(JsWebGl2Host.AppRoot) + "/").AbsoluteUri;
        if (!url.StartsWith(root, StringComparison.Ordinal)) throw new InvalidOperationException($"JS_IMPORT_NOT_BUNDLED: {url} is not in {root}");
        JSValue.Global.CallMethod("__engineStart", root, url[root.Length..]);
    }
    // Promise jobs run when a call from C# returns, so each timer's jobs run before the next timer.
    private bool RunTimers()
    {
        js.RunPosted();
        bool any = network.Drain();
        for (int i = 0; i < 1000 && (bool)timer!.GetValue().Call(JSValue.Undefined); i++) any = true;
        return any;
    }
    public override void LoopOnce() { if (!RunTimers()) Thread.Sleep(1); }
    public override void LoopNoWait() => RunTimers();
    public override void Dispose() { physics.Dispose(); network.Dispose(); js.Dispose(); }
    public override bool FinishedWhenDisposed => js.Finished;
}
