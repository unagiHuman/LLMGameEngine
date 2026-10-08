using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class LightingAuthoringRecipe
    {
        public RenderDeferredOutputs Source = null!;
        public RenderStorageBuffer Hits = null!;
        public RenderShaderDefinition Composite = null!;
        public RenderShaderParameter<ShaderFloat> Weight = null!;
    }
    private static RenderShaderDefinition LightingAuthoringSurface()
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material);
        return b.BuildSurface("mixedSurface", b.MaterialSurface() with { Emission = b.Graph.Constant(new Vector3(.08f, .03f, .01f), ShaderSemantic.LinearColor) });
    }
    private static RenderSceneFrame LightingAuthoringScene(string hash, int camera)
    {
        var original = HybridScene(hash, camera).ToForwardFrameInput(); var b = new RenderSceneBuilder();
        foreach (var mesh in original.Scene.Meshes) b.AddMesh(mesh);
        foreach (var material in original.Scene.Materials)
            b.AddMaterial(material.Id == "mirror" ? material with { BaseColorLinear = new(.72f, .4f, .18f, 1), Metallic = .35f, Roughness = .23f,
                ProgramBinding = LightingAuthoringSurface().MaterialBinding("mirror") } : material with { Roughness = .35f });
        foreach (var i in original.Scene.Instances) b.AddInstance(i.SourceEntityId, original.Scene.Meshes[i.MeshIndex].Id,
            original.Scene.Materials[i.MaterialIndex].Id, i.World, i.ObjectId, false);
        return b.AddCamera("view", original.Scene.Camera).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }
    private static RenderGBufferLightingDefinition LightingAuthoringOutput(StaticProbeAsset asset, string role)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var g = b.Graph;
        if (role == "response") return b.BuildRadiance("receiverResponse", ScreenReflectionComposition.SpecularWeight(g, b.Surface, b.Pixel.ViewDirection), addEmission: false);
        if (role == "bad") return b.BuildRadiance("invalidUnusedOutput", g.Divide(g.Constant(Vector3.One, ShaderSemantic.LinearColor), b.Uniform("zero", Vector3.Zero).Expression), addEmission: false);
        b.SetLighting(new([RenderLight.Directional("sun", new(.4f, 1, .25f), Vector3.One, 1.8f)]));
        var terms = SurfaceLightingComposition.Create(g, b.Surface.Emission, MaterialLighting.Direct(g, b.Surface),
            MaterialDiffuseProbe.Radiance(b, b.Surface, [asset.DiffuseProbe]), MaterialSpecularProbe.Radiance(b, b.Surface, [asset.SpecularProbe!]));
        var rgb = role switch { "base" => SurfaceLightingComposition.ComposeBase(g, terms), "specular" => terms.Specular,
            _ => SurfaceLightingComposition.ComposeTotal(g, terms) };
        return b.BuildRadiance("lighting" + role, rgb, addEmission: false);
    }
    private static RenderColor LightingAuthoringCompose(RenderAuthoringComposer c, StaticProbeAsset asset, LightingAuthoringRecipe recipe, bool invalid = false)
    {
        c.Material("mirror", LightingAuthoringSurface()); c.Material("room", HybridSurface(false));
        var outputs = new Dictionary<string, RenderGBufferLightingDefinition>(StringComparer.Ordinal)
        { ["base"] = LightingAuthoringOutput(asset, "base"), ["specular"] = LightingAuthoringOutput(asset, "specular"), ["response"] = LightingAuthoringOutput(asset, "response") };
        if (invalid) outputs.Add("unused-invalid", LightingAuthoringOutput(asset, "bad"));
        recipe.Source = c.Deferred("geometry", "world", "view", LightingAuthoringOutput(asset, "total"), 64L * 1024 * 1024, outputs: outputs);
        recipe.Hits = c.Resources.StorageBuffer("material-hits", RenderBufferExtent.Render);
        var trace = new RenderShaderBuilder(RenderShaderKind.Compute);
        c.Compute("material-hits", recipe.Hits, trace.Build("materialHit", ScreenReflectionHitRecord.Encode(trace.Graph, HybridTrace(trace, recipe.Source))));
        var b = new RenderShaderBuilder(); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
        var ssr = ScreenReflectionHitRecord.Decode(g, b.Buffer("hits", recipe.Hits, TextureFilter.Nearest), b.Color("source", recipe.Source.Color, TextureFilter.Nearest), uv);
        var fallback = g.Rgb(g.Sample(b.Color("probe", recipe.Source.Lighting["specular"], TextureFilter.Nearest), uv, g.Constant(0f)));
        var response = g.Rgb(g.Sample(b.Color("response", recipe.Source.Lighting["response"], TextureFilter.Nearest), uv, g.Constant(0f)));
        recipe.Weight = b.Uniform("screenWeight", 0f);
        var reflected = ScreenReflectionComposition.BlendShaded(g, ssr, g.Multiply(ssr.Radiance, response), fallback, recipe.Weight.Expression);
        recipe.Composite = b.Build("materialReflection", g.Compose(g.Add(g.Rgb(g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor)), reflected.Radiance), g.Constant(1f)));
        return c.Color("material-composite", recipe.Source.Lighting["base"], recipe.Composite);
    }
    private static int SurfaceLightingAuthoringRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++) if (i + 1 >= args.Length || args[i] is not ("--engine-root" or "--output" or "--shaders" or "--probe") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 4 || Directory.Exists(options["--output"]) || File.Exists(options["--output"])) return 2;
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.PipelineProbe.dll")));
        var gpu = new List<ForwardPassTiming[]>(); var wall = new List<double>(); long peak = 0, dedicated = 0; int savedBytes = 0;
        try
        {
            SurfaceLightingAuthoringCpu(); var asset = StaticProbeAsset.Load(File.ReadAllBytes(options["--probe"]));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            string shaders = options["--shaders"]; var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo; var recipe = new LightingAuthoringRecipe();
                var applied = job.TryApply(session, session.Revision, LightingAuthoringScene(report.BuildHash, 0), "world", settings, effects, c => LightingAuthoringCompose(c, asset, recipe), RenderTargetProfile.WindowsDeferred);
                if (applied.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
                Check("lighting-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault() is { } d ? d.Code + ": " + d.Message : "General same-frame authored outputs.");
                report.Teardowns.Add(applied.Application!.PreviousTeardown!);
                dedicated = applied.Build!.Plan!.Deferred!.LogicalBytes(HybridWidth, HybridHeight, includeSurfaceGuides: true, includeGuideImage: false);
                foreach (int camera in new[] { 0, 1 })
                {
                    var input = LightingAuthoringScene(report.BuildHash, camera).ToForwardFrameInput();
                    session.SetParameters(session.Revision, "user-material-composite", recipe.Composite.WithParameter(recipe.Weight, 0f));
                    var fallback = session.Capture(input); var source = session.ReadPipelineTensor("extracted"); var baseRgb = session.ReadPipelineTensor(recipe.Source.Lighting["base"].ResourceId);
                    var probe = session.ReadPipelineTensor(recipe.Source.Lighting["specular"].ResourceId); var result = session.ReadPipelineTensor("user-color-material-composite");
                    double maximum = 0; int surfacePixels = 0;
                    for (int p = 0; p < result.Length; p += 4) for (int ch = 0; ch < 3; ch++) maximum = Math.Max(maximum, Math.Abs(result[p + ch] - source[p + ch]));
                    foreach (var o in recipe.Source.Lighting) Check("lighting-same-frame-" + camera + "-" + o.Key, session.InspectDeferredOutput(o.Key).SourceDrawRevision == session.InspectDeferredGeometry().DrawRevision, "One raster revision for all named producers.");
                    Check("lighting-fallback-total-" + camera, maximum < .00001, "Explicit Base + Probe equals total; max=" + maximum);
                    Check("lighting-one-raster-" + camera, fallback.Graph.Passes.Count(p => p.Id == "gbuffer-geometry-raster") == 1 && fallback.Graph.Passes.Count(p => p.Id.StartsWith("gbuffer-lighting-lighting-output-", StringComparison.Ordinal) && p.Id.EndsWith("-compute", StringComparison.Ordinal)) == 3, "Three authored outputs share one G-buffer, without additional raster/copy.");
                    session.SetParameters(session.Revision, "user-material-composite", recipe.Composite.WithParameter(recipe.Weight, 1f));
                    var screen = session.Capture(input); var mixed = session.ReadPipelineTensor("user-color-material-composite"); var hits = session.ReadPipelineTensor(recipe.Hits.ResourceId);
                    var response = session.ReadPipelineTensor(recipe.Source.Lighting["response"].ResourceId); maximum = 0; int hitCount = 0, missCount = 0;
                    for (int p = 0; p < mixed.Length; p += 4)
                    {
                        bool hit = hits[p + 2] > 0; if (hit) hitCount++; else missCount++;
                        int sx = Math.Clamp((int)(hits[p] * HybridWidth), 0, HybridWidth - 1), sy = Math.Clamp((int)(hits[p + 1] * HybridHeight), 0, HybridHeight - 1), q = (sy * HybridWidth + sx) * 4;
                        for (int ch = 0; ch < 3; ch++) maximum = Math.Max(maximum, Math.Abs(mixed[p + ch] - (baseRgb[p + ch] + (hit ? source[q + ch] * response[p + ch] : probe[p + ch]))));
                        if (baseRgb[p] > .1f && baseRgb[p + 1] > .03f && probe[p] > 0) surfacePixels++;
                    }
                    Check("lighting-only-indirect-specular-" + camera, maximum < .00001 && hitCount > 0 && missCount > 0 && surfacePixels > 0, "All materials; Direct including direct GGX + Diffuse + Emission preserved; BRDF once; hit=" + hitCount + " miss=" + missCount + " max=" + maximum);
                    PngCapture.Write(Path.Combine(output, "probe-" + camera + ".png"), fallback.ColorRgba, HybridWidth, HybridHeight); PngCapture.Write(Path.Combine(output, "screen-" + camera + ".png"), screen.ColorRgba, HybridWidth, HybridHeight);
                }
                var saved = job.SaveCurrent(session); savedBytes = saved.Length; File.WriteAllBytes(Path.Combine(output, "lighting.dpv"), saved);
                using (var restored = DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    try
                    {
                        var input = LightingAuthoringScene(report.BuildHash, 1).ToForwardFrameInput();
                        Check("lighting-owned-cold", restored.CapturePipeline(input).ColorRgba.AsSpan().SequenceEqual(session.Capture(input).ColorRgba), "Owned lighting terms, Cube/Light, arbitrary output names and samples restore without compiler.");
                    }
                    finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
                }
                var beforeInvalid = session.Capture(LightingAuthoringScene(report.BuildHash, 1).ToForwardFrameInput()).ColorRgba; long revision = session.Revision;
                var bad = job.TryApply(session, revision, LightingAuthoringScene(report.BuildHash, 1), "world", settings, effects, c => LightingAuthoringCompose(c, asset, new(), invalid: true), RenderTargetProfile.WindowsDeferred);
                if (bad.Application?.CandidateTeardown is { } invalidOwner) report.Teardowns.Add(invalidOwner);
                Check("lighting-unused-nonfinite-keeps-old", !bad.Applied && bad.Diagnostics.Any(d => d.Code.StartsWith("DEFERRED_OUTPUT_NONFINITE_RESULT", StringComparison.Ordinal)) && session.Revision == revision && session.Capture(LightingAuthoringScene(report.BuildHash, 1).ToForwardFrameInput()).ColorRgba.AsSpan().SequenceEqual(beforeInvalid), "Unused invalid output rejects candidate with pass/resource path; accepted owner retained.");
                for (int i = 0; i < 12; i++) { var input = LightingAuthoringScene(report.BuildHash, 1).ToForwardFrameInput(); var frame = session.Capture(input); var watch = Stopwatch.StartNew(); session.Draw(input); if (i >= 4) { gpu.Add(frame.PassTimings); wall.Add(watch.Elapsed.TotalMilliseconds); } }
                peak = session.Resources().PeakAllocationBytes;
                Check("lighting-normal-transfer-zero", session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal draw retains GPU outputs without CPU image transfer.");
                report.Status = report.GpuStatus = "passed";
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("lighting-resources", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Accepted, cold and rejected owners recovered.");
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.ToString(); Console.Error.WriteLine(e); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        using (var stream = File.Create(Path.Combine(output, "performance.json"))) using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        { json.WriteStartObject(); json.WriteString("status", report.Status); json.WriteString("scope", "256x144 mixed-metal/dielectric emissive Room; fixed saved donor, no rebake/provenance recertification; 4 warm + 8 Capture Post GPU/normal Draw wall frames, excludes source GPU and Present."); json.WriteNumber("peakNativeBytes", peak); json.WriteNumber("dedicatedLogicalBytes", dedicated); json.WriteNumber("dpvBytes", savedBytes); WriteNumbers(json, "normalDrawWallMs", wall); WriteGpu(json, "capturePostGpuPasses", gpu); json.WriteEndObject(); }
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static void SurfaceLightingAuthoringCpu()
    {
        var graph = new ShaderGraphBuilder(); var other = new ShaderGraphBuilder(); var zero = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        var terms = SurfaceLightingComposition.Create(graph, zero, zero, zero, zero);
        var program = graph.Build("splitTerms", graph.Compose(SurfaceLightingComposition.ComposeTotal(graph, terms), graph.Constant(1f)));
        Check("lighting-typed-ir", ShaderProgram.ParseJson(program.CanonicalJson).IrSha256 == program.IrSha256, "Terms use existing typed canonical IR.");
        void Rejection(string name, Action action) { try { action(); } catch (ShaderBuildException e) { Check(name, true, e.Diagnostic.Code); return; } catch (RenderContractException e) { Check(name, true, e.Code); return; } throw new RenderContractException("VERIFY_" + name); }
        var own = new ShaderGraphBuilder(); var value = own.Constant(Vector3.One, ShaderSemantic.LinearColor);
        Rejection("lighting-foreign-owner", () => SurfaceLightingComposition.Create(own, value, value, value, other.Constant(Vector3.One, ShaderSemantic.LinearColor)));
        Rejection("lighting-semantic", () => SurfaceLightingComposition.Create(own, value, value, value, own.Constant(Vector3.One)));
    }
}
