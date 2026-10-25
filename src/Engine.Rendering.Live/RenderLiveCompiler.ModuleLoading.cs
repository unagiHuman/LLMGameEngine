using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace Engine.Rendering.Live;

public sealed partial class RenderLiveCompiler
{
    /// <summary>Host assembly identity cache only. Candidate assemblies and collectible
    /// dependencies never enter it; misses retain ordinary Default-context binding.</summary>
    public const int MaximumSharedAssemblyEntries = 256;
    private readonly SharedAssemblyResolver sharedAssemblies = new();

    private sealed class SharedAssemblyResolver
    {
        private readonly object gate = new();
        private readonly Dictionary<string, Assembly> assemblies = new(StringComparer.OrdinalIgnoreCase);
        internal int Count { get { lock (gate) return assemblies.Count; } }
        internal void SeedDefault()
        {
            foreach (var assembly in AssemblyLoadContext.Default.Assemblies) Retain(assembly.FullName, assembly);
        }
        internal bool TryGet(AssemblyName name, out Assembly? assembly)
        {
            assembly = null;
            if (name.FullName is not { } identity) return false;
            lock (gate) return assemblies.TryGetValue(identity, out assembly);
        }
        internal void Retain(string? requestedIdentity, Assembly assembly)
        {
            if (assembly.IsCollectible || AssemblyLoadContext.GetLoadContext(assembly) != AssemblyLoadContext.Default
                || requestedIdentity is null || !StringComparer.OrdinalIgnoreCase.Equals(requestedIdentity, assembly.FullName)) return;
            lock (gate)
            {
                if (assemblies.Count < MaximumSharedAssemblyEntries) assemblies.TryAdd(requestedIdentity, assembly);
            }
        }
        internal void Clear() { lock (gate) assemblies.Clear(); }
    }

    private sealed class SharedAuthoringContext(SharedAssemblyResolver resolver)
        : AssemblyLoadContext("render-live-" + Guid.NewGuid().ToString("N"), isCollectible: true)
    {
        private long resolutionTicks;
        private int resolutionCalls, sharedHits, defaultLoads;
        internal long ResolutionTicks => Volatile.Read(ref resolutionTicks);
        internal int ResolutionCalls => Volatile.Read(ref resolutionCalls);
        internal int SharedHits => Volatile.Read(ref sharedHits);
        internal int DefaultLoads => Volatile.Read(ref defaultLoads);
        internal int CacheEntries => resolver.Count;
        // Only the fresh candidate image is loaded here. All retained resolver values are
        // noncollectible Default host assemblies with exact full identities, never authored Types.
        protected override Assembly? Load(AssemblyName name)
        {
            long start = Stopwatch.GetTimestamp(); Interlocked.Increment(ref resolutionCalls);
            try
            {
                if (resolver.TryGet(name, out var shared)) { Interlocked.Increment(ref sharedHits); return shared; }
                Interlocked.Increment(ref defaultLoads);
                var loaded = Default.LoadFromAssemblyName(name);
                resolver.Retain(name.FullName, loaded); return loaded;
            }
            finally { Interlocked.Add(ref resolutionTicks, Stopwatch.GetTimestamp() - start); }
        }
    }

    private enum ModuleLoadStage { None, ContextCreation, AssemblyLoad, TypeValidation,
        ConstructorLookup, ConstructorInvocation, CandidateCreation, RejectedRetirement }

    private struct ModuleLoadStages
    {
        private ModuleLoadStage stage;
        private long started;
        private double context, assembly, validation, lookup, invocation, candidate, retirement;
        internal void Begin(ModuleLoadStage next)
        { End(); stage = next; started = Stopwatch.GetTimestamp(); }
        internal void End()
        {
            if (stage == ModuleLoadStage.None) return;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            switch (stage)
            {
                case ModuleLoadStage.ContextCreation: context += elapsed; break;
                case ModuleLoadStage.AssemblyLoad: assembly += elapsed; break;
                case ModuleLoadStage.TypeValidation: validation += elapsed; break;
                case ModuleLoadStage.ConstructorLookup: lookup += elapsed; break;
                case ModuleLoadStage.ConstructorInvocation: invocation += elapsed; break;
                case ModuleLoadStage.CandidateCreation: candidate += elapsed; break;
                case ModuleLoadStage.RejectedRetirement: retirement += elapsed; break;
            }
            stage = ModuleLoadStage.None;
        }
        internal readonly RenderLiveModuleLoadTiming Receipt(SharedAuthoringContext contextOwner, double total)
            => new(context, assembly, validation, lookup, invocation, candidate, retirement,
                (double)contextOwner.ResolutionTicks / Stopwatch.Frequency * 1000, contextOwner.ResolutionCalls,
                contextOwner.SharedHits, contextOwner.DefaultLoads, contextOwner.CacheEntries, total);
    }
}
