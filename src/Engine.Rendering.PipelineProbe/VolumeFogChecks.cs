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
    private const int FogWidth = 64, FogHeight = 48;
    private static readonly Vector3 FogRadiance = new(.8f, .4f, .2f);
    private static readonly RenderTargetProfile FogDeferredProfile = new("windows-deferred-fog", 1, "windows", ["deferred-surface-v1"]);

    private static int VolumeFogRun(string[] args)
    {
        var options = new Dictionary<string, string>(); bool gpu = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--gpu") { gpu = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        }
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || gpu && !options.ContainsKey("--shaders")) return 2;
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
            VolumeFogCpu();
            if (gpu)
            {
                var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
                VolumeFogGpu(cooker, options["--shaders"], output, report); report.GpuStatus = "passed";
            }
            Check("fog-scope", true, "Shadowless single-frame bounded single scattering; no froxel/Volume3D, temporal Fog, multiple scattering, general video quality or 60FPS claim.");
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }

    private static void VolumeFogReject(string name, Action action, string code)
    {
        try { action(); }
        catch (RenderContractException error) { Check("fog-reject-" + name, error.Code == code, "Expected " + code + "; actual " + error.Code); return; }
        catch (ShaderBuildException error) { Check("fog-reject-" + name, error.Diagnostic.Code == code, "Expected " + code + "; actual " + error.Diagnostic.Code); return; }
        throw new RenderContractException("VERIFY_FOG_REJECTION_" + name);
    }

    private static void VolumeFogCpu()
    {
        foreach (int steps in new[] { 8, 16 })
        {
            var g = new ShaderGraphBuilder(); var uv = g.Input<ShaderFloat2>("uv");
            var ray = VolumeFogShader.Ray(g, uv, g.SampleDepth(g.Depth2D("sceneDepth"), uv), g.Constant(0f), g.Constant(5f));
            var density = g.Constant(.12f); var radiance = g.Constant(FogRadiance, ShaderSemantic.LinearColor);
            var fog = VolumeFogShader.Integrate(g, ray, _ => new(density, radiance), steps);
            var program = g.Build("fogCpu", fog.Record); var generated = ComputeShaderAuthoring.Generate(program);
            Check("fog-cpu-typed-generate-" + steps, generated.Success && program.OutputSemantic == ShaderSemantic.None
                && generated.Manifest!.BindingAbi == ComputeShaderAuthoring.ViewBindingAbi && program.Nodes.Length < ShaderGraphBuilder.MaximumNodes,
                "Existing coordinate Compute ABI; typed finite unroll Nodes=" + program.Nodes.Length + "; Native=" + program.NativeFunctions.Length);
        }
        VolumeFogReject("steps-zero", () => VolumeFogShader.ValidateSteps(0), "VOLUME_FOG_STEPS");
        VolumeFogReject("steps-over", () => VolumeFogShader.ValidateSteps(17), "VOLUME_FOG_STEPS");
        VolumeFogReject("steps-unsupported", () => VolumeFogShader.ValidateSteps(9), "VOLUME_FOG_STEPS");
        var first = new ShaderGraphBuilder();
        var foreign = new ShaderVolumeFogRay(first.Constant(Vector3.Zero, ShaderSemantic.WorldPosition),
            first.Constant(-Vector3.UnitZ, ShaderSemantic.WorldDirection), first.Constant(5f));
        var second = new ShaderGraphBuilder();
        VolumeFogReject("graph-owner", () => VolumeFogShader.Integrate(second, foreign,
            _ => new(second.Constant(.1f), second.Constant(FogRadiance, ShaderSemantic.LinearColor))), "SHADER_GRAPH_OWNER");
        var wrong = new ShaderGraphBuilder();
        VolumeFogReject("radiance-semantic", () => VolumeFogShader.LinearRadiance(wrong, wrong.Constant(FogRadiance, ShaderSemantic.LinearColor)), "SHADER_NATIVE_SIGNATURE");
    }

    private static RenderSceneFrame VolumeFogScene(string hash, bool perspective)
    {
        var original = Input(hash); var b = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad", 0));
        b.AddMaterial(original.Scene.Materials[0] with { Id = "paint", ProgramBinding = null, Metallic = 0, Roughness = .6f });
        b.AddInstance("plane", "quad", "paint", Matrix4x4.CreateScale(1.4f, 1.8f, 1) * Matrix4x4.CreateTranslation(-.6f, 0, 0), 1, false);
        b.AddInstance("near", "quad", "paint", Matrix4x4.CreateScale(.65f, 1, 1) * Matrix4x4.CreateTranslation(.5f, 0, .4f), 2, false);
        return b.AddCamera("view", SfxCamera(perspective) with { Ambient = 0, LightIntensity = 0 }).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }

    private static RenderColor VolumeFogCompose(RenderAuthoringComposer c, bool deferred, VolumeFogOptions options,
        Action<VolumeFogComposition> capture, bool height = false, bool invalid = false, bool history = false)
    {
        IRenderScreenOutputs source;
        if (deferred)
        {
            var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
            source = c.Deferred("geometry", "world", "view", lighting.BuildRadiance("fogEmission",
                lighting.Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor)), 256L * 1024 * 1024);
        }
        else source = c.Forward("scene", "world", "view");
        // A separate public same-View witness is read only by this test, never by ordinary display.
        var depth = new RenderShaderBuilder(RenderShaderKind.Compute); var g = depth.Graph; var uv = g.Input<ShaderFloat2>("uv");
        var depthRecord = c.Resources.StorageBuffer("depth-witness", RenderBufferExtent.Render);
        c.Compute("depth-witness", depthRecord, depth.Build("fogDepthWitness", g.Compose(
            g.Broadcast(g.SampleDepth(depth.Depth("sceneDepth", source.Depth), uv)), g.Constant(1f))));
        VolumeFogMediumBuilder? medium = null;
        if (height || invalid)
            medium = shader =>
            {
                var density = shader.Uniform("customDensity", invalid ? -1f : .12f);
                var radiance = VolumeFogShader.LinearRadiance(shader.Graph, shader.Uniform("customRadiance", FogRadiance).Expression);
                var baseHeight = shader.Graph.Constant(0f); var falloff = shader.Graph.Constant(.6f);
                return point => new(height ? VolumeFogShader.HeightExtinction(shader.Graph, point.WorldPosition,
                    density.Expression, baseHeight, falloff) : density.Expression, radiance);
            };
        var fog = VolumeFogAuthoring.Build(c, source, "fog", options, medium); capture(fog);
        RenderColor output = fog.Output;
        if (history)
        {
            var h = c.Resources.History("fog-trail"); var b = new RenderShaderBuilder(); var cg = b.Graph; var huv = cg.Input<ShaderFloat2>("uv");
            output = c.Color("fog-trail", output, b.Build("fogHistory", cg.Lerp(cg.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor),
                cg.Sample(b.History("previous", h, TextureFilter.Nearest), huv, cg.Constant(0f)), cg.Constant(.25f))));
            c.Resources.StoreHistory(h, output);
        }
        return output;
    }

    private static void VolumeFogTeardowns(RenderAuthoringApplyResult applied, PipelineReport report)
    {
        if (applied.Application?.PreviousTeardown is { } old) report.Teardowns.Add(old);
        if (applied.Application?.CandidateTeardown is { } failed) report.Teardowns.Add(failed);
    }

    private static void VolumeFogGpu(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var material = cooker.CookMaterial(DeferredSurface()).Package;
        var paths = DeferredPaths(shaders, material); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(FogWidth, FogHeight, FogWidth, FogHeight); var job = new RenderAuthoringJob(cooker);
        byte[]? saved = null, expectedColor = null, expectedRecord = null;
        var sourceRecords = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (bool deferred in new[] { false, true })
        {
            using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
            var profile = deferred ? FogDeferredProfile : RenderTargetProfile.WindowsLight;
            foreach (bool perspective in new[] { false, true }) foreach (int steps in new[] { 8, 16 })
            {
                string mode = (deferred ? "deferred" : "forward") + "-" + (perspective ? "perspective" : "ortho") + "-" + steps;
                var scene = VolumeFogScene(report.BuildHash, perspective); var input = scene.ToForwardFrameInput();
                var options = new VolumeFogOptions { Steps = steps, MaxDistance = 5, Extinction = .12f, ScatteringRadiance = FogRadiance };
                VolumeFogComposition? fog = null;
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => VolumeFogCompose(c, deferred, options, f => fog = f), profile);
                VolumeFogTeardowns(applied, report);
                Check("fog-public-apply-" + mode, applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "The same public recipe accepts either source.");
                var declaration = fog!; var original = declaration.IntegratePass.Definition;
                Check("fog-actual-node-budget-" + mode, original.Program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes
                    && declaration.CompositePass.Definition.Program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes,
                    "Actual Program Nodes=" + original.Program.Nodes.Length + "; Composite=" + declaration.CompositePass.Definition.Program.Nodes.Length);
                var frame = session.Capture(input);
                VolumeFogOracle("fog-independent-" + mode, session, input.Scene.Camera, declaration, options);
                string comparisonKey = perspective + "-" + steps;
                var sourceRecord = session.ReadPipelineTensor(declaration.Record.ResourceId);
                if (!deferred) sourceRecords.Add(comparisonKey, sourceRecord);
                else Check("fog-forward-deferred-same-recipe-" + comparisonKey,
                    sourceRecord.Zip(sourceRecords[comparisonKey], (a, b) => MathF.Abs(a - b)).Max() < 3e-5f,
                    "The same public point callback, Depth contract and integration produce equivalent scattering/transmission from either geometry source.");
                Check("fog-real-compute-" + mode, frame.Graph.Passes.Any(p => p.Id == declaration.IntegratePass.Id)
                    && frame.Graph.Passes.Any(p => p.Id == declaration.CompositePass.Id)
                    && (!deferred || frame.Graph.Passes.Any(p => p.Id == "gbuffer-geometry-raster")),
                    "Declared producer and consumer appear in the executed GPU graph.");
                foreach (float density in new[] { 0f, 1e-8f, 100f })
                {
                    int cooked = cooker.CookCount; long created = session.Resources().Created;
                    job.SetParameters(session, session.Revision, declaration.IntegratePass.Id,
                        original.WithParameter(declaration.Extinction!, density));
                    _ = session.Capture(input);
                    VolumeFogOracle("fog-density-" + density.ToString("R", CultureInfo.InvariantCulture) + "-" + mode,
                        session, input.Scene.Camera, declaration, options with { Extinction = density });
                    Check("fog-value-no-cook-" + density.ToString("R", CultureInfo.InvariantCulture) + "-" + mode,
                        cooker.CookCount == cooked && session.Resources().Created == created,
                        "Same IR/ABI and existing native resources for zero/small/high optical depth.");
                }
                job.SetParameters(session, session.Revision, declaration.IntegratePass.Id,
                    original.WithParameter(declaration.ScatteringRadiance!, Vector3.Zero));
                _ = session.Capture(input);
                VolumeFogOracle("fog-pure-absorption-" + mode, session, input.Scene.Camera, declaration,
                    options with { ScatteringRadiance = Vector3.Zero });
                float start = perspective ? .995f : .5f;
                job.SetParameters(session, session.Revision, declaration.IntegratePass.Id,
                    original.WithParameter(declaration.StartDeviceDepth, start));
                _ = session.Capture(input);
                VolumeFogOracle("fog-start-after-foreground-" + mode, session, input.Scene.Camera, declaration,
                    options with { StartDeviceDepth = start });
                job.SetParameters(session, session.Revision, declaration.IntegratePass.Id, original);
                var draw = session.Draw(input);
                Check("fog-zero-image-transfer-" + mode, draw.ColorRgba.Length == 0
                    && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Display remains GPU-only; diagnostic reads occur outside this observation.");
                var held = session.ReadPipelineTensor(declaration.Record.ResourceId);
                Check("fog-held-tensor-copy-" + mode, session.ReadPipelineTensor(declaration.Record.ResourceId).SequenceEqual(held),
                    "Repeated inspection of the retained result is stable and does not draw.");

                if (deferred && perspective && steps == 16)
                {
                    VolumeFogComposition? height = null;
                    var heightApply = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        c => VolumeFogCompose(c, true, options, f => height = f, height: true), profile);
                    VolumeFogTeardowns(heightApply, report);
                    Check("fog-world-height-callback", heightApply.Applied, heightApply.Diagnostics.FirstOrDefault()?.Code ?? "Shared declared Uniforms and point-world callback.");
                    var heightFrame = session.Capture(input);
                    VolumeFogOracle("fog-height-independent-midpoint", session, input.Scene.Camera, height!, options, height: true);
                    saved = job.SaveCurrent(session); expectedColor = heightFrame.ColorRgba;
                    expectedRecord = MemoryMarshal.AsBytes(session.ReadPipelineTensor(height!.Record.ResourceId).AsSpan()).ToArray();
                    File.WriteAllBytes(Path.Combine(output, "volume-fog.dpv"), saved);
                    File.WriteAllBytes(Path.Combine(output, "fog-record.f32"), expectedRecord);
                    File.WriteAllBytes(Path.Combine(output, "color.rgba"), expectedColor);
                    PngCapture.Write(Path.Combine(output, "volume-fog.png"), expectedColor, FogWidth, FogHeight);
                    Check("fog-owned-current-repeat", job.SaveCurrent(session).SequenceEqual(saved), "Repeated current owned products and values are deterministic.");
                    using (var cold = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                    {
                        var coldFrame = cold.CaptureComposition(scene, "world");
                        Check("fog-owned-cold-exact", coldFrame.ColorRgba.SequenceEqual(expectedColor)
                            && MemoryMarshal.AsBytes(cold.ReadPipelineTensor(height.Record.ResourceId).AsSpan()).SequenceEqual(expectedRecord),
                            "Owned Cook products and values reproduce both final color and numerical scattering/transmission.");
                        cold.Dispose(); report.Teardowns.Add(cold.Resources());
                    }
                    report.Captures.Add(new("volume-fog", FogWidth, FogHeight, FogWidth, FogHeight, Hash(expectedColor),
                        settings, input.Binding, heightFrame.Graph, heightFrame.PassTimings, heightFrame.ExecutedBarriers,
                        heightFrame.GpuTimestamps, heightFrame.Resources));
                    var warm = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        c => VolumeFogCompose(c, true, options, _ => { }, history: true), profile);
                    VolumeFogTeardowns(warm, report); Check("fog-history-public-apply", warm.Applied, warm.Diagnostics.FirstOrDefault()?.Code ?? "History is an explicit author Color consumer.");
                    _ = session.Capture(input); var historyBefore = session.InspectColorHistory().Single();
                    var historyPixels = session.ReadColorHistory("fog-trail"); var revision = session.Revision;
                    var heldRecord = session.ReadPipelineTensor("user-buffer-fog-record");
                    Check("fog-tensor-inspect-nonadvance", session.ReadPipelineTensor("user-buffer-fog-record").SequenceEqual(heldRecord)
                        && session.InspectColorHistory().Single() == historyBefore,
                        "Inspecting retained scattering and transmission does not advance the completed-frame History.");
                    var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                        c => VolumeFogCompose(c, true, options, _ => { }, invalid: true, history: true), profile);
                    VolumeFogTeardowns(invalid, report);
                    Check("fog-invalid-retains-renderer-history", !invalid.Applied && session.Revision == revision
                        && session.InspectColorHistory().Single() == historyBefore
                        && session.ReadColorHistory("fog-trail").SequenceEqual(historyPixels)
                        && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 },
                        "A negative custom density fails GPU validation and keeps accepted Revision and warm History.");
                    Check("fog-invalid-repair-path", invalid.Diagnostics.Single().Code == "COLOR_PASS_NONFINITE_RESULT"
                        && invalid.Diagnostics.Single().ConnectionPath.Contains("resource:user-buffer-fog-record"),
                        "The diagnostic names the actual numerical Fog producer and retained typed resource.");
                    var badOptions = job.Build(c => VolumeFogCompose(c, true, options with { Steps = 17 }, _ => { }), profile,
                        session.Capabilities, defaultSurface: DeferredSurface());
                    Check("fog-bad-step-before-gpu", !badOptions.Succeeded && badOptions.Diagnostics.Single().Code == "VOLUME_FOG_STEPS", "Unsupported quality is rejected explicitly.");
                    // Pure declared Color passes consume capacity without additional Shader Cook work.
                    var capacity = job.Build(c =>
                    {
                        var source = c.Forward("scene", "world", "view"); var last = source.Color;
                        for (int i = 0; i < 14; i++) last = c.Resources.Bloom("occupied-" + i, last);
                        return VolumeFogAuthoring.Build(c, source, last, "capacity-fog", options).Output;
                    }, RenderTargetProfile.WindowsStandard, session.Capabilities);
                    Check("fog-capacity-explicit", !capacity.Succeeded && capacity.Diagnostics.Single().Code == "VOLUME_FOG_PASS_BUDGET"
                        && capacity.Diagnostics.Single().Expected is not null && capacity.Diagnostics.Single().Actual is not null,
                        "Fog and reserved Tone capacity report the occupied counts before Cook, without effect removal.");
                }
            }
            session.Dispose(); report.Teardowns.Add(session.Resources());
        }
        if (saved is null || expectedColor is null || expectedRecord is null) throw new RenderContractException("VERIFY_FOG_OWNED_MISSING");
        VolumeFogChild(output, report.BuildHash, expectedColor, expectedRecord, report);
        Check("fog-native-resources-returned", report.Teardowns.All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed),
            "All previous/accepted/rejected/cold/other-PID producers release tracked native resources.");
    }

    private static void VolumeFogOracle(string name, PipelineDevelopmentSession session, ForwardCamera camera,
        VolumeFogComposition fog, VolumeFogOptions options, bool height = false)
    {
        var depth = session.ReadPipelineTensor("user-buffer-depth-witness"); var actual = session.ReadPipelineTensor(fog.Record.ResourceId);
        var input = session.ReadPipelineTensor("extracted"); var composite = session.ReadPipelineTensor(fog.Output.ResourceId);
        if (!Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new RenderContractException("VERIFY_FOG_CAMERA_INVERSE");
        double maximum = 0, compositeMaximum = 0, smallTauRelative = 0; int foreground = 0, background = 0, zeroLength = 0;
        for (int y = 0; y < FogHeight; y++) for (int x = 0; x < FogWidth; x++)
        {
            int offset = (y * FogWidth + x) * 4; float z = depth[offset];
            var origin = VolumeFogUnproject(inverse, x, y, options.StartDeviceDepth);
            var direction = camera.Orthographic ? Vector3.Normalize(-camera.ViewDirection) : Vector3.Normalize(origin - camera.Eye);
            double distance;
            if (z == 1) { distance = options.MaxDistance; background++; }
            else
            {
                foreground++;
                var endpoint = VolumeFogUnproject(inverse, x, y, z);
                distance = z <= options.StartDeviceDepth ? 0 : Math.Min(Vector3.Dot(endpoint - origin, direction), options.MaxDistance);
                if (distance == 0) zeroLength++;
            }
            double transmission = 1, red = 0, green = 0, blue = 0;
            if (!height)
            {
                transmission = Math.Exp(-options.Extinction * distance);
                double opacity = 1 - transmission;
                red = options.ScatteringRadiance.X * opacity; green = options.ScatteringRadiance.Y * opacity; blue = options.ScatteringRadiance.Z * opacity;
            }
            else for (int step = 0; step < options.Steps; step++)
            {
                double ds = distance / options.Steps; double t = (step + .5) * ds;
                double heightPosition = origin.Y + direction.Y * t;
                double density = .12 * Math.Exp(-Math.Max(heightPosition, 0) * .6);
                double attenuation = Math.Exp(-density * ds), opacity = 1 - attenuation;
                red += transmission * opacity * FogRadiance.X; green += transmission * opacity * FogRadiance.Y; blue += transmission * opacity * FogRadiance.Z;
                transmission *= attenuation;
            }
            double[] expected = [red, green, blue, transmission];
            for (int channel = 0; channel < 4; channel++) maximum = Math.Max(maximum, Math.Abs(actual[offset + channel] - expected[channel]));
            if (!height && options.Extinction is > 0 and < 1e-6f && red > 0)
                smallTauRelative = Math.Max(smallTauRelative, Math.Abs(actual[offset] / red - 1));
            for (int channel = 0; channel < 3; channel++) compositeMaximum = Math.Max(compositeMaximum,
                Math.Abs(composite[offset + channel] - (input[offset + channel] * expected[3] + expected[channel])));
            compositeMaximum = Math.Max(compositeMaximum, Math.Abs(composite[offset + 3] - input[offset + 3]));
        }
        Check(name, foreground > 20 && background > 100 && actual.All(float.IsFinite)
            && maximum < 3e-5 && compositeMaximum < 3e-5 && actual.Where((_, i) => i % 4 == 3).All(t => t >= 0 && t <= 1),
            "Independent double " + (height ? "midpoint height medium" : "analytic Beer-Lambert") + "; Record max="
            + maximum.ToString("R", CultureInfo.InvariantCulture) + "; Composite max=" + compositeMaximum.ToString("R", CultureInfo.InvariantCulture)
            + "; foreground=" + foreground + "; background=" + background + "; foreground before start=" + zeroLength);
        if (options.StartDeviceDepth > 0) Check(name + "-foreground-clipped", zeroLength == foreground,
            "Foreground before the declared start plane contributes L0/T1 while background keeps its explicit world max distance.");
        if (!height && options.Extinction is > 0 and < 1e-6f && options.ScatteringRadiance.X > 0)
            Check(name + "-small-tau-preserved", smallTauRelative < .002,
                "Small opacity remains nonzero instead of disappearing through cancellation; max relative RGB error=" + smallTauRelative.ToString("R", CultureInfo.InvariantCulture));
    }

    private static Vector3 VolumeFogUnproject(Matrix4x4 inverse, int x, int y, float depth)
    {
        // Independent row-vector arithmetic, not RenderViewInputs.Sample or the Fog helper.
        double nx = 2.0 * (x + .5) / FogWidth - 1, ny = 2.0 * (y + .5) / FogHeight - 1;
        double w = nx * inverse.M14 + ny * inverse.M24 + depth * inverse.M34 + inverse.M44;
        return new((float)((nx * inverse.M11 + ny * inverse.M21 + depth * inverse.M31 + inverse.M41) / w),
            (float)((nx * inverse.M12 + ny * inverse.M22 + depth * inverse.M32 + inverse.M42) / w),
            (float)((nx * inverse.M13 + ny * inverse.M23 + depth * inverse.M33 + inverse.M43) / w));
    }

    private static void VolumeFogChild(string output, string hash, byte[] color, byte[] record, PipelineReport report)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        if (RuntimeFeature.IsDynamicCodeSupported) start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll"));
        foreach (string argument in new[] { "volume-fog-restore", "--payload", Path.Combine(output, "volume-fog.dpv"),
            "--output", Path.Combine(output, "restored"), "--build-hash", hash }) start.ArgumentList.Add(argument);
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
        if (!child.WaitForExit(60000)) { child.Kill(entireProcessTree: true); throw new RenderContractException("VERIFY_FOG_CHILD_TIMEOUT"); }
        File.WriteAllText(Path.Combine(output, "child.stdout.log"), stdout.GetAwaiter().GetResult());
        File.WriteAllText(Path.Combine(output, "child.stderr.log"), stderr.GetAwaiter().GetResult());
        Check("fog-owned-other-pid-exact", child.Id != Environment.ProcessId && child.ExitCode == 0
            && File.ReadAllBytes(Path.Combine(output, "restored", "color.rgba")).SequenceEqual(color)
            && File.ReadAllBytes(Path.Combine(output, "restored", "fog-record.f32")).SequenceEqual(record),
            "A separate process restores the complete owned graph with no Cook/source-path/CLR callback or GPU pixel checkpoint.");
        var resources = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(output, "restored", "resources.json")), PipelineJson.Default.ForwardNativeResources)!;
        report.Teardowns.Add(resources);
    }

    private static int VolumeFogRestore(string[] args)
    {
        if (args.Length != 6 || args[0] != "--payload" || args[2] != "--output" || args[4] != "--build-hash") return 2;
        try
        {
            string output = Path.GetFullPath(args[3]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
            using var renderer = DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();
            var capture = renderer.CaptureComposition(VolumeFogScene(args[5], true), "world");
            File.WriteAllBytes(Path.Combine(output, "color.rgba"), capture.ColorRgba);
            File.WriteAllBytes(Path.Combine(output, "fog-record.f32"), MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-fog-record").AsSpan()).ToArray());
            renderer.Dispose(); var resources = renderer.Resources();
            File.WriteAllText(Path.Combine(output, "resources.json"), JsonSerializer.Serialize(resources, PipelineJson.Default.ForwardNativeResources));
            return resources.Live == 0 && resources.AllocationBytes == 0 && resources.Created == resources.Destroyed ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
