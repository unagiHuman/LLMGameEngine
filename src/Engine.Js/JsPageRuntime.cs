#nullable enable
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js;

/// <summary>What runs one page's script behind Node-API: libnode, or the system's JavaScriptCore. Owner thread only.</summary>
internal abstract class JsPageRuntime : IDisposable
{
    public abstract JSRuntime Api { get; }
    /// <summary>Opens the runtime for calls; the result closes it.</summary>
    public abstract Action Open(out JSRuntime.napi_env env);
    /// <summary>Before the host's globals are set (in a scope).</summary>
    public virtual void Prepare() { }
    /// <summary>Starts the import of the entry module (a file URL, in a scope); globalThis.__engineLoad becomes 'ok' or 'failed: ...'.</summary>
    public abstract void Import(string url);
    /// <summary>How a script the engine runs by itself, between the host's calls, opens the page.</summary>
    public virtual void CalledFromOutside(Func<IDisposable> enter) { }
    /// <summary>One turn of the event loop while a page loads: may wait a moment for work.</summary>
    public abstract void LoopOnce();
    /// <summary>The event loop's due work, without waiting.</summary>
    public abstract void LoopNoWait();
    public abstract void Dispose();
    /// <summary>No finalizer of the page runs after <see cref="Dispose"/>.</summary>
    public virtual bool FinishedWhenDisposed => false;
    protected static string Js(string s) => System.Text.Json.JsonSerializer.Serialize(s, JsStringContext.Default.String);
}

/// <summary>libnode: Node's own module loader and event loop.</summary>
internal sealed class NodePageRuntime : JsPageRuntime
{
    // Node initializes once per process: one platform for every host (a reloaded page gets a new runtime on it).
    private static NodeEmbeddingPlatform? platform;
    private static string? platformLibnode;
    private static readonly object platformLock = new();
#if ENGINE_ANDROID
    // ART, NativeAOT and Android own the process and its signal handlers. Never let Node reset them.
    private static NodejsRuntime.NodeEmbeddingPlatformFlags PlatformFlags =>
        NodejsRuntime.NodeEmbeddingPlatformFlags.NoDefaultSignalHandling |
        NodejsRuntime.NodeEmbeddingPlatformFlags.NoStdioInitialization |
        NodejsRuntime.NodeEmbeddingPlatformFlags.NoAdjustResourceLimits |
        NodejsRuntime.NodeEmbeddingPlatformFlags.DisableNodeOptionsEnv;
    private static NodejsRuntime.NodeEmbeddingRuntimeFlags RuntimeFlags =>
        NodejsRuntime.NodeEmbeddingRuntimeFlags.DefaultFlags |
        NodejsRuntime.NodeEmbeddingRuntimeFlags.NoStartDebugSignalHandler;
#else
    // macOS: .NET suspends threads with SIGUSR1. Node would otherwise reset every signal handler at start and open its
    // debugger port on that signal.
    private static NodejsRuntime.NodeEmbeddingPlatformFlags? PlatformFlags => OperatingSystem.IsMacOS()
        ? NodejsRuntime.NodeEmbeddingPlatformFlags.NoDefaultSignalHandling : null;
    private static NodejsRuntime.NodeEmbeddingRuntimeFlags? RuntimeFlags => OperatingSystem.IsMacOS()
        ? NodejsRuntime.NodeEmbeddingRuntimeFlags.DefaultFlags | NodejsRuntime.NodeEmbeddingRuntimeFlags.NoStartDebugSignalHandler : null;
#endif
    private readonly NodeEmbeddingRuntime runtime;

    public NodePageRuntime(string libnodePath, string[]? nodeArgs)
    {
        lock (platformLock)
        {
            if (platform is null)
            {
#if ENGINE_ANDROID
                // createRequire(process.execPath) needs an absolute path even if Android denies /proc/self/exe.
                string[] args = [Path.Combine(AppContext.BaseDirectory, "node")];
#if ENGINE_ANDROID_DIAGNOSTICS
                if (AppContext.TryGetSwitch("Engine.Android.DiagnosticJit", out bool jit) && jit)
                    args = [args[0], "--allow-natives-syntax"];
#endif
#else
                string[]? args = nodeArgs is { Length: > 0 } ? ["node", .. nodeArgs] : null;
#endif
                platform = new NodeEmbeddingPlatform(new() { LibNodePath = libnodePath, Args = args, PlatformFlags = PlatformFlags });
                platformLibnode = Path.GetFullPath(libnodePath);
            }
            else if (!string.Equals(platformLibnode, Path.GetFullPath(libnodePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("JS_LIBNODE_MISMATCH: libnode is already loaded from " + platformLibnode);
        }
        // The embedder main script only has built-in modules; keep a require for js/engine/import.cjs (see Import).
        runtime = NodeEmbeddingRuntime.Create(platform, new() { RuntimeFlags = RuntimeFlags, MainScript = "globalThis.__engineRequire = require('module').createRequire(process.execPath);" });
    }

    public override JSRuntime Api => NodeEmbedding.JSRuntime;
    public override Action Open(out JSRuntime.napi_env env)
    {
        var status = NodeEmbedding.JSRuntime.EmbeddingRuntimeOpenNodeApiScope(runtime.Handle, out var scope, out env);
        if (status != 0) throw new InvalidOperationException("JS_SCOPE_OPEN: " + status);
        return () => NodeEmbedding.JSRuntime.EmbeddingRuntimeCloseNodeApiScope(runtime.Handle, scope);
    }

    /// <summary>js/engine/import.cjs beside the app (Engine.Js content).</summary>
    private static string ImportHelper => Path.Combine(AppContext.BaseDirectory, "js", "engine", "import.cjs");
    public override void Prepare()
    {
        if (!File.Exists(ImportHelper)) throw new FileNotFoundException("JS_IMPORT_HELPER_MISSING", ImportHelper);
    }
    public override void Import(string url)
    {
        // Node drains its nextTick and promise queues after libuv callbacks; a 1 ms interval keeps the loader moving
        // while this thread pumps the loop, and is cleared when the import settles.
        JSValue.RunScript("globalThis.__engineLoad = undefined; globalThis.__engineKeep = setInterval(() => {}, 1);" +
            $"__engineRequire({Js(ImportHelper)})({Js(url)}).then(() => {{ globalThis.__engineLoad = 'ok'; }}, " +
            "e => { globalThis.__engineLoad = 'failed: ' + (e && e.stack || e); }).finally(() => clearInterval(globalThis.__engineKeep));");
    }
    public override void LoopOnce() => runtime.RunEventLoopOnce();
    public override void LoopNoWait() => runtime.RunEventLoopNoWait();
    public override void Dispose() => runtime.Dispose();
}
