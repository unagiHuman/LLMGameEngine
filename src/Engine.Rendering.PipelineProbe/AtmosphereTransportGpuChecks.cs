using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int AtmosphereTransportGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try { AtmosphereTransportGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report); report.Status = "passed"; report.GpuStatus = "passed"; }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void AtmosphereTransportGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var model = new AtmosphereModel(new() { ObserverAltitudeMetres = 1_000f, MetresPerWorldUnit = 100f, SolarIrradiance = new Vector3(3f),
            GroundAlbedo = new(.2f, .3f, .15f), MultipleScatteringScale = 1f }, new() { MultipleScattering = new() { AltitudeSamples = 4, SunZenithSamples = 8, DirectionSamples = 16, GroundHemisphereSamples = 8 } });
        var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        AtmosphereGpuComposition? composition = null;
        Vector3 referencePosition = input.Scene.Camera.Eye;
        RenderColor Compose(RenderAuthoringComposer c, float shadow)
        {
            var source = c.Forward("scene", "world", "view");
            composition = AtmosphereGpuAuthoring.Build(c, source, model, "gpu-atmosphere", new() { Steps = 16, MaxDistanceWorldUnits = 64f, ReferenceWorldPosition = referencePosition },
                shader => _ => shader.Graph.Constant(shadow));
            var witness = new RenderShaderBuilder(RenderShaderKind.Compute); var g = witness.Graph;
            var depth = g.SampleDepth(witness.Depth("depth", source.Depth), g.Input<ShaderFloat2>("uv"));
            var db = c.Resources.StorageBuffer("atmosphere-depth", RenderBufferExtent.Render);
            c.Compute("atmosphere-depth", db, witness.Build("depthWitness", g.Compose(g.Broadcast(depth), g.Constant(1f))));
            return composition.Output;
        }
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, 1f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check("transport-public-apply", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var current = composition!; var frame = applied.Application!.Frame!;
            var tensor = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport");
            var depth = session.ReadPipelineTensor("user-buffer-atmosphere-depth");
            Check("transport-finite-sky-geometry", tensor.All(float.IsFinite) && tensor.Where((_, i) => i % 4 < 3).Any(x => x > .01f)
                && depth.Where((_, i) => i % 4 == 0).Any(x => x < 1f) && depth.Where((_, i) => i % 4 == 0).Any(x => x == 1f),
                "Actual combined GPU Sky/Aerial uses both foreground and clear background with linear HDR radiance.");
            SaveCompositionCapture("transport", frame, report, output);
            var bytes = job.SaveCurrent(session); var saved = DevelopmentPipelinePackage.Load(bytes);
            Check("transport-owned-float-table", bytes.Length <= DevelopmentPipelinePackage.MaximumBytes
                && CubePayload.Encode(saved.ColorPipeline!.SampleCubeAsset(current.PassId, "atmosphereTransportData")).SequenceEqual(CubePayload.Encode(current.Transport!.Data)),
                "MS and ground data remain RGBA32F, owned CUB1 exact bytes; no RGBA8 quantization: " + bytes.Length);
            using (var restored = saved.CreateRenderer())
            {
                try { var cold = restored.CaptureComposition(scene, "world"); Check("transport-owned-cold", cold.ColorRgba.SequenceEqual(frame.ColorRgba)
                    && MemoryMarshal.AsBytes(restored.ReadPipelineTensor("user-color-gpu-atmosphere-transport").AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(tensor.AsSpan())), "Compiler-free cold GPU matches complete radiance and pixels."); }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            long created = session.Resources().Created; int cooks = cooker.CookCount;
            var doubled = current.WithFrame(AtmosphereGpuFrame.FromModel(model, input.Scene.Camera.Eye) with { SolarIrradiance = model.Parameters.SolarIrradiance * 2f });
            job.SetParameters(session, session.Revision, current.PassId, doubled); session.Draw(input);
            var next = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport"); float maximum = 0f;
            for (int i = 0; i < tensor.Length; i++) if (i % 4 < 3) { maximum = MathF.Max(maximum, MathF.Abs(next[i] - tensor[i] * 2f));
                if (MathF.Abs(next[i] - tensor[i] * 2f) > 2e-5f + MathF.Abs(tensor[i]) * 2e-5f) throw new InvalidOperationException("GPU transport energy linearity " + i); }
            Check("transport-no-cook-energy-linearity", cooker.CookCount == cooks && session.Resources().Created == created,
                "Single + multiple + ground + disk scale with accepted solar energy; max absolute difference=" + maximum + "; no Cook/native creation.");
            var zero = current.WithFrame(AtmosphereGpuFrame.FromModel(model, input.Scene.Camera.Eye) with { SolarIrradiance = Vector3.Zero });
            job.SetParameters(session, session.Revision, current.PassId, zero); session.Draw(input);
            Check("transport-zero-source-black", session.ReadPipelineTensor("user-color-gpu-atmosphere-transport").Where((_, i) => i % 4 < 3).All(x => x == 0f), "No solar source produces exact black through direct/multiple/ground terms.");
            var retained = job.SaveCurrent(session); long revision = session.Revision;
            Reject("transport-invalid-frame-retains", () => current.WithFrame(AtmosphereGpuFrame.FromModel(model, input.Scene.Camera.Eye) with { SunDirection = Vector3.Zero }));
            Check("transport-invalid-retains", revision == session.Revision && retained.SequenceEqual(job.SaveCurrent(session)), "Public invalid frame rejected before mutation.");
            var ordinary = session.Draw(input); Check("transport-ordinary-image-zero", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Normal GPU Compute and Color path has no image transfer.");
            job.SetParameters(session, session.Revision, current.PassId, current.Definition); session.Draw(input);
            var lit = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport");
            var shadowed = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, 0f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(shadowed, report); Check("transport-shadow-apply", shadowed.Applied, string.Join(";", shadowed.Diagnostics.Select(d => d.Code)));
            var dark = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport"); int reduced = 0, kept = 0;
            for (int i = 0; i < depth.Length; i += 4) if (depth[i] < 1f)
            { if (Enumerable.Range(0, 3).Any(k => dark[i + k] < lit[i + k] - 1e-7f)) reduced++; }
            else { if (Enumerable.Range(0, 4).All(k => dark[i + k] == lit[i + k])) kept++; }
            Check("transport-explicit-volume-shadow", reduced > 0 && kept > 0, "Explicit visibility removes direct geometry in-scattering while global isotropic and Sky remain: reduced=" + reduced + "; sky exact=" + kept);
            model = new(model.Parameters with { ObserverAltitudeMetres = 0f }, model.Settings);
            var groundObserver = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, 1f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(groundObserver, report);
            Check("transport-ground-observer-boundary", groundObserver.Applied && session.ReadPipelineTensor("user-color-gpu-atmosphere-transport").All(float.IsFinite),
                "Observer height zero uses the actual View eye for Sky. Geometry starting inside the opaque planet has identity atmosphere; no invalid below-ground LUT query. " + string.Join(";", groundObserver.Diagnostics.Select(d => d.Code)));
            // Equivalent physical camera positions must retain both Sky and the visible disk, even with a different author reference.
            var view = RenderViewInputs.Create(input.Scene.Camera);
            var solarUv = new Vector2((AtmosphereWidth / 2 + .5f) / AtmosphereWidth, 4.5f / AtmosphereHeight);
            var visibleSun = view.IncidentDirection(view.Sample(solarUv, 0f).WorldPosition);
            model = new(model.Parameters with { ObserverAltitudeMetres = 1_000f, SunDirection = visibleSun,
                GroundAlbedo = Vector3.Zero, MultipleScatteringScale = 0f, SolarAngularRadiusRadians = .03f }, model.Settings);
            referencePosition = input.Scene.Camera.Eye - new Vector3(0f, 800f, 0f);
            var displaced = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c, 1f), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(displaced, report);
            Check("transport-displaced-eye-apply", displaced.Applied, string.Join(";", displaced.Diagnostics.Select(d => d.Code)));
            var displacedHdr = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport");
            var moved = composition!; cooks = cooker.CookCount; created = session.Resources().Created;
            var recentered = moved.WithFrame(AtmosphereGpuFrame.FromModel(model, input.Scene.Camera.Eye) with { ObserverAltitudeMetres = 81_000f });
            job.SetParameters(session, session.Revision, moved.PassId, recentered); session.Draw(input);
            var recenteredHdr = session.ReadPipelineTensor("user-color-gpu-atmosphere-transport");
            float skyDifference = 0f, peakSolar = 0f; int skyPixels = 0;
            for (int i = 0; i < depth.Length; i += 4) if (depth[i] == 1f)
            {
                skyPixels++;
                for (int k = 0; k < 3; k++) { skyDifference = MathF.Max(skyDifference, MathF.Abs(displacedHdr[i + k] - recenteredHdr[i + k]));
                    peakSolar = MathF.Max(peakSolar, recenteredHdr[i + k]);
                    if (!float.IsFinite(displacedHdr[i + k]) || MathF.Abs(displacedHdr[i + k] - recenteredHdr[i + k]) > 1e-4f + 1e-5f * MathF.Abs(recenteredHdr[i + k]))
                        throw new InvalidOperationException("Camera-eye disk/Sky mismatch at " + (i + k)); }
            }
            Check("transport-camera-eye-disk-sky-consistency", skyPixels > 100 && peakSolar > 100f && cooker.CookCount == cooks && session.Resources().Created == created,
                "Reference observer 1km with camera 800 world units above (100m/unit) and recentered observer 81km describe the same physical eye. All background HDR including a visible solar disk agrees; max=" + skyDifference + "; disk peak=" + peakSolar + "; no Cook/native creation.");
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("transport-resources-returned", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0), "All tracked GPU owners returned.");
    }
}
