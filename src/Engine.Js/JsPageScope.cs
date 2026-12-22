#nullable enable
using System.Runtime.CompilerServices;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js;

/// <summary>The calls into one page's runtime, all on one Node-API runtime context. The library's own
/// NodeEmbeddingNodeApiScope makes a context for every call and pins it for the life of the process (0.9.47:
/// JSValueScope.RuntimeContextHandle is never freed), which left about 33 KB a frame behind. Owner thread only.</summary>
internal sealed class JsPageScopes(JsPageRuntime runtime) : IDisposable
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
        pinned = Pinned(root); root = null;
    }
    private nint pinned;
    /// <summary>Frees the library's pin on the page's context, so that a dropped page leaves the memory. Only once the runtime
    /// is gone and no finalizer of it can run any more: finalizers look the context up through this pin.</summary>
    public void Unpin()
    {
        if (pinned != 0) System.Runtime.InteropServices.GCHandle.FromIntPtr(pinned).Free();
        pinned = 0;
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
            close = runtime.Open(out var env);
            try
            {
                if (page.root is null) page.root = new JSValueScope(JSValueScopeType.Root, env, runtime.Api);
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
    private JsPageRuntime Runtime => runtime;

    // The package version is pinned; a version without these members fails at the first call, not silently.
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "get_CurrentOrNull")] private static extern JSValueScope? Current(JSValueScope? type);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_RuntimeContextHandle")] private static extern nint Pinned(JSValueScope scope);
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "set_CurrentOrNull")] private static extern void SetCurrent(JSValueScope? type, JSValueScope? value);
}
