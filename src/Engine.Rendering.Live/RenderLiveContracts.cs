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

/// <summary>Explicitly permits private candidate construction and initial Frame, Compose, SetViewCamera and Parameters
/// calls on a preparation worker, followed by exclusive ownership handoff to the main authoring caller.
/// Implementations must not retain thread-affine authoring actors that reject this handoff. Worker and
/// main calls never overlap. This marker does not permit concurrent access or move simulation ownership.</summary>
public interface IRenderLiveBackgroundModule : IRenderLiveModule { }

/// <summary>Optional explicit target profile for an authored module. Existing modules keep WindowsDeferred.
/// The normal device/capability compiler validates the requested profile; missing abilities are refused.</summary>
public interface IRenderLiveTargetProfile
{
    RenderTargetProfile Profile {get;}
}

/// <summary>Optional game-side numeric updates for the already accepted Pass declarations.
/// Called after Compose and before drawing; no Cook or graph replacement. Use declared
/// HistoryClockUniforms for time, and a complete candidate for resource/topology changes.</summary>
public interface IRenderLiveParameters
{
    IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed);
}

/// <summary>Optional host-controlled preview view. Called on the authoring lane after Frame and before
/// Parameters with the final raster camera, including when authored control is restored. Update camera-dependent
/// numeric values (for example a camera-following geometry grid). This neither changes Compose nor permits
/// concurrent callbacks; Frame must still return its authored camera so a preview can be enabled or disabled.</summary>
public interface IRenderLiveView
{
    void SetViewCamera(ForwardCamera camera);
}

/// <summary>Optional CPU authoring inspection for a compiled and instantiated source candidate.
/// The implementation returns declared settings/statistics without Compose, Cook, Device creation or frame execution.
/// This is source evidence, not GPU output or proof that a rendering candidate has been accepted.</summary>
public interface IRenderLiveSourceInspection
{
    RenderLiveSourceInspection InspectSource();
}

/// <summary>Machine-readable source scalars and descriptive metadata. View identifies the authored view/recipe.
/// Scalar names may group settings and statistics; values must be finite and metadata states units and meanings.
/// No arbitrary CLR object, GPU handle or image is part of this contract.</summary>
public sealed record RenderLiveSourceInspection(string View,
    IReadOnlyDictionary<string, double> Scalars, IReadOnlyDictionary<string, string> Metadata);

public sealed record RenderLiveParameterUpdate(string PassId, RenderShaderDefinition Values);

public sealed record RenderLiveDiagnostic(string Code, string Severity, string Message,
    string? File, int Line, int Column);

/// <summary>Compilation time excludes candidate assembly loading and constructor execution. No active module is published here.</summary>
public sealed record RenderLiveCompilationResult(bool Succeeded, RenderLiveDiagnostic[] Diagnostics,
    double CompileMilliseconds, string SourceSha256, RenderLiveCandidate? Candidate, bool EmitReused,
    double InstantiationMilliseconds = 0, WeakReference? RejectedLoadContext = null);
