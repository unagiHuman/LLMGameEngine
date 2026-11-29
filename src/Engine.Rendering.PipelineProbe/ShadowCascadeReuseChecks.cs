using System.Numerics;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Cascade map update modes and layer masks (Three.js shadow.autoUpdate / needsUpdate and object.layers).
/// CPU: declaration, JSON and rejection. GPU: Windows Forward keeps, redraws and filters cascade maps.</summary>
internal static class ShadowCascadeReuseChecks
{
    private static readonly RenderLight Sun = RenderLight.Directional("sun", Vector3.Normalize(new Vector3(.6f, 0, .8f)), Vector3.One, 2, castShadow: true);
    private static readonly ForwardCamera Camera = ForwardCamera.Patch with { LightIntensity = 0, Ambient = .1f };

    private static RenderShadowCascade Map(RenderShadowMapUpdate update = RenderShadowMapUpdate.EveryFrame, long revision = 0, uint layers = uint.MaxValue, int pcfRadius = 1)
    {
        var toLight = Sun.DirectionToLight;
        var up = Vector3.UnitY;
        var view = Matrix4x4.CreateLookTo(toLight * 10, -toLight, up);
        var lens = Matrix4x4.CreateOrthographic(3, 3, .1f, 20);
        lens.M22 = -lens.M22;
        return new RenderShadowCascade("near", view * lens, 256, 0, 100, .002f, pcfRadius) { Update = update, Revision = revision, Layers = layers };
    }

    private static RenderDirectionalShadow Shadow(RenderShadowCascade map, IEnumerable<RenderViewInstanceLayers>? layers = null)
    {
        var shadow = new RenderDirectionalShadow("sun-maps", "main", Sun, Camera, [map], .1f, RenderShadowFilter.Interpolated);
        return layers is null ? shadow : shadow.WithInstanceLayers(layers);
    }

    private static string Rejected(Action action)
    {
        try { action(); return "accepted"; }
        catch (RenderContractException error) { return error.Code; }
    }

    internal static PipelineCheck[] Run()
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("shadow-cascade-update-" + name, passed, detail)); if (!passed) throw new RenderContractException("SHADOW_CASCADE_UPDATE_VERIFY_" + name, detail); }

        var plain = Shadow(Map());
        Check("default-json", plain.ToJson().Contains("\"schemaVersion\":4", StringComparison.Ordinal) && !plain.UsesDrawOptions &&
            !plain.ToJson().Contains("update", StringComparison.Ordinal) && !plain.ToJson().Contains("layers", StringComparison.Ordinal),
            "Without the options a cascade keeps schema 4 and writes no new fields, so existing declarations and hashes are unchanged.");

        var manual = Shadow(Map(RenderShadowMapUpdate.Manual, 3, 2), [new(7, 2), new(9, 3)]);
        var restored = RenderDirectionalShadow.ParseJson(manual.ToJson());
        Check("roundtrip", manual.UsesDrawOptions && manual.ToJson().Contains("\"schemaVersion\":5", StringComparison.Ordinal) &&
            restored.ContentSha256 == manual.ContentSha256 && restored.Cascades[0].Update == RenderShadowMapUpdate.Manual &&
            restored.Cascades[0].Revision == 3 && restored.Cascades[0].Layers == 2 && restored.InstanceLayers.Count == 2,
            "Update, Revision, Layers and instance layers round-trip through schema 5: " + manual.ToJson().Length + " bytes.");
        Check("hash-changes", manual.ContentSha256 != plain.ContentSha256 &&
            Shadow(Map(RenderShadowMapUpdate.Manual, 4, 2), [new(7, 2), new(9, 3)]).ContentSha256 != manual.ContentSha256,
            "The options and the revision are part of the declaration hash.");
        string oldReader = Rejected(() => RenderDirectionalShadow.ParseJson(manual.ToJson().Replace("\"schemaVersion\":5", "\"schemaVersion\":4")));
        Check("old-schema-rejects", oldReader == "RENDER_SHADOW_JSON_SCHEMA", "Schema 4 keys do not accept the new fields: " + oldReader);

        string zero = Rejected(() => Shadow(Map(layers: 0)));
        Check("layers-zero", zero == "RENDER_SHADOW_CASCADE_LAYERS", "A cascade with no layers would draw nothing: " + zero);
        string revision = Rejected(() => Shadow(Map(RenderShadowMapUpdate.WhenChanged, 1)));
        Check("revision-manual-only", revision == "RENDER_SHADOW_CASCADE_UPDATE", "Revision is only for Manual: " + revision);
        string duplicate = Rejected(() => Shadow(Map(), [new(5, 1), new(5, 2)]));
        Check("instance-duplicate", duplicate == "RENDER_SHADOW_INSTANCE_LAYERS", "Repeated object IDs: " + duplicate);
        var compared = Shadow(Map()).WithComparisonSampler();
        var comparedBack = RenderDirectionalShadow.ParseJson(compared.ToJson());
        Check("comparison-roundtrip", compared.ComparisonSampler && compared.UsesDrawOptions && comparedBack.ComparisonSampler &&
            comparedBack.ContentSha256 == compared.ContentSha256 && compared.ContentSha256 != plain.ContentSha256,
            "WithComparisonSampler is saved in schema 5 and changes the declaration hash.");
        string nearest = Rejected(() => new RenderDirectionalShadow("sun-maps", "main", Sun, Camera, [Map()], .1f, RenderShadowFilter.Nearest).WithComparisonSampler());
        Check("comparison-needs-interpolated", nearest == "RENDER_SHADOW_COMPARISON_FILTER", "The comparison sampler reads Interpolated taps: " + nearest);
        string named = Rejected(() => new RenderAuthoringBuilder().Shadow(manual));
        Check("other-renderers-reject", named == "RENDER_SHADOW_DRAW_OPTIONS_UNSUPPORTED",
            "Renderers that do not implement the options reject them instead of ignoring them: " + named);
        return checks.ToArray();
    }

    internal static PipelineCheck[] Gpu(string shaders, string output, PipelineReport report)
    {
        var checks = new List<PipelineCheck>();
        void Check(string name, bool passed, string detail)
        { checks.Add(new("shadow-cascade-update-gpu-" + name, passed, detail)); if (!passed) throw new RenderContractException("SHADOW_CASCADE_UPDATE_GPU_VERIFY_" + name, detail); }
        const int width = 128, height = 128;
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var binding = new ForwardBinding("shadow-update", new string('0', 64), "shadow-update-fixture",
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("shadow-update-fixture"))),
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("shadow-update-assets-v1"u8)), 0, 1, 1);
        var ground = new ForwardMaterial("ground", new(.8f, .8f, .8f, 1), 0, .6f, [255, 255, 255, 255], new string('0', 64), "ShadowCascadeReuseChecks");
        // The ground faces the light at z = .25. The caster lies farther along the light (z = .6), hidden behind the ground
        // for the camera, so only its shadow is visible. Its shadow falls about .26 to the left of the caster.
        RenderSceneFrame Scene(float casterX, RenderDirectionalShadow shadow) => new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("plane", 0)).AddMaterial(ground)
            .AddInstance("ground", "plane", "ground", Matrix4x4.CreateScale(1.9f, 1.9f, 1) * Matrix4x4.CreateTranslation(0, 0, .25f), 1, false)
            .AddInstance("caster", "plane", "ground", Matrix4x4.CreateScale(.3f, .6f, 1) * Matrix4x4.CreateTranslation(casterX, 0, .6f), 7, true)
            .AddCamera("main", Camera)
            .BuildFrame(binding, "main", shadowEnabled: false)
            .WithLighting(new ForwardSceneLighting(new RenderLighting([Sun]), null, null,
                new Dictionary<string, ForwardLightShadow> { ["sun"] = ForwardLightShadow.ProjectedDirectionalCascades(shadow) }));
        int Column(float x) => (int)((x + 1) / 2 * width);
        float Luma(byte[] rgba, float x) { int i = ((height / 2) * width + Column(x)) * 4; return .2126f * rgba[i] + .7152f * rgba[i + 1] + .0722f * rgba[i + 2]; }
        const float left = .3f, right = -.3f; // caster positions; the shadow centres are about .04 and -.56
        bool ShadowAt(byte[] rgba, float casterX) => Luma(rgba, casterX - .26f) < Luma(rgba, .85f) - 20;

        using var renderer = ForwardRenderer.CreatePipeline(paths, new(width, height, width, height), effects);
        report.Device = renderer.DeviceInfo;
        byte[] Capture(string name, float casterX, RenderDirectionalShadow shadow)
        {
            var rgba = renderer.CapturePipeline(Scene(casterX, shadow).ToForwardFrameInput()).ColorRgba;
            PngCapture.Write(Path.Combine(output, "shadow-update-" + name + ".png"), rgba, width, height);
            return rgba;
        }

        var every = Capture("every-a", left, Shadow(Map()));
        var everyMoved = Capture("every-b", right, Shadow(Map()));
        Check("every-frame-follows", ShadowAt(every, left) && ShadowAt(everyMoved, right) && !ShadowAt(everyMoved, left),
            $"EveryFrame draws the map each frame: shadow luma {Luma(every, left - .26f):0} at the first position, {Luma(everyMoved, right - .26f):0} after the move, lit {Luma(every, .85f):0}.");

        var manualFirst = Capture("manual-a", left, Shadow(Map(RenderShadowMapUpdate.Manual, 1)));
        var manualKept = Capture("manual-b", right, Shadow(Map(RenderShadowMapUpdate.Manual, 1)));
        Check("manual-keeps", ShadowAt(manualFirst, left) && ShadowAt(manualKept, left) && !ShadowAt(manualKept, right),
            "Manual keeps the previous map when only the caster moves (shadow.autoUpdate = false): the shadow stays at the first position.");
        var manualRedrawn = Capture("manual-c", right, Shadow(Map(RenderShadowMapUpdate.Manual, 2)));
        Check("manual-revision", ShadowAt(manualRedrawn, right) && !ShadowAt(manualRedrawn, left) && manualRedrawn.SequenceEqual(everyMoved),
            "Increasing Revision draws the map again (shadow.needsUpdate = true); the picture equals the EveryFrame frame.");

        var changedFirst = Capture("changed-a", left, Shadow(Map(RenderShadowMapUpdate.WhenChanged)));
        string? first = renderer.InspectLocalShadowUpdates().Single();
        var changedSame = Capture("changed-b", left, Shadow(Map(RenderShadowMapUpdate.WhenChanged)));
        string? same = renderer.InspectLocalShadowUpdates().Single();
        var changedMoved = Capture("changed-c", right, Shadow(Map(RenderShadowMapUpdate.WhenChanged)));
        string? moved = renderer.InspectLocalShadowUpdates().Single();
        Check("when-changed", changedFirst.SequenceEqual(every) && changedSame.SequenceEqual(every) && changedMoved.SequenceEqual(everyMoved) &&
            first == "declaration" && same == "reused" && moved == "casters",
            $"WhenChanged keeps an unchanged map and redraws when a caster moves; every frame equals the EveryFrame picture. Inspect: {first}, {same}, {moved}.");
        _ = Capture("every-c", left, Shadow(Map()));
        Check("inspect-every-frame", renderer.InspectLocalShadowUpdates().Single() is null, "Maps drawn every frame report null.");

        foreach (int radius in new[] { 1, 2 })
        {
            var loads = Capture("interpolated-r" + radius, left, Shadow(Map(pcfRadius: radius)));
            var sampled = Capture("comparison-r" + radius, left, Shadow(Map(pcfRadius: radius)).WithComparisonSampler());
            int maximum = 0, differing = 0;
            for (int i = 0; i < loads.Length; i++)
            {
                int delta = Math.Abs(loads[i] - sampled[i]);
                if (delta > 0) differing++;
                maximum = Math.Max(maximum, delta);
            }
            Check("comparison-matches-r" + radius, ShadowAt(sampled, left) && maximum <= 2,
                $"The comparison sampler gives the Interpolated picture within the sampler weight precision: {differing} channel values differ, at most {maximum} levels.");
        }
        var excluded = Capture("layers-excluded", left, Shadow(Map(layers: 2)));
        var included = Capture("layers-included", left, Shadow(Map(layers: 2), [new(7, 2)]));
        Check("layers", !ShadowAt(excluded, left) && included.SequenceEqual(every),
            "A cascade with Layers 2 leaves out an unlisted caster (mask 1) and draws it once its instance layers include 2.");
        return checks.ToArray();
    }
}
