using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxFire;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int VfxVolumeWidth = 97, VfxVolumeHeight = 65;

    private static int VfxVolumeFlowRun(string[] args)
    {
        var arguments = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !arguments.TryAdd(args[i], args[++i])) return 2;
        }
        if (!arguments.ContainsKey("--output") || !arguments.ContainsKey("--engine-root")
            || gpu && !arguments.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(arguments["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport
        {
            Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId,
            HostPath = Environment.ProcessPath!, BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")))
        };
        try
        {
            using var cooker = new ShaderDevelopmentCooker(arguments["--engine-root"], Path.Combine(output, "cook"), null, ShaderCookReflectionEncoding.CompactJson);
            var job = new RenderAuthoringJob(cooker);
            Check("volume-flow-explicit-compact-reflection", cooker.ReflectionEncoding == ShaderCookReflectionEncoding.CompactJson,
                "Full Campfire owned acceptance uses the existing explicit compact reflection option; package limits and the default compiler encoding are unchanged.");
            VfxVolumeFlowCpu(job, cooker, arguments["--engine-root"], output);
            if (gpu)
            {
                cooker.BeginJob(); VfxBoundedVolumeGpu(job, arguments["--shaders"], output, report);
                cooker.BeginJob(); VfxCurlFlowGpu(job, arguments["--shaders"], output, report);
                cooker.BeginJob(); VfxVolumeFlowCampfireGpu(job, arguments["--shaders"], output, report);
                Check("volume-flow-native-reclaimed", report.Teardowns.All(x => x.Created == x.Destroyed && x.Live == 0 && x.AllocationBytes == 0),
                    "Accepted, rejected and saved-cold owners reclaim their individual native receipts.");
                report.GpuStatus = "passed";
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void VfxVolumeFlowCpu(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string engineRoot, string output)
    {
        var options = new BoundedVolumeOptions(); options.Validate();
        Reject("volume-invalid-step-count", () => (options with { Steps = 9 }).Validate());
        Reject("volume-invalid-radius", () => (options with { Radii = new(0, 1, 1) }).Validate());
        Reject("volume-nonfinite-radius", () => (options with { Radii = new(float.NaN, 1, 1) }).Validate());
        Reject("volume-center-bound", () => (options with { Center = new(1000001, 0, 0) }).Validate());
        Reject("volume-distance-bound", () => (options with { MaximumDistance = 1000001 }).Validate());
        Reject("volume-clock-bound", () => (options with { InitialClock = -1 }).Validate());
        Reject("volume-amount-bound", () => (options with { InitialAmount = 1.01f }).Validate());
        foreach (int steps in new[] { 8, 16 })
        {
            var fixture = new VfxBoundedVolumeFixture(steps); var build = job.Build(fixture.Compose, RenderTargetProfile.WindowsLight, VfxHeatFacts());
            Check("volume-public-cook-" + steps, build.Succeeded, string.Join(';', build.Diagnostics.Select(x => x.Code + ":" + x.Message)));
            var plan = build.RequirePlan(); var volume = fixture.Volume!;
            Check("volume-two-passes-no-history-" + steps, plan.Inspect().Count(x => x.Id.StartsWith("user-bounded-", StringComparison.Ordinal)) == 2
                && plan.InspectHistory().Length == 0 && plan.InspectBuffers().Count(x => x.Resource == volume.Record.ResourceId) == 1
                && volume.Record.Extent == RenderBufferExtent.Render
                && plan.Passes.Where(x => x.Shader is not null).All(x => x.Shader!.Program.Parameters.Length <= 64 && x.Shader.Program.NativeFunctions.Length <= 32),
                "The general medium uses two authored passes/one Render RGBA32F record/no History; this fixture adds a separate Depth witness.");
            Reject("volume-update-invalid-clock-" + steps, () => volume.WithValues(float.NaN, 1));
            Reject("volume-update-invalid-amount-" + steps, () => volume.WithValues(0, -.01f));
            string Reference(PostShaderPackage p) => "owned/" + p.Manifest.CacheKey + "/package.json";
            var packages = plan.Passes.Where(x => x.Shader is not null).Select(x => x.Shader!).GroupBy(Reference, StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => x.First().ExportFiles(), StringComparer.Ordinal);
            string json = ColorPipelineJson.Write(plan, Reference, _ => throw new RenderContractException("VERIFY_VOLUME_NO_TEXTURE"));
            var restored = ColorPipelineJson.Read(Encoding.UTF8.GetBytes(json), output, r => PostShaderPackage.LoadFiles(packages[r]));
            Check("volume-owned-plan-roundtrip-" + steps,
                json == ColorPipelineJson.Write(restored, Reference, _ => throw new RenderContractException("VERIFY_VOLUME_NO_TEXTURE")),
                "Typed Fold/conditional midpoint declarations roundtrip through owned package bytes without relying on diagnostic Cook paths.");
            File.WriteAllText(Path.Combine(output, "volume-plan-" + steps + ".json"), json);
        }
        var foreign = job.Build(c => { var view = c.Forward("scene", "world", "view"); return BoundedVolumeAuthoring.Build(c, "foreign-volume",
            view.Color, new ColorPipelineBuilder().SceneDepth, options, VfxVolumeConstantMedium).Color; }, RenderTargetProfile.WindowsLight, VfxHeatFacts());
        Check("volume-owner-refusal", !foreign.Succeeded && foreign.Diagnostics.Any(x => x.Code == "COLOR_PLAN_OWNER"), "HDR and Depth must belong to the declared composer.");
        var encoded = job.Build(c => { var view = c.Forward("scene", "world", "view"); return BoundedVolumeAuthoring.Build(c, "encoded-volume",
            c.Resources.ToneMap("encoded-first", view.Color), view.Depth, options, VfxVolumeConstantMedium).Color; }, RenderTargetProfile.WindowsLight, VfxHeatFacts());
        Check("volume-encoded-refusal", !encoded.Succeeded && encoded.Diagnostics.Any(x => x.Code == "COLOR_PLAN_SPACE"), "The new recipe requires a linear HDR intermediate before target encoding.");

        var flow = new GpuParticleCurlFlowOptions { WindVelocity = new(.13f, .07f, -.04f), CurlAmplitude = new(.08f, -.12f, .17f), SpatialFrequencyPerMetre = 3, FrequencyHz = .4f };
        flow.Validate();
        Reject("flow-nonfinite-wind", () => (flow with { WindVelocity = new(float.NaN, 0, 0) }).Validate());
        Reject("flow-amplitude-bound", () => (flow with { CurlAmplitude = new(.5001f, 0, 0) }).Validate());
        Reject("flow-frequency-bound", () => (flow with { FrequencyHz = 8.01f }).Validate());
        Reject("flow-spatial-frequency-bound", () => (flow with { SpatialFrequencyPerMetre = 0 }).Validate());
        Reject("flow-birth-domain", () => flow.Displacement(new(float.MaxValue, 0, 0, 0), 1));
        Reject("flow-elapsed-domain", () => flow.Displacement(Vector4.Zero, 60.01f));
        var birth = new Vector4(.3f, -.7f, 1.2f, .125f); double maximumError = 0; bool bounded = true;
        var bound = flow.MaximumDisplacement(4);
        for (int n = 0; n <= 128; n++)
        {
            float elapsed = n / 32f; var actual = flow.Displacement(birth, elapsed); var expected = VfxCurlOracle(flow, birth, elapsed);
            maximumError = Math.Max(maximumError, Vector3.Distance(actual, expected)); bounded &= Vector3.Abs(actual).X <= bound.X && Vector3.Abs(actual).Y <= bound.Y && Vector3.Abs(actual).Z <= bound.Z;
        }
        Check("flow-independent-displacement-and-bound", maximumError < .00001 && bounded && flow.Displacement(birth, 0) == Vector3.Zero,
            "Independent double cosine differences from born world/time; error=" + maximumError + ". Birth displacement is exactly zero and all samples fit the analytic axis bound.");
        var extreme = flow with { WindVelocity = new(-2, 2, -2), CurlAmplitude = new(.5f, -.5f, .5f), FrequencyHz = 8, SpatialFrequencyPerMetre = 64 };
        Check("flow-analytic-axis-envelope", extreme.MaximumDisplacement(10) == new Vector3(22),
            "Wind bound |v|*life plus twice the sum of the other two potential amplitudes gives 22m on each axis at the admitted extreme.");
        var precise = flow with { WindVelocity = Vector3.Zero };
        var small = precise.Displacement(new(.3f, -.7f, 1.2f, 86400), .001f);
        Check("flow-large-birth-clock-small-elapsed", float.IsFinite(small.X) && float.IsFinite(small.Y) && float.IsFinite(small.Z) && small.Length() > .00001f,
            "A separate .001s elapsed changes curl at the maximum admitted born clock, even when adding that elapsed to a Float32 clock would round away; initial-phase and input clock precision remain finite-domain limitations.");
        var effectOptions = VfxCurlOptions(); var controller = new GpuParticleEffectController(effectOptions, running: false);
        controller.Burst("fire", 0, 1, 3); controller.Burst("smoke", .125f, 1, 3); controller.Seek(.5f);
        string saved = controller.Save(); var restoredController = GpuParticleEffectController.Restore(saved);
        using var snapshot = JsonDocument.Parse(saved);
        Check("flow-snapshot2-owned-roundtrip", snapshot.RootElement.GetProperty("schemaVersion").GetInt32() == 2 && restoredController.Save() == saved
            && restoredController.Options.Emitters[1].Geometry.Shape!.CurlFlow == effectOptions.Emitters[1].Geometry.Shape!.CurlFlow,
            "Opt-in curl options are owned and canonically retained in the strict finite Effect snapshot2.");
        Reject("flow-snapshot-unknown-field", () => GpuParticleEffectController.Restore(saved.Replace("\"curlFlow\":{", "\"curlFlow\":{\"unknown\":0,", StringComparison.Ordinal)));
        controller.Pause(); controller.Advance(.125f); bool paused = controller.Frame().Time == .5f; controller.Step(.125f);
        Check("flow-pause-step-clock", paused && controller.Frame().Paused && controller.Frame().Time == .625f,
            "Analytic flow uses the accepted common particle clock; paused Advance holds it and explicit Step advances once.");
        var legacy = new GpuParticleEffectController(VfxCompositeOptions(), running: false);
        using var legacySnapshot = JsonDocument.Parse(legacy.Save());
        Check("flow-null-snapshot1-preserved", legacySnapshot.RootElement.GetProperty("schemaVersion").GetInt32() == 1 && !legacy.Save().Contains("curlFlow", StringComparison.Ordinal),
            "No-flow effects retain snapshot1 and omit the new option.");
        string baselinePath = Path.Combine(engineRoot, "artifacts", "vfx-campfire", "composite-v2", "composite.dpv");
        if (File.Exists(baselinePath))
        {
            cooker.BeginJob(); var fixture = new VfxCompositeFixture(new string('a', 64)); var build = job.Build(fixture.Compose, VfxTemporalProfile(), VfxTemporalFacts());
            Check("flow-null-targeted-cook", build.Succeeded, string.Join(';', build.Diagnostics.Select(x => x.Message)));
            var baseline = DevelopmentPipelinePackage.Load(File.ReadAllBytes(baselinePath)).ColorPipeline!;
            var hashes = baseline.Passes.Where(x => x.Shader is not null).ToDictionary(x => x.Id, x => x.Shader!.Manifest.SourceSha256);
            Check("flow-null-old-generated-source", build.RequirePlan().Passes.Where(x => x.Shader is not null).All(x => hashes.TryGetValue(x.Id, out string? h) && h == x.Shader!.Manifest.SourceSha256),
                "Only changed helper default declarations are compared with accepted composite-v2 Source hashes; no successful GPU suite is rerun.");
        }
        string oldSinglePath = Path.Combine(engineRoot, "artifacts", "vfx-temporal-direct", "direct-final", "pipeline-revision1.dpv");
        if (File.Exists(oldSinglePath))
        {
            cooker.BeginJob(); var smoke = new Samples.VfxSmoke.SmokeLabScene(new string('a', 64), new()
            { InterpolatedAppearance = true, TemporalAppearance = true, Emitter = new GpuBillboardParticleOptions().Emitter with { PackStateHistory = true } }, directTemporalLayer: true);
            var build = job.Build(smoke.Compose, VfxTemporalProfile(), VfxTemporalFacts());
            Check("volume-flow-old-single-targeted-cook", build.Succeeded, string.Join(';', build.Diagnostics.Select(x => x.Message)));
            var baseline = DevelopmentPipelinePackage.Load(File.ReadAllBytes(oldSinglePath)).ColorPipeline!;
            var hashes = baseline.Passes.Where(x => x.Shader is not null).ToDictionary(x => x.Shader!.Program.EntryPoint, x => x.Shader!.Manifest.SourceSha256);
            var current = build.RequirePlan().Passes.Where(x => x.Shader is not null).ToArray();
            Check("volume-flow-old-single-eleven-sources", current.Length == 11 && current.All(x => hashes.TryGetValue(x.Shader!.Program.EntryPoint, out string? hash) && hash == x.Shader.Manifest.SourceSha256),
                "The new Rendering closure and opt-in flow leave all eleven accepted single-emitter/direct-Temporal generated Source hashes unchanged.");
        }
        cooker.BeginJob(); var campfire = new CampfireLabScene(new string('a', 64), volume: true, flow: true);
        var campBuild = job.Build(campfire.Compose, VfxCampfireProfile(), VfxCampfireFacts());
        Check("volume-flow-campfire-public-cook", campBuild.Succeeded, string.Join(';', campBuild.Diagnostics.Select(x => x.Code + ":" + x.Message)));
        var campPlan = campBuild.RequirePlan();
        Check("volume-flow-campfire-21-pass-budget", campPlan.Passes.Count == 21 && campPlan.Inspect().Count(x => x.Kind == "compute") == 15
            && campPlan.InspectBuffers().Length == 20 && campPlan.InspectHistory().Length == 4 && campfire.Volume is not null,
            "The explicit volume/flow sample declares 21 Passes, 15 Compute, 20 Buffers and four Histories; Cook success and owned capacity are separate gates.");
    }

    private static BoundedVolumeSampleBuilder VfxVolumeConstantMedium(RenderShaderBuilder shader, ShaderExpr<ShaderFloat> clock)
        => _ => new(shader.Graph.Constant(.35f), shader.Graph.Constant(new Vector3(1.2f, .4f, .15f), ShaderSemantic.LinearColor));

    private sealed class VfxBoundedVolumeFixture(int steps)
    {
        public BoundedVolumeComposition? Volume;
        public RenderColor? Signal;
        public RenderStorageBuffer? DepthWitness;
        public RenderShaderParameter<ShaderFloat>? Extinction;
        public RenderShaderParameter<ShaderFloat3>? Emission;
        public BoundedVolumeOptions Options { get; } = new() { Radii = new(1.4f, 1.1f, .7f), Steps = steps, MaximumDistance = 20, InitialAmount = 0 };
        public RenderColor Compose(RenderAuthoringComposer c)
        {
            var view = c.Forward("scene", "world", "view"); var depthBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var dg = depthBuilder.Graph;
            var depth = dg.SampleDepth(depthBuilder.Depth("fixtureDepth", view.Depth), dg.Input<ShaderFloat2>("uv"));
            DepthWitness = c.Resources.StorageBuffer("volume-depth-witness", RenderBufferExtent.Render);
            c.Compute("volume-depth-witness", DepthWitness, depthBuilder.Build("volumeDepthWitness", dg.Compose(dg.Broadcast(depth), dg.Constant(1f))));
            var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
            g.EnsureNative(new("volumeKnownSignal", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("uv", ShaderValueType.Float2)],
                "float4(1.5+uv.x,0.9+0.7*uv.y,0.3+0.2*uv.x,0.25+0.5*uv.x)", [ShaderStage.Compute], ["float32"]));
            Signal = c.Color("volume-known-source", view.Color, b.Build("volumeKnownSignalMain", g.Call<ShaderFloat4>("volumeKnownSignal", null, ShaderValue.From(uv))));
            Volume = BoundedVolumeAuthoring.Build(c, "bounded", Signal, view.Depth, Options, (shader, clock) =>
            {
                Extinction = shader.Uniform("fixtureExtinction", .35f); Emission = shader.Uniform("fixtureEmission", new Vector3(1.2f, .4f, .15f));
                var radiance = VolumeFogShader.LinearRadiance(shader.Graph, Emission.Expression);
                return _ => new(Extinction.Expression, radiance);
            }); return Volume.Color;
        }
    }

    private static ForwardCamera VfxVolumeCamera(bool ortho, bool inside = false)
    {
        var eye = new Vector3(0, 0, inside ? .25f : 4); var projection = ortho ? Matrix4x4.CreateOrthographic(4.8f, 3.2f, .1f, 10)
            : Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, (float)VfxVolumeWidth / VfxVolumeHeight, .1f, 10);
        projection.M22 = -projection.M22;
        return ForwardCamera.Create(eye, new(0, 0, -1), new(2, 4, 3), Vector3.Zero) with
        { ViewProjection = Matrix4x4.CreateLookAt(eye, new(0, 0, -1), Vector3.UnitY) * projection, Orthographic = ortho };
    }

    private static RenderSceneFrame VfxVolumeFrame(string identity, ForwardCamera camera, bool foreground = true)
    {
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("volume-background", -2)).AddOpaqueMaterial("volume-solid", Vector4.One)
            .AddInstance("volume-background", "volume-background", "volume-solid", Matrix4x4.CreateScale(12, 12, 1), 1, false).AddCamera("view", camera);
        if (foreground) scene.AddMesh(ForwardGeometry.Quad("volume-foreground", 2))
            .AddInstance("volume-foreground", "volume-foreground", "volume-solid", Matrix4x4.CreateScale(6, 6, 1) * Matrix4x4.CreateTranslation(-3.045f, 0, 0), 2, false);
        return scene.BuildFrame(Input(identity).Binding, "view", shadowEnabled: false);
    }

    private static void VfxBoundedVolumeGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var paths = VfxVolumePaths(shaders); var settings = new RenderPipelineSettings(VfxVolumeWidth, VfxVolumeHeight, VfxVolumeWidth, VfxVolumeHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        foreach (bool ortho in new[] { false, true }) foreach (int steps in new[] { 8, 16 })
        {
            string name = "volume-" + (ortho ? "ortho" : "perspective") + "-" + steps; var fixture = new VfxBoundedVolumeFixture(steps);
            var camera = VfxVolumeCamera(ortho); var frame = VfxVolumeFrame(report.BuildHash, camera); var input = frame.ToForwardFrameInput();
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo; var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, fixture.Compose, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report); Check(name + "-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(x => x.Message)));
                var volume = fixture.Volume!; session.Draw(input); var source = session.ReadPipelineTensor(fixture.Signal!.ResourceId);
                Check(name + "-zero-amount-exact", SameBits(source, session.ReadPipelineTensor(volume.Color.ResourceId)), "Amount zero is bit-exact incoming RGBA, including nonunit alpha.");
                var depth = session.ReadPipelineTensor(fixture.DepthWitness!.ResourceId).Where((_, i) => i % 4 == 0).ToArray();
                var expectedDepth = VfxVolumeDepth(camera, true);
                Check(name + "-independent-depth-planes", depth.Zip(expectedDepth, (a, b) => Math.Abs(a - b)).Max() < .000004,
                    "Independent inverse projection and geometric plane intersections verify actual opaque Depth, including non-square image edges.");
                var expectedSource = VfxVolumeSignal();
                Check(name + "-independent-input", source.Zip(expectedSource, (a, b) => Math.Abs(a - b)).Max() < .000003, "Known HDR RGB/alpha is independently predicted before volume integration.");
                var definition = volume.WithValues(.5f, 1);
                job.SetParameters(session, session.Revision, volume.IntegratePass.Id, definition); session.Draw(input);
                VfxVolumeOracle(name + "-homogeneous", camera, source, depth, volume.Options, .35f, new(1.2f, .4f, .15f), 1,
                    session.ReadPipelineTensor(volume.Record.ResourceId), session.ReadPipelineTensor(volume.Color.ResourceId), requireForeground: true);
                definition = volume.WithValues(.75f, 1).WithParameter(fixture.Extinction!, 0f);
                job.SetParameters(session, session.Revision, volume.IntegratePass.Id, definition); session.Draw(input);
                VfxVolumeOracle(name + "-pure-emission", camera, source, depth, volume.Options, 0, new(1.2f, .4f, .15f), 1,
                    session.ReadPipelineTensor(volume.Record.ResourceId), session.ReadPipelineTensor(volume.Color.ResourceId), requireForeground: true);
                definition = volume.WithValues(.75f, 1).WithParameter(fixture.Extinction!, 0f).WithParameter(fixture.Emission!, Vector3.Zero);
                job.SetParameters(session, session.Revision, volume.IntegratePass.Id, definition); session.Draw(input);
                Check(name + "-zero-medium-exact", SameBits(source, session.ReadPipelineTensor(volume.Color.ResourceId)), "Zero extinction and emission retain exact incoming RGBA even when the Fold has a positive world interval.");
                if (steps == 16)
                {
                    camera = VfxVolumeCamera(ortho, inside: true); frame = VfxVolumeFrame(report.BuildHash, camera, foreground: false); input = frame.ToForwardFrameInput();
                    definition = volume.WithValues(1, .6f); job.SetParameters(session, session.Revision, volume.IntegratePass.Id, definition); session.Draw(input);
                    source = session.ReadPipelineTensor(fixture.Signal.ResourceId); depth = session.ReadPipelineTensor(fixture.DepthWitness.ResourceId).Where((_, i) => i % 4 == 0).ToArray();
                    Check(name + "-near-inside-depth", depth.Zip(VfxVolumeDepth(camera, false), (a, b) => Math.Abs(a - b)).Max() < .000004,
                        "An inside Camera starts rays at its actual near plane and intersects the same known background.");
                    VfxVolumeOracle(name + "-near-inside", camera, source, depth, volume.Options, .35f, new(1.2f, .4f, .15f), .6f,
                        session.ReadPipelineTensor(volume.Record.ResourceId), session.ReadPipelineTensor(volume.Color.ResourceId), requireForeground: false);
                    byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, name + ".dpv"), saved);
                    var expected = session.ReadPipelineTensor(volume.Color.ResourceId); var package = DevelopmentPipelinePackage.Load(saved);
                    using var cold = package.CreateRenderer();
                    try
                    {
                        cold.DrawPipeline(input);
                        Check(name + "-owned-cold", SameBits(expected, cold.ReadPipelineTensor(volume.Color.ResourceId)) && cold.InspectColorHistory().Length == 0,
                            "Owned shader/default values restore the same bounded volume without a GPU checkpoint or History.");
                    }
                    finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                }
                var normal = session.Draw(input);
                Check(name + "-ordinary-transfer-zero", normal.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Ordinary integration/composition requests no CPU image transfer; witness reads are explicit diagnostics.");
                var accepted = session.ReadPipelineTensor(volume.Color.ResourceId); byte[] held = job.SaveCurrent(session); long revision = session.Revision;
                var failed = job.TryApply(session, revision, frame, "world", settings, effects, c =>
                { var view = c.Forward("scene", "world", "view"); return BoundedVolumeAuthoring.Build(c, "bad-volume", view.Color, view.Depth, new() { Steps = 9 }, VfxVolumeConstantMedium).Color; }, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(failed, report);
                Check(name + "-failed-candidate-keeps-owner", !failed.Applied && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(held), "Invalid declaration keeps the accepted owner/revision/owned values.");
                session.Draw(input); Check(name + "-failed-candidate-keeps-pixels", SameBits(accepted, session.ReadPipelineTensor(volume.Color.ResourceId)), "The accepted bounded volume remains drawable after refusal.");
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
    }

    private static ForwardShaderPaths VfxVolumePaths(string shaders) => new(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
        Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));

    private static Vector3 VfxVolumeUnproject(Matrix4x4 inverse, Vector2 uv, float depth)
    { var p = Vector4.Transform(new Vector4(uv.X * 2 - 1, uv.Y * 2 - 1, depth, 1), inverse); return new(p.X / p.W, p.Y / p.W, p.Z / p.W); }

    private static float[] VfxVolumeDepth(ForwardCamera camera, bool foreground)
    {
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_VOLUME_CAMERA"); var values = new float[VfxVolumeWidth * VfxVolumeHeight];
        for (int y = 0; y < VfxVolumeHeight; y++) for (int x = 0; x < VfxVolumeWidth; x++)
        {
            var uv = new Vector2((x + .5f) / VfxVolumeWidth, (y + .5f) / VfxVolumeHeight); var near = VfxVolumeUnproject(inverse, uv, 0);
            var direction = Vector3.Normalize(VfxVolumeUnproject(inverse, uv, .5f) - near); float z = -2;
            float t = (2 - near.Z) / direction.Z; var point = near + direction * t;
            if (foreground && t >= 0 && point.X >= -6.045f && point.X <= -.045f && MathF.Abs(point.Y) <= 3) z = 2;
            point = near + direction * ((z - near.Z) / direction.Z); var clip = Vector4.Transform(new Vector4(point, 1), camera.ViewProjection); values[y * VfxVolumeWidth + x] = clip.Z / clip.W;
        }
        return values;
    }

    private static float[] VfxVolumeSignal()
    {
        var values = new float[VfxVolumeWidth * VfxVolumeHeight * 4];
        for (int y = 0; y < VfxVolumeHeight; y++) for (int x = 0; x < VfxVolumeWidth; x++)
        { float u = (x + .5f) / VfxVolumeWidth, v = (y + .5f) / VfxVolumeHeight; int i = (y * VfxVolumeWidth + x) * 4; values[i] = 1.5f + u; values[i + 1] = .9f + .7f * v; values[i + 2] = .3f + .2f * u; values[i + 3] = .25f + .5f * u; }
        return values;
    }

    private static void VfxVolumeOracle(string name, ForwardCamera camera, float[] source, float[] depth, BoundedVolumeOptions options,
        float extinction, Vector3 emission, float amount, float[] actualRecord, float[] actualColor, bool requireForeground)
    {
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_VOLUME_CAMERA");
        double recordError = 0, colorError = 0; int inside = 0, outside = 0, protectedPixels = 0; bool alpha = true, foregroundExact = true;
        for (int y = 0; y < VfxVolumeHeight; y++) for (int x = 0; x < VfxVolumeWidth; x++)
        {
            int pixel = y * VfxVolumeWidth + x, i = pixel * 4; var uv = new Vector2((x + .5f) / VfxVolumeWidth, (y + .5f) / VfxVolumeHeight);
            var origin = VfxVolumeUnproject(inverse, uv, 0); var direction = Vector3.Normalize(VfxVolumeUnproject(inverse, uv, .5f) - origin);
            var endpoint = VfxVolumeUnproject(inverse, uv, depth[pixel]); double maximum = depth[pixel] == 1 ? options.MaximumDistance : Math.Min(options.MaximumDistance, Vector3.Dot(endpoint - origin, direction));
            double[] p = [((double)origin.X - options.Center.X) / options.Radii.X, ((double)origin.Y - options.Center.Y) / options.Radii.Y, ((double)origin.Z - options.Center.Z) / options.Radii.Z];
            double[] d = [(double)direction.X / options.Radii.X, (double)direction.Y / options.Radii.Y, (double)direction.Z / options.Radii.Z];
            double a = d.Sum(v => v * v), b = Enumerable.Range(0, 3).Sum(n => p[n] * d[n]), c = p.Sum(v => v * v) - 1, discriminant = b * b - a * c;
            double length = discriminant > 0 ? Math.Max(0, Math.Min(maximum, (-b + Math.Sqrt(discriminant)) / a) - Math.Max(0, (-b - Math.Sqrt(discriminant)) / a)) : 0;
            if (length > .001) inside++; else outside++;
            double sigma = extinction * amount, transmission = Math.Exp(-sigma * length), weight = sigma == 0 ? amount * length : amount * (1 - transmission) / sigma;
            for (int channel = 0; channel < 3; channel++)
            {
                double integrated = (channel == 0 ? emission.X : channel == 1 ? emission.Y : emission.Z) * weight;
                recordError = Math.Max(recordError, Math.Abs(integrated - actualRecord[i + channel])); colorError = Math.Max(colorError, Math.Abs(source[i + channel] * transmission + integrated - actualColor[i + channel]));
            }
            recordError = Math.Max(recordError, Math.Abs(transmission - actualRecord[i + 3]));
            alpha &= BitConverter.SingleToInt32Bits(source[i + 3]) == BitConverter.SingleToInt32Bits(actualColor[i + 3]);
            if (requireForeground && endpoint.Z > 1.9f)
            { protectedPixels++; for (int n = 0; n < 4; n++) foregroundExact &= BitConverter.SingleToInt32Bits(source[i + n]) == BitConverter.SingleToInt32Bits(actualColor[i + n]); }
        }
        Check(name + "-independent-optics", actualRecord.All(float.IsFinite) && actualColor.All(float.IsFinite) && recordError < .0002 && colorError < .0002 && inside > 100
            && (!requireForeground || outside > 100), "Independent double ray/ellipsoid interval and homogeneous closed-form emission/absorption; recordError=" + recordError + " colorError=" + colorError + " active=" + inside + " empty=" + outside);
        Check(name + "-alpha-and-foreground", alpha && foregroundExact && (!requireForeground || protectedPixels > 100), "Input alpha is bit-exact and opaque pixels before the volume retain exact original RGBA; foreground=" + protectedPixels);
    }

    private static Vector3 VfxCurlOracle(GpuParticleCurlFlowOptions options, Vector4 birth, double elapsed)
    {
        double omega = 2 * Math.PI * options.FrequencyHz, k = options.SpatialFrequencyPerMetre;
        double D(double position, double shift) => Math.Cos(k * position + shift + omega * (birth.W + elapsed)) - Math.Cos(k * position + shift + omega * birth.W);
        double x = D(birth.X, 0), y = D(birth.Y, .7), z = D(birth.Z, 2.1); var a = options.CurlAmplitude;
        return new((float)(options.WindVelocity.X * elapsed + a.Z * y - a.Y * z), (float)(options.WindVelocity.Y * elapsed + a.X * z - a.Z * x), (float)(options.WindVelocity.Z * elapsed + a.Y * x - a.X * y));
    }

    private static GpuParticleEffectOptions VfxCurlOptions()
    {
        var baseline = VfxCompositeOptions();
        return new(baseline.Emitters.Select((e, i) => e with { Geometry = e.Geometry with { Shape = e.Geometry.Shape! with
        { CurlFlow = i == 2 ? null : new() { WindVelocity = new(.08f * (i + 1), .03f, -.015f), CurlAmplitude = new(.05f, .08f, .1f), SpatialFrequencyPerMetre = 3.25f + i, FrequencyHz = .35f + i * .1f } } } }));
    }

    private static void VfxCurlGeometryOracle(string name, VfxCompositeFixture fixture, GpuParticleEffectFrame previous, GpuParticleEffectFrame current,
        ForwardCamera camera, Func<string, float[]> read, bool checkPrevious = true)
    {
        var p = fixture.Particles!; var options = fixture.Options; var births = VfxCompositeReference(options, current); var oldBirths = VfxCompositeReference(options, previous);
        var centers = read(p.Centers.ResourceId); var order = read(p.SortedSlots.ResourceId); var vertices = read(p.Vertices.ResourceId); var before = checkPrevious ? read(p.PreviousShape.ResourceId) : [];
        var basis = VfxTemporalBasis(camera); var normal = Vector3.Normalize(Vector3.Cross(basis.Right, basis.Up));
        if (Vector3.Dot(normal, VfxTemporalUnproject(camera, new(.5f), .5f) - camera.Eye) >= 0) normal = -normal;
        (Vector3 Center, float Radius, float Angle, float Age) Shape(VfxCompositeBirth birth, float time)
        {
            var shape = VfxCompositeShape(options, birth, time); var geometry = options.Emitters[birth.Emitter].Geometry;
            if (geometry.Shape!.CurlFlow is { } flow) shape.Center += VfxCurlOracle(flow, new(birth.Origin, birth.Time), Math.Clamp(time - birth.Time, 0, geometry.Emitter.LifetimeSeconds));
            return shape;
        }
        bool Alive(int slot) => births[slot] is { } b && current.Time - b.Time < options.Emitters[b.Emitter].Geometry.Emitter.LifetimeSeconds;
        var expectedOrder = Enumerable.Range(0, options.TotalCapacity).OrderByDescending(Alive).ThenByDescending(s => Alive(s) && births[s] is { } b ? Vector3.Dot(Shape(b, current.Time).Center - camera.Eye, -normal) : 0).ThenBy(s => s).ToArray();
        double centerError = 0, cornerError = 0, priorError = 0; bool bounded = true; Vector2[] corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)];
        for (int rank = 0; rank < options.TotalCapacity; rank++)
        {
            int slot = (int)order[rank * 4];
            if (births[slot] is not { } birth) continue;
            var shape = Shape(birth, current.Time); var geometry = options.Emitters[birth.Emitter].Geometry; var bounds = geometry.GeometryBounds;
            centerError = Math.Max(centerError, Vector3.Distance(shape.Center, new(centers[slot * 4], centers[slot * 4 + 1], centers[slot * 4 + 2])));
            for (int corner = 0; corner < 4; corner++)
            {
                var rotated = VfxFireRotate(corners[corner] * geometry.Shape!.Aspect, shape.Angle) * shape.Radius;
                var expected = shape.Center + basis.Right * rotated.X + basis.Up * rotated.Y; int n = (rank * 4 + corner) * 8;
                var actual = new Vector3(vertices[n], vertices[n + 1], vertices[n + 2]); cornerError = Math.Max(cornerError, Vector3.Distance(expected, actual));
                cornerError = Math.Max(cornerError, Vector3.Distance(normal, new(vertices[n + 3], vertices[n + 4], vertices[n + 5])));
                cornerError = Math.Max(cornerError, Math.Abs(vertices[n + 6] - (rank * 2 + (corner is 1 or 2 ? 1 : 0))));
                cornerError = Math.Max(cornerError, Math.Abs(vertices[n + 7] - (corner >= 2 ? 1 : 0)));
                bounded &= actual.X >= bounds.Minimum.X && actual.Y >= bounds.Minimum.Y && actual.Z >= bounds.Minimum.Z && actual.X <= bounds.Maximum.X && actual.Y <= bounds.Maximum.Y && actual.Z <= bounds.Maximum.Z;
            }
            if (checkPrevious && oldBirths[slot] is { } old)
            {
                var expected = Shape(old, previous.Time); priorError = Math.Max(priorError, Vector3.Distance(expected.Center, new(before[slot * 4], before[slot * 4 + 1], before[slot * 4 + 2])));
                priorError = Math.Max(priorError, Math.Abs(expected.Radius - before[slot * 4 + 3]));
            }
        }
        Check(name, centerError < .0006 && cornerError < .0008 && priorError < .0006 && bounded && vertices.All(float.IsFinite)
            && expectedOrder.SequenceEqual(Enumerable.Range(0, options.TotalCapacity).Select(r => (int)order[r * 4])),
            "Independent birth/shape plus double curl from born world/time, full rolled quad, per-emitter Bounds and global permutation; center=" + centerError + " corner=" + cornerError + " prior=" + priorError + " bounds=" + bounded);
    }

    private static void VfxCurlMotionOracle(VfxCompositeFixture fixture, GpuParticleEffectFrame previous, GpuParticleEffectFrame current,
        ForwardCamera oldCamera, ForwardCamera camera, Func<string, float[]> read)
    {
        var options = fixture.Options; var now = VfxCompositeReference(options, current); var old = VfxCompositeReference(options, previous);
        var basis = VfxTemporalBasis(camera); var oldBasis = VfxTemporalBasis(oldCamera);
        var motion = read(fixture.View!.TransparentMotion.ResourceId); var guide = read(fixture.View.TransparentGuide.ResourceId);
        (Vector3 Center, float Radius, float Angle, float Age) Shape(VfxCompositeBirth birth, float time)
        {
            var shape = VfxCompositeShape(options, birth, time); var geometry = options.Emitters[birth.Emitter].Geometry;
            if (geometry.Shape!.CurlFlow is { } flow) shape.Center += VfxCurlOracle(flow, new(birth.Origin, birth.Time), Math.Clamp(time - birth.Time, 0, geometry.Emitter.LifetimeSeconds));
            return shape;
        }
        int count = 0; double uvError = 0, depthError = 0;
        for (int pixel = 0; pixel < 192 * 128; pixel++)
        {
            int i = pixel * 4, id = (int)guide[i + 1]; if (motion[i + 3] != 1 || guide[i + 2] < .01f || id < 1) continue;
            int e = (id - 1) % options.Emitters.Count, ordinal = (id - e - 1) / options.Emitters.Count;
            int slot = options.SlotOffset(e) + ordinal % options.Emitters[e].Geometry.Emitter.Capacity;
            if (now[slot] is not { } birth || old[slot] is not { } prior || birth.Ordinal != ordinal || prior.Ordinal != ordinal) continue;
            var shape = Shape(birth, current.Time); var before = Shape(prior, previous.Time); if (shape.Radius <= 0) continue;
            var aspect = options.Emitters[e].Geometry.Shape!.Aspect; var uv = new Vector2((pixel % 192 + .5f) / 192, (pixel / 192 + .5f) / 128);
            var world = VfxTemporalUnproject(camera, uv, guide[i]); var delta = world - shape.Center;
            var plane = new Vector2(Vector3.Dot(delta, basis.Right), Vector3.Dot(delta, basis.Up));
            var local = VfxFireRotate(plane, -shape.Angle) / (shape.Radius * aspect);
            var oldPlane = VfxFireRotate(local * before.Radius * aspect, before.Angle);
            var point = before.Center + oldBasis.Right * oldPlane.X + oldBasis.Up * oldPlane.Y;
            var clip = Vector4.Transform(new Vector4(point, 1), oldCamera.ViewProjection);
            var expectedUv = new Vector2(clip.X / clip.W, clip.Y / clip.W) * .5f + new Vector2(.5f);
            uvError = Math.Max(uvError, Vector2.Distance(expectedUv, new(motion[i], motion[i + 1])));
            depthError = Math.Max(depthError, Math.Abs(clip.Z / clip.W - motion[i + 2])); count++;
        }
        Check("flow-independent-prior-material-point", count >= 8 && uvError < .002 && depthError < .0001,
            "Independent curl from both birth times plus inverse current rotation/size and old rolled Camera predict actual prior Material UV/depth; pixels=" + count + " uv=" + uvError + " depth=" + depthError);
    }

    private static void VfxCurlFlowGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(192, 128, 192, 128); var paths = VfxVolumePaths(shaders); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var fixture = new VfxCompositeFixture(report.BuildHash, VfxCurlOptions()); var control = fixture.Controller;
        control.Burst("fire", 0, 1, 3); control.Burst("smoke", .125f, 1, 3); control.Burst("sparks", .125f, 1, 2); control.Seek(.5f);
        var camera = VfxCompositeCamera(0, 0, 192, 128); var frame = fixture.Frame(camera); using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo; var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, fixture.Compose, VfxTemporalProfile());
            AtmosphereTeardowns(applied, report); Check("flow-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(x => x.Message)));
            var p = fixture.Particles!; session.Draw(frame.ToForwardFrameInput());
            void Update() => job.SetParameters(session, session.Revision, p.PassId, p.WithFrame(control.Frame()));
            void Draw() => session.Draw(fixture.Frame(camera).ToForwardFrameInput());
            VfxCurlGeometryOracle("flow-current-cold-oracle", fixture, control.Frame(), control.Frame(), camera, session.ReadPipelineTensor, checkPrevious: false);
            var prior = control.Frame(); var oldCamera = camera; control.Seek(.625f); Update(); camera = VfxCompositeCamera(.13f, .19f, 192, 128); Draw();
            VfxCurlGeometryOracle("flow-current-previous-rolled-oracle", fixture, prior, control.Frame(), camera, session.ReadPipelineTensor);
            VfxCurlMotionOracle(fixture, prior, control.Frame(), oldCamera, camera, session.ReadPipelineImage);
            var center = session.ReadPipelineTensor(p.Centers.ResourceId); var state = session.ReadPipelineTensor(p.PackedState.ResourceId); var packet = session.ReadPipelineTensor(p.Packet.ResourceId);
            control.Burst("smoke", .625f, 2, 1); Update(); Draw();
            Check("flow-sameclock-keeps-center-and-state", SameBits(center, session.ReadPipelineTensor(p.Centers.ResourceId)) && SameBits(state, session.ReadPipelineTensor(p.PackedState.ResourceId)) && SameBits(packet, session.ReadPipelineTensor(p.Packet.ResourceId)),
                "New events at the accepted clock hold the old packet/state and analytic curl centers until next advance.");
            control.Pause(); control.Advance(.125f); Update(); Draw();
            Check("flow-pause-keeps-centers", SameBits(center, session.ReadPipelineTensor(p.Centers.ResourceId)), "Pause does not advance curl through render frame count.");
            control.Step(.125f); Update(); camera = VfxCompositeCamera(-.17f, -.2f, 192, 128, true); Draw();
            VfxCurlGeometryOracle("flow-step-orthographic-oracle", fixture, control.Frame(), control.Frame(), camera, session.ReadPipelineTensor, checkPrevious: false);
            control.Seek(.25f); Update(); Draw();
            VfxCurlGeometryOracle("flow-rewind-reconstruction", fixture, control.Frame(), control.Frame(), camera, session.ReadPipelineTensor, checkPrevious: false);
            Check("flow-rewind-prior-invalid", session.ReadPipelineTensor(p.Correspondence.ResourceId).Where((_, i) => i % 4 == 0).All(x => x == 0), "Rewind reconstructs flow from finite births and rejects old correspondence.");
            var normal = session.Draw(fixture.Frame(camera).ToForwardFrameInput());
            Check("flow-normal-transfer-zero", normal.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Curl remains a GPU display function; no particle records are returned during normal rendering.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "flow.dpv"), saved); File.WriteAllText(Path.Combine(output, "flow-input.json"), control.Save());
            var expectedState = session.ReadPipelineTensor(p.PackedState.ResourceId); var expectedCenter = session.ReadPipelineTensor(p.Centers.ResourceId);
            using var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
            try
            {
                var input = fixture.Frame(camera).ToForwardFrameInput(); input = input with { Scene = input.Scene with { Materials = input.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(input); VfxCurlGeometryOracle("flow-owned-cold-oracle", fixture, control.Frame(), control.Frame(), camera, cold.ReadPipelineTensor, checkPrevious: false);
                Check("flow-owned-cold-exact-state", SameBits(expectedState, cold.ReadPipelineTensor(p.PackedState.ResourceId)) && SameBits(expectedCenter, cold.ReadPipelineTensor(p.Centers.ResourceId))
                    && cold.ReadPipelineImage(fixture.View!.TransparentMotion.ResourceId).Where((_, i) => i % 4 == 3).All(v => v == 0),
                    "Saved snapshot/typed curl constants and atlas defaults reconstruct exact centers/state without incoming Material bindings; the first old Camera is invalid.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }

    private static void VfxVolumeFlowCampfireGpu(RenderAuthoringJob job, string shaders, string output, PipelineReport report)
    {
        var settings = new RenderPipelineSettings(192, 128, 192, 128); var paths = VfxVolumePaths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var camp = new CampfireLabScene(report.BuildHash, volume: true, flow: true);
        const float time = 3.75f; var frame = camp.Frame(time, 192, 128); var input = frame.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            report.Device = session.DeviceInfo;
            var applied = job.TryApply(session, session.Revision, frame, "world", settings, effects, camp.Compose, VfxCampfireProfile());
            AtmosphereTeardowns(applied, report);
            Check("volume-flow-campfire-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var p = camp.Particles!; var volume = camp.Volume!;
            job.SetParameters(session, session.Revision, p.PassId, p.WithFrame(camp.Controller.Frame()));
            job.SetParameters(session, session.Revision, volume.IntegratePass.Id, volume.WithValues(time, camp.HeatAmount(time)));
            job.SetParameters(session, session.Revision, camp.Heat!.PassId, camp.Heat.WithValues(time, camp.HeatAmount(time)));
            session.Draw(input);
            VfxCampfireStateOracle("volume-flow-campfire-independent-births", camp, session.ReadPipelineTensor);
            var packed = session.ReadPipelineTensor(p.PackedState.ResourceId); var centers = session.ReadPipelineTensor(p.Centers.ResourceId);
            var record = session.ReadPipelineTensor(volume.Record.ResourceId); var color = session.ReadPipelineTensor(volume.Color.ResourceId);
            var incoming = session.ReadPipelineTensor(volume.Input.ResourceId);
            Check("volume-flow-campfire-finite-volume-and-alpha", record.All(float.IsFinite) && color.All(float.IsFinite)
                && record.Where((_, i) => i % 4 == 3).All(t => t >= 0 && t <= 1)
                && record.Where((_, i) => i % 4 != 3).Any(v => v > .01f)
                && color.Where((_, i) => i % 4 == 3).Zip(incoming.Where((_, i) => i % 4 == 3),
                    (a, b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b)).All(v => v),
                "The explicit medium contributes finite emission/transmission after transparent Temporal and preserves its incoming alpha bits.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "volume-flow-campfire.dpv"), saved);
            File.WriteAllText(Path.Combine(output, "volume-flow-campfire-input.json"), camp.Controller.Save());
            var package = DevelopmentPipelinePackage.Load(saved); var plan = package.ColorPipeline!; var defaults = package.MaterialPrograms!.Defaults;
            Check("volume-flow-campfire-owned-package", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && plan.Passes.Count == 21 && plan.InspectBuffers().Length == 20 && plan.InspectHistory().Length == 4
                && defaults.TryGetValue("camp-effect", out var binding) && binding.Textures.Count == 3 && binding.Fields.Count == 4
                && camp.Options.Emitters.All(e => binding.Textures.Values.Any(t => t.ContentSha256 == e.Atlas.ContentSha256
                    && t.Width == e.Atlas.Width && t.Height == e.Atlas.Height && t.ColorSpace == e.Atlas.ColorSpace && t.MipCount == e.Atlas.MipCount)),
                "SaveCurrent owns the actual three recipe atlases and four field declarations within unchanged 512KiB; this is distinct from an initial Live package with zero texture defaults. bytes=" + saved.Length);
            var normal = session.Draw(input);
            Check("volume-flow-campfire-normal-transfer-zero", normal.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "An ordinary combined Volume/Flow/Temporal/Heat/Bloom frame transfers no image or particle records to the CPU.");
            using var cold = package.CreateRenderer();
            try
            {
                Check("volume-flow-campfire-four-cold-histories", cold.InspectColorHistory().Length == 4 && cold.InspectColorHistory().All(h => !h.Valid),
                    "A fresh saved owner begins with four invalid Histories; the volume adds none.");
                var noBindings = input with { Scene = input.Scene with { Materials = input.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                cold.DrawPipeline(noBindings); VfxCampfireStateOracle("volume-flow-campfire-owned-cold-births", camp, cold.ReadPipelineTensor);
                var materials = cold.InspectMaterialPrograms(); var effect = materials.SingleOrDefault(m => m.MaterialId == "camp-effect");
                Check("volume-flow-campfire-owned-cold-atlases", noBindings.Scene.Materials.All(m => m.ProgramBinding is null)
                    && effect is { DrawnForward: true, Textures.Length: 3 }
                    && camp.Options.Emitters.All(e => effect.Textures.Any(t => t.ContentSha256 == e.Atlas.ContentSha256 && t.Image != 0 && t.ImageView != 0))
                    && input.Scene.Materials.Where(m => m.ProgramBinding is not null).All(m => materials.Any(o => o.MaterialId == m.Id && o.DrawnForward
                        && defaults.TryGetValue(m.Id, out var b) && o.BindingSha256 == b.ContentSha256)),
                    "After removing every incoming Material binding, saved defaults supply all three GPU atlas images and all opaque fuel/light bindings.");
                var restoredRecord = cold.ReadPipelineTensor(volume.Record.ResourceId); var restoredColor = cold.ReadPipelineTensor(volume.Color.ResourceId);
                Check("volume-flow-campfire-owned-cold-numerics", SameBits(packed, cold.ReadPipelineTensor(p.PackedState.ResourceId))
                    && SameBits(centers, cold.ReadPipelineTensor(p.Centers.ResourceId)) && SameBits(record, restoredRecord)
                    && restoredColor.All(float.IsFinite) && cold.ReadPipelineTensor(camp.Heat.Color.ResourceId).All(float.IsFinite)
                    && cold.ReadPipelineImage(camp.View!.TransparentMotion.ResourceId).Where((_, i) => i % 4 == 3).All(v => v == 0),
                    "Owned clocks/flow constants reconstruct exact particle state, centers and independent current volume record. Cold Temporal output is checked for finiteness without equating it to a warm resolved layer; prior-camera motion starts invalid.");
                normal = cold.DrawPipeline(noBindings);
                Check("volume-flow-campfire-cold-normal-transfer-zero", normal.ColorRgba.Length == 0
                    && cold.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "The restored complete owner remains GPU-only during an ordinary frame.");
            }
            finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
    }
}
