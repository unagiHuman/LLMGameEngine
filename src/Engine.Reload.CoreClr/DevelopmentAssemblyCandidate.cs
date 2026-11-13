using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Engine.Reload.CoreClr;

/// <summary>
/// A separately owned candidate, not yet adopted by a host. The host must validate
/// its entry points and restore a private checkpoint before publishing it. This is
/// an identity and lifetime boundary, not a sandbox for untrusted game code.
/// </summary>
public sealed class DevelopmentAssemblyCandidate : IDisposable
{
    private CandidateContext? context;
    private Assembly? assembly;
    public WeakReference ContextWeakReference { get; }
    public Assembly Assembly => assembly ?? throw new ObjectDisposedException(nameof(DevelopmentAssemblyCandidate));

    public DevelopmentAssemblyCandidate(byte[] image, byte[] symbols, IEnumerable<Assembly> sharedAssemblies)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentNullException.ThrowIfNull(sharedAssemblies);
        if (image.Length == 0 || symbols.Length == 0) throw new ArgumentException("GAME_DEV_CANDIDATE_EMPTY");
        context = new CandidateContext(sharedAssemblies);
        ContextWeakReference = new WeakReference(context, trackResurrection: true);
        try
        {
            using var pe = new MemoryStream(image, writable: false);
            using var pdb = new MemoryStream(symbols, writable: false);
            assembly = context.LoadFromStream(pe, pdb);
        }
        catch { context.Unload(); context = null; throw; }
    }

    public void Dispose()
    {
        assembly = null;
        context?.Unload();
        context = null;
    }

    private sealed class CandidateContext : AssemblyLoadContext
    {
        private readonly Dictionary<string, Assembly> shared = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AssemblyName> framework = new(StringComparer.OrdinalIgnoreCase);

        public CandidateContext(IEnumerable<Assembly> assemblies) : base("dev-candidate-" + Guid.NewGuid().ToString("N"), isCollectible: true)
        {
            foreach (var value in assemblies)
            {
                ArgumentNullException.ThrowIfNull(value);
                if (GetLoadContext(value) != Default) throw new ArgumentException("GAME_DEV_SHARED_CONTEXT");
                var name = value.GetName();
                if (name.Name is null || !shared.TryAdd(name.Name, value)) throw new ArgumentException("GAME_DEV_SHARED_DUPLICATE");
            }
            foreach (string path in Directory.EnumerateFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
            {
                try { var name = AssemblyName.GetAssemblyName(path); if (name.Name is not null) framework.TryAdd(name.Name, name); }
                catch (BadImageFormatException) { /* Native runtime DLL. */ }
            }
        }

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not null && shared.TryGetValue(name.Name, out var value))
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(name.FullName, value.GetName().FullName))
                    throw new FileLoadException("GAME_DEV_SHARED_IDENTITY: " + name.FullName);
                return value;
            }
            if (name.Name is not null && framework.TryGetValue(name.Name, out var platform)
                && StringComparer.OrdinalIgnoreCase.Equals(name.FullName, platform.FullName)) return null;
            throw new FileLoadException("GAME_DEV_DEPENDENCY_UNSHARED: " + name.FullName);
        }
    }
}
