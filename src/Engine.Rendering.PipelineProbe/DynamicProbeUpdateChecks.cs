using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int DynamicProbeWidth = 48, DynamicProbeHeight = 32;
    private const long DynamicProbeStagingBytes = 2 * 1024 * 1024;
    private static readonly string[] DynamicProbeRoles = ["room", "emitter", "door"];

    private static int DynamicProbeUpdateRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { if (gpu) return 2; gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.TryGetValue("--output", out var destination) || gpu && (!options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders"))) return 2;
        string output = Path.GetFullPath(destination); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var summary = new DynamicProbeSummary { Runtime = report.Runtime };
        try
        {
            DynamicProbeUpdateCpu();
            if (gpu)
            {
                using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                DynamicProbeUpdateGpu(new(cooker), cooker, options["--shaders"], output, report, summary); report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        summary.Status = report.Status; summary.Failure = report.Failure; report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, DynamicProbeJson.Default.DynamicProbeSummary) + "\n");
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }

    private static void DynamicProbeUpdateCpu()
    {
        DynamicProbeEnvironmentCpu();
        var recipe = DynamicProbeOptions(); var estimate = StaticProbePairBakePlanning.Estimate(recipe);
        estimate.RequireWithin(SceneTuningExactBudget(estimate));
        Check("dynamic-probe-pair-budget-six-shared-faces", estimate.TotalCaptureFaces == 6 && estimate.TotalCapturePixels == 1536
            && estimate.Probe.CaptureRadianceTensorBytes == 24576 && estimate.Visibility.DepthReadbackBytes == 6144,
            "A 16px frozen-source generation supplies one shared six-face radiance/depth Capture; these logical payload limits do not promise frame duration.");
        var baseline = DynamicProbeCaptureScene(Hash("dynamic-probe-cpu-source"u8), 1, Vector3.Zero, false).ToForwardFrameInput();
        var light = DynamicProbeCaptureScene(Hash("dynamic-probe-cpu-source"u8), 2, Vector3.Zero, false).ToForwardFrameInput();
        var emission = DynamicProbeCaptureScene(Hash("dynamic-probe-cpu-source"u8), 2, new(4, .2f, .05f), false).ToForwardFrameInput();
        var door = DynamicProbeCaptureScene(Hash("dynamic-probe-cpu-source"u8), 2, new(4, .2f, .05f), true).ToForwardFrameInput();
        var oldRoom = baseline.Scene.Materials.Single(m => m.Id == "room").ProgramBinding!; var newRoom = light.Scene.Materials.Single(m => m.Id == "room").ProgramBinding!;
        var oldEmitter = light.Scene.Materials.Single(m => m.Id == "emitter").ProgramBinding!; var newEmitter = emission.Scene.Materials.Single(m => m.Id == "emitter").ProgramBinding!;
        Check("dynamic-probe-source-light-values-only", oldRoom.ProgramId == newRoom.ProgramId && oldRoom.ContentSha256 != newRoom.ContentSha256
            && DynamicProbeSourceMaterial("room", 1, Vector3.Zero).Program.IrSha256 == DynamicProbeSourceMaterial("room", 2, Vector3.Zero).Program.IrSha256,
            "Public typed Directional intensity changes the actual accepted binding rather than replacing the Material IR.");
        Check("dynamic-probe-source-emission-values-only", oldEmitter.ProgramId == newEmitter.ProgramId && oldEmitter.ContentSha256 != newEmitter.ContentSha256
            && DynamicProbeSourceMaterial("emitter", 2, Vector3.Zero).Program.IrSha256 == DynamicProbeSourceMaterial("emitter", 2, new(4, .2f, .05f)).Program.IrSha256,
            "Public emission Uniform changes only its value; no existing GI is in this capture source.");
        Check("dynamic-probe-source-door-pose-only", door.Scene.Materials.Select(m => m.ProgramBinding!.ContentSha256).SequenceEqual(emission.Scene.Materials.Select(m => m.ProgramBinding!.ContentSha256))
            && door.Scene.Instances.Single(i => i.ObjectId == 8).World != emission.Scene.Instances.Single(i => i.ObjectId == 8).World,
            "The same opaque door ObjectId and Mesh move across the emitter without changing the direct/emission lighting definitions.");
    }

    private static void DynamicProbeEnvironmentCpu()
    {
        var faces = Enumerable.Range(0, 6).Select(face => Enumerable.Range(0, 16).SelectMany(pixel =>
            new[] { face == 0 && pixel == 0 ? -0f : (face + pixel % 4 + 1) * .125f, (pixel / 4 + 1) * .25f, (face + 1) * .1f, 1f }).ToArray()).ToArray();
        var cube = new TextureCubeAsset(4, faces);
        foreach (int size in new[] { 4, 8 })
        {
            var expected = EnvironmentLighting.Bake(cube, 2, size, 8); using var sliced = new EnvironmentLightingBakeSession(cube, 2, size, 8);
            var zero = sliced.Advance(0); Check("dynamic-probe-environment-zero-" + size, zero.ProcessedTexels == 0 && zero.CompletedTexels == 0 && !zero.Completed,
                "A zero texel budget performs no integration and exposes no partial Cube.");
            VisibilityReject("dynamic-environment-negative-" + size, () => sliced.Advance(-1), "ENVIRONMENT_BAKE_ADVANCE_BUDGET");
            VisibilityReject("dynamic-environment-partial-" + size, () => sliced.Complete(), "ENVIRONMENT_BAKE_INCOMPLETE");
            var first = sliced.Advance(5); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            try { sliced.Advance(7, cancellation.Token); throw new RenderContractException("VERIFY_DYNAMIC_ENVIRONMENT_CANCEL_MISSING"); }
            catch (OperationCanceledException)
            { Check("dynamic-probe-environment-cancel-" + size, sliced.CompletedTexels == first.CompletedTexels, "Pre-cancel retains the already private completed texels for explicit retry."); }
            while (!sliced.Completed)
            {
                var step = sliced.Advance(7); Check("dynamic-probe-environment-hard-slice-" + size + "-" + step.CompletedTexels, step.ProcessedTexels is > 0 and <= 7,
                    "The sliced output integration never exceeds the caller's texel count.");
            }
            var actual = sliced.Complete(); Check("dynamic-probe-environment-full-bits-" + size,
                CubePayload.Encode(actual.DiffuseCube).AsSpan().SequenceEqual(CubePayload.Encode(expected.DiffuseCube))
                && CubePayload.Encode(actual.SpecularCube).AsSpan().SequenceEqual(CubePayload.Encode(expected.SpecularCube))
                && actual.ContentSha256 == expected.ContentSha256 && ReferenceEquals(actual, sliced.Complete()),
                "A fixed independent ramp source reproduces all old diffuse/specular float bits and receipts, including same-extent mip-zero signed-zero copying.");
        }
        var constant = new TextureCubeAsset(2, Enumerable.Range(0, 6).Select(_ => Enumerable.Range(0, 4).SelectMany(_ => new[] { .75f, .5f, .25f, 1f }).ToArray()).ToArray());
        using var flat = new EnvironmentLightingBakeSession(constant, 2, 2, 8); flat.Advance(int.MaxValue); var flatResult = flat.Complete();
        Check("dynamic-probe-environment-constant-energy", Enumerable.Range(0, 6).All(face => flatResult.DiffuseCube.CopyFace(face)
            .Chunk(4).All(v => Math.Abs(v[0] - .75f) < 1e-6 && Math.Abs(v[1] - .5f) < 1e-6 && Math.Abs(v[2] - .25f) < 1e-6)),
            "Independent constant-radiance expectation retains irradiance/pi energy; the oracle does not use the synchronous implementation.");
        flat.Dispose(); try { flat.Advance(0); throw new RenderContractException("VERIFY_DYNAMIC_ENVIRONMENT_DISPOSE_MISSING"); }
        catch (ObjectDisposedException) { Check("dynamic-probe-environment-disposed", true, "Disposed partial creation owns no accessible integration state."); }
    }

    private static StaticSpecularProbeCaptureOptions DynamicProbeOptions()
        => new("dynamicRoom", new(0, 0, 1.25f), 8, 16, StaticDiffuseProbeSource.DirectAndEmissionOnly)
        { DiffuseSize = 3, SpecularSize = 8, Samples = 16, NearPlane = .05f, FarPlane = 12 };

    private static RenderShaderDefinition DynamicProbeSourceMaterial(string role, float light, Vector3 emission)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph; var surface = b.MaterialSurface();
        b.SetLighting(new([RenderLight.Directional("sun", new(.25f, .35f, 1), Vector3.One, light)]));
        surface = surface with { Emission = b.Uniform("sourceEmission", role == "emitter" ? emission : Vector3.Zero, ShaderSemantic.LinearColor).Expression,
            LightingRadiance = MaterialLighting.Direct(g, surface) };
        return b.BuildSurface("dynamicSource" + role, surface);
    }

    private static ForwardCamera DynamicProbeCamera()
    {
        var projection = Matrix4x4.CreateOrthographic(4, 4, .05f, 16); projection.M22 = -projection.M22;
        return ForwardCamera.Patch with { Eye = new(0, 0, 7), ViewDirection = Vector3.UnitZ,
            ViewProjection = Matrix4x4.CreateLookAt(new(0, 0, 7), Vector3.Zero, Vector3.UnitY) * projection,
            Ambient = 0, Exposure = 1, LightIntensity = 0 };
    }

    private static RenderSceneFrame DynamicProbeCaptureScene(string hash, float light, Vector3 emission, bool doorClosed)
    {
        var input = Input(hash); var b = new RenderSceneBuilder(); b.AddMesh(ForwardGeometry.Quad("floor", 0)).AddMesh(ForwardGeometry.Cube("box"));
        foreach (string role in DynamicProbeRoles) b.AddMaterial(input.Scene.Materials[0] with
        {
            Id = role, BaseColorLinear = new(role == "door" ? new Vector3(.025f) : new Vector3(.65f), 1), Metallic = 0, Roughness = .9f,
            ProgramBinding = DynamicProbeSourceMaterial(role, light, emission).MaterialBinding(role)
        });
        b.AddInstance("01-floor", "floor", "room", Matrix4x4.CreateScale(4, 4, 1), 1, false);
        void Box(string id, string role, Vector3 half, Vector3 position, uint objectId)
            => b.AddInstance(id, "box", role, Matrix4x4.CreateScale(half) * Matrix4x4.CreateTranslation(position), objectId, false);
        Box("02-west", "room", new(.05f, 2.05f, 1.5f), new(-2.05f, 0, 1.5f), 2);
        Box("03-east", "room", new(.05f, 2.05f, 1.5f), new(2.05f, 0, 1.5f), 3);
        Box("04-north", "room", new(2, .05f, 1.5f), new(0, 2.05f, 1.5f), 4);
        Box("05-south", "room", new(2, .05f, 1.5f), new(0, -2.05f, 1.5f), 5);
        Box("06-ceiling", "room", new(2, 2, .05f), new(0, 0, 3.05f), 6);
        Box("07-emissive-panel", "emitter", new(.04f, .65f, .8f), new(1.82f, 0, 1.5f), 7);
        Box("08-moving-door", "door", new(.05f, .8f, 1.3f), new(.85f, doorClosed ? 0 : -1.55f, 1.3f), 8);
        return b.AddCamera("view", DynamicProbeCamera()).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }

    private static RenderSceneFrame DynamicProbeDisplayScene(string hash)
    {
        var input = Input(hash); var b = new RenderSceneBuilder();
        b.AddMesh(ForwardGeometry.Quad("floor", 0)); b.AddMaterial(input.Scene.Materials[0] with
        { Id = "receiver", BaseColorLinear = new(.65f, .65f, .65f, 1), Metallic = 0, Roughness = .9f, ProgramBinding = null });
        b.AddInstance("01-floor", "floor", "receiver", Matrix4x4.CreateScale(4, 4, 1), 1, false);
        return b.AddCamera("view", DynamicProbeCamera()).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }

    private sealed record DynamicProbeLighting(RenderGBufferLightingDefinition Definition, RenderShaderParameter<ShaderFloat> Gain);
    private sealed class DynamicProbeRecipe
    {
        public DynamicProbeLighting Main = null!, Output = null!;
        public RenderDeferredOutputs Deferred = null!;
    }
    private static DynamicProbeLighting DynamicProbeLightingDefinition(StaticProbeAsset probe, StaticProbeVisibilityAsset visibility, string id)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var g = b.Graph;
        var factor = StaticProbeVisibility.Bind(b, visibility, probe.DiffuseProbe, "visibility");
        var diffuse = MaterialDiffuseProbe.Radiance(b, b.Surface, [probe.DiffuseProbe], coverage: c => factor.Factor(c));
        var gain = b.Uniform("acceptedGain", 1f);
        return new(b.BuildRadiance(id, g.Scale(diffuse, gain.Expression), addEmission: false), gain);
    }
    private static RenderColor DynamicProbeCompose(RenderAuthoringComposer c, StaticProbeAsset probe, StaticProbeVisibilityAsset visibility, DynamicProbeRecipe recipe)
    {
        recipe.Main = DynamicProbeLightingDefinition(probe, visibility, "dynamicMain"); recipe.Output = DynamicProbeLightingDefinition(probe, visibility, "dynamicOutput");
        recipe.Deferred = c.Deferred("geometry", "world", "view", recipe.Main.Definition, 64L * 1024 * 1024,
            outputs: new Dictionary<string, RenderGBufferLightingDefinition>(StringComparer.Ordinal) { ["indirect"] = recipe.Output.Definition });
        // Stored history makes old-warm preservation observable without changing the indirect-only signal.
        var history = c.Resources.History("gi-completed"); c.Resources.StoreHistory(history, recipe.Deferred.Color);
        return recipe.Deferred.Color;
    }

    private static DevelopmentPipelinePackage DynamicProbeCapturePackage(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        RenderSceneFrame scene, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(16, 16, 16, 16); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo; var result = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
            { foreach (string role in DynamicProbeRoles) c.Material(role, DynamicProbeSourceMaterial(role, 1, Vector3.Zero)); return c.Forward("scene", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
            Check("dynamic-probe-source-public-forward", result.Applied, result.Diagnostics.FirstOrDefault()?.Code ?? "Public typed Material lighting and emission capture, without Cubes/History/GI feedback.");
            if (result.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
            var saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "capture-source.dpv"), saved); return DevelopmentPipelinePackage.Load(saved);
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static StaticProbePipelineAsset DynamicProbeArchive(byte[] pipeline, StaticProbeAsset probe, StaticProbeVisibilityAsset visibility)
    {
        var package = DevelopmentPipelinePackage.Load(pipeline); var deferred = package.Deferred!; var bindings = new List<StaticProbePipelineBinding>();
        void Bind(StaticProbePipelineBindingTarget target, string id, RenderGBufferLightingBinding binding)
        {
            foreach (var cube in binding.Cubes)
            {
                var component = cube.Value.ContentSha256 == probe.DiffuseProbe.DiffuseCube.ContentSha256 ? StaticProbePipelineComponent.Diffuse : StaticProbePipelineComponent.Visibility;
                Check("dynamic-probe-explicit-cube-" + id + "-" + cube.Key, component == StaticProbePipelineComponent.Diffuse || cube.Value.ContentSha256 == visibility.DistanceCube.ContentSha256,
                    "Every sampled Cube is explicitly associated with this generation; there is no implicit target selection.");
                bindings.Add(new(target, id, cube.Key, probe.DiffuseProbe.Id, component));
            }
        }
        Bind(StaticProbePipelineBindingTarget.DeferredLighting, deferred.Id, deferred.Binding);
        foreach (var output in deferred.Outputs) Bind(StaticProbePipelineBindingTarget.DeferredLightingOutput, output.Key, output.Value.Binding);
        return StaticProbePipelineAsset.Create(pipeline, [probe], [visibility], bindings);
    }

    private static void DynamicProbeUpdateGpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report, DynamicProbeSummary summary)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var initialSource = DynamicProbeCaptureScene(report.BuildHash, 1, Vector3.Zero, false);
        var capture = DynamicProbeCapturePackage(job, paths, effects, initialSource, output, report); var options = DynamicProbeOptions();
        var budget = SceneTuningExactBudget(StaticProbePairBakePlanning.Estimate(options));
        DynamicProbePreflightAndCancellation(capture, initialSource.ToForwardFrameInput(), options, budget, report);
        var synchronous = StaticProbePairBakePlanning.Bake(capture, initialSource.ToForwardFrameInput(), options, budget); report.Teardowns.Add(synchronous.CaptureTeardown);
        var settings = new RenderPipelineSettings(DynamicProbeWidth, DynamicProbeHeight, DynamicProbeWidth, DynamicProbeHeight); var display = DynamicProbeDisplayScene(report.BuildHash);
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            var recipe = new DynamicProbeRecipe(); var initial = job.TryApply(session, session.Revision, display, "world", settings, effects,
                c => DynamicProbeCompose(c, synchronous.Probe, synchronous.Visibility, recipe), RenderTargetProfile.WindowsDeferred);
            Check("dynamic-probe-indirect-only-display", initial.Applied && display.ToForwardFrameInput().Scene.Camera.LightIntensity == 0,
                initial.Diagnostics.FirstOrDefault()?.Code ?? "The public Deferred main and additional output contain only Probe diffuse and its visibility, with no direct or emission contribution.");
            if (initial.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
            var archive = DynamicProbeArchive(job.SaveCurrent(session), synchronous.Probe, synchronous.Visibility);
            var oldPixels = session.Capture(display.ToForwardFrameInput()).ColorRgba; _ = session.Capture(display.ToForwardFrameInput());
            using (var sliced = new DynamicProbeUpdateJob(capture, initialSource.ToForwardFrameInput(), options, budget, DynamicProbeStagingBytes))
            {
                using var queue = new DynamicProbeUpdateQueue(1, DynamicProbeStagingBytes); long ticket = queue.Schedule(sliced, 0, 0);
                var completed = DynamicProbeDrain(sliced, session, display, oldPixels, "baseline", summary, queue, ticket);
                Check("dynamic-probe-queue-completed-owner", queue.Inspect().Length == 0 && sliced.Stage == DynamicProbeUpdateStage.Disposed,
                    "TakeCompleted transfers only the full immutable generation and releases queue staging ownership.");
                report.Teardowns.Add(completed.CaptureTeardown);
                Check("dynamic-probe-sliced-synchronous-full-bytes", completed.Probe.Save().AsSpan().SequenceEqual(synchronous.Probe.Save())
                    && completed.Visibility.Save().AsSpan().SequenceEqual(synchronous.Visibility.Save()),
                    "Incremental capture/convolution/depth conversion retains every SPB/SPV byte and creation receipt of the independent synchronous path.");
                DynamicProbePublicationFailures(job, session, archive, completed, capture, initialSource, display, oldPixels, report);
            }
            // These accepted values intentionally differ from the original archived defaults.
            var main = recipe.Main.Definition.WithParameter(recipe.Main.Gain, .8f); var extra = recipe.Output.Definition.WithParameter(recipe.Output.Gain, .8f);
            job.SetDeferredLightingBatch(session, session.Revision, main, new Dictionary<string, RenderGBufferLightingDefinition> { ["indirect"] = extra });
            var accepted = session.Capture(display.ToForwardFrameInput()); oldPixels = accepted.ColorRgba;
            var sources = new[] { DynamicProbeCaptureScene(report.BuildHash, 2, Vector3.Zero, false),
                DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), false), DynamicProbeCaptureScene(report.BuildHash, 2, new(4, .2f, .05f), true) };
            string[] names = ["light", "emission", "door"]; long cooks = cooker.CookCount; string previousSource = synchronous.Probe.DiffuseProbe.Provenance.SourceInputSha256;
            var previousDiffuse = session.ReadPipelineTensor("extracted"); var previousDepth = synchronous.Visibility.DistanceCube.ContentSha256;
            for (int i = 0; i < sources.Length; i++)
            {
                Check("dynamic-probe-source-stale-" + names[i], StaticProbePairBakePlanning.AssessUpdate(archive.Probes.Single(), archive.Visibilities.Single(), capture,
                    sources[i].ToForwardFrameInput()) == StaticProbeUpdateState.RebakeRequired, "Actual typed light/emission or opaque door edits invalidate the previous source receipt.");
                using var update = new DynamicProbeUpdateJob(capture, sources[i].ToForwardFrameInput(), options, budget, DynamicProbeStagingBytes);
                var completed = DynamicProbeDrain(update, session, display, oldPixels, names[i], summary); report.Teardowns.Add(completed.CaptureTeardown);
                Check("dynamic-probe-new-source-receipt-" + names[i], completed.SourceInputSha256 != previousSource, "Each frozen source generation carries a distinct full geometry/material/light provenance.");
                var before = Stopwatch.GetTimestamp(); var application = job.TryApplyProbeUpdate(session, session.Revision, archive, completed, capture, sources[i].ToForwardFrameInput(), display);
                double milliseconds = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
                Check("dynamic-probe-atomic-publish-" + names[i], application.Applied && application.Asset is not null, application.Code ?? "One complete pair candidate replaces all explicit paths together.");
                DynamicProbeApplyTeardowns(application.Application, report); archive = application.Asset!;
                var frame = session.Capture(display.ToForwardFrameInput()); var diffuse = session.ReadPipelineTensor("extracted");
                var extraValues = session.ReadPipelineTensor(archive.Package.Deferred!.Outputs["indirect"].ResourceId);
                Check("dynamic-probe-main-output-same-generation-" + names[i], diffuse.SequenceEqual(extraValues)
                    && archive.Inspect().Bindings.Where(b => b.Binding.Component == StaticProbePipelineComponent.Diffuse).All(b => b.CubeSha256 == completed.Probe.DiffuseProbe.DiffuseCube.ContentSha256)
                    && archive.Inspect().Bindings.Where(b => b.Binding.Component == StaticProbePipelineComponent.Visibility).All(b => b.CubeSha256 == completed.Visibility.DistanceCube.ContentSha256),
                    "Both actual HDR outputs and every explicit Diffuse/Visibility path use the same newly accepted generation.");
                var mainBinding = archive.Package.Deferred!.Binding; var extraBinding = archive.Package.Deferred.Outputs["indirect"].Binding;
                Check("dynamic-probe-latest-values-preserved-" + names[i], mainBinding.Uniforms["acceptedGain"][0] == .8f && extraBinding.Uniforms["acceptedGain"][0] == .8f,
                    "Current accepted numeric values survive the generation swap even when the supplied original archive has older defaults.");
                int changed = Enumerable.Range(0, DynamicProbeWidth * DynamicProbeHeight).Count(p => Enumerable.Range(0, 3).Any(c => Math.Abs(diffuse[p * 4 + c] - previousDiffuse[p * 4 + c]) > 1e-5f));
                Check("dynamic-probe-indirect-radiance-reacts-" + names[i], changed > 0, "The independent indirect-only receiver changes after explicit publication, while earlier staging draws retained the old output.");
                var energy = new double[3]; var previousEnergy = new double[3];
                for (int pixel = 0; pixel < DynamicProbeWidth * DynamicProbeHeight; pixel++) for (int channel = 0; channel < 3; channel++)
                { energy[channel] += diffuse[pixel * 4 + channel]; previousEnergy[channel] += previousDiffuse[pixel * 4 + channel]; }
                if (i == 0) Check("dynamic-probe-direct-source-linear-response", previousEnergy.Sum() > 0 && Math.Abs(energy.Sum() / previousEnergy.Sum() - 2) < .001,
                    "With fixed geometry and zero emission, doubling only the direct source Light doubles integrated indirect-only receiver energy.");
                if (i == 1) Check("dynamic-probe-emissive-colour-response", energy[0] - previousEnergy[0] > 0 && energy[0] - previousEnergy[0] > 10 * Math.Max(0, energy[1] - previousEnergy[1]),
                    "The independently specified warm emission pulse adds predominantly red indirect energy, with unchanged direct lighting and geometry.");
                Check("dynamic-probe-depth-generation-" + names[i], i < 2 ? completed.Visibility.DistanceCube.ContentSha256 == previousDepth
                    : completed.Visibility.DistanceCube.ContentSha256 != previousDepth, "Lighting-only edits retain captured geometry depth; actual door motion changes the depth payload.");
                Check("dynamic-probe-no-shader-cook-" + names[i], cooker.CookCount == cooks, "Generation replacement reuses owned Shader products; no shader compiler is invoked.");
                File.WriteAllBytes(Path.Combine(output, names[i] + ".tpb"), archive.Save()); File.WriteAllBytes(Path.Combine(output, names[i] + ".rgba"), frame.ColorRgba);
                summary.Generations.Add(new(names[i], completed.SourceInputSha256, completed.Probe.ContentSha256, completed.Visibility.ContentSha256, changed, milliseconds, archive.Save().Length,
                    energy, previousEnergy));
                previousSource = completed.SourceInputSha256; previousDepth = completed.Visibility.DistanceCube.ContentSha256; previousDiffuse = diffuse; oldPixels = frame.ColorRgba;
            }
            var saved = archive.Save(); var coldAsset = StaticProbePipelineAsset.Load(saved); using var cold = coldAsset.Package.CreateRenderer();
            try
            {
                Check("dynamic-probe-owned-cold-start", cold.InspectColorHistory().All(h => !h.Valid && h.Frames == 0), "Complete saved generations restore without warm render state or compiler access.");
                var frame = cold.CaptureComposition(display, "world"); Check("dynamic-probe-owned-cold-full-rgba", frame.ColorRgba.AsSpan().SequenceEqual(oldPixels), "Cold owned reconstruction reproduces all final output bytes.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
            File.WriteAllBytes(Path.Combine(output, "final.tpb"), saved); summary.SavedBytes = saved.Length;
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check("dynamic-probe-native-owners-recovered", report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0), "All unique Capture, candidate, retired display and cold owners were normally recovered.");
    }

    private static DynamicProbeUpdateResult DynamicProbeDrain(DynamicProbeUpdateJob update, PipelineDevelopmentSession session, RenderSceneFrame display,
        byte[] oldPixels, string name, DynamicProbeSummary summary, DynamicProbeUpdateQueue? queue = null, long ticket = 0)
    {
        var budget = new DynamicProbeFrameBudget(1, 41, 128, 2) { MaximumSetupOperations = 1, MaximumFinalizationOperations = 1 };
        string previousStage = ""; int passes = 0;
        while (!update.Completed)
        {
            if (++passes > 512) throw new RenderContractException("VERIFY_DYNAMIC_PROBE_TERMINATION");
            var observation = queue is null ? update.Advance(budget) : queue.Advance(passes, budget).Update ?? throw new RenderContractException("VERIFY_DYNAMIC_PROBE_QUEUE_PROGRESS");
            Check("dynamic-probe-slice-counts-" + name + "-" + passes, observation.CaptureFaces <= 1 && observation.ConvolutionTexels <= 41
                && observation.VisibilityTexels <= 128 && observation.SetupOperations <= 1 && observation.FinalizationOperations <= 1,
                "Every Advance honors its explicit hard work-count limits; elapsed time is separately observed.");
            summary.Steps.Add(new(name, observation.Stage.ToString(), observation.CaptureFaces, observation.ConvolutionTexels, observation.VisibilityTexels,
                observation.SetupOperations, observation.FinalizationOperations, observation.ElapsedMilliseconds, observation.SoftBudgetOverrun));
            if (observation.Stage.ToString() != previousStage || observation.CaptureFaces > 0)
            {
                var normal = session.Draw(display.ToForwardFrameInput()); Check("dynamic-probe-normal-draw-no-transfer-" + name + "-" + passes,
                    normal.ColorRgba.Length == 0 && !normal.Graph.Passes.Any(p => p.Id == "readback-pass"), "A normal old-generation draw between update slices transfers no displayed image.");
                var frame = session.Capture(display.ToForwardFrameInput()); Check("dynamic-probe-old-display-during-" + name + "-" + passes,
                    frame.ColorRgba.AsSpan().SequenceEqual(oldPixels), "An explicit diagnostic Capture confirms the old output after the normal Draw; partial faces and intermediate Cubes are never published.");
                previousStage = observation.Stage.ToString();
            }
        }
        Check("dynamic-probe-six-faces-" + name, summary.Steps.Where(s => s.Generation == name).Sum(s => s.CaptureFaces) == 6, "Each complete generation captures exactly six frozen-source faces.");
        return queue is null ? update.Complete() : queue.TakeCompleted(ticket);
    }

    private static void DynamicProbePreflightAndCancellation(DevelopmentPipelinePackage capture, ForwardFrameInput source, StaticSpecularProbeCaptureOptions options,
        StaticProbePairBakeBudget budget, PipelineReport report)
    {
        VisibilityReject("dynamic-total-budget", () => new DynamicProbeUpdateJob(capture, source, options,
            budget with { MaximumCombinedSavedBytes = budget.MaximumCombinedSavedBytes - 1 }, DynamicProbeStagingBytes), "PROBE_PAIR_BUDGET_ASSET");
        VisibilityReject("dynamic-staging-budget", () => new DynamicProbeUpdateJob(capture, source, options, budget, 0), "DYNAMIC_PROBE_STAGING_BUDGET");
        using (var noWork = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes))
        {
            var zero = noWork.Advance(new(0, 0, 0, 1) { MaximumSetupOperations = 0, MaximumFinalizationOperations = 0 });
            Check("dynamic-probe-no-work-no-device", zero.Stage == DynamicProbeUpdateStage.Setup && zero.CaptureResources is null && zero.SetupOperations == 0
                && zero.CompletedCaptureFaces == 0 && zero.CompletedConvolutionTexels == 0 && zero.CompletedVisibilityTexels == 0,
                "All-zero hard budgets leave the generation private and construct no native owner.");
            VisibilityReject("dynamic-partial-owner", () => noWork.Complete(), "DYNAMIC_PROBE_INCOMPLETE");
            VisibilityReject("dynamic-invalid-frame-budget", () => noWork.Advance(new(1, 1, 1, double.NaN)), "DYNAMIC_PROBE_FRAME_BUDGET");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            try { noWork.Advance(new(1, 1, 1, 1), cancellation.Token); throw new RenderContractException("VERIFY_DYNAMIC_PROBE_CANCEL_MISSING"); }
            catch (OperationCanceledException)
            { Check("dynamic-probe-cancel-before-setup", noWork.Stage == DynamicProbeUpdateStage.Canceled && noWork.Inspect().CaptureResources is null, "Pre-cancel occurs before renderer creation."); }
        }
        foreach (bool cancel in new[] { false, true })
        {
            var partial = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes);
            try
            {
                partial.Advance(new(1, 1, 1, 1000)); var face = partial.Advance(new(1, 1, 1, 1000));
                Check("dynamic-probe-private-single-face-" + cancel, face.CompletedCaptureFaces == 1 && !partial.Completed && face.CaptureResources?.Live > 0,
                    "A real single Capture face remains private while the dedicated native owner is live.");
                VisibilityReject("dynamic-private-single-face-" + cancel, () => partial.Complete(), "DYNAMIC_PROBE_INCOMPLETE");
                if (cancel)
                {
                    using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
                    try { partial.Advance(new(1, 1, 1, 1000), cancellation.Token); throw new RenderContractException("VERIFY_DYNAMIC_PROBE_CANCEL_MISSING"); }
                    catch (OperationCanceledException)
                    { Check("dynamic-probe-cancel-partial-stage", partial.Stage == DynamicProbeUpdateStage.Canceled, "Cancellation discards partial generation and recovers its native owner."); }
                }
            }
            finally
            {
                partial.Dispose(); if (partial.Inspect().CaptureResources is { } disposedResources) report.Teardowns.Add(disposedResources);
            }
            Check("dynamic-probe-partial-owner-recovered-" + cancel, partial.Inspect().CaptureResources is { Live: 0, AllocationBytes: 0 } recovered
                && recovered.Created == recovered.Destroyed, "Cancel and Dispose recover the partially captured native owner without publishing any Cube.");
        }
        DynamicProbeQueueChecks(capture, source, options, budget, report);
    }

    private static void DynamicProbeQueueChecks(DevelopmentPipelinePackage capture, ForwardFrameInput source, StaticSpecularProbeCaptureOptions options,
        StaticProbePairBakeBudget budget, PipelineReport report)
    {
        var zero = new DynamicProbeFrameBudget(0, 0, 0, 1) { MaximumSetupOperations = 0, MaximumFinalizationOperations = 0 };
        using (var queue = new DynamicProbeUpdateQueue(2, DynamicProbeStagingBytes))
        {
            using var low = new DynamicProbeUpdateJob(capture, source, options with { Id = "queuedLow" }, budget, DynamicProbeStagingBytes);
            using var high = new DynamicProbeUpdateJob(capture, source, options with { Id = "queuedHigh" }, budget, DynamicProbeStagingBytes);
            long lowTicket = queue.Schedule(low, 1, 5), highTicket = queue.Schedule(high, 10, 10);
            using (var anotherQueue = new DynamicProbeUpdateQueue(1, DynamicProbeStagingBytes))
                VisibilityReject("dynamic-queue-cross-owner", () => anotherQueue.Schedule(low, 0, 0), "DYNAMIC_PROBE_QUEUE_JOB_OWNED");
            VisibilityReject("dynamic-queue-external-advance", () => low.Advance(zero), "DYNAMIC_PROBE_QUEUE_JOB_OWNED");
            VisibilityReject("dynamic-queue-external-dispose", () => low.Dispose(), "DYNAMIC_PROBE_QUEUE_JOB_OWNED");
            Check("dynamic-probe-queue-exclusive-owner-retained", queue.Inspect().Length == 2 && queue.Inspect().Single(e => e.Ticket == lowTicket).Stage == DynamicProbeUpdateStage.Setup,
                "Cross-queue scheduling and external Advance/Dispose are rejected without consuming or removing the queued private job.");
            var none = queue.Advance(4, zero); var early = queue.Advance(5, zero); var prioritized = queue.Advance(10, zero);
            Check("dynamic-probe-queue-earliest-priority", none.Ticket is null && early.Ticket == lowTicket && prioritized.Ticket == highTicket
                && queue.Inspect().All(e => e.Stage == DynamicProbeUpdateStage.Setup),
                "EarliestTick excludes future work, then explicit highest priority chooses one job; zero budgets create no Capture device.");
            VisibilityReject("dynamic-queue-incomplete", () => queue.TakeCompleted(highTicket), "DYNAMIC_PROBE_INCOMPLETE");
            queue.Remove(highTicket); queue.Remove(lowTicket);
            Check("dynamic-probe-queue-removal-accounting", queue.Advance(10, zero).ReservedStagingPayloadBytes == 0 && queue.Inspect().Length == 0,
                "Removed private jobs release their full logical staging reservation.");
        }
        using (var first = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes))
        using (var duplicate = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes))
        using (var overflow = new DynamicProbeUpdateJob(capture, source, options with { Id = "overflow" }, budget, DynamicProbeStagingBytes))
        using (var bounded = new DynamicProbeUpdateQueue(1, first.ReservedStagingPayloadBytes))
        {
            bounded.Schedule(first, 0, 0);
            VisibilityReject("dynamic-queue-duplicate", () => bounded.Schedule(duplicate, 0, 0), "DYNAMIC_PROBE_QUEUE_DUPLICATE");
            VisibilityReject("dynamic-queue-capacity", () => bounded.Schedule(overflow, 0, 0), "DYNAMIC_PROBE_QUEUE_BUDGET");
            Check("dynamic-probe-queue-rejections-preserve-entry", bounded.Inspect().Length == 1 && bounded.Inspect()[0].ProbeId == options.Id,
                "Duplicate and capacity rejection retain the existing scheduled job; rejected jobs stay caller-owned.");
        }
        using var interval = new DynamicProbeUpdateQueue(1, DynamicProbeStagingBytes);
        var firstStart = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes);
        long firstId = interval.Schedule(firstStart, new DynamicProbeSchedulingPolicy(1, 5), 0); var started = interval.Advance(0, new(0, 0, 0, 1000));
        Check("dynamic-probe-queue-start-observed", started.Ticket == firstId && started.Update?.SetupOperations == 1,
            "Minimum interval begins at the first accepted setup operation, measured in explicitly supplied ticks.");
        interval.Remove(firstId); if (firstStart.Inspect().CaptureResources is { } firstTeardown) report.Teardowns.Add(firstTeardown);
        var secondStart = new DynamicProbeUpdateJob(capture, source, options, budget, DynamicProbeStagingBytes);
        long secondId = interval.Schedule(secondStart, new DynamicProbeSchedulingPolicy(1, 5), 0); var held = interval.Advance(4, new(0, 0, 0, 1000));
        Check("dynamic-probe-queue-minimum-interval", held.Ticket is null && secondStart.Stage == DynamicProbeUpdateStage.Setup && secondStart.Inspect().CaptureResources is null,
            "The same donor cannot start again before the author-selected interval; pending work owns no native renderer.");
        var next = interval.Advance(5, new(0, 0, 0, 1000)); Check("dynamic-probe-queue-interval-inclusive", next.Ticket == secondId && next.Update?.SetupOperations == 1,
            "The next generation may start exactly on the interval boundary.");
        VisibilityReject("dynamic-queue-time-reversal", () => interval.Advance(4, zero), "DYNAMIC_PROBE_QUEUE_TICK");
        interval.Remove(secondId); if (secondStart.Inspect().CaptureResources is { } secondTeardown) report.Teardowns.Add(secondTeardown);
    }

    private static void DynamicProbePublicationFailures(RenderAuthoringJob job, PipelineDevelopmentSession session, StaticProbePipelineAsset archive,
        DynamicProbeUpdateResult completed, DevelopmentPipelinePackage capture, RenderSceneFrame source, RenderSceneFrame display, byte[] pixels, PipelineReport report)
    {
        long revision = session.Revision; var history = session.InspectColorHistory(); float[] warm = session.ReadColorHistory("gi-completed");
        var staleSource = DynamicProbeCaptureScene(source.ToForwardFrameInput().Binding.BuildHash, 3, Vector3.Zero, false);
        var stale = job.TryApplyProbeUpdate(session, revision, archive, completed, capture, staleSource.ToForwardFrameInput(), display);
        Check("dynamic-probe-stale-publication-rejected", !stale.Applied && session.Revision == revision && stale.Asset is null, stale.Code ?? "Stale completed source must not be accepted.");
        var wrongRevision = job.TryApplyProbeUpdate(session, revision - 1, archive, completed, capture, source.ToForwardFrameInput(), display);
        Check("dynamic-probe-revision-publication-rejected", !wrongRevision.Applied && session.Revision == revision && wrongRevision.Asset is null, wrongRevision.Code ?? "An old expected Revision must not be accepted.");
        Check("dynamic-probe-failure-old-warm-preserved", history.SequenceEqual(session.InspectColorHistory()) && warm.SequenceEqual(session.ReadColorHistory("gi-completed"))
            && session.ReadPipelineTensor("extracted").All(float.IsFinite), "GPU-free publication failures retain the exact prior warm History and completed signal.");
        Check("dynamic-probe-failure-old-pixels-preserved", session.Capture(display.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(pixels), "Old output remains drawable after rejection.");
        DynamicProbeApplyTeardowns(stale.Application, report); DynamicProbeApplyTeardowns(wrongRevision.Application, report);
    }

    private static void DynamicProbeApplyTeardowns(PipelineApplyResult? result, PipelineReport report)
    {
        if (result?.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
        if (result?.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
    }
}

internal sealed class DynamicProbeSummary
{
    public string Status { get; set; } = "not-run";
    public string Runtime { get; set; } = "";
    public string? Failure { get; set; }
    public int SavedBytes { get; set; }
    public List<DynamicProbeStep> Steps { get; set; } = [];
    public List<DynamicProbeGeneration> Generations { get; set; } = [];
    public string Scope { get; set; } = "One fixed-position donor; direct/emission-only capture; explicit budgeted update and atomic publication. Windows representative quality only; no multibounce, automatic source watcher, frame deadline or 60 FPS certification.";
}
internal sealed record DynamicProbeStep(string Generation, string Stage, int CaptureFaces, int ConvolutionTexels, int VisibilityTexels,
    int SetupOperations, int FinalizationOperations, double ElapsedMilliseconds, bool SoftBudgetOverrun);
internal sealed record DynamicProbeGeneration(string Name, string SourceInputSha256, string ProbeSha256, string VisibilitySha256,
    int ChangedReceiverPixels, double PublicationMilliseconds, int SavedBytes, double[] ReceiverRgbEnergy, double[] PreviousReceiverRgbEnergy);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DynamicProbeSummary))]
internal sealed partial class DynamicProbeJson : JsonSerializerContext;
