using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void WaterSurfaceCpuChecks()
    {
        var o = new WaterSurfaceOptions { Absorption = Vector3.Zero, FoamStrength = 0 };
        var normal = WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 3, 1, 0, o);
        double f0 = Math.Pow((1.333d - 1) / (1.333d + 1), 2);
        Check("water-cpu-fresnel", Math.Abs(normal.X - (1 - f0)) < 1e-6
            && WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 3, 0, 0, o) == Vector3.Zero,
            "Air-side normal incidence reflects about two percent; grazing Fresnel removes transmission.");
        o = o with { Absorption = new(1, .5f, .1f), ScatteringColour = Vector3.Zero, IndexOfRefraction = 1 };
        var absorbed = WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 2, 1, 0, o);
        Check("water-cpu-beer-lambert", Math.Abs(absorbed.X - Math.Exp(-2)) < 1e-6
            && Math.Abs(absorbed.Y - Math.Exp(-1)) < 1e-6 && Math.Abs(absorbed.Z - Math.Exp(-.2)) < 1e-6,
            "Independent scalar absorption follows optical distance with per-channel coefficients in world-unit inverse distance.");
        var tint = new Vector3(.02f, .1f, .2f); o = o with { ScatteringColour = tint };
        var deep = WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 10000, 1, 0, o);
        Check("water-cpu-deep-tint", Vector3.Distance(deep, tint) < 1e-6,
            "At large optical distance the transmitted model approaches the explicit scattering colour without overflow.");
        Check("water-cpu-foam", WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.One, 2, .5f, 1, o) == o.FoamColour,
            "Full instantaneous coverage replaces optical radiance with the author's foam colour.");
        var raw = o with { IndexOfRefraction = 1.333f, Absorption = Vector3.Zero, ReflectionConvention = WaterReflectionConvention.IncidentRadiance };
        var weighted = raw with { ReflectionConvention = WaterReflectionConvention.AlreadyWeighted };
        Check("water-cpu-reflection-convention", Vector3.Distance(
            WaterSurfaceAuthoring.EvaluateColour(Vector3.Zero, Vector3.One, 0, 1, 0, raw),
            WaterSurfaceAuthoring.EvaluateColour(Vector3.Zero, new((float)f0), 0, 1, 0, weighted)) < 1e-6,
            "An already BRDF/Fresnel-weighted reflection is not multiplied by Fresnel twice.");
        Reject("water-cpu-negative-absorption", () => WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 1, 1, 0, o with { Absorption = new(-1, 0, 0) }));
        Reject("water-cpu-invalid-up", () => WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 1, 1, 0, o with { Up = Vector3.Zero }));
        Reject("water-cpu-invalid-index", () => WaterSurfaceAuthoring.EvaluateColour(Vector3.One, Vector3.Zero, 1, 1, 0, o with { IndexOfRefraction = .5f }));
        uint[] ids = [3, 1]; var selection = RenderSceneSelection.Exclude(ids); ids[0] = 9;
        Check("water-cpu-layer-owned-selection", selection.ObjectIds.SequenceEqual(new uint[] { 1, 3 }), "Object selection owns sorted stable IDs.");
        Reject("water-cpu-layer-duplicate", () => RenderSceneSelection.Exclude(1, 1));
    }

    private static int WaterSurfaceRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            WaterSurfaceCpuChecks(); OceanFftCpuChecks();
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            if (gpu) { OceanFftGpuChecks(cooker, options["--shaders"], output, report); WaterSurfaceGpu(cooker, options["--shaders"], output, report); WaterLowResolutionGpuChecks(cooker, options["--shaders"], output, report); report.GpuStatus = "passed"; }
            Check("water-scope", true, "One air-side screen refraction layer, depth absorption, instantaneous shallow/slope foam and one N8/16 GPU FFT patch. No underwater, multi-layer transparency, choppy FFT, foam History or large ocean cascade certification.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static OceanFftDefinition WaterFft() => OceanFftAuthoring.Build(new()
    { Resolution = 16, Size = new(6, 5), MaximumAmplitude = .35f, WindDirection = new(1, .3f), Seed = 7 });
    private static RenderSceneFrame WaterScene(string hash, OceanFftDefinition fft, float cameraShift = 0, int width = OceanWidth, int height = OceanHeight, bool consoleMeshes = false)
    {
        string waterId = consoleMeshes ? "game-sphere" : "water", bottomId = consoleMeshes ? "game-ground" : "bottom", rockId = consoleMeshes ? "game-cube" : "rock";
        var flat = OceanWaveAuthoring.Build(new(9, 9, new(8, 7), Vector3.Zero), [new(Vector2.UnitX, 0, 1)]).CreateGeometry("bottom");
        var vertices = flat.Vertices.Select(v => v with { Position = v.Position with { Y = -.15f - (v.Position.X + 4) * .17f },
            Normal = Vector3.Normalize(new Vector3(.17f, 1, 0)) }).ToArray();
        var mesh = new ForwardMesh(bottomId, vertices, flat.Indices, Hash(MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray().Concat(MemoryMarshal.AsBytes(flat.Indices.AsSpan()).ToArray()).ToArray()), "WaterSample.SlopedBottom");
        byte[] pixels = new byte[16 * 16 * 4];
        for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
        { int i = (y * 16 + x) * 4; bool white = (x + y) % 2 == 0; pixels[i] = white ? (byte)240 : (byte)60; pixels[i + 1] = white ? (byte)190 : (byte)80; pixels[i + 2] = white ? (byte)95 : (byte)100; pixels[i + 3] = 255; }
        var eye = new Vector3(1.8f + cameraShift, 4.5f, 6.5f); var target = new Vector3(cameraShift * .3f, -.2f, 0);
        var camera = ForwardCamera.Create(eye, target, new(-3, 8, 4), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.1f, (float)width / height, .1f, 30); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
        return new RenderSceneBuilder().AddMesh(fft.CreateGeometry(waterId)).AddMesh(mesh).AddMesh(ForwardGeometry.Cube(rockId))
            .AddTexture("checker", new Texture2DAsset(16, 16, pixels, TextureColorSpace.Srgb, TextureFilter.Nearest, TextureAddress.Clamp))
            .AddOpaqueMaterial("water-material", new(.025f, .09f, .14f, 1), 0, .1f)
            .AddOpaqueMaterial("bottom-material", Vector4.One, 0, .7f, "checker").AddOpaqueMaterial("rock-material", new(.5f, .08f, .025f, 1))
            .AddInstance("ocean", waterId, "water-material", Matrix4x4.Identity, 1, false)
            .AddInstance("bed", bottomId, "bottom-material", Matrix4x4.Identity, 2, false)
            .AddInstance("stone", rockId, "rock-material", Matrix4x4.CreateScale(.35f, .65f, .35f) * Matrix4x4.CreateTranslation(.65f, -.2f, .2f), 3, false)
            .AddCamera("view", camera).BuildFrame(Input(hash).Binding, "view", shadowEnabled: false, instanced: false);
    }
    private static RenderGBufferLightingDefinition WaterBaseLighting(string id, float gain = 1, RenderGBufferLayout? layout = null)
    {
        var b = new RenderGBufferLightingBuilder(layout ?? RenderGBufferLayout.Standard); var value = b.Uniform("backgroundGain", gain);
        b.Graph.RegisterNative(new("waterBaseGain", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("c", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("g", ShaderValueType.Float)], "c*g", [ShaderStage.Compute], ["float32"]));
        return b.BuildRadiance(id, b.Graph.Call<ShaderFloat3>("waterBaseGain", null, ShaderValue.From(b.Graph.Rgb(b.Surface.BaseColor)), ShaderValue.From(value.Expression)), addEmission: false);
    }

    private static void WaterSurfaceGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var job = new RenderAuthoringJob(cooker); var fft = WaterFft(); var scene = WaterScene(report.BuildHash, fft); var input = scene.ToForwardFrameInput();
        var main = WaterBaseLighting("waterSceneColour"); var background = WaterBaseLighting("waterOpaqueColour");
        var reflectionBuilder = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        var reflection = reflectionBuilder.BuildRadiance("waterReflectionRadiance", reflectionBuilder.Graph.Constant(new Vector3(.8f, .9f, 1.2f), ShaderSemantic.LinearColor), addEmission: false);
        var options = new WaterSurfaceOptions { ShoreFoamDepth = .55f, CrestFoamSlope = .001f, CrestFoamWidth = .015f, FoamStrength = .6f };
        OceanFftComposition? spectrum = null; WaterSurfaceComposition? water = null;
        RenderColor Compose(RenderAuthoringComposer c, uint excluded = 1, WaterSurfaceOptions? values = null)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended); spectrum = fft.Compose(c, "fft", "water");
            var view = c.Deferred("waterGeometry", "world", "view", main, outputs: new Dictionary<string, RenderGBufferLightingDefinition> { ["reflection"] = reflection },
                guideStorage: RenderDeferredGuideStorage.GBufferImage, layers: [new("background", RenderSceneSelection.Exclude(excluded), background)]);
            water = WaterSurfaceAuthoring.Build(c, view, view.Layers["background"], "water", values ?? options, reflection: view.Lighting["reflection"]); return water.Color;
        }
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(applied, report); Check("water-gpu-public-apply", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var activeWater = water!; var activeSpectrum = spectrum!;
            var frame = session.Capture(input); SaveCompositionCapture("water-full-time-0", frame, report, output);
            var layer = session.InspectDeferredLayer("background"); var geometry = session.InspectDeferredGeometry();
            var signal = session.ReadPipelineTensor(activeWater.Signal.ResourceId); var primary = session.ReadDeferredGBuffer("depth");
            var secondary = session.ReadDeferredLayerGBuffer("background", "depth"); var ids = session.ReadDeferredLayerGBuffer("background", "objectId");
            Check("water-gpu-filtered-same-frame-layer", layer.Geometry.DrawRevision == geometry.DrawRevision
                && layer.Lighting.SourceDrawRevision == layer.Geometry.DrawRevision && layer.CompletedSubmission == geometry.CompletedSubmission
                && layer.Geometry.Images.Single(i => i.Id == "depth").Image != geometry.Images.Single(i => i.Id == "depth").Image
                && !ids.ObjectIds.Contains(1u) && ids.ObjectIds.Contains(2u) && ids.ObjectIds.Contains(3u),
                "The filtered layer has its own actual depth, sees the same complete instance table and finishes on the primary frame submission; water alone is excluded.");
            int waterPixels = 0, refractedPixels = 0, preservedPixels = 0; float minPath = float.MaxValue, maxPath = 0, maxFoam = 0;
            for (int i = 0; i < OceanWidth * OceanHeight; i++)
            {
                int p = i * 4; if (signal[p] >= 0)
                {
                    waterPixels++; minPath = MathF.Min(minPath, signal[p + 2]); maxPath = MathF.Max(maxPath, signal[p + 2]); maxFoam = MathF.Max(maxFoam, signal[p + 3]);
                    float u = (i % OceanWidth + .5f) / OceanWidth, v = (i / OceanWidth + .5f) / OceanHeight;
                    if (Vector2.Distance(new(u, v), new(signal[p], signal[p + 1])) > .002f) refractedPixels++;
                }
                else if (primary.Values[i] == secondary.Values[i] && primary.Values[i] < 1) preservedPixels++;
            }
            Check("water-gpu-refraction-depth-foam", signal.All(float.IsFinite) && waterPixels > 30 && refractedPixels > 10
                && maxPath - minPath > .1f && maxFoam > .05f && maxFoam <= options.FoamStrength + 1e-6f && preservedPixels > 10,
                $"Actual water={waterPixels}, displaced background UV={refractedPixels}, path={minPath:R}..{maxPath:R}, foamMax={maxFoam:R}, opaque foreground/non-water={preservedPixels}.");
            int cooks = cooker.CookCount; long objects = session.Resources().Created;
            void SetOptics(WaterSurfaceOptions next)
            { var defs = activeWater.WithOptions(next); job.SetParameters(session, session.Revision, activeWater.SignalPassId, defs.Signal); job.SetParameters(session, session.Revision, activeWater.CompositePassId, defs.Composite); }
            SetOptics(options with { FoamStrength = 0, Absorption = Vector3.Zero, RefractionStrength = 0 });
            var clear = session.Capture(input); SaveCompositionCapture("water-no-absorption-foam-refraction", clear, report, output);
            var clearSignal = session.ReadPipelineTensor(activeWater.Signal.ResourceId);
            Check("water-gpu-optics-value-update", !clear.ColorRgba.SequenceEqual(frame.ColorRgba) && clearSignal.Where((_, i) => i % 4 == 3).All(f => f == 0)
                && cooker.CookCount == cooks && session.Resources().Created == objects,
                "Optics-off changes the actual image and foam signal through typed value edits without new Cook/native objects.");
            SetOptics(options); job.SetParameters(session, session.Revision, activeSpectrum.TimePassId, fft.WithTime(.75f));
            job.SetDeferredLightingBatch(session, session.Revision, layers: new Dictionary<string, RenderGBufferLightingDefinition> { ["background"] = WaterBaseLighting("waterOpaqueColour", .8f) });
            Check("water-gpu-layer-value-no-cook", cooker.CookCount == cooks && session.Resources().Created == objects,
                "Layer-only Lighting values use the ordinary validated batch without Cook/native creation and will be saved as current values.");
            var animated = session.Capture(input); SaveCompositionCapture("water-full-time-075", animated, report, output);
            var acceptedSignal = session.ReadPipelineTensor(activeWater.Signal.ResourceId); var acceptedVertices = session.ReadPipelineTensor(activeSpectrum.Vertices.ResourceId);
            var saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "water-surface.dpv"), saved);
            Check("water-gpu-owned-schema", DevelopmentPipelinePackage.Load(saved).ColorPipeline!.Deferred!.Layers.ContainsKey("background")
                && saved.Length <= DevelopmentPipelinePackage.MaximumBytes, "Named depth + selected layer + FFT and current optical values round-trip through the owned schema in the existing save limit; bytes=" + saved.Length);
            using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
            {
                try
                {
                    var restored = cold.CaptureComposition(scene, "world"); var coldSignal = cold.ReadPipelineTensor(activeWater.Signal.ResourceId); var coldVertices = cold.ReadPipelineTensor(activeSpectrum.Vertices.ResourceId);
                    Check("water-gpu-owned-cold-exact", restored.ColorRgba.SequenceEqual(animated.ColorRgba)
                        && MemoryMarshal.AsBytes(coldSignal.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(acceptedSignal.AsSpan()))
                        && MemoryMarshal.AsBytes(coldVertices.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(acceptedVertices.AsSpan())) && cooker.CookCount == cooks,
                        "Compiler-free cold restore regenerates exact current FFT vertices, named-depth optical signal and pixels.");
                }
                finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            }
            long revision = session.Revision; var bad = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, 99), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(bad, report);
            Check("water-gpu-absent-selection-old-hold", !bad.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && session.Capture(input).ColorRgba.SequenceEqual(animated.ColorRgba), "An absent layer ObjectId refuses the candidate and retains exact current values and pixels.");
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, values: options with { Absorption = new(-1, 0, 0) }), RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(invalid, report);
            Check("water-gpu-invalid-optics-old-hold", !invalid.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved), "Invalid author optics cannot replace the accepted candidate.");
            var nan = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var negative = nan.Uniform("negative", -1f);
            nan.Graph.RegisterNative(new("invalidLayer", ShaderValueType.Float3, ShaderSemantic.LinearColor, [new("x", ShaderValueType.Float)],
                "float3(sqrt(x))", [ShaderStage.Compute], ["float32"]));
            var invalidLighting = nan.BuildRadiance("invalidBackground", nan.Graph.Call<ShaderFloat3>("invalidLayer", null, ShaderValue.From(negative.Expression)), addEmission: false);
            var nanCandidate = job.TryApply(session, revision, scene, "world", settings, effects, c =>
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended); fft.Compose(c, "fft", "water");
                return c.Deferred("waterGeometry", "world", "view", main, guideStorage: RenderDeferredGuideStorage.GBufferImage,
                    layers: [new("background", RenderSceneSelection.Exclude(1), invalidLighting)]).Color;
            }, RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(nanCandidate, report);
            Check("water-gpu-unused-layer-nan-old-hold", !nanCandidate.Applied
                && nanCandidate.Diagnostics.Any(d => d.Code.StartsWith("DEFERRED_LAYER_NONFINITE_RESULT", StringComparison.Ordinal))
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && session.Capture(input).ColorRgba.SequenceEqual(animated.ColorRgba),
                "Even unconsumed layer HDR must pass the complete GPU finite scan; finite input producing NaN refuses the candidate with old bytes/pixels intact: "
                + string.Join(";", nanCandidate.Diagnostics.Select(d => d.Code)));
            var moved = WaterScene(report.BuildHash, fft, .5f); var movedCapture = session.Capture(moved.ToForwardFrameInput());
            SaveCompositionCapture("water-camera-moved", movedCapture, report, output);
            Check("water-gpu-camera-movement", !movedCapture.ColorRgba.SequenceEqual(animated.ColorRgba) && session.ReadPipelineTensor(activeWater.Signal.ResourceId).All(float.IsFinite), "Same-view depth reconstruction follows a changed perspective camera.");
            var timings = new List<OceanRouteDrawObservation>(); int warmCooks = cooker.CookCount;
            for (int i = 0; i < 3; i++) _ = session.Draw(input);
            for (int i = 0; i < 24; i++)
            {
                var before = session.Resources(); long mapped = session.InspectGeometryValidation().Single().HostMappedBytes;
                long start = Stopwatch.GetTimestamp(); job.SetParameters(session, session.Revision, activeSpectrum.TimePassId, fft.WithTime(.75f + i / 60f));
                double uniform = Stopwatch.GetElapsedTime(start).TotalMilliseconds; start = Stopwatch.GetTimestamp(); var ordinary = session.Draw(input);
                double wall = Stopwatch.GetElapsedTime(start).TotalMilliseconds; var after = session.Resources(); var proof = session.InspectGeometryValidation().Single();
                var g = session.InspectDeferredGeometry(); var l = session.InspectDeferredLighting(); var observedLayer = session.InspectDeferredLayer("background");
                Check("water-gpu-frame-" + i, ordinary.ColorRgba.Length == 0 && after.SubmittedSerial - before.SubmittedSerial == 1 && after.Created == before.Created
                    && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && proof.HostMappedBytes - mapped == 16
                    && observedLayer.CompletedSubmission == g.CompletedSubmission && observedLayer.Geometry.DrawRevision == g.DrawRevision,
                    "One fused FFT/geometry/layer/optics Submit; zero ordinary image/tensor transfer, one 16-byte geometry guard receipt.");
                timings.Add(new(i + 1, .75f + i / 60f, uniform, wall, 0, 1, after.SubmittedSerial - before.SubmittedSerial, after.AllocationBytes,
                    after.Created - before.Created, 0, proof.HostMappedBytes - mapped, g.DrawRevision, l.SourceDrawRevision, ordinary.PassTimings, ordinary.GpuTimestamps, []));
            }
            File.WriteAllText(Path.Combine(output, "water-draw-timing.json"), JsonSerializer.Serialize(timings.ToArray(), OceanRouteJson.Default.OceanRouteDrawObservationArray) + "\n");
            Check("water-gpu-ordinary-no-cook", cooker.CookCount == warmCooks, "24 warm animated Draws keep all typed Cook products.");
            var walls = timings.Select(t => t.DrawWallMilliseconds).Order().ToArray();
            Check("water-gpu-cost-evidence", true, "192x128 short Draw wall median=" + ((walls[11] + walls[12]) * .5).ToString("R", CultureInfo.InvariantCulture)
                + "ms, max=" + walls[^1].ToString("R", CultureInfo.InvariantCulture) + "ms. Offscreen, not actual Present/1080p/long-term 60FPS certification.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("water-gpu-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "All FFT/layer/water and refused/cold owners reclaim tracked GPU objects and allocations.");
    }
}
