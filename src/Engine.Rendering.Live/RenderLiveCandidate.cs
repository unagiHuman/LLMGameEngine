using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Engine.Rendering.Live;

/// <summary>A private candidate. The host decides whether to accept it and stops module calls before disposing it.</summary>
public sealed class RenderLiveCandidate : IDisposable
{
    private AssemblyLoadContext? context;
    private Assembly? assembly;
    private object? instance;
    private byte[]? image, symbols;

    public IRenderLiveModule Instance => RequireModule<IRenderLiveModule>();
    /// <summary>Get the explicitly selected shared authoring contract; no automatic interface substitution.</summary>
    public T RequireModule<T>() where T : class => instance is null ? throw new ObjectDisposedException(nameof(RenderLiveCandidate))
        : instance as T ?? throw new InvalidOperationException("LIVE_MODULE_CONTRACT: Candidate does not implement " + typeof(T).FullName);
    public bool IsDisposed => assembly is null;
    public WeakReference LoadContextWeakReference { get; }
    public string SourceSha256 { get; }
    public string ModuleVersionId { get; }
    internal byte[] Symbols => symbols ?? throw new ObjectDisposedException(nameof(RenderLiveCandidate));
    internal bool Owns(MethodInfo method) => method.Module.Assembly == assembly;

    internal RenderLiveCandidate(AssemblyLoadContext context, Assembly assembly, object instance,
        byte[] image, byte[] symbols, string sourceSha256)
    {
        this.context = context; this.assembly = assembly; this.instance = instance;
        this.image = image; this.symbols = symbols; SourceSha256 = sourceSha256;
        ModuleVersionId = assembly.ManifestModule.ModuleVersionId.ToString();
        LoadContextWeakReference = new(context, trackResurrection: true);
    }

    /// <summary>Optional evidence saving before retirement. Existing files are never silently overwritten.</summary>
    public void SaveArtifacts(string directory)
    {
        ObjectDisposedException.ThrowIf(instance is null, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
        using (var stream = new FileStream(Path.Combine(directory, "module.dll"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(image!);
        using (var stream = new FileStream(Path.Combine(directory, "module.pdb"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(symbols!);
    }

    /// <summary>Unload is cooperative. External module instances, Types, delegates, or callbacks can retain this context.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Dispose()
    {
        instance = null; assembly = null; image = null; symbols = null;
        var retired = Interlocked.Exchange(ref context, null);
        retired?.Unload();
    }
}
