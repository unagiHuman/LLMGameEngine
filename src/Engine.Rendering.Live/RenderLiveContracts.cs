using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

/// <summary>The host owns rendering and time; the module produces declarations through shared public engine types.</summary>
public interface IRenderLiveModule
{
    string SceneId { get; }
    RenderSceneFrame Frame(float elapsed);
    RenderColor Compose(RenderAuthoringComposer composer);
}

/// <summary>Optional game-side numeric updates for the already accepted Pass declarations.
/// Called after Compose and before drawing; no Cook or graph replacement. Use declared
/// HistoryClockUniforms for time, and a complete candidate for resource/topology changes.</summary>
public interface IRenderLiveParameters
{
    IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed);
}

public sealed record RenderLiveParameterUpdate(string PassId, RenderShaderDefinition Values);

public sealed record RenderLiveDiagnostic(string Code, string Severity, string Message,
    string? File, int Line, int Column);

/// <summary>Compilation time excludes candidate assembly loading and constructor execution. No active module is published here.</summary>
public sealed record RenderLiveCompilationResult(bool Succeeded, RenderLiveDiagnostic[] Diagnostics,
    double CompileMilliseconds, string SourceSha256, RenderLiveCandidate? Candidate, bool EmitReused,
    double InstantiationMilliseconds = 0, WeakReference? RejectedLoadContext = null);
