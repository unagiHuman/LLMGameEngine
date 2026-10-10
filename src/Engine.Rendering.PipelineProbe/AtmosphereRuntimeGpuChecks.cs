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
    private static readonly string[] AtmosphereRuntimeTensors = ["extracted", "user-color-runtime-environment", "user-color-runtime-air-transport"];

    private static int AtmosphereRuntimeGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            AtmosphereRuntimeGpu(new(options["--engine-root"], Path.Combine(output, "cook")), options["--shaders"], output, report);
            Check("runtime-atmosphere-gpu-scope", true,
                "96x64, two complete background-prepared generations through the same owner-thread public Job transaction; direct sun, explicit diffuse Cube consumption and GPU Sky/Aerial change together. No cloud, shadow, multiple-scattering quality or sustained frame-rate claim.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static RenderSceneFrame AtmosphereRuntimeScene(string hash, AtmospherePreparedBundle bundle)
    {
        var input = AtmosphereScene(hash).ToForwardFrameInput();
        var camera = input.Scene.Camera with { DirectionToLight = bundle.Model.Parameters.SunDirection,
            LightColor = bundle.Model.DirectSunIrradiance, LightIntensity = 1f, Ambient = 0f };
        var builder = new RenderSceneBuilder();
        foreach (var mesh in input.Scene.Meshes) builder.AddMesh(mesh);
        foreach (var material in input.Scene.Materials) builder.AddMaterial(material);
        foreach (var instance in input.Scene.Instances) builder.AddInstance(instance.SourceEntityId,
            input.Scene.Meshes[instance.MeshIndex].Id, input.Scene.Materials[instance.MaterialIndex].Id,
            instance.World, instance.ObjectId, instance.CastShadow);
        return builder.AddCamera("view", camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }

    private static RenderColor AtmosphereRuntimeCompose(RenderAuthoringComposer composer, AtmospherePreparedBundle bundle,
        Vector3 eye, bool invalid = false)
    {
        var source = composer.Forward("scene", "world", "view");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var g = shader.Graph;
        var direction = g.Scale(g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection),
            shader.Uniform("directionGain", invalid ? 0f : 1f).Expression);
        var irradiance = g.SampleCube(shader.Cube("runtimeDiffuse", bundle.Environment.DiffuseCube), direction, g.Constant(0f));
        var input = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var environment = composer.Color("runtime-environment", source.Color,
            shader.Build("runtimeEnvironment", g.Compose(g.Add(g.Rgb(input), g.Rgb(irradiance)), g.Constant(1f))));
        return AtmosphereGpuAuthoring.Build(composer, source, environment, bundle.Model, "runtime-air",
            new() { Steps = 8, MaxDistanceWorldUnits = 64f, ReferenceWorldPosition = eye,
                Lookup = new() { Width = 16, Height = 16, RaySteps = 16 } }, preparedTransport: bundle.Transport).Output;
    }

    private static AtmosphereUpdateGeneration AtmosphereRuntimeGpuReady(AtmosphereRuntimeController controller, long clock)
    {
        controller.Advance(clock);
        if (!controller.Completion.Wait(TimeSpan.FromSeconds(10))) throw new RenderContractException("VERIFY_ATMOSPHERE_RUNTIME_GPU_WORKER_TIMEOUT");
        controller.Advance(clock);
        return controller.ReadyGeneration ?? throw new RenderContractException("VERIFY_ATMOSPHERE_RUNTIME_GPU_READY");
    }

    private static void AtmosphereRuntimeGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var integration = new AtmosphereIntegrationSettings { ViewSamples = 16, SunSamples = 8 };
        var parameters = new AtmosphereParameters { ObserverAltitudeMetres = 1_000f, MetresPerWorldUnit = 100f,
            SunDirection = Vector3.Normalize(new Vector3(.2f, .65f, .73f)), SolarIrradiance = new Vector3(3f) };
        var options = new AtmosphereRuntimeOptions { SkyFaceSize = 4, DiffuseSize = 1, SpecularSize = 2, EnvironmentSamples = 8,
            MinimumIntervalTicks = 1, MaximumPreparedPayloadBytes = 64 * 1024 };
        using var controller = new AtmosphereRuntimeController(options);
        var job = new RenderAuthoringJob(cooker); using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        RenderSceneFrame? authoredScene = null;
        RenderSceneFrame SceneFactory(AtmospherePreparedBundle bundle) => authoredScene = AtmosphereRuntimeScene(report.BuildHash, bundle);
        RenderColor Compose(RenderAuthoringComposer composer, AtmospherePreparedBundle bundle, bool invalid)
            => AtmosphereRuntimeCompose(composer, bundle, authoredScene!.ToForwardFrameInput().Scene.Camera.Eye, invalid);
        RenderAuthoringApplyResult Apply(AtmosphereUpdateGeneration generation, bool invalid = false)
            => AtmosphereRuntimeAuthoring.TryApply(job, session, session.Revision, controller, generation, SceneFactory, "world",
                settings, effects, (composer, bundle) => Compose(composer, bundle, invalid), RenderTargetProfile.WindowsLight);
        try
        {
            controller.ObserveSource(new(1, parameters, integration)); var first = AtmosphereRuntimeGpuReady(controller, 0);
            Check("runtime-atmosphere-first-ready-private", controller.Accepted is null && first.Bundle.Transport is null
                && ReferenceEquals(first.Bundle.Model, first.Bundle.Sky.Model)
                && first.Bundle.Environment.SourceContentSha256 == first.Bundle.Sky.Radiance.ContentSha256,
                "Background preparation owns a complete single-scattering model/Sky/IBL generation; it does not publish before the GPU candidate succeeds.");
            var applied = Apply(first); AtmosphereTeardowns(applied, report);
            Check("runtime-atmosphere-first-public-apply", applied.Applied && ReferenceEquals(controller.Accepted, first.Bundle)
                && controller.Inspect().AcceptedRequests == 1, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var firstScene = authoredScene!; var firstFrame = applied.Application!.Frame!;
            var firstTensors = AtmosphereRuntimeTensors.ToDictionary(id => id, session.ReadPipelineTensor, StringComparer.Ordinal);
            var firstBytes = job.SaveCurrent(session); SaveCompositionCapture("runtime-first", firstFrame, report, output);
            File.WriteAllBytes(Path.Combine(output, "runtime-first.dpv"), firstBytes);
            var energy2 = parameters with { SolarIrradiance = parameters.SolarIrradiance * 2f };
            controller.ObserveSource(new(2, energy2, integration)); controller.Advance(1);
            Check("runtime-atmosphere-preparing-retains-complete-old", ReferenceEquals(controller.Accepted, first.Bundle)
                && controller.Accepted!.Model.Parameters.SolarIrradiance == parameters.SolarIrradiance
                && job.SaveCurrent(session).SequenceEqual(firstBytes),
                "The accepted direct sun, IBL and renderer remain the complete previous source while the replacement worker prepares.");
            var second = AtmosphereRuntimeGpuReady(controller, 1);
            Check("runtime-atmosphere-ready-retains-complete-old", ReferenceEquals(controller.Accepted, first.Bundle)
                && second.Bundle.Model.Parameters.SolarIrradiance == energy2.SolarIrradiance
                && second.Bundle.SourceHash != first.Bundle.SourceHash
                && second.Bundle.Environment.SourceContentSha256 == second.Bundle.Sky.Radiance.ContentSha256
                && second.Bundle.Environment.ContentSha256 != first.Bundle.Environment.ContentSha256,
                "Ready is private until application; the replacement's Sky and environment receipt identify its new source.");
            int cooks = cooker.CookCount; var replaced = Apply(second); AtmosphereTeardowns(replaced, report);
            Check("runtime-atmosphere-second-complete-ack", replaced.Applied && ReferenceEquals(controller.Accepted, second.Bundle)
                && controller.Inspect().AcceptedRequests == 2 && controller.ReadyGeneration is null,
                string.Join(";", replaced.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            Check("runtime-atmosphere-values-cubes-no-additional-cook", cooker.CookCount == cooks,
                "The same typed programs reuse Cook products when only solar/light Uniform values and owned IBL Cube bytes change; native candidate creation remains explicit.");
            Reject("runtime-atmosphere-old-generation-wrong-ack", () => controller.Acknowledge(first, applied: true));
            var secondScene = authoredScene!; var secondFrame = replaced.Application!.Frame!;
            var secondTensors = AtmosphereRuntimeTensors.ToDictionary(id => id, session.ReadPipelineTensor, StringComparer.Ordinal);
            AtmosphereRuntimeGpuOracles(firstTensors, secondTensors, firstScene, secondScene, first.Bundle, second.Bundle);
            SaveCompositionCapture("runtime-second", secondFrame, report, output);
            foreach (var tensor in secondTensors) File.WriteAllBytes(Path.Combine(output, tensor.Key + ".f32"), MemoryMarshal.AsBytes(tensor.Value.AsSpan()).ToArray());
            long created = session.Resources().Created; var ordinary = session.Draw(secondScene.ToForwardFrameInput());
            Check("runtime-atmosphere-ordinary-draw-image-zero", ordinary.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == created,
                "Ordinary accepted Draw executes the GPU lookup and transport with no image readback, CPU image transfer or native creation.");
            byte[] payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "runtime-second.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check("runtime-atmosphere-owned-second-ibl", payload.Length <= DevelopmentPipelinePackage.MaximumBytes
                && CubePayload.Encode(owned.ColorPipeline!.SampleCubeAsset("user-runtime-environment", "runtimeDiffuse"))
                    .SequenceEqual(CubePayload.Encode(second.Bundle.Environment.DiffuseCube)),
                "Owned current values and the exact second generation's linear HDR diffuse Cube are retained within the unchanged DPV limit: " + payload.Length + " bytes.");
            long revision = session.Revision;
            controller.ObserveSource(new(3, parameters with { SolarIrradiance = parameters.SolarIrradiance * 3f }, integration));
            var failed = AtmosphereRuntimeGpuReady(controller, 2); var rejected = Apply(failed, invalid: true); AtmosphereTeardowns(rejected, report);
            Check("runtime-atmosphere-failed-gpu-candidate-retains", !rejected.Applied
                && rejected.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                && ReferenceEquals(controller.Accepted, second.Bundle) && controller.Inspect().Stage == AtmosphereRuntimeStage.Failed
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(payload)
                && session.Capture(secondScene.ToForwardFrameInput()).ColorRgba.SequenceEqual(secondFrame.ColorRgba)
                && secondTensors.All(t => MemoryMarshal.AsBytes(session.ReadPipelineTensor(t.Key).AsSpan())
                    .SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                "A zero-direction Cube sample produces an actual invalid GPU candidate. The wrapper records failure and retains exact accepted bundle, renderer Revision, owned bytes, pixels and HDR tensors: "
                + (rejected.Diagnostics.FirstOrDefault()?.Code ?? "missing diagnostic"));

            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detachedPath = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string outputPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase) || !detachedPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_ATMOSPHERE_RUNTIME_COOK_PATH");
            cooks = cooker.CookCount; Directory.Move(cookPath, detachedPath);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(secondScene, "world");
                    Check("runtime-atmosphere-owned-compiler-free-cold", cooker.CookCount == cooks
                        && cold.ColorRgba.SequenceEqual(secondFrame.ColorRgba)
                        && secondTensors.All(t => MemoryMarshal.AsBytes(restored.ReadPipelineTensor(t.Key).AsSpan())
                            .SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                        "A fresh renderer reproduces the second complete generation's display pixels and all HDR tensors while the original Cook folder is absent.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detachedPath, cookPath); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("runtime-atmosphere-native-resources-returned", report.Teardowns.Count >= 4
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Replaced first generation, rejected candidate, owned cold renderer and final accepted owner release all tracked native resources and allocations.");
    }

    private static void AtmosphereRuntimeGpuOracles(IReadOnlyDictionary<string, float[]> first,
        IReadOnlyDictionary<string, float[]> second, RenderSceneFrame firstScene, RenderSceneFrame secondScene,
        AtmospherePreparedBundle firstBundle, AtmospherePreparedBundle secondBundle)
    {
        static bool Within(float actual, float expected) => float.IsFinite(actual) && Math.Abs(actual - expected) <= 2e-5f + 2e-5f * Math.Abs(expected);
        var a = first["user-color-runtime-air-transport"]; var b = second["user-color-runtime-air-transport"];
        bool linear = a.Length == AtmosphereWidth * AtmosphereHeight * 4 && a.Length == b.Length;
        double maximum = 0d; int positive = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (i % 4 == 3) { linear &= a[i] == b[i] && float.IsFinite(a[i]); continue; }
            maximum = Math.Max(maximum, Math.Abs(b[i] - 2f * a[i])); linear &= Within(b[i], 2f * a[i]); if (a[i] > .01f) positive++;
        }
        Check("runtime-atmosphere-complete-hdr-energy-linearity", linear && positive > 100,
            "Every GPU Sky/Aerial HDR RGB component scales by two from the complete accepted E1 to E2 source; alpha is unchanged. Maximum absolute difference="
            + maximum.ToString("R", CultureInfo.InvariantCulture) + "; declared tolerance=2e-5+2e-5*abs(reference). Tone-mapped RGBA is not an energy-linearity oracle.");
        bool environment = true; double environmentMaximum = 0d;
        foreach (var pair in new[] { (Tensors: first, Bundle: firstBundle), (Tensors: second, Bundle: secondBundle) })
        {
            Vector4 expected = pair.Bundle.Environment.DiffuseCube.Sample(Vector3.UnitY);
            float[] rgb = [expected.X, expected.Y, expected.Z]; var input = pair.Tensors["extracted"]; var output = pair.Tensors["user-color-runtime-environment"];
            for (int i = 0; i < input.Length; i++) if (i % 4 < 3)
            {
                float actual = output[i] - input[i], reference = rgb[i % 4];
                environmentMaximum = Math.Max(environmentMaximum, Math.Abs(actual - reference)); environment &= Within(actual, reference);
            }
        }
        Check("runtime-atmosphere-real-ibl-cube-consumption", environment && firstBundle.Environment.DiffuseCube.Sample(Vector3.UnitY).X > 0f,
            "The general Color pass adds the owned bundle's CPU-referenced diffuse Cube radiance at +Y to every HDR input pixel; it is an explicit fixture contribution rather than a full material BRDF. Maximum difference="
            + environmentMaximum.ToString("R", CultureInfo.InvariantCulture) + "; tolerance=2e-5+2e-5*abs(reference).");
        var camera1 = firstScene.ToForwardFrameInput().Scene.Camera; var camera2 = secondScene.ToForwardFrameInput().Scene.Camera;
        bool direct = camera1.LightColor == firstBundle.Model.DirectSunIrradiance && camera2.LightColor == secondBundle.Model.DirectSunIrradiance
            && camera1.DirectionToLight == firstBundle.Model.Parameters.SunDirection && camera2.DirectionToLight == secondBundle.Model.Parameters.SunDirection;
        int lit = 0;
        foreach (var centre in new[] { new Vector3(-.6f, 0f, 0f), new Vector3(.55f, 0f, -.5f) })
        {
            var uv = RenderViewInputs.Create(camera1).Project(centre).Uv;
            int x = Math.Clamp((int)(uv.X * AtmosphereWidth), 0, AtmosphereWidth - 1), y = Math.Clamp((int)(uv.Y * AtmosphereHeight), 0, AtmosphereHeight - 1);
            int index = (y * AtmosphereWidth + x) * 4;
            for (int channel = 0; channel < 3; channel++)
            {
                float source = first["extracted"][index + channel]; direct &= Within(second["extracted"][index + channel], source * 2f);
                if (source > .001f) lit++;
            }
        }
        Check("runtime-atmosphere-real-direct-sun-consumption", direct && lit >= 4,
            "The two independent foreground quad centres respond to doubled model direct-sun irradiance in the actual Forward HDR producer, with Ambient zero and LightIntensity one; the scene uses the same bundle's sun direction and attenuated RGB.");
    }
}
