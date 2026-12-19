#nullable enable
using System.Runtime.CompilerServices;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js;

/// <summary>The calls into one page's runtime, all on one Node-API runtime context. The library's own
/// NodeEmbeddingNodeApiScope makes a context for every call and pins it for the life of the process (0.9.47:
/// JSValueScope.RuntimeContextHandle is never freed), which left about 33 KB a frame behind. Owner thread only.</summary>
internal sealed class JsPageScopes(NodeEmbeddingRuntime runtime) : IDisposable
{
    private JSValueScope? root;

    /// <summary>Opens the runtime for calls until the result is disposed. Pages may alternate (a reload loads the next page
    /// beside the running one), so the scope that was current before comes back afterwards.</summary>
    public Entered Enter() => new(this);

    /// <summary>Ends the page's context. Call before the runtime is disposed.</summary>
    public void Dispose()
    {
        if (root is null) return;
        using (Enter()) root.Dispose();
        root = null;
    }

    internal readonly struct Entered : IDisposable
    {
        private readonly Action close;
        private readonly JSValueScope? previous;
        private readonly SynchronizationContext? previousSynchronization;

        internal Entered(JsPageScopes page)
        {
            var runtime = page.Runtime;
            previous = Current(null);
            previousSynchronization = SynchronizationContext.Current;
            var status = NodeEmbedding.JSRuntime.EmbeddingRuntimeOpenNodeApiScope(runtime.Handle, out var scope, out var env);
            if (status != 0) throw new InvalidOperationException("JS_SCOPE_OPEN: " + status);
            close = () => NodeEmbedding.JSRuntime.EmbeddingRuntimeCloseNodeApiScope(runtime.Handle, scope);
            try
            {
                if (page.root is null) page.root = new JSValueScope(JSValueScopeType.Root, env, NodeEmbedding.JSRuntime);
                else
                {
                    SetCurrent(null, page.root);
                    SynchronizationContext.SetSynchronizationContext(page.root.RuntimeContext.SynchronizationContext);
                    // Opening any scope deletes the references finalizers left for this thread; callbacks need the root as parent.
                    new JSValueScope(JSValueScopeType.Handle).Dispose();
                }
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            SetCurrent(null, previous);
            SynchronizationContext.SetSynchronizationContext(previousSynchronization);
            close();
        }
    }
    private NodeEmbeddingRuntime Runtime => runtime;

    // The package version is pinned; a version without these members fails at the first call, not silently.
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "get_CurrentOrNull")] private static extern JSValueScope? Current(JSValueScope? type);
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "set_CurrentOrNull")] private static extern void SetCurrent(JSValueScope? type, JSValueScope? value);
}
