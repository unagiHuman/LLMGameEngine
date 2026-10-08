using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class GgxRecipe
    {
        public RenderDeferredOutputs Source = null!;
        public ScreenReflectionCompositionPlan Reflection = null!;
        public RenderStorageBuffer? Kernel;
        public RenderShaderDefinition Composite = null!;
        public RenderShaderParameter<ShaderFloat> Mode = null!;
    }
    private static readonly Vector3 GgxKernelView = Vector3.Normalize(new Vector3(.3f, 0, 1));
    private static readonly (float Roughness, Vector2 Xi)[] GgxKernelCases = [(.1f, new(.25f, .125f)), (.4f, new(.25f, .125f)), (.4f, new(.75f, .625f)), (1f, new(.75f, .625f))];
    private static RenderShaderDefinition GgxMirrorSurface()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material);
        return b.BuildSurface("ggxMixedMirror", b.MaterialSurface() with
        {
            Roughness = b.Uniform("ggxRoughness", .4f).Expression,
            Emission = b.Graph.Constant(new Vector3(.08f, .03f, .01f), ShaderSemantic.LinearColor)
        });
    }
    private static RenderShaderDefinition GgxRoomSurface()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var g = b.Graph;
        g.RegisterNative(new("ggxFixtureStripes", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "rgb*(0.15+0.85*step(0.5,frac((p.x+p.z)*3.0)))", [ShaderStage.Fragment], []));
        return b.BuildSurface("ggxStripedRoom", b.MaterialSurface() with { Emission = g.Call<ShaderFloat3>("ggxFixtureStripes", null,
            ShaderValue.From(g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition)), ShaderValue.From(b.Uniform("radiance", Vector3.Zero, ShaderSemantic.LinearColor).Expression)) });
    }
    private static RenderSceneFrame GgxScene(string hash, float roughness, int camera = 0)
    {
        var input = LightingAuthoringScene(hash, camera).ToForwardFrameInput(); var room = GgxRoomSurface(); var builder = new RenderSceneBuilder();
        foreach (var mesh in input.Scene.Meshes) builder.AddMesh(mesh);
        foreach (var material in input.Scene.Materials) builder.AddMaterial(material.Id == "mirror" ? material with { Roughness = Math.Max(.045f, roughness),
            ProgramBinding = GgxMirrorSurface().MaterialBinding("mirror").WithUniforms(new Dictionary<string, float[]> { ["ggxRoughness"] = [roughness] }) }
            : material with { ProgramBinding = room.MaterialBinding("room").WithUniforms(material.ProgramBinding!.Uniforms) });
        foreach (var instance in input.Scene.Instances) builder.AddInstance(instance.SourceEntityId, input.Scene.Meshes[instance.MeshIndex].Id,
            input.Scene.Materials[instance.MaterialIndex].Id, instance.World, instance.ObjectId, false);
        return builder.AddCamera("view", input.Scene.Camera).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static RenderColor GgxCompose(RenderAuthoringComposer c, StaticProbeAsset asset, GgxRecipe r, long storageBudget = 64L * 1024 * 1024,
        long deferredBudget = 64L * 1024 * 1024, bool kernel = true)
    {
        c.Material("mirror", GgxMirrorSurface()); c.Material("room", GgxRoomSurface());
        r.Source = c.Deferred("geometry", "world", "view", LightingAuthoringOutput(asset, "total"), deferredBudget, outputs:
            new Dictionary<string, RenderGBufferLightingDefinition> { ["base"] = LightingAuthoringOutput(asset, "base"), ["specular"] = LightingAuthoringOutput(asset, "specular"), ["response"] = LightingAuthoringOutput(asset, "response") },
            guideStorage: RenderDeferredGuideStorage.GBufferImage);
        r.Reflection = ScreenReflectionAuthoring.Build(c, r.Source, "ggx", new(storageBudget)
        { Filter = ScreenReflectionFilterMode.Ggx, Temporal = false, MaxRoughness = .8f });
        if (kernel)
        {
            r.Kernel = c.Resources.StorageBuffer("ggx-kernel", new(4, 1)); var k = new RenderShaderBuilder(RenderShaderKind.Compute); var kg = k.Graph;
            kg.RegisterNative(new("ggxFixtureSampleRecord", ShaderValueType.Float4, ShaderSemantic.None,
                [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("weight", ShaderValueType.Float)], "float4(ray,weight)", [ShaderStage.Compute], []));
            kg.RegisterNative(new("ggxFixtureSlot", ShaderValueType.Bool, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("slot", ShaderValueType.Float)], "floor(uv.x*4)==slot", [ShaderStage.Compute], []));
            var result = kg.Constant(Vector4.Zero); var uv = kg.Input<ShaderFloat2>("uv");
            for (int i = 0; i < GgxKernelCases.Length; i++)
            {
                var sample = ReflectionSignalFilter.GgxSample(kg, kg.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), kg.Constant(GgxKernelView, ShaderSemantic.WorldDirection), kg.Constant(GgxKernelCases[i].Roughness), GgxKernelCases[i].Xi);
                result = kg.Select(kg.Call<ShaderBool>("ggxFixtureSlot", null, ShaderValue.From(uv), ShaderValue.From(kg.Constant((float)i))),
                    kg.Call<ShaderFloat4>("ggxFixtureSampleRecord", null, ShaderValue.From(sample.Direction), ShaderValue.From(sample.Weight)), result);
            }
            c.Compute("ggx-kernel", r.Kernel, k.Build("ggxKernel", result));
        }
        var b = new RenderShaderBuilder(); var g = b.Graph; var u = g.Input<ShaderFloat2>("uv"); r.Mode = b.Uniform("filtered", 1f);
        g.RegisterNative(new("ggxFixtureAlpha", ShaderValueType.Float, ShaderSemantic.None, [new("record", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "record.w", [ShaderStage.Compute], []));
        var raw = g.Sample(b.Color("raw", r.Reflection.Raw, TextureFilter.Nearest), u, g.Constant(0f));
        var filtered = g.Sample(b.Color("filteredSignal", r.Reflection.Resolved, TextureFilter.Nearest), u, g.Constant(0f));
        var record = g.Select(g.Less(g.Constant(.5f), r.Mode.Expression), filtered, raw); var alpha = g.Call<ShaderFloat>("ggxFixtureAlpha", null, ShaderValue.From(record));
        var signal = new ShaderScreenReflection(g.Rgb(record), g.Less(g.Constant(0f), alpha), alpha, g.Constant(Vector2.Zero), g.Constant(0f));
        var response = g.Rgb(g.Sample(b.Color("response", r.Source.Lighting["response"], TextureFilter.Nearest), u, g.Constant(0f)));
        var probe = g.Rgb(g.Sample(b.Color("probe", r.Source.Lighting["specular"], TextureFilter.Nearest), u, g.Constant(0f)));
        var blended = ScreenReflectionComposition.BlendShaded(g, signal, g.Multiply(signal.Radiance, response), probe, alpha);
        r.Composite = b.Build("ggxComposite", g.Compose(g.Add(g.Rgb(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), blended.Radiance), g.Constant(1f)));
        return c.Color("ggx-composite", r.Source.Lighting["base"], r.Composite);
    }
    private static void ScreenReflectionGgxCpu()
    {
        Check("ggx-default-opt-in", new ScreenReflectionOptions(1).Filter == ScreenReflectionFilterMode.Bilateral, "Existing recipes retain the Bilateral default.");
        foreach (int samples in new[] { 8, 16 })
        {
            var g = new ShaderGraphBuilder(); var program = g.Build("ggxPublic", ReflectionSignalFilter.Ggx(g, g.ColorBuffer("signal"), g.ColorBuffer("source"), g.Roughness2D("roughness"),
                g.StorageBuffer("guide"), g.StorageBuffer("identity"), g.StorageBuffer("hits"), g.Constant(.25f), g.Constant(.8f), g.Constant(32f), samples));
            Check("ggx-public-ir-" + samples, ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson && ColorShaderAuthoring.Generate(program).Success
                && program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions,
                "Public sampled filter roundtrips and lowers within existing IR limits; nodes=" + program.Nodes.Length + "; functions=" + program.NativeFunctions.Length);
        }
        GgxReject("ggx-sample-domain", "SCREEN_GGX_SAMPLE", () => { var g = new ShaderGraphBuilder(); ReflectionSignalFilter.GgxSample(g, g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Constant(Vector3.UnitZ, ShaderSemantic.WorldDirection), g.Constant(.4f), new(1, 0)); });
        foreach (float roughness in new[] { .02f, .4f })
        {
            double spread = 0, weight = 0;
            var reflected = new Vector3(-GgxKernelView.X, -GgxKernelView.Y, GgxKernelView.Z);
            for (int i = 0; i < 16; i++) { var xi = new Vector2((i + .5f) / 16, GgxRadicalInverse(i)); var sample = GgxReference(roughness, xi); spread += sample.W * (1 - Vector3.Dot(reflected, new(sample.X, sample.Y, sample.Z))); weight += sample.W; }
            Check("ggx-reference-finite-" + roughness, double.IsFinite(spread) && weight > 0, "Independent GGX/Smith CPU hemisphere weights are finite and normalizable.");
            if (roughness == .02f) GgxSmoothSpread = spread / weight; else Check("ggx-reference-broadening", spread / weight > GgxSmoothSpread * 10, "Roughness expands the weighted reflected angular support, independently of source gates.");
        }
    }
    private static double GgxSmoothSpread;
    private static float GgxRadicalInverse(int index)
    { float value = 0, scale = .5f; for (int bits = index; bits > 0; bits >>= 1) { value += (bits & 1) * scale; scale *= .5f; } return value; }
    private static Vector4 GgxReference(float roughness, Vector2 xi)
    {
        double a = Math.Max((double)roughness * roughness, .0004), azimuth = 2 * Math.PI * xi.Y;
        double cos = Math.Sqrt((1 - xi.X) / (1 + (a * a - 1) * xi.X)), sin = Math.Sqrt(1 - cos * cos);
        // UnitZ's public tangent convention is UnitX; calculate all scalar math in double.
        var h = new Vector3((float)(Math.Cos(azimuth) * sin), (float)(Math.Sin(azimuth) * sin), (float)cos);
        var ray = 2 * Vector3.Dot(GgxKernelView, h) * h - GgxKernelView;
        double Smith(double c) => c > 0 ? 2 * c / (c + Math.Sqrt(a * a + (1 - a * a) * c * c)) : 0;
        double nv = GgxKernelView.Z, nl = ray.Z, vh = Vector3.Dot(GgxKernelView, h), nh = h.Z;
        double w = nv > .00001 && nl > 0 && vh > 0 && nh > 0 ? Smith(nv) * Smith(nl) * vh / (nv * nh) : 0;
        return new(ray, (float)w);
    }
    private static void GgxReject(string name, string code, Action action)
    {
        try { action(); }
        catch (RenderContractException e) { Check(name, e.Code.StartsWith(code, StringComparison.Ordinal), e.Code); return; }
        catch (ShaderBuildException e) { Check(name, e.Diagnostic.Code == code, e.Diagnostic.Code); return; }
        throw new RenderContractException("VERIFY_" + name);
    }
    private static int ScreenReflectionGgxRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++) if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders" or "--probe") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 4 || Directory.Exists(options["--output"]) || File.Exists(options["--output"])) return 2;
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var views = new List<Dictionary<string, object>>(); var wall = new List<double>(); var timings = new List<ForwardPassTiming[]>(); long peak = 0, dedicated = 0, numeric = 0; int dpvBytes = 0;
        try
        {
            ScreenReflectionGgxCpu(); var asset = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"]));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker); string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight); byte[] displayOwned = [];
            using (var session = job.CreateSession(paths, settings, effects))
            {
                try
                {
                    report.Device = session.DeviceInfo; var r = new GgxRecipe(); var scene = GgxScene(report.BuildHash, .02f);
                    LightingResidualApply("ggx-public-apply", job.TryApply(session, session.Revision, scene, "world", settings, effects, c => GgxCompose(c, asset, r), RenderTargetProfile.WindowsDeferred), report);
                    foreach (float roughness in new[] { .02f, .4f })
                    {
                        scene = GgxScene(report.BuildHash, roughness); var frame = session.Capture(scene.ToForwardFrameInput());
                        var raw = session.ReadPipelineTensor(r.Reflection.Raw.ResourceId); var filtered = session.ReadPipelineTensor(r.Reflection.Filtered.ResourceId);
                        var hits = session.ReadPipelineTensor(r.Reflection.Hits!.ResourceId); var ids = session.ReadPipelineTensor(r.Reflection.Identity.ResourceId);
                        var basis = session.ReadPipelineTensor(r.Source.Lighting["base"].ResourceId); var probe = session.ReadPipelineTensor(r.Source.Lighting["specular"].ResourceId);
                        var response = session.ReadPipelineTensor(r.Source.Lighting["response"].ResourceId); var mixed = session.ReadPipelineTensor("user-color-ggx-composite");
                        int mirror = 0, hit = 0, changed = 0, faded = 0, miss = 0; double blendError = 0; bool valid = true, smooth = true;
                        for (int p = 0; p < mixed.Length; p += 4)
                        {
                            float confidence = filtered[p + 3]; valid &= float.IsFinite(confidence) && confidence >= 0 && confidence <= raw[p + 3] + .000002f;
                            for (int ch = 0; ch < 3; ch++) { valid &= float.IsFinite(filtered[p + ch]); blendError = Math.Max(blendError, Math.Abs(mixed[p + ch] - (basis[p + ch] + filtered[p + ch] * response[p + ch] * confidence + probe[p + ch] * (1 - confidence)))); }
                            if (raw[p + 3] == 0 || hits[p + 2] == 0) valid &= filtered[p] == 0 && filtered[p + 1] == 0 && filtered[p + 2] == 0 && filtered[p + 3] == 0;
                            if (ids[p] != 1 || ids[p + 1] != 32769 || ids[p + 3] != 1) continue;
                            mirror++; if (hits[p + 2] > 0 && raw[p + 3] > 0) { hit++; if (roughness == .02f) smooth &= raw.AsSpan(p, 4).SequenceEqual(filtered.AsSpan(p, 4));
                                if (confidence < raw[p + 3] - .00001f) faded++; if (confidence > 0 && Vector3.Distance(new(raw[p], raw[p + 1], raw[p + 2]), new(filtered[p], filtered[p + 1], filtered[p + 2])) > .0001f) changed++; } else miss++;
                        }
                        Check("ggx-signal-contract-" + roughness, valid && mirror > 0 && hit > 0 && miss > 0, "Finite incident HDR, bounded non-increasing confidence, canonical current miss/zero-confidence, mixed material floor coverage.");
                        Check("ggx-probe-fallback-" + roughness, blendError < .00002, "Independent Base + confidence-weighted receiver response + Probe fallback agrees; max=" + blendError);
                        if (roughness == .02f) Check("ggx-smooth-exact", smooth, "Positive-confidence smooth floor hits retain the exact raw RGBA values.");
                        else Check("ggx-rough-gather", changed > 0 && faded > 0, "Rough floor gathers distinct same-object striped HDR; rejected directions lower confidence. changed=" + changed + "; faded=" + faded);
                        views.Add(new() { ["roughness"] = roughness, ["mirrorPixels"] = mirror, ["positiveConfidenceHits"] = hit, ["missOrZeroConfidence"] = miss, ["changedRgb"] = changed, ["confidenceReduced"] = faded, ["maximumBlendError"] = blendError });
                        PngCapture.Write(Path.Combine(output, "ggx-r" + roughness.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ".png"), frame.ColorRgba, HybridWidth, HybridHeight);
                    }
                    var kernel = session.ReadPipelineTensor(r.Kernel!.ResourceId); double kernelError = 0;
                    for (int i = 0; i < GgxKernelCases.Length; i++) { var expected = GgxReference(GgxKernelCases[i].Roughness, GgxKernelCases[i].Xi); kernelError = Math.Max(kernelError, Vector4.Distance(expected, new(kernel[i * 4], kernel[i * 4 + 1], kernel[i * 4 + 2], kernel[i * 4 + 3]))); }
                    Check("ggx-kernel-gpu-reference", kernelError < .00002, "Four public Direction/Smith-weight values match independent double CPU calculations; max=" + kernelError);
                    session.SetParameters(session.Revision, "user-ggx-composite", r.Composite.WithParameter(r.Mode, 0f));
                    var baseline = session.Capture(scene.ToForwardFrameInput()); PngCapture.Write(Path.Combine(output, "raw-r0.40.png"), baseline.ColorRgba, HybridWidth, HybridHeight);
                    session.SetParameters(session.Revision, "user-ggx-composite", r.Composite.WithParameter(r.Mode, 1f)); var accepted = session.Capture(scene.ToForwardFrameInput());
                    var pass = r.Reflection.Passes["filtered"]; long created = session.Resources().Created, cookCount = cooker.CookCount;
                    session.SetParameters(session.Revision, pass.Id, r.Reflection.WithGgxSettings(.25f, .8f, 8f)); _ = session.Capture(scene.ToForwardFrameInput());
                    Check("ggx-filter-values-no-cook", cooker.CookCount == cookCount && session.Resources().Created == created, "Bounded gather radius edits reuse Shader and native resources.");
                    session.SetParameters(session.Revision, pass.Id, pass.Definition); accepted = session.Capture(scene.ToForwardFrameInput()); long revision = session.Revision;
                    GgxReject("ggx-invalid-radius", "SCREEN_GGX_SETTINGS", () => r.Reflection.WithGgxSettings(.25f, .8f, 0f));
                    GgxReject("ggx-nonfinite-value", "AUTHORING_PARAMETER_NONFINITE", () => session.SetParameters(revision, pass.Id, pass.Definition.WithParameter(pass.Parameters["maxRadiusPixels"], float.NaN)));
                    var rejected = job.TryApply(session, revision, scene, "world", settings, effects, c => GgxCompose(c, asset, new(), 1), RenderTargetProfile.WindowsDeferred); LightingResidualTeardowns(rejected, report);
                    Check("ggx-budget-failure-old-kept", !rejected.Applied && rejected.Diagnostics.Any(d => d.Code.StartsWith("RENDER_BUFFER_MEMORY_BUDGET", StringComparison.Ordinal)) && session.Revision == revision
                        && session.Capture(scene.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(accepted.ColorRgba), "Insufficient explicit numerical budget preserves the accepted owner/revision/output.");
                    var saved = job.SaveCurrent(session); dpvBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "ggx.dpv"), saved); LightingResidualCold(saved, scene, accepted.ColorRgba, report, "ggx-owned-cold");
                    var beforeCameraGuide = session.ReadPipelineTensor(r.Reflection.Guide.ResourceId); scene = GgxScene(report.BuildHash, .4f, 1);
                    var moved = session.Capture(scene.ToForwardFrameInput()); Check("ggx-camera-current-guide", !beforeCameraGuide.SequenceEqual(session.ReadPipelineTensor(r.Reflection.Guide.ResourceId))
                        && r.Source.Lighting.Keys.All(id => session.InspectDeferredOutput(id).SourceDrawRevision == session.InspectDeferredGeometry().DrawRevision)
                        && session.Resources().Created == created && cooker.CookCount == cookCount, "Camera move updates current guide and all named lighting outputs without Cook/native creation.");
                    PngCapture.Write(Path.Combine(output, "ggx-camera1.png"), moved.ColorRgba, HybridWidth, HybridHeight);
                    _ = session.Draw(scene.ToForwardFrameInput()); Check("ggx-small-normal-transfer-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal draw transfers no pixels.");
                    var display = new GgxRecipe(); LightingResidualApply("ggx-display-owned", job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        c => GgxCompose(c, asset, display, 128L * 1024 * 1024, 256L * 1024 * 1024, kernel: false), RenderTargetProfile.WindowsDeferred), report);
                    displayOwned = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "display.dpv"), displayOwned);
                }
                finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            }
            var owned = DevelopmentPipelinePackage.Load(displayOwned);
            using (var renderer = owned.CreateGpuPresentationRenderer())
            {
                try
                {
                    var scene = GgxScene(report.BuildHash, .4f, 1); dedicated = owned.Deferred!.LogicalBytes(1920, 1080, includeSurfaceGuides: true); numeric = 3L * 1920 * 1080 * 16;
                    for (int i = 0; i < 6; i++) { var watch = Stopwatch.StartNew(); _ = renderer.DrawComposition(scene, "world"); watch.Stop(); if (i >= 2) wall.Add(watch.Elapsed.TotalMilliseconds); }
                    Check("ggx-1080-normal-transfer-zero", renderer.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal 1080p draw keeps image data on GPU; requested Capture is separate.");
                    var frame = renderer.CaptureComposition(scene, "world"); timings.Add(frame.PassTimings); peak = renderer.Resources().PeakAllocationBytes;
                    Check("ggx-1080-budget", frame.RenderWidth == 1920 && frame.RenderHeight == 1080 && dedicated <= 256L * 1024 * 1024 && numeric <= owned.ColorPipeline!.StorageBufferBudget, "Actual 1080p with three HDR outputs and shared Image guide; dedicated=" + dedicated + "; numeric=" + numeric);
                    Check("ggx-warm-filter-gpu-time", frame.PassTimings.Any(p => p.PassId == "user-ggx-filtered" && p.GpuMilliseconds is >= 0), "Warm requested Capture contains an explicit GGX filter GPU query, separate from Draw wall.");
                    PngCapture.Write(Path.Combine(output, "1080p.png"), frame.ColorRgba, 1920, 1080);
                }
                finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
            }
            Check("ggx-resources-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted, replaced, rejected and cold owners recover GPU resources."); report.Status = report.GpuStatus = "passed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        using (var stream = File.Create(Path.Combine(output, "summary.json"))) using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("scope", "One striped mixed-material Room, Camera0 roughness .02/.4 plus one Camera1 move, GGX8 with explicit Probe fallback. Same-object planar source gather; no new visibility trace or physical full-GGX quality certification. Frozen donor provenance is not re-certified.");
            json.WriteNumber("ownedDpvBytes", dpvBytes); json.WriteNumber("dedicated1080LogicalBytes", dedicated); json.WriteNumber("numeric1080LogicalBytes", numeric); json.WriteNumber("peak1080NativeBytes", peak);
            json.WriteStartArray("views"); foreach (var v in views) WriteMetric(json, v); json.WriteEndArray(); WriteNumbers(json, "normal1080DrawWallMs", wall); WriteGpu(json, "requestedCapturePostGpu", timings);
            WriteGpu(json, "warmCaptureFilterGpu", timings.Select(t => t.Where(p => p.PassId == "user-ggx-filtered").ToArray()).ToList());
            json.WriteString("timingScope", "Two warm and four normal 1080p Draw wall frames; one requested Capture Post GPU sample. Source GPU timing, physical Present, long-term 60FPS and other targets are separate."); json.WriteEndObject();
        }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
}
