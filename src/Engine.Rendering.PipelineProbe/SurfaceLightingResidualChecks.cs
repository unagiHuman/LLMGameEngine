using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class LightingResidualValue
    {
        public RenderGBufferLightingDefinition Definition = null!;
        public RenderShaderParameter<ShaderFloat> Gain = null!;
    }
    private sealed class LightingResidualRecipe
    {
        public RenderDeferredOutputs Source = null!;
        public RenderStorageBuffer Hits = null!;
        public RenderDirectionalShadow Shadow = null!;
        public LightingResidualValue Main = null!;
        public Dictionary<string, LightingResidualValue> Outputs = new(StringComparer.Ordinal);
        public bool IncludeUnused;
        public bool BufferGuides;
    }
    private static RenderLight LightingResidualSun(float intensity = 1.8f)
        => RenderLight.Directional("sun", new(.4f, 1, .25f), Vector3.One, intensity, true);
    private static Matrix4x4 LightingResidualProjection(float shift = 0)
    {
        var center = new Vector3(shift, .6f, -.8f);
        var p = Matrix4x4.CreateOrthographic(10, 10, .1f, 20); p.M22 = -p.M22;
        return Matrix4x4.CreateLookAt(center + Vector3.Normalize(new(.4f, 1, .25f)) * 8, center, Vector3.UnitY) * p;
    }
    private static RenderSceneFrame LightingResidualScene(string hash, int camera)
    {
        var original = LightingAuthoringScene(hash, camera).ToForwardFrameInput(); var b = new RenderSceneBuilder();
        foreach (var mesh in original.Scene.Meshes) b.AddMesh(mesh);
        foreach (var material in original.Scene.Materials) b.AddMaterial(material);
        foreach (var i in original.Scene.Instances) b.AddInstance(i.SourceEntityId, original.Scene.Meshes[i.MeshIndex].Id,
            original.Scene.Materials[i.MaterialIndex].Id, i.World, i.ObjectId, i.ObjectId >= 7);
        return b.AddCamera("view", original.Scene.Camera).BuildFrame(original.Binding, "view", shadowEnabled: true);
    }
    private static LightingResidualValue LightingResidualOutput(StaticProbeAsset asset, string role, RenderDirectionalShadow shadow,
        float gain = 1, float intensity = 1.8f, bool changedProgram = false)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var g = b.Graph;
        ShaderExpr<ShaderFloat3> rgb;
        if (role is "response" or "unused") rgb = ScreenReflectionComposition.SpecularWeight(g, b.Surface, b.Pixel.ViewDirection);
        else if (role == "specular") rgb = MaterialSpecularProbe.Radiance(b, b.Surface, [asset.SpecularProbe!]);
        else
        {
            b.SetLighting(new([LightingResidualSun(intensity)]));
            // The resource names intentionally differ: each output must own its sampling metadata.
            var direct = MaterialLighting.Direct(g, b.Surface, b.Shadow(role + "Shadow", shadow));
            var terms = SurfaceLightingComposition.Create(g, b.Surface.Emission, direct,
                MaterialDiffuseProbe.Radiance(b, b.Surface, [asset.DiffuseProbe]), MaterialSpecularProbe.Radiance(b, b.Surface, [asset.SpecularProbe!]));
            rgb = role == "base" ? SurfaceLightingComposition.ComposeBase(g, terms) : SurfaceLightingComposition.ComposeTotal(g, terms);
            if (changedProgram) rgb = g.Add(rgb, g.Constant(new Vector3(.02f, .01f, .005f), ShaderSemantic.LinearColor));
        }
        var parameter = b.Uniform("gain", gain);
        return new() { Gain = parameter, Definition = b.BuildRadiance("residual" + role, g.Scale(rgb, parameter.Expression), addEmission: false) };
    }
    private static ShaderScreenReflection LightingResidualTrace(RenderShaderBuilder b, IRenderScreenOutputs scene, bool bufferGuides)
        => ScreenSpaceReflectionQuality.TraceRefined(b.Graph, b.Color("source", scene.Color, TextureFilter.Nearest),
            b.Depth("depth", scene.Depth), bufferGuides ? b.NormalBuffer("normal", scene.Normal) : b.Normal("normal", scene.Normal),
            bufferGuides ? b.RoughnessBuffer("rough", scene.Roughness) : b.Roughness("rough", scene.Roughness),
            b.Graph.Constant(8f), b.Graph.Constant(.12f), b.Graph.Constant(.55f), 16, 4);
    private static RenderColor LightingResidualCompose(RenderAuthoringComposer c, StaticProbeAsset asset, LightingResidualRecipe recipe,
        RenderDeferredGuideStorage storage, long budget)
    {
        c.Material("mirror", LightingAuthoringSurface()); c.Material("room", HybridSurface(false));
        recipe.Shadow = c.DirectionalShadow("sharedSun", "world", LightingResidualSun(), LightingResidualProjection(), 64, .001f, 1);
        recipe.Main = LightingResidualOutput(asset, "total", recipe.Shadow);
        foreach (string id in recipe.IncludeUnused ? new[] { "base", "specular", "response", "unused" } : new[] { "base", "specular", "response" })
            recipe.Outputs.Add(id, LightingResidualOutput(asset, id, recipe.Shadow));
        recipe.Source = c.Deferred("geometry", "world", "view", recipe.Main.Definition, budget,
            outputs: recipe.Outputs.ToDictionary(p => p.Key, p => p.Value.Definition, StringComparer.Ordinal), guideStorage: storage);
        c.Resources.StorageBudget(64L * 1024 * 1024);
        recipe.Hits = c.Resources.StorageBuffer("residual-hits", RenderBufferExtent.Render);
        var trace = new RenderShaderBuilder(RenderShaderKind.Compute);
        c.Compute("residual-hits", recipe.Hits, trace.Build("residualHit", ScreenReflectionHitRecord.Encode(trace.Graph, LightingResidualTrace(trace, recipe.Source, recipe.BufferGuides))));
        var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
        var ssr = ScreenReflectionHitRecord.Decode(g, b.Buffer("hits", recipe.Hits, TextureFilter.Nearest), b.Color("source", recipe.Source.Color, TextureFilter.Nearest), uv);
        var fallback = g.Rgb(g.Sample(b.Color("probe", recipe.Source.Lighting["specular"], TextureFilter.Nearest), uv, g.Constant(0f)));
        var response = g.Rgb(g.Sample(b.Color("response", recipe.Source.Lighting["response"], TextureFilter.Nearest), uv, g.Constant(0f)));
        var reflected = ScreenReflectionComposition.BlendShaded(g, ssr, g.Multiply(ssr.Radiance, response), fallback, g.Constant(0f));
        return c.Color("residual-composite", recipe.Source.Lighting["base"], b.Build("residualComposite",
            g.Compose(g.Add(g.Rgb(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), reflected.Radiance), g.Constant(1f))));
    }
    private static int SurfaceLightingResidualRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++) if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders" or "--probe") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 4 || Directory.Exists(options["--output"]) || File.Exists(options["--output"])) return 2;
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var walls = new List<double>(); var timings = new List<ForwardPassTiming[]>(); long logical1080 = 0, peak1080 = 0; int dpvBytes = 0, tpbBytes = 0;
        try
        {
            SurfaceLightingAuthoringCpu(); var asset = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"]));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            byte[] displayOwned = [];
            using (var session = job.CreateSession(paths, settings, effects))
            {
                try
                {
                    report.Device = session.DeviceInfo; var scene = LightingResidualScene(report.BuildHash, 0);
                    var decoded = new LightingResidualRecipe { IncludeUnused = true };
                    var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        c => LightingResidualCompose(c, asset, decoded, RenderDeferredGuideStorage.Decoded, 64L * 1024 * 1024), RenderTargetProfile.WindowsDeferred);
                    LightingResidualApply("residual-decoded-apply", apply, report);
                    var decodedFrame = session.Capture(scene.ToForwardFrameInput());
                    var guideValues = session.ReadPipelineTensor("deferred-guide-buffer"); var hitValues = session.ReadPipelineTensor(decoded.Hits.ResourceId);
                    var recipe = new LightingResidualRecipe { IncludeUnused = true };
                    apply = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                        c => LightingResidualCompose(c, asset, recipe, RenderDeferredGuideStorage.GBufferImage, 64L * 1024 * 1024), RenderTargetProfile.WindowsDeferred);
                    LightingResidualApply("residual-direct-guide-apply", apply, report);
                    var directFrame = session.Capture(scene.ToForwardFrameInput());
                    string plane = RenderGBufferLayout.Standard.Attachments[RenderGBufferLayout.Standard.Find(RenderGBufferChannel.NormalX).Attachment].Id;
                    var directGuide = session.ReadDeferredGBuffer(plane).Values;
                    Check("residual-image-guide-bit-equal", guideValues.SequenceEqual(directGuide) && hitValues.SequenceEqual(session.ReadPipelineTensor(recipe.Hits.ResourceId))
                        && decodedFrame.ColorRgba.AsSpan().SequenceEqual(directFrame.ColorRgba), "Decoded Image and explicit G-buffer Image produce exact guide/hit/Color values.");
                    Check("residual-guide-copy-removed", !directFrame.Graph.Passes.Any(p => p.Id == "deferred-guide-copy")
                        && !directFrame.Graph.Resources.Any(r => r.Id == "deferred-guide-buffer")
                        && directFrame.Graph.Lifetimes.Single(l => l.ResourceId == "surface-data").LastWriter == "gbuffer-geometry-raster", "Existing G-buffer plane supplies Image guides; no guide producer/copy buffer.");
                    var invalidGuide = job.Build(c => LightingResidualCompose(c, asset, new() { BufferGuides = true },
                        RenderDeferredGuideStorage.GBufferImage, 64L * 1024 * 1024), RenderTargetProfile.WindowsDeferred, session.Capabilities);
                    Check("residual-buffer-guide-rejected", !invalidGuide.Succeeded && invalidGuide.Diagnostics.Any(d => d.Code.StartsWith("DEFERRED_DIRECT_GUIDE_IMAGE_REQUIRED", StringComparison.Ordinal)), "Explicit direct Image mode rejects Buffer guide readers before GPU allocation.");
                    var swapped = new RenderGBufferLayout("swapped-guide", RenderGBufferLayout.Standard.Attachments.Select(a =>
                        a.Id == plane ? new RenderGBufferAttachment(a.Id, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalZ, RenderGBufferChannel.Roughness) : a));
                    LightingResidualReject("residual-guide-layout-rejected", () => RenderDeferredGuideContract.Attachment(swapped), "DEFERRED_DIRECT_GUIDE_LAYOUT");
                    var mainMaps = session.InspectDeferredShadows(); var borrowed = session.InspectDeferredOutputShadows("base");
                    var baseInfo = session.InspectDeferredOutput("base"); var mainInfo = session.InspectDeferredLighting();
                    Check("residual-shadow-map-borrow", mainMaps.Length == 1 && borrowed.Length == 1 && mainMaps[0].Image == borrowed[0].Image
                        && mainMaps[0].ImageView == borrowed[0].ImageView && mainMaps[0].ResourceId == borrowed[0].ResourceId
                        && baseInfo.SharedShadowProducerId == mainInfo.Id && baseInfo.OwnedShadowMapCount == 0 && baseInfo.ShadowCasterDraws == 0
                        && baseInfo.ShadowMetadataBuffer != mainInfo.ShadowMetadataBuffer && mainInfo.OwnedShadowMapCount == 1,
                        "Main raster/image/native map once; base has separate expression-name metadata.");
                    Check("residual-shadow-one-raster", directFrame.Graph.Passes.Count(p => p.Id.Contains("-shadow-producer", StringComparison.Ordinal)) == 1,
                        "Named HDR outputs introduce no Shadow raster Pass.");
                    LightingResidualTotal(session, recipe, "initial");
                    long created = session.Resources().Created, cooks = cooker.CookCount; ulong shadowImage = mainMaps[0].Image;
                    for (int camera = 0; camera < 2; camera++)
                    {
                        var next = recipe.Shadow.WithProjection(LightingResidualProjection(.15f * (camera + 1)), .0015f, 0);
                        var nextScene = LightingResidualScene(report.BuildHash, camera); long previous = session.Revision;
                        job.SetDirectionalShadowValues(session, previous, next, nextScene); recipe.Shadow = next;
                        Check("residual-shadow-pending-" + camera, session.Revision == previous + 1 && session.InspectDeferredLighting().ValuesPending
                            && session.InspectDeferredOutput("base").ValuesPending, "Every consumer distinguishes new metadata from old drawn pixels.");
                        _ = session.Capture(nextScene.ToForwardFrameInput());
                        var maps = session.InspectDeferredShadows(); var outputMaps = session.InspectDeferredOutputShadows("base");
                        Check("residual-shadow-values-" + camera, maps[0].Image == shadowImage && outputMaps[0].Image == shadowImage
                            && maps[0].DrawnContentSha256 == next.ContentSha256 && outputMaps[0].DrawnContentSha256 == next.ContentSha256
                            && session.Resources().Created == created && cooker.CookCount == cooks,
                            "Moving camera and explicit projection reuse main maps; output metadata follows without Cook/native creation.");
                        LightingResidualTotal(session, recipe, "shadow-" + camera);
                    }
                    var changed = recipe.Outputs.ToDictionary(p => p.Key, p => p.Value.Definition.WithParameter(p.Value.Gain, 1.15f), StringComparer.Ordinal);
                    changed["base"] = changed["base"].WithLighting(new([LightingResidualSun(2.1f)]));
                    var changedMain = recipe.Main.Definition.WithParameter(recipe.Main.Gain, 1.15f).WithLighting(new([LightingResidualSun(2.1f)]));
                    long beforeBatch = session.Revision; var oldWrites = recipe.Outputs.ToDictionary(p => p.Key, p => session.InspectDeferredOutput(p.Key).UniformWrites);
                    job.SetDeferredLightingBatch(session, beforeBatch, changedMain, changed);
                    Check("residual-batch-one-revision", session.Revision == beforeBatch + 1 && session.InspectDeferredLighting().ValuesPending
                        && recipe.Outputs.Keys.All(id => session.InspectDeferredOutput(id).ValuesPending && session.InspectDeferredOutput(id).UniformWrites == oldWrites[id] + 1)
                        && session.Resources().Created == created && cooker.CookCount == cooks, "Uniform/Light values preflight all selected outputs and commit once without Cook/native creation.");
                    var moved = LightingResidualScene(report.BuildHash, 1); var current = session.Capture(moved.ToForwardFrameInput()); LightingResidualTotal(session, recipe, "batch");
                    var bindingHashes = recipe.Outputs.ToDictionary(p => p.Key, p => session.InspectDeferredOutput(p.Key).BindingSha256);
                    var invalidBatch = new Dictionary<string, RenderGBufferLightingDefinition> { ["base"] = changed["base"], ["unused"] = LightingAuthoringOutput(asset, "bad") };
                    LightingResidualReject("residual-batch-invalid-later", () => job.SetDeferredLightingBatch(session, session.Revision, outputs: invalidBatch), "DEFERRED_PARAMETER_PROGRAM");
                    Check("residual-batch-failed-keeps-all", session.Revision == beforeBatch + 1 && recipe.Outputs.Keys.All(id => session.InspectDeferredOutput(id).BindingSha256 == bindingHashes[id])
                        && session.Capture(moved.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(current.ColorRgba), "Later invalid output changes no binding, revision or previous accepted pixels.");
                    byte[] saved = job.SaveCurrent(session); dpvBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "values.dpv"), saved);
                    byte[] beforeReload = saved;
                    LightingResidualCold(saved, moved, current.ColorRgba, report, "residual-batch-owned-cold");
                    var reloadMain = LightingResidualOutput(asset, "total", recipe.Shadow, 1.15f, 2.1f, changedProgram: true);
                    var reloadBase = LightingResidualOutput(asset, "base", recipe.Shadow, 1.15f, 2.1f, changedProgram: true);
                    long previousReload = session.Revision;
                    var reload = job.ReloadDeferredLighting(session, previousReload, moved, reloadMain.Definition,
                        new Dictionary<string, RenderGBufferLightingDefinition> { ["base"] = reloadBase.Definition });
                    LightingResidualApply("residual-reload-one-candidate", reload, report);
                    Check("residual-reload-one-revision", session.Revision == previousReload + 1, "Main/base program replacement is one complete candidate transaction.");
                    current = session.Capture(moved.ToForwardFrameInput()); LightingResidualTotal(session, recipe, "reload");
                    long goodRevision = session.Revision;
                    var rejected = job.ReloadDeferredLighting(session, goodRevision, moved, outputs:
                        new Dictionary<string, RenderGBufferLightingDefinition> { ["unused"] = LightingAuthoringOutput(asset, "bad") });
                    LightingResidualTeardowns(rejected, report);
                    Check("residual-reload-unused-invalid-holds", !rejected.Applied && rejected.Diagnostics.Any(d => d.Code.StartsWith("DEFERRED_OUTPUT_NONFINITE_RESULT", StringComparison.Ordinal))
                        && session.Revision == goodRevision && session.Capture(moved.ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(current.ColorRgba),
                        "Nonfinite unused extra output rejects the whole candidate and retains the accepted owner.");
                    saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "reloaded.dpv"), saved);
                    LightingResidualProbeArchive(beforeReload, saved, asset, moved, current.ColorRgba, cooker, report, output, out tpbBytes);
                    _ = session.Draw(moved.ToForwardFrameInput());
                    Check("residual-small-normal-transfer-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Ordinary draw transfers no image pixels.");
                    var displayRecipe = new LightingResidualRecipe();
                    var displayApply = job.TryApply(session, session.Revision, moved, "world", settings, effects,
                        c => LightingResidualCompose(c, asset, displayRecipe, RenderDeferredGuideStorage.GBufferImage, 256L * 1024 * 1024), RenderTargetProfile.WindowsDeferred);
                    LightingResidualApply("residual-1080-owned-recipe", displayApply, report);
                    displayOwned = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "display.dpv"), displayOwned);
                }
                finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            }
            var display = DevelopmentPipelinePackage.Load(displayOwned);
            using (var renderer = display.CreateGpuPresentationRenderer())
            {
                try
                {
                    var scene = LightingResidualScene(report.BuildHash, 1);
                    logical1080 = display.Deferred!.LogicalBytes(1920, 1080, includeSurfaceGuides: true, includeGuideImage: true);
                    Check("residual-1080-dedicated-budget", logical1080 <= 256L * 1024 * 1024 && display.Deferred.Outputs.Count == 3,
                        "Three extra HDR outputs plus Image guides share the existing plane inside the unchanged 256 MiB dedicated budget; bytes=" + logical1080);
                    var frame = renderer.CaptureComposition(scene, "world"); timings.Add(frame.PassTimings);
                    Check("residual-1080-no-guide-copy", frame.RenderWidth == 1920 && frame.RenderHeight == 1080 && !frame.Graph.Resources.Any(r => r.Id == "deferred-guide-buffer") && !frame.Graph.Passes.Any(p => p.Id == "deferred-guide-copy"), "Actual 1080p graph has no decoded guide producer/copy.");
                    for (int i = 0; i < 6; i++) { var watch = Stopwatch.StartNew(); _ = renderer.DrawComposition(scene, "world"); watch.Stop(); if (i >= 2) walls.Add(watch.Elapsed.TotalMilliseconds); }
                    peak1080 = renderer.Resources().PeakAllocationBytes;
                    Check("residual-1080-normal-transfer-zero", renderer.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal 1080p draw retains pixels on GPU; requested timing capture is separate.");
                    PngCapture.Write(Path.Combine(output, "1080p.png"), frame.ColorRgba, 1920, 1080);
                }
                finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
            }
            Check("residual-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted, replaced, rejected and cold owners release every GPU resource.");
            report.Status = report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        using (var stream = File.Create(Path.Combine(output, "performance.json"))) using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("scope", "1920x1080 mixed-material Room, same saved donor; 2 warm + 4 normal Draw wall frames, one requested Capture Post GPU sample. Excludes source GPU, Present, long-term 60FPS and donor rebake/provenance certification.");
            json.WriteNumber("dedicatedLogicalBytes", logical1080); json.WriteNumber("peakNativeBytes", peak1080); json.WriteNumber("smallDpvBytes", dpvBytes); json.WriteNumber("smallTpbBytes", tpbBytes);
            WriteNumbers(json, "normalDrawWallMs", walls); WriteGpu(json, "capturePostGpuPasses", timings); json.WriteEndObject();
        }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static void LightingResidualApply(string name, RenderAuthoringApplyResult result, PipelineReport report)
    { LightingResidualTeardowns(result, report); Check(name, result.Applied, result.Diagnostics.FirstOrDefault() is { } d ? d.Code + ": " + d.Message : "Applied public residual APIs."); }
    private static void LightingResidualTeardowns(RenderAuthoringApplyResult result, PipelineReport report)
    { if (result.Application?.PreviousTeardown is { } previous) report.Teardowns.Add(previous); if (result.Application?.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate); }
    private static void LightingResidualTotal(PipelineDevelopmentSession session, LightingResidualRecipe recipe, string tag)
    {
        var total = session.ReadPipelineTensor("extracted"); var basis = session.ReadPipelineTensor(recipe.Source.Lighting["base"].ResourceId);
        var spec = session.ReadPipelineTensor(recipe.Source.Lighting["specular"].ResourceId); double maximum = 0;
        for (int p = 0; p < total.Length; p += 4) for (int ch = 0; ch < 3; ch++) maximum = Math.Max(maximum, Math.Abs(total[p + ch] - (basis[p + ch] + spec[p + ch])));
        Check("residual-base-plus-specular-" + tag, maximum < .00001, "Shadowed Direct + Diffuse + Emission retained; explicit base+indirectSpecular equals total, max=" + maximum);
        long draw = session.InspectDeferredGeometry().DrawRevision;
        Check("residual-same-source-" + tag, recipe.Source.Lighting.Keys.All(id => session.InspectDeferredOutput(id).SourceDrawRevision == draw), "Every declared output corresponds to the same completed geometry frame.");
    }
    private static void LightingResidualReject(string name, Action action, string prefix)
    { try { action(); } catch (RenderContractException error) { Check(name, error.Code.StartsWith(prefix, StringComparison.Ordinal), error.Code); return; } throw new RenderContractException("VERIFY_" + name); }
    private static void LightingResidualCold(byte[] saved, RenderSceneFrame scene, byte[] expected, PipelineReport report, string name)
    {
        using var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer();
        try { Check(name, restored.CaptureComposition(scene, "world").ColorRgba.AsSpan().SequenceEqual(expected), "Complete accepted lighting Uniform/Light/Shadow/output values restore without a compiler."); }
        finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
    }
    private static void LightingResidualProbeArchive(byte[] previousPipeline, byte[] pipeline, StaticProbeAsset original, RenderSceneFrame scene, byte[] expected,
        ShaderDevelopmentCooker cooker, PipelineReport report, string output, out int savedBytes)
    {
        var package = DevelopmentPipelinePackage.Load(pipeline); var deferred = package.Deferred!; string id = original.DiffuseProbe.Id;
        var bindings = new List<StaticProbePipelineBinding>();
        void Bind(StaticProbePipelineBindingTarget target, string targetId, RenderGBufferLightingBinding source)
        {
            foreach (var pair in source.Cubes)
            {
                var component = pair.Value.ContentSha256 == original.DiffuseProbe.DiffuseCube.ContentSha256 ? StaticProbePipelineComponent.Diffuse
                    : pair.Value.ContentSha256 == original.SpecularProbe!.Environment.SpecularCube.ContentSha256 ? StaticProbePipelineComponent.Specular
                    : throw new RenderContractException("VERIFY_RESIDUAL_PROBE_CUBE");
                bindings.Add(new(target, targetId, pair.Key, id, component));
            }
        }
        Bind(StaticProbePipelineBindingTarget.DeferredLighting, deferred.Id, deferred.Binding);
        foreach (var pair in deferred.Outputs) Bind(StaticProbePipelineBindingTarget.DeferredLightingOutput, pair.Key, pair.Value.Binding);
        var archive = StaticProbePipelineAsset.Create(previousPipeline, [original], bindings); savedBytes = archive.Save().Length;
        var attached = archive.WithPipeline(pipeline);
        Check("residual-tpb-attached-current", attached.Package.Deferred!.Binding.ContentSha256 == deferred.Binding.ContentSha256
            && attached.Package.Deferred.Outputs.All(p => p.Value.Binding.ContentSha256 == deferred.Outputs[p.Key].Binding.ContentSha256)
            && attached.Package.Deferred.Lighting.Manifest.CacheKey != archive.Package.Deferred!.Lighting.Manifest.CacheKey, "WithPipeline attaches new main/base products and rechecks explicit Cube paths after successful Reload.");
        Check("residual-tpb-same-probe-no-op", ReferenceEquals(attached, attached.WithProbe(StaticProbeAsset.Load(original.Save()))), "Identical complete Probe receipt preserves the accepted archive owner and bytes.");
        var unknown = bindings.Select((b, i) => i == bindings.FindIndex(v => v.Target == StaticProbePipelineBindingTarget.DeferredLightingOutput)
            ? b with { TargetId = "unknown-output" } : b).ToArray();
        LightingResidualReject("residual-tpb-unknown-output", () => StaticProbePipelineAsset.Create(pipeline, [original], unknown), "PROBE_PIPELINE_TARGET");
        long cooks = cooker.CookCount;
        TextureCubeAsset Tint(TextureCubeAsset cube)
            => TextureCubeAsset.FromMips(cube.Size, Enumerable.Range(0, cube.MipCount).Select(m => Enumerable.Range(0, 6).Select(f =>
            { var values = cube.CopyFace(f, m); for (int p = 0; p < values.Length; p += 4) for (int ch = 0; ch < 3; ch++) values[p + ch] *= .5f; return values; })));
        var changed = ProbePipelineChangedAsset(original, diffuse: Tint(original.DiffuseProbe.DiffuseCube), specular: Tint(original.SpecularProbe!.Environment.SpecularCube), box: original.SpecularProbe!.ParallaxBox);
        var exchanged = attached.WithProbe(changed); var cold = StaticProbePipelineAsset.Load(exchanged.Save());
        Check("residual-tpb-all-paths-atomic", cooker.CookCount == cooks && cold.Bindings.Count == bindings.Count
            && cold.Inspect().Bindings.All(b => b.CubeSha256 == (b.Binding.Component == StaticProbePipelineComponent.Diffuse ? changed.DiffuseProbe.DiffuseCube.ContentSha256 : changed.SpecularProbe!.Environment.SpecularCube.ContentSha256)),
            "WithProbe exchanges every explicit main/base/spec Cube in one owned archive without Cook.");
        LightingResidualCold(attached.OwnedPipelineBytes, scene, expected, report, "residual-tpb-original-cold");
        using (var renderer = cold.Package.CreateRenderer())
        {
            try { var frame = renderer.CaptureComposition(scene, "world"); Check("residual-tpb-updated-cold", !frame.ColorRgba.AsSpan().SequenceEqual(expected), "Cold owned exchange changes actual radiance while retaining geometry/shadow/Post declarations."); }
            finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
        }
        File.WriteAllBytes(Path.Combine(output, "baseline.tpb"), attached.Save()); File.WriteAllBytes(Path.Combine(output, "updated.tpb"), exchanged.Save());
    }
}
