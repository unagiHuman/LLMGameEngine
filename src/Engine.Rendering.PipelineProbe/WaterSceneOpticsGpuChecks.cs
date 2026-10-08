using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int Q4OpticsWidth = 64, Q4OpticsHeight = 36;
    private static readonly Vector3 Q4OpticsFallback = new(.2f, .4f, .8f);
    private static readonly Vector3 Q4OpticsNormal = Vector3.Normalize(new(.18f, 1, -.12f));
    private sealed class Q4OpticsDefinitions
    {
        public RenderStorageBuffer Hits = null!;
        public RenderColor Reflection = null!;
        public RenderColor Background = null!;
        public WaterSurfaceComposition Water = null!;
        public RenderShaderDefinition Trace = null!;
        public RenderShaderParameter<ShaderFloat3> TraceNormal = null!;
        public RenderShaderParameter<ShaderFloat> Coverage = null!;
    }

    private static int WaterSceneOpticsGpuRun(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !values.TryAdd(args[i], args[++i])) return 2;
        if (values.Count != 3) return 2;
        string output = Path.GetFullPath(values["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        try
        {
            using var cooker = new ShaderDevelopmentCooker(values["--engine-root"], Path.Combine(output, "cook"));
            string shaders = values["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(Q4OpticsWidth, Q4OpticsHeight, Q4OpticsWidth, Q4OpticsHeight);
            var scene = HybridScene(report.BuildHash, 0); var input = scene.ToForwardFrameInput();
            var optics = new WaterSurfaceOptions { FoamStrength = 0, Absorption = new(.7f, .2f, .08f),
                ScatteringColour = new(.02f, .12f, .2f), RefractionStrength = .7f, MaximumOpticalPath = 12 };
            var traceOptions = new WaterSceneReflectionOptions { Steps = 32, RefinementSteps = 5, MaximumDistance = 12, Thickness = .18f, MaximumRoughness = .8f };
            var job = new RenderAuthoringJob(cooker); Q4OpticsDefinitions? current = null;
            RenderColor Compose(RenderAuthoringComposer c, bool diagnostic = false, bool invalidCoverage = false, bool invalidNormal = false)
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
                c.Material("mirror", HybridSurface(true));
                c.Material("room", HybridSurface(false));
                var view = c.Deferred("q4-geometry", "world", "view", WaterBaseLighting("q4Main"), guideStorage: RenderDeferredGuideStorage.GBufferImage,
                    layers: [new("background", RenderSceneSelection.Exclude(HybridMirrorId), WaterBaseLighting("q4Background"))]);
                var background = view.Layers["background"];
                var defs = new Q4OpticsDefinitions { Background = background.Color }; current = defs;
                defs.Hits = c.Resources.StorageBuffer("q4-hits", RenderBufferExtent.Render);
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                // Numeric Compute uniforms carry None; an explicit public function establishes their world-space meaning.
                // Do not normalize here: the trace's own finite/nonzero normal guard remains responsible for rejecting zero.
                defs.TraceNormal = b.Uniform("q4TraceNormal", invalidNormal ? Vector3.Zero : Q4OpticsNormal);
                g.EnsureNative(new("q4WorldNormalFromNumeric", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
                    [new("numeric", ShaderValueType.Float3)], "numeric", [ShaderStage.Compute], ["float32"]));
                var traceNormal = g.Call<ShaderFloat3>("q4WorldNormalFromNumeric", null, ShaderValue.From(defs.TraceNormal.Expression));
                var hit = WaterSceneReflectionAuthoring.Trace(b, view, background, traceNormal, g.Constant(.14f), traceOptions);
                defs.Trace = b.Build("q4ActualReflectionHits", ScreenReflectionHitRecord.Encode(g, hit));
                c.Compute("q4-hits", defs.Hits, defs.Trace);
                var rb = new RenderShaderBuilder(); var rg = rb.Graph;
                var decoded = ScreenReflectionHitRecord.Decode(rg, rb.Buffer("q4Hits", defs.Hits, TextureFilter.Nearest),
                    rb.Color("q4Donor", background.Color, TextureFilter.Nearest), rg.Input<ShaderFloat2>("uv"));
                var blend = WaterSceneReflectionAuthoring.BlendIncident(rb, decoded, rg.Constant(Q4OpticsFallback, ShaderSemantic.LinearColor));
                defs.Reflection = c.Color("q4-reflection", view.Color, rb.Build("q4ActualIncidentBlend", rg.Compose(blend.Radiance, rg.Constant(1f))));
                defs.Water = WaterSurfaceAuthoring.BuildAuthored(c, view, background, "q4-water", new()
                {
                    Normal = (builder, world, geometric) => builder.Graph.Constant(Q4OpticsNormal, ShaderSemantic.WorldNormal),
                    SurfaceCoverage = (builder, world, geometric) =>
                    {
                        defs.Coverage = builder.Uniform("q4WaterCoverage", invalidCoverage ? 2f : 1f);
                        return defs.Coverage.Expression;
                    },
                    RefractedFallbackOpticalPath = (builder, world, incoming, normal, direction, maximum) =>
                    {
                        builder.Graph.EnsureNative(new("q4DirectionFallbackPath", ShaderValueType.Float, ShaderSemantic.None,
                            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("maximum", ShaderValueType.Float)],
                            "min(maximum,2.0*max(-ray.y,0.0))", [ShaderStage.Compute], ["float32"]));
                        return builder.Graph.Call<ShaderFloat>("q4DirectionFallbackPath", null, ShaderValue.From(direction), ShaderValue.From(maximum));
                    },
                    DiagnosticView = diagnostic ? WaterSurfaceDiagnosticView.OpticalPath : WaterSurfaceDiagnosticView.None
                }, options: optics, reflection: defs.Reflection);
                return defs.Water.Color;
            }
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var initial = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(initial, report);
                Check("q4-optics-gpu-owned-layer-apply", initial.Applied, string.Join(";", initial.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var active = current!; _ = session.Capture(input);
                var hits = session.ReadPipelineTensor(active.Hits.ResourceId); var incident = session.ReadPipelineTensor(active.Reflection.ResourceId);
                var donor = session.ReadPipelineTensor(active.Background.ResourceId); var signal = session.ReadPipelineTensor(active.Water.Signal.ResourceId);
                var mainDepth = session.ReadDeferredGBuffer("depth"); var donorDepth = session.ReadDeferredLayerGBuffer("background", "depth");
                var donorIds = session.ReadDeferredLayerGBuffer("background", "objectId");
                int hitCount = 0, missCount = 0; double maximumBlendError = 0;
                for (int i = 0; i < Q4OpticsWidth * Q4OpticsHeight; i++)
                {
                    int p = i * 4; Vector3 expected = Q4OpticsFallback;
                    if (hits[p + 2] > 0)
                    {
                        hitCount++;
                        int x = Math.Clamp((int)(hits[p] * Q4OpticsWidth), 0, Q4OpticsWidth - 1), y = Math.Clamp((int)(hits[p + 1] * Q4OpticsHeight), 0, Q4OpticsHeight - 1);
                        int q = (y * Q4OpticsWidth + x) * 4;
                        expected = Vector3.Lerp(Q4OpticsFallback, new(donor[q], donor[q + 1], donor[q + 2]), hits[p + 3]);
                    }
                    else missCount++;
                    maximumBlendError = Math.Max(maximumBlendError, Vector3.Distance(expected, new(incident[p], incident[p + 1], incident[p + 2])));
                }
                Check("q4-optics-gpu-hit-miss-and-donor-rgb", hits.All(float.IsFinite) && hitCount > 5 && missCount > 5 && maximumBlendError < .00002
                    && !donorIds.ObjectIds.Contains(HybridMirrorId),
                    $"Real water-excluded Layer hit={hitCount}, miss={missCount}; independently sampled donor + confidence blend max error={maximumBlendError:R}.");
                var one = session.ReadPipelineTensor(active.Water.Color.ResourceId); int cooks = cooker.CookCount; long created = session.Resources().Created;
                void Coverage(float value) => job.SetParameters(session, session.Revision, active.Water.CompositePassId,
                    active.Water.CompositeShader.WithParameter(active.Coverage, value));
                Coverage(0); _ = session.Draw(input); var zero = session.ReadPipelineTensor(active.Water.Color.ResourceId);
                Coverage(.5f); _ = session.Draw(input); var half = session.ReadPipelineTensor(active.Water.Color.ResourceId);
                int waterPixels = 0, otherPixels = 0; double maximumCoverageError = 0, maximumZeroError = 0; bool visibleChange = false;
                for (int i = 0; i < Q4OpticsWidth * Q4OpticsHeight; i++)
                {
                    int p = i * 4;
                    if (signal[p] >= 0)
                    {
                        waterPixels++;
                        for (int k = 0; k < 4; k++)
                        {
                            maximumZeroError = Math.Max(maximumZeroError, Math.Abs(zero[p + k] - donor[p + k]));
                            maximumCoverageError = Math.Max(maximumCoverageError, Math.Abs(half[p + k] - (zero[p + k] + one[p + k]) * .5f));
                            visibleChange |= Math.Abs(one[p + k] - zero[p + k]) > .01f;
                        }
                    }
                    else
                    {
                        otherPixels++;
                        for (int k = 0; k < 4; k++) if (zero[p + k] != one[p + k] || half[p + k] != one[p + k]) maximumCoverageError = double.PositiveInfinity;
                    }
                }
                Check("q4-optics-gpu-thin-water-coverage", waterPixels > 20 && otherPixels > 20 && visibleChange && maximumZeroError < .00003 && maximumCoverageError < .00003,
                    $"Water={waterPixels}, opaque/clear={otherPixels}; coverage0 donor max={maximumZeroError:R}, coverage .5 interpolation/other-pixel error={maximumCoverageError:R}.");
                Check("q4-optics-gpu-coverage-value-no-cook", cooker.CookCount == cooks && session.Resources().Created == created,
                    "Coverage is a same-pass typed value update, without Cook or resource creation.");
                var beforeHits = hits;
                var tilted = active.Trace.WithParameter(active.TraceNormal, Vector3.Normalize(new Vector3(-.3f, 1, .15f)));
                job.SetParameters(session, session.Revision, "user-q4-hits", tilted); _ = session.Draw(input);
                var afterHits = session.ReadPipelineTensor(active.Hits.ResourceId);
                Check("q4-optics-gpu-shading-normal-updates-ray", afterHits.All(float.IsFinite) && !afterHits.SequenceEqual(beforeHits)
                    && cooker.CookCount == cooks && session.Resources().Created == created,
                    "Changing the authored shading normal changes actual current-screen reflection UV/distance/confidence without new resources.");
                var diagnostic = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, diagnostic: true), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(diagnostic, report); Check("q4-optics-gpu-refracted-fallback-apply", diagnostic.Applied, string.Join(";", diagnostic.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                active = current!; var capture = session.Capture(input); var pathDiagnostic = session.ReadPipelineTensor(active.Water.Color.ResourceId);
                signal = session.ReadPipelineTensor(active.Water.Signal.ResourceId); mainDepth = session.ReadDeferredGBuffer("depth"); donorDepth = session.ReadDeferredLayerGBuffer("background", "depth");
                var camera = RenderViewInputs.Create(scene.Camera); double maximumDirectionPathError = 0; int checkedPaths = 0;
                for (int i = 0; i < Q4OpticsWidth * Q4OpticsHeight; i++)
                {
                    if (signal[i * 4] < 0 || mainDepth.Values[i] >= donorDepth.Values[i]) continue;
                    var uv = new Vector2((i % Q4OpticsWidth + .5f) / Q4OpticsWidth, (i / Q4OpticsWidth + .5f) / Q4OpticsHeight);
                    var world = camera.Sample(uv, mainDepth.Values[i]).WorldPosition; var incoming = camera.IncidentDirection(world);
                    double dot = Vector3.Dot(incoming, Q4OpticsNormal), ior = optics.IndexOfRefraction;
                    var snell = incoming / optics.IndexOfRefraction - Q4OpticsNormal * (float)(dot / ior + Math.Sqrt(Math.Max(0, 1 - (1 - dot * dot) / (ior * ior))));
                    var direction = Vector3.Normalize(Vector3.Lerp(incoming, snell, optics.RefractionStrength));
                    double expected = Math.Min(optics.MaximumOpticalPath, 2 * Math.Max(-direction.Y, 0)) / optics.MaximumOpticalPath;
                    maximumDirectionPathError = Math.Max(maximumDirectionPathError, Math.Abs(pathDiagnostic[i * 4 + 1] - expected)); checkedPaths++;
                }
                Check("q4-optics-gpu-fallback-uses-current-snell", checkedPaths > 20 && maximumDirectionPathError < .00003,
                    $"Fallback callback direction agrees with independent CPU authored-normal Snell + strength blend at {checkedPaths} water pixels; max normalized path error={maximumDirectionPathError:R}.");
                byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "q4-optics.dpv"), saved);
                using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try
                    {
                        var restored = cold.CaptureComposition(scene, "world");
                        Check("q4-optics-gpu-owned-cold-exact", restored.ColorRgba.SequenceEqual(capture.ColorRgba)
                            && cold.ReadPipelineTensor(active.Hits.ResourceId).SequenceEqual(session.ReadPipelineTensor(active.Hits.ResourceId)),
                            "Compiler-free owned restore regenerates reflection records and diagnostic pixels exactly; no GPU image contents are saved.");
                    }
                    finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                }
                long revision = session.Revision;
                var invalid = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, diagnostic: true, invalidCoverage: true), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(invalid, report);
                Check("q4-optics-gpu-hidden-invalid-coverage-old-hold", !invalid.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                    && session.Capture(input).ColorRgba.SequenceEqual(capture.ColorRgba),
                    "Out-of-range coverage is refused even where diagnostic output does not blend it; accepted package/pixels remain unchanged: " + string.Join(";", invalid.Diagnostics.Select(d => d.Code)));
                var invalidRay = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, diagnostic: true, invalidNormal: true), RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(invalidRay, report);
                Check("q4-optics-gpu-invalid-ray-old-hold", !invalidRay.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved),
                    "An eager zero shading normal rejects the complete reflection candidate and preserves the accepted version: " + string.Join(";", invalidRay.Diagnostics.Select(d => d.Code)));
                _ = session.Draw(input);
                Check("q4-optics-gpu-normal-transfer-zero", session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Explicit numeric/Capture checks are separate from ordinary GPU-only Draw.");
                using (var metricsStream = File.Create(Path.Combine(output, "metrics.json")))
                using (var metrics = new Utf8JsonWriter(metricsStream, new JsonWriterOptions { Indented = true }))
                {
                    metrics.WriteStartObject();
                    metrics.WriteNumber("width", Q4OpticsWidth); metrics.WriteNumber("height", Q4OpticsHeight);
                    metrics.WriteNumber("hitCount", hitCount); metrics.WriteNumber("missCount", missCount);
                    metrics.WriteNumber("waterPixels", waterPixels); metrics.WriteNumber("otherPixels", otherPixels);
                    metrics.WriteNumber("maximumBlendError", maximumBlendError); metrics.WriteNumber("maximumZeroError", maximumZeroError);
                    metrics.WriteNumber("maximumCoverageError", maximumCoverageError); metrics.WriteNumber("checkedPaths", checkedPaths);
                    metrics.WriteNumber("maximumDirectionPathError", maximumDirectionPathError); metrics.WriteNumber("ownedBytes", saved.Length);
                    metrics.WriteString("scope", "Small same-view receiver/donor, coverage, incident blend and refracted fallback fixture; no rough GGX, reflection History, complete ocean or performance certification.");
                    metrics.WriteEndObject();
                }
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("q4-optics-gpu-resources-recovered", report.Teardowns.All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed),
                "Accepted, failed-candidate and owned-cold GPU owners recover normally.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
