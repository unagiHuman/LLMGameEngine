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

public sealed record RenderLiveDiagnostic(string Code, string Severity, string Message,
    string? File, int Line, int Column);

/// <summary>Compilation time excludes candidate assembly loading and constructor execution. No active module is published here.</summary>
public sealed record RenderLiveCompilationResult(bool Succeeded, RenderLiveDiagnostic[] Diagnostics,
    double CompileMilliseconds, string SourceSha256, RenderLiveCandidate? Candidate, bool EmitReused,
    double InstantiationMilliseconds = 0, WeakReference? RejectedLoadContext = null);
