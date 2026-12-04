namespace Engine.Rendering.Live;

/// <summary>Compilation time excludes candidate assembly loading and constructor execution. No active module is published here.</summary>
public sealed record RenderLiveCompilationResult(bool Succeeded, RenderLiveDiagnostic[] Diagnostics,
    double CompileMilliseconds, string SourceSha256, RenderLiveCandidate? Candidate, bool EmitReused,
    double InstantiationMilliseconds = 0, WeakReference? RejectedLoadContext = null)
{
    public double InputMilliseconds { get; init; }
    internal string? SingleSourceBytesSha256 { get; init; }
    /// <summary>Current private candidate loading only. Constructor invocation includes authored
    /// initialization and its JIT; dependency resolution is nested within the other stages.</summary>
    public RenderLiveModuleLoadTiming? ModuleLoadTiming { get; init; }
}

/// <summary>Elapsed load-stage evidence, not constructor suppression or shared module state.
/// No authored Type, instance, callback or load-context reference is retained in this receipt.</summary>
public sealed record RenderLiveModuleLoadTiming(double ContextCreationMilliseconds,
    double AssemblyLoadMilliseconds, double TypeValidationMilliseconds, double ConstructorLookupMilliseconds,
    double ConstructorInvocationMilliseconds, double CandidateCreationMilliseconds,
    double RejectedRetirementMilliseconds, double DependencyResolutionMilliseconds,
    int DependencyResolutionCalls, int SharedAssemblyHits, int DefaultResolverLoads,
    int SharedAssemblyCacheEntries, double TotalMilliseconds);
