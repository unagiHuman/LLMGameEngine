#nullable enable
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js.Jsc;

/// <summary>JscRuntime's place on Windows: the same members on libnode's V8, whose own fetch, WebSocket, timers and process web.js replaces.</summary>
internal sealed class JscRuntime : IDisposable
{
    private readonly NodeEmbeddingRuntime runtime;
    private readonly Stack<NodejsRuntime.napi_env> envs = new();
    private readonly Stack<object> scopes = new();
    private JSReference? jobs;
    public Func<IDisposable>? Outside;
    public bool Finished => true;

    public JscRuntime()
    {
        var platform = new NodeEmbeddingPlatform(new() { LibNodePath = Path.Combine(AppContext.BaseDirectory, "libnode.dll") });
        // JavaScriptCore runs the promise jobs when the outermost call ends; Node's own tick does it here. JavaScriptCore has none of the rest.
        runtime = NodeEmbeddingRuntime.Create(platform, new() { MainScript = "globalThis.__jobs = process._tickCallback; const keep = new Set(['__jobs', 'globalThis', 'console', ...require('vm').runInNewContext('Object.getOwnPropertyNames(globalThis)')]); for (const k of Object.getOwnPropertyNames(globalThis)) if (!keep.has(k)) delete globalThis[k];" });
    }
    private static JSRuntime Api => NodeEmbedding.JSRuntime;
    public static implicit operator JSRuntime(JscRuntime r) => Api;
    public JSRuntime.napi_env Env { get; private set; }
    public int Enter()
    {
        var status = Api.EmbeddingRuntimeOpenNodeApiScope(runtime.Handle, out var scope, out var env);
        if (status != 0) throw new InvalidOperationException("JS_SCOPE_OPEN: " + status);
        Env = env; scopes.Push(scope); return scopes.Count;
    }
    public void Leave(int depth) => Api.EmbeddingRuntimeCloseNodeApiScope(runtime.Handle, (NodejsRuntime.node_embedding_node_api_scope)scopes.Pop());
    public void Evaluate(string source, string? url)
    {
        // The page host's two calls into the page, each with its promise jobs after it.
        if (url == "engine/web.js") source += "\nfor (const k of ['__engineTimer', '__engineNetwork']) { const f = globalThis[k]; globalThis[k] = (...a) => { const r = f(...a); __jobs(); return r; }; } { const f = __native.read; __native.read = p => f(p.replace(/^\\/(?=[A-Z]:)/i, '')); }";
        JSValue.RunScript(source + (url is null ? "" : "\n//# sourceURL=" + url));
    }
    public void RunPosted() { jobs ??= new JSReference(JSValue.Global["__jobs"]); jobs.GetValue().Call(JSValue.Undefined); }
    public void Dispose() => runtime.Dispose();
}
