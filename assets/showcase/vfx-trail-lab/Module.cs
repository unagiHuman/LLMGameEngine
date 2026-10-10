using System.Collections.Generic;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.VfxTrail;

public sealed class TrailModule(string identity) : IRenderLiveModule, IRenderLiveParameters, IRenderLiveTargetProfile, IRenderLiveSourceInspection
{
    private readonly TrailLabScene scene = new(identity);
    public string SceneId => "world";
    // The recipe owns multiscale Bloom; the Target appends its normal Tone pass.
    public RenderTargetProfile Profile => new("windows-vfx-trail", 1, "windows", ["forward-v1"],
        requiredFeatures: ["forward-additive-hdr-v1"]);
    public RenderSceneFrame Frame(float elapsed) => scene.Frame(elapsed);
    public RenderColor Compose(RenderAuthoringComposer composer) => scene.Compose(composer);
    public IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (scene.Vertices is not null) yield return new(scene.Ribbon.PassId, scene.Input(elapsed));
    }
    public RenderLiveSourceInspection InspectSource() => new("Twin connected luminous ribbons weave around a dark crystal pedestal",
        new Dictionary<string, double> { {"ribbonCount", 2}, {"segmentsPerRibbon", 80}, {"headCount", 2}, {"sparkCount", 24},
            {"vertexCapacity", 512}, {"startSeconds", TrailRibbonDefinition.StartTime}, {"endSeconds", TrailRibbonDefinition.EndTime},
            {"tailLifeSeconds", TrailRibbonDefinition.TailSeconds}, {"finishedSeconds", TrailRibbonDefinition.FinishedTime},
            {"orbitTurns", 1.4}, {"radiusXMetres", 1.12}, {"radiusZMetres", .65}, {"atlasBytes", 0}, {"ribbonHistories", 0} },
        new Dictionary<string, string> { {"geometry", "two connected 80-segment strips, two finite heads and 24 authored sparks in one identity-World additive GPU mesh; fixed topology, generated Position/Normal/UV"},
            {"path", "finite analytic authored orbit with opposite phase; each connected trail sample evaluates its past clock on GPU, rather than following the current head"},
            {"appearance", "white narrow core, cyan and magenta colored edges, fading tapered tails and restrained pulse; procedural Material without textures"},
            {"stage", "circular dark pedestal, opaque central pillar and eight-face crystal; depth-test makes foreground/background ribbon crossings visible"},
            {"lighting", "cyan and violet Point Lights follow the two authored heads and fade after the orbit; ordinary PBR stage with explicit ambient, no local shadow"},
            {"post", "HDR Forward then explicit multiscale Bloom then Target Tone; no second Target Bloom and no transparent History"},
            {"camera", "finite -8 to +2 degree sweep from .2s to5.8s, camera radius3.6m and FOV45; orbit remains framed"},
            {"time", "one finite orbit from .45s to4.65s and tail decay until5.7s; no modulo, automatic repeat, GPU checkpoint or gameplay authority"},
            {"scope", "Windows CoreCLR/HDR Forward/GPU1; authored path ribbon, no arbitrary attachment history, collision, smoke or fluid simulation"} });
}
